using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using DCMS.Application.Common;
using DCMS.Application.Features.Authentication;
using DCMS.Application.Features.Finance;
using DCMS.Domain.Features.Finance;
using DCMS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace DCMS.Infrastructure.Features.Finance;

public sealed class TreatmentPayOsService(
    DcmsDbContext db,
    ITreatmentPayOsGateway gateway,
    ILogger<TreatmentPayOsService> logger) : ITreatmentPayOsService
{
    private static BusinessException Forbidden() => new(403, SystemMessages.Get("MSG05"));
    private static BusinessException Bad(string code, string? message = null) =>
        new(400, message is null ? SystemMessages.Get(code) : new SystemMessage(code, message));
    private static BusinessException Conflict(string code) => new(409, SystemMessages.Get(code));

    public async Task<TreatmentPaymentContext?> RecordAdvanceCashAsync(CurrentUser? user, Guid dossierId,
        CreateTreatmentPayOsOrder request, CancellationToken ct)
    {
        if (!TreatmentPaymentService.HasPermission(user)) throw Forbidden();
        if (request.RequestKey == Guid.Empty || request.AmountVnd is null or <= 0 or > PaymentRules.MaxAmountVnd)
            throw Bad("MSG96");

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await TreatmentPaymentService.LockDossierAsync(db, dossierId, ct);
        var context = await TreatmentPaymentService.ContextAsync(db, dossierId, ct);
        if (context is null) return null;

        // A retry of a recorded deposit replays it; the cap below applies to new deposits only.
        var old = await TreatmentPaymentService.FindByRequestKeyAsync(db, request.RequestKey, ct);
        if (old is not null)
        {
            if (old.DossierId != dossierId || old.Kind != PaymentKinds.AdvanceReceived
                || old.Method != PaymentMethods.Cash || old.AmountVnd != request.AmountVnd)
                throw Conflict("MSG113");
            await transaction.CommitAsync(ct);
            return context;
        }

        if (!PaymentRules.AdvanceWithinCap(request.AmountVnd.Value, context.EstimatedTotalVnd, context.MaxAdvanceVnd))
            throw Bad("MSG96", $"Số tiền cọc không được vượt quá tổng dự toán còn lại ({context.MaxAdvanceVnd:N0} đ).");

        var labLines = TreatmentPaymentService.AllocateAdvanceToLab(context, request.AmountVnd.Value);
        db.Payments.Add(new Payment
        {
            Id = request.RequestKey, RequestKey = request.RequestKey, DossierId = dossierId,
            PatientId = context.PatientId, BranchId = context.BranchId,
            Kind = PaymentKinds.AdvanceReceived, Method = PaymentMethods.Cash, AmountVnd = request.AmountVnd.Value,
            PaidOn = TreatmentPaymentService.VietnamToday(), RecordedAt = DateTimeOffset.UtcNow,
            ActorId = user!.Id,
            ReceiptNo = await PaymentLedger.NextReceiptNoAsync(db, context.BranchId, ct),
            // The deposit's share taken at once for lab fees still unpaid under the 30% rule.
            Allocations = TreatmentPaymentService.Allocations([], labLines)
        });
        if (!await TreatmentPaymentService.TrySaveAsync(db, ct)) throw Conflict("MSG113");
        var updated = await TreatmentPaymentService.ContextAsync(db, dossierId, ct);
        await transaction.CommitAsync(ct);
        return updated;
    }

    public async Task<TreatmentPayOsOrderState?> CreateOrderAsync(CurrentUser? user, Guid dossierId,
        CreateTreatmentPayOsOrder request, string purpose, CancellationToken ct)
    {
        if (!TreatmentPaymentService.HasPermission(user)) throw Forbidden();
        if (!gateway.Configured)
            throw new BusinessException(503, new SystemMessage("MSG90", "Chưa cấu hình khóa chuyển khoản trên máy chủ."));
        if (request.RequestKey == Guid.Empty) throw Bad("MSG100");

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await TreatmentPaymentService.LockDossierAsync(db, dossierId, ct);
        var context = await TreatmentPaymentService.ContextAsync(db, dossierId, ct);
        if (context is null) return null;

        var old = await ReadOrderAsync(request.RequestKey, dossierId, ct);
        if (old is not null)
        {
            if (old.Purpose != purpose
                || old.AmountVnd != (purpose == PayOsPurposes.Advance
                    ? request.AmountVnd
                    : (request.Lines?.Sum(x => x.AmountVnd) ?? 0) + (request.LabLines?.Sum(x => x.AmountVnd) ?? 0))
                || !SameLines(old.Lines, request.Lines ?? [])
                || (purpose == PayOsPurposes.Treatment && !SameLabLines(old.LabLines ?? [], request.LabLines ?? [])))
                throw Conflict("MSG113");
            await transaction.CommitAsync(ct);
            return new TreatmentPayOsOrderState(old, "PENDING", context);
        }
        // The key already names an order of another dossier: refuse before asking payOS for a new QR link.
        if (await db.PayOsOrders.AnyAsync(x => x.Id == request.RequestKey, ct)) throw Conflict("MSG113");

        var active = await LatestOrderAsync(dossierId, purpose, ct);
        if (active is not null && active.ExpiresAt > DateTimeOffset.UtcNow
            && !await SettledAsync(active.Id, ct) && !await CancelledAsync(active.Id, ct))
            throw Conflict("MSG112");
        // Checked for new orders only: a QR that was already paid is still recorded.
        if (purpose == PayOsPurposes.Treatment && PaymentRules.MustUseAdvanceFirst(context.AdvanceReceivedVnd))
            throw Conflict("MSG122");

        var lines = purpose == PayOsPurposes.Treatment ? request.Lines?.ToArray() ?? [] : [];
        var labLines = purpose == PayOsPurposes.Treatment
            ? request.LabLines?.ToArray() ?? []
            : TreatmentPaymentService.AllocateAdvanceToLab(context, request.AmountVnd ?? 0);
        if (purpose == PayOsPurposes.Treatment && ((lines.Length == 0 && labLines.Length == 0) || lines.Any(x => x.AmountVnd <= 0)
            || lines.Select(x => x.ActivityId).Distinct().Count() != lines.Length
            || lines.Any(x => context.Lines.All(y => y.ActivityId != x.ActivityId || y.DueVnd < x.AmountVnd))))
            throw Conflict("MSG103");
        if (purpose == PayOsPurposes.Treatment && !TreatmentPaymentService.ValidateLabPayment(context, lines, labLines))
            throw Conflict("MSG104");

        long amount;
        try { amount = purpose == PayOsPurposes.Advance ? request.AmountVnd ?? 0 : checked(lines.Sum(x => x.AmountVnd) + labLines.Sum(x => x.AmountVnd)); }
        catch (OverflowException) { throw Bad("MSG94"); }
        if (amount <= 0 || amount > PaymentRules.MaxAmountVnd) throw Bad("MSG94");
        if (purpose == PayOsPurposes.Advance && !PaymentRules.AdvanceWithinCap(amount, context.EstimatedTotalVnd, context.MaxAdvanceVnd))
            throw Bad("MSG96", $"Số tiền cọc không được vượt quá tổng dự toán còn lại ({context.MaxAdvanceVnd:N0} đ).");

        var orderCode = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000L + RandomNumberGenerator.GetInt32(1_000);
        TreatmentPayOsLink link;
        try { link = await gateway.CreateAsync(orderCode, amount, ct); }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException)
        {
            throw new BusinessException(503, new SystemMessage("MSG91",
                "Không tạo được mã QR chuyển khoản. Kiểm tra kết nối PayOS của máy chủ rồi thử lại."));
        }

        var entity = new PayOsOrder
        {
            Id = request.RequestKey, DossierId = dossierId, PatientId = context.PatientId, BranchId = context.BranchId,
            Purpose = purpose, ActorId = user!.Id, OrderCode = orderCode, AmountVnd = amount,
            PaymentLinkId = link.PaymentLinkId, QrCode = link.QrCode, BankBin = link.BankBin,
            AccountNumber = link.AccountNumber, AccountName = link.AccountName, CreatedAt = DateTimeOffset.UtcNow,
            ExpiresAt = DateTimeOffset.UtcNow.Add(PaymentRules.PayOsOrderLifetime),
            Lines = lines.Select(x => new PayOsOrderLine { ActivityId = x.ActivityId, AmountVnd = x.AmountVnd })
                .Concat(labLines.Select(x => new PayOsOrderLine { LabOrderId = x.LabOrderId, AmountVnd = x.AmountVnd }))
                .ToList()
        };
        db.PayOsOrders.Add(entity);
        if (!await TreatmentPaymentService.TrySaveAsync(db, ct)) throw Conflict("MSG113");
        var order = ToRecord(entity);
        await transaction.CommitAsync(ct);
        return new TreatmentPayOsOrderState(order, "PENDING", context);
    }

    public async Task<TreatmentPayOsOrderState?> GetActiveOrderAsync(CurrentUser? user, Guid dossierId, string purpose, CancellationToken ct)
    {
        if (!TreatmentPaymentService.HasPermission(user, "finance.read")) throw Forbidden();
        var order = await LatestOrderAsync(dossierId, purpose, ct);
        if (order is null || order.ExpiresAt <= DateTimeOffset.UtcNow
            || await SettledAsync(order.Id, ct) || await CancelledAsync(order.Id, ct))
            return null;
        return await SettleInternalAsync(order, dossierId, ct);
    }

    public async Task<TreatmentPayOsOrderState?> RefreshOrderAsync(CurrentUser? user, Guid dossierId, Guid orderId, string purpose, CancellationToken ct)
    {
        if (!TreatmentPaymentService.HasPermission(user, "finance.read")) throw Forbidden();
        var order = await ReadOrderAsync(orderId, dossierId, ct);
        if (order is null || order.Purpose != purpose) return null;
        return await SettleInternalAsync(order, dossierId, ct);
    }

    public async Task<TreatmentPayOsOrderState?> CancelOrderAsync(CurrentUser? user, Guid dossierId, Guid orderId, string purpose, CancellationToken ct)
    {
        if (!TreatmentPaymentService.HasPermission(user)) throw Forbidden();
        var order = await ReadOrderAsync(orderId, dossierId, ct);
        if (order is null || order.Purpose != purpose) return null;
        var context = await TreatmentPaymentService.ContextAsync(db, dossierId, ct);
        if (context is null) return null;
        if (await SettledAsync(orderId, ct)) return new TreatmentPayOsOrderState(order, "PAID", context);
        if (await CancelledAsync(orderId, ct)) return new TreatmentPayOsOrderState(order, "CANCELLED", context);
        try
        {
            var remote = await gateway.GetAsync(order.OrderCode, ct);
            if (remote.Status == "PAID") return await SettleInternalAsync(order, dossierId, ct);
        }
        catch { /* Proceed to cancel if status check fails. */ }
        await gateway.CancelAsync(order.OrderCode, ct);
        var now = DateTimeOffset.UtcNow;
        var actor = user!.Id;
        await db.PayOsOrders.Where(x => x.Id == orderId && x.CancelledAt == null)
            .ExecuteUpdateAsync(x => x.SetProperty(o => o.CancelledAt, now).SetProperty(o => o.CancelledBy, actor), ct);
        return new TreatmentPayOsOrderState(order, "CANCELLED", context);
    }

    public async Task<PayOsWebhookOutcome> ProcessWebhookAsync(JsonElement body, CancellationToken ct)
    {
        if (!body.TryGetProperty("data", out var data)
            || !body.TryGetProperty("signature", out var signature)
            || !gateway.VerifyWebhook(data, signature.GetString()))
            return new PayOsWebhookOutcome(false, null);
        if (!data.TryGetProperty("orderCode", out var code) || !code.TryGetInt64(out var orderCode))
            return new PayOsWebhookOutcome(false, null);
        var order = await db.PayOsOrders.AsNoTracking().Include(x => x.Lines)
            .SingleOrDefaultAsync(x => x.OrderCode == orderCode, ct);
        if (order is null) return new PayOsWebhookOutcome(true, null);
        var state = await SettleInternalAsync(ToRecord(order), order.DossierId, ct);
        return new PayOsWebhookOutcome(true, state);
    }

    public async Task ReconcilePendingOrdersAsync(CancellationToken ct)
    {
        if (!gateway.Configured) return;
        var now = DateTimeOffset.UtcNow;
        var cutoff = now.AddHours(-2);
        var expiredBefore = now.AddMinutes(-30);
        var pending = await db.PayOsOrders.AsNoTracking().Include(x => x.Lines)
            .Where(x => x.CreatedAt >= cutoff && x.ExpiresAt > expiredBefore
                && !db.Payments.Any(p => p.PayOsOrderId == x.Id))
            .OrderByDescending(x => x.CreatedAt).Take(20).ToArrayAsync(ct);

        foreach (var order in pending)
        {
            try
            {
                await SettleInternalAsync(ToRecord(order), order.DossierId, ct);
            }
            catch (BusinessException ex) when (ex.Status == 503)
            {
                logger.LogWarning(ex, "Could not reconcile PayOS order {OrderId}.", order.Id);
            }
        }
    }

    private async Task<TreatmentPayOsOrderState?> SettleInternalAsync(TreatmentPayOsOrder order, Guid dossierId, CancellationToken ct)
    {
        var orderId = order.Id;
        var purpose = order.Purpose;
        var context = await TreatmentPaymentService.ContextAsync(db, dossierId, ct);
        if (context is null) return null;
        if (await SettledAsync(orderId, ct)) return new TreatmentPayOsOrderState(order, "PAID", context);

        TreatmentPayOsStatus remote;
        try { remote = await gateway.GetAsync(order.OrderCode, ct); }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException or InvalidOperationException)
        {
            throw new BusinessException(503, new SystemMessage("MSG92", "Không tra cứu được chuyển khoản. Vui lòng thử lại."));
        }

        if (remote.OrderCode != order.OrderCode || remote.PaymentLinkId != order.PaymentLinkId || remote.Amount != order.AmountVnd)
            return new TreatmentPayOsOrderState(order, "REVIEW", context);
        if (!string.Equals(remote.Status, "PAID", StringComparison.OrdinalIgnoreCase))
            return new TreatmentPayOsOrderState(order, remote.Status.ToUpperInvariant(), context);
        if (remote.AmountPaid < order.AmountVnd)
            return new TreatmentPayOsOrderState(order, "REVIEW", context);

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await TreatmentPaymentService.LockDossierAsync(db, dossierId, ct);
        context = await TreatmentPaymentService.ContextAsync(db, dossierId, ct);
        if (context is null) return null;
        if (!await SettledAsync(orderId, ct))
        {
            if (purpose == PayOsPurposes.Treatment && order.Lines.Any(x => context.Lines.All(y => y.ActivityId != x.ActivityId || y.DueVnd < x.AmountVnd)))
                return new TreatmentPayOsOrderState(order, "REVIEW", context);
            var labLines = order.LabLines ?? [];
            if (purpose == PayOsPurposes.Treatment && !TreatmentPaymentService.ValidateLabPayment(context, order.Lines, labLines))
                return new TreatmentPayOsOrderState(order, "REVIEW", context);
            if (purpose == PayOsPurposes.Advance && labLines.Any(x => context.LabFees.All(lab =>
                lab.LabOrderId != x.LabOrderId || x.AmountVnd > lab.DueVnd)))
                return new TreatmentPayOsOrderState(order, "REVIEW", context);

            db.Payments.Add(new Payment
            {
                DossierId = dossierId, PatientId = context.PatientId, BranchId = context.BranchId,
                Kind = purpose == PayOsPurposes.Treatment ? PaymentKinds.TreatmentPayment : PaymentKinds.AdvanceReceived,
                Method = PaymentMethods.Transfer, AmountVnd = order.AmountVnd,
                PaidOn = TreatmentPaymentService.VietnamToday(), RecordedAt = DateTimeOffset.UtcNow,
                ActorId = order.ActorId, PayOsOrderId = orderId,
                ReceiptNo = await PaymentLedger.NextReceiptNoAsync(db, context.BranchId, ct),
                Allocations = TreatmentPaymentService.Allocations(purpose == PayOsPurposes.Treatment ? order.Lines : [], labLines)
            });
            if (!await TreatmentPaymentService.TrySaveAsync(db, ct))
            {
                await transaction.RollbackAsync(ct);
                return new TreatmentPayOsOrderState(order, "PAID",
                    await TreatmentPaymentService.ContextAsync(db, dossierId, ct));
            }
            context = await TreatmentPaymentService.ContextAsync(db, dossierId, ct);
        }
        await transaction.CommitAsync(ct);
        return new TreatmentPayOsOrderState(order, "PAID", context);
    }

    private static bool SameLabLines(IReadOnlyList<TreatmentLabAllocation> a, IReadOnlyList<TreatmentLabAllocation> b) =>
        a.OrderBy(x => x.LabOrderId).SequenceEqual(b.OrderBy(x => x.LabOrderId));

    private static bool SameLines(IReadOnlyList<TreatmentPaymentInput> a, IReadOnlyList<TreatmentPaymentInput> b) =>
        a.OrderBy(x => x.ActivityId).SequenceEqual(b.OrderBy(x => x.ActivityId));

    private Task<bool> SettledAsync(Guid orderId, CancellationToken ct) =>
        db.Payments.AnyAsync(x => x.PayOsOrderId == orderId, ct);

    private Task<bool> CancelledAsync(Guid orderId, CancellationToken ct) =>
        db.PayOsOrders.AnyAsync(x => x.Id == orderId && x.CancelledAt != null, ct);

    private async Task<TreatmentPayOsOrder?> ReadOrderAsync(Guid orderId, Guid dossierId, CancellationToken ct)
    {
        var order = await db.PayOsOrders.AsNoTracking().Include(x => x.Lines)
            .SingleOrDefaultAsync(x => x.Id == orderId && x.DossierId == dossierId, ct);
        return order is null ? null : ToRecord(order);
    }

    private async Task<TreatmentPayOsOrder?> LatestOrderAsync(Guid dossierId, string purpose, CancellationToken ct)
    {
        var order = await db.PayOsOrders.AsNoTracking().Include(x => x.Lines)
            .Where(x => x.DossierId == dossierId && x.Purpose == purpose)
            .OrderByDescending(x => x.CreatedAt).FirstOrDefaultAsync(ct);
        return order is null ? null : ToRecord(order);
    }

    private static TreatmentPayOsOrder ToRecord(PayOsOrder order) => new(order.Id, order.Purpose, order.ActorId,
        order.OrderCode, order.AmountVnd, order.PaymentLinkId, order.QrCode, order.BankBin, order.AccountNumber,
        order.AccountName, order.ExpiresAt,
        order.Lines.Where(x => x.ActivityId != null).OrderBy(x => x.ActivityId)
            .Select(x => new TreatmentPaymentInput(x.ActivityId!.Value, x.AmountVnd)).ToArray(),
        order.Lines.Where(x => x.LabOrderId != null).OrderBy(x => x.LabOrderId)
            .Select(x => new TreatmentLabAllocation(x.LabOrderId!.Value, x.AmountVnd)).ToArray());
}

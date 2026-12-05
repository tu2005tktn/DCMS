using DCMS.Application.Common;
using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using DCMS.Application.Features.Authentication;
using DCMS.Domain.Features.Accounts;
using DCMS.Domain.Features.Finance;
using DCMS.Infrastructure.Features.Finance;
using DCMS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DCMS.Api.Features.Finance;

public sealed record CreateTreatmentPayOsOrder(Guid RequestKey, IReadOnlyList<TreatmentPaymentInput>? Lines, long? AmountVnd, IReadOnlyList<TreatmentLabAllocation>? LabLines);
public sealed record TreatmentPayOsOrder(Guid Id, string Purpose, int ActorId, long OrderCode, long AmountVnd,
    string PaymentLinkId, string QrCode, string BankBin, string AccountNumber, string AccountName,
    DateTimeOffset ExpiresAt, IReadOnlyList<TreatmentPaymentInput> Lines,
    IReadOnlyList<TreatmentLabAllocation> LabLines);
public sealed record TreatmentPayOsOrderState(TreatmentPayOsOrder Order, string Status, TreatmentPaymentContext? Context);

public static class TreatmentPayOsEndpoints
{
    // The owner, or staff in an access group holding the grant; unassigned staff keep the owner-only behavior.
    private static bool Owner(HttpContext context, string permission = "finance.payments.create") => context.Items["CurrentUser"] is CurrentUser user
        && (user.EffectiveRoles.Contains(AccountRoles.ClinicOwner) || user.AccessAssigned && user.Permissions.Contains(permission));

    public static void MapWebhook(IEndpointRouteBuilder endpoints) => endpoints.MapPost("/api/payments/payos/webhook",
        async (JsonElement body, DcmsDbContext db, TreatmentPayOsGateway gateway, CancellationToken ct) =>
        {
            if (!body.TryGetProperty("data", out var data)
                || !body.TryGetProperty("signature", out var signature)
                || !gateway.VerifyWebhook(data, signature.GetString())) return Results.BadRequest();
            if (!data.TryGetProperty("orderCode", out var code) || !code.TryGetInt64(out var orderCode))
                return Results.BadRequest();
            var order = await db.PayOsOrders.AsNoTracking().Include(x => x.Lines)
                .SingleOrDefaultAsync(x => x.OrderCode == orderCode, ct);
            if (order is null) return Results.Ok(); // payOS sends a signed sample while configuring the webhook.
            return await Settle(ToRecord(order), order.DossierId, db, gateway, ct);
        }).AllowAnonymous();

    public static void Map(RouteGroupBuilder group)
    {
        group.MapPost("/payos-orders", (HttpContext http, Guid dossierId, CreateTreatmentPayOsOrder request,
            DcmsDbContext db, TreatmentPayOsGateway gateway, CancellationToken ct) =>
            Create(http, dossierId, request, "Treatment", db, gateway, ct));
        group.MapPost("/advance-payos-orders", (HttpContext http, Guid dossierId, CreateTreatmentPayOsOrder request,
            DcmsDbContext db, TreatmentPayOsGateway gateway, CancellationToken ct) =>
            Create(http, dossierId, request, "Advance", db, gateway, ct));
        group.MapGet("/payos-orders/active", (HttpContext http, Guid dossierId, DcmsDbContext db, TreatmentPayOsGateway gateway,
            CancellationToken ct) => Active(http, dossierId, "Treatment", db, gateway, ct));
        group.MapGet("/advance-payos-orders/active", (HttpContext http, Guid dossierId, DcmsDbContext db, TreatmentPayOsGateway gateway,
            CancellationToken ct) => Active(http, dossierId, "Advance", db, gateway, ct));
        group.MapGet("/payos-orders/{orderId:guid}", (HttpContext http, Guid dossierId, Guid orderId,
            DcmsDbContext db, TreatmentPayOsGateway gateway, CancellationToken ct) =>
            Refresh(http, dossierId, orderId, "Treatment", db, gateway, ct));
        group.MapGet("/advance-payos-orders/{orderId:guid}", (HttpContext http, Guid dossierId, Guid orderId,
            DcmsDbContext db, TreatmentPayOsGateway gateway, CancellationToken ct) =>
            Refresh(http, dossierId, orderId, "Advance", db, gateway, ct));
        group.MapPost("/payos-orders/{orderId:guid}/cancel", (HttpContext http, Guid dossierId, Guid orderId,
            DcmsDbContext db, TreatmentPayOsGateway gateway, CancellationToken ct) =>
            Cancel(http, dossierId, orderId, "Treatment", db, gateway, ct));
        group.MapPost("/advance-payos-orders/{orderId:guid}/cancel", (HttpContext http, Guid dossierId, Guid orderId,
            DcmsDbContext db, TreatmentPayOsGateway gateway, CancellationToken ct) =>
            Cancel(http, dossierId, orderId, "Advance", db, gateway, ct));
        group.MapPost("/advances", async (HttpContext http, Guid dossierId, CreateTreatmentPayOsOrder request,
            DcmsDbContext db, CancellationToken ct) =>
        {
            if (!Owner(http)) return Results.Forbid();
            if (request.RequestKey == Guid.Empty || request.AmountVnd is null or <= 0 or > 1_000_000_000_000L)
                return Results.BadRequest(SystemMessages.Get("MSG96"));
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            await LockDossier(db, dossierId, ct);
            var context = await TreatmentPaymentEndpoints.ContextAsync(db, dossierId, ct);
            if (context is null) return Results.NotFound();
            if (context.EstimatedTotalVnd > 0 && request.AmountVnd.Value > context.MaxAdvanceVnd)
                return Results.BadRequest(new
                {
                    code = "MSG96",
                    message = $"Số tiền cọc không được vượt quá tổng dự toán còn lại ({context.MaxAdvanceVnd:N0} đ)."
                });
            var old = await TreatmentPaymentEndpoints.FindByRequestKeyAsync(db, request.RequestKey, ct);
            if (old is not null)
            {
                if (old.DossierId != dossierId || old.Kind != PaymentKinds.AdvanceReceived
                    || old.Method != PaymentMethods.Cash || old.AmountVnd != request.AmountVnd)
                    return Results.Conflict(SystemMessages.Get("MSG113"));
                await transaction.CommitAsync(ct);
                return Results.Ok(context);
            }
            var labLines = TreatmentPaymentEndpoints.AllocateAdvanceToLab(context, request.AmountVnd.Value);
            db.Payments.Add(new Payment
            {
                Id = request.RequestKey, RequestKey = request.RequestKey, DossierId = dossierId,
                PatientId = context.PatientId, BranchId = context.BranchId,
                Kind = PaymentKinds.AdvanceReceived, Method = PaymentMethods.Cash, AmountVnd = request.AmountVnd.Value,
                PaidOn = TreatmentPaymentEndpoints.VietnamToday(), RecordedAt = DateTimeOffset.UtcNow,
                ActorId = ((CurrentUser)http.Items["CurrentUser"]!).Id,
                ReceiptNo = await PaymentLedger.NextReceiptNoAsync(db, context.BranchId, ct),
                // The deposit's share taken at once for lab fees still unpaid under the 30% rule.
                Allocations = TreatmentPaymentEndpoints.Allocations([], labLines)
            });
            if (!await TreatmentPaymentEndpoints.TrySaveAsync(db, ct)) return Results.Conflict(SystemMessages.Get("MSG113"));
            var updated = await TreatmentPaymentEndpoints.ContextAsync(db, dossierId, ct);
            await transaction.CommitAsync(ct);
            return Results.Ok(updated);
        });
    }

    private static async Task<IResult> Create(HttpContext http, Guid dossierId, CreateTreatmentPayOsOrder request,
        string purpose, DcmsDbContext db, TreatmentPayOsGateway gateway, CancellationToken ct)
    {
        if (!Owner(http)) return Results.Forbid();
        if (!gateway.Configured) return Results.Json(new { code = "MSG90",
            message = "Chưa cấu hình khóa chuyển khoản trên máy chủ." }, statusCode: 503);
        if (request.RequestKey == Guid.Empty) return Results.BadRequest(SystemMessages.Get("MSG100"));
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await LockDossier(db, dossierId, ct);
        var context = await TreatmentPaymentEndpoints.ContextAsync(db, dossierId, ct);
        if (context is null) return Results.NotFound();
        var old = await ReadOrder(db, request.RequestKey, dossierId, ct);
        if (old is not null)
        {
            if (old.Purpose != purpose || old.AmountVnd != (purpose == "Advance" ? request.AmountVnd : (request.Lines?.Sum(x => x.AmountVnd) ?? 0) + (request.LabLines?.Sum(x => x.AmountVnd) ?? 0))
                || !SameLines(old.Lines, request.Lines ?? [])
                || (purpose == "Treatment" && !SameLabLines(old.LabLines ?? [], request.LabLines ?? []))) return Results.Conflict(SystemMessages.Get("MSG113"));
            await transaction.CommitAsync(ct);
            return Results.Ok(new TreatmentPayOsOrderState(old, "PENDING", context));
        }
        // The key already names an order of another dossier: refuse before asking payOS for a new QR link.
        if (await db.PayOsOrders.AnyAsync(x => x.Id == request.RequestKey, ct)) return Results.Conflict(SystemMessages.Get("MSG113"));
        var active = await LatestOrder(db, dossierId, purpose, ct);
        if (active is not null && active.ExpiresAt > DateTimeOffset.UtcNow
            && !await Settled(db, active.Id, ct) && !await Cancelled(db, active.Id, ct))
            return Results.Conflict(SystemMessages.Get("MSG112"));
        var lines = purpose == "Treatment" ? request.Lines?.ToArray() ?? [] : [];
        var labLines = purpose == "Treatment" ? request.LabLines?.ToArray() ?? [] :
            TreatmentPaymentEndpoints.AllocateAdvanceToLab(context, request.AmountVnd ?? 0);
        if (purpose == "Treatment" && (lines.Length == 0 && labLines.Length == 0 || lines.Any(x => x.AmountVnd <= 0)
            || lines.Select(x => x.ActivityId).Distinct().Count() != lines.Length
            || lines.Any(x => context.Lines.All(y => y.ActivityId != x.ActivityId || y.DueVnd < x.AmountVnd))))
            return Results.Conflict(SystemMessages.Get("MSG103"));
        if (purpose == "Treatment" && !TreatmentPaymentEndpoints.ValidateLabPayment(context, lines, labLines))
            return Results.Conflict(SystemMessages.Get("MSG104"));
        long amount;
        try { amount = purpose == "Advance" ? request.AmountVnd ?? 0 : checked(lines.Sum(x => x.AmountVnd) + labLines.Sum(x => x.AmountVnd)); }
        catch (OverflowException) { return Results.BadRequest(SystemMessages.Get("MSG94")); }
        if (amount <= 0 || amount > 1_000_000_000_000L) return Results.BadRequest(SystemMessages.Get("MSG94"));
        if (purpose == "Advance" && context.EstimatedTotalVnd > 0 && amount > context.MaxAdvanceVnd)
            return Results.BadRequest(new
            {
                code = "MSG96",
                message = $"Số tiền cọc không được vượt quá tổng dự toán còn lại ({context.MaxAdvanceVnd:N0} đ)."
            });
        // Keep orderCode below JavaScript's safe integer limit used by payOS clients.
        var orderCode = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000L + RandomNumberGenerator.GetInt32(1_000);
        TreatmentPayOsLink link;
        try { link = await gateway.CreateAsync(orderCode, amount, ct); }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException)
        { return Results.Json(new { code = "MSG91",
            message = "Không tạo được mã QR chuyển khoản. Kiểm tra kết nối PayOS của máy chủ rồi thử lại." }, statusCode: 503); }
        var entity = new PayOsOrder
        {
            Id = request.RequestKey, DossierId = dossierId, PatientId = context.PatientId, BranchId = context.BranchId,
            Purpose = purpose, ActorId = ((CurrentUser)http.Items["CurrentUser"]!).Id, OrderCode = orderCode,
            AmountVnd = amount, PaymentLinkId = link.PaymentLinkId, QrCode = link.QrCode, BankBin = link.BankBin,
            AccountNumber = link.AccountNumber, AccountName = link.AccountName, CreatedAt = DateTimeOffset.UtcNow,
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(30),
            Lines = lines.Select(x => new PayOsOrderLine { ActivityId = x.ActivityId, AmountVnd = x.AmountVnd })
                .Concat(labLines.Select(x => new PayOsOrderLine { LabOrderId = x.LabOrderId, AmountVnd = x.AmountVnd }))
                .ToList()
        };
        db.PayOsOrders.Add(entity);
        if (!await TreatmentPaymentEndpoints.TrySaveAsync(db, ct)) return Results.Conflict(SystemMessages.Get("MSG113"));
        var order = ToRecord(entity);
        await transaction.CommitAsync(ct);
        return Results.Ok(new TreatmentPayOsOrderState(order, "PENDING", context));
    }

    private static async Task<IResult> Active(HttpContext http, Guid dossierId, string purpose,
        DcmsDbContext db, TreatmentPayOsGateway gateway, CancellationToken ct)
    {
        if (!Owner(http, "finance.read")) return Results.Forbid();
        var order = await LatestOrder(db, dossierId, purpose, ct);
        if (order is null || order.ExpiresAt <= DateTimeOffset.UtcNow
            || await Settled(db, order.Id, ct) || await Cancelled(db, order.Id, ct))
            return Results.Ok((TreatmentPayOsOrderState?)null);
        return await Refresh(http, dossierId, order.Id, purpose, db, gateway, ct);
    }

    private static async Task<IResult> Cancel(HttpContext http, Guid dossierId, Guid orderId, string purpose,
        DcmsDbContext db, TreatmentPayOsGateway gateway, CancellationToken ct)
    {
        if (!Owner(http)) return Results.Forbid();
        var order = await ReadOrder(db, orderId, dossierId, ct);
        if (order is null || order.Purpose != purpose) return Results.NotFound();
        var context = await TreatmentPaymentEndpoints.ContextAsync(db, dossierId, ct);
        if (context is null) return Results.NotFound();
        if (await Settled(db, orderId, ct)) return Results.Ok(new TreatmentPayOsOrderState(order, "PAID", context));
        if (await Cancelled(db, orderId, ct)) return Results.Ok(new TreatmentPayOsOrderState(order, "CANCELLED", context));
        try
        {
            var remote = await gateway.GetAsync(order.OrderCode, ct);
            if (remote.Status == "PAID") return await Settle(order, dossierId, db, gateway, ct);
        }
        catch { /* Proceed to cancel if status check fails. */ }
        await gateway.CancelAsync(order.OrderCode, ct);
        // Cancelling twice keeps the first cancellation.
        var now = DateTimeOffset.UtcNow;
        var actor = ((CurrentUser)http.Items["CurrentUser"]!).Id;
        await db.PayOsOrders.Where(x => x.Id == orderId && x.CancelledAt == null)
            .ExecuteUpdateAsync(x => x.SetProperty(o => o.CancelledAt, now).SetProperty(o => o.CancelledBy, actor), ct);
        return Results.Ok(new TreatmentPayOsOrderState(order, "CANCELLED", context));
    }

    private static async Task<IResult> Refresh(HttpContext http, Guid dossierId, Guid orderId, string purpose,
        DcmsDbContext db, TreatmentPayOsGateway gateway, CancellationToken ct)
    {
        if (!Owner(http, "finance.read")) return Results.Forbid();
        var order = await ReadOrder(db, orderId, dossierId, ct);
        if (order is null || order.Purpose != purpose) return Results.NotFound();
        return await Settle(order, dossierId, db, gateway, ct);
    }

    internal static async Task<IResult> Settle(TreatmentPayOsOrder order, Guid dossierId,
        DcmsDbContext db, TreatmentPayOsGateway gateway, CancellationToken ct)
    {
        var orderId = order.Id;
        var purpose = order.Purpose;
        var context = await TreatmentPaymentEndpoints.ContextAsync(db, dossierId, ct);
        if (context is null) return Results.NotFound();
        if (await Settled(db, orderId, ct)) return Results.Ok(new TreatmentPayOsOrderState(order, "PAID", context));
        TreatmentPayOsStatus remote;
        try { remote = await gateway.GetAsync(order.OrderCode, ct); }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException or InvalidOperationException)
        { return Results.Json(new { code = "MSG92",
            message = "Không tra cứu được chuyển khoản. Vui lòng thử lại." }, statusCode: 503); }
        if (remote.OrderCode != order.OrderCode || remote.PaymentLinkId != order.PaymentLinkId
            || remote.Amount != order.AmountVnd) return Results.Ok(new TreatmentPayOsOrderState(order, "REVIEW", context));
        if (!string.Equals(remote.Status, "PAID", StringComparison.OrdinalIgnoreCase))
            return Results.Ok(new TreatmentPayOsOrderState(order, remote.Status.ToUpperInvariant(), context));
        if (remote.AmountPaid < order.AmountVnd) return Results.Ok(new TreatmentPayOsOrderState(order, "REVIEW", context));
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await LockDossier(db, dossierId, ct);
        context = await TreatmentPaymentEndpoints.ContextAsync(db, dossierId, ct);
        if (context is null) return Results.NotFound();
        if (!await Settled(db, orderId, ct))
        {
            if (purpose == "Treatment" && order.Lines.Any(x => context.Lines.All(y => y.ActivityId != x.ActivityId || y.DueVnd < x.AmountVnd)))
                return Results.Ok(new TreatmentPayOsOrderState(order, "REVIEW", context));
            var labLines = order.LabLines ?? [];
            if (purpose == "Treatment" && !TreatmentPaymentEndpoints.ValidateLabPayment(context, order.Lines, labLines)) return Results.Ok(new TreatmentPayOsOrderState(order, "REVIEW", context));
            if (purpose == "Advance" && labLines.Any(x => context.LabFees.All(lab =>
                lab.LabOrderId != x.LabOrderId || x.AmountVnd > lab.DueVnd)))
                return Results.Ok(new TreatmentPayOsOrderState(order, "REVIEW", context));
            db.Payments.Add(new Payment
            {
                DossierId = dossierId, PatientId = context.PatientId, BranchId = context.BranchId,
                Kind = purpose == "Treatment" ? PaymentKinds.TreatmentPayment : PaymentKinds.AdvanceReceived,
                Method = PaymentMethods.Transfer, AmountVnd = order.AmountVnd, PaidOn = TreatmentPaymentEndpoints.VietnamToday(),
                RecordedAt = DateTimeOffset.UtcNow, ActorId = order.ActorId, PayOsOrderId = orderId,
                ReceiptNo = await PaymentLedger.NextReceiptNoAsync(db, context.BranchId, ct),
                Allocations = TreatmentPaymentEndpoints.Allocations(purpose == "Treatment" ? order.Lines : [], labLines)
            });
            // The webhook and the reconcile worker may settle the same order at once; the second one finds it paid.
            if (!await TreatmentPaymentEndpoints.TrySaveAsync(db, ct))
            {
                await transaction.RollbackAsync(ct);
                return Results.Ok(new TreatmentPayOsOrderState(order, "PAID",
                    await TreatmentPaymentEndpoints.ContextAsync(db, dossierId, ct)));
            }
            context = await TreatmentPaymentEndpoints.ContextAsync(db, dossierId, ct);
        }
        await transaction.CommitAsync(ct);
        return Results.Ok(new TreatmentPayOsOrderState(order, "PAID", context));
    }

    private static bool SameLabLines(IReadOnlyList<TreatmentLabAllocation> a, IReadOnlyList<TreatmentLabAllocation> b) =>
        a.OrderBy(x => x.LabOrderId).SequenceEqual(b.OrderBy(x => x.LabOrderId));

    private static bool SameLines(IReadOnlyList<TreatmentPaymentInput> a, IReadOnlyList<TreatmentPaymentInput> b) =>
        a.OrderBy(x => x.ActivityId).SequenceEqual(b.OrderBy(x => x.ActivityId));

    private static Task LockDossier(DcmsDbContext db, Guid dossierId, CancellationToken ct) =>
        TreatmentPaymentEndpoints.LockDossierAsync(db, dossierId, ct);

    private static Task<bool> Settled(DcmsDbContext db, Guid orderId, CancellationToken ct) =>
        db.Payments.AnyAsync(x => x.PayOsOrderId == orderId, ct);

    private static Task<bool> Cancelled(DcmsDbContext db, Guid orderId, CancellationToken ct) =>
        db.PayOsOrders.AnyAsync(x => x.Id == orderId && x.CancelledAt != null, ct);

    private static async Task<TreatmentPayOsOrder?> ReadOrder(DcmsDbContext db, Guid orderId, Guid dossierId, CancellationToken ct)
    {
        var order = await db.PayOsOrders.AsNoTracking().Include(x => x.Lines)
            .SingleOrDefaultAsync(x => x.Id == orderId && x.DossierId == dossierId, ct);
        return order is null ? null : ToRecord(order);
    }

    private static async Task<TreatmentPayOsOrder?> LatestOrder(DcmsDbContext db, Guid dossierId, string purpose, CancellationToken ct)
    {
        var order = await db.PayOsOrders.AsNoTracking().Include(x => x.Lines)
            .Where(x => x.DossierId == dossierId && x.Purpose == purpose)
            .OrderByDescending(x => x.CreatedAt).FirstOrDefaultAsync(ct);
        return order is null ? null : ToRecord(order);
    }

    internal static TreatmentPayOsOrder ToRecord(PayOsOrder order) => new(order.Id, order.Purpose, order.ActorId,
        order.OrderCode, order.AmountVnd, order.PaymentLinkId, order.QrCode, order.BankBin, order.AccountNumber,
        order.AccountName, order.ExpiresAt,
        order.Lines.Where(x => x.ActivityId != null).OrderBy(x => x.ActivityId)
            .Select(x => new TreatmentPaymentInput(x.ActivityId!.Value, x.AmountVnd)).ToArray(),
        order.Lines.Where(x => x.LabOrderId != null).OrderBy(x => x.LabOrderId)
            .Select(x => new TreatmentLabAllocation(x.LabOrderId!.Value, x.AmountVnd)).ToArray());
}

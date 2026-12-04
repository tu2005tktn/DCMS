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

internal sealed class PendingTreatmentPayOsRow
{
    public string Target { get; set; } = "";
    public string Payload { get; set; } = "";
}

public sealed class TreatmentPayOsService(
    DcmsDbContext db,
    ITreatmentPayOsGateway gateway,
    ILogger<TreatmentPayOsService> logger) : ITreatmentPayOsService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private static BusinessException Forbidden() => new(403, SystemMessages.Get("MSG05"));
    private static BusinessException Bad(string code, string? message = null) =>
        new(400, message is null ? SystemMessages.Get(code) : new SystemMessage(code, message));
    private static BusinessException Conflict(string code) => new(409, SystemMessages.Get(code));

    public async Task<TreatmentPaymentContext?> RecordAdvanceCashAsync(CurrentUser? user, Guid dossierId,
        CreateTreatmentPayOsOrder request, CancellationToken ct)
    {
        if (!TreatmentPaymentService.HasPermission(user)) throw Forbidden();
        if (request.RequestKey == Guid.Empty || request.AmountVnd is null or <= 0 or > 1_000_000_000_000L)
            throw Bad("MSG96");

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await LockDossierAsync(dossierId, ct);
        var context = await TreatmentPaymentService.ContextAsync(db, dossierId, ct);
        if (context is null) return null;

        if (context.EstimatedTotalVnd > 0 && request.AmountVnd.Value > context.MaxAdvanceVnd)
            throw Bad("MSG96", $"Số tiền cọc không được vượt quá tổng dự toán còn lại ({context.MaxAdvanceVnd:N0} đ).");

        var old = await LedgerPayloadAsync(request.RequestKey, ct);
        var labLines = TreatmentPaymentService.AllocateAdvanceToLab(context, request.AmountVnd.Value);
        var payload = JsonSerializer.Serialize(new
        {
            kind = FinanceLedgerActions.AdvanceCash,
            method = "Cash",
            amountVnd = request.AmountVnd,
            labLines
        }, JsonOptions);
        if (old is not null)
        {
            using var previous = JsonDocument.Parse(old);
            if (previous.RootElement.GetProperty("kind").GetString() != FinanceLedgerActions.AdvanceCash
                || previous.RootElement.GetProperty("amountVnd").GetInt64() != request.AmountVnd)
                throw Conflict("MSG113");
            await transaction.CommitAsync(ct);
            return context;
        }

        await InsertLedgerAsync(request.RequestKey, FinanceLedgerActions.AdvanceCash, user!.Id, context, payload, ct);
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
        await LockDossierAsync(dossierId, ct);
        var context = await TreatmentPaymentService.ContextAsync(db, dossierId, ct);
        if (context is null) return null;

        var old = await ReadOrderAsync(request.RequestKey, dossierId, ct);
        if (old is not null)
        {
            if (old.Purpose != purpose
                || old.AmountVnd != (purpose == "Advance"
                    ? request.AmountVnd
                    : (request.Lines?.Sum(x => x.AmountVnd) ?? 0) + (request.LabLines?.Sum(x => x.AmountVnd) ?? 0))
                || !SameLines(old.Lines, request.Lines ?? [])
                || (purpose == "Treatment" && !SameLabLines(old.LabLines ?? [], request.LabLines ?? [])))
                throw Conflict("MSG113");
            await transaction.CommitAsync(ct);
            return new TreatmentPayOsOrderState(old, "PENDING", context);
        }

        var active = await LatestOrderAsync(dossierId, purpose, ct);
        if (active is not null && active.ExpiresAt > DateTimeOffset.UtcNow
            && !await SettledAsync(active.Id, ct) && !await CancelledAsync(active.Id, ct))
            throw Conflict("MSG112");

        var lines = purpose == "Treatment" ? request.Lines?.ToArray() ?? [] : [];
        var labLines = purpose == "Treatment"
            ? request.LabLines?.ToArray() ?? []
            : TreatmentPaymentService.AllocateAdvanceToLab(context, request.AmountVnd ?? 0);
        if (purpose == "Treatment" && (lines.Length == 0 && labLines.Length == 0 || lines.Any(x => x.AmountVnd <= 0)
            || lines.Select(x => x.ActivityId).Distinct().Count() != lines.Length
            || lines.Any(x => context.Lines.All(y => y.ActivityId != x.ActivityId || y.DueVnd < x.AmountVnd))))
            throw Conflict("MSG103");
        if (purpose == "Treatment" && !TreatmentPaymentService.ValidateLabPayment(context, lines, labLines))
            throw Conflict("MSG104");

        long amount;
        try { amount = purpose == "Advance" ? request.AmountVnd ?? 0 : checked(lines.Sum(x => x.AmountVnd) + labLines.Sum(x => x.AmountVnd)); }
        catch (OverflowException) { throw Bad("MSG94"); }
        if (amount <= 0 || amount > 1_000_000_000_000L) throw Bad("MSG94");
        if (purpose == "Advance" && context.EstimatedTotalVnd > 0 && amount > context.MaxAdvanceVnd)
            throw Bad("MSG96", $"Số tiền cọc không được vượt quá tổng dự toán còn lại ({context.MaxAdvanceVnd:N0} đ).");

        // Keep orderCode below JavaScript's safe integer limit used by payOS clients.
        var orderCode = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000L + RandomNumberGenerator.GetInt32(1_000);
        TreatmentPayOsLink link;
        try { link = await gateway.CreateAsync(orderCode, amount, ct); }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException)
        {
            throw new BusinessException(503, new SystemMessage("MSG91",
                "Không tạo được mã QR chuyển khoản. Kiểm tra kết nối PayOS của máy chủ rồi thử lại."));
        }

        var order = new TreatmentPayOsOrder(request.RequestKey, purpose, user!.Id,
            orderCode, amount, link.PaymentLinkId,
            link.QrCode, link.BankBin, link.AccountNumber, link.AccountName,
            DateTimeOffset.UtcNow.AddMinutes(30), lines, labLines);
        var payload = JsonSerializer.Serialize(order, JsonOptions);
        var count = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "AUDIT_LOG" ("StorageId", "AuditType", "Action", "ActorId", "At", "PatientId", "BranchId", "Target", "PayloadJson")
            VALUES ({order.Id}, 'FinancePayOsOrder', {purpose}, {user.Id},
                {DateTimeOffset.UtcNow}, {context.PatientId}, {context.BranchId}, {dossierId.ToString()}, {payload}::jsonb)
            ON CONFLICT ("StorageId") DO NOTHING
            """, ct);
        if (count != 1) throw Conflict("MSG113");
        await transaction.CommitAsync(ct);
        return new TreatmentPayOsOrderState(order, "PENDING", context);
    }

    public async Task<TreatmentPayOsOrderState?> GetActiveOrderAsync(CurrentUser? user, Guid dossierId,
        string purpose, CancellationToken ct)
    {
        if (!TreatmentPaymentService.HasPermission(user, "finance.read")) throw Forbidden();
        var order = await LatestOrderAsync(dossierId, purpose, ct);
        if (order is null || order.ExpiresAt <= DateTimeOffset.UtcNow
            || await SettledAsync(order.Id, ct) || await CancelledAsync(order.Id, ct))
            return null;
        return await RefreshOrderAsync(user, dossierId, order.Id, purpose, ct);
    }

    public async Task<TreatmentPayOsOrderState?> RefreshOrderAsync(CurrentUser? user, Guid dossierId, Guid orderId,
        string purpose, CancellationToken ct)
    {
        if (!TreatmentPaymentService.HasPermission(user, "finance.read")) throw Forbidden();
        var order = await ReadOrderAsync(orderId, dossierId, ct);
        if (order is null || order.Purpose != purpose) return null;
        return await SettleAsync(order, dossierId, ct);
    }

    public async Task<TreatmentPayOsOrderState?> CancelOrderAsync(CurrentUser? user, Guid dossierId, Guid orderId,
        string purpose, CancellationToken ct)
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
            if (string.Equals(remote.Status, "PAID", StringComparison.OrdinalIgnoreCase))
                return await SettleAsync(order, dossierId, ct);
        }
        catch { /* Proceed to cancel if status check fails. */ }

        await gateway.CancelAsync(order.OrderCode, ct);
        var payload = JsonSerializer.Serialize(new { orderId, purpose }, JsonOptions);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "AUDIT_LOG" ("StorageId", "AuditType", "Action", "ActorId", "At", "PatientId", "BranchId", "Target", "PayloadJson")
            VALUES ({Guid.NewGuid()}, 'FinancePayOsCancelled', {purpose}, {user!.Id},
                {DateTimeOffset.UtcNow}, {context.PatientId}, {context.BranchId}, {dossierId.ToString()}, {payload}::jsonb)
            """, ct);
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

        var order = await FindByCodeAsync(orderCode, ct);
        if (order is null) return new PayOsWebhookOutcome(true, null); // payOS sends a signed sample while configuring the webhook.
        var state = await SettleAsync(order, await OrderDossierAsync(order.Id, ct), ct);
        return new PayOsWebhookOutcome(true, state);
    }

    public async Task ReconcilePendingOrdersAsync(CancellationToken ct)
    {
        if (!gateway.Configured) return;
        var cutoff = DateTimeOffset.UtcNow.AddHours(-2);
        var pending = await db.Database.SqlQuery<PendingTreatmentPayOsRow>($"""
            SELECT orders."Target" AS "Target", orders."PayloadJson"::text AS "Payload"
            FROM "AUDIT_LOG" orders
            WHERE orders."AuditType" = 'FinancePayOsOrder' AND orders."At" >= {cutoff}
              AND (orders."PayloadJson"->>'expiresAt')::timestamptz > now() - interval '30 minutes'
              AND NOT EXISTS (SELECT 1 FROM "AUDIT_LOG" ledger
                  WHERE ledger."AuditType" = 'FinanceLedger'
                    AND ledger."Action" IN ('TreatmentTransferPayment', 'AdvanceTransfer')
                    AND ledger."PayloadJson"->>'orderId' = orders."StorageId"::text)
            ORDER BY orders."At" DESC LIMIT 20
            """).ToArrayAsync(ct);

        foreach (var row in pending)
        {
            if (!Guid.TryParse(row.Target, out var dossierId)) continue;
            var order = JsonSerializer.Deserialize<TreatmentPayOsOrder>(row.Payload, JsonOptions);
            if (order is null) continue;
            // A query to payOS is authoritative. PENDING never changes the ledger.
            try
            {
                await SettleAsync(order, dossierId, ct);
            }
            catch (BusinessException ex) when (ex.Status == 503)
            {
                logger.LogWarning(ex, "PayOS lookup failed during reconciliation for order {OrderId}.", order.Id);
            }
        }
    }

    private async Task<TreatmentPayOsOrderState?> SettleAsync(TreatmentPayOsOrder order, Guid dossierId, CancellationToken ct)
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
            throw new BusinessException(503, new SystemMessage("MSG92",
                "Không tra cứu được chuyển khoản. Vui lòng thử lại."));
        }

        if (remote.OrderCode != order.OrderCode || remote.PaymentLinkId != order.PaymentLinkId
            || remote.Amount != order.AmountVnd) return new TreatmentPayOsOrderState(order, "REVIEW", context);
        if (!string.Equals(remote.Status, "PAID", StringComparison.OrdinalIgnoreCase))
            return new TreatmentPayOsOrderState(order, remote.Status.ToUpperInvariant(), context);
        if (remote.AmountPaid < order.AmountVnd) return new TreatmentPayOsOrderState(order, "REVIEW", context);

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await LockDossierAsync(dossierId, ct);
        context = await TreatmentPaymentService.ContextAsync(db, dossierId, ct);
        if (context is null) return null;
        if (!await SettledAsync(orderId, ct))
        {
            if (purpose == "Treatment" && order.Lines.Any(x => context.Lines.All(y => y.ActivityId != x.ActivityId || y.DueVnd < x.AmountVnd)))
                return new TreatmentPayOsOrderState(order, "REVIEW", context);
            var labLines = order.LabLines ?? [];
            if (purpose == "Treatment" && !TreatmentPaymentService.ValidateLabPayment(context, order.Lines, labLines))
                return new TreatmentPayOsOrderState(order, "REVIEW", context);
            if (purpose == "Advance" && labLines.Any(x => context.LabFees.All(lab =>
                lab.LabOrderId != x.LabOrderId || x.AmountVnd > lab.DueVnd)))
                return new TreatmentPayOsOrderState(order, "REVIEW", context);

            var action = purpose == "Treatment"
                ? FinanceLedgerActions.TreatmentTransferPayment
                : FinanceLedgerActions.AdvanceTransfer;
            var payload = purpose == "Treatment"
                ? JsonSerializer.Serialize(new { kind = action, method = "Transfer", orderId, lines = order.Lines, labLines }, JsonOptions)
                : JsonSerializer.Serialize(new { kind = action, method = "Transfer", orderId, amountVnd = order.AmountVnd, labLines }, JsonOptions);
            await InsertLedgerAsync(Guid.NewGuid(), action, order.ActorId, context, payload, ct);
            context = await TreatmentPaymentService.ContextAsync(db, dossierId, ct);
        }
        await transaction.CommitAsync(ct);
        return new TreatmentPayOsOrderState(order, "PAID", context);
    }

    private static bool SameLabLines(IReadOnlyList<TreatmentLabAllocation> a, IReadOnlyList<TreatmentLabAllocation> b) =>
        a.OrderBy(x => x.LabOrderId).SequenceEqual(b.OrderBy(x => x.LabOrderId));

    private static bool SameLines(IReadOnlyList<TreatmentPaymentInput> a, IReadOnlyList<TreatmentPaymentInput> b) =>
        a.OrderBy(x => x.ActivityId).SequenceEqual(b.OrderBy(x => x.ActivityId));

    private Task LockDossierAsync(Guid dossierId, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"TREATMENT_DOSSIER\" WHERE \"Id\" = {dossierId} FOR UPDATE", ct);

    private Task<string?> LedgerPayloadAsync(Guid key, CancellationToken ct) =>
        db.Database.SqlQuery<string>($"SELECT \"PayloadJson\"::text AS \"Value\" FROM \"AUDIT_LOG\" WHERE \"StorageId\" = {key} AND \"AuditType\" = 'FinanceLedger'")
            .SingleOrDefaultAsync(ct);

    private Task<bool> SettledAsync(Guid orderId, CancellationToken ct) =>
        db.Database.SqlQuery<int>($"""
            SELECT 1 AS "Value" FROM "AUDIT_LOG" WHERE "AuditType" = 'FinanceLedger'
              AND "Action" IN ('TreatmentTransferPayment', 'AdvanceTransfer')
              AND "PayloadJson"->>'orderId' = {orderId.ToString()} LIMIT 1
            """).AnyAsync(ct);

    private Task<bool> CancelledAsync(Guid orderId, CancellationToken ct) =>
        db.Database.SqlQuery<int>($"""
            SELECT 1 AS "Value" FROM "AUDIT_LOG" WHERE "AuditType" = 'FinancePayOsCancelled'
              AND "PayloadJson"->>'orderId' = {orderId.ToString()} LIMIT 1
            """).AnyAsync(ct);

    private async Task<TreatmentPayOsOrder?> ReadOrderAsync(Guid orderId, Guid dossierId, CancellationToken ct)
    {
        var json = await db.Database.SqlQuery<string>($"""
            SELECT "PayloadJson"::text AS "Value" FROM "AUDIT_LOG" WHERE "StorageId" = {orderId}
              AND "AuditType" = 'FinancePayOsOrder' AND "Target" = {dossierId.ToString()}
            """).SingleOrDefaultAsync(ct);
        return json is null ? null : JsonSerializer.Deserialize<TreatmentPayOsOrder>(json, JsonOptions);
    }

    private async Task<TreatmentPayOsOrder?> LatestOrderAsync(Guid dossierId, string purpose, CancellationToken ct)
    {
        var json = await db.Database.SqlQuery<string>($"""
            SELECT "PayloadJson"::text AS "Value" FROM "AUDIT_LOG"
            WHERE "AuditType" = 'FinancePayOsOrder' AND "Action" = {purpose}
              AND "Target" = {dossierId.ToString()} ORDER BY "At" DESC LIMIT 1
            """).SingleOrDefaultAsync(ct);
        return json is null ? null : JsonSerializer.Deserialize<TreatmentPayOsOrder>(json, JsonOptions);
    }

    private async Task<TreatmentPayOsOrder?> FindByCodeAsync(long code, CancellationToken ct)
    {
        var json = await db.Database.SqlQuery<string>($"""
            SELECT "PayloadJson"::text AS "Value" FROM "AUDIT_LOG"
            WHERE "AuditType" = 'FinancePayOsOrder' AND "PayloadJson"->>'orderCode' = {code.ToString()}
            LIMIT 1
            """).SingleOrDefaultAsync(ct);
        return json is null ? null : JsonSerializer.Deserialize<TreatmentPayOsOrder>(json, JsonOptions);
    }

    private async Task<Guid> OrderDossierAsync(Guid orderId, CancellationToken ct)
    {
        var target = await db.Database.SqlQuery<string>($"""
            SELECT "Target" AS "Value" FROM "AUDIT_LOG" WHERE "StorageId" = {orderId}
            """).SingleAsync(ct);
        return Guid.Parse(target);
    }

    private Task<int> InsertLedgerAsync(Guid key, string action, int actor,
        TreatmentPaymentContext context, string payload, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "AUDIT_LOG" ("StorageId", "AuditType", "Action", "ActorId", "At", "PatientId", "BranchId", "Target", "PayloadJson")
            VALUES ({key}, 'FinanceLedger', {action}, {actor}, {DateTimeOffset.UtcNow},
                {context.PatientId}, {context.BranchId}, {context.DossierId.ToString()}, {payload}::jsonb)
            """, ct);
}

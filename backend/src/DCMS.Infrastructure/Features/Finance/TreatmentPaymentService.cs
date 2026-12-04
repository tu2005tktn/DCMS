using System.Data;
using System.Text.Json;
using DCMS.Application.Common;
using DCMS.Application.Features.Authentication;
using DCMS.Application.Features.Finance;
using DCMS.Application.Features.Settings;
using DCMS.Application.Features.Treatment;
using DCMS.Domain.Features.Accounts;
using DCMS.Domain.Features.Finance;
using DCMS.Domain.Features.Treatment;
using DCMS.Infrastructure.Features.Treatment;
using DCMS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DCMS.Infrastructure.Features.Finance;

internal sealed class TreatmentPaidRow
{
    public Guid ActivityId { get; set; }
    public long PaidVnd { get; set; }
}

public sealed class TreatmentPaymentService(DcmsDbContext db, ISettingsAccess access) : ITreatmentPaymentService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    // The owner, or staff in an access group holding the grant (ALL-SCREENS-DYNAMIC-PERMISSIONS 19/11/2026);
    // unassigned staff keep the owner-only behavior.
    internal static bool HasPermission(CurrentUser? user, string permission = "finance.payments.create") =>
        user is not null
        && (user.EffectiveRoles.Contains(AccountRoles.ClinicOwner) || user.AccessAssigned && user.Permissions.Contains(permission));

    private static BusinessException Forbidden() => new(403, SystemMessages.Get("MSG05"));
    private static BusinessException Bad(string code) => new(400, SystemMessages.Get(code));
    private static BusinessException Conflict(string code) => new(409, SystemMessages.Get(code));

    public async Task<TreatmentPaymentContext?> GetContextAsync(CurrentUser? user, Guid dossierId, CancellationToken ct)
    {
        if (!HasPermission(user, "finance.read")) throw Forbidden();
        return await ContextAsync(db, dossierId, ct);
    }

    public async Task<TreatmentPaymentContext?> RecordCashPaymentAsync(CurrentUser? user, Guid dossierId,
        RecordTreatmentCashPayment request, CancellationToken ct)
    {
        if (!HasPermission(user)) throw Forbidden();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(
            DateTimeOffset.UtcNow, "Asia/Ho_Chi_Minh").DateTime);
        if (request.RequestKey == Guid.Empty || request.PaidOn > today
            || (request.Lines.Count == 0 && (request.LabLines?.Count ?? 0) == 0)
            || request.Lines.Any(x => x.AmountVnd <= 0)
            || (request.LabLines?.Any(x => x.AmountVnd <= 0) ?? false)
            || (request.LabLines?.Select(x => x.LabOrderId).Distinct().Count() != request.LabLines?.Count)
            || request.Lines.Select(x => x.ActivityId).Distinct().Count() != request.Lines.Count)
            throw Bad("MSG93");

        long total;
        try { total = checked(request.Lines.Sum(x => x.AmountVnd) + (request.LabLines?.Sum(x => x.AmountVnd) ?? 0)); }
        catch (OverflowException) { throw Bad("MSG94"); }
        if (total > 1_000_000_000_000L) throw Bad("MSG95");

        var actor = user!.Id;
        var normalized = request.Lines.OrderBy(x => x.ActivityId).Select(x => new
        {
            activityId = x.ActivityId, amountVnd = x.AmountVnd
        }).ToArray();
        var labLines = request.LabLines?.OrderBy(x => x.LabOrderId).ToArray() ?? [];

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        _ = await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM \"TREATMENT_DOSSIER\" WHERE \"Id\" = {dossierId} FOR UPDATE", ct);
        var current = await ContextAsync(db, dossierId, ct);
        if (current is null) return null;

        var existing = await db.Database.SqlQuery<string>($"""
            SELECT "PayloadJson"::text AS "Value" FROM "AUDIT_LOG"
            WHERE "StorageId" = {request.RequestKey} AND "AuditType" = 'FinanceLedger'
              AND "Target" = {dossierId.ToString()}
            """).SingleOrDefaultAsync(ct);
        if (existing is not null)
        {
            using var previous = JsonDocument.Parse(existing);
            using var proposed = JsonDocument.Parse(JsonSerializer.Serialize(normalized));
            using var proposedLabs = JsonDocument.Parse(JsonSerializer.Serialize(labLines, JsonOptions));
            if (previous.RootElement.GetProperty("paidOn").GetString() != request.PaidOn.ToString("yyyy-MM-dd")
                || !JsonElement.DeepEquals(previous.RootElement.GetProperty("lines"), proposed.RootElement)
                || (previous.RootElement.TryGetProperty("labLines", out var oldLabLines)
                    ? !JsonElement.DeepEquals(oldLabLines, proposedLabs.RootElement)
                    : labLines.Length > 0))
                throw Conflict("MSG114");
            await transaction.CommitAsync(ct);
            return current;
        }

        foreach (var line in request.Lines)
        {
            var service = current.Lines.SingleOrDefault(x => x.ActivityId == line.ActivityId);
            if (service is null || line.AmountVnd > service.DueVnd)
                throw Conflict("MSG102");
        }
        if (!ValidateLabPayment(current, request.Lines, labLines))
            throw Conflict("MSG104");

        var payload = JsonSerializer.Serialize(new
        {
            kind = FinanceLedgerActions.TreatmentCashPayment,
            paidOn = request.PaidOn,
            method = "Cash",
            lines = normalized,
            labLines
        }, JsonOptions);
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "AUDIT_LOG" ("StorageId", "AuditType", "Action", "ActorId", "At",
                "PatientId", "BranchId", "Target", "PayloadJson")
            VALUES ({request.RequestKey}, 'FinanceLedger', 'TreatmentCashPayment', {actor}, {DateTimeOffset.UtcNow},
                {current.PatientId}, {current.BranchId}, {dossierId.ToString()}, {payload}::jsonb)
            ON CONFLICT ("StorageId") DO NOTHING
            """, ct);
        if (inserted != 1) throw Conflict("MSG113");
        var updated = await ContextAsync(db, dossierId, ct);
        await transaction.CommitAsync(ct);
        return updated;
    }

    public async Task<TreatmentPaymentContext?> ApplyAdvanceAsync(CurrentUser? user, Guid dossierId,
        ApplyTreatmentAdvance request, CancellationToken ct)
    {
        if (!HasPermission(user)) throw Forbidden();
        var labLines = request.LabLines?.OrderBy(x => x.LabOrderId).ToArray() ?? [];
        var lines = request.Lines.OrderBy(x => x.ActivityId).ToArray();
        if (request.RequestKey == Guid.Empty || (lines.Length == 0 && labLines.Length == 0)
            || lines.Any(x => x.AmountVnd <= 0) || labLines.Any(x => x.AmountVnd <= 0)
            || lines.Select(x => x.ActivityId).Distinct().Count() != lines.Length
            || labLines.Select(x => x.LabOrderId).Distinct().Count() != labLines.Length)
            throw Bad("MSG97");

        long total;
        try { total = checked(lines.Sum(x => x.AmountVnd) + labLines.Sum(x => x.AmountVnd)); }
        catch (OverflowException) { throw Bad("MSG94"); }
        if (total > 1_000_000_000_000L) throw Bad("MSG95");

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        _ = await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM \"TREATMENT_DOSSIER\" WHERE \"Id\" = {dossierId} FOR UPDATE", ct);
        var current = await ContextAsync(db, dossierId, ct);
        if (current is null) return null;

        var old = await db.Database.SqlQuery<string>($"""
            SELECT "PayloadJson"::text AS "Value" FROM "AUDIT_LOG"
            WHERE "StorageId" = {request.RequestKey} AND "AuditType" = 'FinanceLedger'
              AND "Target" = {dossierId.ToString()}
            """).SingleOrDefaultAsync(ct);
        if (old is not null)
        {
            using var previous = JsonDocument.Parse(old);
            using var proposed = JsonDocument.Parse(JsonSerializer.Serialize(new
            {
                kind = FinanceLedgerActions.AdvanceApplied, lines, labLines
            }, JsonOptions));
            if (!JsonElement.DeepEquals(previous.RootElement, proposed.RootElement))
                throw Conflict("MSG115");
            await transaction.CommitAsync(ct);
            return current;
        }

        if (total > current.AdvanceReceivedVnd) throw Conflict("MSG106");
        if (lines.Any(line => current.Lines.All(x => x.ActivityId != line.ActivityId || line.AmountVnd > x.DueVnd)))
            throw Conflict("MSG102");
        if (!ValidateLabPayment(current, lines, labLines))
            throw Conflict("MSG105");

        var payload = JsonSerializer.Serialize(new
        {
            kind = FinanceLedgerActions.AdvanceApplied, lines, labLines
        }, JsonOptions);
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "AUDIT_LOG" ("StorageId", "AuditType", "Action", "ActorId", "At",
                "PatientId", "BranchId", "Target", "PayloadJson")
            VALUES ({request.RequestKey}, 'FinanceLedger', 'AdvanceApplied',
                {user!.Id}, {DateTimeOffset.UtcNow},
                {current.PatientId}, {current.BranchId}, {dossierId.ToString()}, {payload}::jsonb)
            ON CONFLICT ("StorageId") DO NOTHING
            """, ct);
        if (inserted != 1) throw Conflict("MSG113");
        var updated = await ContextAsync(db, dossierId, ct);
        await transaction.CommitAsync(ct);
        return updated;
    }

    public async Task<ForfeitDepositResult?> ForfeitNoShowDepositAsync(CurrentUser? user, Guid dossierId,
        ForfeitNoShowDeposit request, CancellationToken ct)
    {
        if (!HasPermission(user)) throw Forbidden();
        var reason = request.Reason?.Trim();
        if (request.RequestKey == Guid.Empty || request.ExpectedVersion < 1
            || string.IsNullOrWhiteSpace(reason) || reason.Length > 500)
            throw Bad("MSG98");

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        _ = await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM \"TREATMENT_DOSSIER\" WHERE \"Id\" = {dossierId} FOR UPDATE", ct);
        var previous = await db.Database.SqlQuery<string>($"""
            SELECT "PayloadJson"::text AS "Value" FROM "AUDIT_LOG"
            WHERE "StorageId" = {request.RequestKey} AND "AuditType" = 'FinanceLedger'
                AND "Target" = {dossierId.ToString()} AND "Action" = 'AdvanceForfeited'
            """).SingleOrDefaultAsync(ct);
        if (previous is not null)
        {
            using var document = JsonDocument.Parse(previous);
            if (document.RootElement.GetProperty("reason").GetString() != reason
                || document.RootElement.GetProperty("expectedVersion").GetInt32() != request.ExpectedVersion)
                throw Conflict("MSG116");
            await transaction.CommitAsync(ct);
            return new ForfeitDepositResult(document.RootElement.GetProperty("amountVnd").GetInt64());
        }

        var dossier = await db.TreatmentDossiers.SingleOrDefaultAsync(x => x.Id == dossierId, ct);
        if (dossier is null) return null;
        if (dossier.State != "Open" || dossier.Version != request.ExpectedVersion)
            throw Conflict("MSG107");
        if (await db.ClinicalActivities.AnyAsync(x => x.DossierId == dossierId, ct)
            || await (from x in db.LabOrders join a in db.ClinicalActivities on x.ActivityId equals a.Id where a.DossierId == dossierId select x.Id).AnyAsync(ct))
            throw Conflict("MSG108");
        var current = await ContextAsync(db, dossierId, ct);
        if (current is null || current.AdvanceReceivedVnd <= 0)
            throw Conflict("MSG109");

        var hasOtherMoney = await db.Database.SqlQuery<int>($"""
            SELECT 1 AS "Value" FROM "AUDIT_LOG" WHERE "AuditType" = 'FinanceLedger'
                AND "Target" = {dossierId.ToString()}
                AND "Action" NOT IN ('AdvanceCash', 'AdvanceTransfer') LIMIT 1
            """).AnyAsync(ct);
        if (hasOtherMoney) throw Conflict("MSG110");

        var hasUnsettledOrder = await db.Database.SqlQuery<int>($"""
            SELECT 1 AS "Value" FROM "AUDIT_LOG" order_log
            WHERE order_log."AuditType" = 'FinancePayOsOrder'
                AND order_log."Target" = {dossierId.ToString()}
                AND NOT EXISTS (SELECT 1 FROM "AUDIT_LOG" payment
                    WHERE payment."AuditType" = 'FinanceLedger'
                      AND payment."Action" IN ('TreatmentTransferPayment', 'AdvanceTransfer')
                      AND payment."PayloadJson"->>'orderId' = order_log."StorageId"::text)
            LIMIT 1
            """).AnyAsync(ct);
        if (hasUnsettledOrder) throw Conflict("MSG111");

        var payload = JsonSerializer.Serialize(new
        {
            kind = FinanceLedgerActions.AdvanceForfeited,
            amountVnd = current.AdvanceReceivedVnd,
            expectedVersion = request.ExpectedVersion,
            reason
        }, JsonOptions);
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "AUDIT_LOG" ("StorageId", "AuditType", "Action", "ActorId", "At",
                "PatientId", "BranchId", "Target", "PayloadJson")
            VALUES ({request.RequestKey}, 'FinanceLedger', 'AdvanceForfeited',
                {user!.Id}, {DateTimeOffset.UtcNow},
                {current.PatientId}, {current.BranchId}, {dossierId.ToString()}, {payload}::jsonb)
            ON CONFLICT ("StorageId") DO NOTHING
            """, ct);
        if (inserted != 1) throw Conflict("MSG113");

        dossier.State = "Deleted";
        dossier.Version++;
        dossier.UpdatedAt = DateTimeOffset.UtcNow;
        db.TreatmentEvents.Add(new TreatmentEvent
        {
            DossierId = dossierId,
            ActorId = user.Id,
            Kind = "DossierNoShowDeleted",
            DossierVersion = dossier.Version,
            OccurredAt = DateTimeOffset.UtcNow,
            PayloadJson = payload
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new ForfeitDepositResult(current.AdvanceReceivedVnd);
    }

    public async Task<CancelDossierResult?> CancelDossierAsync(CurrentUser? user, Guid dossierId,
        CancelTreatmentDossier request, CancellationToken ct)
    {
        if (user is null || (!HasPermission(user) && !user.Permissions.Contains("treatment.dossiers.update")))
            throw Forbidden();
        // Non-owners reach this endpoint, so the dossier must belong to a branch the caller is assigned to.
        var dossierBranchId = await db.TreatmentDossiers.AsNoTracking()
            .Where(x => x.Id == dossierId && x.State != "Deleted")
            .Select(x => (int?)x.BranchId).SingleOrDefaultAsync(ct);
        if (dossierBranchId is null) return null;

        var scope = await access.ResolveAsync(user.Id, ct);
        if (!scope.BranchIds.Contains(dossierBranchId.Value)) throw Forbidden();

        var reason = string.IsNullOrWhiteSpace(request.Reason) ? "Hủy phiếu" : request.Reason.Trim();
        if (request.RequestKey == Guid.Empty || request.ExpectedVersion < 1 || reason.Length > 1000)
            throw Bad("MSG99");

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        _ = await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM \"TREATMENT_DOSSIER\" WHERE \"Id\" = {dossierId} FOR UPDATE", ct);
        var previous = await db.Database.SqlQuery<string>($"""
            SELECT "PayloadJson"::text AS "Value" FROM "AUDIT_LOG"
            WHERE "StorageId" = {request.RequestKey} AND "AuditType" = 'FinanceLedger'
                AND "Target" = {dossierId.ToString()} AND "Action" = 'DossierCancelled'
            """).SingleOrDefaultAsync(ct);
        if (previous is not null)
        {
            using var document = JsonDocument.Parse(previous);
            if (document.RootElement.GetProperty("reason").GetString() != reason
                || document.RootElement.GetProperty("expectedVersion").GetInt32() != request.ExpectedVersion)
                throw Conflict("MSG116");
            await transaction.CommitAsync(ct);
            return new CancelDossierResult("Cancelled");
        }

        var dossier = await db.TreatmentDossiers.SingleOrDefaultAsync(x => x.Id == dossierId, ct);
        if (dossier is null || dossier.State == "Deleted") return null;
        if (dossier.State == "Cancelled" || dossier.Version != request.ExpectedVersion)
            throw Conflict("MSG107");

        var hasUnsettledOrder = await db.Database.SqlQuery<int>($"""
            SELECT 1 AS "Value" FROM "AUDIT_LOG" order_log
            WHERE order_log."AuditType" = 'FinancePayOsOrder'
                AND order_log."Target" = {dossierId.ToString()}
                AND NOT EXISTS (SELECT 1 FROM "AUDIT_LOG" payment
                    WHERE payment."AuditType" = 'FinanceLedger'
                      AND payment."Action" IN ('TreatmentTransferPayment', 'AdvanceTransfer')
                      AND payment."PayloadJson"->>'orderId' = order_log."StorageId"::text)
            LIMIT 1
            """).AnyAsync(ct);
        if (hasUnsettledOrder) throw Conflict("MSG111");

        var actor = user.Id;
        var now = DateTimeOffset.UtcNow;
        var payload = JsonSerializer.Serialize(new
        {
            kind = FinanceLedgerActions.DossierCancelled,
            reason,
            expectedVersion = request.ExpectedVersion
        }, JsonOptions);
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "AUDIT_LOG" ("StorageId", "AuditType", "Action", "ActorId", "At",
                "PatientId", "BranchId", "Target", "PayloadJson")
            VALUES ({request.RequestKey}, 'FinanceLedger', 'DossierCancelled', {actor}, {now},
                {dossier.PatientId}, {dossier.BranchId}, {dossierId.ToString()}, {payload}::jsonb)
            ON CONFLICT ("StorageId") DO NOTHING
            """, ct);
        if (inserted != 1) throw Conflict("MSG113");

        dossier.State = "Cancelled";
        dossier.Version++;
        dossier.UpdatedAt = now;
        db.TreatmentEvents.Add(new TreatmentEvent
        {
            DossierId = dossierId,
            ActorId = actor,
            Kind = "DossierCancelled",
            DossierVersion = dossier.Version,
            OccurredAt = now,
            PayloadJson = payload
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new CancelDossierResult("Cancelled");
    }

    internal static async Task<TreatmentPaymentContext?> ContextAsync(DcmsDbContext db, Guid dossierId, CancellationToken ct)
    {
        var dossier = await db.TreatmentDossiers.AsNoTracking()
            .Where(x => x.Id == dossierId && x.State != "Deleted" && x.State != "Cancelled")
            .Select(x => new { x.Id, x.PatientId, x.BranchId }).SingleOrDefaultAsync(ct);
        if (dossier is null) return null;

        var activities = await db.ClinicalActivities.AsNoTracking()
            .Where(x => x.DossierId == dossierId)
            .OrderBy(x => x.PerformedAt).ThenBy(x => x.Id).ToArrayAsync(ct);
        var overrides = await TreatmentActivitySnapshotReader.ReadOverridesAsync(db, dossierId, ct);
        var currentActivities = activities.Select(x => overrides.GetValueOrDefault(x.Id) ?? ActivityDto.From(x))
            .Where(x => !x.SheetDeleted).ToArray();

        var paid = await db.Database.SqlQuery<TreatmentPaidRow>($"""
            WITH archive AS (
                SELECT a."Target" AS source, item.row
                FROM "AUDIT_LOG" a CROSS JOIN LATERAL jsonb_array_elements(a."PayloadJson"->'rows') item(row)
                WHERE a."AuditType" = 'FinanceLegacyArchive'
                  AND a."Target" IN ('TREATMENT_DOSSIER_PAYMENT', 'TREATMENT_DOSSIER_PAYMENT_LINE',
                      'PAYMENT_RECEIPT', 'PAYMENT_ALLOCATION', 'FINANCE_CHARGE',
                      'FINANCE_ADVANCE_ALLOCATION', 'FINANCE_INVOICE_LINE')
            ), sources AS (
                SELECT (l.row->>'ActivityId')::uuid AS activity_id, (l.row->>'AmountVnd')::bigint AS amount
                FROM archive l JOIN archive p ON p.source = 'TREATMENT_DOSSIER_PAYMENT'
                    AND p.row->>'Id' = l.row->>'PaymentId'
                WHERE l.source = 'TREATMENT_DOSSIER_PAYMENT_LINE'
                  AND p.row->>'DossierId' = {dossierId.ToString()}
                  AND (p.row->>'PatientId')::integer = {dossier.PatientId}
                  AND (p.row->>'BranchId')::integer = {dossier.BranchId}
                UNION ALL
                SELECT (c.row->>'ActivityId')::uuid, (a.row->>'AmountVnd')::bigint
                FROM archive a JOIN archive c ON c.source = 'FINANCE_CHARGE' AND c.row->>'Id' = a.row->>'ChargeId'
                JOIN archive r ON r.source = 'PAYMENT_RECEIPT' AND r.row->>'Id' = a.row->>'PaymentId'
                WHERE a.source = 'PAYMENT_ALLOCATION' AND r.row->>'State' = 'Posted'
                  AND c.row->>'DossierId' = {dossierId.ToString()}
                  AND (r.row->>'PatientId')::integer = {dossier.PatientId}
                UNION ALL
                SELECT (c.row->>'ActivityId')::uuid, (a.row->>'AmountVnd')::bigint
                FROM archive a JOIN archive i ON i.source = 'FINANCE_INVOICE_LINE' AND i.row->>'Id' = a.row->>'InvoiceLineId'
                JOIN archive c ON c.source = 'FINANCE_CHARGE' AND c.row->>'Id' = i.row->>'ChargeId'
                WHERE a.source = 'FINANCE_ADVANCE_ALLOCATION'
                  AND c.row->>'DossierId' = {dossierId.ToString()}
                UNION ALL
                SELECT (line.row->>'activityId')::uuid, (line.row->>'amountVnd')::bigint
                  - COALESCE((SELECT sum((priority.row->>'amountVnd')::bigint)
                      FROM jsonb_array_elements(COALESCE(entry."PayloadJson"->'labPriority', '[]'::jsonb)) priority(row)
                      JOIN "LAB_ORDER" lab ON lab."Id" = (priority.row->>'labOrderId')::uuid
                      WHERE lab."ActivityId" = (line.row->>'activityId')::uuid), 0)
                FROM "AUDIT_LOG" entry
                CROSS JOIN LATERAL jsonb_array_elements(entry."PayloadJson"->'lines') line(row)
                WHERE entry."AuditType" = 'FinanceLedger'
                  AND entry."Action" IN ('TreatmentCashPayment', 'TreatmentTransferPayment', 'AdvanceApplied')
                  AND entry."Target" = {dossierId.ToString()}
                  AND entry."PatientId" = {dossier.PatientId}
                  AND entry."BranchId" = {dossier.BranchId}
            )
            SELECT activity_id AS "ActivityId", sum(amount)::bigint AS "PaidVnd"
            FROM sources WHERE activity_id IS NOT NULL GROUP BY activity_id
            """).ToArrayAsync(ct);

        var paidByActivity = paid.ToDictionary(x => x.ActivityId, x => x.PaidVnd);
        var lines = currentActivities.Select(activity =>
        {
            var gross = checked((long)Math.Round(activity.Quantity * activity.PriceSnapshotVnd, MidpointRounding.AwayFromZero));
            var price = Math.Max(0, gross - activity.DiscountSnapshotVnd);
            var paidVnd = Math.Clamp(paidByActivity.GetValueOrDefault(activity.Id), 0, price);
            return new TreatmentPaymentLine(activity.Id, activity.PerformedAt,
                activity.ServiceNameSnapshot ?? "Dịch vụ điều trị", price, paidVnd, price - paidVnd);
        }).Where(x => x.PriceVnd > 0).ToArray();

        var activityIds = currentActivities.Select(x => x.Id).ToArray();
        var labs = await (
            from x in db.LabOrders.AsNoTracking()
            join a in db.ClinicalActivities.AsNoTracking() on x.ActivityId equals a.Id
            join d in db.TreatmentDossiers.AsNoTracking() on a.DossierId equals d.Id
            where a.DossierId == dossierId
                && d.PatientId == dossier.PatientId && d.BranchId == dossier.BranchId
                && activityIds.Contains(x.ActivityId) && x.TotalFeeVnd > 0
            orderby x.OrderedOn, x.Id
            select new { x.Id, x.ActivityId, x.WorkName, x.TotalFeeVnd, x.PaidVnd }
        ).ToArrayAsync(ct);

        var reserved = await db.Database.SqlQuery<TreatmentPaidRow>($"""
            SELECT (item.row->>'labOrderId')::uuid AS "ActivityId", sum((item.row->>'amountVnd')::bigint)::bigint AS "PaidVnd"
            FROM "AUDIT_LOG" ledger
            CROSS JOIN LATERAL jsonb_array_elements(COALESCE(ledger."PayloadJson"->'labPriority', '[]'::jsonb)
                || COALESCE(ledger."PayloadJson"->'labLines', '[]'::jsonb)) item(row)
            WHERE ledger."AuditType" = 'FinanceLedger' AND ledger."Target" = {dossierId.ToString()}
            GROUP BY (item.row->>'labOrderId')::uuid
            """).ToDictionaryAsync(x => x.ActivityId, x => x.PaidVnd, ct);

        var activityDates = currentActivities.ToDictionary(x => x.Id, x => x.PerformedAt);
        var labFees = labs.Select(x =>
        {
            var target = TreatmentPaymentRules.MinimumLab30Percent(x.TotalFeeVnd);
            var allocated = reserved.GetValueOrDefault(x.Id);
            var patientPaid = Math.Clamp(allocated, 0, x.TotalFeeVnd);
            return new TreatmentLabFee(x.Id, x.ActivityId, x.WorkName, x.TotalFeeVnd, patientPaid,
                x.TotalFeeVnd - patientPaid, x.PaidVnd, target, Math.Max(0, target - patientPaid),
                activityDates[x.ActivityId]);
        }).ToArray();

        var advance = await TreatmentAdvanceBalance.ReadAsync(db, dossierId, ct);
        var planItems = await db.TreatmentItems.AsNoTracking()
            .Where(x => x.DossierId == dossierId)
            .Select(x => new { x.Quantity, x.AgreedUnitPriceVnd, x.DiscountType, x.DiscountValue })
            .ToArrayAsync(ct);

        long plannedTotalVnd = 0;
        foreach (var item in planItems)
        {
            var gross = checked((long)Math.Round(item.Quantity * item.AgreedUnitPriceVnd, MidpointRounding.AwayFromZero));
            var discount = item.DiscountType == "Percent" && item.DiscountValue.HasValue
                ? (long)Math.Round(gross * (item.DiscountValue.Value / 100m), MidpointRounding.AwayFromZero)
                : (long)Math.Round(item.DiscountValue ?? 0m, MidpointRounding.AwayFromZero);
            plannedTotalVnd = checked(plannedTotalVnd + Math.Max(0L, gross - discount));
        }

        var totalCostVnd = checked(lines.Sum(x => x.PriceVnd) + labFees.Sum(x => x.TotalFeeVnd));
        var estimatedTotalVnd = Math.Max(totalCostVnd, plannedTotalVnd);
        var totalPaidVnd = checked(lines.Sum(x => x.PaidVnd) + labFees.Sum(x => x.PaidVnd));
        var maxAdvanceVnd = estimatedTotalVnd > 0
            ? Math.Max(0L, estimatedTotalVnd - totalPaidVnd - advance)
            : 0L;
        return new(dossier.Id, dossier.PatientId, dossier.BranchId, lines, advance, labFees,
            totalCostVnd, labFees.Sum(x => x.PaidVnd), estimatedTotalVnd, maxAdvanceVnd);
    }

    internal static bool ValidateLabPayment(TreatmentPaymentContext context,
        IReadOnlyList<TreatmentPaymentInput> lines, IReadOnlyList<TreatmentLabAllocation> labLines)
    {
        if (labLines.Any(x => x.AmountVnd <= 0 ||
            context.LabFees.All(lab => lab.LabOrderId != x.LabOrderId || x.AmountVnd > lab.DueVnd))) return false;
        if (labLines.Select(x => x.LabOrderId).Distinct().Count() != labLines.Count) return false;
        return lines.Count == 0 || context.LabFees.All(lab =>
            TreatmentPaymentRules.MeetsLabMinimum(
                lab.PaidVnd,
                labLines.Where(x => x.LabOrderId == lab.LabOrderId).Sum(x => x.AmountVnd),
                lab.Minimum30PercentVnd));
    }

    internal static TreatmentLabAllocation[] AllocateAdvanceToLab(TreatmentPaymentContext context, long amount)
    {
        var result = new List<TreatmentLabAllocation>();
        foreach (var lab in context.LabFees)
        {
            var applied = Math.Min(amount, lab.PriorityRemainingVnd);
            if (applied > 0) result.Add(new(lab.LabOrderId, applied));
            amount -= applied;
        }
        return result.ToArray();
    }
}

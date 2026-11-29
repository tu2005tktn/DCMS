using System.Text.Json;
using DCMS.Application.Common;
using DCMS.Application.Features.Treatment;
using DCMS.Domain.Features.Scheduling;
using DCMS.Domain.Features.Treatment;
using Microsoft.EntityFrameworkCore;

namespace DCMS.Infrastructure.Features.Treatment;

public sealed partial class TreatmentDossierService
{
    private Task<Dictionary<Guid, ActivityDto>> SheetActivityOverridesAsync(Guid dossierId, CancellationToken ct)
        => TreatmentBookingQueries.ActivityOverridesAsync(db, dossierId, ct);

    private async Task<(ClinicalActivity Source, ActivityDto Current)> EditableSheetActivityAsync(int actorId,
        TreatmentDossier dossier, Guid id, int expectedVersion, int expectedActivityVersion, int expectedSheetVersion, CancellationToken ct)
    {
        if (await DentistAsync(actorId, dossier.BranchId, ct) != dossier.DentistId) throw Error("MSG05", 403);
        if (dossier.Version != expectedVersion) throw Error("MSG41", 409);
        var source = await db.ClinicalActivities.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id && a.DossierId == dossier.Id, ct) ?? throw Error("MSG42", 404);
        var overrides = await SheetActivityOverridesAsync(dossier.Id, ct);
        var current = overrides.GetValueOrDefault(id) ?? DirectActivityDto(source);
        if (current.ServiceNameSnapshot == null)
            current = current with { ServiceNameSnapshot = (await ActivitySourceNamesAsync([source], dossier, ct)).GetValueOrDefault(id) };
        if (source.Version != expectedActivityVersion || current.SheetVersion != expectedSheetVersion) throw Error("MSG41", 409);
        return (source, current);
    }

    public Task<ConfirmSheetActualResult> EditSheetActivityAsync(int actorId, Guid dossierId, Guid activityId, EditSheetActivityRequest request, CancellationToken ct)
        => SheetCommandAsync(actorId, dossierId, request.RequestKey, "SheetActivityEdit", new { dossierId, activityId, request }, async dossier =>
        {
            var (source, before) = await EditableSheetActivityAsync(actorId, dossier, activityId, request.ExpectedVersion,
                request.ExpectedActivityVersion, request.ExpectedSheetVersion, ct);
            var after = await EditSheetActivityCoreAsync(actorId, dossier, source, before, ReadRow(request.Row), ct);
            return new ConfirmSheetActualResult(await DetailAsync(dossier, ct), after);
        }, ct);

    private async Task<ActivityDto> EditSheetActivityCoreAsync(int actorId, TreatmentDossier dossier, ClinicalActivity source,
        ActivityDto before, SheetRow row, CancellationToken ct)
    {
            if (row.Quantity != source.Quantity || row.DentistId != dossier.DentistId) throw Error("MSG04");
            var service = await db.Set<SchedulingService>().AsNoTracking().SingleOrDefaultAsync(s => s.Id == row.ServiceId && s.BranchId == dossier.BranchId && (s.Active || s.Id == before.ServiceId), ct) ?? throw Error("MSG04");
            if (!TreatmentSheetRules.ValidQuantity(row.Quantity, service.Unit)) throw Error("MSG04");
            if (row.AssistantId.HasValue && !await db.SchedulingMembers.AnyAsync(m => m.EmployeeId == row.AssistantId && m.BranchId == dossier.BranchId && m.Active && !m.CanDentist, ct)) throw Error("MSG04");
            var price = row.UnitPriceVnd ?? checked((long)(row.CostVnd / row.Quantity));
            if (TreatmentPlanRules.Gross(row.Quantity, price) != row.CostVnd) throw Error("MSG04");
            var type = row.DiscountType == "VND" ? "Fixed" : row.DiscountType;
            long discount;
            if (row.DiscountValue < 0 || row.DiscountValue > 0 && type is not ("Fixed" or "Percent")) throw Error("MSG59");
            try { discount = row.DiscountValue > 0 ? TreatmentPlanRules.Discount(row.CostVnd, type!, row.DiscountValue) : 0; }
            catch (ArgumentOutOfRangeException) { throw Error("MSG59"); }
            var moneyChanged = before.SheetDeleted || before.ServiceId != row.ServiceId || before.PriceSnapshotVnd != price || before.DiscountSnapshotVnd != discount;
            if (moneyChanged && discount > 0 && Clean(row.DiscountNote) == null) throw Error("MSG59");
            var after = before with { ServiceId = service.Id, ServiceNameSnapshot = service.Id == before.ServiceId ? before.ServiceNameSnapshot ?? service.Name : service.Name, Unit = service.Unit,
                Region = Clean(string.Join(", ", row.Regions ?? [])), Outcome = Clean(row.Note) ?? "", PerformerId = row.DentistId,
                AssistantId = row.AssistantId, LabWorkSnapshot = Clean(row.LabWork), PriceSnapshotVnd = price,
                DiscountSnapshotVnd = discount, SheetDiscountType = type, SheetDiscountValue = row.DiscountValue, SheetDiscountReason = Clean(row.DiscountNote),
                PerformedAt = row.Date.HasValue ? new DateTimeOffset(row.Date.Value.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(7)).ToUniversalTime() : before.PerformedAt,
                SheetVersion = before.SheetVersion + 1, SheetDeleted = false, FeeStatus = moneyChanged ? "NeedsAdjustment" : before.FeeStatus };
            dossier.Version++; dossier.UpdatedAt = clock.GetUtcNow();
            Event(dossier, actorId, "SheetActivityEdited", new { activityId = source.Id, after.SheetVersion, activity = after, before });
            if (moneyChanged) {
                await access.RequireAsync(actorId, "treatment.items.price", ct);
                RecordSheetFeeCorrection(actorId, dossier, before, after);
            }
            await DCMS.Infrastructure.Features.SystemSettings.MaterialStock.ReplaceAsync(db, source.Id,
                after.PerformedAt, actorId, row.Materials, ct);
            await db.SaveChangesAsync(ct);
            return after;
    }

    public Task<ConfirmSheetActualResult> DeleteSheetActivityAsync(int actorId, Guid dossierId, Guid activityId, SheetActivityActionRequest request, CancellationToken ct)
        => SheetCommandAsync(actorId, dossierId, request.RequestKey, "SheetActivityDelete", new { dossierId, activityId, request }, async dossier =>
        {
            var (_, before) = await EditableSheetActivityAsync(actorId, dossier, activityId, request.ExpectedVersion,
                request.ExpectedActivityVersion, request.ExpectedSheetVersion, ct);
            if (await ActivityHasPaymentAsync(dossier, activityId, ct))
                throw new BusinessException(409, new("PAID_ITEM_LOCKED", "Không thể xóa mục điều trị đã được thanh toán hoặc đã trả trước một phần."));
            var after = before with { SheetVersion = before.SheetVersion + 1, SheetDeleted = true };
            dossier.Version++; dossier.UpdatedAt = clock.GetUtcNow();
            Event(dossier, actorId, "SheetActivityDeleted", new { activityId, after.SheetVersion, activity = after, before });
            if (before.PriceSnapshotVnd > 0 && !before.SheetDeleted) RecordSheetFeeCorrection(actorId, dossier, before, after);
            await DCMS.Infrastructure.Features.SystemSettings.MaterialStock.ReleaseAsync(db, activityId, ct);
            await db.SaveChangesAsync(ct);
            return new ConfirmSheetActualResult(await DetailAsync(dossier, ct), after);
        }, ct);

    private async Task<bool> ActivityHasPaymentAsync(TreatmentDossier dossier, Guid activityId, CancellationToken ct)
    {
        var dossierIdText = dossier.Id.ToString();
        var activityIdText = activityId.ToString();
        var activityPaid = await db.Database.SqlQuery<long>($"""
            WITH archive AS (
                SELECT a."Target" AS source, item.row
                FROM "AUDIT_LOG" a CROSS JOIN LATERAL jsonb_array_elements(a."PayloadJson"->'rows') item(row)
                WHERE a."AuditType" = 'FinanceLegacyArchive'
                  AND a."Target" IN ('TREATMENT_DOSSIER_PAYMENT', 'TREATMENT_DOSSIER_PAYMENT_LINE',
                      'PAYMENT_RECEIPT', 'PAYMENT_ALLOCATION', 'FINANCE_CHARGE',
                      'FINANCE_ADVANCE_ALLOCATION', 'FINANCE_INVOICE_LINE')
            ), sources AS (
                SELECT (l.row->>'AmountVnd')::bigint AS amount
                FROM archive l JOIN archive p ON p.source = 'TREATMENT_DOSSIER_PAYMENT'
                    AND p.row->>'Id' = l.row->>'PaymentId'
                WHERE l.source = 'TREATMENT_DOSSIER_PAYMENT_LINE'
                  AND l.row->>'ActivityId' = {activityIdText}
                  AND p.row->>'DossierId' = {dossierIdText}
                  AND (p.row->>'PatientId')::integer = {dossier.PatientId}
                  AND (p.row->>'BranchId')::integer = {dossier.BranchId}
                UNION ALL
                SELECT (a.row->>'AmountVnd')::bigint
                FROM archive a JOIN archive c ON c.source = 'FINANCE_CHARGE' AND c.row->>'Id' = a.row->>'ChargeId'
                JOIN archive r ON r.source = 'PAYMENT_RECEIPT' AND r.row->>'Id' = a.row->>'PaymentId'
                WHERE a.source = 'PAYMENT_ALLOCATION' AND r.row->>'State' = 'Posted'
                  AND c.row->>'ActivityId' = {activityIdText}
                  AND c.row->>'DossierId' = {dossierIdText}
                  AND (r.row->>'PatientId')::integer = {dossier.PatientId}
                UNION ALL
                SELECT (a.row->>'AmountVnd')::bigint
                FROM archive a JOIN archive i ON i.source = 'FINANCE_INVOICE_LINE' AND i.row->>'Id' = a.row->>'InvoiceLineId'
                JOIN archive c ON c.source = 'FINANCE_CHARGE' AND c.row->>'Id' = i.row->>'ChargeId'
                WHERE a.source = 'FINANCE_ADVANCE_ALLOCATION'
                  AND c.row->>'ActivityId' = {activityIdText}
                  AND c.row->>'DossierId' = {dossierIdText}
                UNION ALL
                SELECT (line.row->>'amountVnd')::bigint
                FROM "AUDIT_LOG" entry
                CROSS JOIN LATERAL jsonb_array_elements(entry."PayloadJson"->'lines') line(row)
                WHERE entry."AuditType" = 'FinanceLedger'
                  AND entry."Action" IN ('TreatmentCashPayment', 'TreatmentTransferPayment', 'AdvanceApplied')
                  AND entry."Target" = {dossierIdText}
                  AND entry."PatientId" = {dossier.PatientId}
                  AND entry."BranchId" = {dossier.BranchId}
                  AND line.row->>'activityId' = {activityIdText}
            )
            SELECT COALESCE(sum(amount), 0)::bigint AS "Value" FROM sources
            """).SingleAsync(ct);
        if (activityPaid > 0) return true;
        var labOrderIds = await db.LabOrders.AsNoTracking()
            .Where(x => x.ActivityId == activityId)
            .Select(x => x.Id)
            .ToArrayAsync(ct);
        foreach (var labId in labOrderIds)
        {
            if (await PatientPaidLabAsync(labId, ct) > 0) return true;
        }
        return false;
    }

    private async Task<bool> DossierDepositLocksPlanItemAsync(TreatmentDossier dossier, TreatmentItem deletingItem, CancellationToken ct)
    {
        var dossierIdText = dossier.Id.ToString();
        var advanceBalance = await db.Database.SqlQuery<long>($"""
            WITH archive AS (
                SELECT a."Target" AS source, item.row
                FROM "AUDIT_LOG" a CROSS JOIN LATERAL jsonb_array_elements(a."PayloadJson"->'rows') item(row)
                WHERE a."AuditType" = 'FinanceLegacyArchive'
                  AND a."Target" IN ('PAYMENT_RECEIPT', 'FINANCE_ADVANCE_ALLOCATION', 'FINANCE_INVOICE_LINE', 'FINANCE_CHARGE')
            ), moves AS (
                SELECT (r.row->>'AmountVnd')::bigint AS amount
                FROM archive r WHERE r.source = 'PAYMENT_RECEIPT'
                  AND r.row->>'State' = 'Posted' AND r.row->>'Purpose' = 'Advance'
                  AND r.row->>'DossierId' = {dossierIdText}
                UNION ALL
                SELECT -(a.row->>'AmountVnd')::bigint
                FROM archive a JOIN archive i ON i.source = 'FINANCE_INVOICE_LINE' AND i.row->>'Id' = a.row->>'InvoiceLineId'
                JOIN archive c ON c.source = 'FINANCE_CHARGE' AND c.row->>'Id' = i.row->>'ChargeId'
                WHERE a.source = 'FINANCE_ADVANCE_ALLOCATION' AND c.row->>'DossierId' = {dossierIdText}
                UNION ALL
                SELECT (ledger."PayloadJson"->>'amountVnd')::bigint -
                    COALESCE((SELECT sum((line.row->>'amountVnd')::bigint)
                        FROM jsonb_array_elements(COALESCE(ledger."PayloadJson"->'labPriority', '[]'::jsonb)
                            || COALESCE(ledger."PayloadJson"->'labLines', '[]'::jsonb)) line(row)), 0)
                FROM "AUDIT_LOG" ledger WHERE ledger."AuditType" = 'FinanceLedger'
                  AND ledger."Action" IN ('AdvanceCash', 'AdvanceTransfer') AND ledger."Target" = {dossierIdText}
                UNION ALL
                SELECT -COALESCE((SELECT sum((line.row->>'amountVnd')::bigint)
                    FROM jsonb_array_elements(COALESCE(ledger."PayloadJson"->'lines', '[]'::jsonb)
                        || COALESCE(ledger."PayloadJson"->'labLines', '[]'::jsonb)) line(row)), 0)
                FROM "AUDIT_LOG" ledger WHERE ledger."AuditType" = 'FinanceLedger'
                  AND ledger."Action" = 'AdvanceApplied' AND ledger."Target" = {dossierIdText}
            )
            SELECT COALESCE(sum(amount), 0)::bigint AS "Value" FROM moves
            """).SingleAsync(ct);
        if (advanceBalance <= 0) return false;
        long remainingPlanTotal = 0;
        foreach (var item in dossier.Items)
        {
            if (item.Id == deletingItem.Id) continue;
            var gross = TreatmentPlanRules.Gross(item.Quantity, item.AgreedUnitPriceVnd);
            var discount = item.DiscountType is "Fixed" or "Percent" && item.DiscountValue is > 0
                ? TreatmentPlanRules.Discount(gross, item.DiscountType, item.DiscountValue.Value)
                : 0L;
            remainingPlanTotal = checked(remainingPlanTotal + Math.Max(0, gross - discount));
        }
        return remainingPlanTotal < advanceBalance;
    }

    private void RecordSheetFeeCorrection(int actorId, TreatmentDossier dossier, ActivityDto before, ActivityDto after)
    {
        var sourceKey = $"clinical-fee-correction:{after.Id}:{after.SheetVersion}";
        db.TreatmentProgressionEvents.Add(new TreatmentProgressionEvent {
            AggregateId = after.Id, ActorId = actorId, Kind = "clinical.fee.correction-requested", StableKey = sourceKey,
            OccurredAt = clock.GetUtcNow(), PayloadJson = JsonSerializer.Serialize(new {
                sourceKey, activityId = after.Id, activityVersion = after.Version, sheetVersion = after.SheetVersion,
                dossierId = dossier.Id, dossier.PatientId, dossier.BranchId, before.ServiceId,
                previousGrossVnd = TreatmentPlanRules.Gross(before.Quantity, checked((long)before.PriceSnapshotVnd)),
                previousDiscountVnd = before.DiscountSnapshotVnd, proposedServiceId = after.ServiceId,
                proposedGrossVnd = after.SheetDeleted ? 0 : TreatmentPlanRules.Gross(after.Quantity, checked((long)after.PriceSnapshotVnd)),
                proposedDiscountVnd = after.SheetDeleted ? 0 : after.DiscountSnapshotVnd,
                after.SheetDeleted, discountReason = after.SheetDiscountReason, recorderAccountId = actorId
            }, Json)
        });
    }
}

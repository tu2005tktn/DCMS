using System.Text.Json;
using DCMS.Application.Common;
using DCMS.Application.Features.Treatment;
using DCMS.Domain.Features.Scheduling;
using DCMS.Domain.Features.Treatment;
using Microsoft.EntityFrameworkCore;

namespace DCMS.Infrastructure.Features.Treatment;

public sealed partial class TreatmentDossierService
{
    private static readonly System.Globalization.CultureInfo ViCulture = System.Globalization.CultureInfo.GetCultureInfo("vi-VN");

    private Task<Dictionary<Guid, ActivityDto>> SheetActivityOverridesAsync(Guid dossierId, CancellationToken ct)
        => TreatmentActivitySnapshotReader.ReadOverridesAsync(db, dossierId, ct);

    private async Task<(ClinicalActivity Source, ActivityDto Current)> EditableSheetActivityAsync(int actorId,
        TreatmentDossier dossier, Guid id, int expectedVersion, int expectedActivityVersion, int expectedSheetVersion, CancellationToken ct)
    {
        await ActingDentistAsync(actorId, dossier, ct);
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
            var price = row.UnitPriceVnd ?? TreatmentPlanRules.UnitPriceFromCost(row.CostVnd, row.Quantity);
            if (TreatmentPlanRules.Gross(row.Quantity, price) != row.CostVnd) throw Error("MSG04");
            var type = TreatmentPlanRules.DiscountKind(row.DiscountType);
            var discount = TreatmentPlanRules.CheckedDiscount(row.CostVnd, type, row.DiscountValue) ?? throw Error("MSG59");
            var moneyChanged = before.SheetDeleted || before.ServiceId != row.ServiceId || before.PriceSnapshotVnd != price || before.DiscountSnapshotVnd != discount;
            // Unlike a new row, an edit asks for the discount reason only when the money changes, so correcting the
            // teeth or the note of an old row with a discount but no recorded reason stays possible.
            if (moneyChanged && discount > 0 && Clean(row.DiscountNote) == null) throw Error("MSG59");
            // The cost after discount may not drop below what the patient already paid for this work (TREATMENT-DOSSIER-PAYMENTS).
            if (moneyChanged)
            {
                var paid = (await DCMS.Infrastructure.Features.Finance.PaymentLedger.PaidByActivityAsync(db, [dossier.Id], ct))
                    .GetValueOrDefault(source.Id);
                if (paid > 0 && row.CostVnd - discount < paid)
                    throw new BusinessException(409, new("PAID_AMOUNT_LOCKED",
                        $"Chi phí sau giảm giá không được thấp hơn số đã thu của việc này ({paid.ToString("N0", ViCulture)} ₫)."));
            }
            var after = before with { ServiceId = service.Id, ServiceNameSnapshot = service.Id == before.ServiceId ? before.ServiceNameSnapshot ?? service.Name : service.Name, Unit = service.Unit,
                Region = Clean(TreatmentSheetRules.JoinRegions(row.Regions)), Outcome = Clean(row.Note) ?? "", PerformerId = row.DentistId,
                AssistantId = row.AssistantId, LabWorkSnapshot = Clean(row.LabWork), PriceSnapshotVnd = price,
                DiscountSnapshotVnd = discount, SheetDiscountType = type, SheetDiscountValue = row.DiscountValue, SheetDiscountReason = Clean(row.DiscountNote),
                PerformedAt = row.Date.HasValue ? DCMS.Domain.Common.ClinicTime.StartOfDay(row.Date.Value) : before.PerformedAt,
                SheetVersion = before.SheetVersion + 1, SheetDeleted = false, FeeStatus = moneyChanged ? ClinicalFeeStatuses.NeedsAdjustment : before.FeeStatus };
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
            // Deleting a work line deletes its lab order (LAB-ORDER.md); one the patient paid toward was refused above.
            // Deleted directly, like DeleteLabOrderAsync, because EF cannot delete a row whose JSONB status history has entries.
            await db.LabOrders.Where(x => x.ActivityId == activityId).ExecuteDeleteAsync(ct);
            await db.SaveChangesAsync(ct);
            return new ConfirmSheetActualResult(await DetailAsync(dossier, ct), after);
        }, ct);

    private async Task<bool> ActivityHasPaymentAsync(TreatmentDossier dossier, Guid activityId, CancellationToken ct)
    {
        var activityPaid = (await DCMS.Infrastructure.Features.Finance.PaymentLedger.PaidByActivityAsync(db, [dossier.Id], ct))
            .GetValueOrDefault(activityId);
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
        var advanceBalance = await DCMS.Infrastructure.Features.Finance.PaymentLedger.AdvanceBalanceAsync(db, dossier.Id, ct);
        if (advanceBalance <= 0) return false;
        long remainingPlanTotal = 0;
        foreach (var item in dossier.Items)
        {
            if (item.Id == deletingItem.Id) continue;
            remainingPlanTotal = checked(remainingPlanTotal
                + Math.Max(0, TreatmentPlanRules.ItemGross(item) - TreatmentPlanRules.ItemDiscount(item)));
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

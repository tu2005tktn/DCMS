using DCMS.Application.Features.Treatment;
using DCMS.Domain.Features.Scheduling;
using DCMS.Domain.Features.SystemSettings;
using DCMS.Domain.Features.Treatment;
using Microsoft.EntityFrameworkCore;

namespace DCMS.Infrastructure.Features.Treatment;

// Lab order per treatment-sheet activity. See docs/specs/LAB-ORDER.md.
public sealed partial class TreatmentDossierService
{
    private static LabOrderDto ToDto(LabOrder x) => new(x.Id, x.ActivityId, x.Code, x.OrderedOn, x.DueOn, x.DeliveredOn, x.DentistId, x.LabProviderId,
        x.LabWorkTypeId, x.WorkName, x.Spec.MarginOuter, x.Spec.MarginInner, x.Spec.MarginSide, x.Spec.BridgeShapes, x.Spec.IsChild, x.Spec.Teeth, x.Spec.Shade, x.Note, x.Spec.Material,
        x.Quantity, x.TotalFeeVnd, x.PaidVnd, x.Spec.Warranty, x.Version, x.Status, x.Spec.SentOn, x.Spec.ReceivedOn);

    public async Task<IReadOnlyList<LabOrderSummary>> LabOrdersAsync(int actorId, Guid dossierId, CancellationToken ct)
    {
        await DossierAsync(actorId, dossierId, ct);
        return await (
            from x in db.LabOrders.AsNoTracking()
            join a in db.ClinicalActivities.AsNoTracking() on x.ActivityId equals a.Id
            where a.DossierId == dossierId
            select new LabOrderSummary(x.ActivityId, x.WorkName, x.TotalFeeVnd, x.DueOn, x.DeliveredOn)
        ).ToListAsync(ct);
    }

    private async Task<ClinicalActivity> LabActivityAsync(Guid dossierId, Guid activityId, CancellationToken ct) =>
        await db.ClinicalActivities.AsNoTracking().SingleOrDefaultAsync(a => a.Id == activityId && a.DossierId == dossierId, ct)
            ?? throw Error("MSG42", 404);

    public async Task<LabOrderContext> LabOrderContextAsync(int actorId, Guid dossierId, Guid activityId, CancellationToken ct)
    {
        var dossier = await DossierAsync(actorId, dossierId, ct);
        var activity = await LabActivityAsync(dossierId, activityId, ct);
        var order = await db.LabOrders.AsNoTracking().SingleOrDefaultAsync(x => x.ActivityId == activityId, ct);
        var patient = await db.Patients.AsNoTracking().SingleOrDefaultAsync(x => x.Id == dossier.PatientId, ct) ?? throw Error("MSG42", 404);
        var today = DCMS.Domain.Common.ClinicTime.DateOf(clock.GetUtcNow());
        var age = DCMS.Domain.Features.Patients.PatientRules.AgeOn(patient.BirthDate, today);
        var labs = await db.Set<CatalogProvider>().AsNoTracking().Where(x => x.IsActive && (x.Type == "Lab" || x.Type == "Both"))
            .OrderBy(x => x.Name).Select(x => new LabOrderLab(x.Id, x.Name)).ToListAsync(ct);
        var types = await db.LabWorkTypes.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Name)
            .Select(x => new LabOrderWorkType(x.Id, x.Name, x.ProviderId, x.ReferencePrice, x.Warranty)).ToListAsync(ct);
        var dentists = await DentistOptionsAsync(dossier.BranchId, ct);
        var branch = await db.Set<SchedulingBranch>().AsNoTracking().Where(x => x.Id == dossier.BranchId)
            .Select(x => new LabOrderBranch(x.Name, x.Address, x.Phone)).SingleAsync(ct); // Letterhead of the printed slip.
        return new(order == null ? null : ToDto(order), new(patient.FullName, patient.PatientCode, age, patient.Gender),
            new(labs, types, dentists, dentists.Any(d => d.Id == activity.PerformerId) ? activity.PerformerId : null), branch);
    }

    private async Task<List<LabOrderDentist>> DentistOptionsAsync(int branchId, CancellationToken ct) =>
        await (from member in db.SchedulingMembers.AsNoTracking()
            join staff in db.Employees.AsNoTracking() on member.EmployeeId equals staff.Id
            where member.BranchId == branchId && member.Active && member.CanDentist orderby staff.FullName
            select new LabOrderDentist(staff.Id, staff.FullName)).ToListAsync(ct);

    public async Task<LabOrderDto> SaveLabOrderAsync(int actorId, Guid dossierId, Guid activityId, SaveLabOrderRequest r, CancellationToken ct)
    {
        await access.RequireAsync(actorId, "treatment.lab.manage", ct);
        var dossier = await DossierAsync(actorId, dossierId, ct);
        var activity = await LabActivityAsync(dossierId, activityId, ct);
        var code = Clean(r.Code); var work = Clean(r.WorkName); var note = Clean(r.Note); var material = Clean(r.Material); var warranty = Clean(r.Warranty);
        var teeth = (r.Teeth ?? []).Select(x => x.Trim()).ToArray(); var shapes = (r.BridgeShapes ?? []).Select(x => x.Trim()).ToArray();
        var shade = (r.Shade ?? []).Where(x => !string.IsNullOrWhiteSpace(x.Value)).ToDictionary(x => x.Key.Trim(), x => x.Value.Trim());
        if (!LabOrderRules.OrderValid(code, work, note, material, warranty, r.OrderedOn, r.DueOn, r.DeliveredOn,
                r.Quantity, r.TotalFeeVnd, r.PaidVnd)
            || !LabOrderRules.SpecValid(r.MarginOuter, r.MarginInner, r.MarginSide, shapes, r.IsChild, teeth, shade))
            throw Error("MSG04");
        if (!(await DentistOptionsAsync(dossier.BranchId, ct)).Any(d => d.Id == r.DentistId)) throw Error("MSG04");
        if (r.LabProviderId is { } lab && !await db.Set<CatalogProvider>().AnyAsync(x => x.Id == lab && x.IsActive && (x.Type == "Lab" || x.Type == "Both"), ct)) throw Error("MSG04");
        if (r.LabWorkTypeId is { } type && !await db.LabWorkTypes.AnyAsync(x => x.Id == type, ct)) throw Error("MSG04");
        if (code != null && await (
            from x in db.LabOrders
            join a in db.ClinicalActivities on x.ActivityId equals a.Id
            join d in db.TreatmentDossiers on a.DossierId equals d.Id
            where d.BranchId == dossier.BranchId && x.Code == code && x.ActivityId != activityId
            select x.Id).AnyAsync(ct)) throw Error("MSG41", 409);

        var order = await db.LabOrders.SingleOrDefaultAsync(x => x.ActivityId == activityId, ct);
        var now = clock.GetUtcNow();
        if (order == null)
        {
            order = new LabOrder { ActivityId = activityId };
            db.Add(order);
            order.StatusLogs.Add(new LabOrderStatusLog { LabOrderId = order.Id, ToStatus = LabOrderStatus.NotSent, ChangedAt = now, ChangedBy = actorId });
        }
        else if (r.ExpectedVersion != order.Version) throw Error("MSG41", 409);
        else
        {
            if (r.TotalFeeVnd < await PatientPaidLabAsync(order.Id, ct)) throw Error("MSG41", 409);
            order.Version++;
        }
        order.Code = code; order.OrderedOn = r.OrderedOn; order.DueOn = r.DueOn; order.DeliveredOn = r.DeliveredOn; order.DentistId = r.DentistId;
        order.LabProviderId = r.LabProviderId; order.LabWorkTypeId = r.LabWorkTypeId; order.WorkName = work;
        order.Note = note; order.Quantity = r.Quantity; order.TotalFeeVnd = r.TotalFeeVnd; order.PaidVnd = r.PaidVnd;
        order.Spec = new LabOrderSpec
        {
            MarginOuter = Clean(r.MarginOuter), MarginInner = Clean(r.MarginInner), MarginSide = Clean(r.MarginSide),
            BridgeShapes = shapes, IsChild = r.IsChild, Teeth = teeth, Shade = shade,
            Material = material, Warranty = warranty, SentOn = order.Spec.SentOn, ReceivedOn = order.Spec.ReceivedOn
        };
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { throw Error("MSG41", 409); }
        return ToDto(order);
    }

    public async Task DeleteLabOrderAsync(int actorId, Guid dossierId, Guid activityId, CancellationToken ct)
    {
        await access.RequireAsync(actorId, "treatment.lab.manage", ct);
        await DossierAsync(actorId, dossierId, ct);
        var order = await (
            from x in db.LabOrders.AsNoTracking()
            join a in db.ClinicalActivities.AsNoTracking() on x.ActivityId equals a.Id
            where x.ActivityId == activityId && a.DossierId == dossierId
            select new { x.Id, x.Version }
        ).SingleOrDefaultAsync(ct) ?? throw Error("MSG42", 404);
        if (await PatientPaidLabAsync(order.Id, ct) > 0) throw Error("MSG41", 409);
        // EF cannot delete a tracked row whose JSONB status history has entries, so delete directly and keep the Version concurrency check.
        if (await db.LabOrders.Where(x => x.Id == order.Id && x.Version == order.Version).ExecuteDeleteAsync(ct) == 0)
            throw Error("MSG41", 409);
    }

    private async Task<long> PatientPaidLabAsync(Guid labOrderId, CancellationToken ct) =>
        (await DCMS.Infrastructure.Features.Finance.PaymentLedger.PaidForLabOrdersAsync(db, [labOrderId], ct))
            .GetValueOrDefault(labOrderId);
}

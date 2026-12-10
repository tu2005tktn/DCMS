using DCMS.Application.Common;
using DCMS.Application.Features.Treatment;
using DCMS.Domain.Features.Finance;
using DCMS.Domain.Features.Scheduling;
using Microsoft.EntityFrameworkCore;

namespace DCMS.Infrastructure.Features.Treatment;

// Phiếu đồng ý điều trị (spec: docs/specs/TREATMENT-CONSENT-FORM.vi.md). Read-only: nothing is stored;
// the signed paper is kept by uploading its scan as a ConsentForm clinical document.
public sealed partial class TreatmentDossierService
{
    public async Task<TreatmentConsentForm> ConsentFormAsync(int actorId, Guid dossierId, CancellationToken ct)
    {
        var dossier = await DossierAsync(actorId, dossierId, ct);
        var branch = await db.Set<SchedulingBranch>().AsNoTracking().Where(x => x.Id == dossier.BranchId)
            .Select(x => new { x.Name, x.Address, x.Phone }).SingleAsync(ct);
        var patient = await db.Patients.AsNoTracking().Where(x => x.Id == dossier.PatientId)
            .Select(x => new { x.PatientCode, x.FullName, x.BirthDate, x.Gender, x.Phone, x.Address, x.Details }).SingleAsync(ct);
        var dentist = await db.Employees.AsNoTracking().Where(x => x.Id == dossier.DentistId)
            .Select(x => x.FullName).SingleOrDefaultAsync(ct);
        var historyIds = patient.Details.IntakeHistoryIds;
        var history = historyIds.Length == 0 ? []
            : await db.ReferenceEntries.AsNoTracking().Where(x => historyIds.Contains(x.Id))
                .OrderBy(x => x.Name).Select(x => x.Name).ToArrayAsync(ct);
        var advance = await db.Payments.AsNoTracking()
            .Where(x => x.DossierId == dossierId && x.Kind == PaymentKinds.AdvanceReceived)
            .SumAsync(x => (long?)x.AmountVnd, ct) ?? 0;

        var items = dossier.Items.OrderBy(x => x.PlannedOrder).Select((x, i) =>
        {
            var gross = Gross(x);
            var discount = DiscountAmount(x);
            return new TreatmentConsentFormItem(i + 1, x.ServiceName, x.Region, x.Unit, x.Quantity,
                x.AgreedUnitPriceVnd, discount, gross - discount, x.EstimatedStart);
        }).ToArray();
        var grossTotal = items.Sum(x => x.NetVnd + x.DiscountVnd);
        var discountTotal = items.Sum(x => x.DiscountVnd);
        var net = grossTotal - discountTotal;

        return new TreatmentConsentForm(dossier.Id, dossier.Code, dossier.State, dossier.StartedOn, dossier.Diagnosis,
            await CurrentPlanVersionAsync(dossier.Id, dossier.Items.Count > 0, ct),
            branch.Name, branch.Address, branch.Phone,
            patient.PatientCode, patient.FullName, patient.BirthDate, patient.Gender, patient.Phone, patient.Address,
            patient.Details.GuardianName, patient.Details.GuardianRelationship, patient.Details.GuardianPhone,
            history, Clean(patient.Details.IntakeHistoryOther), dentist,
            items, grossTotal, discountTotal, net, VietnameseAmountWords.Vnd(net), advance);
    }
}

using DCMS.Application.Features.Treatment;
using DCMS.Domain.Features.Finance;
using DCMS.Domain.Features.Treatment;
using DCMS.Infrastructure.Features.Finance;
using DCMS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DCMS.Infrastructure.Features.Treatment;

public sealed record PatientDossierPayments(OwnTreatmentPaymentItem[] Items, long AdvanceBalanceVnd);

// What a patient may read about work and money on treatment sheets, shared by their own record and by the record a
// family member was granted. The caller must pass only dossiers the reader is allowed to see.
public static class TreatmentPatientRecords
{
    public static PerformedTreatmentItem[] Performed(TreatmentDossier dossier, IEnumerable<ClinicalActivity> activities) =>
        activities.Where(activity => activity.DossierId == dossier.Id).Select(activity =>
            new PerformedTreatmentItem(activity.Id, activity.PerformedAt,
                activity.ServiceNameSnapshot ?? dossier.Items.FirstOrDefault(item => item.Id == activity.ItemId)?.ServiceName ?? "Dịch vụ điều trị",
                activity.Region, activity.Quantity, activity.Unit,
                string.IsNullOrWhiteSpace(activity.Outcome) ? null : activity.Outcome)).ToArray();

    // Same list after the treatment sheet's edits and deletes (dossier events) are applied.
    public static PerformedTreatmentItem[] Performed(TreatmentDossier dossier, IEnumerable<DCMS.Application.Features.Treatment.ActivityDto> activities) =>
        activities.Where(activity => activity.DossierId == dossier.Id && !activity.SheetDeleted).Select(activity =>
            new PerformedTreatmentItem(activity.Id, activity.PerformedAt,
                activity.ServiceNameSnapshot ?? dossier.Items.FirstOrDefault(item => item.Id == activity.ItemId)?.ServiceName ?? "Dịch vụ điều trị",
                activity.Region, activity.Quantity, activity.Unit,
                string.IsNullOrWhiteSpace(activity.Outcome) ? null : activity.Outcome)).ToArray();

    // Only dossiers with money received from the patient have an entry. Applied deposits move money received
    // earlier and a pending PayOS order has no payment yet, so neither is listed.
    public static async Task<IReadOnlyDictionary<Guid, PatientDossierPayments>> PaymentsAsync(DcmsDbContext db,
        IReadOnlyList<TreatmentDossier> dossiers, CancellationToken ct)
    {
        if (dossiers.Count == 0) return new Dictionary<Guid, PatientDossierPayments>();
        var dossierIds = dossiers.Select(x => x.Id).ToArray();
        var rows = await db.Payments.AsNoTracking()
            .Where(x => dossierIds.Contains(x.DossierId)
                && (x.Kind == PaymentKinds.TreatmentPayment || x.Kind == PaymentKinds.AdvanceReceived))
            .Select(x => new { x.Id, x.DossierId, x.PatientId, x.BranchId, x.Kind, x.Method, x.AmountVnd, x.PaidOn,
                x.Source, x.LegacyTable })
            .ToArrayAsync(ct);
        var dossierById = dossiers.ToDictionary(x => x.Id);
        var payments = rows.Where(x => x.PatientId == dossierById[x.DossierId].PatientId
                // Payments of the finance tables removed in 11/2026 were not checked against the branch.
                && (x.Source == PaymentSources.Legacy || x.BranchId == dossierById[x.DossierId].BranchId))
            .Select(x => (x.DossierId, Item: new OwnTreatmentPaymentItem(x.Id, x.PaidOn, x.Method ?? "", x.AmountVnd,
                x.Source == PaymentSources.Legacy
                    ? x.LegacyTable == "PAYMENT_RECEIPT" ? "PaymentReceipt" : "DossierPayment"
                    : x.Kind == PaymentKinds.AdvanceReceived ? "Advance" : "TreatmentPayment")))
            .ToArray();
        var result = new Dictionary<Guid, PatientDossierPayments>();
        if (payments.Length == 0) return result;
        // The part of the deposits not used yet, so the patient's total does not count it as already paid.
        var balances = await PaymentLedger.AdvanceBalancesAsync(db, payments.Select(x => x.DossierId).Distinct().ToArray(), ct);
        foreach (var group in payments.GroupBy(x => x.DossierId))
            result[group.Key] = new(group.Select(x => x.Item).OrderByDescending(x => x.PaidOn).ToArray(),
                Math.Max(0, balances.GetValueOrDefault(group.Key)));
        return result;
    }
}

using DCMS.Domain.Features.Treatment;

namespace DCMS.Domain.Features.Finance;

// Finance statistics screen: period, per-dossier totals and the forfeitable deposit.
public static class FinanceStatisticsRules
{
    // The period may be open on either side but not reversed; a branch filter is a positive id.
    public static bool QueryValid(DateOnly? from, DateOnly? to, int? branchId) => !(from > to || branchId is < 1);

    public static bool InPeriod(DateOnly date, DateOnly? from, DateOnly? to) =>
        !(from.HasValue && date < from.Value || to.HasValue && date > to.Value);

    // What counts as paid on one line: never negative and never more than the line costs.
    public static long PaidWithin(long paidVnd, long costVnd) => Math.Clamp(paidVnd, 0, costVnd);

    // A cancelled dossier keeps only what was paid and owes nothing more.
    public static (long BilledVnd, long DueVnd) Totals(string dossierState, long billedVnd, long paidVnd) =>
        dossierState == TreatmentDossierStates.Cancelled
            ? (Math.Min(billedVnd, paidVnd), 0)
            : (billedVnd, Math.Max(0, billedVnd - paidVnd));

    // An open dossier with only an untouched deposit (nothing posted, no lab fee, nothing allocated) can have it forfeited.
    public static bool CanForfeitDeposit(string dossierState, long postedVnd, long labCostVnd, long allocatedVnd,
        long treatmentReceivedVnd, long advanceReceivedVnd) =>
        dossierState == TreatmentDossierStates.Open && postedVnd == 0 && labCostVnd == 0 && allocatedVnd == 0
        && treatmentReceivedVnd == advanceReceivedVnd && advanceReceivedVnd > 0;
}

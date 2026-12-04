namespace DCMS.Domain.Features.Finance;

public static class FinanceAuditTypes
{
    public const string Ledger = "FinanceLedger";
    public const string LegacyArchive = "FinanceLegacyArchive";
    public const string PayOsOrder = "FinancePayOsOrder";
    public const string PayOsCancelled = "FinancePayOsCancelled";
}

public static class FinanceLedgerActions
{
    public const string TreatmentCashPayment = "TreatmentCashPayment";
    public const string TreatmentTransferPayment = "TreatmentTransferPayment";
    public const string AdvanceCash = "AdvanceCash";
    public const string AdvanceTransfer = "AdvanceTransfer";
    public const string AdvanceApplied = "AdvanceApplied";
    public const string AdvanceForfeited = "AdvanceForfeited";
    public const string DossierCancelled = "DossierCancelled";
}

public static class TreatmentPaymentRules
{
    public static long MinimumLab30Percent(long totalFeeVnd) =>
        totalFeeVnd <= 0 ? 0 : checked((totalFeeVnd * 3 + 9) / 10);

    public static bool MeetsLabMinimum(long alreadyPaidVnd, long payingNowVnd, long minimumRequiredVnd) =>
        alreadyPaidVnd + payingNowVnd >= minimumRequiredVnd;
}

namespace DCMS.Domain.Features.Finance;

// What a lab order still owes and how much of it must be paid before other services (the 30% rule).
public readonly record struct LabDue(Guid LabOrderId, long DueVnd, long PaidVnd, long MinimumVnd);

// One line of a payment: money put on a clinical activity or on a lab order.
public readonly record struct PaymentLine(Guid TargetId, long AmountVnd);

// How treatment money is priced, capped and spread (SRS UC-39, UC-45; GBR-62..67). See Payment for the ledger.
public static class PaymentRules
{
    // Upper bound of one payment, deposit or PayOS order.
    public const long MaxAmountVnd = 1_000_000_000_000L;

    // A PayOS QR order can be paid for this long after it is created.
    public static readonly TimeSpan PayOsOrderLifetime = TimeSpan.FromMinutes(30);

    public const int ForfeitReasonMaxLength = 500;
    public const int CancelReasonMaxLength = 1000;

    // The part of a lab fee the patient pays before other services: 30%, rounded up to the next đồng.
    public static long LabMinimumVnd(long totalFeeVnd) => checked((totalFeeVnd * 3 + 9) / 10);

    // What a performed activity costs the patient: quantity × price snapshot, rounded half away from zero,
    // less its discount snapshot; never below zero.
    public static long ActivityPriceVnd(decimal quantity, decimal priceSnapshotVnd, long discountSnapshotVnd)
    {
        var gross = checked((long)Math.Round(quantity * priceSnapshotVnd, MidpointRounding.AwayFromZero));
        return Math.Max(0, gross - discountSnapshotVnd);
    }

    // What an agreed plan item is expected to cost, for the payment estimate. Unlike TreatmentPlanRules.ItemDiscount
    // it accepts any stored data: a discount above the gross gives zero, and a non-percent value counts as an amount.
    public static long PlannedItemVnd(decimal quantity, long agreedUnitPriceVnd, string? discountType, decimal? discountValue)
    {
        var gross = checked((long)Math.Round(quantity * agreedUnitPriceVnd, MidpointRounding.AwayFromZero));
        var discount = discountType == "Percent" && discountValue.HasValue
            ? (long)Math.Round(gross * (discountValue.Value / 100m), MidpointRounding.AwayFromZero)
            : (long)Math.Round(discountValue ?? 0m, MidpointRounding.AwayFromZero);
        return Math.Max(0L, gross - discount);
    }

    // The treatment is expected to cost what has been performed, or the agreed plan if that is more.
    public static long EstimatedTotalVnd(long performedCostVnd, long plannedTotalVnd) => Math.Max(performedCostVnd, plannedTotalVnd);

    // The largest new deposit: what is left of the estimate after payments and the unused deposit. Without an
    // estimate there is no cap (callers check MaxAdvanceApplies first).
    public static long MaxAdvanceVnd(long estimatedTotalVnd, long paidVnd, long unusedAdvanceVnd) =>
        estimatedTotalVnd > 0 ? Math.Max(0L, estimatedTotalVnd - paidVnd - unusedAdvanceVnd) : 0L;

    public static bool AdvanceWithinCap(long amountVnd, long estimatedTotalVnd, long maxAdvanceVnd) =>
        estimatedTotalVnd <= 0 || amountVnd <= maxAdvanceVnd;

    // New money for services or lab fees is taken only once the dossier's deposit is used up; otherwise the
    // deposit would be left with nothing to pay for.
    public static bool MustUseAdvanceFirst(long unusedAdvanceVnd) => unusedAdvanceVnd > 0;

    // Requested lines: at least one, every amount positive, no activity or lab order twice.
    public static bool LinesValid(IReadOnlyCollection<PaymentLine> services, IReadOnlyCollection<PaymentLine> labs) =>
        (services.Count > 0 || labs.Count > 0)
        && services.All(x => x.AmountVnd > 0) && labs.All(x => x.AmountVnd > 0)
        && services.Select(x => x.TargetId).Distinct().Count() == services.Count
        && labs.Select(x => x.TargetId).Distinct().Count() == labs.Count;

    // The sum of the lines, or null when it overflows.
    public static long? TotalVnd(IEnumerable<PaymentLine> services, IEnumerable<PaymentLine> labs)
    {
        try { return checked(services.Sum(x => x.AmountVnd) + labs.Sum(x => x.AmountVnd)); }
        catch (OverflowException) { return null; }
    }

    // Each lab line pays an existing lab order at most what it still owes, once. A payment that also settles services
    // must first bring every lab order up to its 30% minimum.
    public static bool LabPaymentValid(IReadOnlyCollection<LabDue> labs, bool paysServices, IReadOnlyCollection<PaymentLine> labLines)
    {
        if (labLines.Any(x => x.AmountVnd <= 0 ||
            labs.All(lab => lab.LabOrderId != x.TargetId || x.AmountVnd > lab.DueVnd))) return false;
        if (labLines.Select(x => x.TargetId).Distinct().Count() != labLines.Count) return false;
        return !paysServices || labs.All(lab =>
            lab.PaidVnd + labLines.Where(x => x.TargetId == lab.LabOrderId).Sum(x => x.AmountVnd) >= lab.MinimumVnd);
    }

    // A new deposit first covers what lab orders still lack of their 30% minimum, in the order given.
    public static PaymentLine[] AdvanceToLabs(IEnumerable<LabDue> labs, long amountVnd)
    {
        var result = new List<PaymentLine>();
        foreach (var lab in labs)
        {
            var applied = Math.Min(amountVnd, Math.Max(0, lab.MinimumVnd - lab.PaidVnd));
            if (applied > 0) result.Add(new(lab.LabOrderId, applied));
            amountVnd -= applied;
        }
        return result.ToArray();
    }

    // A deposit kept because the patient never came needs a reason.
    public static bool ForfeitReasonValid(string? reason) => reason is { Length: > 0 and <= ForfeitReasonMaxLength };

    // How one deposit row moves the unused deposit: a deposit received adds what was not taken for lab fees,
    // a deposit applied later uses it up; other payments do not touch it.
    public static long AdvanceBalanceChangeVnd(string kind, long amountVnd, long labShareVnd) => kind switch
    {
        PaymentKinds.AdvanceReceived => amountVnd - labShareVnd,
        PaymentKinds.AdvanceApplied => -amountVnd,
        _ => 0
    };

    // A payment on the patient's own record belongs to the dossier's patient and branch. Payments of the finance
    // tables removed in 11/2026 (Legacy) were not checked against the branch, so only the patient is compared.
    public static bool ShownOnPatientRecord(int paymentPatientId, int paymentBranchId, string source,
        int dossierPatientId, int dossierBranchId) =>
        paymentPatientId == dossierPatientId && (source == PaymentSources.Legacy || paymentBranchId == dossierBranchId);

    // The kind a payment is listed as on the patient's record.
    public static string PatientRecordKind(string kind, string source, string? legacyTable) =>
        source == PaymentSources.Legacy
            ? legacyTable == "PAYMENT_RECEIPT" ? "PaymentReceipt" : "DossierPayment"
            : kind == PaymentKinds.AdvanceReceived ? "Advance" : "TreatmentPayment";
}

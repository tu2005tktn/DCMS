using DCMS.Domain.Features.Scheduling;

namespace DCMS.Domain.Features.Treatment;

// ClinicalActivity.FeeStatus: whether the work performed has produced a fee for the patient.
public static class ClinicalFeeStatuses
{
    public const string Unavailable = "Unavailable";
    public const string NotRequested = "NotRequested";   // free work: nothing to charge
    public const string NeedsRule = "NeedsRule";         // priced per package: the clinic must decide the charge
    public const string NeedsAdjustment = "NeedsAdjustment"; // the sheet changed the money after the fee was posted
    public const string Pending = "Pending";
    public const string Posted = "Posted";
}

public static class ClinicalFeeRules
{
    // The status of an activity that is not charged when it is recorded, or null when a fee must be posted.
    public static string? StatusWithoutCharge(decimal priceSnapshotVnd, string unit) =>
        priceSnapshotVnd == 0 ? ClinicalFeeStatuses.NotRequested
        : unit == ServiceUnits.Package ? ClinicalFeeStatuses.NeedsRule
        : null;

    // A plan item's approved discount is spread over the times it is performed, in proportion to the quantity done.
    // The last performance takes what is left, so rounding never loses or adds money. Never above this performance's
    // gross, never below zero.
    public static long DiscountShare(long approvedVnd, long usedVnd, decimal itemQuantity, decimal performedBefore,
        decimal quantity, long grossVnd)
    {
        var share = checked((long)decimal.Round(approvedVnd * quantity / itemQuantity, 0, MidpointRounding.AwayFromZero));
        if (performedBefore + quantity == itemQuantity) share = approvedVnd - usedVnd;
        return ClampDiscount(grossVnd, Math.Min(approvedVnd - usedVnd, share));
    }

    public static long ClampDiscount(long grossVnd, long discountVnd) => Math.Min(grossVnd, Math.Max(0, discountVnd));
}

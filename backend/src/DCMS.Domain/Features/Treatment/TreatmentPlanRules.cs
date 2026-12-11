namespace DCMS.Domain.Features.Treatment;

public static class TreatmentPlanRules
{
    public static long Gross(decimal quantity, long unitPrice) => checked((long)decimal.Round(
        quantity * unitPrice, 0, MidpointRounding.AwayFromZero));

    public static long Discount(long gross, string type, decimal value)
    {
        if (gross < 0 || type is not ("Fixed" or "Percent") || value <= 0 ||
            type == "Fixed" && decimal.Truncate(value) != value ||
            type == "Percent" && value > 100) throw new ArgumentOutOfRangeException(nameof(value));
        var amount = decimal.Round(type == "Percent" ? gross * value / 100m : value,
            0, MidpointRounding.AwayFromZero);
        if (amount > gross) throw new ArgumentOutOfRangeException(nameof(value));
        return checked((long)amount);
    }

    // The sheet names a fixed-amount discount "VND"; it is stored as "Fixed".
    public static string? DiscountKind(string? type) => type == "VND" ? "Fixed" : type;

    // The discount in VND for a sheet row, or null when the input is not a valid discount (negative value, unknown type,
    // fractional fixed amount, over 100 % or over the gross). A zero value means no discount, whatever the type.
    public static long? CheckedDiscount(long gross, string? type, decimal value)
    {
        if (value < 0) return null;
        if (value == 0) return 0;
        if (type is not ("Fixed" or "Percent")) return null;
        try { return Discount(gross, type, value); }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    // A discount must say why it was given.
    public static bool DiscountNeedsReason(decimal value, string? reason) => value > 0 && string.IsNullOrWhiteSpace(reason);

    // A row that gives only its total: the unit price is the total divided by the quantity (TreatmentSheetRules.RowWithinLimits
    // already rejected a total that does not divide evenly).
    public static long UnitPriceFromCost(long costVnd, decimal quantity) => checked((long)(costVnd / quantity));

    public static long ItemGross(TreatmentItem item) => Gross(item.Quantity, item.AgreedUnitPriceVnd);

    // The discount stored on an agreed plan item (0 when none).
    public static long ItemDiscount(TreatmentItem item) =>
        item.DiscountType is "Fixed" or "Percent" && item.DiscountValue is > 0
            ? Discount(ItemGross(item), item.DiscountType, item.DiscountValue.Value)
            : 0;
}

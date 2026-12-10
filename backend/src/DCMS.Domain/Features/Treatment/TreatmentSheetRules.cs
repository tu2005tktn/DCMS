namespace DCMS.Domain.Features.Treatment;

public static class TreatmentSheetRules
{
    public static bool IsFdi(int tooth) => tooth / 10 is >= 1 and <= 4 && tooth % 10 is >= 1 and <= 8
        || tooth / 10 is >= 5 and <= 8 && tooth % 10 is >= 1 and <= 5;

    public static bool ValidQuantity(decimal quantity, string unit) => quantity > 0
        && decimal.Round(quantity, 3) == quantity
        && (!DCMS.Domain.Features.Scheduling.ServiceUnits.Countable.Contains(unit) || quantity == decimal.Truncate(quantity));

    // How the teeth of a row are stored and shown: "11, 12". RegionWithinScope reads this form back.
    public static string JoinRegions(string[]? regions) => string.Join(", ", regions ?? []);

    // Field limits of one sheet row (plan item or performed activity), checked before any lookup.
    public static bool RowWithinLimits(int serviceId, int dentistId, decimal quantity, long costVnd, long? unitPriceVnd,
        string? note, string? region, string[]? regions, int? estimatedMinutes, string? labWork)
    {
        if (labWork?.Length > 1000 || estimatedMinutes is < 1 or > 480) return false;
        if (serviceId < 1 || dentistId < 1 || costVnd < 0 || costVnd > 9_000_000_000_000_000L || quantity <= 0
            || quantity > 999999 || decimal.Round(quantity, 3) != quantity
            || unitPriceVnd is < 0 or > 1_000_000_000_000L || note?.Length > 1000 || region?.Length > 80
            || (regions?.Length ?? 0) > 32 || regions?.Any(x => !int.TryParse(x, out var n) || !IsFdi(n)) == true
            || JoinRegions(regions).Length > 80) return false;
        // Without an explicit unit price the total must split evenly over the quantity.
        return unitPriceVnd != null || costVnd / quantity == decimal.Truncate(costVnd / quantity);
    }

    public static bool RegionWithinScope(string? agreed, string? actual)
    {
        if (string.Equals(agreed?.Trim(), actual?.Trim(), StringComparison.Ordinal)) return true;
        var planned = (agreed ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries);
        var performed = (actual ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries);
        return planned.Length > 0 && performed.Length > 0
            && planned.All(x => int.TryParse(x, out var tooth) && IsFdi(tooth))
            && performed.All(x => planned.Contains(x, StringComparer.Ordinal));
    }
}

namespace DCMS.Domain.Features.Treatment;

// What a lab order (phiếu labo) may contain and how its patient payment is shown. See docs/specs/LAB-ORDER.md.
public static class LabOrderRules
{
    public static readonly string[] Margins = ["Vai", "Vát", "Lưỡi dao", "Mỏng dần"];
    public static readonly string[] BridgeShapes = ["saddle", "semi-saddle", "ovoid", "t-ridge"];
    // FDI permanent teeth 11-48 and primary teeth 51-85.
    public static readonly IReadOnlySet<string> AdultTeeth = BuildTeeth([1, 2, 3, 4], 8);
    public static readonly IReadOnlySet<string> ChildTeeth = BuildTeeth([5, 6, 7, 8], 5);
    // Shade is recorded per tooth third / area, numbered 1-6 on the form.
    public static readonly string[] ShadeSlots = ["1", "2", "3", "4", "5", "6"];

    private static HashSet<string> BuildTeeth(int[] quadrants, int count) =>
        quadrants.SelectMany(q => Enumerable.Range(1, count).Select(n => $"{q}{n}")).ToHashSet();

    // Order header: `code`, `workName`, `note`, `material`, `warranty` are already trimmed (null when blank).
    public static bool OrderValid(string? code, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? workName, string? note, string? material, string? warranty,
        DateOnly orderedOn, DateOnly? dueOn, DateOnly? deliveredOn, int quantity, long totalFeeVnd, long paidVnd) =>
        !(code?.Length > 40 || workName is null || workName.Length > 160 || note?.Length > 1000 || material?.Length > 100
          || warranty?.Length > 100 || orderedOn.Year < 2000 || dueOn < orderedOn || deliveredOn < orderedOn
          || quantity is < 1 or > 999 || totalFeeVnd < 0 || paidVnd < 0 || paidVnd > totalFeeVnd
          || totalFeeVnd > 9_000_000_000_000_000L);

    // Technical spec. Margins are checked as typed (a blank margin means none); `bridgeShapes` and `teeth` are trimmed;
    // `shade` holds only non-blank, trimmed entries.
    public static bool SpecValid(string? marginOuter, string? marginInner, string? marginSide, string[] bridgeShapes,
        bool isChild, string[] teeth, IReadOnlyDictionary<string, string> shade)
    {
        var allowedTeeth = isChild ? ChildTeeth : AdultTeeth;
        return !(new[] { marginOuter, marginInner, marginSide }.Any(m => !string.IsNullOrEmpty(m) && !Margins.Contains(m))
            || bridgeShapes.Any(s => !BridgeShapes.Contains(s)) || bridgeShapes.Distinct().Count() != bridgeShapes.Length
            || teeth.Length > 32 || teeth.Any(t => !allowedTeeth.Contains(t)) || teeth.Distinct().Count() != teeth.Length
            || shade.Any(s => !ShadeSlots.Contains(s.Key) || s.Value.Length > 20));
    }

    // How much of the lab fee the patient has paid, capped to the fee, and the status shown for it.
    public static (long PaidVnd, string Status) PatientPayment(long totalFeeVnd, long paidVnd)
    {
        var paid = Math.Clamp(paidVnd, 0, totalFeeVnd);
        var status = totalFeeVnd <= 0 ? "NoFee" : paid >= totalFeeVnd ? "Paid" : paid > 0 ? "Partial" : "Unpaid";
        return (paid, status);
    }
}

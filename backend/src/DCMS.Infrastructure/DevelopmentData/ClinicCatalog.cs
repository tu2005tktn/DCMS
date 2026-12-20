using System.Text.Json;

namespace DCMS.Infrastructure.DevelopmentData;

// The clinic's standard catalogs (clinic-catalog.json, embedded in this assembly): services with reference prices,
// treatment plan templates, materials with their usual purchase pack, lab work types, medicines and reference lists
// (ICD-10 diagnoses, patient sources, occupations, care types).
internal sealed record ClinicCatalog(
    ClinicCatalog.Service[] Services, ClinicCatalog.Plan[] TreatmentPlans, ClinicCatalog.Material[] Materials,
    ClinicCatalog.LabWork[] LabWorkTypes, ClinicCatalog.Medicine[] Medicines, ClinicCatalog.Reference[] References)
{
    internal sealed record Service(string Name, string Unit, int Minutes, bool PublicBookable, bool InitialExamination, long? PriceVnd);
    internal sealed record Plan(string Name, PlanItem[] Items);
    internal sealed record PlanItem(string Service, int? Minutes, long CostVnd, string? Note);
    // ConversionFactor: usage units in one purchase unit. FirstLot and SecondLot: quantities of the two seeded purchases.
    internal sealed record Material(string Category, string Name, string UsageUnit, string PurchaseUnit, decimal ConversionFactor,
        long PurchasePriceVnd, int? ShelfLifeMonths, decimal FirstLot, decimal SecondLot);
    internal sealed record LabWork(string Code, string Name, string Unit, long? PriceVnd, string? Warranty);
    internal sealed record Medicine(string Code, string Name, string BaseUnit, long? PriceVnd, string? ActiveIngredient,
        string? Strength, string? DosageForm, string? Packaging, string? Instructions);
    internal sealed record Reference(string Kind, string? Code, string Name, string? Description);

    public static ClinicCatalog Load()
    {
        const string resource = "DCMS.Infrastructure.DevelopmentData.clinic-catalog.json";
        using var stream = typeof(ClinicCatalog).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Missing embedded resource {resource}.");
        return JsonSerializer.Deserialize<ClinicCatalog>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    }
}

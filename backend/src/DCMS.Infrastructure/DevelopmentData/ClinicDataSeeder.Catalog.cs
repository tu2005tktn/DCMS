using System.Text.Json;
using DCMS.Application.Features.SystemSettings;
using DCMS.Domain.Features.Scheduling;
using DCMS.Domain.Features.SystemSettings;
using DCMS.Domain.Features.Treatment;
using DCMS.Infrastructure.Features.SystemSettings;
using Microsoft.EntityFrameworkCore;

namespace DCMS.Infrastructure.DevelopmentData;

public sealed partial class ClinicDataSeeder
{
    private sealed class BranchData
    {
        public required SchedulingBranch Branch { get; init; }
        public Dictionary<string, SchedulingService> Services { get; } = new(StringComparer.Ordinal);
    }

    private static readonly (string Code, string Name, string Address, string Phone, string Email, int Chairs)[] BranchRows =
    [
        (MainBranchCode, "Nha khoa Ngọc Khang - Cơ sở Chương Mỹ", "86 Quốc lộ 6, xã Chương Mỹ, Hà Nội", "024 0000 0101", "chuongmy@ngockhang.example", 4),
        (SecondBranchCode, "Nha khoa Ngọc Khang - Cơ sở Sơn Tây", "25 phố Quang Trung, phường Sơn Tây, Hà Nội", "024 0000 0102", "sontay@ngockhang.example", 2),
    ];

    private static readonly (string Code, string Name, string Type, string Address, string Phone)[] ProviderRows =
    [
        ("NCC-01", "Vật tư Nha khoa Minh An", "Supplier", "Phường Hà Đông, Hà Nội", "024 0000 0201"),
        ("NCC-02", "Thiết bị Y tế Phương Nam", "Supplier", "TP. Hồ Chí Minh", "028 0000 0202"),
        ("NCC-03", "Dược phẩm - Vật tư Hòa Bình", "Supplier", "Phường Đống Đa, Hà Nội", "024 0000 0203"),
        ("LAB-01", "Labo Răng sứ Tâm Việt", "Lab", "Xã Chương Mỹ, Hà Nội", "024 0000 0301"),
        ("LAB-02", "Labo Kỹ thuật số An Phát", "Lab", "Phường Hà Đông, Hà Nội", "024 0000 0302"),
    ];

    private readonly Dictionary<string, BranchData> branches = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ReferenceEntry> diagnoses = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Guid> referenceIds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Guid> providerIds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LabWorkType> labWorkTypes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CatalogMedicine> medicines = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Guid> materialIds = new(StringComparer.Ordinal);

    private async Task SeedCatalogAsync(CancellationToken ct)
    {
        foreach (var row in BranchRows)
        {
            var branch = new SchedulingBranch { Code = row.Code, Name = row.Name, Address = row.Address, Phone = row.Phone, Email = row.Email };
            db.Add(branch);
            await db.SaveChangesAsync(ct);
            for (var number = 1; number <= row.Chairs; number++)
                await db.AddSchedulingDataAsync(new SchedulingChair
                {
                    BranchId = branch.Id, Code = $"{row.Code}-G{number}", Name = $"Ghế {number}", OpenMinute = OpenMinute, CloseMinute = CloseMinute
                });
            foreach (var member in staff.Values.Where(x => x.Branches.Contains(row.Code)))
                await db.AddSchedulingDataAsync(new SchedulingMember
                {
                    BranchId = branch.Id, EmployeeId = member.EmployeeId, CanDentist = member.Dentist, CanManageSchedules = member.UserName == "owner.demo"
                });
            var data = new BranchData { Branch = branch };
            foreach (var service in catalog.Services)
                data.Services[service.Name] = new SchedulingService
                {
                    BranchId = branch.Id, Name = service.Name, Unit = service.Unit, PublicDurationMinutes = service.Minutes,
                    PublicBookable = service.PublicBookable, IsInitialExamination = service.InitialExamination, ReferenceUnitPriceVnd = service.PriceVnd
                };
            db.AddRange(data.Services.Values);
            await db.SaveChangesAsync(ct);
            branches[row.Code] = data;
            SeedTreatmentPlans(data);
        }
        await SeedReferencesAsync(ct);
        SeedSupplies();
        db.Add(new ClinicSettingsVersion
        {
            Version = 1, EffectiveAt = At(today.AddDays(-HistoryDays), OpenMinute), ActorId = staff["owner.demo"].AccountId,
            Reason = "Thiết lập ban đầu của phòng khám", ContentJson = JsonSerializer.Serialize(GeneralSettings.Default, ClinicSettingsStore.Json)
        });
        await db.SaveChangesAsync(ct);
    }

    private void SeedTreatmentPlans(BranchData data)
    {
        foreach (var plan in catalog.TreatmentPlans)
        {
            var template = new TreatmentTemplate
            {
                BranchId = data.Branch.Id, Name = plan.Name, CreatedBy = staff["owner.demo"].AccountId, CreatedAt = At(today.AddDays(-HistoryDays), OpenMinute)
            };
            template.Items = plan.Items.Select((item, index) => new TreatmentTemplateItem
            {
                TemplateId = template.Id, Position = index + 1, ServiceId = data.Services[item.Service].Id, ServiceName = item.Service,
                EstimatedMinutes = item.Minutes, Note = item.Note, CostVnd = item.CostVnd
            }).ToList();
            db.Add(template);
        }
    }

    // Migrations already create some entries (common diagnoses, intake history, expense categories): complete them, add the rest.
    private async Task SeedReferencesAsync(CancellationToken ct)
    {
        var existing = await db.ReferenceEntries.ToListAsync(ct);
        foreach (var row in catalog.References)
        {
            var entry = existing.SingleOrDefault(x => x.Kind == row.Kind && string.Equals(x.Name, row.Name, StringComparison.OrdinalIgnoreCase));
            if (entry == null)
            {
                entry = new ReferenceEntry { Kind = row.Kind, Name = row.Name };
                db.Add(entry); existing.Add(entry);
            }
            entry.Code ??= row.Code;
            entry.Description ??= row.Description;
        }
        foreach (var entry in existing)
        {
            if (entry.Kind == "diagnoses") diagnoses[entry.Name] = entry;
            if (entry.Code != null) referenceIds[$"{entry.Kind}/{entry.Code}"] = entry.Id;
        }
    }

    private void SeedSupplies()
    {
        foreach (var row in ProviderRows)
        {
            var provider = new CatalogProvider { Code = row.Code, Name = row.Name, Type = row.Type, Address = row.Address, Phone = row.Phone };
            db.Add(provider); providerIds[row.Code] = provider.Id;
        }
        foreach (var row in catalog.LabWorkTypes)
        {
            var type = new LabWorkType { Code = row.Code, Name = row.Name, Unit = row.Unit, ReferencePrice = row.PriceVnd, Warranty = row.Warranty };
            db.Add(type); labWorkTypes[row.Code] = type;
        }
        foreach (var row in catalog.Medicines)
        {
            var medicine = new CatalogMedicine
            {
                Code = row.Code, Name = row.Name, BaseUnit = row.BaseUnit, ReferencePrice = row.PriceVnd, PrescriptionEligible = true,
                Spec = new CatalogMedicineSpec
                {
                    ActiveIngredient = row.ActiveIngredient, Strength = row.Strength, DosageForm = row.DosageForm,
                    Packaging = row.Packaging, Instructions = row.Instructions
                }
            };
            db.Add(medicine); medicines[row.Code] = medicine;
        }
        SeedMaterials();
    }

    // Two received lots per material: the opening stock, fully paid, and a recent one that is unpaid, half paid or paid.
    // A few materials also get a small lot close to its expiry date, or an order that has not arrived yet.
    private void SeedMaterials()
    {
        string[] suppliers = ["NCC-01", "NCC-02", "NCC-03"];
        var categories = new Dictionary<string, MaterialCategory>(StringComparer.Ordinal);
        for (var index = 0; index < catalog.Materials.Length; index++)
        {
            var row = catalog.Materials[index];
            if (!categories.TryGetValue(row.Category, out var category))
            {
                category = categories[row.Category] = new MaterialCategory { Name = row.Category };
                db.Add(category);
            }
            var material = new MaterialCatalogItem { Name = row.Name, CategoryId = category.Id, UsageUnit = row.UsageUnit };
            db.Add(material); materialIds[row.Name] = material.Id;

            var position = index;
            void Purchase(int lot, int enteredDaysAgo, decimal quantity, int paidHalves, DateOnly? expiresOn, bool received = true)
            {
                var entered = today.AddDays(-enteredDaysAgo);
                var total = checked((long)decimal.Round(quantity * row.PurchasePriceVnd, 0, MidpointRounding.AwayFromZero));
                db.Add(new MaterialPurchase
                {
                    MaterialId = material.Id, SupplierId = providerIds[suppliers[(position + lot) % suppliers.Length]],
                    LotNumber = $"L{entered:yyMMdd}-{position + 1:000}", EnteredOn = entered, ReceivedOn = received ? entered.AddDays(1) : null,
                    ExpiresOn = expiresOn, Quantity = quantity, Unit = row.PurchaseUnit, ConversionFactor = row.ConversionFactor,
                    UsageQuantity = quantity * row.ConversionFactor, UnitPriceVnd = row.PurchasePriceVnd, TotalVnd = total,
                    PaidVnd = total * paidHalves / 2, CreatedAt = At(entered, 9 * 60)
                });
            }
            DateOnly? Expiry(int enteredDaysAgo) => row.ShelfLifeMonths is { } months ? today.AddDays(1 - enteredDaysAgo).AddMonths(months) : null;

            Purchase(1, HistoryDays + 8 - index % 5, row.FirstLot, 2, Expiry(HistoryDays + 8));
            Purchase(2, 18 + index % 12, row.SecondLot, index % 3, Expiry(18));
            if (row.Name is "Thuốc tê Lidocaine 2% (ống 1,8 mL)" or "Glass ionomer (GIC) viên nang" or "Gel tẩy trắng tại ghế")
                Purchase(3, 90, 1, 2, today.AddDays(20));
            if (row.Name is "Găng tay y tế" or "Composite thẩm mỹ" or "Trụ Implant")
                Purchase(4, 1, row.SecondLot, 0, null, received: false);
        }
    }
}

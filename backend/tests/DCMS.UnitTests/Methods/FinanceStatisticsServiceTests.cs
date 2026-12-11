using System.Text.Json;
using DCMS.Application.Features.Authentication;
using DCMS.Application.Features.Treatment;
using DCMS.Domain.Features.Finance;
using DCMS.Domain.Features.Patients;
using DCMS.Domain.Features.SystemSettings;
using DCMS.Domain.Features.Treatment;
using DCMS.Infrastructure.Features.Finance;
using DCMS.Infrastructure.Persistence;
using DCMS.UnitTests.Create;
using Xunit;

namespace DCMS.UnitTests.Methods;

/// <summary>
/// FinanceStatisticsService.GetAsync on an EF InMemory database. Expected figures were taken from the service
/// before it was split into smaller methods (Dec 2026) and pin its behaviour: legacy imports, deposits with a lab
/// share, sheet edits/deletes, cancelled and deleted dossiers, branch and period filters, material purchases.
/// </summary>
public sealed class FinanceStatisticsServiceTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static readonly CurrentUser Owner = new(1, "owner", "Owner", "Staff", ["ClinicOwner"], ["ClinicOwner"], ["finance.statistics.read"]);
    private static DateTimeOffset At(string iso) => DateTimeOffset.Parse(iso);

    private static async Task<DcmsDbContext> SeedAsync()
    {
        var db = CreateTestKit.NewDb();
        db.Patients.AddRange(
            new PatientProfile { Id = 1, FullName = "Nguyễn A", PatientCode = "BN1" },
            new PatientProfile { Id = 2, FullName = "Trần B", PatientCode = "BN2" },
            new PatientProfile { Id = 3, FullName = "Lê C", PatientCode = "BN3" });

        var a = new TreatmentDossier { Code = "HS-A", PatientId = 1, BranchId = 1, StartedOn = new(2026, 11, 5), State = "Open", Version = 4 };
        var b = new TreatmentDossier { Code = "HS-B", PatientId = 2, BranchId = 1, StartedOn = new(2026, 11, 10), State = "Cancelled", Version = 2 };
        var c = new TreatmentDossier { Code = "HS-C", PatientId = 3, BranchId = 1, StartedOn = new(2026, 11, 12), State = "Open", Version = 1 };
        var d = new TreatmentDossier { Code = "HS-D", PatientId = 3, BranchId = 1, StartedOn = new(2026, 11, 15), State = "Deleted", Version = 3 };
        var e = new TreatmentDossier { Code = "HS-E", PatientId = 2, BranchId = 2, StartedOn = new(2026, 11, 7), State = "Completed", Version = 1 };
        var f = new TreatmentDossier { Code = "HS-F", PatientId = 1, BranchId = 1, StartedOn = new(2026, 9, 1), State = "Open", Version = 1 };
        db.TreatmentDossiers.AddRange(a, b, c, d, e, f);

        ClinicalActivity Act(TreatmentDossier dossier, string name, decimal qty, decimal price, long discount, string performed) => new()
        {
            DossierId = dossier.Id, ServiceId = 1, ServiceNameSnapshot = name, Unit = "Răng", Quantity = qty,
            PriceSnapshotVnd = price, DiscountSnapshotVnd = discount, PerformedAt = At(performed), Outcome = "Done", CreatedAt = At(performed)
        };
        var a1 = Act(a, "Trám răng", 1, 500_000, 50_000, "2026-11-05T10:00:00+07:00");
        var a2 = Act(a, "Cạo vôi", 2, 200_000, 0, "2026-11-20T23:30:00+00:00"); // clinic day 2026-11-21
        var a3 = Act(a, "Nhổ răng", 1, 300_000, 0, "2026-11-20T09:00:00+07:00");
        var b1 = Act(b, "Bọc sứ", 1, 1_000_000, 0, "2026-11-10T09:00:00+07:00");
        var e1 = Act(e, "Tẩy trắng", 1.5m, 333_333, 0, "2026-11-07T09:00:00+07:00");
        var f1 = Act(f, "Khám", 1, 100_000, 0, "2026-11-18T09:00:00+07:00");
        db.ClinicalActivities.AddRange(a1, a2, a3, b1, e1, f1);

        // a2 edited on the sheet (new price), a3 deleted from the sheet.
        db.TreatmentEvents.AddRange(
            new TreatmentEvent { DossierId = a.Id, Kind = "SheetActivityEdited", DossierVersion = 2, OccurredAt = At("2026-11-21T00:00:00Z"),
                PayloadJson = JsonSerializer.Serialize(new { ActivityId = a2.Id, SheetVersion = 1, Activity = ActivityDto.From(a2) with { PriceSnapshotVnd = 250_000, ServiceNameSnapshot = "Cạo vôi (sửa)" } }, Web) },
            new TreatmentEvent { DossierId = a.Id, Kind = "SheetActivityDeleted", DossierVersion = 3, OccurredAt = At("2026-11-21T01:00:00Z"),
                PayloadJson = JsonSerializer.Serialize(new { ActivityId = a3.Id, SheetVersion = 1, Activity = ActivityDto.From(a3) with { SheetDeleted = true } }, Web) });

        var lab = new LabOrder { ActivityId = a1.Id, WorkName = "Răng sứ", OrderedOn = new(2026, 11, 5), TotalFeeVnd = 300_000, PaidVnd = 100_000 };
        db.LabOrders.Add(lab);

        Payment Pay(TreatmentDossier dossier, string kind, string? method, long amount, string recorded, string source = PaymentSources.App,
            params PaymentAllocation[] allocations) => new()
        {
            DossierId = dossier.Id, PatientId = dossier.PatientId, BranchId = dossier.BranchId, Kind = kind, Method = method,
            AmountVnd = amount, RecordedAt = At(recorded), PaidOn = DateOnly.FromDateTime(At(recorded).Date), Source = source, Allocations = [.. allocations]
        };
        db.Payments.AddRange(
            Pay(a, PaymentKinds.TreatmentPayment, PaymentMethods.Cash, 300_000, "2026-11-05T11:00:00+07:00", PaymentSources.App,
                new PaymentAllocation { ActivityId = a1.Id, AmountVnd = 300_000 }),
            Pay(a, PaymentKinds.AdvanceReceived, PaymentMethods.Transfer, 400_000, "2026-11-04T11:00:00+07:00", PaymentSources.App,
                new PaymentAllocation { LabOrderId = lab.Id, AmountVnd = 90_000 }),
            Pay(a, PaymentKinds.AdvanceApplied, null, 100_000, "2026-11-21T11:00:00+07:00", PaymentSources.App,
                new PaymentAllocation { ActivityId = a2.Id, AmountVnd = 100_000 }),
            Pay(a, PaymentKinds.TreatmentPayment, PaymentMethods.Transfer, 50_000, "2026-11-06T11:00:00+07:00", PaymentSources.Legacy),
            Pay(a, PaymentKinds.AdvanceReceived, PaymentMethods.Cash, 70_000, "2026-11-06T11:00:00+07:00", PaymentSources.Legacy),
            Pay(a, PaymentKinds.AdvanceApplied, null, 20_000, "2026-11-06T12:00:00+07:00", PaymentSources.Legacy),
            Pay(b, PaymentKinds.TreatmentPayment, PaymentMethods.Cash, 200_000, "2026-11-10T11:00:00+07:00", PaymentSources.App,
                new PaymentAllocation { ActivityId = b1.Id, AmountVnd = 200_000 }),
            Pay(c, PaymentKinds.AdvanceReceived, PaymentMethods.Cash, 500_000, "2026-11-12T11:00:00+07:00"),
            Pay(d, PaymentKinds.AdvanceForfeited, null, 150_000, "2026-11-16T11:00:00+07:00"),
            Pay(e, PaymentKinds.TreatmentPayment, PaymentMethods.Cash, 499_999, "2026-11-07T11:00:00+07:00", PaymentSources.App,
                new PaymentAllocation { ActivityId = e1.Id, AmountVnd = 499_999 }),
            Pay(f, PaymentKinds.TreatmentPayment, PaymentMethods.Cash, 100_000, "2026-11-18T11:00:00+07:00", PaymentSources.App,
                new PaymentAllocation { ActivityId = f1.Id, AmountVnd = 100_000 }));

        var category = new MaterialCategory { Name = "Vật liệu trám" };
        var material = new MaterialCatalogItem { Name = "Composite", Category = category, CategoryId = category.Id };
        var supplier = new CatalogProvider { Name = "NCC 1", Code = "NCC1", Type = "Supplier" };
        db.Add(category); db.Add(material); db.Add(supplier);
        MaterialPurchase Buy(string on, long total, bool deleted = false, CatalogProvider? from = null) => new()
        {
            Material = material, MaterialId = material.Id, Supplier = from, SupplierId = from?.Id, EnteredOn = DateOnly.Parse(on),
            Quantity = 2, Unit = "Tuýp", UnitPriceVnd = total / 2, TotalVnd = total, PaidVnd = total, IsDeleted = deleted, CreatedAt = At(on + "T08:00:00Z")
        };
        db.MaterialPurchases.AddRange(Buy("2026-11-03", 120_000, from: supplier), Buy("2026-11-25", 80_000),
            Buy("2026-11-26", 999_000, deleted: true), Buy("2026-10-15", 60_000));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return db;
    }

    [Theory]
    //          from          to            branch  service    received   advance  remaining purchase  profit   sessions  payments advances services outstanding
    [InlineData("2026-11-01", "2026-11-30", null,   1_950_000, 2_169_999, 760_000, 760_001, 200_000,   589_999, 4,        8,       6,       3,       3)]
    [InlineData("2026-11-01", "2026-11-30", 1,      1_450_000, 1_670_000, 760_000, 760_000, 200_000,    90_000, 3,        7,       6,       2,       2)]
    [InlineData("2026-11-01", "2026-11-30", 2,        500_000,   499_999,       0,       1, 200_000,   299_999, 1,        1,       0,       1,       1)]
    [InlineData(null,         null,         null,   2_050_000, 2_269_999, 760_000, 760_001, 260_000,   529_999, 4,        9,       6,       4,       3)]
    [InlineData("2026-11-21", null,         null,           0,         0,       0,       0,  80_000,    20_000, 1,        0,       0,       0,       0)]
    [InlineData(null,         "2026-11-10", 1,      1_550_000, 1_120_000, 260_000, 760_000, 180_000,   -90_000, 1,        6,       5,       3,       1)]
    [InlineData("2026-10-01", "2026-10-31", null,           0,         0,       0,       0,  60_000,   -60_000, 0,        0,       0,       0,       0)]
    [InlineData("2025-01-01", "2025-01-31", null,           0,         0,       0,       0,       0,         0, 0,        0,       0,       0,       0)]
    public async Task GetAsync_totals_and_rows(string? from, string? to, int? branchId,
        long service, long received, long advance, long remaining, long purchase, long profit, int sessions,
        int payments, int advances, int services, int outstanding)
    {
        await using var db = await SeedAsync();
        var r = await new FinanceStatisticsService(db).GetAsync(Owner,
            from is null ? null : DateOnly.Parse(from), to is null ? null : DateOnly.Parse(to), branchId, default);

        Assert.Equal((service, received, advance, remaining, purchase, profit, sessions),
            (r.ServiceAmountVnd, r.ActualReceivedVnd, r.AdvanceReceivedVnd, r.RemainingReceivableVnd,
             r.MaterialPurchaseVnd, r.ProfitVnd, r.TreatmentSessionCount));
        Assert.Equal((payments, advances, services, outstanding),
            (r.ActualPayments.Count, r.AdvanceEntries.Count, r.ServiceDossiers.Count, r.OutstandingDossiers.Count));
        Assert.Equal(r.ActualPayments.OrderByDescending(x => x.PaidAt).Select(x => x.Id), r.ActualPayments.Select(x => x.Id));
        if (purchase > 0) Assert.Equal("material-purchases", r.ProfitEntries[^1].Id);
    }

    [Fact]
    public async Task GetAsync_november_rows()
    {
        await using var db = await SeedAsync();
        var r = await new FinanceStatisticsService(db).GetAsync(Owner, new(2026, 11, 1), new(2026, 11, 30), null, default);

        // Sessions newest first; the 23:30 UTC activity falls on the next clinic day; lab cost counts against profit.
        Assert.Equal(["HS-A:2026-11-21", "HS-F:2026-11-18", "HS-E:2026-11-07", "HS-A:2026-11-05", "material-purchases"],
            r.ProfitEntries.Select(x => x.DossierId is null ? x.Id : $"{x.DossierCode}:{x.Date:yyyy-MM-dd}"));
        Assert.Equal((390_000, 300_000, 90_000), (r.ProfitEntries[3].RevenueVnd, r.ProfitEntries[3].CostVnd, r.ProfitEntries[3].ProfitVnd));

        Assert.Contains(r.ActualPayments, x => x.Method == "Khách bỏ cọc" && x.DossierCode == "HS-D" && x.Note == "Khách không đến, bỏ cọc");
        Assert.Contains(r.ActualPayments, x => x.Id.StartsWith("legacy-") && x.Method == "Chuyển khoản" && x.AmountVnd == 50_000);
        Assert.Contains(r.ActualPayments, x => x.Method == "Tiền cọc (chuyển khoản)" && x.Note == "Nhận tiền cọc (ưu tiên labo: Labo: Răng sứ)");
        Assert.Contains(r.AdvanceEntries, x => x.Method == "Khấu trừ cọc cho Labo" && x.AmountVnd == -90_000);
        Assert.Contains(r.AdvanceEntries, x => x.Method == "Dùng cọc thanh toán" && x.Note == "Cạo vôi (sửa)" && x.AmountVnd == -100_000);
        Assert.Contains(r.AdvanceEntries, x => x.Id.StartsWith("legacy-app-") && x.AmountVnd == -20_000);

        // Cancelled HS-B keeps only what was paid; HS-C has only an untouched deposit, so it can be forfeited.
        Assert.Contains(r.ServiceDossiers, x => x.DossierCode == "HS-B" && x.TotalVnd == 200_000 && x.DueVnd == 0);
        Assert.Contains(r.OutstandingDossiers, x => x.DossierCode == "HS-C" && x.CanForfeitDeposit && x.DueVnd == 0);
        Assert.DoesNotContain(r.ServiceDossiers, x => x.DossierCode == "HS-D");
    }
}

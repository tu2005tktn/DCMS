using DCMS.Domain.Features.Appointments;
using DCMS.Domain.Features.Scheduling;
using DCMS.Domain.Features.Treatment;
using DCMS.Domain.Features.Visits;
using DCMS.Infrastructure.Features.SystemSettings;
using DCMS.UnitTests.Create;
using Xunit;

namespace DCMS.UnitTests.Methods;

/// <summary>
/// Method-level tests of BranchScopeLookup: each lookup returns the owning branch of one record (null when missing),
/// which the Api ScreenPermissionScope compares against the staff member's granted branches.
/// SheetDraftKindAsync reads drafts stored as JSON in the dossier row (PostgreSQL only): see TreatmentSheetServiceTests.
/// </summary>
public sealed class BranchScopeLookupTests
{
    private const int BranchId = 7;

    [Fact]
    public async Task UT_BSL_01_tra_chi_nhanh_cua_tung_loai_ban_ghi()
    {
        await using var db = CreateTestKit.NewDb();
        var visit = new Visit { BranchId = BranchId };
        var dossier = new TreatmentDossier { Code = "HS-BSL", BranchId = BranchId + 1 };
        var appointment = new Appointment { Code = "LH-BSL", BranchId = BranchId + 2 };
        var template = new TreatmentTemplate { BranchId = BranchId + 3, Name = "Mẫu" };
        var task = new CareTask { BranchId = BranchId + 4, Type = "Call", Content = "Gọi lại" };
        var service = new SchedulingService { Id = 99, BranchId = BranchId + 5, Name = "Khám" };
        db.AddRange(visit, dossier, appointment, template, task, service);
        await db.SaveChangesAsync();
        var lookup = new BranchScopeLookup(db);

        Assert.Equal(BranchId, await lookup.VisitBranchAsync(visit.Id, default));
        Assert.Equal(BranchId + 1, await lookup.DossierBranchAsync(dossier.Id, default));
        Assert.Equal(BranchId + 2, await lookup.AppointmentBranchAsync(appointment.Id, default));
        Assert.Equal(BranchId + 3, await lookup.TreatmentTemplateBranchAsync(template.Id, default));
        Assert.Equal(BranchId + 4, await lookup.CareTaskBranchAsync(task.Id, default));
        Assert.Equal(BranchId + 5, await lookup.ServiceBranchAsync(service.Id, default));
    }

    [Fact]
    public async Task UT_BSL_02_lich_hen_tim_theo_ma_hoac_theo_id()
    {
        await using var db = CreateTestKit.NewDb();
        var appointment = new Appointment { Code = "LH-CODE", BranchId = BranchId };
        db.Add(appointment);
        await db.SaveChangesAsync();
        var lookup = new BranchScopeLookup(db);

        Assert.Equal(BranchId, await lookup.AppointmentBranchByCodeAsync("LH-CODE", Guid.Empty, default));
        Assert.Equal(BranchId, await lookup.AppointmentBranchByCodeAsync(appointment.Id.ToString(), appointment.Id, default));
        Assert.Null(await lookup.AppointmentBranchByCodeAsync("KHONG-CO", Guid.Empty, default));
    }

    [Fact]
    public async Task UT_BSL_03_ban_ghi_khong_ton_tai_tra_null()
    {
        await using var db = CreateTestKit.NewDb();
        var lookup = new BranchScopeLookup(db);
        var missing = Guid.NewGuid();

        Assert.Null(await lookup.VisitBranchAsync(missing, default));
        Assert.Null(await lookup.DossierBranchAsync(missing, default));
        Assert.Null(await lookup.AppointmentBranchAsync(missing, default));
        Assert.Null(await lookup.TreatmentTemplateBranchAsync(missing, default));
        Assert.Null(await lookup.CareTaskBranchAsync(missing, default));
        Assert.Null(await lookup.ServiceBranchAsync(12345, default));
    }
}

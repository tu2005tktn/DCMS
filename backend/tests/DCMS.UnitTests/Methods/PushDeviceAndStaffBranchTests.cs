using DCMS.Application.Common;
using DCMS.Domain.Features.Accounts;
using DCMS.Domain.Features.Scheduling;
using DCMS.Infrastructure.Features.Accounts;
using DCMS.Infrastructure.Features.Notifications;
using DCMS.Infrastructure.Persistence;
using DCMS.UnitTests.Create;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace DCMS.UnitTests.Methods;

/// <summary>
/// Method-level tests of PushDeviceService (RegisterAsync, RemoveAsync) and StaffBranchQuery (ActiveBranchIdsAsync),
/// the database work that used to sit in the Api (NotificationEndpoints /devices, Realtime StaffBranchResolver).
/// Real PostgreSQL: RemoveAsync uses ExecuteDelete and branch members are stored inside the branch row.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class PushDeviceAndStaffBranchTests
{
    private static async Task<(CreateTestKit.PostgresDb Pg, int N)> NewDb() => (await CreateTestKit.NewPostgresDbAsync(), CreateTestKit.NextId());

    private static async Task<ApplicationUser> User(DcmsDbContext db, string name, string type = "Public", bool active = true)
    {
        var user = new ApplicationUser { UserName = name, FullName = name, AccountType = type, IsActive = active };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    // ================= PushDeviceService =================
    [Fact]
    public async Task UT_PDV_01_RegisterAsync_token_moi_tao_thiet_bi_android_cho_tai_khoan()
    {
        var (pg, n) = await NewDb(); await using var _ = pg;
        var user = await User(pg.Db, "pdv1-" + n);

        await new PushDeviceService(pg.Db).RegisterAsync(user.Id, "tok-" + n, "android", default);

        var device = await pg.Db.PushDevices.AsNoTracking().SingleAsync(x => x.Token == "tok-" + n);
        Assert.Equal(user.Id, device.AccountId);
        Assert.Equal("android", device.Platform);
    }

    [Fact]
    public async Task UT_PDV_02_RegisterAsync_token_da_co_chuyen_sang_tai_khoan_dang_dang_nhap()
    {
        var (pg, n) = await NewDb(); await using var _ = pg;
        var first = await User(pg.Db, "pdv2a-" + n);
        var second = await User(pg.Db, "pdv2b-" + n);
        var service = new PushDeviceService(pg.Db);

        await service.RegisterAsync(first.Id, "tok-" + n, "android", default);
        await service.RegisterAsync(second.Id, "tok-" + n, "android", default);

        var devices = await pg.Db.PushDevices.AsNoTracking().Where(x => x.Token == "tok-" + n).ToListAsync();
        Assert.Equal(second.Id, Assert.Single(devices).AccountId);
    }

    [Theory]
    [InlineData("ios", "tok")]
    [InlineData(null, "tok")]
    [InlineData("android", null)]
    [InlineData("android", "   ")]
    [InlineData("android", "tok en")]
    [InlineData("android", "LONG")]
    public async Task UT_PDV_03_RegisterAsync_token_hoac_nen_tang_khong_hop_le_tra_MSG07(string? platform, string? token)
    {
        var (pg, n) = await NewDb(); await using var _ = pg;
        var user = await User(pg.Db, "pdv3-" + n);
        if (token == "LONG") token = new string('a', 513);

        var error = await Assert.ThrowsAsync<BusinessException>(() => new PushDeviceService(pg.Db).RegisterAsync(user.Id, token, platform, default));

        Assert.Equal(400, error.Status);
        Assert.Equal("MSG07", error.Response.Code);
        Assert.False(await pg.Db.PushDevices.AnyAsync(x => x.AccountId == user.Id));
    }

    [Fact]
    public async Task UT_PDV_04_RemoveAsync_chi_xoa_token_cua_chinh_tai_khoan()
    {
        var (pg, n) = await NewDb(); await using var _ = pg;
        var owner = await User(pg.Db, "pdv4a-" + n);
        var other = await User(pg.Db, "pdv4b-" + n);
        var service = new PushDeviceService(pg.Db);
        await service.RegisterAsync(owner.Id, "tok-" + n, "android", default);

        await service.RemoveAsync(other.Id, "tok-" + n, default);
        Assert.True(await pg.Db.PushDevices.AnyAsync(x => x.Token == "tok-" + n));

        await service.RemoveAsync(owner.Id, "tok-" + n, default);
        Assert.False(await pg.Db.PushDevices.AnyAsync(x => x.Token == "tok-" + n));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public async Task UT_PDV_05_RemoveAsync_thieu_token_tra_MSG07(string? token)
    {
        var (pg, _) = await NewDb(); await using var __ = pg;

        var error = await Assert.ThrowsAsync<BusinessException>(() => new PushDeviceService(pg.Db).RemoveAsync(1, token, default));

        Assert.Equal(400, error.Status);
        Assert.Equal("MSG07", error.Response.Code);
    }

    // ================= StaffBranchQuery =================
    private static async Task<int> Branch(DcmsDbContext db, string name, bool active = true)
    {
        var branch = new SchedulingBranch { Name = name, Active = active };
        db.Add(branch);
        await db.SaveChangesAsync();
        return branch.Id;
    }

    private static async Task<ApplicationUser> StaffIn(DcmsDbContext db, string name, (int Branch, bool Active)[] memberships, bool active = true, string type = "Staff")
    {
        var user = await User(db, name, type, active);
        var employee = new EmployeeProfile { AccountId = user.Id, FullName = name, EmployeeCode = name };
        db.Add(employee);
        await db.SaveChangesAsync();
        foreach (var (branch, memberActive) in memberships)
            await db.AddSchedulingDataAsync(new SchedulingMember { BranchId = branch, EmployeeId = employee.Id, Active = memberActive });
        await db.SaveChangesAsync();
        return user;
    }

    [Fact]
    public async Task UT_SBQ_01_ActiveBranchIdsAsync_chi_tra_chi_nhanh_va_phan_cong_con_hoat_dong()
    {
        var (pg, n) = await NewDb(); await using var _ = pg;
        var a = await Branch(pg.Db, "SBQ A " + n);
        var b = await Branch(pg.Db, "SBQ B " + n);
        var memberOff = await Branch(pg.Db, "SBQ C " + n);
        var branchOff = await Branch(pg.Db, "SBQ D " + n, active: false);
        var staff = await StaffIn(pg.Db, "sbq1-" + n, [(a, true), (b, true), (memberOff, false), (branchOff, true)]);

        var result = await new StaffBranchQuery(pg.Db).ActiveBranchIdsAsync(staff.Id, default);

        Assert.Equal(new[] { a, b }.Order(), result.Order());
    }

    [Theory]
    [InlineData("Public", true)]
    [InlineData("Staff", false)]
    public async Task UT_SBQ_02_ActiveBranchIdsAsync_tai_khoan_khong_phai_nhan_vien_dang_hoat_dong_tra_rong(string type, bool active)
    {
        var (pg, n) = await NewDb(); await using var _ = pg;
        var branch = await Branch(pg.Db, "SBQ E " + n);
        var user = await StaffIn(pg.Db, "sbq2-" + n, [(branch, true)], active, type);

        Assert.Empty(await new StaffBranchQuery(pg.Db).ActiveBranchIdsAsync(user.Id, default));
    }

    [Fact]
    public async Task UT_SBQ_03_ActiveBranchIdsAsync_tai_khoan_khong_ton_tai_tra_rong()
    {
        var (pg, _) = await NewDb(); await using var __ = pg;

        Assert.Empty(await new StaffBranchQuery(pg.Db).ActiveBranchIdsAsync(int.MaxValue, default));
    }
}

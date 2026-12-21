using System.Text.Json;
using DCMS.Domain.Common;
using DCMS.Domain.Features.Scheduling;
using DCMS.Infrastructure.Features.Accounts;
using DCMS.Infrastructure.Features.SystemSettings;
using DCMS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace DCMS.Infrastructure.DevelopmentData;

// The standard development data set: one clinic with two branches, its catalogs and staff, and about five months of
// consistent operations (patients, bookings, examinations, treatment, lab work, payments, stock, customer care).
// Every person, phone number and company is made up. Dates are relative to the day the command runs, so a database
// seeded today has a past to look at, a queue for today and bookings for the next two weeks.
//
//   ClinicDataSeeder.Catalog.cs     branches, chairs, services, catalogs, stock, settings
//   ClinicDataSeeder.People.cs      accounts, working schedules, patients
//   ClinicDataSeeder.Cases.cs       the treatment stories (data only)
//   ClinicDataSeeder.Operations.cs  turns a story into bookings, visits, dossiers, lab orders and payments
public sealed partial class ClinicDataSeeder(DcmsDbContext db, UserManager<ApplicationUser> users,
    RoleManager<IdentityRole<int>> roles, DevelopmentAccessGroupSeeder accessGroups, TimeProvider clock)
{
    private const string MainBranchCode = "CS1";
    private const string SecondBranchCode = "CS2";
    // How far back the schedules, the stock and the stories start.
    private const int HistoryDays = 150;

    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    // Fixed seed: two databases filled on the same day get the same stories.
    private readonly Random random = new(20261220);
    private readonly ClinicCatalog catalog = ClinicCatalog.Load();
    private DateTimeOffset now;
    private DateOnly today;

    // Version of the data set. Change it whenever the data set changes: the next start-api.ps1 on every developer's
    // machine then keeps their database as a backup and creates the new data set (DemoDataUpdate).
    public const string DataSetVersion = "2026-12-21.2";

    // Sign-in password of every seeded account, on every machine and on the test server. Demo data only.
    public const string DemoPassword = "12345678";

    public async Task<string> SeedAsync(CancellationToken ct = default)
    {
        if (await db.Set<SchedulingBranch>().AnyAsync(x => x.Code == MainBranchCode, ct)
            && await db.Users.AnyAsync(x => x.UserName == "owner.demo", ct))
            return "Dữ liệu chuẩn đã có sẵn, không ghi thêm.";
        if (await db.Set<SchedulingBranch>().AnyAsync(ct) || await db.Users.AnyAsync(ct) || await db.Patients.AnyAsync(ct))
            return "CHƯA GHI GÌ: database đang có dữ liệu cũ. Để xóa hết và tạo lại dữ liệu chuẩn, chạy: "
                + @".\infrastructure\scripts\start-api.ps1 -ResetDatabase";

        now = clock.GetUtcNow();
        today = ClinicTime.DateOf(now);
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            await SeedAccountsAsync(ct);
            await SeedCatalogAsync(ct);
            await SeedSchedulesAsync(ct);
            await SeedPatientsAsync(ct);
            await SeedOperationsAsync(ct);
            await transaction.CommitAsync(ct);
        }
        db.ChangeTracker.Clear();
        // Opens its own transaction and needs the accounts and branch memberships written above.
        await accessGroups.SeedAsync(ct);
        await DemoDataUpdate.MarkAsync(db, ct);
        return $"Đã tạo dữ liệu chuẩn: {await db.Set<SchedulingBranch>().CountAsync(ct)} chi nhánh, {await db.Employees.CountAsync(ct)} nhân viên, "
            + $"{await db.Set<SchedulingService>().CountAsync(ct)} dịch vụ, {await db.Patients.CountAsync(ct)} bệnh nhân, "
            + $"{await db.Appointments.CountAsync(ct)} lịch hẹn, {await db.Visits.CountAsync(ct)} lượt khám, "
            + $"{await db.TreatmentDossiers.CountAsync(ct)} phiếu điều trị, {await db.LabOrders.CountAsync(ct)} phiếu labo, "
            + $"{await db.Payments.CountAsync(ct)} khoản thu/cấn trừ.";
    }

    // An instant of a clinic day, in UTC as stored.
    private static DateTimeOffset At(DateOnly date, int minute) => ClinicTime.StartOfDay(date).AddMinutes(minute);

    private static string Json(object value) => JsonSerializer.Serialize(value, WebJson);
}

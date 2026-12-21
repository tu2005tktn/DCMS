using System.Text.Json;
using DCMS.Domain.Features.Accounts;
using DCMS.Domain.Features.FamilyMembers;
using DCMS.Domain.Features.PatientLinks;
using DCMS.Domain.Features.Patients;
using DCMS.Domain.Features.Scheduling;
using DCMS.Infrastructure.Features.Accounts;
using DCMS.Infrastructure.Features.PatientLinks;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace DCMS.Infrastructure.DevelopmentData;

public sealed partial class ClinicDataSeeder
{
    private const int OpenMinute = 8 * 60;
    private const int CloseMinute = 20 * 60;
    private const int LunchStart = 12 * 60;
    private const int LunchEnd = 13 * 60 + 30;
    private const int DayShiftEnd = 17 * 60 + 30;

    private sealed record Shift(int[] Days, int Start, int End);
    private sealed record StaffMember(string UserName, string EmployeeCode, string FullName, string[] Roles, string[] Branches, int Chair, Shift[] Shifts)
    {
        public int AccountId { get; init; }
        public int EmployeeId { get; init; }
        public bool Dentist => Roles.Contains(AccountRoles.Dentist) || Roles.Contains(AccountRoles.ClinicOwner);
        public string Branch => Branches[0];
    }

    private static readonly int[] EveryDay = [0, 1, 2, 3, 4, 5, 6];

    // Sign-in names end in .demo and share one password. dentist.demo and dentist.b.demo (and their assistants) work every
    // day, so the screens have a schedule whatever the day; the others have ordinary shifts. Days count from Monday (0).
    // A dentist keeps the same chair, so dentists on shift never outnumber the chairs of the branch.
    private static readonly StaffMember[] StaffRows =
    [
        new("admin.demo", "QT01", "Phạm Quốc Huy", [AccountRoles.Admin], [], 0, []),
        new("owner.demo", "BS01", "Nguyễn Minh Khoa", [AccountRoles.ClinicOwner], [MainBranchCode, SecondBranchCode], 1, [new([0, 1, 2, 3, 4], OpenMinute, DayShiftEnd)]),
        new("dentist.demo", "BS02", "Trần Thu Hà", [AccountRoles.Dentist], [MainBranchCode], 2, [new(EveryDay, OpenMinute, CloseMinute)]),
        new("dentist2.demo", "BS03", "Bùi Gia Bảo", [AccountRoles.Dentist], [MainBranchCode], 3, [new([1, 2, 3, 4, 5], LunchEnd, CloseMinute)]),
        new("dual.demo", "BS04", "Lê Hoàng Nam", [AccountRoles.Dentist, AccountRoles.ClinicAssistant], [MainBranchCode], 4, [new([0, 2, 4, 6], OpenMinute, DayShiftEnd)]),
        new("dentist.b.demo", "BS05", "Võ Đức Anh", [AccountRoles.Dentist], [SecondBranchCode], 1, [new(EveryDay, OpenMinute, CloseMinute)]),
        new("dentist.b2.demo", "BS06", "Huỳnh Ngọc Diệp", [AccountRoles.Dentist], [SecondBranchCode], 2, [new([0, 1, 2, 3, 4, 5], LunchEnd, CloseMinute)]),
        new("assistant.demo", "TL01", "Nguyễn Thị Lan", [AccountRoles.ClinicAssistant], [MainBranchCode], 0, [new(EveryDay, OpenMinute, CloseMinute)]),
        new("assistant2.demo", "TL02", "Hoàng Mỹ Linh", [AccountRoles.ClinicAssistant], [MainBranchCode], 0, [new([1, 2, 3, 4, 5], LunchEnd, CloseMinute)]),
        new("assistant.b.demo", "TL03", "Đặng Thu Trang", [AccountRoles.ClinicAssistant], [SecondBranchCode], 0, [new(EveryDay, OpenMinute, CloseMinute)]),
    ];

    // Patient app accounts. The first two are linked to the patient record of the same name; patient3 waits for a decision.
    private static readonly (string UserName, string FullName, string Role)[] PublicRows =
    [
        ("patient.demo", "Nguyễn Văn An", AccountRoles.Patient),
        ("patient2.demo", "Trần Thị Bình", AccountRoles.Patient),
        ("patient3.demo", "Lê Minh Châu", AccountRoles.Guest),
        ("guest.demo", "Đỗ Khánh Vy", AccountRoles.Guest),
    ];

    private readonly Dictionary<string, StaffMember> staff = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> publicAccounts = new(StringComparer.Ordinal);
    // One-day absences; no booking is placed on them.
    private readonly HashSet<(string UserName, DateOnly Date)> daysOff = [];

    private async Task SeedAccountsAsync(CancellationToken ct)
    {
        foreach (var role in AccountRoles.All)
            if (!await roles.RoleExistsAsync(role)) Ensure(await roles.CreateAsync(new IdentityRole<int>(role)));
        var createdAt = At(today.AddDays(-HistoryDays), OpenMinute);
        foreach (var row in StaffRows)
        {
            var user = await CreateAccountAsync(row.UserName, row.FullName, "Staff", row.Roles, createdAt, ct);
            var employee = new EmployeeProfile { AccountId = user.Id, EmployeeCode = row.EmployeeCode, FullName = row.FullName };
            db.Employees.Add(employee);
            await db.SaveChangesAsync(ct);
            staff[row.UserName] = row with { AccountId = user.Id, EmployeeId = employee.Id };
        }
        foreach (var row in PublicRows)
            publicAccounts[row.UserName] = (await CreateAccountAsync(row.UserName, row.FullName, "Public", [row.Role], createdAt.AddDays(20), ct)).Id;
    }

    private async Task<ApplicationUser> CreateAccountAsync(string userName, string fullName, string type, string[] accountRoles, DateTimeOffset at, CancellationToken ct)
    {
        var user = new ApplicationUser
        {
            UserName = userName, FullName = fullName, AccountType = type, CreatedAt = at, UpdatedAt = at,
            // Reserved domain: recovery e-mail can be exercised locally and never reaches anybody.
            Email = $"{userName}@example.invalid", EmailConfirmed = true
        };
        Ensure(await users.CreateAsync(user, DemoPassword));
        Ensure(await users.AddToRolesAsync(user, accountRoles));
        db.AccountAudits.Add(new AccountAudit
        {
            ActorId = user.Id, TargetId = user.Id, Action = "DevelopmentSeed", Reason = "Dữ liệu mẫu development",
            OccurredAt = at, AfterJson = "{\"developmentDemo\":true}"
        });
        await db.SaveChangesAsync(ct);
        return user;
    }

    private static void Ensure(IdentityResult result)
    {
        if (!result.Succeeded) throw new InvalidOperationException("Account seed failed: " + string.Join(", ", result.Errors.Select(x => x.Code)));
    }

    private async Task SeedSchedulesAsync(CancellationToken ct)
    {
        var owner = staff["owner.demo"].AccountId;
        var from = today.AddDays(-HistoryDays);
        foreach (var member in staff.Values.Where(x => x.Shifts.Length > 0))
        {
            var branchId = branches[member.Branch].Branch.Id;
            var revision = new WorkingScheduleRevision
            {
                EmployeeId = member.EmployeeId, Version = 1, Date = from, Kind = ScheduleRevisionKinds.Template,
                PublishedBy = owner, PublishedAt = At(from, OpenMinute)
            };
            foreach (var shift in member.Shifts)
                foreach (var day in shift.Days)
                {
                    revision.Periods.Add(new WorkingPeriod { BranchId = branchId, Day = day, StartMinute = shift.Start, EndMinute = shift.End });
                    if (shift.Start < LunchStart)
                        revision.Periods.Add(new WorkingPeriod
                        {
                            BranchId = branchId, Day = day, StartMinute = LunchStart, EndMinute = LunchEnd, Kind = SchedulePeriodKinds.Break, Reason = "Nghỉ trưa"
                        });
                }
            db.Add(revision);
        }
        var absent = staff["dentist2.demo"];
        var dayOff = today.AddDays(6);
        while (!Works(absent, dayOff)) dayOff = dayOff.AddDays(1);
        daysOff.Add((absent.UserName, dayOff));
        db.Add(new WorkingScheduleRevision
        {
            EmployeeId = absent.EmployeeId, Version = 2, Date = dayOff, Kind = ScheduleRevisionKinds.Exception,
            Reason = "Dự hội thảo chỉnh nha", PublishedBy = owner, PublishedAt = now
        });
        await db.SaveChangesAsync(ct);
    }

    private static Shift? ShiftOn(StaffMember member, DateOnly date) => member.Shifts.SingleOrDefault(x => x.Days.Contains(ScheduleRules.DayIndex(date)));
    private bool Works(StaffMember member, DateOnly date) => ShiftOn(member, date) != null && !daysOff.Contains((member.UserName, date));

    // Occupation, source and history are codes of the reference lists; Guardian is "name|relationship".
    private sealed record PatientRow(string Name, string Born, char Gender, string Address, string Occupation, string Source,
        string[]? History = null, string? Guardian = null, string? Note = null);

    private static readonly PatientRow[] StoryPatients =
    [
        new("Nguyễn Văn An", "1990-05-12", 'M', "12 Quốc lộ 6, xã Chương Mỹ, Hà Nội", "NN02", "GOOGLE"),
        new("Trần Thị Bình", "1985-11-03", 'F', "57 đường Hòa Sơn, xã Chương Mỹ, Hà Nội", "NN05", "GIOITHIEU", ["TS04"]),
        new("Phan Văn Dũng", "1971-02-18", 'M', "204 phố Chúc Sơn, xã Chương Mỹ, Hà Nội", "NN04", "GIOITHIEU", ["TS06"]),
        new("Hồ Thị Kim Oanh", "1964-08-27", 'F', "31 đường Bê Tông, xã Chương Mỹ, Hà Nội", "NN09", "VANGLAI", ["TS04"]),
        new("Đinh Quang Vinh", "1979-12-05", 'M', "88 Quốc lộ 6, xã Chương Mỹ, Hà Nội", "NN06", "GOOGLE"),
        new("Vũ Ngọc Hân", "2003-04-16", 'F', "15 Quốc lộ 6, xã Phú Nghĩa, Hà Nội", "NN01", "TIKTOK"),
        new("Lý Gia Hưng", "2009-09-21", 'M', "102 đường Phú Nghĩa, xã Phú Nghĩa, Hà Nội", "NN01", "FACEBOOK", Guardian: "Lý Văn Thành|Bố"),
        new("Cao Thị Phương", "1992-06-30", 'F', "9 Quốc lộ 6, xã Phú Nghĩa, Hà Nội", "NN02", "FACEBOOK"),
        new("Trịnh Văn Lộc", "1958-01-09", 'M', "76 đường Hòa Sơn, xã Chương Mỹ, Hà Nội", "NN09", "GIOITHIEU", ["TS04", "TS07"], Note: "Đang dùng thuốc tim mạch, hỏi lại trước khi can thiệp chảy máu."),
        new("Mai Thanh Tú", "1996-03-14", 'F', "41 đường Phú Nghĩa, xã Phú Nghĩa, Hà Nội", "NN02", "ZALO"),
        new("Dương Hoài Nam", "1988-10-25", 'M', "63 phố Chúc Sơn, xã Chương Mỹ, Hà Nội", "NN03", "VANGLAI"),
        new("Tạ Thị Mai", "1967-07-11", 'F', "27 đường Bê Tông, xã Chương Mỹ, Hà Nội", "NN08", "GIOITHIEU"),
        new("Lưu Đức Thịnh", "1982-05-19", 'M', "150 Quốc lộ 6, xã Chương Mỹ, Hà Nội", "NN04", "DOANHNGHIEP"),
        new("Ngô Bảo Trâm", "1999-12-12", 'F', "22 đường Hòa Sơn, xã Chương Mỹ, Hà Nội", "NN02", "TIKTOK"),
        new("Đoàn Minh Trí", "1975-04-02", 'M', "5 phố Chúc Sơn, xã Chương Mỹ, Hà Nội", "NN07", "GIOITHIEU"),
        new("Phùng Thị Yến", "1994-09-08", 'F', "39 đường Quảng Bị, xã Quảng Bị, Hà Nội", "NN03", "FACEBOOK", ["TS02"], Note: "Dị ứng Penicillin."),
        new("Nguyễn Minh Khang", "2018-03-22", 'M', "12 đường Bê Tông, xã Chương Mỹ, Hà Nội", "NN01", "GIOITHIEU", Guardian: "Nguyễn Văn An|Bố"),
        new("Trương Khánh Chi", "2017-06-17", 'F', "66 Quốc lộ 6, xã Chương Mỹ, Hà Nội", "NN01", "FACEBOOK", Guardian: "Trương Công Minh|Bố"),
        new("Bạch Gia Hân", "2019-10-04", 'F', "18 đường Hòa Sơn, xã Chương Mỹ, Hà Nội", "NN01", "ZALO", Guardian: "Lê Thị Thu|Mẹ"),
        new("Hà Tuấn Kiệt", "2001-01-28", 'M', "93 phố Chúc Sơn, xã Chương Mỹ, Hà Nội", "NN01", "GOOGLE"),
        new("Lâm Thị Hồng", "1987-02-13", 'F', "11 đường Bê Tông, xã Chương Mỹ, Hà Nội", "NN04", "ZALO"),
        new("Kiều Đình Phong", "1993-08-06", 'M', "72 Quốc lộ 6, xã Chương Mỹ, Hà Nội", "NN02", "GOOGLE"),
        new("Tôn Nữ Diệu Linh", "1991-11-20", 'F', "34 đường Hòa Sơn, xã Chương Mỹ, Hà Nội", "NN05", "GIOITHIEU"),
        new("Chu Văn Hòa", "1969-05-31", 'M', "208 tỉnh lộ 419, xã Quảng Bị, Hà Nội", "NN10", "VANGLAI", ["TS05"]),
        new("Quách Thị Ngọc", "1998-07-07", 'F', "19 phố Chúc Sơn, xã Chương Mỹ, Hà Nội", "NN02", "TIKTOK"),
        new("Thái Bá Long", "1984-03-26", 'M', "47 đường Bê Tông, xã Chương Mỹ, Hà Nội", "NN03", "FACEBOOK"),
        new("Vương Thị Thanh", "1976-12-23", 'F', "80 Quốc lộ 6, xã Phú Nghĩa, Hà Nội", "NN08", "VANGLAI", ["TS08"]),
        new("Nghiêm Xuân Sơn", "1990-02-08", 'M', "25 Quốc lộ 6, xã Chương Mỹ, Hà Nội", "NN04", "GOOGLE"),
        new("Đào Thị Thu Hiền", "1995-05-04", 'F', "14 đường Hòa Sơn, xã Chương Mỹ, Hà Nội", "NN02", "ZALO"),
        new("Mạc Văn Khải", "1981-09-15", 'M', "59 đường Phú Nghĩa, xã Phú Nghĩa, Hà Nội", "NN06", "DOANHNGHIEP"),
        new("Phí Ngọc Ánh", "2002-10-10", 'F', "33 đường liên xã, xã Trần Phú, Hà Nội", "NN01", "TIKTOK"),
        new("Tống Duy Mạnh", "1986-06-01", 'M', "120 đường liên xã, xã Trần Phú, Hà Nội", "NN03", "FACEBOOK"),
        new("Lại Thị Hương", "1973-04-29", 'F', "8 Quốc lộ 32, phường Sơn Tây, Hà Nội", "NN08", "VANGLAI", ["TS04"]),
        new("Bành Thế Vũ", "1997-01-17", 'M', "71 phố Lê Lợi, phường Sơn Tây, Hà Nội", "NN02", "GOOGLE"),
        new("Triệu Mỹ Dung", "1989-08-19", 'F', "16 phố Phó Đức Chính, phường Sơn Tây, Hà Nội", "NN02", "FACEBOOK"),
        new("Khổng Văn Bắc", "1961-11-11", 'M', "204 Quốc lộ 32, phường Sơn Tây, Hà Nội", "NN09", "GIOITHIEU", ["TS06", "TS04"]),
        new("Doãn Thị Lệ", "1994-12-01", 'F', "52 phố Lê Lợi, phường Sơn Tây, Hà Nội", "NN05", "ZALO"),
        new("Phạm Gia Phúc", "2016-02-25", 'M', "9 phố Phó Đức Chính, phường Sơn Tây, Hà Nội", "NN01", "GIOITHIEU", Guardian: "Phạm Thị Nga|Mẹ"),
        new("Thạch Minh Quân", "2000-07-23", 'M', "37 Quốc lộ 32, phường Sơn Tây, Hà Nội", "NN01", "TIKTOK"),
        new("Viên Thị Cúc", "1978-10-18", 'F', "101 phố Lê Lợi, phường Sơn Tây, Hà Nội", "NN04", "VANGLAI"),
        new("Âu Văn Hải", "1983-03-03", 'M', "28 đường Tùng Thiện, phường Tùng Thiện, Hà Nội", "NN04", "GOOGLE"),
        new("Giang Thị Tuyết", "1970-09-12", 'F', "6 đường Xuân Khanh, phường Tùng Thiện, Hà Nội", "NN08", "GIOITHIEU"),
        new("Lê Minh Châu", "1998-04-09", 'F', "45 đường Tùng Thiện, phường Tùng Thiện, Hà Nội", "NN02", "FACEBOOK"),
        new("Hứa Quốc Bảo", "1992-01-30", 'M', "77 đường Xuân Khanh, phường Tùng Thiện, Hà Nội", "NN03", "ZALO"),
        new("Nhan Thị Quỳnh", "2004-05-15", 'F', "13 đường Tùng Thiện, phường Tùng Thiện, Hà Nội", "NN01", "TIKTOK"),
        new("Cù Đức Trọng", "1966-06-06", 'M', "90 đường Xuân Khanh, phường Tùng Thiện, Hà Nội", "NN10", "VANGLAI", ["TS09"]),
        new("Phạm Thùy Dương", "1990-10-02", 'F', "21 phố Phó Đức Chính, phường Sơn Tây, Hà Nội", "NN06", "GOOGLE"),
        new("Đàm Vĩnh Phát", "1987-07-28", 'M', "64 phố Chúc Sơn, xã Chương Mỹ, Hà Nội", "NN04", "DOANHNGHIEP"),
    ];

    // Patients of the everyday work (RoutineCases): every third one goes to the second branch.
    private static readonly PatientRow[] RoutinePatients =
    [
        new("Nguyễn Thị Ánh Tuyết", "1988-03-11", 'F', "7 đường Bê Tông, xã Chương Mỹ, Hà Nội", "NN02", "GIOITHIEU"),
        new("Trần Văn Phúc", "1974-06-24", 'M', "12 Quốc lộ 6, xã Chương Mỹ, Hà Nội", "NN04", "FACEBOOK"),
        new("Lê Thị Mỹ Duyên", "1996-09-02", 'F', "17 Quốc lộ 32, phường Sơn Tây, Hà Nội", "NN03", "GOOGLE"),
        new("Phạm Văn Cường", "1981-01-15", 'M', "22 Quốc lộ 6, xã Phú Nghĩa, Hà Nội", "NN10", "VANGLAI"),
        new("Hoàng Thị Nga", "1969-12-07", 'F', "27 đường Quảng Bị, xã Quảng Bị, Hà Nội", "NN08", "ZALO"),
        new("Huỳnh Đức Trí", "1993-04-28", 'M', "32 phố Lê Lợi, phường Sơn Tây, Hà Nội", "NN05", "TIKTOK"),
        new("Phan Thị Kiều Oanh", "1990-08-13", 'F', "37 đường Hòa Sơn, xã Chương Mỹ, Hà Nội", "NN02", "GIOITHIEU"),
        new("Vũ Đình Khôi", "2000-02-19", 'M', "42 phố Chúc Sơn, xã Chương Mỹ, Hà Nội", "NN01", "FACEBOOK"),
        new("Võ Thị Sương", "1977-10-30", 'F', "47 đường Tùng Thiện, phường Tùng Thiện, Hà Nội", "NN02", "GOOGLE"),
        new("Đặng Văn Toàn", "1985-05-06", 'M', "52 đường Phú Nghĩa, xã Phú Nghĩa, Hà Nội", "NN04", "VANGLAI"),
        new("Bùi Ngọc Lan", "1999-07-21", 'F', "57 tỉnh lộ 419, xã Quảng Bị, Hà Nội", "NN03", "ZALO"),
        new("Đỗ Thành Nhân", "1991-11-09", 'M', "62 phố Phó Đức Chính, phường Sơn Tây, Hà Nội", "NN10", "TIKTOK"),
        new("Hồ Thị Lài", "1965-03-27", 'F', "67 đường Bê Tông, xã Chương Mỹ, Hà Nội", "NN09", "GIOITHIEU"),
        new("Ngô Quang Hải", "1979-09-14", 'M', "72 Quốc lộ 6, xã Chương Mỹ, Hà Nội", "NN05", "FACEBOOK"),
        new("Dương Thị Hạnh", "1983-12-18", 'F', "77 Quốc lộ 32, phường Sơn Tây, Hà Nội", "NN02", "GOOGLE"),
        new("Lý Minh Tân", "1997-06-05", 'M', "82 Quốc lộ 6, xã Phú Nghĩa, Hà Nội", "NN01", "VANGLAI"),
        new("Trương Thị Bảo Yến", "2002-01-23", 'F', "87 đường Quảng Bị, xã Quảng Bị, Hà Nội", "NN01", "ZALO"),
        new("Mai Văn Thắng", "1972-08-31", 'M', "92 đường Xuân Khanh, phường Tùng Thiện, Hà Nội", "NN04", "TIKTOK"),
        new("Đinh Thị Thanh Thảo", "1994-10-12", 'F', "97 đường Hòa Sơn, xã Chương Mỹ, Hà Nội", "NN03", "GIOITHIEU"),
        new("Cao Xuân Bách", "1987-04-03", 'M', "102 phố Chúc Sơn, xã Chương Mỹ, Hà Nội", "NN10", "FACEBOOK"),
        new("Tạ Đình Nghĩa", "1968-07-17", 'M', "107 phố Lê Lợi, phường Sơn Tây, Hà Nội", "NN08", "GOOGLE"),
        new("Lưu Thị Hải Yến", "1992-02-26", 'F', "112 đường Phú Nghĩa, xã Phú Nghĩa, Hà Nội", "NN05", "VANGLAI"),
        new("Đoàn Văn Quý", "1980-11-22", 'M', "117 tỉnh lộ 419, xã Quảng Bị, Hà Nội", "NN02", "ZALO"),
        new("Hà Thị Phượng", "1998-05-29", 'F', "122 phố Phó Đức Chính, phường Sơn Tây, Hà Nội", "NN01", "TIKTOK"),
        new("Trịnh Thu Giang", "1989-09-19", 'F', "127 đường Bê Tông, xã Chương Mỹ, Hà Nội", "NN02", "GIOITHIEU"),
        new("Kiều Văn Định", "1976-01-08", 'M', "132 Quốc lộ 6, xã Chương Mỹ, Hà Nội", "NN04", "FACEBOOK"),
        new("Lâm Gia Linh", "2001-12-25", 'F', "137 đường Tùng Thiện, phường Tùng Thiện, Hà Nội", "NN01", "GOOGLE"),
        new("Chu Thị Nhung", "1984-06-14", 'F', "142 Quốc lộ 6, xã Phú Nghĩa, Hà Nội", "NN10", "VANGLAI"),
        new("Thái Văn Sáng", "1995-03-06", 'M', "147 đường Quảng Bị, xã Quảng Bị, Hà Nội", "NN08", "ZALO"),
        new("Vương Quốc Anh", "1978-08-20", 'M', "152 Quốc lộ 32, phường Sơn Tây, Hà Nội", "NN05", "TIKTOK"),
        new("Nghiêm Thị Hoa", "1971-04-16", 'F', "157 đường Hòa Sơn, xã Chương Mỹ, Hà Nội", "NN02", "GIOITHIEU"),
        new("Mạc Thị Trinh", "1993-10-01", 'F', "162 phố Chúc Sơn, xã Chương Mỹ, Hà Nội", "NN01", "FACEBOOK"),
        new("Phí Văn Hậu", "1986-07-12", 'M', "167 phố Lê Lợi, phường Sơn Tây, Hà Nội", "NN02", "GOOGLE"),
        new("Tống Thị Cẩm Vân", "1990-12-30", 'F', "172 đường Phú Nghĩa, xã Phú Nghĩa, Hà Nội", "NN04", "VANGLAI"),
        new("Lại Văn Kiên", "1982-02-04", 'M', "177 tỉnh lộ 419, xã Quảng Bị, Hà Nội", "NN03", "ZALO"),
        new("Triệu Thị Thắm", "1997-11-27", 'F', "182 đường Xuân Khanh, phường Tùng Thiện, Hà Nội", "NN10", "TIKTOK"),
    ];

    private static readonly PatientRow[] PatientRows = [.. StoryPatients, .. RoutinePatients];

    private readonly Dictionary<string, PatientProfile> patients = new(StringComparer.Ordinal);
    private Guid familyMemberId;

    // Patient codes follow the order in which patients first came.
    private async Task SeedPatientsAsync(CancellationToken ct)
    {
        var firstCase = Cases().GroupBy(x => x.Patient).ToDictionary(x => x.Key, x => x.MinBy(c => c.Day)!);
        var rows = PatientRows.Select((row, index) => (Row: row, Index: index, First: firstCase.GetValueOrDefault(row.Name)))
            .OrderBy(x => x.First?.Day ?? -10).ThenBy(x => x.Index);
        foreach (var (row, index, first) in rows)
        {
            // A few days before the first visit, which may be moved to an earlier day the dentist works.
            var date = today.AddDays(Math.Min(first?.Day ?? -10, 0) - 4);
            var createdAt = At(date, 9 * 60 + index * 7);
            var recorder = AssistantOf(first == null ? MainBranchCode : staff[first.Dentist].Branch);
            var number = await db.Database.SqlQuery<long>($"SELECT nextval('patient_code_seq') AS \"Value\"").SingleAsync(ct);
            var guardian = row.Guardian?.Split('|');
            // Well-formed but obviously made up, so nobody real is called or messaged.
            var phone = $"09000000{index + 1:00}";
            var patient = new PatientProfile
            {
                PatientCode = $"BN{number:000000}", FullName = row.Name, NormalizedName = PatientLinkSupport.NormalizeName(row.Name),
                BirthDate = DateOnly.ParseExact(row.Born, "yyyy-MM-dd"), Gender = row.Gender == 'M' ? PatientGenders.Male : PatientGenders.Female,
                Phone = phone, Address = row.Address, SourceId = referenceIds[$"patient-sources/{row.Source}"],
                OccupationId = referenceIds[$"occupations/{row.Occupation}"], CreatedAt = createdAt, UpdatedAt = createdAt,
                Details = new PatientProfileDetails
                {
                    ProfileDate = date, Note = row.Note, GuardianName = guardian?[0], GuardianRelationship = guardian?[1],
                    GuardianPhone = guardian == null ? null : phone, IntakeRecordedAt = createdAt, IntakeRecordedBy = recorder.AccountId,
                    IntakeHistoryIds = (row.History ?? []).Select(code => referenceIds[$"intake-history/{code}"]).ToArray()
                }
            };
            db.Add(patient);
            await db.SaveChangesAsync(ct);
            db.PatientAudits.Add(new PatientAudit
            {
                PatientId = patient.Id, ActorAccountId = recorder.AccountId, Action = PatientAuditActions.Create, OccurredAt = createdAt,
                ChangesJson = JsonSerializer.Serialize(new[]
                {
                    new { Field = "Mã bệnh nhân", Before = (string?)null, After = patient.PatientCode },
                    new { Field = "Họ tên", Before = (string?)null, After = patient.FullName },
                })
            });
            patients[row.Name] = patient;
        }
        SeedPatientAccounts();
        await db.SaveChangesAsync(ct);
    }

    private void SeedPatientAccounts()
    {
        var reviewer = staff["assistant.demo"];
        foreach (var (userName, name, daysAgo, verified) in new[]
        {
            ("patient.demo", "Nguyễn Văn An", 60, true), ("patient2.demo", "Trần Thị Bình", 45, true), ("patient3.demo", "Lê Minh Châu", 1, false)
        })
        {
            var patient = patients[name];
            var requestedAt = At(today.AddDays(-daysAgo), 10 * 60);
            db.Add(new PatientAccountLink
            {
                RequestCode = PatientLinkSupport.NewRequestCode(requestedAt), AccountId = publicAccounts[userName], PatientId = verified ? patient.Id : null,
                DeclaredFullName = name, RequestedAt = requestedAt,
                Status = verified ? PatientLinkStatus.Verified : PatientLinkStatus.Pending, Version = verified ? 2 : 1,
                ReviewingEmployeeId = verified ? reviewer.EmployeeId : null,
                Details = new PatientAccountLinkDetails
                {
                    DeclaredBirthDate = patient.BirthDate, DeclaredPatientCode = patient.PatientCode,
                    RequestNote = "Tôi đã khám tại phòng khám, xin liên kết hồ sơ.", ReviewedAt = verified ? requestedAt.AddHours(2) : null,
                    VerificationNote = verified ? "Đã đối chiếu họ tên, ngày sinh và số điện thoại." : null
                }
            });
        }
        var child = patients["Nguyễn Minh Khang"];
        var member = new FamilyMember
        {
            OwnerAccountId = publicAccounts["patient.demo"], FullName = child.FullName, Relationship = "Child", BirthDate = child.BirthDate, Gender = child.Gender
        };
        db.Add(member);
        familyMemberId = member.Id;
    }

    private StaffMember AssistantOf(string branchCode) => staff[branchCode == MainBranchCode ? "assistant.demo" : "assistant.b.demo"];
}

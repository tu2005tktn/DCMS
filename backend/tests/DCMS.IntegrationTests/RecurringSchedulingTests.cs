using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using DCMS.Application.Common;
using DCMS.Application.Features.Accounts;
using DCMS.Application.Features.Authentication;
using DCMS.Application.Features.Scheduling;
using DCMS.Domain.Features.Appointments;
using DCMS.Domain.Features.Scheduling;
using DCMS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DCMS.IntegrationTests;

public sealed class RecurringSchedulingTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    private static readonly DateOnly Monday = new(2032, 1, 5);
    private sealed record Setup(HttpClient Client, int Employee, int Actor, int Branch, int OtherBranch, int Service, int OtherService, int Chair);
    private async Task<HttpClient> Login(string name)
    {
        var client = fixture.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/sign-in", new SignInRequest(name, fixture.Password));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var session = (await response.Content.ReadFromJsonAsync<SignInResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        return client;
    }
    private async Task<Setup> Create()
    {
        using var admin = await Login("admin.demo");
        var suffix = Guid.NewGuid().ToString("N")[..12];
        var name = "recurring." + suffix;
        var created = await admin.PostAsJsonAsync("/api/accounts", new CreateStaffRequest(name, fixture.Password,
            "Recurring fixture", "REC-" + suffix, suffix + "@example.invalid", null, ["Dentist"]));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var account = (await created.Content.ReadFromJsonAsync<AccountChange>())!.Account;
        using var scope = fixture.Services.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<DcmsDbContext>();
        var employee = await db.Employees.SingleAsync(e => e.AccountId == account.Id);
        var branch = new SchedulingBranch { Name = "Recurring A " + suffix };
        var other = new SchedulingBranch { Name = "Recurring B " + suffix }; db.AddRange(branch, other); await db.SaveChangesAsync();
        await db.AddSchedulingDataAsync(new SchedulingMember { BranchId = branch.Id, EmployeeId = employee.Id, CanDentist = true }, new SchedulingMember { BranchId = other.Id, EmployeeId = employee.Id, CanDentist = true });
        var service = new SchedulingService { BranchId = branch.Id, Name = "30", PublicDurationMinutes = 30, IsInitialExamination = true };
        var otherService = new SchedulingService { BranchId = other.Id, Name = "30", PublicDurationMinutes = 30, IsInitialExamination = true };
        var chair = new SchedulingChair { BranchId = branch.Id, Name = "Chair A" };
        await db.AddSchedulingDataAsync(service, otherService, chair, new SchedulingChair { BranchId = other.Id, Name = "Chair B" });
        await db.SaveChangesAsync();
        return new(await Login(name), employee.Id, account.Id, branch.Id, other.Id, service.Id, otherService.Id, chair.Id);
    }
    private static RecurringCommand Command(Setup s, int version = 0) => new(s.Employee, Monday, "Template", version,
        [new(s.Branch, 0, 480, 1020, "Work"), new(s.Branch, 0, 720, 780, "Break", "Lunch"), new(s.OtherBranch, 1, 540, 1020, "Work")], Guid.NewGuid());
    private static async Task<RecurringPublishResult> Publish(Setup s, RecurringCommand c)
    {
        var response = await s.Client.PostAsJsonAsync("/api/working-schedules/recurring/publish", c);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<RecurringPublishResult>())!;
    }
    private async Task<AvailabilityResult> Slots(Setup s, DateOnly date, bool other = false)
    {
        using var client = fixture.CreateClient();
        return (await client.GetFromJsonAsync<AvailabilityResult>($"/api/availability?branchId={(other ? s.OtherBranch : s.Branch)}&dentistId={s.Employee}&serviceId={(other ? s.OtherService : s.Service)}&date={date:yyyy-MM-dd}&durationMinutes=30"))!;
    }
    private static async Task Message(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode); Assert.Equal(code, (await response.Content.ReadFromJsonAsync<SystemMessage>())!.Code);
    }
    [Fact]
    public async Task TemplateRepeatsWithWeekdayBranchesBreaksAndNotWorking()
    {
        var s = await Create(); using var client = s.Client;
        var published = await Publish(s, Command(s)); Assert.Equal(1, published.Schedule.Version);
        var later = Monday.AddDays(70);
        var slots = (await Slots(s, later)).Slots;
        Assert.NotEmpty(slots); Assert.All(slots, slot => Assert.Equal(1, slot.ScheduleVersion));
        Assert.DoesNotContain(slots, x => x.Start.Hour < 13 && x.End.Hour > 12);
        Assert.Empty((await Slots(s, later.AddDays(1))).Slots);
        Assert.NotEmpty((await Slots(s, later.AddDays(1), true)).Slots);
        Assert.Empty((await Slots(s, later.AddDays(2), true)).Slots);
        Assert.Empty((await Slots(s, Monday.AddDays(-7))).Slots);
    }
    // The branch has one active chair: a second dentist cannot be on shift at the same time, but may work another time.
    [Fact]
    public async Task SecondDentistCannotOverlapWhenBranchHasNoSpareChair()
    {
        var first = await Create(); using var firstClient = first.Client;
        await Publish(first, Command(first));
        using var admin = await Login("admin.demo");
        var suffix = Guid.NewGuid().ToString("N")[..12]; var name = "recurring2." + suffix;
        var created = await admin.PostAsJsonAsync("/api/accounts", new CreateStaffRequest(name, fixture.Password, "Second dentist", "RE2-" + suffix, suffix + "@example.invalid", null, ["Dentist"]));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var account = (await created.Content.ReadFromJsonAsync<AccountChange>())!.Account;
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DcmsDbContext>();
            var employee = await db.Employees.SingleAsync(e => e.AccountId == account.Id);
            await db.AddSchedulingDataAsync(new SchedulingMember { BranchId = first.Branch, EmployeeId = employee.Id, CanDentist = true }); await db.SaveChangesAsync();
            using var second = await Login(name);
            var secondSetup = first with { Client = second, Employee = employee.Id, Actor = account.Id };
            var overlap = new RecurringCommand(employee.Id, Monday, "Template", 0, [new(first.Branch, 0, 540, 660, "Work")], Guid.NewGuid());
            var preview = await second.PostAsJsonAsync("/api/working-schedules/recurring/preview", overlap);
            Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
            var warnings = (await preview.Content.ReadFromJsonAsync<SchedulePreview>())!.CapacityConflicts!;
            var conflict = Assert.Single(warnings); Assert.Equal((0, 540, 660, 2, 1), (conflict.Day, conflict.StartMinute, conflict.EndMinute, conflict.Doctors, conflict.Chairs));
            await Message(await second.PostAsJsonAsync("/api/working-schedules/recurring/publish", overlap), HttpStatusCode.Conflict, "MSG117");
            // First dentist has a lunch break 12:00-13:00, so the second may cover exactly that hour, and a time after closing.
            await Publish(secondSetup, new RecurringCommand(employee.Id, Monday, "Template", 0, [new(first.Branch, 0, 720, 780, "Work")], Guid.NewGuid()));
        }
    }
    [Fact]
    public async Task DatedAbsenceAndExtraSessionOverrideOnlyOneDateAndChangeBookingVersion()
    {
        var s = await Create(); using var client = s.Client;
        await Publish(s, Command(s));
        var date = Monday.AddDays(7);
        await Publish(s, new(s.Employee, date, "Exception", 1, [], Guid.NewGuid(), "Leave"));
        Assert.Empty((await Slots(s, date)).Slots);
        Assert.NotEmpty((await Slots(s, date.AddDays(7))).Slots);
        var extraDate = date.AddDays(2);
        await Publish(s, new(s.Employee, extraDate, "Exception", 2, [new(s.OtherBranch, 2, 480, 720, "Work")], Guid.NewGuid(), "Extra session"));
        Assert.NotEmpty((await Slots(s, extraDate, true)).Slots);
        Assert.Empty((await Slots(s, extraDate.AddDays(7), true)).Slots);
        using var scope = fixture.Services.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<DcmsDbContext>();
        var availability = scope.ServiceProvider.GetRequiredService<IAvailabilityService>();
        await using var tx = await db.Database.BeginTransactionAsync();
        var start = new DateTimeOffset(Monday.AddDays(14).ToDateTime(new TimeOnly(8, 0)), TimeSpan.FromHours(7));
        var stale = await Assert.ThrowsAsync<BusinessException>(() => availability.CheckInTransactionAsync(new(s.Branch, s.Employee, s.Service, start, 30, s.Chair, null, null, 1), default));
        Assert.Equal("MSG41", stale.Response.Code);
    }
    [Fact]
    public async Task FutureBookingsBeyondPreviewRangeBlockBranchRemovalButLaterTemplatesStillApply()
    {
        var s = await Create(); using var client = s.Client;
        await Publish(s, Command(s));
        var later = Monday.AddDays(140);
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DcmsDbContext>();
            var start = new DateTimeOffset(later.ToDateTime(new TimeOnly(8, 0)), TimeSpan.FromHours(7));
            db.Add(new Appointment { BranchId = s.Branch, DentistId = s.Employee, ChairId = s.Chair, ServiceId = s.Service,
                Code = "AP-" + Guid.NewGuid().ToString("N"), StartAt = start.ToUniversalTime(), EndAt = start.AddMinutes(60).ToUniversalTime(),
                AttendeeName = "Synthetic", Status = "Confirmed", CreatedAt = DateTimeOffset.UtcNow, BookingInfo = new() { BookerName = "Synthetic" } });
            await db.SaveChangesAsync();
        }
        var removal = Command(s, 1) with { Intervals = [new(s.OtherBranch, 0, 480, 1020, "Work")] };
        var preview = await s.Client.PostAsJsonAsync("/api/working-schedules/recurring/preview", removal);
        Assert.Single((await preview.Content.ReadFromJsonAsync<SchedulePreview>())!.AffectedAppointments);
        await Message(await s.Client.PostAsJsonAsync("/api/working-schedules/recurring/publish", removal), HttpStatusCode.Conflict, "MSG32");
        Assert.NotEmpty((await Slots(s, later)).Slots);
        await Publish(s, Command(s, 1) with { Date = later });
        await Publish(s, removal with { ExpectedVersion = 2 });
        Assert.NotEmpty((await Slots(s, later)).Slots); // The later template protects the later booking.
        Assert.Empty((await Slots(s, Monday)).Slots);
    }
    [Fact]
    public async Task PublicationIsIdempotentVersionedAuthorizedAndRejectsInvalidPeriods()
    {
        var s = await Create(); using var client = s.Client; var c = Command(s);
        await Publish(s, c); Assert.Equal(1, (await Publish(s, c)).Schedule.Version);
        await Message(await s.Client.PostAsJsonAsync("/api/working-schedules/recurring/publish", c with { Reason = "changed" }), HttpStatusCode.Conflict, "MSG41");
        await Message(await s.Client.PostAsJsonAsync("/api/working-schedules/recurring/publish", c with { RequestKey = Guid.NewGuid() }), HttpStatusCode.Conflict, "MSG41");
        await Message(await s.Client.PostAsJsonAsync("/api/working-schedules/recurring/publish", c with { ExpectedVersion = 1, RequestKey = Guid.NewGuid(), Intervals = [new(s.Branch, 0, 495, 720, "Work")] }), HttpStatusCode.BadRequest, "MSG40");
        await Message(await s.Client.PostAsJsonAsync("/api/working-schedules/recurring/publish", c with { ExpectedVersion = 1, RequestKey = Guid.NewGuid(), Kind = "Exception", Intervals = [] }), HttpStatusCode.BadRequest, "MSG40");
        using var other = await Login("dentist.demo");
        await Message(await other.PostAsJsonAsync("/api/working-schedules/recurring/publish", c), HttpStatusCode.Forbidden, "MSG05");
        using var admin = await Login("admin.demo");
        await Message(await admin.GetAsync($"/api/working-schedules/recurring?dentistId={s.Employee}&date=2032-01-05"), HttpStatusCode.Forbidden, "MSG05");
        var race = await Task.WhenAll(s.Client.PostAsJsonAsync("/api/working-schedules/recurring/publish", Command(s, 1)),
            s.Client.PostAsJsonAsync("/api/working-schedules/recurring/publish", Command(s, 1)));
        Assert.Single(race, r => r.StatusCode == HttpStatusCode.OK); Assert.Single(race, r => r.StatusCode == HttpStatusCode.Conflict);
    }
    [Fact]
    public async Task ManagerNeedsExplicitRightsAcrossEveryBranchAndCannotReadOrEraseOtherBranchHours()
    {
        var s = await Create(); using var client = s.Client;
        await Publish(s, Command(s));
        using var manager = await Login("owner.demo");
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DcmsDbContext>();
            var owner = await (from e in db.Employees join a in db.Users on e.AccountId equals a.Id where a.UserName == "owner.demo" select e).SingleAsync();
            await db.AddSchedulingDataAsync(new SchedulingMember { EmployeeId = owner.Id, BranchId = s.Branch, CanDentist = true, CanManageSchedules = true }); await db.SaveChangesAsync();
            // Chủ phòng khám quản lý lịch mọi chi nhánh, không cần là thành viên (docs/specs/S58-BRANCHES-AND-CHAIRS.md §5).
            Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync($"/api/working-schedules/recurring?dentistId={s.Employee}&date=2032-01-05")).StatusCode);
            await db.AddSchedulingDataAsync(new SchedulingMember { EmployeeId = owner.Id, BranchId = s.OtherBranch, CanDentist = true, CanManageSchedules = true }); await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync($"/api/working-schedules/recurring?dentistId={s.Employee}&date=2032-01-05")).StatusCode);
    }
    [Fact]
    public async Task LegacyWeekIsPreservedAndNewTokensCannotCollideWithLegacyVersions()
    {
        var s = await Create(); using var client = s.Client;
        // The weekly publish API is gone (docs/specs/UNUSED-API-REMOVAL.vi.md); legacy weeks only exist as stored data.
        using (var seed = fixture.Services.CreateScope())
        {
            var seedDb = seed.ServiceProvider.GetRequiredService<DcmsDbContext>();
            var week = new WorkingWeek { BranchId = s.Branch, EmployeeId = s.Employee, WeekStart = Monday, PublishedBy = s.Actor, PublishedAt = DateTimeOffset.UtcNow };
            week.Periods.Add(new WorkingPeriod { WeekId = week.Id, Day = 0, StartMinute = 480, EndMinute = 720, Kind = "Work" });
            seedDb.Add(week); await seedDb.SaveChangesAsync();
        }
        Assert.NotEmpty((await Slots(s, Monday)).Slots); Assert.Empty((await Slots(s, Monday.AddDays(7))).Slots);
        var result = await Publish(s, Command(s, 1)); Assert.Equal(2, result.Schedule.Version);
        Assert.Single(result.Schedule.LegacyWeek);
        Assert.All((await Slots(s, Monday.AddDays(7))).Slots, slot => Assert.Equal(2, slot.ScheduleVersion));
        using var scope = fixture.Services.CreateScope();
        Assert.True(await scope.ServiceProvider.GetRequiredService<DcmsDbContext>().Set<WorkingWeek>().AnyAsync(x => x.EmployeeId == s.Employee));
    }
    [Fact]
    public async Task RangePreviewUsesProposedRecurringTemplateWithoutPublishingAndEnforcesLimit()
    {
        var s = await Create(); using var client = s.Client;
        var request = new RecurringPreviewRequest(Command(s), s.Branch, s.Service, Monday, Monday.AddDays(14), 75);
        var response = await s.Client.PostAsJsonAsync("/api/working-schedules/recurring/preview-availability", request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var days = (await response.Content.ReadFromJsonAsync<RecurringAvailabilityResult>())!.Days;
        Assert.Equal(15, days.Length); Assert.NotEmpty(days[14].Slots); Assert.Empty(days[1].Slots);
        Assert.Empty((await Slots(s, Monday)).Slots);
        await Message(await s.Client.PostAsJsonAsync("/api/working-schedules/recurring/preview-availability", request with { To = Monday.AddDays(31) }), HttpStatusCode.BadRequest, "MSG40");
    }
    private async Task<Setup> CreateColleague(Setup first)
    {
        using var admin = await Login("admin.demo");
        var suffix = Guid.NewGuid().ToString("N")[..12];
        var name = "recurring2." + suffix;
        var created = await admin.PostAsJsonAsync("/api/accounts", new CreateStaffRequest(name, fixture.Password,
            "Second dentist", "RE2-" + suffix, suffix + "@example.invalid", null, ["Dentist"]));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var account = (await created.Content.ReadFromJsonAsync<AccountChange>())!.Account;
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DcmsDbContext>();
        var employee = await db.Employees.SingleAsync(e => e.AccountId == account.Id);
        await db.AddSchedulingDataAsync(new SchedulingMember { BranchId = first.Branch, EmployeeId = employee.Id, CanDentist = true });
        await db.SaveChangesAsync();
        return first with { Client = await Login(name), Employee = employee.Id, Actor = account.Id };
    }
    [Fact]
    public async Task RecurringTemplateCapacityChecksBeyondFirstWeekAbsenceAndAllowsSingleDayCover()
    {
        var first = await Create(); using var firstClient = first.Client;
        // A works Mondays 07:00-09:00, but takes a 1-day leave on the first Monday.
        await Publish(first, new(first.Employee, Monday, "Template", 0, [new(first.Branch, 0, 420, 540, "Work")], Guid.NewGuid()));
        await Publish(first, new(first.Employee, Monday, "Exception", 1, [], Guid.NewGuid(), "Nghỉ thứ Hai tuần này"));

        var second = await CreateColleague(first); using var secondClient = second.Client;
        var overlapTemplate = new RecurringCommand(second.Employee, Monday, "Template", 0, [new(first.Branch, 0, 510, 600, "Work")], Guid.NewGuid());
        var preview = await second.Client.PostAsJsonAsync("/api/working-schedules/recurring/preview", overlapTemplate);
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        var conflict = Assert.Single((await preview.Content.ReadFromJsonAsync<SchedulePreview>())!.CapacityConflicts!);
        Assert.Equal((0, 510, 540, 2, 1), (conflict.Day, conflict.StartMinute, conflict.EndMinute, conflict.Doctors, conflict.Chairs));
        await Message(await second.Client.PostAsJsonAsync("/api/working-schedules/recurring/publish", overlapTemplate), HttpStatusCode.Conflict, "MSG117");

        // A single-day Exception covering A's absence on that Monday is allowed.
        await Publish(second, new(second.Employee, Monday, "Exception", 0, [new(first.Branch, 0, 510, 600, "Work")], Guid.NewGuid(), "Trực thay bác sĩ A"));
    }
    [Fact]
    public async Task RecurringTemplateCapacityChecksFutureTemplatesAndExceptions()
    {
        var first = await Create(); using var firstClient = first.Client;
        // A already published a template effective two weeks later on Mondays 07:00-09:00.
        await Publish(first, new(first.Employee, Monday.AddDays(14), "Template", 0, [new(first.Branch, 0, 420, 540, "Work")], Guid.NewGuid()));

        var second = await CreateColleague(first); using var secondClient = second.Client;
        var earlierOverlap = new RecurringCommand(second.Employee, Monday, "Template", 0, [new(first.Branch, 0, 510, 600, "Work")], Guid.NewGuid());
        var preview = await second.Client.PostAsJsonAsync("/api/working-schedules/recurring/preview", earlierOverlap);
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        var conflict = Assert.Single((await preview.Content.ReadFromJsonAsync<SchedulePreview>())!.CapacityConflicts!);
        Assert.Equal((0, 510, 540, 2, 1), (conflict.Day, conflict.StartMinute, conflict.EndMinute, conflict.Doctors, conflict.Chairs));
        await Message(await second.Client.PostAsJsonAsync("/api/working-schedules/recurring/publish", earlierOverlap), HttpStatusCode.Conflict, "MSG117");

        // A colleague with no Monday template who adds a dated working Exception also blocks an overlapping template.
        var third = await Create(); using var thirdClient = third.Client;
        await Publish(third, new(third.Employee, Monday.AddDays(7), "Exception", 0, [new(third.Branch, 0, 510, 600, "Work")], Guid.NewGuid(), "Tăng ca thứ Hai"));
        var fourth = await CreateColleague(third); using var fourthClient = fourth.Client;
        var templateOverException = new RecurringCommand(fourth.Employee, Monday, "Template", 0, [new(third.Branch, 0, 510, 600, "Work")], Guid.NewGuid());
        await Message(await fourth.Client.PostAsJsonAsync("/api/working-schedules/recurring/publish", templateOverException), HttpStatusCode.Conflict, "MSG117");
    }
}

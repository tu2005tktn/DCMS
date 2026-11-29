using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DCMS.Application.Common;
using DCMS.Application.Features.Scheduling;
using DCMS.Domain.Features.Scheduling;
using Microsoft.EntityFrameworkCore;

namespace DCMS.Infrastructure.Features.Scheduling;

public sealed partial class WorkingScheduleService
{
    private DateOnly ClinicToday => DateOnly.FromDateTime(clock.GetUtcNow().ToOffset(TimeSpan.FromHours(7)).DateTime);
    private Task<List<WorkingScheduleRevision>> Revisions(int employee, CancellationToken ct) =>
        db.Set<WorkingScheduleRevision>().AsNoTracking()
            .Where(x => x.EmployeeId == employee).ToListAsync(ct);
    private static int Head(IEnumerable<WorkingScheduleRevision> revisions) => revisions.Select(x => x.Version).DefaultIfEmpty().Max();
    private async Task<int> HeadVersion(int employee, IEnumerable<WorkingScheduleRevision> revisions, CancellationToken ct) =>
        Math.Max(Head(revisions), await db.Set<WorkingWeek>().Where(x => x.EmployeeId == employee).Select(x => (int?)x.Version).MaxAsync(ct) ?? 0);
    private static RevisionDto Revision(WorkingScheduleRevision r) => new(r.Id, r.EmployeeId, r.Date, r.Kind, r.Version,
        r.Periods.Select(p => new BranchPeriod(p.BranchId, p.Day, p.StartMinute, p.EndMinute, p.Kind, p.Reason)).ToArray(), r.Reason, r.PublishedBy, r.PublishedAt);
    private static WorkingScheduleRevision? Effective(IEnumerable<WorkingScheduleRevision> revisions, DateOnly date) =>
        revisions.Where(x => x.Kind == "Exception" && x.Date == date).MaxBy(x => x.Version)
        ?? revisions.Where(x => x.Kind == "Template" && x.Date <= date).OrderByDescending(x => x.Date).ThenByDescending(x => x.Version).FirstOrDefault();
    private static WorkingScheduleRevision Proposed(RecurringCommand c, int version) => new()
    {
        EmployeeId = c.DentistId, Date = c.Date, Kind = c.Kind, Version = version, Reason = c.Reason.Trim(),
        Periods = c.Intervals.Select(p => new WorkingPeriod { BranchId = p.BranchId, Day = p.Day,
            StartMinute = p.StartMinute, EndMinute = p.EndMinute, Kind = p.Kind, Reason = p.Reason.Trim() }).ToList()
    };
    private async Task AuthorizeRecurring(int actor, int employee, CancellationToken ct)
    {
        var branches = (await ActiveMembers(ct)).Where(x => x.EmployeeId == employee).Select(x => x.BranchId).ToArray();
        if (branches.Length == 0) throw Error("MSG05", 403);
        foreach (var branch in branches) await Authorize(actor, branch, employee, ct);
        // An aggregate edit must not erase work at a branch outside the editor's rights.
        var publishedBranches = await db.Set<WorkingScheduleRevision>().Where(r => r.EmployeeId == employee)
            .SelectMany(r => r.Periods).Select(p => p.BranchId)
            .Union(db.Set<WorkingWeek>().Where(w => w.EmployeeId == employee).Select(w => w.BranchId)).Distinct().ToArrayAsync(ct);
        foreach (var branch in publishedBranches) await Authorize(actor, branch, employee, ct);
    }
    public async Task<RecurringScheduleDto> GetRecurringAsync(int actorId, int dentistId, DateOnly date, CancellationToken ct)
    {
        await AuthorizeRecurring(actorId, dentistId, ct);
        if (date.Year is < 2000 or > 2100) throw Error("MSG40");
        return await RecurringDto(dentistId, date, ct);
    }
    private async Task<RecurringScheduleDto> RecurringDto(int employee, DateOnly date, CancellationToken ct)
    {
        var revisions = await Revisions(employee, ct);
        var template = revisions.Where(x => x.Kind == "Template" && x.Date <= date)
            .OrderByDescending(x => x.Date).ThenByDescending(x => x.Version).FirstOrDefault();
        var exception = revisions.Where(x => x.Kind == "Exception" && x.Date == date).MaxBy(x => x.Version);
        var monday = Monday(date);
        var legacy = await db.Set<WorkingWeek>().AsNoTracking()
            .Where(x => x.EmployeeId == employee && x.WeekStart == monday).ToArrayAsync(ct);
        return new(employee, await HeadVersion(employee, revisions, ct), template == null ? null : Revision(template), exception == null ? null : Revision(exception),
            revisions.Where(x => x.Date > date).GroupBy(x => new { x.Kind, x.Date }).Select(g => g.MaxBy(x => x.Version)!)
                .OrderBy(x => x.Date).Select(Revision).ToArray(),
            legacy.Select(w => Dto(w, w.BranchId, employee, monday)).ToArray());
    }
    private async Task ValidateRecurring(int actor, RecurringCommand c, CancellationToken ct)
    {
        await AuthorizeRecurring(actor, c.DentistId, ct);
        if (c.RequestKey == Guid.Empty || c.Date < ClinicToday || c.Date.Year > 2100 || c.Kind is not ("Template" or "Exception")
            || c.Intervals == null || c.Intervals.Any(p => p == null) || c.Reason == null || c.Reason.Length > 500
            || (c.Kind == "Exception" && string.IsNullOrWhiteSpace(c.Reason))) throw Error("MSG40");
        var periods = c.Intervals.Select(p => new SchedulePeriod(p.Day, p.StartMinute, p.EndMinute, p.Kind, p.Reason)).ToArray();
        if (!ScheduleRules.ValidWeek(Monday(c.Date), periods)
            || c.Intervals.Any(p => p.StartMinute % 30 != 0 || p.EndMinute % 30 != 0)
            || c.Intervals.GroupBy(p => p.Day).Any(g => g.Select(p => p.BranchId).Distinct().Count() != 1)
            || (c.Kind == "Exception" && c.Intervals.Any(p => p.Day != c.Date.DayNumber - Monday(c.Date).DayNumber))) throw Error("MSG40");
        foreach (var branch in c.Intervals.Select(p => p.BranchId).Distinct()) await Authorize(actor, branch, c.DentistId, ct);
        if (c.ExpectedVersion != await HeadVersion(c.DentistId, await Revisions(c.DentistId, ct), ct)) throw Error("MSG41", 409);
    }
    // The same resolver is used by public GET, draft preview and transaction resource checks.
    private async Task<WorkingWeek?> Resolve(int branch, int employee, DateOnly date, RecurringCommand? draft, CancellationToken ct)
    {
        var revisions = await Revisions(employee, ct);
        var head = await HeadVersion(employee, revisions, ct);
        if (draft?.DentistId == employee) revisions.Add(Proposed(draft, head + 1));
        var selected = Effective(revisions, date);
        if (selected == null)
        {
            var legacy = await Week(branch, employee, Monday(date), ct);
            if (legacy != null && revisions.Count > 0) legacy.Version = head;
            return legacy;
        }
        return new WorkingWeek { Id = selected.Id, BranchId = branch, EmployeeId = employee, WeekStart = Monday(date),
            Version = head, PublishedAt = selected.PublishedAt, PublishedBy = selected.PublishedBy,
            Periods = selected.Periods.Where(p => p.BranchId == branch).Select(p => new WorkingPeriod {
                Day = p.Day, StartMinute = p.StartMinute, EndMinute = p.EndMinute, Kind = p.Kind, Reason = p.Reason }).ToList() };
    }
    private static readonly string[] DayNames = ["Thứ 2", "Thứ 3", "Thứ 4", "Thứ 5", "Thứ 6", "Thứ 7", "Chủ nhật"];
    private static string Hm(int minute) => $"{minute / 60:00}:{minute % 60:00}";
    public static string DescribeCapacity(IEnumerable<CapacityConflict> items) => string.Join("; ", items.Select(x =>
        $"{DayNames[x.Day]} {Hm(x.StartMinute)}–{Hm(x.EndMinute)}: {x.Doctors} bác sĩ cùng ca nhưng chi nhánh chỉ có {x.Chairs} ghế"));
    // Work minus Break, one flag per minute of the day.
    private static bool[] WorkMask(IEnumerable<(string Kind, int Start, int End)> periods)
    {
        var mask = new bool[1440]; var list = periods.ToArray();
        foreach (var p in list.Where(p => p.Kind == "Work")) for (var m = Math.Max(0, p.Start); m < Math.Min(1440, p.End); m++) mask[m] = true;
        foreach (var p in list.Where(p => p.Kind == "Break")) for (var m = Math.Max(0, p.Start); m < Math.Min(1440, p.End); m++) mask[m] = false;
        return mask;
    }
    private static DateOnly FirstOnOrAfter(DateOnly from, int day)
    {
        var date = Monday(from).AddDays(day);
        return date < from ? date.AddDays(7) : date;
    }

    // A chair serves one appointment at a time, so more dentists on shift than active chairs cannot all be booked.
    // For dated exceptions checks c.Date; for recurring templates checks all template epochs and colleagues' exceptions
    // across [c.Date, nextOwnTemplateDate), so a single-day leave or a future-dated template cannot hide an overflow.
    private async Task<CapacityConflict[]> CapacityConflictsRecurring(RecurringCommand c, CancellationToken ct)
    {
        var result = new List<CapacityConflict>();
        var members = await ActiveMembers(ct);
        var branches = c.Intervals.Select(p => p.BranchId).Distinct().ToArray();
        var branchData = new List<(int Branch, int Chairs, int[] Others)>();
        foreach (var branch in branches)
        {
            var chairs = await db.SchedulingChairs.AsNoTracking().CountAsync(x => x.BranchId == branch && x.Active, ct);
            var others = members.Where(x => x.BranchId == branch && x.CanDentist && x.EmployeeId != c.DentistId).Select(x => x.EmployeeId).Distinct().ToArray();
            if (chairs > 0 && others.Length + 1 > chairs) branchData.Add((branch, chairs, others));
        }
        if (branchData.Count == 0) return [];

        var employeeIds = branchData.SelectMany(b => b.Others).Append(c.DentistId).Distinct().ToArray();
        var revsByEmployee = (await db.Set<WorkingScheduleRevision>().AsNoTracking()
                .Where(x => employeeIds.Contains(x.EmployeeId)).ToListAsync(ct))
            .GroupBy(x => x.EmployeeId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var ownRevs = revsByEmployee.GetValueOrDefault(c.DentistId) ?? [];
        var draft = Proposed(c, Head(ownRevs) + 1);
        var ownWithDraft = ownRevs.Append(draft).ToList();
        DateOnly? nextOwnTemplateDate = c.Kind == "Template"
            ? ownRevs.Where(r => r.Kind == "Template" && r.Date > c.Date).Select(r => (DateOnly?)r.Date).Min()
            : null;
        var minWeekStart = Monday(c.Date);

        foreach (var (branch, chairs, others) in branchData)
        {
            var legacyByKey = (await db.Set<WorkingWeek>().AsNoTracking()
                    .Where(x => x.BranchId == branch && others.Contains(x.EmployeeId) && x.WeekStart >= minWeekStart).ToListAsync(ct))
                .ToDictionary(x => (x.EmployeeId, x.WeekStart));

            bool[] OtherWorkMask(int employeeId, DateOnly date, int day)
            {
                var rev = Effective(revsByEmployee.GetValueOrDefault(employeeId) ?? [], date);
                if (rev != null)
                    return WorkMask(rev.Periods.Where(p => p.BranchId == branch && p.Day == day).Select(p => (p.Kind, p.StartMinute, p.EndMinute)));
                return legacyByKey.TryGetValue((employeeId, Monday(date)), out var legacy)
                    ? WorkMask(legacy.Periods.Where(p => p.Day == day).Select(p => (p.Kind, p.StartMinute, p.EndMinute)))
                    : new bool[1440];
            }

            foreach (var day in c.Intervals.Where(p => p.BranchId == branch).Select(p => p.Day).Distinct())
            {
                var mine = WorkMask(c.Intervals.Where(p => p.BranchId == branch && p.Day == day).Select(p => (p.Kind, p.StartMinute, p.EndMinute)));
                if (!mine.Any(x => x)) continue;

                var datesToCheck = new SortedSet<DateOnly>();
                if (c.Kind == "Exception")
                {
                    datesToCheck.Add(c.Date);
                }
                else
                {
                    var firstDate = FirstOnOrAfter(c.Date, day);
                    if (nextOwnTemplateDate.HasValue && firstDate >= nextOwnTemplateDate.Value) continue;

                    bool InWindow(DateOnly d) => d >= firstDate && (!nextOwnTemplateDate.HasValue || d < nextOwnTemplateDate.Value);
                    var specialDates = new HashSet<DateOnly>();
                    foreach (var empId in others.Append(c.DentistId))
                    {
                        foreach (var r in (revsByEmployee.GetValueOrDefault(empId) ?? []).Where(r => r.Kind == "Exception" && r.Date.DayNumber - Monday(r.Date).DayNumber == day && InWindow(r.Date)))
                            specialDates.Add(r.Date);
                    }
                    foreach (var key in legacyByKey.Keys)
                    {
                        var d = key.WeekStart.AddDays(day);
                        if (InWindow(d)) specialDates.Add(d);
                    }
                    foreach (var d in specialDates)
                    {
                        if (Effective(ownWithDraft, d) == draft) datesToCheck.Add(d);
                    }

                    var epochStarts = new SortedSet<DateOnly> { firstDate };
                    foreach (var empId in others)
                    {
                        foreach (var r in (revsByEmployee.GetValueOrDefault(empId) ?? []).Where(r => r.Kind == "Template" && r.Date > firstDate && (!nextOwnTemplateDate.HasValue || r.Date < nextOwnTemplateDate.Value)))
                        {
                            var aligned = FirstOnOrAfter(r.Date, day);
                            if (!nextOwnTemplateDate.HasValue || aligned < nextOwnTemplateDate.Value) epochStarts.Add(aligned);
                        }
                    }

                    var epochList = epochStarts.ToArray();
                    for (var i = 0; i < epochList.Length; i++)
                    {
                        var epochEnd = i + 1 < epochList.Length ? epochList[i + 1] : nextOwnTemplateDate;
                        var probe = epochList[i];
                        while (specialDates.Contains(probe) && (!epochEnd.HasValue || probe < epochEnd.Value))
                            probe = probe.AddDays(7);
                        if (!epochEnd.HasValue || probe < epochEnd.Value)
                            datesToCheck.Add(probe);
                    }
                }

                var worstDoctors = new int[1440];
                foreach (var date in datesToCheck)
                {
                    if (Effective(ownWithDraft, date) != draft) continue;
                    var counts = new int[1440];
                    foreach (var employee in others)
                    {
                        var theirs = OtherWorkMask(employee, date, day);
                        for (var m = 0; m < 1440; m++) if (theirs[m]) counts[m]++;
                    }
                    for (var m = 0; m < 1440; m++)
                    {
                        if (mine[m] && counts[m] + 1 > chairs)
                            worstDoctors[m] = Math.Max(worstDoctors[m], counts[m] + 1);
                    }
                }

                int? start = null; var doctors = 0;
                for (var m = 0; m <= 1440; m++)
                {
                    var over = m < 1440 && worstDoctors[m] > chairs;
                    var now = m < 1440 ? worstDoctors[m] : 0;
                    if (over && start != null && now == doctors) continue;
                    if (start != null) { result.Add(new(branch, day, start.Value, m, doctors, chairs)); start = null; }
                    if (over) { start = m; doctors = now; }
                }
            }
        }
        return result.ToArray();
    }
    private async Task<AffectedAppointment[]> AffectedRecurring(RecurringCommand c, CancellationToken ct)
    {
        var from = Local(c.Date).ToUniversalTime();
        var appointments = await db.Appointments.AsNoTracking().Where(r => r.Status == "Confirmed"
            && r.DentistId == c.DentistId && r.EndAt > from && r.EndAt > clock.GetUtcNow()).ToArrayAsync(ct);
        var affected = new List<AffectedAppointment>();
        foreach (var r in appointments)
        {
            var local = r.StartAt.ToOffset(TimeSpan.FromHours(7));
            var date = DateOnly.FromDateTime(local.DateTime);
            // A date exception only changes its own date. Later templates and other exceptions still win.
            if (date < c.Date || (c.Kind == "Exception" && date != c.Date)) continue;
            var q = new AvailabilityQuery(r.BranchId, r.DentistId, r.ServiceId, date, (int)(r.EndAt - r.StartAt).TotalMinutes);
            try
            {
                await ValidateQuery(q, false, ct);
                if (Evaluate(q, false, local, r.ChairId, r.PatientId, r.Id, await Load(q, ct, c)) != null) continue;
            }
            catch (BusinessException) { }
            affected.Add(new(r.Id, r.Code, r.StartAt, r.EndAt, r.AttendeeName, r.Status));
        }
        return affected.ToArray();
    }
    public async Task<SchedulePreview> PreviewRecurringAsync(int actorId, RecurringCommand command, CancellationToken ct)
    {
        await ValidateRecurring(actorId, command, ct);
        return new(await AffectedRecurring(command, ct), await CapacityConflictsRecurring(command, ct));
    }
    public async Task<RecurringPublishResult> PublishRecurringAsync(int actorId, RecurringCommand command, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await Lock(ct);
        await AuthorizeRecurring(actorId, command.DentistId, ct);
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("recurring:" + JsonSerializer.Serialize(command))));
        var receipt = await db.Set<ScheduleReceipt>().AsNoTracking().SingleOrDefaultAsync(x => x.ActorId == actorId && x.RequestKey == command.RequestKey, ct);
        if (receipt != null)
        {
            if (receipt.Fingerprint != fingerprint) throw Error("MSG41", 409);
            return JsonSerializer.Deserialize<RecurringPublishResult>(receipt.ResultJson)!;
        }
        await ValidateRecurring(actorId, command, ct);
        if ((await AffectedRecurring(command, ct)).Length > 0) throw Error("MSG32", 409);
        var capacity = await CapacityConflictsRecurring(command, ct);
        if (capacity.Length > 0) throw new BusinessException(409, new SystemMessage("MSG117", "Không đủ ghế để đăng ký khung giờ này. " + DescribeCapacity(capacity)));
        var revision = Proposed(command, command.ExpectedVersion + 1);
        revision.PublishedBy = actorId; revision.PublishedAt = clock.GetUtcNow();
        db.Add(revision);
        await db.SaveChangesAsync(ct);
        var result = new RecurringPublishResult(await RecurringDto(command.DentistId, command.Date, ct), SystemMessages.Get("MSG33"));
        db.Add(new ScheduleReceipt { ActorId = actorId, RequestKey = command.RequestKey, Fingerprint = fingerprint, ResultJson = JsonSerializer.Serialize(result) });
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return result;
    }
    public async Task<RecurringAvailabilityResult> PreviewRecurringAvailabilityAsync(int actorId, RecurringPreviewRequest request, CancellationToken ct)
    {
        await ValidateRecurring(actorId, request.Schedule, ct);
        await Authorize(actorId, request.BranchId, request.Schedule.DentistId, ct);
        if (request.From.Year < 2000 || request.To.Year > 2100 || request.To < request.From || request.To.DayNumber - request.From.DayNumber > 30) throw Error("MSG40");
        var result = new List<AvailabilityResult>();
        for (var date = request.From; date <= request.To; date = date.AddDays(1))
            result.Add(await Query(new(request.BranchId, request.Schedule.DentistId, request.ServiceId, date, request.DurationMinutes, request.AssistantId), false, ct, request.Schedule));
        return new(result.ToArray());
    }
}

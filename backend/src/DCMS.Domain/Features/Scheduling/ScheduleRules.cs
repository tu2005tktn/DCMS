using DCMS.Domain.Common;

namespace DCMS.Domain.Features.Scheduling;

// WorkingPeriod.Kind: a shift, or a break inside a shift.
public static class SchedulePeriodKinds
{
    public const string Work = "Work";
    public const string Break = "Break";
}

// WorkingScheduleRevision.Kind: a weekly template from its date on, or a replacement for one date.
public static class ScheduleRevisionKinds
{
    public const string Template = "Template";
    public const string Exception = "Exception";
}

public readonly record struct SchedulePeriod(int Day, int StartMinute, int EndMinute, string Kind, string Reason = "");

// A period of a recurring schedule, at the branch where it is worked.
public readonly record struct BranchSchedulePeriod(int BranchId, int Day, int StartMinute, int EndMinute, string Kind, string Reason = "");

// One stretch of minutes where more dentists are on shift than the branch has chairs.
public readonly record struct CapacityRun(int StartMinute, int EndMinute, int Doctors);

public static class ScheduleRules
{
    public const int MinutesPerDay = 1440;
    public const int MaxPeriodsPerWeek = 140;
    public const int ReasonMaxLength = 500;
    // Weekly periods start and end on 15-minute marks; recurring schedules on 30-minute marks.
    public const int WeekGridMinutes = 15;
    public const int RecurringGridMinutes = 30;
    public const int MaxDurationMinutes = 480;

    public static bool Overlaps(int start, int end, int otherStart, int otherEnd) => start < otherEnd && otherStart < end;
    public static bool ValidDuration(int minutes, bool isPublic) => minutes is >= 1 and <= MaxDurationMinutes;

    // Schedule and availability dates stay within 2000–2100.
    public static bool DateInRange(DateOnly date) => date.Year is >= 2000 and <= 2100;

    public static DateOnly WeekStart(DateOnly date) => date.AddDays(-(((int)date.DayOfWeek + 6) % 7));

    // Day of the week counted from Monday (0) to Sunday (6).
    public static int DayIndex(DateOnly date) => date.DayNumber - WeekStart(date).DayNumber;

    // The first date on or after `from` that falls on `day` of the week.
    public static DateOnly FirstOnOrAfter(DateOnly from, int day)
    {
        var date = WeekStart(from).AddDays(day);
        return date < from ? date.AddDays(7) : date;
    }

    // `minute` minutes after midnight of `date` at the clinic, kept in clinic time (UTC+7).
    public static DateTimeOffset ClinicMoment(DateOnly date, int minute = 0) =>
        new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), ClinicTime.Offset).AddMinutes(minute);

    public static bool ValidWeek(DateOnly weekStart, IReadOnlyList<SchedulePeriod> periods)
    {
        if (weekStart.DayOfWeek != DayOfWeek.Monday || periods.Count > MaxPeriodsPerWeek) return false;
        foreach (var p in periods)
        {
            if (p.Day is < 0 or > 6 || p.StartMinute < 0 || p.EndMinute > MinutesPerDay || p.StartMinute >= p.EndMinute
                || p.StartMinute % WeekGridMinutes != 0 || p.EndMinute % WeekGridMinutes != 0
                || p.Kind is not (SchedulePeriodKinds.Work or SchedulePeriodKinds.Break)
                || p.Reason == null || p.Reason.Length > ReasonMaxLength
                || (p.Kind != SchedulePeriodKinds.Work && string.IsNullOrWhiteSpace(p.Reason))) return false;
            if (p.Kind != SchedulePeriodKinds.Work && !periods.Any(w => w.Day == p.Day && w.Kind == SchedulePeriodKinds.Work
                && w.StartMinute <= p.StartMinute && w.EndMinute >= p.EndMinute)) return false;
        }
        for (var i = 0; i < periods.Count; i++)
            for (var j = i + 1; j < periods.Count; j++)
                if (periods[i].Day == periods[j].Day
                    && (periods[i].Kind == SchedulePeriodKinds.Work) == (periods[j].Kind == SchedulePeriodKinds.Work)
                    && Overlaps(periods[i].StartMinute, periods[i].EndMinute, periods[j].StartMinute, periods[j].EndMinute)) return false;
        return true;
    }

    public static bool Covers(IEnumerable<SchedulePeriod> periods, int day, int start, int end) =>
        periods.Any(p => p.Day == day && p.Kind == SchedulePeriodKinds.Work && p.StartMinute <= start && p.EndMinute >= end)
        && !periods.Any(p => p.Day == day && p.Kind != SchedulePeriodKinds.Work && Overlaps(start, end, p.StartMinute, p.EndMinute));

    // A recurring schedule from `date` on: dated today or later, a known kind with a reason (required for an exception),
    // a valid week on 30-minute marks, one branch per day, and an exception only on its own weekday.
    public static bool RecurringValid(DateOnly date, DateOnly today, string kind, string? reason, IReadOnlyList<BranchSchedulePeriod> periods)
    {
        if (date < today || date.Year > 2100 || kind is not (ScheduleRevisionKinds.Template or ScheduleRevisionKinds.Exception)
            || reason == null || reason.Length > ReasonMaxLength
            || (kind == ScheduleRevisionKinds.Exception && string.IsNullOrWhiteSpace(reason))) return false;
        var week = periods.Select(p => new SchedulePeriod(p.Day, p.StartMinute, p.EndMinute, p.Kind, p.Reason)).ToArray();
        return ValidWeek(WeekStart(date), week)
            && !periods.Any(p => p.StartMinute % RecurringGridMinutes != 0 || p.EndMinute % RecurringGridMinutes != 0)
            && !periods.GroupBy(p => p.Day).Any(g => g.Select(p => p.BranchId).Distinct().Count() != 1)
            && !(kind == ScheduleRevisionKinds.Exception && periods.Any(p => p.Day != DayIndex(date)));
    }

    // The revision in force on `date`: that date's latest exception, else the latest template dated on or before it.
    public static WorkingScheduleRevision? Effective(IEnumerable<WorkingScheduleRevision> revisions, DateOnly date) =>
        revisions.Where(x => x.Kind == ScheduleRevisionKinds.Exception && x.Date == date).MaxBy(x => x.Version)
        ?? revisions.Where(x => x.Kind == ScheduleRevisionKinds.Template && x.Date <= date)
            .OrderByDescending(x => x.Date).ThenByDescending(x => x.Version).FirstOrDefault();

    // Start minutes offered on `day`: every slot step inside each shift, where the appointment still ends by midnight.
    public static IEnumerable<int> CandidateMinutes(IEnumerable<SchedulePeriod> periods, int day, int slotMinutes, int durationMinutes) =>
        periods.Where(p => p.Day == day && p.Kind == SchedulePeriodKinds.Work)
            .SelectMany(p => Enumerable.Range(0, (p.EndMinute - p.StartMinute - 1) / slotMinutes + 1)
                .Select(index => p.StartMinute + index * slotMinutes))
            .Where(minute => minute + durationMinutes <= MinutesPerDay).Distinct().Order();

    // A start lies on the slot grid of a shift that begins at or before it, and the appointment ends by midnight.
    public static bool OnSlotGrid(IEnumerable<SchedulePeriod> periods, int day, int minute, int durationMinutes, int slotMinutes) =>
        minute + durationMinutes <= MinutesPerDay
        && periods.Any(p => p.Day == day && p.Kind == SchedulePeriodKinds.Work && p.StartMinute <= minute && minute < p.EndMinute
            && (minute - p.StartMinute) % slotMinutes == 0);

    // Work minus breaks, one flag per minute of the day.
    public static bool[] WorkMask(IEnumerable<(string Kind, int Start, int End)> periods)
    {
        var mask = new bool[MinutesPerDay]; var list = periods.ToArray();
        foreach (var p in list.Where(p => p.Kind == SchedulePeriodKinds.Work))
            for (var m = Math.Max(0, p.Start); m < Math.Min(MinutesPerDay, p.End); m++) mask[m] = true;
        foreach (var p in list.Where(p => p.Kind == SchedulePeriodKinds.Break))
            for (var m = Math.Max(0, p.Start); m < Math.Min(MinutesPerDay, p.End); m++) mask[m] = false;
        return mask;
    }

    // Consecutive minutes where `doctors[m]` exceeds the chairs, split wherever the number of doctors changes.
    public static IReadOnlyList<CapacityRun> OverCapacityRuns(int[] doctors, int chairs)
    {
        var runs = new List<CapacityRun>();
        int? start = null; var count = 0;
        for (var m = 0; m <= MinutesPerDay; m++)
        {
            var over = m < MinutesPerDay && doctors[m] > chairs;
            var now = m < MinutesPerDay ? doctors[m] : 0;
            if (over && start != null && now == count) continue;
            if (start != null) { runs.Add(new(start.Value, m, count)); start = null; }
            if (over) { start = m; count = now; }
        }
        return runs;
    }
}

// Booking settings of a branch: the slot step and the services patients may book.
public static class BookingSettingsRules
{
    public const string InitialExaminationName = "Khám";
    public const int InitialExaminationMinutes = 30;
    public const int MaxServices = 500;
    public const int ServiceNameMaxLength = 160;

    public static bool SlotIntervalValid(int minutes) => minutes is >= 1 and <= 120;
    public static bool ServiceValid(int id, string? name, int durationMinutes) =>
        id >= 0 && !string.IsNullOrWhiteSpace(name) && name.Trim().Length <= ServiceNameMaxLength && ScheduleRules.ValidDuration(durationMinutes, true);
}

namespace DCMS.Domain.Features.Scheduling;

public sealed class SchedulingBranch
{
    public int Id { get; set; }
    public string? Code { get; set; }
    public string Name { get; set; } = "";
    public string? Address { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public bool Active { get; set; } = true;
    public int SlotIntervalMinutes { get; set; } = 15;
    public int Version { get; set; } = 1;
    public List<SchedulingMember> Members { get; set; } = [];
    public List<SchedulingChair> Chairs { get; set; } = [];
}
public sealed class SchedulingMember
{
    public int BranchId { get; set; }
    public int EmployeeId { get; set; }
    public bool Active { get; set; } = true;
    public bool CanDentist { get; set; }
    public bool CanManageSchedules { get; set; }
}
public sealed class SchedulingChair
{
    public string? Code { get; set; }
    public int Version { get; set; } = 1;
    public int Id { get; set; }
    public int BranchId { get; set; }
    public string Name { get; set; } = "";
    public bool Active { get; set; } = true;
    public int OpenMinute { get; set; } = 0;
    public int CloseMinute { get; set; } = 1440;
}
public sealed class SchedulingService
{
    public string Unit { get; set; } = "lần";
    public bool IsInitialExamination { get; set; }
    public bool PublicBookable { get; set; } = true;
    public int Id { get; set; }
    public int BranchId { get; set; }
    public string Name { get; set; } = "";
    public int PublicDurationMinutes { get; set; } = 30;
    public bool Active { get; set; } = true;
    public long? ReferenceUnitPriceVnd { get; set; }
    public int PriceVersion { get; set; } = 1;
}
public sealed class WorkingWeek : WorkingScheduleRecord
{
    public int BranchId { get; set; }
    public DateOnly WeekStart { get; set; }

}

// Immutable publications; a later revision on the same effective date supersedes the earlier one.
public sealed class WorkingScheduleRevision : WorkingScheduleRecord
{
    public DateOnly Date { get; set; }
    public string Kind { get; set; } = ScheduleRevisionKinds.Template;
    public string Reason { get; set; } = "";

}
public sealed class WorkingPeriod
{
    public int BranchId { get; set; }
    public Guid RevisionId { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WeekId { get; set; }
    public int Day { get; set; }
    public int StartMinute { get; set; }
    public int EndMinute { get; set; }
    public string Kind { get; set; } = SchedulePeriodKinds.Work;
    public string Reason { get; set; } = "";
}
public sealed class ScheduleReceipt : DCMS.Domain.Common.CommandReceiptRecord
{
    public int ActorId { get; set; }
}

public abstract class WorkingScheduleRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int EmployeeId { get; set; }
    public int Version { get; set; } = 1;
    public int PublishedBy { get; set; }
    public DateTimeOffset PublishedAt { get; set; }
    public List<WorkingPeriod> Periods { get; set; } = [];
}

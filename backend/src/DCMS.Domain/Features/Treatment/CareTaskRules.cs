namespace DCMS.Domain.Features.Treatment;

public static class CareTaskStatuses
{
    public const string Open = "Open";
    public const string InProgress = "InProgress";
    public const string Done = "Done";
    public const string Cancelled = "Cancelled";
    public static readonly string[] All = [Open, InProgress, Done, Cancelled];
    // Worklist filter value meaning "still to do" (Open or InProgress); never stored on a task.
    public const string PendingFilter = "Pending";

    // A finished task is read-only: no update and no further contact attempt.
    public static bool IsFinished(string status) => status is Done or Cancelled;
}

// Follow-up contact attempts recorded on a care task.
public static class CareContactRules
{
    public const string Rebooked = "Rebooked";
    public static readonly string[] Channels = ["Phone", "InPerson", "Other"];
    public static readonly string[] Results = ["Reached", "NoAnswer", Rebooked, "Declined", "Other"];
    public const int NextActionMaxLength = 1000;
    public const int ContentMaxLength = 4000;
}

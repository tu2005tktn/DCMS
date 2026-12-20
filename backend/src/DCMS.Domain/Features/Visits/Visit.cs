namespace DCMS.Domain.Features.Visits;

public static class VisitStatuses
{
    public const string Queued = "Queued";
    public const string InProgress = "InProgress";
    public const string ExaminationConfirmed = "ExaminationConfirmed";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";
    public static readonly string[] All = [Queued, InProgress, ExaminationConfirmed, Completed, Cancelled];
    // The visit is open for clinical work (orders, prescriptions, documents, activities).
    public static readonly string[] Open = [InProgress, ExaminationConfirmed];
    // The examination form has been confirmed by the dentist.
    public static readonly string[] HasConfirmedExamination = [ExaminationConfirmed, Completed];
}

public static class AttendancePurposes
{
    public const string InitialExamination = "InitialExamination";
    public const string TreatmentContinuation = "TreatmentContinuation";
    public const string PostoperativeOrWarrantyReview = "PostoperativeOrWarrantyReview";
    public const string PeriodicOrNewProblem = "PeriodicOrNewProblem";
    public static readonly string[] All = [InitialExamination, TreatmentContinuation, PostoperativeOrWarrantyReview, PeriodicOrNewProblem];
}

// The queue is a projection of Visit, never a second attendance record.
public sealed class Visit
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AppointmentId { get; set; }
    public int PatientId { get; set; }
    public int BranchId { get; set; }
    public int DentistId { get; set; }
    public string Status { get; set; } = VisitStatuses.Queued;
    public int Version { get; set; } = 1;
    public List<DCMS.Domain.Features.Examinations.InvestigationOrder> Investigations { get; set; } = [];
    public DateTimeOffset ArrivalAt { get; set; }
    public int RecordedBy { get; set; }
    public string? ArrivalReason { get; set; }
    public string Purpose { get; set; } = AttendancePurposes.InitialExamination;
    public string? Note { get; set; }
    // An extra examination opened from a treatment-continuation visit when a new problem shows up
    // mid-session: points back at that treatment visit so the doctor can return and update the plan.
    public Guid? SourceVisitId { get; set; }
}

public sealed class ReceptionReceipt : DCMS.Domain.Common.CommandReceiptRecord
{
    public int ActorAccountId { get; set; }
    public Guid VisitId { get; set; }
}

public sealed class VisitAudit : DCMS.Domain.Common.AuditRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid VisitId { get; set; }
    public int ActorAccountId { get; set; }
    public int? DecidingDentistId { get; set; }
    public string Action { get; set; } = "CheckIn";
    public string Reason { get; set; } = "";
    public DateTimeOffset OccurredAt { get; set; }
    public string BeforeJson { get; set; } = "{}";
    public string AfterJson { get; set; } = "{}";
}

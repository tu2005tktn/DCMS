namespace DCMS.Domain.Features.Appointments;

public static class AppointmentRules
{
    public static bool PublicLeadTimeValid(DateTimeOffset now, DateTimeOffset start) => start >= now.AddMinutes(60);
    public static bool CanSelfService(string status, DateTimeOffset start, DateTimeOffset now) =>
        status == "Confirmed" && start >= now.AddHours(12);
}

public sealed class AppointmentBookingInfo
{
    public string BookerName { get; set; } = "";
    public string? BookerContact { get; set; }
    public DateOnly? AttendeeBirthDate { get; set; }
    public string AttendeeRelation { get; set; } = "Self";
    public string? ExceptionReason { get; set; }

    public string? Phone() => BookerContact is { Length: > 0 } c && !c.Contains('@') ? c : null;
    public string? Email() => BookerContact is { Length: > 0 } c && c.Contains('@') ? c : null;
}

public sealed class Appointment
{
    public AppointmentBookingInfo BookingInfo { get; set; } = new();
    public List<AppointmentSupportRequest> SupportRequests { get; set; } = [];
    public List<AppointmentReminder> Reminders { get; set; } = [];
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Code { get; set; } = "";
    public int BranchId { get; set; }
    public int? BookerAccountId { get; set; }
    public Guid? FamilyMemberId { get; set; }
    public int? PatientId { get; set; }
    public string AttendeeName { get; set; } = "";
    public string Kind { get; set; } = "Standard";
    public string Source { get; set; } = "App";
    public int? ServiceId { get; set; }
    public string? Reason { get; set; }
    public int DentistId { get; set; }
    public int ChairId { get; set; }
    public DateTimeOffset StartAt { get; set; }
    public DateTimeOffset EndAt { get; set; }
    // Treatment dossier of a follow-up appointment (Kind = FollowUp); see docs/specs/FOLLOW-UP-INSTRUCTION-REMOVAL.vi.md.
    public Guid? DossierId { get; set; }
    public string Status { get; set; } = "Confirmed";
    public int Version { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class AppointmentSupportRequest
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Code { get; set; } = "";
    public Guid AppointmentId { get; set; }
    public string Kind { get; set; } = "General";
    public string Status { get; set; } = "Pending";
    public int Version { get; set; } = 1;
    public Guid RequestKey { get; set; }
    public int? RequesterAccountId { get; set; }
    public string RequesterName { get; set; } = "";
    public string? RequesterPhone { get; set; }
    public string? Reason { get; set; }
    public DateTimeOffset? ProposedStartAt { get; set; }
    public string? ProposedReason { get; set; }
    public Guid? AppointmentActionRequestKey { get; set; }
    public DateTimeOffset? RequesterVerifiedAt { get; set; }
    public int? RequesterVerifiedBy { get; set; }
    public string? RequesterVerification { get; set; }
    public string? DecisionReason { get; set; }
    public string? PublicNote { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public int? DecidedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class AppointmentSupportHistory : DCMS.Domain.Common.AuditRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid RequestId { get; set; }
    public Guid AppointmentId { get; set; }
    public int? ActorAccountId { get; set; }
    public string ActorKind { get; set; } = "System";
    public string Action { get; set; } = "RequestSubmitted";
    public string? Notes { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
}

public sealed class SupportRequestReceipt : DCMS.Domain.Common.CommandReceiptRecord
{
    public int ActorAccountId { get; set; }
    public Guid SupportRequestId { get; set; }
}

public sealed class InAppNotification : NotificationRecord
{
    public string PublicId { get; set; } = "";
    public int? AccountId { get; set; }
    public int? BranchId { get; set; }
    public string Kind { get; set; } = "AppointmentBooked";
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
    public Guid? AppointmentId { get; set; }
    public Guid? RequestId { get => Data.RequestId; set => Data.RequestId = value; }
    public string? DeepLink { get => Data.DeepLink; set => Data.DeepLink = value; }
    public bool HasExternalFailure { get => Data.HasExternalFailure; set => Data.HasExternalFailure = value; }
    public string DedupeKey { get; set; } = "";
    public List<NotificationDelivery> Deliveries { get; set; } = [];
}

// One delivery attempt record per notification and channel; stored as a row kind of IN_APP_NOTIFICATION
// (docs/specs/NOTIFICATION-STORAGE.vi.md).
public sealed class NotificationDelivery : NotificationRecord
{
    public Guid NotificationId { get; set; }
    public string Channel { get; set; } = "InApp";
    public string Status { get; set; } = "Pending";
    public int AttemptCount { get; set; }
    public DateTimeOffset? LastAttemptAt { get => Data.LastAttemptAt; set => Data.LastAttemptAt = value; }
    public DateTimeOffset? NextRetryAt { get; set; }
    public string? LastError { get; set; }
}

public sealed class PushDevice
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int AccountId { get; set; }
    public string Token { get; set; } = "";
    public string Platform { get; set; } = "android";
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class AppointmentReminder
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AppointmentId { get; set; }
    public int AppointmentVersion { get; set; }
    public int AccountId { get; set; }
    public int LeadMinutes { get; set; }
    public DateTimeOffset DueAt { get; set; }
    public string Status { get; set; } = "Pending";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ProcessedAt { get; set; }
}

// Work item for staff after an external delivery failed; stored as a row kind of IN_APP_NOTIFICATION.
public sealed class StaffHandlingItem : NotificationRecord
{
    public string Kind { get; set; } = "ExternalDeliveryFailed";
    public int? BranchId { get; set; }
    public Guid? AppointmentId { get; set; }
    public Guid? NotificationId { get; set; }
    public int AttemptCount { get; set; }
    public string Error { get; set; } = "";
    public string Status { get; set; } = "Open";
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class AppointmentChange : DCMS.Domain.Common.AuditRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AppointmentId { get; set; }
    public int ActorAccountId { get; set; }
    public string ActorKind { get; set; } = "SELF";
    public string Action { get; set; } = "";
    // Slot before and after the change; stored in AUDIT_LOG.BeforeJson / AfterJson (New is null for a cancel or no-show).
    public AppointmentSlotSnapshot Old { get; set; } = new();
    public AppointmentSlotSnapshot? New { get; set; }
    public DateTimeOffset OldStart { get => Old.Start; set => Old.Start = value; }
    public DateTimeOffset OldEnd { get => Old.End; set => Old.End = value; }
    public int OldDentistId { get => Old.DentistId ?? 0; set => Old.DentistId = value; }
    public int OldChairId { get => Old.ChairId ?? 0; set => Old.ChairId = value; }
    public DateTimeOffset? NewStart { get => New?.Start; set { if (value is { } v) (New ??= new()).Start = v; } }
    public DateTimeOffset? NewEnd { get => New?.End; set { if (value is { } v) (New ??= new()).End = v; } }
    public int? NewDentistId { get => New?.DentistId; set { if (value is { } v) (New ??= new()).DentistId = v; } }
    public int? NewChairId { get => New?.ChairId; set { if (value is { } v) (New ??= new()).ChairId = v; } }
    public string Reason { get; set; } = "";
    public string? RequesterVerification { get; set; }
    public Guid RequestKey { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
}

public sealed class AppointmentSlotSnapshot
{
    public DateTimeOffset Start { get; set; }
    public DateTimeOffset End { get; set; }
    public int? DentistId { get; set; }
    public int? ChairId { get; set; }
}

public sealed class AppointmentChangeReceipt : DCMS.Domain.Common.CommandReceiptRecord
{
    public int ActorAccountId { get; set; }
    public Guid AppointmentId { get; set; }
}

public sealed class AppointmentReceipt : DCMS.Domain.Common.CommandReceiptRecord
{
    public string ActorScope { get; set; } = "";
    public Guid AppointmentId { get; set; }
}

// Written with the booking transaction; the dispatcher is owned by TV5.
public sealed class AppointmentOutboxEvent : NotificationRecord
{
    public Guid? AggregateId { get; set; }
    public string EventType { get; set; } = "AppointmentConfirmed";
    public string Status { get; set; } = "Pending";
    public string PayloadJson { get => Data.PayloadJson ?? ""; set => Data.PayloadJson = value; }
    public DateTimeOffset OccurredAt { get; set; }
    public DateTimeOffset? DispatchedAt
    {
        get => Data.DispatchedAt;
        set
        {
            Data.DispatchedAt = value;
            Status = value.HasValue ? "Dispatched" : "Pending";
        }
    }
}

public sealed class NotificationData
{
    public Guid? RequestId { get; set; }
    public string? DeepLink { get; set; }
    public bool HasExternalFailure { get; set; }
    public DateTimeOffset? LastAttemptAt { get; set; }
    public string? PayloadJson { get; set; }
    public DateTimeOffset? DispatchedAt { get; set; }
}

public abstract class NotificationRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public NotificationData Data { get; set; } = new();
}

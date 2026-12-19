using DCMS.Application.Features.Appointments;

namespace DCMS.Application.Features.Reception;

public sealed record CheckInRequest(int PatientId, int ExpectedVersion, Guid RequestKey, bool IdentityConfirmed,
    DateTimeOffset? ArrivalAt, string? ArrivalReason, string Purpose, string? Note);
public sealed record ReceptionQuery(int BranchId, DateOnly Date, int? DentistId = null, string? Status = null,
    string? Keyword = null, int Page = 1, int PageSize = 20);
public sealed record ReceptionPage<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize,
    DateOnly ClinicDate, DateTimeOffset ServerNow);
public sealed record ReceptionOptions(AppointmentOptions Calendar, bool CanCheckIn, DateOnly ClinicDate, DateTimeOffset ServerNow);
public sealed record ReceptionAppointment(Guid AppointmentId, string Code, int BranchId, string BranchName,
    int DentistId, string DentistName, int ChairId, string ChairName,
    DateTimeOffset StartAt, DateTimeOffset EndAt, string Status, int Version, int? PatientId,
    string? PatientCode, string? PatientName, string BookerName, string? BookerPhone, string? BookerEmail,
    string AttendeeName, DateOnly? AttendeeBirthDate, string AttendeeRelation, Guid? VisitId,
    bool CanCheckIn, string? IneligibleReason, bool CanUndoNoShow = false,
    string Kind = "Standard", Guid? DossierId = null, string? VisitPurpose = null, string? OpenVisitPath = null);
public sealed record ReceptionDetail(ReceptionAppointment Appointment, VisitResult? Visit,
    DateOnly ClinicDate, DateTimeOffset ServerNow, bool CanBackdate);
public sealed record VisitResult(Guid VisitId, int PatientId, string PatientCode, string PatientName,
    Guid AppointmentId, string AppointmentCode, int BranchId, string BranchName, int DentistId, string DentistName,
    int ChairId, DateTimeOffset AppointmentAt, DateTimeOffset ArrivalAt,
    string Status, string AppointmentStatus, int VisitVersion, int AppointmentVersion, string Purpose,
    string? Note, string? ArrivalReason,
    int WaitingMinutes, bool Replayed, string OpenVisitPath);
// A reception queue as one account may see it: a whole branch, or only one dentist's visits in it (DentistId = employee id).
public sealed record QueueWatch(int BranchId, int? DentistId);

public interface IReceptionService
{
    Task<ReceptionOptions> OptionsAsync(int actorId, CancellationToken ct);
    Task<ReceptionPage<ReceptionAppointment>> AppointmentsAsync(int actorId, ReceptionQuery query, CancellationToken ct);
    // Confirmed bookings of any date whose time has ended without check-in; Date and Status of the query are ignored.
    Task<ReceptionPage<ReceptionAppointment>> OverdueAsync(int actorId, ReceptionQuery query, CancellationToken ct);
    Task<ReceptionDetail> DetailAsync(int actorId, Guid appointmentId, CancellationToken ct);
    Task<ReceptionPage<VisitResult>> QueueAsync(int actorId, ReceptionQuery query, CancellationToken ct);
    Task<VisitResult> VisitAsync(int actorId, Guid visitId, CancellationToken ct, bool clinical = false);
    Task<VisitResult> CheckInAsync(int actorId, Guid appointmentId, CheckInRequest request, CancellationToken ct);
    // The queues the account may read, by the same rules as QueueAsync; empty without reception.read. Used for realtime groups.
    Task<IReadOnlyList<QueueWatch>> QueueWatchesAsync(int actorId, CancellationToken ct);
}

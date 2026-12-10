using System.Diagnostics.CodeAnalysis;
using System.Net.Mail;
using System.Text.RegularExpressions;
using DCMS.Domain.Common;

namespace DCMS.Domain.Features.Appointments;

// Appointment.Status. A booking starts Confirmed; reception moves it to CheckedIn, treatment to InProgress/Completed.
public static class AppointmentStatuses
{
    public const string Confirmed = "Confirmed";
    public const string CheckedIn = "CheckedIn";
    public const string InProgress = "InProgress";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";
    public const string NoShow = "NoShow";

    public static readonly string[] All = [Confirmed, CheckedIn, InProgress, Completed, Cancelled, NoShow];
    // Not yet over: shown as upcoming until its end has passed.
    public static readonly string[] Active = [Confirmed, CheckedIn, InProgress];
    // Bookings that take their chair, dentist and patient for their time.
    public static readonly string[] HoldingTime = [Confirmed, CheckedIn, InProgress, Completed];
}

// Appointment.Kind. A follow-up belongs to a treatment dossier; a walk-in is booked at the counter.
public static class AppointmentKinds
{
    public const string Standard = "Standard";
    public const string WalkIn = "WalkIn";
    public const string FollowUp = "FollowUp";
}

// Appointment.Source: the channel through which the booking was made. Patients always book through the app.
public static class AppointmentSources
{
    public const string Phone = "Phone";
    public const string Zalo = "Zalo";
    public const string Facebook = "Facebook";
    public const string InPerson = "InPerson";
    public const string App = "App";

    public static readonly string[] Staff = [Phone, Zalo, Facebook, InPerson, App];
}

// AppointmentBookingInfo.AttendeeRelation: whether the booker attends or books for someone else.
public static class AttendeeRelations
{
    public const string Self = "Self";
    public const string Relative = "Relative";
}

// AppointmentChange.Action.
public static class AppointmentChangeActions
{
    public const string Cancel = "CANCEL";
    public const string Reschedule = "RESCHEDULE";
    public const string NoShow = "NO_SHOW";
    public const string UndoNoShow = "UNDO_NO_SHOW";
}

public enum CheckInBlock { NotConfirmed, NotToday, Ended }

public static partial class AppointmentRules
{
    public const int LeadTimeMinutes = 60;
    public const double SelfServiceHours = 12;
    public const int NameMaxLength = 100;
    public const int ReasonMaxLength = 1000;
    public const int ExceptionReasonMaxLength = 500;

    public static bool PublicLeadTimeValid(DateTimeOffset now, DateTimeOffset start) => start >= now.AddMinutes(LeadTimeMinutes);

    // Staff may book inside the lead time only when they give an exception reason.
    public static bool StaffLeadTimeValid(DateTimeOffset now, DateTimeOffset start, bool hasExceptionReason) =>
        hasExceptionReason || PublicLeadTimeValid(now, start);

    // The patient changes or cancels a booking themselves until 12 hours before it starts; later they ask the clinic.
    public static bool CanSelfService(string status, DateTimeOffset start, DateTimeOffset now) =>
        status == AppointmentStatuses.Confirmed && start >= now.AddHours(SelfServiceHours);

    // Why the patient app cannot change the booking itself ("STARTED", "NOT_CONFIRMED", "WITHIN_12H"), or null when it can.
    public static string? SelfServiceBlock(string status, DateTimeOffset start, DateTimeOffset now)
    {
        var hours = (start - now).TotalHours;
        return status is AppointmentStatuses.CheckedIn or AppointmentStatuses.InProgress || hours <= 0 ? "STARTED"
            : status != AppointmentStatuses.Confirmed ? "NOT_CONFIRMED"
            : hours < SelfServiceHours ? "WITHIN_12H" : null;
    }

    // Staff move or cancel a booking (and a patient asks them to) while it is confirmed and has not started.
    public static bool CanChange(string status, DateTimeOffset start, DateTimeOffset now) =>
        status == AppointmentStatuses.Confirmed && start > now;

    // A no-show is recorded once the start has passed without the patient being checked in.
    public static bool CanMarkNoShow(string status, DateTimeOffset start, DateTimeOffset now) =>
        status == AppointmentStatuses.Confirmed && start <= now;

    // A mistaken no-show can be reverted only on the clinic day it was recorded: from this instant on.
    public static DateTimeOffset NoShowUndoableSince(DateTimeOffset now) => ClinicTime.StartOfDay(ClinicTime.DateOf(now));

    // Why reception cannot check the patient in, or null when it can: only a confirmed booking of the current clinic
    // day whose time has not ended.
    public static CheckInBlock? CheckInBlocked(string status, DateTimeOffset start, DateTimeOffset end, DateTimeOffset now) =>
        status != AppointmentStatuses.Confirmed ? CheckInBlock.NotConfirmed
        : ClinicTime.DateOf(start) != ClinicTime.DateOf(now) ? CheckInBlock.NotToday
        : end <= now ? CheckInBlock.Ended
        : null;

    // A booking of today whose start has passed while it is still confirmed (the patient is late or missing).
    public static bool MissedToday(string status, DateTimeOffset start, DateTimeOffset now) =>
        CanMarkNoShow(status, start, now) && ClinicTime.DateOf(start) == ClinicTime.DateOf(now);

    // Who attends, what kind of booking, and through which channel. Patients book in the app and never as a walk-in;
    // a follow-up, and only a follow-up, is booked against a treatment dossier.
    public static bool BookingShapeValid(string relation, string kind, string source, bool staff, bool hasDossier) =>
        relation is AttendeeRelations.Self or AttendeeRelations.Relative
        && kind is AppointmentKinds.Standard or AppointmentKinds.WalkIn or AppointmentKinds.FollowUp
        && (!staff || AppointmentSources.Staff.Contains(source))
        && (staff || kind != AppointmentKinds.WalkIn)
        && hasDossier == (kind == AppointmentKinds.FollowUp);

    // A booking that takes over a no-show's time is a walk-in made at the counter.
    public static bool ReplacementShapeValid(string kind, string source, bool hasDossier) =>
        kind == AppointmentKinds.WalkIn && source == AppointmentSources.InPerson && !hasDossier;

    // The walk-in fits the time freed by the no-show: that time is running now, with the same dentist in the same
    // branch, and the walk-in ends within it.
    public static bool ReplacementFits(string missedStatus, int missedBranchId, int missedDentistId,
        DateTimeOffset missedStart, DateTimeOffset missedEnd, int branchId, int dentistId, DateTimeOffset start,
        int durationMinutes, DateTimeOffset now) =>
        missedStatus == AppointmentStatuses.NoShow && missedStart <= now && missedEnd > now
        && missedBranchId == branchId && missedDentistId == dentistId && start.AddMinutes(durationMinutes) <= missedEnd;

    // The booker needs a name and a phone number or an email address. Values are already trimmed (null when blank).
    public static bool BookerValid([NotNullWhen(true)] string? name, string? phone, string? email) =>
        name is { Length: <= NameMaxLength } && (phone != null || email != null)
        && (phone == null || PhoneValid(phone)) && (email == null || EmailValid(email));

    // A Vietnamese phone number: 10 digits starting with 0.
    public static bool PhoneValid(string? value) => value != null && PhonePattern().IsMatch(value);

    public static bool EmailValid(string? value) => value is { Length: <= 254 }
        && MailAddress.TryCreate(value, out var address) && address.Address.Equals(value, StringComparison.OrdinalIgnoreCase);

    public static bool AttendeeNameValid([NotNullWhen(true)] string? name) => name is { Length: <= NameMaxLength };

    // A birth date cannot be in the future.
    public static bool BirthDateValid(DateOnly? birthDate, DateOnly today) => !(birthDate > today);

    // Staff give a service or a reason; patients choose a service and cannot give an exception reason.
    public static bool ReasonsValid(bool staff, bool hasService, string? reason, string? exceptionReason) =>
        !(reason?.Length > ReasonMaxLength || exceptionReason?.Length > ExceptionReasonMaxLength
          || (staff && !hasService && reason == null)
          || (!staff && (!hasService || exceptionReason != null)));

    [GeneratedRegex(@"^0[0-9]{9}$", RegexOptions.CultureInvariant)] private static partial Regex PhonePattern();
}

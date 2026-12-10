using DCMS.Domain.Common;
using DCMS.Domain.Features.PatientLinks;

namespace DCMS.Domain.Features.Visits;

// Checking a booked patient in at the front desk (reception queue).
public static class ReceptionRules
{
    public static readonly int[] PageSizes = [20, 50, 100];
    public const int MaxPage = 100000;
    public const int KeywordMaxLength = 100;
    public const int NoteMaxLength = 1000;
    public const int ArrivalReasonMaxLength = 500;

    // Paging and filters of the reception lists; the date stays within 2000–2100.
    public static bool QueryValid(DateOnly date, int page, int pageSize, string? keyword, int? dentistId) =>
        date.Year is >= 2000 and <= 2100 && page is >= 1 and <= MaxPage && PageSizes.Contains(pageSize)
        && !(keyword?.Length > KeywordMaxLength) && dentistId is not <= 0;

    // The person on the booking is this patient: same name (ignoring case, diacritics and spacing) and, when the booking
    // gives a birth date, the same birth date.
    public static bool AttendeeMatches(string attendeeName, DateOnly? attendeeBirth, string patientName, DateOnly? patientBirth) =>
        PatientLinkRules.NormalizeName(attendeeName) == PatientLinkRules.NormalizeName(patientName)
        && (!attendeeBirth.HasValue || attendeeBirth == patientBirth);

    // An arrival time is never in the future and falls on the clinic's current day.
    public static bool ArrivalValid(DateTimeOffset arrival, DateTimeOffset now) =>
        arrival <= now && ClinicTime.DateOf(arrival) == ClinicTime.DateOf(now);

    // Whole minutes a patient has waited in the queue; 0 once the visit has started.
    public static int WaitMinutes(string visitStatus, DateTimeOffset arrivalAt, DateTimeOffset now) =>
        visitStatus == VisitStatuses.Queued ? Math.Max(0, (int)(now - arrivalAt).TotalMinutes) : 0;
}

namespace DCMS.Domain.Features.Appointments;

// AppointmentSupportRequest.Status. A request stays Pending until staff resolve or reject it, or the patient withdraws it.
public static class SupportRequestStatuses
{
    public const string Pending = "Pending";
    public const string Resolved = "Resolved";
    public const string Rejected = "Rejected";
    public const string Withdrawn = "Withdrawn";
}

// AppointmentSupportRequest.Kind.
public static class SupportRequestKinds
{
    public const string Change = "Change";
    public const string Cancel = "Cancel";
    public const string General = "General";
}

// A patient who can no longer change a booking themselves asks the clinic to do it.
public static class SupportRequestRules
{
    public const int ReasonMaxLength = 500;

    // A patient asks either to cancel or, for anything else, to change the time.
    public static string CustomerKind(string kind) =>
        kind.Equals(SupportRequestKinds.Cancel, StringComparison.OrdinalIgnoreCase) ? SupportRequestKinds.Cancel : SupportRequestKinds.Change;

    // Whether staff carry out the request on the booking before resolving it.
    public static bool ChangesBooking(string kind) => kind is SupportRequestKinds.Change or SupportRequestKinds.Cancel;

    // The booking change that carries out a Change or Cancel request.
    public static string ChangeAction(string kind) =>
        kind == SupportRequestKinds.Cancel ? AppointmentChangeActions.Cancel : AppointmentChangeActions.Reschedule;

    // The kind as the patient app names it.
    public static string PublicKind(string kind) =>
        kind == SupportRequestKinds.Change ? "RESCHEDULE" : kind == SupportRequestKinds.Cancel ? "CANCEL" : kind;

    // Staff act on a request only while it is pending and nobody has changed it since they loaded it.
    public static bool CanAct(string status, int version, int expectedVersion) =>
        status == SupportRequestStatuses.Pending && version == expectedVersion;
}

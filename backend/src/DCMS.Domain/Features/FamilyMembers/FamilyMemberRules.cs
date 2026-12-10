using System.Text.RegularExpressions;
using DCMS.Domain.Features.PatientLinks;
using DCMS.Domain.Features.Patients;

namespace DCMS.Domain.Features.FamilyMembers;

public static class FamilyRelationships
{
    public static readonly string[] All = ["Father", "Mother", "Spouse", "Child", "Sibling", "Grandparent", "Other"];
}

// A relative saved in a customer's own family list.
public static partial class FamilyMemberRules
{
    public const int FullNameMaxLength = 100;

    public static bool FullNameValid(string name) => name.Length is >= 1 and <= FullNameMaxLength;
    public static bool BirthDateValid(DateOnly? birth, DateOnly today) => !(birth > today);
    public static bool GenderValid(string gender) => PatientGenders.All.Contains(gender);
    public static bool PhoneValid(string phone) => PhonePattern().IsMatch(phone);

    [GeneratedRegex("^0[35789][0-9]{8}$")] private static partial Regex PhonePattern();
}

// FamilyRecordAccess.Status. Expired is stored when a new request replaces a lapsed grant; a Verified grant past its
// expiry is also shown as Expired.
public static class FamilyAccessStatuses
{
    public const string Pending = "Pending";
    public const string Verified = "Verified";
    public const string Rejected = "Rejected";
    public const string Revoked = "Revoked";
    public const string Withdrawn = "Withdrawn";
    public const string Expired = "Expired";
    public const string AllFilter = "All";
    public static readonly string[] Filters = [AllFilter, Pending, Verified, Rejected, Revoked, Withdrawn, Expired];

    public static bool IsOpen(string status) => status is Pending or Verified;

    // Ending an open request withdraws it; ending a grant revokes it.
    public static string Ended(string status) => status == Pending ? Withdrawn : Revoked;
}

public static class FamilySharingBases
{
    public const string PatientConsent = "PatientConsent";
    public const string LegalRepresentative = "LegalRepresentative";
    public const string DefaultFamilyBooking = "DefaultFamilyBooking";

    public static bool StaffMayRecord(string? basis) => basis is PatientConsent or LegalRepresentative;
}

// Delegated access to a relative's clinical record (separate from the patient's own account link).
public static class FamilyAccessRules
{
    public const int MaxGrantDays = 365;
    public const int DefaultGrantDays = 365;
    public const int PatientCodeMaxLength = 40;
    public const int MatchingInformationMaxLength = 1000;
    public const int VerificationNoteMaxLength = 1000;
    public const int DecisionReasonMaxLength = 500;
    public const int PublicNoteMaxLength = 500;

    // Document types a relative may read; "Other" files stay with the clinic.
    public static readonly string[] SharedDocumentTypes = ["XRay", "IntraoralPhoto", "LabResult", "Referral", "ConsentForm"];

    public static string NewCode() => "FA-" + Guid.NewGuid().ToString("N").ToUpperInvariant();

    public static string ShownStatus(string status, DateTimeOffset? expiresAt, DateTimeOffset now) =>
        status == FamilyAccessStatuses.Verified && expiresAt <= now ? FamilyAccessStatuses.Expired : status;

    public static bool ScopesValid(IReadOnlyCollection<string> scopes) =>
        scopes.Count > 0 && scopes.All(FamilyRecordScopes.All.Contains);

    public static bool ExpiryValid(DateTimeOffset expiresAt, DateTimeOffset now) =>
        expiresAt > now && expiresAt <= now.AddDays(MaxGrantDays);

    // The request still describes the relative as saved, and names the chosen patient: same name (ignoring case,
    // diacritics and spacing), same birth date when one was declared, and the same patient code when one was given.
    public static bool PatientMatches(FamilyRecordAccess request, FamilyMember member, string patientName, DateOnly? patientBirth,
        string patientCode) =>
        PatientLinkRules.NormalizeName(patientName) == PatientLinkRules.NormalizeName(request.DeclaredFullName)
        && !(request.DeclaredBirthDate.HasValue && request.DeclaredBirthDate != patientBirth)
        && (request.DeclaredPatientCode == null || request.DeclaredPatientCode.Equals(patientCode, StringComparison.OrdinalIgnoreCase))
        && member.FullName == request.DeclaredFullName && member.BirthDate == request.DeclaredBirthDate;

    // A default grant from a received family booking never overrides an explicit decision: every earlier request must
    // still be pending.
    public static bool DefaultGrantAllowed(IReadOnlyCollection<FamilyRecordAccess> history) =>
        history.All(x => x.Status == FamilyAccessStatuses.Pending);

    // A pending request is turned into the default grant only when it describes the same relative and patient.
    public static bool PendingFits(FamilyRecordAccess pending, FamilyMember member, string patientCode) =>
        pending.DeclaredFullName == member.FullName && pending.DeclaredBirthDate == member.BirthDate
        && (pending.DeclaredPatientCode == null || pending.DeclaredPatientCode.Equals(patientCode, StringComparison.OrdinalIgnoreCase));

    public static void GrantDefault(FamilyRecordAccess row, int patientId, int branchId, int decidedBy, DateTimeOffset now)
    {
        row.PatientId = patientId; row.BranchId = branchId; row.Status = FamilyAccessStatuses.Verified;
        row.Scopes = [.. FamilyRecordScopes.All]; row.ExpiresAt = now.AddDays(DefaultGrantDays);
        row.DecidedAt = now; row.DecidedBy = decidedBy; row.SharingBasis = FamilySharingBases.DefaultFamilyBooking;
    }
}

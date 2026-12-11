using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DCMS.Domain.Features.PatientLinks;

// A customer account asking to be linked to its own patient record (UC-36), and the clinic's decision.
public static partial class PatientLinkRules
{
    public const string AllFilter = "ALL";
    public const int FullNameMaxLength = 160;
    public const int PatientCodeMaxLength = 40;
    public const int MatchingInformationMaxLength = 1000;
    public const int VerificationNoteMaxLength = 1000;
    public const int DecisionReasonMaxLength = 500;
    public const int PublicNoteMaxLength = 500;
    private static readonly DateOnly EarliestBirthDate = new(1900, 1, 1);

    // Name comparison ignores case, Vietnamese diacritics and repeated whitespace [PROPOSED].
    public static string NormalizeName(string value)
    {
        var decomposed = value.Trim().Replace('đ', 'd').Replace('Đ', 'D').Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) builder.Append(char.ToUpperInvariant(c));
        return string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    public static bool BirthDateValid(DateOnly birth, DateOnly today) => birth <= today && birth >= EarliestBirthDate;
    public static bool PatientCodeValid(string code) => PatientCodePattern().IsMatch(code);
    public static bool FilterValid(string filter) => filter == AllFilter || PatientLinkStatus.All.Contains(filter);

    // What the account sees: no request yet, or only a withdrawn one, reads as not linked.
    public static string OverviewStatus(string? currentStatus) =>
        currentStatus is null or PatientLinkStatus.Withdrawn ? PatientLinkStatus.NotLinked : currentStatus;

    // A new request can be sent unless one is waiting or the account is already linked.
    public static bool CanSubmit(string overviewStatus) => overviewStatus is not (PatientLinkStatus.Pending or PatientLinkStatus.Verified);

    // The note to the customer is shown only with a refusal or revocation.
    public static bool PublicNoteShown(string status) => status is PatientLinkStatus.Rejected or PatientLinkStatus.Revoked;

    public static DateTimeOffset? DecidedAt(PatientAccountLink link) => link.Status switch
    {
        PatientLinkStatus.Revoked => link.RevokedAt,
        PatientLinkStatus.Withdrawn => link.WithdrawnAt,
        _ => link.ReviewedAt
    };

    // The declared identity matches the patient record: same name (ignoring case, diacritics and spacing), the same birth
    // date when both are known, and the same patient code when one was declared.
    public static bool IdentityMatches(PatientAccountLink link, string patientName, DateOnly? patientBirth, string patientCode) =>
        NormalizeName(patientName) == NormalizeName(link.DeclaredFullName)
        && !(link.DeclaredBirthDate != null && patientBirth != null && link.DeclaredBirthDate != patientBirth)
        && (link.DeclaredPatientCode == null || string.Equals(link.DeclaredPatientCode, patientCode, StringComparison.OrdinalIgnoreCase));

    [GeneratedRegex(@"^[A-Za-z0-9_-]{1,40}$")] private static partial Regex PatientCodePattern();
}

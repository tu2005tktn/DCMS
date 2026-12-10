using System.Text.RegularExpressions;

namespace DCMS.Domain.Features.Patients;

// Why an existing record may be the same person as the one being saved (GBR-033, UC-38 A2).
public enum DuplicateMatch { Name, Phone, BirthDate }

// A guardian entry that is incomplete: it must at least name the person and the relationship [PROPOSED].
public enum GuardianGap { Name, Relationship }

public static partial class PatientRules
{
    public static readonly int[] PageSizes = [20, 50, 100];
    public const int FullNameMaxLength = 100;
    public const int GenderMaxLength = 16;
    public const int PhoneMaxLength = 20;
    public const int AddressMaxLength = 255;
    public const int GuardianNameMaxLength = 160;
    public const int GuardianRelationshipMaxLength = 40;
    public const int NoteMaxLength = 1000;
    public const int IntakeOtherMaxLength = 1000;
    public const int PatientCodeMaxLength = 40;
    public const int ArchiveReasonMaxLength = 500;
    public const int SearchMaxLength = 100;
    public const int EarliestYear = 1900;
    // A search term with at least this many digits also looks in phone numbers.
    public const int PhoneSearchMinDigits = 3;
    public const int MinPhoneDigits = 8;
    public const int MaxDuplicates = 10;

    // Age in whole years on `today` (a birthday not yet reached this year does not count); null without a birth date.
    public static int? AgeOn(DateOnly? birthDate, DateOnly today) =>
        birthDate is { } b ? Math.Max(0, today.Year - b.Year - (today < b.AddYears(today.Year - b.Year) ? 1 : 0)) : null;

    // A birth date or profile date: not in the future and not before 1900; an empty date is accepted here.
    public static bool DateValid(DateOnly? date, DateOnly today) => !(date > today || date?.Year < EarliestYear);

    public static bool CodeValid(string code) => CodePattern().IsMatch(code);

    public static string Digits(string value) => new(value.Where(char.IsAsciiDigit).ToArray());

    // Stored as digits with an optional leading '+', so search by digits finds every written form.
    public static string? NormalizePhone(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var digits = Digits(value);
        if (digits.Length == 0) return null;
        return value.TrimStart().StartsWith('+') ? "+" + digits : digits;
    }

    // A written phone number: digits, spaces, brackets, dots or dashes with an optional leading '+', and at least 8 digits.
    public static bool PhoneValid(string trimmed) =>
        PhonePattern().IsMatch(trimmed) && Digits(NormalizePhone(trimmed)!).Length >= MinPhoneDigits;

    public static GuardianGap? GuardianGapOf(string? name, string? relationship, string? phone) =>
        name == null && (relationship != null || phone != null) ? GuardianGap.Name
        : name != null && relationship == null ? GuardianGap.Relationship
        : null;

    // The last word of a normalized name (the Vietnamese given name).
    public static string GivenName(string normalizedName) => normalizedName.Split(' ').Last();

    public static IEnumerable<DuplicateMatch> DuplicateMatches(string candidateName, string? candidatePhone, DateOnly? candidateBirth,
        string name, string? phone, DateOnly? birth)
    {
        if (candidateName == name) yield return DuplicateMatch.Name;
        if (phone != null && candidatePhone == phone) yield return DuplicateMatch.Phone;
        if (birth != null && candidateBirth == birth) yield return DuplicateMatch.BirthDate;
    }

    [GeneratedRegex("^[A-Z0-9][A-Z0-9._-]*$")] private static partial Regex CodePattern();
    [GeneratedRegex(@"^\+?[0-9 ().-]+$")] private static partial Regex PhonePattern();
}

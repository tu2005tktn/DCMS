using System.Text.RegularExpressions;
using DCMS.Domain.Common;

namespace DCMS.Domain.Features.SystemSettings;

// Shared limits of the setting catalogs (reference lists, supplies, materials, purchases, stock).
public static partial class CatalogRules
{
    public static readonly int[] PageSizes = [20, 50, 100];
    public const int CodeMaxLength = 40;
    public const int NameMaxLength = 160;
    public const int DescriptionMaxLength = 1000;
    public const int ReasonMaxLength = 500;
    public const int SearchMaxLength = 100;
    // Material, purchase and stock lists accept a longer search text.
    public const int ListSearchMaxLength = 160;
    public const int UnitMaxLength = 40;
    public const int LotNumberMaxLength = 60;
    public const int AddressMaxLength = 1000;
    public const int PhoneMaxLength = 20;
    public const int EmailMaxLength = 254;
    public const long MaxPriceVnd = 1_000_000_000_000;

    // Upper-case letters and digits, then also '.', '_' or '-'.
    public static bool CodeValid(string code) => CodePattern().IsMatch(code);

    public static bool PagingValid(int page, int pageSize) =>
        page >= 1 && PageSizes.Contains(pageSize) && page <= int.MaxValue / pageSize;

    public static bool ListQueryValid(int page, int pageSize, string? search) =>
        PagingValid(page, pageSize) && !(search?.Length > ListSearchMaxLength);

    public static bool PhoneValid(string phone) => PhoneNumbers.Valid(phone);

    [GeneratedRegex("^[A-Z0-9][A-Z0-9._-]*$")] private static partial Regex CodePattern();
}

// Branches and their chairs.
public static partial class BranchRules
{
    public const int NameMaxLength = 160;
    public const int PhoneMaxLength = 20;
    public const int EmailMaxLength = 254;
    public const int AddressMaxLength = 1000;
    public const int ReasonMaxLength = 1000;

    // Letters, digits, '_' or '-', at most 40 characters (branch and chair codes).
    public static bool CodeValid(string code) => CodePattern().IsMatch(code);
    public static bool PhoneValid(string phone) => PhonePattern().IsMatch(phone);

    [GeneratedRegex("^[A-Za-z0-9_-]{1,40}$")] private static partial Regex CodePattern();
    [GeneratedRegex(@"^\+?[0-9 .()-]{1,20}$")] private static partial Regex PhonePattern();
}

// Patient code numbering in the general settings.
public static partial class PatientCodePolicyRules
{
    public const long MaxSequence = 999_999_999_999_999;
    public const int CodeMaxLength = 40;
    public static readonly int[] IdleTimeoutChoices = [5, 10, 20, 30, 60, 90, 120];

    // Up to 12 upper-case letters, digits or '-'; empty is allowed.
    public static bool PrefixValid(string prefix) => PrefixPattern().IsMatch(prefix);

    // The code issued for a sequence number: the prefix and at least six digits.
    public static string CodeFor(string prefix, long number) => $"{prefix}{number:000000}";

    [GeneratedRegex("^[A-Z0-9-]{0,12}$")] private static partial Regex PrefixPattern();
}

// What the settings history never shows.
public static partial class SettingsAuditRules
{
    public static bool IsSecret(string field) => SecretPattern().IsMatch(field);

    [GeneratedRegex("password|token|secret|bank", RegexOptions.IgnoreCase)] private static partial Regex SecretPattern();
}

using System.Text.RegularExpressions;

namespace DCMS.Domain.Common;

// Phone numbers typed for patients and partner companies.
public static partial class PhoneNumbers
{
    public const int MinDigits = 8;

    public static string Digits(string value) => new(value.Where(char.IsAsciiDigit).ToArray());

    // Digits, spaces, brackets, dots or dashes with an optional leading '+', and at least 8 digits.
    public static bool Valid(string trimmed) => Pattern().IsMatch(trimmed) && Digits(trimmed).Length >= MinDigits;

    [GeneratedRegex(@"^\+?[0-9 ().-]+$")] private static partial Regex Pattern();
}

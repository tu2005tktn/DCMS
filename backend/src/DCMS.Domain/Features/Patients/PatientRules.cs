namespace DCMS.Domain.Features.Patients;

public static class PatientRules
{
    // Age in whole years on `today` (a birthday not yet reached this year does not count); null without a birth date.
    public static int? AgeOn(DateOnly? birthDate, DateOnly today) =>
        birthDate is { } b ? Math.Max(0, today.Year - b.Year - (today < b.AddYears(today.Year - b.Year) ? 1 : 0)) : null;
}

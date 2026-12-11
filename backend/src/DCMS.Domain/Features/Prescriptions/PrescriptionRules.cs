namespace DCMS.Domain.Features.Prescriptions;

// A prescription written from the patient profile (S23); the patient buys the medicines outside the clinic.
public static class PrescriptionRules
{
    public const int MaxItems = 30;
    public const int DiagnosisMaxLength = 1000;
    public const int AdviceMaxLength = 4000;
    public const int MaxQuantity = 10000;
    public const int InstructionsMaxLength = 1000;
    public const int UnitMaxLength = 40;
    public const int EarliestYear = 2000;
    // Prescriptions listed for one patient or one customer account.
    public const int MaxListed = 200;

    public static bool ItemCountValid(int count) => count is > 0 and <= MaxItems;

    public static bool TextsValid(string? diagnosis, string? otherDiagnosis, string? advice) =>
        !(diagnosis?.Length > DiagnosisMaxLength || otherDiagnosis?.Length > DiagnosisMaxLength || advice?.Length > AdviceMaxLength);

    // One medicine line: a chosen medicine, 1–10000 units, a unit name and optional instructions.
    public static bool ItemValid(Guid medicineId, int quantity, string? instructions, string? unit) =>
        medicineId != Guid.Empty && quantity is >= 1 and <= MaxQuantity && !(instructions?.Length > InstructionsMaxLength)
        && !string.IsNullOrWhiteSpace(unit) && unit.Trim().Length <= UnitMaxLength;

    // A prescription is dated today or earlier, never before 2000.
    public static bool PrescribedOnValid(DateOnly prescribedOn, DateOnly today) =>
        prescribedOn <= today && prescribedOn.Year >= EarliestYear;

    // The diagnosis shown to the patient and relatives: the chosen diagnosis, the free-text one, or both joined by "; ".
    public static string? ShownDiagnosis(string diagnosis, string? otherDiagnosis) =>
        string.IsNullOrWhiteSpace(otherDiagnosis) ? diagnosis
        : string.IsNullOrWhiteSpace(diagnosis) ? otherDiagnosis
        : $"{diagnosis}; {otherDiagnosis}";
}

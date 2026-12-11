namespace DCMS.Domain.Features.Treatment;

// Reusable item plans (kế hoạch mẫu) that a dossier can import. A row's limits match the treatment sheet's, except that
// the cost is a whole amount up to 999 999 999 999 VND.
public static class TreatmentTemplateRules
{
    public const int MaxRows = 100;

    // The trimmed name, or null when it is empty or longer than 160 characters.
    public static string? CleanName(string? value) => value?.Trim() is { Length: >= 1 and <= 160 } clean ? clean : null;

    // The first invalid field of a row ("estimatedMinutes", "note" or "costVnd"), or null when the row is valid.
    public static string? RowError(int? estimatedMinutes, string? note, decimal costVnd)
    {
        if (estimatedMinutes is < 1 or > 480) return "estimatedMinutes";
        if (note?.Length > 1000) return "note";
        if (costVnd < 0 || costVnd > 999999999999m || decimal.Truncate(costVnd) != costVnd) return "costVnd";
        return null;
    }
}

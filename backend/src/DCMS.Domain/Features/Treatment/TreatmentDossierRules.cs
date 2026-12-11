namespace DCMS.Domain.Features.Treatment;

public static class TreatmentDossierStates
{
    public const string Open = "Open";
    public const string Completed = "Completed";
    public const string Stopped = "Stopped";
    public const string Cancelled = "Cancelled";
    // Soft-deleted: an empty dossier created by mistake. Hidden from every list and lookup.
    public const string Deleted = "Deleted";
}

// How a dossier is closed (UC-13). Only "completed as agreed" needs no explanation.
public static class TreatmentCloseOutcomes
{
    public const string CompletedAsAgreed = "CompletedAsAgreed";
    public const string CompletedRevisedScope = "CompletedRevisedScope";
    public const string StoppedIncomplete = "StoppedIncomplete";
}

// Life cycle of a treatment dossier: Open -> Completed/Stopped (close) -> Open (reopen); an untouched Open dossier
// can be Deleted. Only an Open dossier accepts sheet work.
public static class TreatmentDossierRules
{
    public const int ReasonMaxLength = 1000;

    public static bool IsOpen(string state) => state == TreatmentDossierStates.Open;

    public static bool IsCloseOutcome(string? outcome) => outcome is TreatmentCloseOutcomes.CompletedAsAgreed
        or TreatmentCloseOutcomes.CompletedRevisedScope or TreatmentCloseOutcomes.StoppedIncomplete;

    // `reason` is already trimmed (null when blank).
    public static bool CloseReasonValid(string outcome, string? reason) =>
        reason is not { Length: > ReasonMaxLength } && (outcome == TreatmentCloseOutcomes.CompletedAsAgreed || reason != null);

    public static string StateAfterClose(string outcome) =>
        outcome == TreatmentCloseOutcomes.StoppedIncomplete ? TreatmentDossierStates.Stopped : TreatmentDossierStates.Completed;

    public static bool CanReopen(string state) => state is not (TreatmentDossierStates.Open or TreatmentDossierStates.Cancelled);

    // `reason` is already trimmed (null when blank).
    public static bool ReopenReasonValid(string? reason) => reason is { Length: > 0 and <= ReasonMaxLength };

    // Actions the treatment sheet offers to a user with these permissions while the dossier is in `state`.
    public static string[] SheetActions(string state, IReadOnlyCollection<string> permissions)
    {
        var actions = new List<string>();
        if (IsOpen(state))
        {
            if (permissions.Any(x => x is "treatment.items.create" or "treatment.items.update" or "treatment.actuals.create"
                or "treatment.actuals.update" or "treatment.dossiers.update" or "treatment.plan.manage")) actions.Add("Draft");
            if (permissions.Contains("treatment.items.update")) actions.Add("Decide");
            if (permissions.Contains("treatment.actuals.create")) actions.Add("Perform");
            if (permissions.Contains("treatment.dossiers.update")) actions.Add("Close");
        }
        else if (state != TreatmentDossierStates.Cancelled && permissions.Contains("treatment.dossiers.update")) actions.Add("Reopen");
        return actions.ToArray();
    }
}

namespace DCMS.Domain.Features.Examinations;

// InvestigationOrder.State: ordered, then a result is entered, then the dentist reviews it; it may be cancelled first.
public static class InvestigationStates
{
    public const string Ordered = "Ordered";
    public const string ResultAvailable = "ResultAvailable";
    public const string Reviewed = "Reviewed";
    public const string Cancelled = "Cancelled";

    // Nothing is waited for any more.
    public static bool IsSettled(string state) => state is Reviewed or Cancelled;
    public static bool CanCancel(string state) => state is Ordered or ResultAvailable;
}

// InvestigationOrder.Kind (chỉ định cận lâm sàng).
public static class InvestigationKinds
{
    public static readonly string[] All = ["XRay", "Imaging", "Lab", "Pathology", "Other"];
}

public static class InvestigationRules
{
    public const int NameMaxLength = 160;
    public const int RegionMaxLength = 200;
    public const int ReasonMaxLength = 1000;
    public const int ResultMaxLength = 4000;
    public const int MaxPerVisit = 100;

    public static bool OrderValid(string kind, string? name, string? region, string? reason) =>
        InvestigationKinds.All.Contains(kind) && !string.IsNullOrWhiteSpace(name) && name.Length <= NameMaxLength
        && !(region?.Length > RegionMaxLength) && ReasonValid(reason);

    // The reason of an order, of a cancellation, or of an order added after the examination was confirmed.
    public static bool ReasonValid(string? reason) => !string.IsNullOrWhiteSpace(reason) && reason.Length <= ReasonMaxLength;

    // An order needed for the diagnosis holds up confirming the examination and the hand-off until it is settled.
    public static bool BlocksDiagnosis(bool requiredForDiagnosis, string state) =>
        requiredForDiagnosis && !InvestigationStates.IsSettled(state);

    // What the viewer may do with an order while the visit is open. Assistants (and the visit's own dentist) attach
    // files and enter the result; only the visit's dentist reviews or cancels it.
    public static string[] Actions(string state, bool visitOpen, bool ownVisit, bool mayEnterResult, IReadOnlyCollection<string> grants)
    {
        var actions = new List<string>();
        if (!visitOpen) return [];
        if (state == InvestigationStates.Ordered && mayEnterResult)
        {
            if (grants.Contains("documents.upload")) actions.Add("upload");
            if (grants.Contains("investigations.results.receive"))
            {
                actions.Add("result");
                // The visit's own dentist may enter the result and confirm reading it in one step.
                if (ownVisit && grants.Contains("examinations.manage")) actions.Add("result-review");
            }
        }
        if (ownVisit && state == InvestigationStates.ResultAvailable && grants.Contains("examinations.manage")) actions.Add("review");
        if (ownVisit && InvestigationStates.CanCancel(state) && grants.Contains("examinations.manage")) actions.Add("cancel");
        return actions.ToArray();
    }
}

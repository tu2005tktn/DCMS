using DCMS.Domain.Features.Visits;

namespace DCMS.Domain.Features.Examinations;

// ExaminationContent.Disposition: what happens after the examination.
public static class ExaminationDispositions
{
    public const string ConsultationOnly = "ConsultationOnly";
    public const string FollowUp = "FollowUp";
    public const string Referral = "Referral";
    public const string DeferredDecision = "DeferredDecision";
    public const string ProceedToTreatment = "ProceedToTreatment";
    public static readonly string[] All = [ConsultationOnly, FollowUp, Referral, DeferredDecision, ProceedToTreatment];
}

// MedicalFact.State of the medical history, allergies and medications.
public static class MedicalFactStates
{
    public const string Unknown = "Unknown";
    public const string None = "None";
    public const string Present = "Present";
    public static readonly string[] All = [Unknown, None, Present];
}

public static class MedicalFactSeverities
{
    public static readonly string[] All = ["Mild", "Moderate", "Severe"];
}

// The dentist's examination form of a visit (phiếu khám).
public static class ExaminationRules
{
    public const int MaxDiagnoses = 30;
    public const int DiagnosisTextMaxLength = 4000;
    public const int MaxFindings = 100;
    public const int AmendmentReasonMaxLength = 1000;

    // The diagnosis that alone may stand without a finding.
    public const string NoAbnormality = "Chưa phát hiện bất thường";

    // A diagnosis list: at most 30 non-blank entries of up to 4000 characters, no two equal ignoring case and
    // surrounding spaces, and at most 4000 characters once joined with "; ".
    public static bool DiagnosisListValid(IReadOnlyList<string>? values) =>
        values == null
        || !(values.Count > MaxDiagnoses || values.Any(value => string.IsNullOrWhiteSpace(value) || value.Length > DiagnosisTextMaxLength)
             || values.Select(value => value.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != values.Count
             || string.Join("; ", values.Select(value => value.Trim())).Length > DiagnosisTextMaxLength);

    // A medical fact (history, allergies, medications) as entered: a known state, short items and a known severity.
    public static bool FactValid(string? state, string? detail, IReadOnlyCollection<string>? items, string? severity) =>
        !(detail?.Length > 4000
          || (!string.IsNullOrEmpty(state) && !MedicalFactStates.All.Contains(state))
          || (items != null && (items.Count > 50 || items.Any(x => string.IsNullOrWhiteSpace(x) || x.Length > 200)))
          || (severity != null && !MedicalFactSeverities.All.Contains(severity)));

    public static bool AmendmentReasonValid(string? reason) =>
        !string.IsNullOrWhiteSpace(reason) && reason.Length <= AmendmentReasonMaxLength;

    // What the responsible dentist may do with the examination at this visit status. A completed visit is handed
    // to treatment only when the disposition says so.
    public static string[] Actions(string visitStatus, bool hasExamination, string? disposition) =>
        visitStatus == VisitStatuses.Queued ? ["start"]
        : visitStatus == VisitStatuses.InProgress ? ["save", "confirm"]
        : hasExamination && visitStatus == VisitStatuses.ExaminationConfirmed ? ["amend", "complete"]
        : hasExamination && visitStatus == VisitStatuses.Completed
            ? disposition == ExaminationDispositions.ProceedToTreatment ? ["handoff", "amend"] : ["amend"]
        : [];

    // A confirmed examination is handed to treatment from a confirmed visit, or after the visit when it ended with
    // "proceed to treatment".
    public static bool HandoffAllowed(string visitStatus, string? disposition) =>
        visitStatus == VisitStatuses.ExaminationConfirmed
        || visitStatus == VisitStatuses.Completed && disposition == ExaminationDispositions.ProceedToTreatment;
}

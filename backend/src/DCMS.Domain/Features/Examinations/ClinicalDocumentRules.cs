using System.Text;
using DCMS.Domain.Features.Visits;

namespace DCMS.Domain.Features.Examinations;

// ClinicalDocument.FileState: a new file waits for the safety scan, then becomes Ready or Rejected.
public static class ClinicalFileStates
{
    public const string PendingScan = "PendingScan";
    public const string Ready = "Ready";
    public const string Rejected = "Rejected";

    public static bool IsScanResult(string state) => state is Ready or Rejected;
}

public static class ClinicalDocumentTypes
{
    public const string XRay = "XRay";
    public static readonly string[] All = [XRay, "IntraoralPhoto", "LabResult", "ConsentForm", "Referral", "Other"];
}

public static class ClinicalDocumentSources
{
    public static readonly string[] All = ["Clinic", "External"];
}

public enum ClinicalFileProblem { EmptyTooLargeOrBadName, TypeMismatch }

// Images and documents attached to a visit or a treatment dossier.
public static class ClinicalDocumentRules
{
    public const int MaxFilesPerUpload = 10;
    public const long MaxBytes = 20 * 1024 * 1024;
    public static readonly string[] ContentTypes = ["image/jpeg", "image/png", "application/pdf"];
    public const int DescriptionMaxLength = 1000;
    public const int DeleteReasonMaxLength = 500;
    public const int FileNameMaxLength = 255;
    // AI caries analyses kept per X-ray (docs/specs/AI-CARIES-DETECTION.vi.md §5).
    public const int MaxAiAnalyses = 20;

    // A visit takes new documents until it is completed or cancelled (a dossier always does).
    public static bool VisitAcceptsUpload(string visitStatus) =>
        visitStatus is VisitStatuses.Queued or VisitStatuses.InProgress or VisitStatuses.ExaminationConfirmed;

    public static bool IsImage(string contentType) => contentType is "image/jpeg" or "image/png";

    // Only an X-ray image is sent to the AI caries detection.
    public static bool AiAnalyzable(string documentType, string contentType) =>
        documentType == ClinicalDocumentTypes.XRay && IsImage(contentType);

    // Why a file is refused, or null when it is accepted: it must not be empty or above 20 MB, its name must be a
    // plain file name, and its MIME type, extension and content signature must agree (JPEG, PNG or PDF).
    public static ClinicalFileProblem? FileProblem(string fileName, string contentType, byte[] b)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (b.LongLength == 0 || b.LongLength > MaxBytes || fileName.Length > FileNameMaxLength || fileName.Any(char.IsControl)
            || fileName.Contains('/') || fileName.Contains('\\')) return ClinicalFileProblem.EmptyTooLargeOrBadName;
        var valid = contentType switch {
            "image/jpeg" => ext is ".jpg" or ".jpeg" && b.Length >= 4 && b[0] == 0xff && b[1] == 0xd8 && b[2] == 0xff && b[^2] == 0xff && b[^1] == 0xd9,
            "image/png" => ext == ".png" && b.Length >= 24 && b.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) && b.AsSpan(12, 4).SequenceEqual("IHDR"u8),
            "application/pdf" => ext == ".pdf" && b.Length >= 12 && b.AsSpan(0, 5).SequenceEqual("%PDF-"u8) && Encoding.ASCII.GetString(b.AsSpan(Math.Max(0, b.Length - 1024))).Contains("%%EOF"),
            _ => false };
        return valid ? null : ClinicalFileProblem.TypeMismatch;
    }

    public static bool DeleteReasonValid(string? reason) => reason is { Length: > 0 and <= DeleteReasonMaxLength };
}

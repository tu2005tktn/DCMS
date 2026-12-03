using DCMS.Application.Common;
using DCMS.Application.Features.SystemSettings;

namespace DCMS.Application.Features.Patients;

// S05/S06 (UC-08, UC-09, UC-38). Contract: docs/implementation/UC08-09-38-S05-S06.md.
public sealed record PatientListItem(int Id, string PatientCode, string FullName, DateOnly? BirthDate, string? Gender,
    string? Phone, bool IsArchived, DateTimeOffset? LastVisitAt, DateTimeOffset UpdatedAt);
public sealed record PatientPage(IReadOnlyList<PatientListItem> Items, int Total, int Page, int PageSize);

public sealed record PatientDelegatedLinkInfo(string AccountUserName, string AccountFullName, string Relationship,
    DateTimeOffset? VerifiedAt, DateTimeOffset? ExpiresAt);
public sealed record PatientLinkInfo(string? VerifiedAccountUserName, DateTimeOffset? VerifiedAt,
    IReadOnlyList<PatientDelegatedLinkInfo>? DelegatedLinks = null);
// S58 catalog value as attached to the record; Active=false keeps showing a value that was deactivated after it was chosen.
public sealed record PatientReference(Guid Id, string Name, bool Active);
public sealed record PatientDetail(int Id, string PatientCode, string FullName, DateOnly? BirthDate, string? Gender,
    string? Phone, string? Address, string? GuardianName, string? GuardianRelationship, string? GuardianPhone, string? Note,
    bool IsArchived, DateTimeOffset? ArchivedAt, string? ArchiveReason, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    int Version, PatientLinkInfo Link, DateOnly? ProfileDate = null, PatientReference? Source = null, PatientReference? CustomerGroup = null,
    PatientReference? Occupation = null, IReadOnlyList<PatientReference>? IntakeHistory = null, string? IntakeHistoryOther = null,
    DateTimeOffset? IntakeRecordedAt = null, string? IntakeRecordedByName = null);

public sealed record CreatePatientRequest(string? PatientCode, string? FullName, DateOnly? BirthDate, string? Gender,
    string? Phone, string? Address, string? GuardianName, string? GuardianRelationship, string? GuardianPhone, string? Note,
    bool DuplicatesReviewed, int? PolicyVersion = null, DateOnly? ProfileDate = null, Guid? SourceId = null, Guid? CustomerGroupId = null,
    Guid? OccupationId = null, IReadOnlyList<Guid>? IntakeHistoryIds = null, string? IntakeHistoryOther = null, Guid? RequestKey = null);
public sealed record UpdatePatientRequest(int Version, string? FullName, DateOnly? BirthDate, string? Gender, string? Phone,
    string? Address, string? GuardianName, string? GuardianRelationship, string? GuardianPhone, string? Note,
    bool DuplicatesReviewed, int? PolicyVersion = null, DateOnly? ProfileDate = null, Guid? SourceId = null, Guid? CustomerGroupId = null,
    Guid? OccupationId = null, IReadOnlyList<Guid>? IntakeHistoryIds = null, string? IntakeHistoryOther = null);
public sealed record ArchivePatientRequest(int Version, string? Reason);
public sealed record PatientChange(PatientDetail Patient, SystemMessage Notification);

public sealed record DuplicateCheckRequest(string? FullName, DateOnly? BirthDate, string? Phone, int? ExcludeId);
public sealed record DuplicateCandidate(PatientListItem Patient, IReadOnlyList<string> Reasons);

public sealed record PatientFieldChange(string Field, string? Before, string? After);
public sealed record PatientAuditEntry(long Id, string Action, string ActorName, string? Reason,
    IReadOnlyList<PatientFieldChange> Changes, DateTimeOffset OccurredAt);

// Patient app "Hồ sơ của tôi" [PROPOSED]: own record through a VERIFIED self link; no internal administrative note.
public sealed record OwnPatientRecord(string PatientCode, string FullName, DateOnly? BirthDate, string? Gender, string? Phone,
    string? Address, string? GuardianName, string? GuardianRelationship, string? GuardianPhone, bool IsArchived,
    DateTimeOffset LinkedAt, DateTimeOffset UpdatedAt, int Version);
public sealed record UpdateOwnPatientRequest(int Version, string? FullName, DateOnly? BirthDate, string? Gender, string? Phone,
    string? Address, string? GuardianName, string? GuardianRelationship, string? GuardianPhone);
public sealed record OwnPatientChange(OwnPatientRecord Record, SystemMessage Notification);

public interface IPatientService
{
    Task<OwnPatientRecord> OwnAsync(int accountId, CancellationToken ct);
    Task<OwnPatientChange> UpdateOwnAsync(int accountId, UpdateOwnPatientRequest request, CancellationToken ct);
    Task<PatientPage> SearchAsync(int actorId, string? keyword, DateOnly? birthDate, bool includeArchived, int page, int pageSize, int? branchId, CancellationToken ct);
    Task<IReadOnlyList<DuplicateCandidate>> DuplicatesAsync(DuplicateCheckRequest request, CancellationToken ct);
    Task<PatientDetail> GetAsync(int actorId, int id, CancellationToken ct);
    Task<PatientChange> CreateAsync(int actorId, CreatePatientRequest request, CancellationToken ct);
    Task<PatientChange> UpdateAsync(int actorId, int id, UpdatePatientRequest request, CancellationToken ct);
    Task<PatientChange> ArchiveAsync(int actorId, int id, ArchivePatientRequest request, bool archive, CancellationToken ct);
    Task<IReadOnlyList<PatientAuditEntry>> AuditAsync(int actorId, int id, CancellationToken ct);
    Task<PatientFormPolicy> FormPolicyAsync(CancellationToken ct);
}

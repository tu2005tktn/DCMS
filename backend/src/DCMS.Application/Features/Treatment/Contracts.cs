using DCMS.Application.Common;
using System.Text.Json;

namespace DCMS.Application.Features.Treatment;

// DentistId: only for a non-dentist in an access group, who creates the dossier for a dentist of the branch (default: the source visit's dentist).
public sealed record QuickDossierRequest(int BranchId, Guid RequestKey, Guid? SourceVisitId = null, int? ExpectedSourceVisitVersion = null, int? DentistId = null);
public sealed record DossierCreateBranch(int Id, string Name);
public sealed record DossierCreateDentist(int Id, string Name, int BranchId);
// Dentists is filled only for a non-dentist in an access group, who must pick the dossier's dentist.
public sealed record DossierCreateContext(int DentistId, IReadOnlyList<DossierCreateBranch> Branches, IReadOnlyList<DossierCreateDentist>? Dentists = null);

public sealed record CreateDossierRequest(int BranchId, int DentistId, string? Diagnosis, string? Note,
    DateOnly? StartedOn, Guid RequestKey, Guid? SourceVisitId = null, int? ExpectedSourceVisitVersion = null);
// Phiếu đồng ý điều trị: read-only data to print the consent form of a dossier's agreed plan.
// Spec: docs/specs/TREATMENT-CONSENT-FORM.vi.md.
public sealed record TreatmentConsentFormItem(int Order, string ServiceName, string? Region, string Unit, decimal Quantity,
    long UnitPriceVnd, long DiscountVnd, long NetVnd, DateOnly? EstimatedStart);
public sealed record TreatmentConsentForm(Guid DossierId, string DossierCode, string DossierState, DateOnly StartedOn,
    string Diagnosis, int PlanVersion, string BranchName, string? BranchAddress, string? BranchPhone,
    string PatientCode, string PatientName, DateOnly? BirthDate, string? Gender, string? PatientPhone, string? PatientAddress,
    string? GuardianName, string? GuardianRelationship, string? GuardianPhone,
    IReadOnlyList<string> MedicalHistory, string? MedicalHistoryOther, string? DentistName,
    IReadOnlyList<TreatmentConsentFormItem> Items, long GrossVnd, long DiscountVnd, long NetVnd, string NetInWords,
    long AdvanceReceivedVnd);
public sealed record TreatmentDiscountDto(string Type, decimal Value, string Reason, long AmountVnd);
public sealed record CloseDossierRequest(int ExpectedVersion, string Outcome, string? Reason, Guid RequestKey);
public sealed record ReopenDossierRequest(int ExpectedVersion, string? Reason, Guid RequestKey);
public sealed record DeleteDossierRequest(int ExpectedVersion, Guid RequestKey);
public sealed record UpdateDossierNoteRequest(int ExpectedVersion, string? Note, Guid RequestKey);
public sealed record SaveSheetDraftRequest(string Kind, Guid? VisitId, JsonElement Row,
    int ExpectedVersion, Guid RequestKey);
public sealed record SheetDraftDto(Guid Id, string Kind, Guid? VisitId, JsonElement Row,
    int Version, DateTimeOffset UpdatedAt);
public sealed record PlanPricePreviewItem(Guid ItemId, long GrossVnd, long ApprovedDiscountVnd, long NetVnd);
public sealed record PlanPricePreviewDto(Guid DossierId, int DossierVersion, int PlanVersion,
    IReadOnlyList<PlanPricePreviewItem> Items, long GrossVnd, long ApprovedDiscountVnd, long NetBeforeTaxVnd);
public sealed record TreatmentFinancialSummary(bool Available, long PlannedVnd, long? PostedChargeVnd,
    long? ReceivedVnd, long? AllocatedVnd, long? OutstandingVnd, string? SourceVersion,
    long? GrossVnd = null, long? DiscountVnd = null, long? TaxVnd = null,
    long? UnusedAdvanceVnd = null, DateTimeOffset? AsOf = null, int PendingFeeCount = 0,
    IReadOnlyList<TreatmentChargeAllocation>? Lines = null);
public sealed record TreatmentChargeAllocation(Guid ActivityId, Guid ChargeId, long NetVnd,
    long ConfirmedAllocatedVnd, long OutstandingVnd, bool IncludedCoverage);
public interface ITreatmentFinancialSummaryPort
{
    Task<TreatmentFinancialSummary?> ReadAsync(int patientId, int branchId, Guid dossierId,
        CancellationToken ct);
}

public sealed record TreatmentItemDto(Guid Id, int ServiceId, string ServiceName,
    string? Region, string Unit, decimal Quantity, int PlannedOrder, int? EstimatedMinutes,
    DateOnly? EstimatedStart, long AgreedUnitPriceVnd, TreatmentDiscountDto? Discount = null,
    string? Note = null, int? ResponsibleDentistId = null, int? AssistantId = null,
    bool DisplayCompleted = false);
public sealed record TreatmentEventDto(Guid Id, string Kind, int DossierVersion, int ActorId,
    DateTimeOffset OccurredAt, string PayloadJson, string? ActorName = null);
public sealed record TreatmentDossierDto(Guid Id, string Code, int PatientId, int BranchId, int DentistId,
    DateOnly StartedOn, string Diagnosis, string? Note, string State, int Version, int PlanVersion,
    IReadOnlyList<TreatmentItemDto> Items, IReadOnlyList<TreatmentEventDto> Timeline, bool FinancialSummaryAvailable,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    TreatmentFinancialSummary? FinancialSummary = null, Guid? SourceExaminationVisitId = null);
public sealed record DossierListItem(Guid Id, string Code, int PatientId, int BranchId, int DentistId,
    string Diagnosis, string State, int Version, DateTimeOffset UpdatedAt);
public sealed record DossierPage(IReadOnlyList<DossierListItem> Items, int Total, int Page, int PageSize);
public sealed record TreatmentChange(TreatmentDossierDto Dossier, SystemMessage Notification);
public sealed record PerformedTreatmentItem(Guid Id, DateTimeOffset PerformedAt, string ServiceName,
    string? Region, decimal Quantity, string Unit, string? Outcome);
public sealed record OwnTreatmentPaymentItem(Guid Id, DateOnly PaidOn, string Method, long TotalVnd, string Source);
public sealed record OwnTreatmentSummaryItem(Guid DossierId, string Code, string State, DateOnly StartedOn,
    string Diagnosis, int PlanVersion, IReadOnlyList<TreatmentItemDto> AgreedItems,
    IReadOnlyList<PerformedTreatmentItem> PerformedItems, IReadOnlyList<OwnTreatmentPaymentItem> Payments,
    long AdvanceBalanceVnd);

public interface ITreatmentDossierService
{
    Task<DossierCreateContext> CreateContextAsync(int actorId, int patientId, CancellationToken ct);
    Task<TreatmentChange> QuickCreateAsync(int actorId, int patientId, QuickDossierRequest request, CancellationToken ct);
    Task<ConfirmSheetActualResult> EditSheetActivityAsync(int actorId, Guid dossierId, Guid activityId, EditSheetActivityRequest request, CancellationToken ct);
    Task<ConfirmSheetActualResult> DeleteSheetActivityAsync(int actorId, Guid dossierId, Guid activityId, SheetActivityActionRequest request, CancellationToken ct);
    Task<TreatmentChange> EditSheetItemAsync(int actorId, Guid dossierId, Guid itemId, EditSheetItemRequest request, CancellationToken ct);
    Task<TreatmentChange> MarkSheetItemAsync(int actorId, Guid dossierId, Guid itemId, MarkSheetItemRequest request, CancellationToken ct);
    Task<TreatmentChange> DeleteSheetItemAsync(int actorId, Guid dossierId, Guid itemId, SheetItemActionRequest request, CancellationToken ct);
    Task<ConfirmSheetActualResult> PerformSheetItemAsync(int actorId, Guid dossierId, Guid itemId, PerformSheetItemRequest request, CancellationToken ct);
    Task<TreatmentSheetContext> SheetContextAsync(int actorId, Guid dossierId, CancellationToken ct);
    Task<IReadOnlyList<SheetActivityMaterial>> ActivityMaterialsAsync(int actorId, Guid dossierId, Guid activityId, CancellationToken ct);
    Task<NextVisitCandidates> NextVisitCandidatesAsync(int actorId, int patientId, CancellationToken ct);
    Task<PlannedDatePreview> PlannedDatePreviewAsync(int actorId, Guid dossierId, Guid itemId, DateOnly plannedOn, CancellationToken ct);
    Task<TreatmentChange> ApplyPlannedDatesAsync(int actorId, Guid dossierId, ApplyPlannedDatesRequest request, CancellationToken ct);
    Task<IReadOnlyList<LabOrderSummary>> LabOrdersAsync(int actorId, Guid dossierId, CancellationToken ct);
    Task<LabOrderContext> LabOrderContextAsync(int actorId, Guid dossierId, Guid activityId, CancellationToken ct);
    Task<LabOrderDto> SaveLabOrderAsync(int actorId, Guid dossierId, Guid activityId, SaveLabOrderRequest request, CancellationToken ct);
    Task DeleteLabOrderAsync(int actorId, Guid dossierId, Guid activityId, CancellationToken ct);
    Task<LabWorkPage> LabWorkAsync(int actorId, string? status, int? branchId, Guid? labProviderId, int? dentistId, DateOnly? from, DateOnly? to, string? q, int page, int pageSize, CancellationToken ct);
    Task<LabWorkItem> ChangeLabStatusAsync(int actorId, Guid id, ChangeLabStatusRequest request, CancellationToken ct);
    Task<TreatmentActivityPage> ActivitiesAsync(int actorId, Guid dossierId, Guid? visitId, DateOnly? from, DateOnly? to, int page, int pageSize, CancellationToken ct);
    Task<TreatmentChange> ConfirmSheetPlanAsync(int actorId, Guid dossierId, Guid rowId, ConfirmSheetPlanRequest request, CancellationToken ct);
    Task<ImportItemPlanResult> ImportItemPlanAsync(int actorId, Guid dossierId, ImportItemPlanRequest request, CancellationToken ct);
    Task<ConfirmSheetActualResult> ConfirmSheetActualAsync(int actorId, Guid dossierId, Guid rowId, ConfirmSheetActualRequest request, CancellationToken ct);
    Task<DossierPage> ListAsync(int actorId, int patientId, int? branchId, int page, int pageSize, CancellationToken ct);
    Task<TreatmentDossierDto> GetAsync(int actorId, Guid dossierId, CancellationToken ct);
    Task<TreatmentConsentForm> ConsentFormAsync(int actorId, Guid dossierId, CancellationToken ct);
    Task<TreatmentChange> CreateAsync(int actorId, int patientId, CreateDossierRequest request, CancellationToken ct);
    Task<TreatmentChange> CloseAsync(int actorId, Guid dossierId, CloseDossierRequest request, CancellationToken ct);
    Task<TreatmentChange> ReopenAsync(int actorId, Guid dossierId, ReopenDossierRequest request, CancellationToken ct);
    Task<TreatmentChange> DeleteAsync(int actorId, Guid dossierId, DeleteDossierRequest request, CancellationToken ct);
    Task<TreatmentChange> UpdateNoteAsync(int actorId, Guid dossierId,
        UpdateDossierNoteRequest request, CancellationToken ct);
    Task<IReadOnlyList<SheetDraftDto>> SheetDraftsAsync(int actorId, Guid dossierId, CancellationToken ct);
    Task<SheetDraftDto> SaveSheetDraftAsync(int actorId, Guid dossierId, Guid rowId,
        SaveSheetDraftRequest request, CancellationToken ct);
    Task DeleteSheetDraftAsync(int actorId, Guid dossierId, Guid rowId, int expectedVersion, CancellationToken ct);
    Task<IReadOnlyList<OwnTreatmentSummaryItem>> OwnSummaryAsync(int accountId, CancellationToken ct);
}

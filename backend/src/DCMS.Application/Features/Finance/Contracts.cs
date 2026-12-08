using System.Text.Json;
using DCMS.Application.Features.Authentication;

namespace DCMS.Application.Features.Finance;

// Finance Statistics contracts
public sealed class FinanceStatisticsResult
{
    public long ServiceAmountVnd { get; set; }
    public long ActualReceivedVnd { get; set; }
    public long AdvanceReceivedVnd { get; set; }
    public long RemainingReceivableVnd { get; set; }
    public long MaterialPurchaseVnd { get; set; }
    public long ProfitVnd { get; set; }
    public int TreatmentSessionCount { get; set; }
    public List<FinanceOutstandingDossier> OutstandingDossiers { get; set; } = [];
    public List<FinanceServiceDossier> ServiceDossiers { get; set; } = [];
    public List<FinancePaymentEntry> ActualPayments { get; set; } = [];
    public List<FinancePaymentEntry> AdvanceEntries { get; set; } = [];
    public List<FinanceMaterialPurchaseEntry> MaterialPurchases { get; set; } = [];
    public List<FinanceProfitEntry> ProfitEntries { get; set; } = [];
}

public sealed record FinanceOutstandingDossier(Guid DossierId, string DossierCode, int PatientId,
    string PatientName, string PatientCode, DateOnly StartedOn, long TotalVnd, long PaidVnd, long DueVnd,
    int Version, bool CanForfeitDeposit);

public sealed record FinanceServiceDossier(Guid DossierId, string DossierCode, int PatientId,
    string PatientName, string PatientCode, DateOnly StartedOn, long TotalVnd, long PaidVnd, long DueVnd,
    string State);

public sealed record FinancePaymentEntry(string Id, Guid? DossierId, string DossierCode, int PatientId,
    string PatientName, string PatientCode, DateTimeOffset PaidAt, string Method, string Note,
    long AmountVnd, bool CanOpenDossier);

public sealed record FinanceMaterialPurchaseEntry(Guid Id, DateOnly EnteredOn, string MaterialName,
    string CategoryName, string? SupplierName, decimal Quantity, string Unit, long UnitPriceVnd,
    long TotalVnd, long PaidVnd);

public sealed record FinanceProfitEntry(string Id, Guid? DossierId, string DossierCode, int PatientId,
    string PatientName, string PatientCode, DateOnly Date, long RevenueVnd, long CostVnd,
    long ProfitVnd, bool CanOpenDossier);

// Treatment Payment contracts
public sealed record TreatmentPaymentLine(Guid ActivityId, DateTimeOffset PerformedAt, string ServiceName,
    long PriceVnd, long PaidVnd, long DueVnd);

public sealed record TreatmentLabFee(Guid LabOrderId, Guid ActivityId, string WorkName,
    long TotalFeeVnd, long PaidVnd, long DueVnd, long ProviderPaidVnd,
    long Minimum30PercentVnd, long PriorityRemainingVnd, DateTimeOffset PerformedAt);

public sealed record TreatmentLabAllocation(Guid LabOrderId, long AmountVnd);

public sealed record TreatmentPaymentContext(Guid DossierId, int PatientId, int BranchId,
    IReadOnlyList<TreatmentPaymentLine> Lines, long AdvanceReceivedVnd, IReadOnlyList<TreatmentLabFee> LabFees,
    long TotalCostVnd, long LabReceivedVnd, long EstimatedTotalVnd = 0, long MaxAdvanceVnd = 0);

public sealed record TreatmentPaymentInput(Guid ActivityId, long AmountVnd);

public sealed record RecordTreatmentCashPayment(Guid RequestKey, DateOnly PaidOn,
    IReadOnlyList<TreatmentPaymentInput> Lines, IReadOnlyList<TreatmentLabAllocation>? LabLines);

public sealed record ApplyTreatmentAdvance(Guid RequestKey, IReadOnlyList<TreatmentPaymentInput> Lines,
    IReadOnlyList<TreatmentLabAllocation>? LabLines);

public sealed record ForfeitNoShowDeposit(Guid RequestKey, int ExpectedVersion, string Reason);

public sealed record CancelTreatmentDossier(Guid RequestKey, int ExpectedVersion, string? Reason = null);

public sealed record ForfeitDepositResult(long ForfeitedVnd);

public sealed record CancelDossierResult(string Status);

// Internal receipt (phiếu thu nội bộ, compact household-business layout). Not a tax invoice.
// Only TreatmentPayment and AdvanceReceived rows carry a receipt number; see docs/specs/INTERNAL-RECEIPT-PRINT.vi.md.
public sealed record PaymentReceiptSummary(Guid PaymentId, long ReceiptNo, string ReceiptCode, string Kind,
    string Method, long AmountVnd, DateOnly PaidOn, DateTimeOffset RecordedAt, string? CollectorName);

public sealed record PaymentReceiptLine(string Description, long AmountVnd);

public sealed record PaymentReceipt(Guid PaymentId, long ReceiptNo, string ReceiptCode,
    string Kind, string Method, long AmountVnd, string AmountInWords, DateOnly PaidOn, DateTimeOffset RecordedAt,
    string BranchName, string? BranchAddress, string? BranchPhone,
    string PatientCode, string PatientName, string? PatientAddress, string? PatientPhone,
    string DossierCode, string? DentistName, string? CollectorName, string Reason, string? Note,
    IReadOnlyList<PaymentReceiptLine> Lines,
    long? DossierTotalVnd, long PaidBeforeVnd, long SettledByThisVnd, long? RemainingVnd, long? PatientOutstandingVnd,
    DCMS.Application.Features.SystemSettings.ReceiptPrintSettings Print);

public interface IPaymentReceiptService
{
    Task<IReadOnlyList<PaymentReceiptSummary>?> ListAsync(CurrentUser? user, Guid dossierId, CancellationToken ct);
    Task<PaymentReceipt?> GetAsync(CurrentUser? user, Guid dossierId, Guid paymentId, CancellationToken ct);
}

// PayOS contracts
public sealed record CreateTreatmentPayOsOrder(Guid RequestKey, IReadOnlyList<TreatmentPaymentInput>? Lines,
    long? AmountVnd, IReadOnlyList<TreatmentLabAllocation>? LabLines);

public sealed record TreatmentPayOsOrder(Guid Id, string Purpose, int ActorId, long OrderCode, long AmountVnd,
    string PaymentLinkId, string QrCode, string BankBin, string AccountNumber, string AccountName,
    DateTimeOffset ExpiresAt, IReadOnlyList<TreatmentPaymentInput> Lines,
    IReadOnlyList<TreatmentLabAllocation> LabLines);

public sealed record TreatmentPayOsOrderState(TreatmentPayOsOrder Order, string Status, TreatmentPaymentContext? Context);

public sealed record TreatmentPayOsLink(long OrderCode, string PaymentLinkId, string QrCode,
    string BankBin, string AccountNumber, string AccountName);

public sealed record TreatmentPayOsStatus(long OrderCode, string PaymentLinkId, long Amount,
    long AmountPaid, string Status);

public sealed record PayOsWebhookOutcome(bool Valid, TreatmentPayOsOrderState? Order);

// Service & Gateway interfaces (Clean Architecture — matching Appointments / Treatment)
public interface IFinanceStatisticsService
{
    Task<FinanceStatisticsResult> GetAsync(CurrentUser? user, DateOnly? from, DateOnly? to, int? branchId, CancellationToken ct);
}

public interface ITreatmentPaymentService
{
    Task<TreatmentPaymentContext?> GetContextAsync(CurrentUser? user, Guid dossierId, CancellationToken ct);
    Task<TreatmentPaymentContext?> RecordCashPaymentAsync(CurrentUser? user, Guid dossierId, RecordTreatmentCashPayment request, CancellationToken ct);
    Task<TreatmentPaymentContext?> ApplyAdvanceAsync(CurrentUser? user, Guid dossierId, ApplyTreatmentAdvance request, CancellationToken ct);
    Task<ForfeitDepositResult?> ForfeitNoShowDepositAsync(CurrentUser? user, Guid dossierId, ForfeitNoShowDeposit request, CancellationToken ct);
    Task<CancelDossierResult?> CancelDossierAsync(CurrentUser? user, Guid dossierId, CancelTreatmentDossier request, CancellationToken ct);
}

public interface ITreatmentPayOsService
{
    Task<TreatmentPaymentContext?> RecordAdvanceCashAsync(CurrentUser? user, Guid dossierId, CreateTreatmentPayOsOrder request, CancellationToken ct);
    Task<TreatmentPayOsOrderState?> CreateOrderAsync(CurrentUser? user, Guid dossierId, CreateTreatmentPayOsOrder request, string purpose, CancellationToken ct);
    Task<TreatmentPayOsOrderState?> GetActiveOrderAsync(CurrentUser? user, Guid dossierId, string purpose, CancellationToken ct);
    Task<TreatmentPayOsOrderState?> RefreshOrderAsync(CurrentUser? user, Guid dossierId, Guid orderId, string purpose, CancellationToken ct);
    Task<TreatmentPayOsOrderState?> CancelOrderAsync(CurrentUser? user, Guid dossierId, Guid orderId, string purpose, CancellationToken ct);
    Task<PayOsWebhookOutcome> ProcessWebhookAsync(JsonElement body, CancellationToken ct);
    Task ReconcilePendingOrdersAsync(CancellationToken ct);
}

public interface ITreatmentPayOsGateway
{
    bool Configured { get; }
    bool VerifyWebhook(JsonElement data, string? signature);
    Task<TreatmentPayOsLink> CreateAsync(long orderCode, long amount, CancellationToken ct);
    Task<TreatmentPayOsStatus> GetAsync(long orderCode, CancellationToken ct);
    Task CancelAsync(long orderCode, CancellationToken ct);
}

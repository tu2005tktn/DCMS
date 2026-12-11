using DCMS.Application.Features.Authentication;

namespace DCMS.Application.Features.Finance;

// Electronic invoices (hóa đơn điện tử) through SePay, one per receipted payment.
// See docs/specs/E-INVOICE-SEPAY.vi.md.

// A money movement of a dossier with its invoice, if any: a receipted payment (ReceiptCode set), a deposit used
// for services (AdvanceApplied) or a forfeited deposit. InvoiceAmountVnd is what goes on the invoice
// (EInvoiceRules.InvoiceableVnd); 0 means no invoice. Status is null when no invoice was requested.
public sealed record EInvoiceEntry(Guid PaymentId, string? ReceiptCode, string Kind, string? Method, long AmountVnd,
    long InvoiceAmountVnd, DateOnly PaidOn, string? CollectorName, string? Status, string? InvoiceSeries,
    string? InvoiceNumber, DateOnly? IssuedOn, string? BuyerName, string? Message, DateTimeOffset? RequestedAt);

public sealed record EInvoiceBuyerDefaults(string Name, string? Address, string? Phone);

// Enabled is false when the server has no SePay credentials: the internal receipt is printed instead.
public sealed record EInvoiceDossierList(bool Enabled, EInvoiceBuyerDefaults Buyer, IReadOnlyList<EInvoiceEntry> Items);

// Buyer printed on the invoice. A company invoice needs both LegalName and TaxCode.
public sealed record IssueEInvoiceRequest(string BuyerName, string? LegalName, string? TaxCode, string? Address, string? Email);

public sealed record EInvoiceFile(byte[] Content, string FileName);

public interface IEInvoiceService
{
    Task<EInvoiceDossierList?> ListAsync(CurrentUser? user, Guid dossierId, CancellationToken ct);
    Task<EInvoiceEntry?> IssueAsync(CurrentUser? user, Guid dossierId, Guid paymentId, IssueEInvoiceRequest request, CancellationToken ct);
    Task<EInvoiceEntry?> RefreshAsync(CurrentUser? user, Guid dossierId, Guid paymentId, CancellationToken ct);
    Task<EInvoiceFile?> PdfAsync(CurrentUser? user, Guid dossierId, Guid paymentId, CancellationToken ct);
    Task ReconcilePendingAsync(CancellationToken ct);
}

// What is sent to the invoice provider.
public sealed record EInvoiceBuyer(string Name, string? LegalName, string? TaxCode, string? Address, string? Email,
    string? Phone, string? BuyerCode);

public sealed record EInvoiceLine(string Code, string Name, long AmountVnd);

public sealed record EInvoiceDraft(string ReferenceCode, string TemplateCode, string InvoiceSeries, DateTimeOffset IssuedAt,
    string PaymentMethod, EInvoiceBuyer Buyer, IReadOnlyList<EInvoiceLine> Lines);

public sealed record EInvoiceTemplate(string TemplateCode, string InvoiceSeries);

// Accepted: SePay took the request (the outcome is then polled). Otherwise ErrorCode/ErrorMessage say why
// nothing was created.
public sealed record EInvoiceSubmitResult(bool Accepted, string? ErrorCode, string? ErrorMessage);

// Status is one of EInvoiceProviderStatuses.
public sealed record EInvoiceProviderState(string Status, string? Message, string? InvoiceSeries, string? InvoiceNumber,
    DateOnly? IssuedOn);

public interface IEInvoiceGateway
{
    bool Configured { get; }
    Task<EInvoiceTemplate> TemplateAsync(CancellationToken ct);
    Task<EInvoiceSubmitResult> SubmitAsync(EInvoiceDraft draft, CancellationToken ct);
    Task<EInvoiceProviderState> CheckAsync(string referenceCode, CancellationToken ct);
    Task<byte[]?> DownloadPdfAsync(string referenceCode, CancellationToken ct);
}

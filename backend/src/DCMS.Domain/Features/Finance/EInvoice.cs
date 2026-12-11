using System.Text.RegularExpressions;

namespace DCMS.Domain.Features.Finance;

// The electronic invoice (hóa đơn điện tử) issued through SePay for one receipted payment.
// It replaces the internal receipt (phiếu thu nội bộ) when the server is configured for SePay.
// One row per payment; a failed request is retried on the same row with the next Attempt.
// See docs/specs/E-INVOICE-SEPAY.vi.md.
public sealed class EInvoice
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PaymentId { get; set; }
    public Guid DossierId { get; set; }
    public int BranchId { get; set; }
    public string Status { get; set; } = EInvoiceStatuses.Pending;
    public int Attempt { get; set; } = 1;
    // Sent to SePay as reference_code (unique there); SePay also uses it as the tracking code.
    public string ReferenceCode { get; set; } = "";
    public string TemplateCode { get; set; } = "";
    public string InvoiceSeries { get; set; } = "";
    public string? InvoiceNumber { get; set; }
    public DateOnly? IssuedOn { get; set; }
    public long AmountVnd { get; set; }
    public string BuyerName { get; set; } = "";
    public string? BuyerLegalName { get; set; }
    public string? BuyerTaxCode { get; set; }
    public string? BuyerAddress { get; set; }
    public string? BuyerEmail { get; set; }
    // Last provider message: the failure cause, or why the outcome is unknown.
    public string? Message { get; set; }
    public DateTimeOffset RequestedAt { get; set; }
    public int RequestedBy { get; set; }
    public DateTimeOffset? CheckedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
}

public static class EInvoiceStatuses
{
    // Sent (or being sent) to SePay; the outcome is polled.
    public const string Pending = "Pending";
    public const string Issued = "Issued";
    // Nothing was issued: the staff may send it again.
    public const string Failed = "Failed";
    // SePay could not confirm the outcome with the invoice provider. Never resend: it could sign a second invoice.
    public const string Unknown = "Unknown";
}

// What SePay reports for a request (create/check): Pending, Success, Failed, or NotFound (no such request).
public static class EInvoiceProviderStatuses
{
    public const string Pending = "Pending";
    public const string Success = "Success";
    public const string Failed = "Failed";
    public const string NotFound = "NotFound";
}

public static partial class EInvoiceRules
{
    public const int BuyerNameMaxLength = 200;
    public const int BuyerLegalNameMaxLength = 400;
    public const int BuyerAddressMaxLength = 400;
    public const int BuyerEmailMaxLength = 200;
    public const int MessageMaxLength = 1000;

    // SePay keeps retrying a request for up to 2 hours; past this the outcome is treated as unknown.
    public static readonly TimeSpan PendingLimit = TimeSpan.FromHours(3);
    // A request SePay still does not know after this long never reached it, so nothing was issued.
    public static readonly TimeSpan NotFoundGrace = TimeSpan.FromMinutes(2);

    // The SePay message when it could not confirm the outcome with the provider (state unknown).
    private const string UnconfirmedMarker = "chưa xác nhận được kết quả";

    // Unique per attempt so a resend after a failure never collides with the failed request.
    public static string ReferenceCode(Guid paymentId, int attempt) =>
        attempt <= 1 ? $"DCMS-{paymentId:N}" : $"DCMS-{paymentId:N}-{attempt}";

    // A payment may be (re)invoiced only when it has no invoice yet or the last request failed.
    public static bool CanRequest(string? status) => status is null or EInvoiceStatuses.Failed;

    // How much of a payment goes on an invoice, by Nghị định 254/2026/NĐ-CP Điều 9 as read by the clinic's accountant:
    //   TreatmentPayment  all of it: money for services and lab fees, invoiced when received.
    //   AdvanceReceived   only its share auto-applied to lab fees (thu trước để làm labo, invoiced when received);
    //                     the rest is a deposit (đặt cọc, BLDS Điều 328): internal receipt only, no invoice.
    //   AdvanceApplied    all of it: the deposit used for services or lab fees is invoiced then, with their names.
    //   AdvanceForfeited  none: a forfeited deposit is other income, not a sale (no invoice).
    public static long InvoiceableVnd(string kind, long amountVnd, long allocatedVnd) => kind switch
    {
        PaymentKinds.TreatmentPayment or PaymentKinds.AdvanceApplied => amountVnd,
        PaymentKinds.AdvanceReceived => Math.Clamp(allocatedVnd, 0, amountVnd),
        _ => 0
    };

    // SePay payment_method. A deposit used for services moved no money now: "KHAC" (cấn trừ tiền cọc).
    public static string PaymentMethodCode(string kind, string? method) => kind == PaymentKinds.AdvanceApplied
        ? "KHAC"
        : method == PaymentMethods.Transfer ? "CK" : "TM";

    // Vietnamese tax code: 10 digits, or 10 digits + "-" + 3 digits for a dependent unit.
    public static bool TaxCodeValid(string taxCode) => TaxCodePattern().IsMatch(taxCode);

    public static bool EmailValid(string email) => EmailPattern().IsMatch(email);

    // The invoice state after SePay reports on a request.
    public static (string Status, string? Message) Resolve(string providerStatus, string? providerMessage,
        DateTimeOffset requestedAt, DateTimeOffset now) => providerStatus switch
    {
        EInvoiceProviderStatuses.Success => (EInvoiceStatuses.Issued, null),
        EInvoiceProviderStatuses.Failed when providerMessage?.Contains(UnconfirmedMarker, StringComparison.OrdinalIgnoreCase) == true
            => (EInvoiceStatuses.Unknown, providerMessage),
        EInvoiceProviderStatuses.Failed => (EInvoiceStatuses.Failed, providerMessage ?? "SePay không phát hành được hóa đơn."),
        EInvoiceProviderStatuses.NotFound when now - requestedAt >= NotFoundGrace
            => (EInvoiceStatuses.Failed, "SePay không nhận được yêu cầu xuất hóa đơn. Có thể xuất lại."),
        _ when now - requestedAt >= PendingLimit
            => (EInvoiceStatuses.Unknown, "Quá thời gian chờ SePay xác nhận kết quả. Liên hệ SePay trước khi xuất lại."),
        _ => (EInvoiceStatuses.Pending, providerMessage)
    };

    public static string? Trim(string? value, int maxLength)
    {
        var text = value?.Trim();
        return string.IsNullOrEmpty(text) ? null : text.Length <= maxLength ? text : text[..maxLength];
    }

    [GeneratedRegex(@"^\d{10}(-\d{3})?$")]
    private static partial Regex TaxCodePattern();

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailPattern();
}

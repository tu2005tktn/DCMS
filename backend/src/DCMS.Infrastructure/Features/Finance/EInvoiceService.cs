using DCMS.Application.Common;
using DCMS.Application.Features.Authentication;
using DCMS.Application.Features.Finance;
using DCMS.Domain.Features.Finance;
using DCMS.Domain.Features.Treatment;
using DCMS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace DCMS.Infrastructure.Features.Finance;

// Electronic invoices through SePay, one per payment that carries invoiceable money (EInvoiceRules.InvoiceableVnd):
// treatment payments, the lab share of a deposit, and deposits used for services. Deposits themselves get the internal
// receipt only, forfeited deposits no invoice.
// The row is saved as Pending before SePay is called, so a crash or timeout never loses track of a request;
// the outcome is then polled (EInvoiceWorker, or RefreshAsync from the screen). See docs/specs/E-INVOICE-SEPAY.vi.md.
public sealed class EInvoiceService(
    DcmsDbContext db,
    IEInvoiceGateway gateway,
    ILogger<EInvoiceService> logger) : IEInvoiceService
{
    private static readonly TimeSpan RecheckAfter = TimeSpan.FromSeconds(20);

    private static BusinessException Forbidden() => new(403, SystemMessages.Get("MSG05"));
    private static BusinessException Error(int status, string code, string message) => new(status, new SystemMessage(code, message));

    public async Task<EInvoiceDossierList?> ListAsync(CurrentUser? user, Guid dossierId, CancellationToken ct)
    {
        if (!TreatmentPaymentService.HasPermission(user, "finance.read")) throw Forbidden();
        var buyer = await (
            from d in db.TreatmentDossiers.AsNoTracking()
            join p in db.Patients.AsNoTracking() on d.PatientId equals p.Id
            where d.Id == dossierId && d.State != TreatmentDossierStates.Deleted
            select new EInvoiceBuyerDefaults(p.FullName, p.Address, p.Phone)).SingleOrDefaultAsync(ct);
        if (buyer is null) return null;
        return new(gateway.Configured, buyer, await RowsAsync(dossierId, null, ct));
    }

    public async Task<EInvoiceEntry?> IssueAsync(CurrentUser? user, Guid dossierId, Guid paymentId,
        IssueEInvoiceRequest request, CancellationToken ct)
    {
        if (!TreatmentPaymentService.HasPermission(user)) throw Forbidden();
        if (!gateway.Configured) throw Error(503, "EINVOICE_NOT_CONFIGURED", "Máy chủ chưa cấu hình hóa đơn điện tử SePay.");
        var buyer = Buyer(request);
        EInvoiceTemplate template;
        try { template = await gateway.TemplateAsync(ct); }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException
            && !ct.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Could not read the SePay invoice template.");
            throw Error(502, "EINVOICE_PROVIDER_UNAVAILABLE", "Không kết nối được SePay để lấy mẫu hóa đơn. Vui lòng thử lại.");
        }

        // Lock the dossier so two clicks cannot both send a request for the same payment.
        var now = DateTimeOffset.UtcNow;
        EInvoice invoice;
        EInvoiceDraft draft;
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            await TreatmentPaymentService.LockDossierAsync(db, dossierId, ct);
            var payment = await db.Payments.AsNoTracking().Include(x => x.Allocations)
                .SingleOrDefaultAsync(x => x.Id == paymentId && x.DossierId == dossierId, ct);
            if (payment is null || !await db.TreatmentDossiers.AnyAsync(x => x.Id == dossierId && x.State != TreatmentDossierStates.Deleted, ct))
                return null;
            var invoiceable = EInvoiceRules.InvoiceableVnd(payment.Kind, payment.AmountVnd, payment.Allocations.Sum(x => x.AmountVnd));
            if (invoiceable <= 0)
                throw Error(409, "EINVOICE_NOT_INVOICEABLE", payment.Kind == PaymentKinds.AdvanceForfeited
                    ? "Tiền bỏ cọc là thu nhập khác, không xuất hóa đơn."
                    : "Tiền đặt cọc chỉ lập phiếu thu nội bộ; hóa đơn được xuất khi dùng cọc cho dịch vụ.");
            invoice = await db.EInvoices.SingleOrDefaultAsync(x => x.PaymentId == paymentId, ct) ?? new EInvoice { Attempt = 0 };
            if (!EInvoiceRules.CanRequest(invoice.Attempt == 0 ? null : invoice.Status))
                throw Error(409, "EINVOICE_EXISTS", invoice.Status == EInvoiceStatuses.Issued
                    ? "Khoản thu này đã có hóa đơn điện tử."
                    : "Hóa đơn của khoản thu này đang được phát hành hoặc chưa rõ kết quả; không được xuất lại.");

            var patient = await db.Patients.AsNoTracking().Where(x => x.Id == payment.PatientId)
                .Select(x => new { x.PatientCode, x.Phone }).SingleAsync(ct);
            // A deposit use has no receipt number: its lines are coded by the day it was applied.
            var lineCode = payment.ReceiptNo is { } receiptNo ? PaymentReceiptService.Code(receiptNo) : $"DC{payment.PaidOn:yyMMdd}";
            var lines = await PaymentReceiptService.AllocationLinesAsync(db, payment, ct);
            // Imported payments may carry no (or partial) allocations: one summary line keeps the total right.
            if (lines.Sum(x => x.AmountVnd) != invoiceable) lines = [new PaymentReceiptLine("Dịch vụ điều trị nha khoa", invoiceable)];

            var isNew = invoice.Attempt == 0;
            invoice.Attempt++;
            invoice.PaymentId = payment.Id;
            invoice.DossierId = dossierId;
            invoice.BranchId = payment.BranchId;
            invoice.Status = EInvoiceStatuses.Pending;
            invoice.ReferenceCode = EInvoiceRules.ReferenceCode(payment.Id, invoice.Attempt);
            invoice.TemplateCode = template.TemplateCode;
            invoice.InvoiceSeries = template.InvoiceSeries;
            invoice.InvoiceNumber = null;
            invoice.IssuedOn = null;
            invoice.AmountVnd = invoiceable;
            invoice.BuyerName = buyer.Name;
            invoice.BuyerLegalName = buyer.LegalName;
            invoice.BuyerTaxCode = buyer.TaxCode;
            invoice.BuyerAddress = buyer.Address;
            invoice.BuyerEmail = buyer.Email;
            invoice.Message = null;
            invoice.RequestedAt = now;
            invoice.RequestedBy = user!.Id;
            invoice.CheckedAt = null;
            invoice.CompletedAt = null;
            if (isNew) db.EInvoices.Add(invoice);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            draft = new(invoice.ReferenceCode, template.TemplateCode, template.InvoiceSeries, now,
                EInvoiceRules.PaymentMethodCode(payment.Kind, payment.Method),
                buyer with { Phone = patient.Phone, BuyerCode = patient.PatientCode },
                lines.Select((x, i) => new EInvoiceLine($"{lineCode}-{i + 1}", x.Description, x.AmountVnd)).ToArray());
        }

        try
        {
            var result = await gateway.SubmitAsync(draft, ct);
            // A duplicate reference means SePay already holds this very request: keep polling it.
            if (!result.Accepted && result.ErrorCode != "EINVOICE_DOCUMENT_EXISTED")
            {
                invoice.Status = EInvoiceStatuses.Failed;
                invoice.Message = EInvoiceRules.Trim($"{result.ErrorCode}: {result.ErrorMessage}", EInvoiceRules.MessageMaxLength);
                invoice.CompletedAt = DateTimeOffset.UtcNow;
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            // SePay may or may not have received it: stay Pending, the check tells (NotFound after a grace period = failed).
            logger.LogWarning(exception, "SePay eInvoice request {Reference} got no answer.", invoice.ReferenceCode);
            invoice.Message = "Chưa nhận được phản hồi từ SePay; hệ thống sẽ tự kiểm tra lại.";
        }
        await db.SaveChangesAsync(CancellationToken.None);
        if (invoice.Status == EInvoiceStatuses.Pending) await CheckAsync(invoice, ct);
        return await EntryAsync(user, dossierId, paymentId, ct);
    }

    public async Task<EInvoiceEntry?> RefreshAsync(CurrentUser? user, Guid dossierId, Guid paymentId, CancellationToken ct)
    {
        if (!TreatmentPaymentService.HasPermission(user, "finance.read")) throw Forbidden();
        var invoice = await db.EInvoices.SingleOrDefaultAsync(x => x.PaymentId == paymentId && x.DossierId == dossierId, ct);
        if (invoice?.Status == EInvoiceStatuses.Pending && gateway.Configured) await CheckAsync(invoice, ct);
        return await EntryAsync(user, dossierId, paymentId, ct);
    }

    public async Task<EInvoiceFile?> PdfAsync(CurrentUser? user, Guid dossierId, Guid paymentId, CancellationToken ct)
    {
        if (!TreatmentPaymentService.HasPermission(user, "finance.read")) throw Forbidden();
        var invoice = await db.EInvoices.AsNoTracking().SingleOrDefaultAsync(x => x.PaymentId == paymentId && x.DossierId == dossierId, ct);
        if (invoice is null) return null;
        if (invoice.Status != EInvoiceStatuses.Issued) throw Error(409, "EINVOICE_NOT_ISSUED", "Hóa đơn chưa được phát hành.");
        if (!gateway.Configured) throw Error(503, "EINVOICE_NOT_CONFIGURED", "Máy chủ chưa cấu hình hóa đơn điện tử SePay.");
        byte[]? content;
        try { content = await gateway.DownloadPdfAsync(invoice.ReferenceCode, ct); }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Could not download eInvoice {Reference}.", invoice.ReferenceCode);
            throw Error(502, "EINVOICE_DOWNLOAD_FAILED", "Không tải được hóa đơn từ SePay. Vui lòng thử lại.");
        }
        if (content is null) return null;
        var name = invoice.InvoiceNumber is null ? invoice.ReferenceCode : $"HD_{invoice.InvoiceSeries}_{invoice.InvoiceNumber}";
        return new(content, $"{name}.pdf");
    }

    public async Task ReconcilePendingAsync(CancellationToken ct)
    {
        if (!gateway.Configured) return;
        var due = DateTimeOffset.UtcNow - RecheckAfter;
        var pending = await db.EInvoices.Where(x => x.Status == EInvoiceStatuses.Pending && (x.CheckedAt == null || x.CheckedAt < due))
            .OrderBy(x => x.CheckedAt).Take(20).ToListAsync(ct);
        foreach (var invoice in pending) await CheckAsync(invoice, ct);
    }

    // Asks SePay for the outcome of a Pending request and saves it. A failed check leaves the row Pending.
    private async Task CheckAsync(EInvoice invoice, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        try
        {
            var state = await gateway.CheckAsync(invoice.ReferenceCode, ct);
            var (status, message) = EInvoiceRules.Resolve(state.Status, state.Message, invoice.RequestedAt, now);
            invoice.Status = status;
            invoice.Message = status == EInvoiceStatuses.Pending ? invoice.Message : EInvoiceRules.Trim(message, EInvoiceRules.MessageMaxLength);
            if (status == EInvoiceStatuses.Issued)
            {
                invoice.InvoiceNumber = state.InvoiceNumber;
                invoice.InvoiceSeries = state.InvoiceSeries ?? invoice.InvoiceSeries;
                invoice.IssuedOn = state.IssuedOn;
            }
            if (status != EInvoiceStatuses.Pending) invoice.CompletedAt = now;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException
            && !ct.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Could not check eInvoice {Reference}.", invoice.ReferenceCode);
        }
        invoice.CheckedAt = now;
        await db.SaveChangesAsync(CancellationToken.None);
    }

    private async Task<EInvoiceEntry?> EntryAsync(CurrentUser? user, Guid dossierId, Guid paymentId, CancellationToken ct) =>
        (await RowsAsync(dossierId, paymentId, ct)).SingleOrDefault();

    // Receipted payments, deposit uses and forfeited deposits of a dossier, newest first, with their invoices.
    private async Task<EInvoiceEntry[]> RowsAsync(Guid dossierId, Guid? paymentId, CancellationToken ct)
    {
        var payments = await (
            from p in db.Payments.AsNoTracking()
            where p.DossierId == dossierId && (paymentId == null || p.Id == paymentId)
                && (p.ReceiptNo != null || p.Kind == PaymentKinds.AdvanceApplied || p.Kind == PaymentKinds.AdvanceForfeited)
            join u in db.Users.AsNoTracking() on p.ActorId equals u.Id into actors
            from u in actors.DefaultIfEmpty()
            orderby p.RecordedAt descending
            select new
            {
                p.Id, p.ReceiptNo, p.Kind, p.Method, p.AmountVnd, p.PaidOn,
                Allocated = p.Allocations.Sum(a => a.AmountVnd),
                Collector = u == null ? null : u.FullName
            }).ToListAsync(ct);
        var ids = payments.Select(x => x.Id).ToArray();
        var invoices = await db.EInvoices.AsNoTracking().Where(x => ids.Contains(x.PaymentId)).ToDictionaryAsync(x => x.PaymentId, ct);
        return payments.Select(x =>
        {
            var invoice = invoices.GetValueOrDefault(x.Id);
            return new EInvoiceEntry(x.Id, x.ReceiptNo is { } no ? PaymentReceiptService.Code(no) : null, x.Kind, x.Method,
                x.AmountVnd, EInvoiceRules.InvoiceableVnd(x.Kind, x.AmountVnd, x.Allocated), x.PaidOn, x.Collector,
                invoice?.Status, invoice?.InvoiceSeries, invoice?.InvoiceNumber, invoice?.IssuedOn,
                invoice?.BuyerLegalName ?? invoice?.BuyerName, invoice?.Message, invoice?.RequestedAt);
        }).ToArray();
    }

    private static EInvoiceBuyer Buyer(IssueEInvoiceRequest request)
    {
        var name = EInvoiceRules.Trim(request.BuyerName, int.MaxValue);
        var legalName = EInvoiceRules.Trim(request.LegalName, int.MaxValue);
        var taxCode = EInvoiceRules.Trim(request.TaxCode, int.MaxValue);
        var address = EInvoiceRules.Trim(request.Address, int.MaxValue);
        var email = EInvoiceRules.Trim(request.Email, int.MaxValue);
        static BusinessException Invalid(string field, string message) =>
            new(400, new SystemMessage("EINVOICE_BUYER_INVALID", message) { Field = field });
        if (name is null) throw Invalid("buyerName", "Vui lòng nhập tên người mua.");
        if (name.Length > EInvoiceRules.BuyerNameMaxLength) throw Invalid("buyerName", $"Tên người mua tối đa {EInvoiceRules.BuyerNameMaxLength} ký tự.");
        if (legalName?.Length > EInvoiceRules.BuyerLegalNameMaxLength) throw Invalid("legalName", $"Tên đơn vị tối đa {EInvoiceRules.BuyerLegalNameMaxLength} ký tự.");
        if (address?.Length > EInvoiceRules.BuyerAddressMaxLength) throw Invalid("address", $"Địa chỉ tối đa {EInvoiceRules.BuyerAddressMaxLength} ký tự.");
        if (email is not null && (email.Length > EInvoiceRules.BuyerEmailMaxLength || !EInvoiceRules.EmailValid(email)))
            throw Invalid("email", "Email người mua không hợp lệ.");
        if (taxCode is not null && !EInvoiceRules.TaxCodeValid(taxCode))
            throw Invalid("taxCode", "Mã số thuế gồm 10 chữ số, hoặc 10 chữ số kèm -XXX cho đơn vị phụ thuộc.");
        if ((taxCode is null) != (legalName is null))
            throw Invalid(taxCode is null ? "taxCode" : "legalName", "Hóa đơn cho đơn vị cần nhập đủ tên đơn vị và mã số thuế.");
        if (taxCode is not null && address is null) throw Invalid("address", "Hóa đơn cho đơn vị cần có địa chỉ đơn vị.");
        return new(name, legalName, taxCode, address, email, null, null);
    }
}

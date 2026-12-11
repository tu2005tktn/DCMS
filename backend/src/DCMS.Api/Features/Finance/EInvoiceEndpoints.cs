using DCMS.Application.Features.Authentication;
using DCMS.Application.Features.Finance;

namespace DCMS.Api.Features.Finance;

// Electronic invoices (SePay) of a dossier's receipted payments, under /api/dossiers/{dossierId}/payments.
// See docs/specs/E-INVOICE-SEPAY.vi.md.
public static class EInvoiceEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/einvoices", async (HttpContext context, Guid dossierId, IEInvoiceService service, CancellationToken ct) =>
        {
            var result = await service.ListAsync(context.Items["CurrentUser"] as CurrentUser, dossierId, ct);
            return result is null ? Results.NotFound() : Results.Ok(result);
        });

        // Sends the invoice of one payment to SePay (or resends it after a failure). The outcome is polled.
        group.MapPost("/einvoices/{paymentId:guid}", async (HttpContext context, Guid dossierId, Guid paymentId,
            IssueEInvoiceRequest request, IEInvoiceService service, CancellationToken ct) =>
        {
            var result = await service.IssueAsync(context.Items["CurrentUser"] as CurrentUser, dossierId, paymentId, request, ct);
            return result is null ? Results.NotFound() : Results.Ok(result);
        });

        group.MapPost("/einvoices/{paymentId:guid}/refresh", async (HttpContext context, Guid dossierId, Guid paymentId,
            IEInvoiceService service, CancellationToken ct) =>
        {
            var result = await service.RefreshAsync(context.Items["CurrentUser"] as CurrentUser, dossierId, paymentId, ct);
            return result is null ? Results.NotFound() : Results.Ok(result);
        });

        group.MapGet("/einvoices/{paymentId:guid}/pdf", async (HttpContext context, Guid dossierId, Guid paymentId,
            IEInvoiceService service, CancellationToken ct) =>
        {
            var file = await service.PdfAsync(context.Items["CurrentUser"] as CurrentUser, dossierId, paymentId, ct);
            return file is null ? Results.NotFound() : Results.File(file.Content, "application/pdf", file.FileName);
        });
    }
}

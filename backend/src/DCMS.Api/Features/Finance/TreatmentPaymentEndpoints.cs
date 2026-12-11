using DCMS.Application.Features.Authentication;
using DCMS.Application.Features.Finance;

namespace DCMS.Api.Features.Finance;

public static class TreatmentPaymentEndpoints
{
    public static void MapTreatmentPaymentEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/dossiers/{dossierId:guid}/payments")
            .RequireAuthorization().WithTags("Treatment payments");

        group.MapGet("/context", async (HttpContext context, Guid dossierId,
            ITreatmentPaymentService service, CancellationToken ct) =>
        {
            var result = await service.GetContextAsync(context.Items["CurrentUser"] as CurrentUser, dossierId, ct);
            return result is null ? Results.NotFound() : Results.Ok(result);
        });

        group.MapPost("", async (HttpContext context, Guid dossierId, RecordTreatmentCashPayment request,
            ITreatmentPaymentService service, CancellationToken ct) =>
        {
            var result = await service.RecordCashPaymentAsync(context.Items["CurrentUser"] as CurrentUser, dossierId, request, ct);
            return result is null ? Results.NotFound() : Results.Ok(result);
        });

        group.MapPost("/advance-allocations", async (HttpContext context, Guid dossierId,
            ApplyTreatmentAdvance request, ITreatmentPaymentService service, CancellationToken ct) =>
        {
            var result = await service.ApplyAdvanceAsync(context.Items["CurrentUser"] as CurrentUser, dossierId, request, ct);
            return result is null ? Results.NotFound() : Results.Ok(result);
        });

        group.MapPost("/no-show-forfeit", async (HttpContext context, Guid dossierId,
            ForfeitNoShowDeposit request, ITreatmentPaymentService service, CancellationToken ct) =>
        {
            var result = await service.ForfeitNoShowDepositAsync(context.Items["CurrentUser"] as CurrentUser, dossierId, request, ct);
            return result is null ? Results.NotFound() : Results.Ok(result);
        });

        group.MapPost("/cancel-dossier", async (HttpContext context, Guid dossierId,
            CancelTreatmentDossier request, ITreatmentPaymentService service, CancellationToken ct) =>
        {
            var result = await service.CancelDossierAsync(context.Items["CurrentUser"] as CurrentUser, dossierId, request, ct);
            return result is null ? Results.NotFound() : Results.Ok(result);
        });

        // Internal receipts (phiếu thu nội bộ, Mẫu 01-TT layout) for printing; read-only.
        group.MapGet("/receipts", async (HttpContext context, Guid dossierId,
            IPaymentReceiptService service, CancellationToken ct) =>
        {
            var result = await service.ListAsync(context.Items["CurrentUser"] as CurrentUser, dossierId, ct);
            return result is null ? Results.NotFound() : Results.Ok(result);
        });

        group.MapGet("/receipts/{paymentId:guid}", async (HttpContext context, Guid dossierId, Guid paymentId,
            IPaymentReceiptService service, CancellationToken ct) =>
        {
            var result = await service.GetAsync(context.Items["CurrentUser"] as CurrentUser, dossierId, paymentId, ct);
            return result is null ? Results.NotFound() : Results.Ok(result);
        });

        EInvoiceEndpoints.Map(group);
        TreatmentPayOsEndpoints.Map(group);
    }
}

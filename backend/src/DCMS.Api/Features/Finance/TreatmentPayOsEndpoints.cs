using System.Text.Json;
using DCMS.Application.Features.Authentication;
using DCMS.Application.Features.Finance;

namespace DCMS.Api.Features.Finance;

public static class TreatmentPayOsEndpoints
{
    public static void MapTreatmentPayOsWebhook(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost("/api/payments/payos/webhook", async (JsonElement body,
            ITreatmentPayOsService service, CancellationToken ct) =>
        {
            var outcome = await service.ProcessWebhookAsync(body, ct);
            if (!outcome.Valid) return Results.BadRequest();
            return outcome.Order is null ? Results.Ok() : Results.Ok(outcome.Order);
        }).AllowAnonymous();

    public static void Map(RouteGroupBuilder group)
    {
        group.MapPost("/payos-orders", async (HttpContext http, Guid dossierId,
            CreateTreatmentPayOsOrder request, ITreatmentPayOsService service, CancellationToken ct) =>
        {
            var result = await service.CreateOrderAsync(http.Items["CurrentUser"] as CurrentUser, dossierId, request, "Treatment", ct);
            return result is null ? Results.NotFound() : Results.Ok(result);
        });

        group.MapPost("/advance-payos-orders", async (HttpContext http, Guid dossierId,
            CreateTreatmentPayOsOrder request, ITreatmentPayOsService service, CancellationToken ct) =>
        {
            var result = await service.CreateOrderAsync(http.Items["CurrentUser"] as CurrentUser, dossierId, request, "Advance", ct);
            return result is null ? Results.NotFound() : Results.Ok(result);
        });

        group.MapGet("/payos-orders/active", async (HttpContext http, Guid dossierId,
            ITreatmentPayOsService service, CancellationToken ct) =>
            Results.Ok(await service.GetActiveOrderAsync(http.Items["CurrentUser"] as CurrentUser, dossierId, "Treatment", ct)));

        group.MapGet("/advance-payos-orders/active", async (HttpContext http, Guid dossierId,
            ITreatmentPayOsService service, CancellationToken ct) =>
            Results.Ok(await service.GetActiveOrderAsync(http.Items["CurrentUser"] as CurrentUser, dossierId, "Advance", ct)));

        group.MapGet("/payos-orders/{orderId:guid}", async (HttpContext http, Guid dossierId, Guid orderId,
            ITreatmentPayOsService service, CancellationToken ct) =>
        {
            var result = await service.RefreshOrderAsync(http.Items["CurrentUser"] as CurrentUser, dossierId, orderId, "Treatment", ct);
            return result is null ? Results.NotFound() : Results.Ok(result);
        });

        group.MapGet("/advance-payos-orders/{orderId:guid}", async (HttpContext http, Guid dossierId, Guid orderId,
            ITreatmentPayOsService service, CancellationToken ct) =>
        {
            var result = await service.RefreshOrderAsync(http.Items["CurrentUser"] as CurrentUser, dossierId, orderId, "Advance", ct);
            return result is null ? Results.NotFound() : Results.Ok(result);
        });

        group.MapPost("/payos-orders/{orderId:guid}/cancel", async (HttpContext http, Guid dossierId, Guid orderId,
            ITreatmentPayOsService service, CancellationToken ct) =>
        {
            var result = await service.CancelOrderAsync(http.Items["CurrentUser"] as CurrentUser, dossierId, orderId, "Treatment", ct);
            return result is null ? Results.NotFound() : Results.Ok(result);
        });

        group.MapPost("/advance-payos-orders/{orderId:guid}/cancel", async (HttpContext http, Guid dossierId, Guid orderId,
            ITreatmentPayOsService service, CancellationToken ct) =>
        {
            var result = await service.CancelOrderAsync(http.Items["CurrentUser"] as CurrentUser, dossierId, orderId, "Advance", ct);
            return result is null ? Results.NotFound() : Results.Ok(result);
        });

        group.MapPost("/advances", async (HttpContext http, Guid dossierId,
            CreateTreatmentPayOsOrder request, ITreatmentPayOsService service, CancellationToken ct) =>
        {
            var result = await service.RecordAdvanceCashAsync(http.Items["CurrentUser"] as CurrentUser, dossierId, request, ct);
            return result is null ? Results.NotFound() : Results.Ok(result);
        });
    }
}

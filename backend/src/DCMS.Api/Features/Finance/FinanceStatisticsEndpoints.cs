using DCMS.Application.Features.Authentication;
using DCMS.Application.Features.Finance;

namespace DCMS.Api.Features.Finance;

public static class FinanceStatisticsEndpoints
{
    public static void MapFinanceStatisticsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/finance/statistics", async (HttpContext context, DateOnly? from, DateOnly? to,
            int? branchId, IFinanceStatisticsService service, CancellationToken ct) =>
            Results.Ok(await service.GetAsync(context.Items["CurrentUser"] as CurrentUser, from, to, branchId, ct)))
            .RequireAuthorization()
            .WithTags("Finance statistics");
    }
}

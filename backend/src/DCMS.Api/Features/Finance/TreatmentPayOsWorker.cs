using DCMS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DCMS.Api.Features.Finance;

public sealed class TreatmentPayOsWorker(IServiceScopeFactory scopes, ILogger<TreatmentPayOsWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var gateway = scope.ServiceProvider.GetRequiredService<TreatmentPayOsGateway>();
                if (gateway.Configured)
                {
                    var db = scope.ServiceProvider.GetRequiredService<DcmsDbContext>();
                    var now = DateTimeOffset.UtcNow;
                    var cutoff = now.AddHours(-2);
                    var expiredBefore = now.AddMinutes(-30);
                    var pending = await db.PayOsOrders.AsNoTracking().Include(x => x.Lines)
                        .Where(x => x.CreatedAt >= cutoff && x.ExpiresAt > expiredBefore
                            && !db.Payments.Any(p => p.PayOsOrderId == x.Id))
                        .OrderByDescending(x => x.CreatedAt).Take(20).ToArrayAsync(stoppingToken);
                    foreach (var order in pending)
                    {
                        // A query to payOS is authoritative. PENDING never records a payment.
                        await TreatmentPayOsEndpoints.Settle(TreatmentPayOsEndpoints.ToRecord(order), order.DossierId,
                            db, gateway, stoppingToken);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception exception) { logger.LogWarning(exception, "Could not reconcile pending treatment payOS orders."); }
            try { await timer.WaitForNextTickAsync(stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }
}

using System.Data.Common;
using DCMS.Application.Features.Notifications;
using DCMS.Domain.Features.Visits;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DCMS.Infrastructure.Persistence;

// Reception queue realtime hints (`visitQueueChanged`). Every visit that is created (check-in) or whose status or dentist
// changes, from any screen (reception, examination, treatment dossier), is announced to the staff who may read it in
// the queue: the branch's whole-queue readers and the visit's own dentist (IReceptionService.QueueWatchesAsync decides
// who joins those groups). The hint is sent only once the change is committed, so a client that re-reads on it sees the
// change. It carries no patient data: clients re-read through the permission-checked reception API.
internal sealed record VisitQueueChange(Guid VisitId, int BranchId, int DentistId, int? PreviousDentistId, string Status, bool CheckedIn);

public sealed partial class DcmsDbContext
{
    private List<VisitQueueChange>? stagedQueueChanges;
    private readonly List<VisitQueueChange> uncommittedQueueChanges = [];

    internal void StageVisitQueueChanges()
    {
        ChangeTracker.DetectChanges();
        stagedQueueChanges = ChangeTracker.Entries<Visit>()
            .Where(e => e.State == EntityState.Added || e.State == EntityState.Modified
                && (e.Property(x => x.Status).IsModified || e.Property(x => x.DentistId).IsModified))
            .Select(e =>
            {
                var previousDentist = e.State == EntityState.Modified ? e.Property(x => x.DentistId).OriginalValue : e.Entity.DentistId;
                return new VisitQueueChange(e.Entity.Id, e.Entity.BranchId, e.Entity.DentistId,
                    previousDentist != e.Entity.DentistId ? previousDentist : null, e.Entity.Status, e.State == EntityState.Added);
            }).ToList();
    }

    internal void DropStagedVisitQueueChanges() => stagedQueueChanges = null;

    // After a successful save: outside a transaction the change is already committed; inside one it waits for the commit.
    internal IReadOnlyList<VisitQueueChange> SavedVisitQueueChanges()
    {
        if (stagedQueueChanges is { Count: > 0 }) uncommittedQueueChanges.AddRange(stagedQueueChanges);
        stagedQueueChanges = null;
        return Database.CurrentTransaction == null ? TakeCommittedVisitQueueChanges() : [];
    }

    internal IReadOnlyList<VisitQueueChange> TakeCommittedVisitQueueChanges()
    {
        if (uncommittedQueueChanges.Count == 0) return [];
        var changes = uncommittedQueueChanges.ToArray();
        uncommittedQueueChanges.Clear();
        return changes;
    }

    internal void DropUncommittedVisitQueueChanges()
    {
        stagedQueueChanges = null;
        uncommittedQueueChanges.Clear();
    }
}

internal static class VisitQueueRealtime
{
    public const string Method = "visitQueueChanged";

    public static IInterceptor[] Interceptors(IServiceProvider provider)
    {
        var publisher = new VisitQueuePublisher(provider.GetService<IRealtimeNotifier>(),
            provider.GetService<ILoggerFactory>()?.CreateLogger(typeof(VisitQueueRealtime)) ?? NullLogger.Instance);
        return [new SaveInterceptor(publisher), new TransactionInterceptor(publisher)];
    }

    private sealed class VisitQueuePublisher(IRealtimeNotifier? notifier, ILogger logger)
    {
        public async Task PublishAsync(IReadOnlyList<VisitQueueChange> changes)
        {
            if (notifier == null || changes.Count == 0) return;
            // Several saves of one transaction can touch the same visit: one hint per visit, in its final state.
            var latest = changes.GroupBy(c => c.VisitId).Select(g => g.Last() with
            {
                CheckedIn = g.Any(c => c.CheckedIn),
                PreviousDentistId = g.Select(c => c.PreviousDentistId).FirstOrDefault(id => id.HasValue),
            });
            foreach (var change in latest)
            {
                var payload = new
                {
                    visitId = change.VisitId, branchId = change.BranchId, status = change.Status,
                    action = change.CheckedIn ? "CheckedIn" : "Updated",
                };
                try
                {
                    await notifier.SendToReceptionQueueAsync(change.BranchId, change.DentistId, Method, payload);
                    // A visit moved to another dentist leaves the previous dentist's queue too.
                    if (change.PreviousDentistId is int previous)
                        await notifier.SendToReceptionQueueAsync(change.BranchId, previous, Method, payload);
                }
                catch (Exception error)
                {
                    // A hint that fails must never affect the committed change; clients still re-read on their own.
                    logger.LogWarning(error, "Realtime queue hint failed for visit {VisitId}.", change.VisitId);
                }
            }
        }

        public void Publish(IReadOnlyList<VisitQueueChange> changes)
        {
            if (changes.Count > 0) _ = PublishAsync(changes);
        }
    }

    private sealed class SaveInterceptor(VisitQueuePublisher publisher) : SaveChangesInterceptor
    {
        public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
        {
            (eventData.Context as DcmsDbContext)?.StageVisitQueueChanges();
            return result;
        }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            (eventData.Context as DcmsDbContext)?.StageVisitQueueChanges();
            return ValueTask.FromResult(result);
        }

        public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
        {
            if (eventData.Context is DcmsDbContext db) publisher.Publish(db.SavedVisitQueueChanges());
            return result;
        }

        public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
            CancellationToken cancellationToken = default)
        {
            if (eventData.Context is DcmsDbContext db) await publisher.PublishAsync(db.SavedVisitQueueChanges());
            return result;
        }

        public override void SaveChangesFailed(DbContextErrorEventData eventData) =>
            (eventData.Context as DcmsDbContext)?.DropStagedVisitQueueChanges();

        public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
        {
            (eventData.Context as DcmsDbContext)?.DropStagedVisitQueueChanges();
            return Task.CompletedTask;
        }
    }

    private sealed class TransactionInterceptor(VisitQueuePublisher publisher) : DbTransactionInterceptor
    {
        // A transaction disposed without commit (an exception) may report no rollback: what it left is dropped when the next begins.
        public override DbTransaction TransactionStarted(DbConnection connection, TransactionEndEventData eventData, DbTransaction result)
        {
            (eventData.Context as DcmsDbContext)?.DropUncommittedVisitQueueChanges();
            return result;
        }

        public override ValueTask<DbTransaction> TransactionStartedAsync(DbConnection connection, TransactionEndEventData eventData,
            DbTransaction result, CancellationToken cancellationToken = default)
        {
            (eventData.Context as DcmsDbContext)?.DropUncommittedVisitQueueChanges();
            return ValueTask.FromResult(result);
        }

        public override void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData)
        {
            if (eventData.Context is DcmsDbContext db) publisher.Publish(db.TakeCommittedVisitQueueChanges());
        }

        public override async Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            if (eventData.Context is DcmsDbContext db) await publisher.PublishAsync(db.TakeCommittedVisitQueueChanges());
        }

        public override void TransactionRolledBack(DbTransaction transaction, TransactionEndEventData eventData) =>
            (eventData.Context as DcmsDbContext)?.DropUncommittedVisitQueueChanges();

        public override Task TransactionRolledBackAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            (eventData.Context as DcmsDbContext)?.DropUncommittedVisitQueueChanges();
            return Task.CompletedTask;
        }

        public override void TransactionFailed(DbTransaction transaction, TransactionErrorEventData eventData) =>
            (eventData.Context as DcmsDbContext)?.DropUncommittedVisitQueueChanges();

        public override Task TransactionFailedAsync(DbTransaction transaction, TransactionErrorEventData eventData,
            CancellationToken cancellationToken = default)
        {
            (eventData.Context as DcmsDbContext)?.DropUncommittedVisitQueueChanges();
            return Task.CompletedTask;
        }
    }
}

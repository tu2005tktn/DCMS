using DCMS.Domain.Features.Finance;
using DCMS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DCMS.Infrastructure.Features.Finance;

// The one place that turns PAYMENT and PAYMENT_ALLOCATION into the paid amounts and the unused deposit shown by the
// payment screen, statistics, lab work, the patient's record and the sheet guards. Keep every reader on these helpers.
public static class PaymentLedger
{
    // Money settled on each clinical activity: payments and applied deposits recorded for the dossier's own patient
    // and branch. An unused deposit is not counted here.
    public static async Task<Dictionary<Guid, long>> PaidByActivityAsync(DcmsDbContext db,
        IReadOnlyCollection<Guid> dossierIds, CancellationToken ct)
    {
        if (dossierIds.Count == 0) return [];
        var rows = await (
            from p in db.Payments.AsNoTracking()
            join d in db.TreatmentDossiers.AsNoTracking() on p.DossierId equals d.Id
            from a in p.Allocations
            where dossierIds.Contains(p.DossierId) && p.PatientId == d.PatientId && p.BranchId == d.BranchId
                && (p.Kind == PaymentKinds.TreatmentPayment || p.Kind == PaymentKinds.AdvanceApplied)
                && a.ActivityId != null
            group a by a.ActivityId!.Value into g
            select new { ActivityId = g.Key, PaidVnd = g.Sum(x => x.AmountVnd) }
        ).ToListAsync(ct);
        return rows.ToDictionary(x => x.ActivityId, x => x.PaidVnd);
    }

    // Money the patient paid towards each lab order, including the share of a deposit taken under the 30% rule.
    // Like PaidByActivityAsync, only payments recorded for the dossier's own patient and branch count.
    public static async Task<Dictionary<Guid, long>> PaidByLabOrderAsync(DcmsDbContext db,
        IReadOnlyCollection<Guid> dossierIds, CancellationToken ct)
    {
        if (dossierIds.Count == 0) return [];
        var rows = await (
            from p in db.Payments.AsNoTracking()
            join d in db.TreatmentDossiers.AsNoTracking() on p.DossierId equals d.Id
            from a in p.Allocations
            where dossierIds.Contains(p.DossierId) && p.PatientId == d.PatientId && p.BranchId == d.BranchId
                && a.LabOrderId != null
            group a by a.LabOrderId!.Value into g
            select new { LabOrderId = g.Key, PaidVnd = g.Sum(x => x.AmountVnd) }
        ).ToListAsync(ct);
        return rows.ToDictionary(x => x.LabOrderId, x => x.PaidVnd);
    }

    public static async Task<Dictionary<Guid, long>> PaidForLabOrdersAsync(DcmsDbContext db,
        IReadOnlyCollection<Guid> labOrderIds, CancellationToken ct)
    {
        if (labOrderIds.Count == 0) return [];
        var rows = await (
            from p in db.Payments.AsNoTracking()
            join d in db.TreatmentDossiers.AsNoTracking() on p.DossierId equals d.Id
            from a in p.Allocations
            where a.LabOrderId != null && labOrderIds.Contains(a.LabOrderId.Value)
                && p.PatientId == d.PatientId && p.BranchId == d.BranchId
            group a by a.LabOrderId!.Value into g
            select new { LabOrderId = g.Key, PaidVnd = g.Sum(x => x.AmountVnd) }
        ).ToListAsync(ct);
        return rows.ToDictionary(x => x.LabOrderId, x => x.PaidVnd);
    }

    // The unused deposit: deposits received, minus their share taken for lab fees, minus deposits applied later.
    public static async Task<long> AdvanceBalanceAsync(DcmsDbContext db, Guid dossierId, CancellationToken ct) =>
        (await AdvanceBalancesAsync(db, [dossierId], ct)).GetValueOrDefault(dossierId);

    public static async Task<Dictionary<Guid, long>> AdvanceBalancesAsync(DcmsDbContext db,
        IReadOnlyCollection<Guid> dossierIds, CancellationToken ct)
    {
        if (dossierIds.Count == 0) return [];
        var rows = await db.Payments.AsNoTracking()
            .Where(p => dossierIds.Contains(p.DossierId)
                && (p.Kind == PaymentKinds.AdvanceReceived || p.Kind == PaymentKinds.AdvanceApplied))
            .Select(p => new
            {
                p.DossierId, p.Kind, p.AmountVnd,
                LabShareVnd = p.Allocations.Where(a => a.LabOrderId != null).Sum(a => a.AmountVnd)
            }).ToListAsync(ct);
        return rows.GroupBy(x => x.DossierId).ToDictionary(g => g.Key, g => g.Sum(x =>
            x.Kind == PaymentKinds.AdvanceReceived ? x.AmountVnd - x.LabShareVnd : -x.AmountVnd));
    }

    // Issues the next receipt number of a branch. Call inside the payment's transaction: the row lock on the branch
    // keeps numbers gapless and unique, and a rollback gives the number back.
    public static async Task<long> NextReceiptNoAsync(DcmsDbContext db, int branchId, CancellationToken ct) =>
        (await db.Database.SqlQuery<long>($"""
            UPDATE "SCHEDULING_BRANCH" SET "LastPaymentReceiptNo" = "LastPaymentReceiptNo" + 1
            WHERE "Id" = {branchId} RETURNING "LastPaymentReceiptNo" AS "Value"
            """).ToListAsync(ct)).Single();

    public static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation };
}

using DCMS.Application.Common;
using DCMS.Application.Features.Authentication;
using DCMS.Application.Features.Finance;
using DCMS.Domain.Features.Finance;
using DCMS.Domain.Features.Scheduling;
using DCMS.Infrastructure.Features.SystemSettings;
using DCMS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using DCMS.Domain.Features.Treatment;

namespace DCMS.Infrastructure.Features.Finance;

// Reads the internal receipts (phiếu thu nội bộ) of a treatment dossier for printing (compact household-business layout).
// Nothing is written: the receipt number was issued with the payment (PaymentLedger.NextReceiptNoAsync).
public sealed class PaymentReceiptService(DcmsDbContext db) : IPaymentReceiptService
{
    public static string Code(long receiptNo) => $"PT{receiptNo:D6}";

    public async Task<IReadOnlyList<PaymentReceiptSummary>?> ListAsync(CurrentUser? user, Guid dossierId, CancellationToken ct)
    {
        if (!TreatmentPaymentService.HasPermission(user, "finance.read")) throw new BusinessException(403, SystemMessages.Get("MSG05"));
        if (!await db.TreatmentDossiers.AnyAsync(x => x.Id == dossierId && x.State != TreatmentDossierStates.Deleted, ct)) return null;
        var rows = await (
            from p in db.Payments.AsNoTracking()
            where p.DossierId == dossierId && p.ReceiptNo != null
            join u in db.Users.AsNoTracking() on p.ActorId equals u.Id into actors
            from u in actors.DefaultIfEmpty()
            orderby p.RecordedAt descending, p.ReceiptNo descending
            select new { p.Id, p.ReceiptNo, p.Kind, p.Method, p.AmountVnd, p.PaidOn, p.RecordedAt, Collector = u == null ? null : u.FullName }
        ).ToListAsync(ct);
        return rows.Select(x => new PaymentReceiptSummary(x.Id, x.ReceiptNo!.Value, Code(x.ReceiptNo.Value), x.Kind,
            x.Method ?? PaymentMethods.Cash, x.AmountVnd, x.PaidOn, x.RecordedAt, x.Collector)).ToArray();
    }

    public async Task<PaymentReceipt?> GetAsync(CurrentUser? user, Guid dossierId, Guid paymentId, CancellationToken ct)
    {
        if (!TreatmentPaymentService.HasPermission(user, "finance.read")) throw new BusinessException(403, SystemMessages.Get("MSG05"));
        var payment = await db.Payments.AsNoTracking().Include(x => x.Allocations)
            .SingleOrDefaultAsync(x => x.Id == paymentId && x.DossierId == dossierId && x.ReceiptNo != null, ct);
        if (payment is null) return null;
        var dossier = await db.TreatmentDossiers.AsNoTracking().Where(x => x.Id == dossierId && x.State != TreatmentDossierStates.Deleted)
            .Select(x => new { x.Code, x.PatientId, x.BranchId, x.DentistId }).SingleOrDefaultAsync(ct);
        if (dossier is null) return null;

        var branch = await db.Set<SchedulingBranch>().AsNoTracking().Where(x => x.Id == payment.BranchId)
            .Select(x => new { x.Name, x.Address, x.Phone }).SingleAsync(ct);
        var patient = await db.Patients.AsNoTracking().Where(x => x.Id == payment.PatientId)
            .Select(x => new { x.PatientCode, x.FullName, x.Address, x.Phone }).SingleAsync(ct);
        var dentist = await db.Employees.AsNoTracking().Where(x => x.Id == dossier.DentistId).Select(x => x.FullName).SingleOrDefaultAsync(ct);
        var collector = payment.ActorId is null ? null
            : await db.Users.AsNoTracking().Where(x => x.Id == payment.ActorId).Select(x => x.FullName).SingleOrDefaultAsync(ct);
        var (_, settings, _) = await ClinicSettingsStore.CurrentAsync(db, ct);

        var lines = await LinesAsync(db, payment, ct);
        var settledByThis = payment.Allocations.Sum(x => x.AmountVnd);
        // Money settled on the dossier's services and lab fees by earlier payments (same rule as PaymentLedger).
        var paidBefore = await (
            from p in db.Payments.AsNoTracking()
            from a in p.Allocations
            where p.DossierId == dossierId && p.PatientId == dossier.PatientId && p.BranchId == dossier.BranchId
                && p.Id != payment.Id
                && (p.RecordedAt < payment.RecordedAt || (p.RecordedAt == payment.RecordedAt && p.ReceiptNo < payment.ReceiptNo))
            select a.AmountVnd).SumAsync(ct);

        // Total fee of the work done up to this receipt, so a reprinted old receipt keeps its own "remaining"
        // (S58 §5.4: never replace a receipt's figures with today's debt).
        var context = await TreatmentPaymentService.ContextAsync(db, dossierId, ct);
        long? total = context is null ? null
            : context.Lines.Where(x => x.PerformedAt <= payment.RecordedAt).Sum(x => x.PriceVnd)
              + context.LabFees.Where(x => x.PerformedAt <= payment.RecordedAt).Sum(x => x.TotalFeeVnd);
        long? remaining = total is null ? null : Math.Max(0, total.Value - paidBefore - settledByThis);
        long? outstanding = settings.ReceiptPrint.PatientTotalOutstanding ? await PatientOutstandingAsync(dossier.PatientId, ct) : null;

        var advance = payment.Kind == PaymentKinds.AdvanceReceived;
        var reason = advance ? $"Thu tiền nhận trước (đặt cọc) điều trị, phiếu {dossier.Code}" : $"Thu tiền điều trị, phiếu {dossier.Code}";
        return new PaymentReceipt(payment.Id, payment.ReceiptNo!.Value, Code(payment.ReceiptNo.Value),
            payment.Kind, payment.Method ?? PaymentMethods.Cash, payment.AmountVnd,
            VietnameseAmountWords.Vnd(payment.AmountVnd), payment.PaidOn, payment.RecordedAt,
            branch.Name, branch.Address, branch.Phone, patient.PatientCode, patient.FullName, patient.Address, patient.Phone,
            dossier.Code, dentist, collector, reason, payment.Note, lines,
            total, paidBefore, settledByThis, remaining, outstanding, settings.ReceiptPrint);
    }

    // What one payment settled, line by line, plus the deposit it left unused.
    internal static async Task<PaymentReceiptLine[]> LinesAsync(DcmsDbContext db, Payment payment, CancellationToken ct)
    {
        var lines = (await AllocationLinesAsync(db, payment, ct)).ToList();
        var unallocated = payment.AmountVnd - payment.Allocations.Sum(x => x.AmountVnd);
        if (unallocated > 0) lines.Add(new PaymentReceiptLine("Tiền nhận trước (đặt cọc) chưa sử dụng", unallocated));
        return lines.ToArray();
    }

    // The services and lab fees one payment settled (the lines of its electronic invoice).
    internal static async Task<PaymentReceiptLine[]> AllocationLinesAsync(DcmsDbContext db, Payment payment, CancellationToken ct)
    {
        var activityIds = payment.Allocations.Where(x => x.ActivityId != null).Select(x => x.ActivityId!.Value).ToArray();
        var labIds = payment.Allocations.Where(x => x.LabOrderId != null).Select(x => x.LabOrderId!.Value).ToArray();
        var services = await db.ClinicalActivities.AsNoTracking().Where(x => activityIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.ServiceNameSnapshot, ct);
        var labs = await db.LabOrders.AsNoTracking().Where(x => labIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.WorkName, ct);
        return payment.Allocations.Select(x => x.ActivityId is { } activity
            ? new PaymentReceiptLine(services.GetValueOrDefault(activity) ?? "Dịch vụ điều trị", x.AmountVnd)
            : new PaymentReceiptLine($"Phí labo: {labs.GetValueOrDefault(x.LabOrderId!.Value) ?? "phiếu labo"}", x.AmountVnd)).ToArray();
    }

    // What the patient still owes on every open dossier, at the moment of printing.
    private async Task<long> PatientOutstandingAsync(int patientId, CancellationToken ct)
    {
        var dossierIds = await db.TreatmentDossiers.AsNoTracking()
            .Where(x => x.PatientId == patientId && x.State != TreatmentDossierStates.Deleted && x.State != TreatmentDossierStates.Cancelled)
            .Select(x => x.Id).ToListAsync(ct);
        long total = 0;
        foreach (var id in dossierIds)
        {
            var context = await TreatmentPaymentService.ContextAsync(db, id, ct);
            if (context is null) continue;
            total += context.Lines.Sum(x => x.DueVnd) + context.LabFees.Sum(x => x.DueVnd);
        }
        return total;
    }
}

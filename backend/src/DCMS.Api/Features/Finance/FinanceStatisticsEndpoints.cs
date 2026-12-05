using DCMS.Application.Common;
using System.Text.Json;
using DCMS.Application.Features.Authentication;
using DCMS.Application.Features.Treatment;
using DCMS.Domain.Features.Accounts;
using DCMS.Domain.Features.Finance;
using DCMS.Domain.Features.Treatment;
using DCMS.Infrastructure.Features.Finance;
using DCMS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DCMS.Api.Features.Finance;

public sealed class FinanceStatisticsResult
{
    public long ServiceAmountVnd { get; set; }
    public long ActualReceivedVnd { get; set; }
    public long AdvanceReceivedVnd { get; set; }
    public long RemainingReceivableVnd { get; set; }
    public long MaterialPurchaseVnd { get; set; }
    public long ProfitVnd { get; set; }
    public int TreatmentSessionCount { get; set; }
    public List<FinanceOutstandingDossier> OutstandingDossiers { get; set; } = [];
    public List<FinanceServiceDossier> ServiceDossiers { get; set; } = [];
    public List<FinancePaymentEntry> ActualPayments { get; set; } = [];
    public List<FinancePaymentEntry> AdvanceEntries { get; set; } = [];
    public List<FinanceMaterialPurchaseEntry> MaterialPurchases { get; set; } = [];
    public List<FinanceProfitEntry> ProfitEntries { get; set; } = [];
}

public sealed record FinanceOutstandingDossier(Guid DossierId, string DossierCode, int PatientId,
    string PatientName, string PatientCode, DateOnly StartedOn, long TotalVnd, long PaidVnd, long DueVnd,
    int Version, bool CanForfeitDeposit);

public sealed record FinanceServiceDossier(Guid DossierId, string DossierCode, int PatientId,
    string PatientName, string PatientCode, DateOnly StartedOn, long TotalVnd, long PaidVnd, long DueVnd,
    string State);

public sealed record FinancePaymentEntry(string Id, Guid? DossierId, string DossierCode, int PatientId,
    string PatientName, string PatientCode, DateTimeOffset PaidAt, string Method, string Note,
    long AmountVnd, bool CanOpenDossier);

public sealed record FinanceMaterialPurchaseEntry(Guid Id, DateOnly EnteredOn, string MaterialName,
    string CategoryName, string? SupplierName, decimal Quantity, string Unit, long UnitPriceVnd,
    long TotalVnd, long PaidVnd);

public sealed record FinanceProfitEntry(string Id, Guid? DossierId, string DossierCode, int PatientId,
    string PatientName, string PatientCode, DateOnly Date, long RevenueVnd, long CostVnd,
    long ProfitVnd, bool CanOpenDossier);

public static class FinanceStatisticsEndpoints
{
    private static readonly JsonSerializerOptions SnapshotJson = new(JsonSerializerDefaults.Web);
    private sealed record ActivitySheetSnapshot(Guid ActivityId, int SheetVersion, ActivityDto Activity);

    public static void MapFinanceStatisticsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/finance/statistics", async (HttpContext context, DateOnly? from, DateOnly? to, int? branchId,
            DcmsDbContext db, CancellationToken ct) =>
        {
            // finance.statistics.read defaults to the owner only; an access group may grant it to anyone.
            if (context.Items["CurrentUser"] is not CurrentUser user ||
                !user.Permissions.Contains("finance.statistics.read")) return Results.Forbid();
            if (from > to || branchId is < 1) return Results.BadRequest(SystemMessages.Get("MSG101"));

            // Select a cohort by dossier opening date, then use lifetime figures for each dossier.
            // This keeps billed, received and remaining amounts on the same basis.
            var dossiers = await db.TreatmentDossiers.AsNoTracking()
                .Where(x => x.State != "Deleted" && (!branchId.HasValue || x.BranchId == branchId)
                    && (!from.HasValue || x.StartedOn >= from) && (!to.HasValue || x.StartedOn <= to))
                .Select(x => new { x.Id, x.Code, x.PatientId, x.StartedOn, x.State, x.Version }).ToArrayAsync(ct);
            var deletedDossiers = await db.TreatmentDossiers.AsNoTracking()
                .Where(x => x.State == "Deleted" && (!branchId.HasValue || x.BranchId == branchId)
                    && (!from.HasValue || x.StartedOn >= from) && (!to.HasValue || x.StartedOn <= to))
                .Select(x => new { x.Id, x.Code, x.PatientId, x.StartedOn }).ToArrayAsync(ct);
            var deletedIds = deletedDossiers.Select(x => x.Id).ToArray();
            var forfeitedRows = await db.Payments.AsNoTracking()
                .Where(x => x.Kind == PaymentKinds.AdvanceForfeited && deletedIds.Contains(x.DossierId))
                .OrderByDescending(x => x.RecordedAt)
                .Select(x => new { x.Id, x.DossierId, x.PatientId, x.RecordedAt, x.AmountVnd, x.Note })
                .ToArrayAsync(ct);
            var forfeited = forfeitedRows.Sum(x => x.AmountVnd);
            // Purchases are clinic-wide: MATERIAL_PURCHASE has no branch or dossier link.
            // They follow the entered-on date filter, but cannot be attributed to one branch.
            var purchaseRows = await db.MaterialPurchases.AsNoTracking()
                .Where(x => !x.IsDeleted && (!from.HasValue || x.EnteredOn >= from)
                    && (!to.HasValue || x.EnteredOn <= to))
                .OrderByDescending(x => x.EnteredOn).ThenByDescending(x => x.CreatedAt)
                .Select(x => new FinanceMaterialPurchaseEntry(x.Id, x.EnteredOn, x.Material.Name,
                    x.Material.Category.Name, x.Supplier != null ? x.Supplier.Name : null, x.Quantity, x.Unit, x.UnitPriceVnd, x.TotalVnd, x.PaidVnd))
                .ToListAsync(ct);
            var purchaseTotal = purchaseRows.Sum(x => x.TotalVnd);

            // ClinicalActivity currently has no VisitId. A session is therefore the work
            // performed for one dossier on one Vietnam-local calendar date. This avoids
            // waiting for whole-plan settlement, but same-day visits cannot be split.
            var profitDossiers = await db.TreatmentDossiers.AsNoTracking()
                .Where(x => x.State != "Deleted" && x.State != "Cancelled"
                    && (!branchId.HasValue || x.BranchId == branchId)
                    && db.ClinicalActivities.Any(a => a.DossierId == x.Id))
                .Select(x => new { x.Id, x.Code, x.PatientId }).ToArrayAsync(ct);
            var allPatientIds = dossiers.Select(x => x.PatientId)
                .Concat(profitDossiers.Select(x => x.PatientId))
                .Concat(deletedDossiers.Select(x => x.PatientId)).Distinct().ToArray();
            var patients = allPatientIds.Length == 0
                ? new Dictionary<int, (string FullName, string PatientCode)>()
                : (await db.Patients.AsNoTracking().Where(x => allPatientIds.Contains(x.Id))
                    .Select(x => new { x.Id, x.FullName, x.PatientCode }).ToArrayAsync(ct))
                    .ToDictionary(x => x.Id, x => (x.FullName, x.PatientCode));

            var result = new FinanceStatisticsResult
            {
                MaterialPurchaseVnd = purchaseTotal,
                ActualReceivedVnd = forfeited,
                MaterialPurchases = purchaseRows
            };

            var sessions = new Dictionary<(Guid DossierId, DateOnly Date), (long Revenue, long Cost)>();
            foreach (var dossier in profitDossiers)
            {
                // This context reconciles archived receipts, confirmed cash/PayOS payments,
                // and allocations from advances per activity and lab order. Unused deposits
                // do not appear in PaidVnd.
                var payment = await TreatmentPaymentEndpoints.ContextAsync(db, dossier.Id, ct);
                if (payment is null) continue;
                foreach (var line in payment.Lines)
                {
                    var date = DateOnly.FromDateTime(line.PerformedAt.ToOffset(TimeSpan.FromHours(7)).DateTime);
                    if (from.HasValue && date < from.Value || to.HasValue && date > to.Value) continue;
                    var key = (dossier.Id, date);
                    var previous = sessions.GetValueOrDefault(key);
                    sessions[key] = (checked(previous.Revenue + line.PaidVnd), previous.Cost);
                }
                foreach (var lab in payment.LabFees)
                {
                    var date = DateOnly.FromDateTime(lab.PerformedAt.ToOffset(TimeSpan.FromHours(7)).DateTime);
                    if (from.HasValue && date < from.Value || to.HasValue && date > to.Value) continue;
                    var key = (dossier.Id, date);
                    var previous = sessions.GetValueOrDefault(key);
                    sessions[key] = (checked(previous.Revenue + lab.PaidVnd),
                        checked(previous.Cost + lab.TotalFeeVnd));
                }
            }
            var profitByDossier = profitDossiers.ToDictionary(x => x.Id);
            foreach (var (key, amount) in sessions.OrderByDescending(x => x.Key.Date))
            {
                var dossier = profitByDossier[key.DossierId];
                patients.TryGetValue(dossier.PatientId, out var patient);
                var profit = checked(amount.Revenue - amount.Cost);
                result.ProfitVnd = checked(result.ProfitVnd + profit);
                result.TreatmentSessionCount++;
                result.ProfitEntries.Add(new FinanceProfitEntry($"{dossier.Id}:{key.Date:yyyy-MM-dd}",
                    dossier.Id, dossier.Code, dossier.PatientId, patient.FullName ?? "",
                    patient.PatientCode ?? "", key.Date, amount.Revenue, amount.Cost, profit, true));
            }
            // Purchases are a clinic-wide cost and are deducted once, outside session rows.
            result.ProfitVnd = checked(result.ProfitVnd - purchaseTotal);

            var deletedById = deletedDossiers.ToDictionary(x => x.Id);
            foreach (var row in forfeitedRows)
            {
                deletedById.TryGetValue(row.DossierId, out var del);
                var pid = del?.PatientId ?? row.PatientId;
                patients.TryGetValue(pid, out var pt);
                result.ActualPayments.Add(new FinancePaymentEntry(row.Id.ToString(), del?.Id,
                    del?.Code ?? "Đã xóa", pid, pt.FullName ?? "", pt.PatientCode ?? "",
                    row.RecordedAt, "Khách bỏ cọc", string.IsNullOrWhiteSpace(row.Note) ? "Khách không đến, bỏ cọc" : row.Note,
                    row.AmountVnd, false));
            }

            if (dossiers.Length == 0)
            {
                if (purchaseTotal > 0)
                {
                    result.ProfitEntries.Add(new FinanceProfitEntry("material-purchases", null, "Nhập dụng cụ vật liệu",
                        0, "Toàn phòng khám", "", to ?? from ?? DateOnly.FromDateTime(DateTime.UtcNow),
                        0, purchaseTotal, -purchaseTotal, false));
                }
                return Results.Ok(result);
            }
            var ids = dossiers.Select(x => x.Id).ToArray();
            // Every payment of the cohort with what it settled. A PayOS transfer is a payment only once it is confirmed.
            var payments = await db.Payments.AsNoTracking().Include(x => x.Allocations)
                .Where(x => ids.Contains(x.DossierId) && x.Kind != PaymentKinds.AdvanceForfeited)
                .OrderByDescending(x => x.RecordedAt).ThenByDescending(x => x.Id)
                .ToArrayAsync(ct);
            var advanceBalances = await PaymentLedger.AdvanceBalancesAsync(db, ids, ct);
            var received = payments.GroupBy(x => x.DossierId).ToDictionary(g => g.Key, g => new
            {
                // Money received from the patient: payments and deposits (an applied deposit is not new money).
                TreatmentVnd = g.Where(x => x.Kind is PaymentKinds.TreatmentPayment or PaymentKinds.AdvanceReceived).Sum(x => x.AmountVnd),
                // Anything settled on services or lab fees, including deposit shares.
                AllocatedVnd = g.Sum(x => x.Allocations.Sum(a => a.AmountVnd))
                    + g.Where(x => x.Kind == PaymentKinds.AdvanceApplied).Sum(x => x.AmountVnd)
            });

            var rawActivities = await db.ClinicalActivities.AsNoTracking()
                .Where(x => ids.Contains(x.DossierId))
                .ToArrayAsync(ct);
            // Apply latest sheet edit/delete events so finance totals match TreatmentSheet, DossierPaymentModal, and WorkStatistics.
            var activityEvents = await db.TreatmentEvents.AsNoTracking()
                .Where(e => ids.Contains(e.DossierId) &&
                    (e.Kind == "SheetActivityEdited" || e.Kind == "SheetActivityDeleted"))
                .OrderBy(e => e.DossierVersion)
                .ToArrayAsync(ct);
            var activityOverrides = new Dictionary<Guid, ActivityDto>();
            foreach (var ev in activityEvents)
            {
                if (JsonSerializer.Deserialize<ActivitySheetSnapshot>(ev.PayloadJson, SnapshotJson) is { } snap)
                    activityOverrides[snap.ActivityId] = snap.Activity;
            }
            var resolvedActivities = rawActivities
                .Select(x => activityOverrides.TryGetValue(x.Id, out var o) ? o : ActivityDto.From(x))
                .ToArray();
            var activities = resolvedActivities.Where(x => !x.SheetDeleted).ToArray();
            var postedIds = activities.Select(x => x.Id).ToArray();
            var labs = postedIds.Length == 0
                ? []
                : await (
                    from x in db.LabOrders.AsNoTracking()
                    join a in db.ClinicalActivities.AsNoTracking() on x.ActivityId equals a.Id
                    where ids.Contains(a.DossierId) && postedIds.Contains(x.ActivityId) && x.TotalFeeVnd > 0
                    select new { x.Id, a.DossierId, x.WorkName, x.TotalFeeVnd }
                ).ToArrayAsync(ct);

            // Per-activity and per-labo paid totals, matching TreatmentPaymentEndpoints.ContextAsync and WorkStatisticsService.
            var paidByActivity = await PaymentLedger.PaidByActivityAsync(db, ids, ct);
            var paidByLabOrder = labs.Length == 0 ? [] : await PaymentLedger.PaidByLabOrderAsync(db, ids, ct);

            var activityNames = resolvedActivities.ToDictionary(x => x.Id, x => x.ServiceNameSnapshot ?? "Dịch vụ điều trị");
            var labNames = labs.ToDictionary(x => x.Id, x => $"Labo: {x.WorkName}");
            var dossierById = dossiers.ToDictionary(x => x.Id);

            foreach (var entry in payments)
            {
                if (!dossierById.TryGetValue(entry.DossierId, out var d)) continue;
                patients.TryGetValue(d.PatientId, out var pt);
                var methodText = entry.Method == PaymentMethods.Transfer ? "Chuyển khoản" : "Tiền mặt";
                if (entry.Source == PaymentSources.Legacy)
                {
                    // Payments of the finance tables removed in 11/2026 keep their old row ids and labels.
                    if (entry.Kind == PaymentKinds.TreatmentPayment)
                        result.ActualPayments.Add(new FinancePaymentEntry($"legacy-{entry.Id}", d.Id, d.Code,
                            d.PatientId, pt.FullName ?? "", pt.PatientCode ?? "", entry.RecordedAt,
                            methodText, "Thanh toán dịch vụ điều trị", entry.AmountVnd, true));
                    else if (entry.Kind == PaymentKinds.AdvanceReceived)
                    {
                        result.ActualPayments.Add(new FinancePaymentEntry($"legacy-adv-{entry.Id}", d.Id, d.Code,
                            d.PatientId, pt.FullName ?? "", pt.PatientCode ?? "", entry.RecordedAt,
                            $"Tiền cọc ({methodText.ToLowerInvariant()})", "Nhận tiền cọc", entry.AmountVnd, true));
                        result.AdvanceEntries.Add(new FinancePaymentEntry($"legacy-adv-{entry.Id}", d.Id, d.Code,
                            d.PatientId, pt.FullName ?? "", pt.PatientCode ?? "", entry.RecordedAt,
                            $"Tiền cọc ({methodText.ToLowerInvariant()})", "Nhận tiền cọc", entry.AmountVnd, true));
                    }
                    else if (entry.Kind == PaymentKinds.AdvanceApplied)
                        result.AdvanceEntries.Add(new FinancePaymentEntry($"legacy-app-{entry.Id}", d.Id, d.Code,
                            d.PatientId, pt.FullName ?? "", pt.PatientCode ?? "", entry.RecordedAt,
                            "Dùng cọc thanh toán", "Phân bổ tiền cọc", -entry.AmountVnd, true));
                    continue;
                }
                var lineNames = entry.Allocations.Select(a =>
                        a.ActivityId is { } activityId ? activityNames.GetValueOrDefault(activityId)
                        : labNames.GetValueOrDefault(a.LabOrderId!.Value))
                    .OfType<string>().Distinct().ToArray();
                var detailText = lineNames.Length > 0 ? string.Join(", ", lineNames) : "Thanh toán điều trị";
                var labTotal = entry.Allocations.Where(a => a.LabOrderId != null).Sum(a => a.AmountVnd);
                if (entry.Kind == PaymentKinds.TreatmentPayment)
                {
                    result.ActualPayments.Add(new FinancePaymentEntry(entry.Id.ToString(), d.Id, d.Code,
                        d.PatientId, pt.FullName ?? "", pt.PatientCode ?? "", entry.RecordedAt,
                        methodText, detailText, entry.AmountVnd, true));
                }
                else if (entry.Kind == PaymentKinds.AdvanceReceived)
                {
                    var methodLabel = entry.Method == PaymentMethods.Cash ? "Tiền cọc (tiền mặt)" : "Tiền cọc (chuyển khoản)";
                    result.ActualPayments.Add(new FinancePaymentEntry(entry.Id.ToString(), d.Id, d.Code,
                        d.PatientId, pt.FullName ?? "", pt.PatientCode ?? "", entry.RecordedAt, methodLabel,
                        labTotal > 0 ? $"Nhận tiền cọc (ưu tiên labo: {detailText})" : "Nhận tiền cọc",
                        entry.AmountVnd, true));
                    result.AdvanceEntries.Add(new FinancePaymentEntry(entry.Id.ToString(), d.Id, d.Code,
                        d.PatientId, pt.FullName ?? "", pt.PatientCode ?? "", entry.RecordedAt, methodLabel,
                        "Nhận tiền cọc", entry.AmountVnd, true));
                    if (labTotal > 0)
                        result.AdvanceEntries.Add(new FinancePaymentEntry($"{entry.Id}-lab", d.Id, d.Code,
                            d.PatientId, pt.FullName ?? "", pt.PatientCode ?? "", entry.RecordedAt, "Khấu trừ cọc cho Labo",
                            detailText, -labTotal, true));
                }
                else if (entry.Kind == PaymentKinds.AdvanceApplied)
                {
                    result.AdvanceEntries.Add(new FinancePaymentEntry(entry.Id.ToString(), d.Id, d.Code,
                        d.PatientId, pt.FullName ?? "", pt.PatientCode ?? "", entry.RecordedAt,
                        "Dùng cọc thanh toán", detailText, -entry.AmountVnd, true));
                }
            }

            foreach (var dossier in dossiers)
            {
                var dossierActivities = activities.Where(x => x.DossierId == dossier.Id).ToArray();
                var dossierLabs = labs.Where(x => x.DossierId == dossier.Id).ToArray();
                long posted = 0;
                long activityPaid = 0;
                foreach (var a in dossierActivities)
                {
                    var gross = checked((long)Math.Round(a.Quantity * a.PriceSnapshotVnd, MidpointRounding.AwayFromZero));
                    var cost = Math.Max(0, gross - Math.Min(gross, a.DiscountSnapshotVnd));
                    var linePaid = Math.Clamp(paidByActivity.GetValueOrDefault(a.Id), 0, cost);
                    posted = checked(posted + cost);
                    activityPaid = checked(activityPaid + linePaid);
                }
                long labCost = 0;
                long labPaid = 0;
                foreach (var l in dossierLabs)
                {
                    var lPaid = Math.Clamp(paidByLabOrder.GetValueOrDefault(l.Id), 0, l.TotalFeeVnd);
                    labCost = checked(labCost + l.TotalFeeVnd);
                    labPaid = checked(labPaid + lPaid);
                }
                var originalBilled = checked(posted + labCost);
                var paidVnd = checked(activityPaid + labPaid);
                var payment = received.GetValueOrDefault(dossier.Id);
                var advanceReceived = advanceBalances.GetValueOrDefault(dossier.Id);
                var treatmentReceived = payment?.TreatmentVnd ?? 0;
                var allocated = payment?.AllocatedVnd ?? 0;
                // A cancelled sheet keeps its collected payments, but the unpaid part is written off.
                var billed = dossier.State == "Cancelled" ? Math.Min(originalBilled, paidVnd) : originalBilled;
                var due = dossier.State == "Cancelled" ? 0 : Math.Max(0, billed - paidVnd);
                result.ServiceAmountVnd = checked(result.ServiceAmountVnd + billed);
                result.ActualReceivedVnd = checked(result.ActualReceivedVnd + treatmentReceived);
                result.AdvanceReceivedVnd = checked(result.AdvanceReceivedVnd + advanceReceived);
                result.RemainingReceivableVnd = checked(result.RemainingReceivableVnd + due);
                patients.TryGetValue(dossier.PatientId, out var patient);
                if (billed > 0)
                {
                    result.ServiceDossiers.Add(new FinanceServiceDossier(dossier.Id, dossier.Code,
                        dossier.PatientId, patient.FullName ?? "", patient.PatientCode ?? "",
                        dossier.StartedOn, billed, Math.Min(billed, paidVnd), due, dossier.State));
                }
                var canForfeitDeposit = dossier.State == "Open" && posted == 0 && labCost == 0 && allocated == 0
                    && treatmentReceived == advanceReceived && advanceReceived > 0;
                if (due > 0 || canForfeitDeposit)
                {
                    result.OutstandingDossiers.Add(new FinanceOutstandingDossier(dossier.Id, dossier.Code,
                        dossier.PatientId, patient.FullName ?? "", patient.PatientCode ?? "",
                        dossier.StartedOn, billed, Math.Min(billed, paidVnd), due, dossier.Version,
                        canForfeitDeposit));
                }
            }
            if (purchaseTotal > 0)
            {
                result.ProfitEntries.Add(new FinanceProfitEntry("material-purchases", null, "Nhập dụng cụ vật liệu",
                    0, "Toàn phòng khám", "", to ?? from ?? DateOnly.FromDateTime(DateTime.UtcNow),
                    0, purchaseTotal, -purchaseTotal, false));
            }
            result.ServiceDossiers = result.ServiceDossiers.OrderByDescending(x => x.StartedOn)
                .ThenBy(x => x.DossierCode).ToList();
            result.ActualPayments = result.ActualPayments.OrderByDescending(x => x.PaidAt).ToList();
            result.AdvanceEntries = result.AdvanceEntries.OrderByDescending(x => x.PaidAt).ToList();
            result.OutstandingDossiers = result.OutstandingDossiers.OrderByDescending(x => x.StartedOn)
                .ThenBy(x => x.DossierCode).ToList();
            return Results.Ok(result);
        }).RequireAuthorization().WithTags("Finance statistics");
    }
}

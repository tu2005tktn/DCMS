using System.Text.Json;
using DCMS.Application.Common;
using DCMS.Application.Features.Authentication;
using DCMS.Application.Features.Finance;
using DCMS.Application.Features.Treatment;
using DCMS.Domain.Common;
using DCMS.Domain.Features.Finance;
using DCMS.Domain.Features.Treatment;
using DCMS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DCMS.Infrastructure.Features.Finance;

/// <summary>
/// Finance statistics screen. One request is built in this order:
/// 1. load the dossiers, forfeited deposits, material purchases and patient names of the period;
/// 2. profit per treatment session (revenue minus lab cost, then minus material purchases);
/// 3. forfeited deposits of deleted dossiers;
/// 4. per dossier: payment and deposit entries, billed / paid / due totals;
/// 5. a clinic-wide material purchase line in the profit table, then sort every list.
/// </summary>
public sealed class FinanceStatisticsService(DcmsDbContext db) : IFinanceStatisticsService
{
    private static readonly JsonSerializerOptions SnapshotJson = new(JsonSerializerDefaults.Web);

    private sealed record ActivitySheetSnapshot(Guid ActivityId, int SheetVersion, ActivityDto Activity);

    private sealed record Period(DateOnly? From, DateOnly? To, int? BranchId)
    {
        public bool Contains(DateOnly date) => FinanceStatisticsRules.InPeriod(date, From, To);
    }

    private sealed record DossierRow(Guid Id, string Code, int PatientId, DateOnly StartedOn, string State, int Version);
    private sealed record ForfeitedRow(Guid Id, Guid DossierId, int PatientId, DateTimeOffset RecordedAt, long AmountVnd, string? Note);
    private sealed record LabRow(Guid Id, Guid DossierId, string WorkName, long TotalFeeVnd);
    private sealed record Received(long TreatmentVnd, long AllocatedVnd);

    /// <summary>Everything the per-dossier totals need, loaded once for all dossiers of the period.</summary>
    private sealed record DossierLedger(ActivityDto[] Activities, LabRow[] Labs,
        Dictionary<Guid, long> PaidByActivity, Dictionary<Guid, long> PaidByLabOrder,
        Dictionary<Guid, Received> Received, Dictionary<Guid, long> AdvanceBalances);

    private sealed class PatientNames(Dictionary<int, (string FullName, string PatientCode)> rows)
    {
        public (string FullName, string PatientCode) Of(int patientId)
        {
            rows.TryGetValue(patientId, out var patient);
            return (patient.FullName ?? "", patient.PatientCode ?? "");
        }
    }

    public async Task<FinanceStatisticsResult> GetAsync(CurrentUser? user, DateOnly? from, DateOnly? to,
        int? branchId, CancellationToken ct)
    {
        // finance.statistics.read defaults to the owner only; an access group may grant it to anyone.
        if (user is null || !user.Permissions.Contains("finance.statistics.read"))
            throw new BusinessException(403, SystemMessages.Get("MSG05"));
        if (!FinanceStatisticsRules.QueryValid(from, to, branchId))
            throw new BusinessException(400, SystemMessages.Get("MSG101"));

        var period = new Period(from, to, branchId);
        var dossiers = await DossiersAsync(period, deleted: false, ct);
        var deletedDossiers = await DossiersAsync(period, deleted: true, ct);
        var forfeitedRows = await ForfeitedDepositsAsync(deletedDossiers, ct);
        var purchaseRows = await MaterialPurchasesAsync(period, ct);
        var purchaseTotal = purchaseRows.Sum(x => x.TotalVnd);
        var profitDossiers = await ProfitDossiersAsync(period, ct);
        var patients = await PatientNamesAsync(dossiers.Concat(profitDossiers).Concat(deletedDossiers), ct);

        var result = new FinanceStatisticsResult
        {
            MaterialPurchaseVnd = purchaseTotal,
            ActualReceivedVnd = forfeitedRows.Sum(x => x.AmountVnd),
            MaterialPurchases = purchaseRows
        };

        await AddProfitSessionsAsync(result, profitDossiers, patients, period, ct);
        result.ProfitVnd = checked(result.ProfitVnd - purchaseTotal);
        AddForfeitedDeposits(result, forfeitedRows, deletedDossiers, patients);
        if (dossiers.Length > 0) await AddDossierFinanceAsync(result, dossiers, patients, ct);
        if (purchaseTotal > 0)
        {
            result.ProfitEntries.Add(new FinanceProfitEntry("material-purchases", null, "Nhập dụng cụ vật liệu",
                0, "Toàn phòng khám", "", to ?? from ?? DateOnly.FromDateTime(DateTime.UtcNow),
                0, purchaseTotal, -purchaseTotal, false));
        }
        SortLists(result);
        return result;
    }

    // ---- 1. Loading ----------------------------------------------------------------------------------------

    private Task<DossierRow[]> DossiersAsync(Period period, bool deleted, CancellationToken ct)
    {
        var query = db.TreatmentDossiers.AsNoTracking();
        query = deleted ? query.Where(x => x.State == TreatmentDossierStates.Deleted) : query.Where(x => x.State != TreatmentDossierStates.Deleted);
        return query
            .Where(x => (!period.BranchId.HasValue || x.BranchId == period.BranchId)
                && (!period.From.HasValue || x.StartedOn >= period.From) && (!period.To.HasValue || x.StartedOn <= period.To))
            .Select(x => new DossierRow(x.Id, x.Code, x.PatientId, x.StartedOn, x.State, x.Version))
            .ToArrayAsync(ct);
    }

    private Task<ForfeitedRow[]> ForfeitedDepositsAsync(DossierRow[] deletedDossiers, CancellationToken ct)
    {
        var deletedIds = deletedDossiers.Select(x => x.Id).ToArray();
        return db.Payments.AsNoTracking()
            .Where(x => x.Kind == PaymentKinds.AdvanceForfeited && deletedIds.Contains(x.DossierId))
            .OrderByDescending(x => x.RecordedAt)
            .Select(x => new ForfeitedRow(x.Id, x.DossierId, x.PatientId, x.RecordedAt, x.AmountVnd, x.Note))
            .ToArrayAsync(ct);
    }

    // Purchases are clinic-wide: MATERIAL_PURCHASE has no branch or dossier link.
    private Task<List<FinanceMaterialPurchaseEntry>> MaterialPurchasesAsync(Period period, CancellationToken ct) =>
        db.MaterialPurchases.AsNoTracking()
            .Where(x => !x.IsDeleted && (!period.From.HasValue || x.EnteredOn >= period.From)
                && (!period.To.HasValue || x.EnteredOn <= period.To))
            .OrderByDescending(x => x.EnteredOn).ThenByDescending(x => x.CreatedAt)
            .Select(x => new FinanceMaterialPurchaseEntry(x.Id, x.EnteredOn, x.Material.Name,
                x.Material.Category.Name, x.Supplier != null ? x.Supplier.Name : null,
                x.Quantity, x.Unit, x.UnitPriceVnd, x.TotalVnd, x.PaidVnd))
            .ToListAsync(ct);

    // Dossiers with at least one clinical activity; the period filters their sessions, not their start date.
    private Task<DossierRow[]> ProfitDossiersAsync(Period period, CancellationToken ct) =>
        db.TreatmentDossiers.AsNoTracking()
            .Where(x => x.State != TreatmentDossierStates.Deleted && x.State != TreatmentDossierStates.Cancelled
                && (!period.BranchId.HasValue || x.BranchId == period.BranchId)
                && db.ClinicalActivities.Any(a => a.DossierId == x.Id))
            .Select(x => new DossierRow(x.Id, x.Code, x.PatientId, x.StartedOn, x.State, x.Version))
            .ToArrayAsync(ct);

    private async Task<PatientNames> PatientNamesAsync(IEnumerable<DossierRow> dossiers, CancellationToken ct)
    {
        var ids = dossiers.Select(x => x.PatientId).Distinct().ToArray();
        if (ids.Length == 0) return new PatientNames([]);
        var rows = await db.Patients.AsNoTracking().Where(x => ids.Contains(x.Id))
            .Select(x => new { x.Id, x.FullName, x.PatientCode }).ToArrayAsync(ct);
        return new PatientNames(rows.ToDictionary(x => x.Id, x => (x.FullName, x.PatientCode)));
    }

    // Visible sheet rows: the latest edit/delete snapshot of an activity wins over the stored row.
    private async Task<ActivityDto[]> ResolvedActivitiesAsync(Guid[] dossierIds, CancellationToken ct)
    {
        var rawActivities = await db.ClinicalActivities.AsNoTracking()
            .Where(x => dossierIds.Contains(x.DossierId))
            .ToArrayAsync(ct);
        var activityEvents = await db.TreatmentEvents.AsNoTracking()
            .Where(e => dossierIds.Contains(e.DossierId) &&
                (e.Kind == "SheetActivityEdited" || e.Kind == "SheetActivityDeleted"))
            .OrderBy(e => e.DossierVersion)
            .ToArrayAsync(ct);
        var overrides = new Dictionary<Guid, ActivityDto>();
        foreach (var ev in activityEvents)
        {
            if (JsonSerializer.Deserialize<ActivitySheetSnapshot>(ev.PayloadJson, SnapshotJson) is { } snap)
                overrides[snap.ActivityId] = snap.Activity;
        }
        return rawActivities
            .Select(x => overrides.TryGetValue(x.Id, out var o) ? o : ActivityDto.From(x))
            .ToArray();
    }

    private async Task<LabRow[]> LabFeesAsync(Guid[] dossierIds, ActivityDto[] postedActivities, CancellationToken ct)
    {
        var postedIds = postedActivities.Select(x => x.Id).ToArray();
        if (postedIds.Length == 0) return [];
        return await (
            from x in db.LabOrders.AsNoTracking()
            join a in db.ClinicalActivities.AsNoTracking() on x.ActivityId equals a.Id
            where dossierIds.Contains(a.DossierId) && postedIds.Contains(x.ActivityId) && x.TotalFeeVnd > 0
            select new LabRow(x.Id, a.DossierId, x.WorkName, x.TotalFeeVnd)
        ).ToArrayAsync(ct);
    }

    // ---- 2. Profit per treatment session -------------------------------------------------------------------

    private async Task AddProfitSessionsAsync(FinanceStatisticsResult result, DossierRow[] profitDossiers,
        PatientNames patients, Period period, CancellationToken ct)
    {
        // One session = one dossier on one clinic day.
        var sessions = new Dictionary<(Guid DossierId, DateOnly Date), (long Revenue, long Cost)>();
        void Add(Guid dossierId, DateTimeOffset performedAt, long revenue, long cost)
        {
            var date = ClinicTime.DateOf(performedAt);
            if (!period.Contains(date)) return;
            var previous = sessions.GetValueOrDefault((dossierId, date));
            sessions[(dossierId, date)] = (checked(previous.Revenue + revenue), checked(previous.Cost + cost));
        }

        foreach (var dossier in profitDossiers)
        {
            var payment = await TreatmentPaymentService.ContextAsync(db, dossier.Id, ct);
            if (payment is null) continue;
            foreach (var line in payment.Lines) Add(dossier.Id, line.PerformedAt, line.PaidVnd, 0);
            foreach (var lab in payment.LabFees) Add(dossier.Id, lab.PerformedAt, lab.PaidVnd, lab.TotalFeeVnd);
        }

        var profitByDossier = profitDossiers.ToDictionary(x => x.Id);
        foreach (var (key, amount) in sessions.OrderByDescending(x => x.Key.Date))
        {
            var dossier = profitByDossier[key.DossierId];
            var patient = patients.Of(dossier.PatientId);
            var profit = checked(amount.Revenue - amount.Cost);
            result.ProfitVnd = checked(result.ProfitVnd + profit);
            result.TreatmentSessionCount++;
            result.ProfitEntries.Add(new FinanceProfitEntry($"{dossier.Id}:{key.Date:yyyy-MM-dd}",
                dossier.Id, dossier.Code, dossier.PatientId, patient.FullName, patient.PatientCode,
                key.Date, amount.Revenue, amount.Cost, profit, true));
        }
    }

    // ---- 3. Forfeited deposits -----------------------------------------------------------------------------

    private static void AddForfeitedDeposits(FinanceStatisticsResult result, ForfeitedRow[] forfeitedRows,
        DossierRow[] deletedDossiers, PatientNames patients)
    {
        var deletedById = deletedDossiers.ToDictionary(x => x.Id);
        foreach (var row in forfeitedRows)
        {
            deletedById.TryGetValue(row.DossierId, out var deleted);
            var patientId = deleted?.PatientId ?? row.PatientId;
            var patient = patients.Of(patientId);
            result.ActualPayments.Add(new FinancePaymentEntry(row.Id.ToString(), deleted?.Id,
                deleted?.Code ?? "Đã xóa", patientId, patient.FullName, patient.PatientCode,
                row.RecordedAt, "Khách bỏ cọc",
                string.IsNullOrWhiteSpace(row.Note) ? "Khách không đến, bỏ cọc" : row.Note,
                row.AmountVnd, false));
        }
    }

    // ---- 4. Per dossier: payments, deposits and totals -----------------------------------------------------

    private async Task AddDossierFinanceAsync(FinanceStatisticsResult result, DossierRow[] dossiers,
        PatientNames patients, CancellationToken ct)
    {
        var ids = dossiers.Select(x => x.Id).ToArray();
        var payments = await db.Payments.AsNoTracking().Include(x => x.Allocations)
            .Where(x => ids.Contains(x.DossierId) && x.Kind != PaymentKinds.AdvanceForfeited)
            .OrderByDescending(x => x.RecordedAt).ThenByDescending(x => x.Id)
            .ToArrayAsync(ct);
        var advanceBalances = await PaymentLedger.AdvanceBalancesAsync(db, ids, ct);
        var received = payments.GroupBy(x => x.DossierId).ToDictionary(g => g.Key, g => new Received(
            TreatmentVnd: g.Where(x => x.Kind is PaymentKinds.TreatmentPayment or PaymentKinds.AdvanceReceived).Sum(x => x.AmountVnd),
            AllocatedVnd: g.Sum(x => x.Allocations.Sum(a => a.AmountVnd))
                + g.Where(x => x.Kind == PaymentKinds.AdvanceApplied).Sum(x => x.AmountVnd)));

        var resolvedActivities = await ResolvedActivitiesAsync(ids, ct);
        var activities = resolvedActivities.Where(x => !x.SheetDeleted).ToArray();
        var labs = await LabFeesAsync(ids, activities, ct);
        var paidByActivity = await PaymentLedger.PaidByActivityAsync(db, ids, ct);
        var paidByLabOrder = labs.Length == 0 ? [] : await PaymentLedger.PaidByLabOrderAsync(db, ids, ct);

        var activityNames = resolvedActivities.ToDictionary(x => x.Id, x => x.ServiceNameSnapshot ?? "Dịch vụ điều trị");
        var labNames = labs.ToDictionary(x => x.Id, x => $"Labo: {x.WorkName}");
        var dossierById = dossiers.ToDictionary(x => x.Id);

        foreach (var entry in payments)
        {
            if (!dossierById.TryGetValue(entry.DossierId, out var dossier)) continue;
            AddPaymentEntries(result, entry, dossier, patients.Of(dossier.PatientId), activityNames, labNames);
        }

        var ledger = new DossierLedger(activities, labs, paidByActivity, paidByLabOrder, received, advanceBalances);
        foreach (var dossier in dossiers)
            AddDossierTotals(result, dossier, patients.Of(dossier.PatientId), ledger);
    }

    private static void AddPaymentEntries(FinanceStatisticsResult result, Payment entry, DossierRow dossier,
        (string FullName, string PatientCode) patient, Dictionary<Guid, string> activityNames, Dictionary<Guid, string> labNames)
    {
        FinancePaymentEntry Row(string id, string method, string detail, long amount) =>
            new(id, dossier.Id, dossier.Code, dossier.PatientId, patient.FullName, patient.PatientCode,
                entry.RecordedAt, method, detail, amount, true);

        var methodText = entry.Method == PaymentMethods.Transfer ? "Chuyển khoản" : "Tiền mặt";

        // Imported payments carry no allocation detail.
        if (entry.Source == PaymentSources.Legacy)
        {
            var depositText = $"Tiền cọc ({methodText.ToLowerInvariant()})";
            if (entry.Kind == PaymentKinds.TreatmentPayment)
                result.ActualPayments.Add(Row($"legacy-{entry.Id}", methodText, "Thanh toán dịch vụ điều trị", entry.AmountVnd));
            else if (entry.Kind == PaymentKinds.AdvanceReceived)
            {
                result.ActualPayments.Add(Row($"legacy-adv-{entry.Id}", depositText, "Nhận tiền cọc", entry.AmountVnd));
                result.AdvanceEntries.Add(Row($"legacy-adv-{entry.Id}", depositText, "Nhận tiền cọc", entry.AmountVnd));
            }
            else if (entry.Kind == PaymentKinds.AdvanceApplied)
                result.AdvanceEntries.Add(Row($"legacy-app-{entry.Id}", "Dùng cọc thanh toán", "Phân bổ tiền cọc", -entry.AmountVnd));
            return;
        }

        var lineNames = entry.Allocations.Select(a =>
                a.ActivityId is { } activityId ? activityNames.GetValueOrDefault(activityId)
                : labNames.GetValueOrDefault(a.LabOrderId!.Value))
            .OfType<string>().Distinct().ToArray();
        var detailText = lineNames.Length > 0 ? string.Join(", ", lineNames) : "Thanh toán điều trị";
        var labTotal = entry.Allocations.Where(a => a.LabOrderId != null).Sum(a => a.AmountVnd);

        if (entry.Kind == PaymentKinds.TreatmentPayment)
            result.ActualPayments.Add(Row(entry.Id.ToString(), methodText, detailText, entry.AmountVnd));
        else if (entry.Kind == PaymentKinds.AdvanceReceived)
        {
            var methodLabel = entry.Method == PaymentMethods.Cash ? "Tiền cọc (tiền mặt)" : "Tiền cọc (chuyển khoản)";
            result.ActualPayments.Add(Row(entry.Id.ToString(), methodLabel,
                labTotal > 0 ? $"Nhận tiền cọc (ưu tiên labo: {detailText})" : "Nhận tiền cọc", entry.AmountVnd));
            result.AdvanceEntries.Add(Row(entry.Id.ToString(), methodLabel, "Nhận tiền cọc", entry.AmountVnd));
            if (labTotal > 0)
                result.AdvanceEntries.Add(Row($"{entry.Id}-lab", "Khấu trừ cọc cho Labo", detailText, -labTotal));
        }
        else if (entry.Kind == PaymentKinds.AdvanceApplied)
            result.AdvanceEntries.Add(Row(entry.Id.ToString(), "Dùng cọc thanh toán", detailText, -entry.AmountVnd));
    }

    private static void AddDossierTotals(FinanceStatisticsResult result, DossierRow dossier,
        (string FullName, string PatientCode) patient, DossierLedger ledger)
    {
        long posted = 0;
        long activityPaid = 0;
        foreach (var a in ledger.Activities.Where(x => x.DossierId == dossier.Id))
        {
            var cost = PaymentRules.ActivityPriceVnd(a.Quantity, a.PriceSnapshotVnd, a.DiscountSnapshotVnd);
            var linePaid = FinanceStatisticsRules.PaidWithin(ledger.PaidByActivity.GetValueOrDefault(a.Id), cost);
            posted = checked(posted + cost);
            activityPaid = checked(activityPaid + linePaid);
        }
        long labCost = 0;
        long labPaid = 0;
        foreach (var l in ledger.Labs.Where(x => x.DossierId == dossier.Id))
        {
            var lPaid = FinanceStatisticsRules.PaidWithin(ledger.PaidByLabOrder.GetValueOrDefault(l.Id), l.TotalFeeVnd);
            labCost = checked(labCost + l.TotalFeeVnd);
            labPaid = checked(labPaid + lPaid);
        }

        var originalBilled = checked(posted + labCost);
        var paidVnd = checked(activityPaid + labPaid);
        var payment = ledger.Received.GetValueOrDefault(dossier.Id);
        var advanceReceived = ledger.AdvanceBalances.GetValueOrDefault(dossier.Id);
        var treatmentReceived = payment?.TreatmentVnd ?? 0;
        var allocated = payment?.AllocatedVnd ?? 0;
        var (billed, due) = FinanceStatisticsRules.Totals(dossier.State, originalBilled, paidVnd);

        result.ServiceAmountVnd = checked(result.ServiceAmountVnd + billed);
        result.ActualReceivedVnd = checked(result.ActualReceivedVnd + treatmentReceived);
        result.AdvanceReceivedVnd = checked(result.AdvanceReceivedVnd + advanceReceived);
        result.RemainingReceivableVnd = checked(result.RemainingReceivableVnd + due);

        if (billed > 0)
        {
            result.ServiceDossiers.Add(new FinanceServiceDossier(dossier.Id, dossier.Code,
                dossier.PatientId, patient.FullName, patient.PatientCode,
                dossier.StartedOn, billed, Math.Min(billed, paidVnd), due, dossier.State));
        }
        var canForfeitDeposit = FinanceStatisticsRules.CanForfeitDeposit(dossier.State, posted, labCost, allocated,
            treatmentReceived, advanceReceived);
        if (due > 0 || canForfeitDeposit)
        {
            result.OutstandingDossiers.Add(new FinanceOutstandingDossier(dossier.Id, dossier.Code,
                dossier.PatientId, patient.FullName, patient.PatientCode,
                dossier.StartedOn, billed, Math.Min(billed, paidVnd), due, dossier.Version,
                canForfeitDeposit));
        }
    }

    // ---- 5. Ordering ---------------------------------------------------------------------------------------

    private static void SortLists(FinanceStatisticsResult result)
    {
        result.ServiceDossiers = result.ServiceDossiers.OrderByDescending(x => x.StartedOn)
            .ThenBy(x => x.DossierCode).ToList();
        result.ActualPayments = result.ActualPayments.OrderByDescending(x => x.PaidAt).ToList();
        result.AdvanceEntries = result.AdvanceEntries.OrderByDescending(x => x.PaidAt).ToList();
        result.OutstandingDossiers = result.OutstandingDossiers.OrderByDescending(x => x.StartedOn)
            .ThenBy(x => x.DossierCode).ToList();
    }
}

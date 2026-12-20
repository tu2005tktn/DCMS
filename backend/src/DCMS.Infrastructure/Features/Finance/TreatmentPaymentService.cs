using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DCMS.Application.Common;
using DCMS.Application.Features.Authentication;
using DCMS.Application.Features.Finance;
using DCMS.Application.Features.SystemSettings;
using DCMS.Application.Features.Treatment;
using DCMS.Domain.Common;
using DCMS.Domain.Features.Accounts;
using DCMS.Domain.Features.Finance;
using DCMS.Domain.Features.Treatment;
using DCMS.Infrastructure.Features.Treatment;
using DCMS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DCMS.Infrastructure.Features.Finance;

public sealed class TreatmentPaymentService(DcmsDbContext db, ISettingsAccess access) : ITreatmentPaymentService
{
    internal const string CancelDossierCommand = "PaymentCancelDossier";
    internal static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    // The owner, or staff in an access group holding the grant (ALL-SCREENS-DYNAMIC-PERMISSIONS 19/11/2026);
    // unassigned staff keep the owner-only behavior.
    internal static bool HasPermission(CurrentUser? user, string permission = "finance.payments.create") =>
        user is not null
        && (user.EffectiveRoles.Contains(AccountRoles.ClinicOwner)
            || (user.AccessAssigned && user.Permissions.Contains(permission)));

    private static BusinessException Forbidden() => new(403, SystemMessages.Get("MSG05"));
    private static BusinessException Bad(string code) => new(400, SystemMessages.Get(code));
    private static BusinessException Conflict(string code) => new(409, SystemMessages.Get(code));

    public async Task<TreatmentPaymentContext?> GetContextAsync(CurrentUser? user, Guid dossierId, CancellationToken ct)
    {
        if (!HasPermission(user, "finance.read")) throw Forbidden();
        return await ContextAsync(db, dossierId, ct);
    }

    public async Task<TreatmentPaymentContext?> RecordCashPaymentAsync(CurrentUser? user, Guid dossierId,
        RecordTreatmentCashPayment request, CancellationToken ct)
    {
        if (!HasPermission(user)) throw Forbidden();
        var today = VietnamToday();
        var labLines = request.LabLines?.ToArray() ?? [];
        if (request.RequestKey == Guid.Empty || request.PaidOn > today
            || !PaymentRules.LinesValid(ServiceLines(request.Lines), LabPaymentLines(labLines)))
            throw Bad("MSG93");
        var total = PaymentRules.TotalVnd(ServiceLines(request.Lines), LabPaymentLines(labLines)) ?? throw Bad("MSG94");
        if (total > PaymentRules.MaxAmountVnd) throw Bad("MSG95");

        var actor = user!.Id;
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await LockDossierAsync(db, dossierId, ct);
        var current = await ContextAsync(db, dossierId, ct);
        if (current is null) return null;

        var existing = await FindByRequestKeyAsync(db, request.RequestKey, ct);
        if (existing is not null)
        {
            if (existing.DossierId != dossierId) throw Conflict("MSG113");
            if (existing.Kind != PaymentKinds.TreatmentPayment || existing.Method != PaymentMethods.Cash
                || existing.PaidOn != request.PaidOn || !SameAllocations(existing, request.Lines, labLines))
                throw Conflict("MSG114");
            await transaction.CommitAsync(ct);
            return current;
        }

        if (PaymentRules.MustUseAdvanceFirst(current.AdvanceReceivedVnd)) throw Conflict("MSG122");
        foreach (var line in request.Lines)
        {
            var service = current.Lines.SingleOrDefault(x => x.ActivityId == line.ActivityId);
            if (service is null || line.AmountVnd > service.DueVnd)
                throw Conflict("MSG102");
        }
        if (!ValidateLabPayment(current, request.Lines, labLines)) throw Conflict("MSG104");

        db.Payments.Add(new Payment
        {
            Id = request.RequestKey, RequestKey = request.RequestKey, DossierId = dossierId,
            PatientId = current.PatientId, BranchId = current.BranchId,
            Kind = PaymentKinds.TreatmentPayment, Method = PaymentMethods.Cash, AmountVnd = total,
            PaidOn = request.PaidOn, RecordedAt = DateTimeOffset.UtcNow, ActorId = actor,
            ReceiptNo = await PaymentLedger.NextReceiptNoAsync(db, current.BranchId, ct),
            Allocations = Allocations(request.Lines, labLines)
        });
        if (!await TrySaveAsync(db, ct)) throw Conflict("MSG113");
        var updated = await ContextAsync(db, dossierId, ct);
        await transaction.CommitAsync(ct);
        return updated;
    }

    public async Task<TreatmentPaymentContext?> ApplyAdvanceAsync(CurrentUser? user, Guid dossierId,
        ApplyTreatmentAdvance request, CancellationToken ct)
    {
        if (!HasPermission(user)) throw Forbidden();
        var labLines = request.LabLines?.OrderBy(x => x.LabOrderId).ToArray() ?? [];
        var lines = request.Lines.OrderBy(x => x.ActivityId).ToArray();
        if (request.RequestKey == Guid.Empty || !PaymentRules.LinesValid(ServiceLines(lines), LabPaymentLines(labLines)))
            throw Bad("MSG97");
        var total = PaymentRules.TotalVnd(ServiceLines(lines), LabPaymentLines(labLines)) ?? throw Bad("MSG94");
        if (total > PaymentRules.MaxAmountVnd) throw Bad("MSG95");

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await LockDossierAsync(db, dossierId, ct);
        var current = await ContextAsync(db, dossierId, ct);
        if (current is null) return null;

        var existing = await FindByRequestKeyAsync(db, request.RequestKey, ct);
        if (existing is not null)
        {
            if (existing.DossierId != dossierId) throw Conflict("MSG113");
            if (existing.Kind != PaymentKinds.AdvanceApplied || !SameAllocations(existing, lines, labLines))
                throw Conflict("MSG115");
            await transaction.CommitAsync(ct);
            return current;
        }
        if (total > current.AdvanceReceivedVnd) throw Conflict("MSG106");
        if (lines.Any(line => current.Lines.All(x => x.ActivityId != line.ActivityId || line.AmountVnd > x.DueVnd)))
            throw Conflict("MSG102");
        if (!ValidateLabPayment(current, lines, labLines)) throw Conflict("MSG105");

        db.Payments.Add(new Payment
        {
            Id = request.RequestKey, RequestKey = request.RequestKey, DossierId = dossierId,
            PatientId = current.PatientId, BranchId = current.BranchId,
            Kind = PaymentKinds.AdvanceApplied, AmountVnd = total, PaidOn = VietnamToday(),
            RecordedAt = DateTimeOffset.UtcNow, ActorId = user!.Id,
            Allocations = Allocations(lines, labLines)
        });
        if (!await TrySaveAsync(db, ct)) throw Conflict("MSG113");
        var updated = await ContextAsync(db, dossierId, ct);
        await transaction.CommitAsync(ct);
        return updated;
    }

    public async Task<ForfeitDepositResult?> ForfeitNoShowDepositAsync(CurrentUser? user, Guid dossierId,
        ForfeitNoShowDeposit request, CancellationToken ct)
    {
        if (!HasPermission(user)) throw Forbidden();
        var reason = request.Reason?.Trim();
        if (request.RequestKey == Guid.Empty || request.ExpectedVersion < 1 || !PaymentRules.ForfeitReasonValid(reason))
            throw Bad("MSG98");

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await LockDossierAsync(db, dossierId, ct);
        var previous = await FindByRequestKeyAsync(db, request.RequestKey, ct);
        if (previous is not null)
        {
            if (previous.DossierId != dossierId || previous.Kind != PaymentKinds.AdvanceForfeited)
                throw Conflict("MSG113");
            if (previous.Note != reason || previous.ExpectedVersion != request.ExpectedVersion)
                throw Conflict("MSG116");
            await transaction.CommitAsync(ct);
            return new ForfeitDepositResult(previous.AmountVnd);
        }

        var dossier = await db.TreatmentDossiers.SingleOrDefaultAsync(x => x.Id == dossierId, ct);
        if (dossier is null) return null;
        if (!TreatmentDossierRules.IsOpen(dossier.State) || dossier.Version != request.ExpectedVersion) throw Conflict("MSG107");
        if (await db.ClinicalActivities.AnyAsync(x => x.DossierId == dossierId, ct)
            || await (from x in db.LabOrders join a in db.ClinicalActivities on x.ActivityId equals a.Id
                where a.DossierId == dossierId select x.Id).AnyAsync(ct))
            throw Conflict("MSG108");

        var current = await ContextAsync(db, dossierId, ct);
        if (current is null || current.AdvanceReceivedVnd <= 0) throw Conflict("MSG109");
        if (await db.Payments.AnyAsync(x => x.DossierId == dossierId && x.Kind != PaymentKinds.AdvanceReceived, ct))
            throw Conflict("MSG110");
        if (await HasUnsettledPayOsOrderAsync(db, dossierId, ct)) throw Conflict("MSG111");

        var actor = user!.Id;
        var now = DateTimeOffset.UtcNow;
        db.Payments.Add(new Payment
        {
            Id = request.RequestKey, RequestKey = request.RequestKey, DossierId = dossierId,
            PatientId = current.PatientId, BranchId = current.BranchId,
            Kind = PaymentKinds.AdvanceForfeited, AmountVnd = current.AdvanceReceivedVnd, PaidOn = VietnamToday(),
            RecordedAt = now, ActorId = actor, Note = reason, ExpectedVersion = request.ExpectedVersion
        });
        dossier.State = TreatmentDossierStates.Deleted;
        dossier.Version++;
        dossier.UpdatedAt = now;
        db.TreatmentEvents.Add(new TreatmentEvent
        {
            DossierId = dossierId, ActorId = actor, Kind = "DossierNoShowDeleted", DossierVersion = dossier.Version,
            OccurredAt = now,
            PayloadJson = JsonSerializer.Serialize(new
            {
                kind = "AdvanceForfeited",
                amountVnd = current.AdvanceReceivedVnd,
                expectedVersion = request.ExpectedVersion,
                reason
            }, WebJson)
        });
        if (!await TrySaveAsync(db, ct)) throw Conflict("MSG113");
        await transaction.CommitAsync(ct);
        return new ForfeitDepositResult(current.AdvanceReceivedVnd);
    }

    public async Task<CancelDossierResult?> CancelDossierAsync(CurrentUser? user, Guid dossierId,
        CancelTreatmentDossier request, CancellationToken ct)
    {
        // UC-33: the Clinic Owner or a holder of treatment.dossiers.update; the payment grant alone does not allow it.
        if (user is null || !(user.EffectiveRoles.Contains(AccountRoles.ClinicOwner)
            || user.Permissions.Contains("treatment.dossiers.update")))
            throw Forbidden();

        // Non-owners reach this endpoint, so the dossier must belong to a branch the caller is assigned to.
        var dossierBranchId = await db.TreatmentDossiers.AsNoTracking()
            .Where(x => x.Id == dossierId && x.State != TreatmentDossierStates.Deleted)
            .Select(x => (int?)x.BranchId).SingleOrDefaultAsync(ct);
        if (dossierBranchId is null) return null;
        var scope = await access.ResolveAsync(user!.Id, ct);
        if (!scope.BranchIds.Contains(dossierBranchId.Value)) throw Forbidden();

        var reason = string.IsNullOrWhiteSpace(request.Reason) ? "Hủy phiếu" : request.Reason.Trim();
        if (request.RequestKey == Guid.Empty || request.ExpectedVersion < 1 || reason.Length > PaymentRules.CancelReasonMaxLength)
            throw Bad("MSG99");

        // Cancelling is an event, not money: its replay record is a treatment command receipt.
        var fingerprint = Convert.ToHexStringLower(SHA256.HashData(
            Encoding.UTF8.GetBytes($"{request.ExpectedVersion}\n{reason}")));
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await LockDossierAsync(db, dossierId, ct);
        var previous = await db.TreatmentReceipts.AsNoTracking()
            .SingleOrDefaultAsync(x => x.RequestKey == request.RequestKey, ct);
        if (previous is not null)
        {
            if (previous.Command != CancelDossierCommand || previous.DossierId != dossierId) throw Conflict("MSG113");
            if (previous.Fingerprint != fingerprint) throw Conflict("MSG116");
            await transaction.CommitAsync(ct);
            return new CancelDossierResult(TreatmentDossierStates.Cancelled);
        }

        var dossier = await db.TreatmentDossiers.SingleOrDefaultAsync(x => x.Id == dossierId, ct);
        if (dossier is null || dossier.State == TreatmentDossierStates.Deleted) return null;
        if (dossier.State == TreatmentDossierStates.Cancelled || dossier.Version != request.ExpectedVersion) throw Conflict("MSG107");
        if (await HasUnsettledPayOsOrderAsync(db, dossierId, ct)) throw Conflict("MSG111");

        var actor = user.Id;
        var now = DateTimeOffset.UtcNow;
        var payload = JsonSerializer.Serialize(new
        {
            kind = "DossierCancelled", reason, expectedVersion = request.ExpectedVersion
        }, WebJson);
        db.TreatmentReceipts.Add(new TreatmentReceipt
        {
            RequestKey = request.RequestKey, Fingerprint = fingerprint, ActorId = actor,
            Command = CancelDossierCommand, DossierId = dossierId,
            ResultJson = JsonSerializer.Serialize(new
            {
                status = TreatmentDossierStates.Cancelled, reason, expectedVersion = request.ExpectedVersion, at = now
            }, WebJson)
        });
        dossier.State = TreatmentDossierStates.Cancelled;
        dossier.Version++;
        dossier.UpdatedAt = now;
        db.TreatmentEvents.Add(new TreatmentEvent
        {
            DossierId = dossierId, ActorId = actor, Kind = "DossierCancelled",
            DossierVersion = dossier.Version, OccurredAt = now, PayloadJson = payload
        });
        if (!await TrySaveAsync(db, ct)) throw Conflict("MSG113");
        await transaction.CommitAsync(ct);
        return new CancelDossierResult(TreatmentDossierStates.Cancelled);
    }

    internal static async Task<TreatmentPaymentContext?> ContextAsync(DcmsDbContext db, Guid dossierId, CancellationToken ct)
    {
        var dossier = await db.TreatmentDossiers.AsNoTracking()
            .Where(x => x.Id == dossierId && x.State != TreatmentDossierStates.Deleted && x.State != TreatmentDossierStates.Cancelled)
            .Select(x => new { x.Id, x.PatientId, x.BranchId }).SingleOrDefaultAsync(ct);
        if (dossier is null) return null;

        var activities = await db.ClinicalActivities.AsNoTracking()
            .Where(x => x.DossierId == dossierId)
            .OrderBy(x => x.PerformedAt).ThenBy(x => x.Id).ToArrayAsync(ct);
        var overrides = await TreatmentActivitySnapshotReader.ReadOverridesAsync(db, dossierId, ct);
        var currentActivities = activities.Select(x => overrides.GetValueOrDefault(x.Id) ?? ActivityDto.From(x))
            .Where(x => !x.SheetDeleted).ToArray();
        var paidByActivity = await PaymentLedger.PaidByActivityAsync(db, [dossierId], ct);
        var lines = currentActivities.Select(activity =>
        {
            var price = PaymentRules.ActivityPriceVnd(activity.Quantity, activity.PriceSnapshotVnd, activity.DiscountSnapshotVnd);
            var paidVnd = Math.Clamp(paidByActivity.GetValueOrDefault(activity.Id), 0, price);
            return new TreatmentPaymentLine(activity.Id, activity.PerformedAt,
                activity.ServiceNameSnapshot ?? "Dịch vụ điều trị", price, paidVnd, price - paidVnd);
        }).Where(x => x.PriceVnd > 0).ToArray();

        var activityIds = currentActivities.Select(x => x.Id).ToArray();
        var labs = await (
            from x in db.LabOrders.AsNoTracking()
            join a in db.ClinicalActivities.AsNoTracking() on x.ActivityId equals a.Id
            join d in db.TreatmentDossiers.AsNoTracking() on a.DossierId equals d.Id
            where a.DossierId == dossierId
                && d.PatientId == dossier.PatientId && d.BranchId == dossier.BranchId
                && activityIds.Contains(x.ActivityId) && x.TotalFeeVnd > 0
            orderby x.OrderedOn, x.Id
            select new { x.Id, x.ActivityId, x.WorkName, x.TotalFeeVnd, x.PaidVnd }
        ).ToArrayAsync(ct);
        var reserved = await PaymentLedger.PaidByLabOrderAsync(db, [dossierId], ct);
        var activityDates = currentActivities.ToDictionary(x => x.Id, x => x.PerformedAt);
        var labFees = labs.Select(x =>
        {
            var target = PaymentRules.LabMinimumVnd(x.TotalFeeVnd);
            var allocated = reserved.GetValueOrDefault(x.Id);
            var patientPaid = Math.Clamp(allocated, 0, x.TotalFeeVnd);
            return new TreatmentLabFee(x.Id, x.ActivityId, x.WorkName, x.TotalFeeVnd, patientPaid,
                x.TotalFeeVnd - patientPaid, x.PaidVnd, target, Math.Max(0, target - patientPaid),
                activityDates[x.ActivityId]);
        }).ToArray();

        var advance = await PaymentLedger.AdvanceBalanceAsync(db, dossierId, ct);
        var planItems = await db.TreatmentItems.AsNoTracking()
            .Where(x => x.DossierId == dossierId)
            .Select(x => new { x.Quantity, x.AgreedUnitPriceVnd, x.DiscountType, x.DiscountValue })
            .ToArrayAsync(ct);
        long plannedTotalVnd = 0;
        foreach (var item in planItems)
            plannedTotalVnd = checked(plannedTotalVnd
                + PaymentRules.PlannedItemVnd(item.Quantity, item.AgreedUnitPriceVnd, item.DiscountType, item.DiscountValue));

        var totalCostVnd = checked(lines.Sum(x => x.PriceVnd) + labFees.Sum(x => x.TotalFeeVnd));
        var estimatedTotalVnd = PaymentRules.EstimatedTotalVnd(totalCostVnd, plannedTotalVnd);
        var totalPaidVnd = checked(lines.Sum(x => x.PaidVnd) + labFees.Sum(x => x.PaidVnd));
        var maxAdvanceVnd = PaymentRules.MaxAdvanceVnd(estimatedTotalVnd, totalPaidVnd, advance);
        return new(dossier.Id, dossier.PatientId, dossier.BranchId, lines, advance, labFees,
            totalCostVnd, labFees.Sum(x => x.PaidVnd), estimatedTotalVnd, maxAdvanceVnd);
    }

    internal static bool ValidateLabPayment(TreatmentPaymentContext context,
        IReadOnlyList<TreatmentPaymentInput> lines, IReadOnlyList<TreatmentLabAllocation> labLines) =>
        PaymentRules.LabPaymentValid(LabDues(context), lines.Count > 0, LabPaymentLines(labLines));

    internal static TreatmentLabAllocation[] AllocateAdvanceToLab(TreatmentPaymentContext context, long amount) =>
        PaymentRules.AdvanceToLabs(LabDues(context), amount).Select(x => new TreatmentLabAllocation(x.TargetId, x.AmountVnd)).ToArray();

    private static LabDue[] LabDues(TreatmentPaymentContext context) =>
        context.LabFees.Select(x => new LabDue(x.LabOrderId, x.DueVnd, x.PaidVnd, x.Minimum30PercentVnd)).ToArray();

    private static PaymentLine[] ServiceLines(IEnumerable<TreatmentPaymentInput> lines) =>
        lines.Select(x => new PaymentLine(x.ActivityId, x.AmountVnd)).ToArray();

    private static PaymentLine[] LabPaymentLines(IEnumerable<TreatmentLabAllocation> lines) =>
        lines.Select(x => new PaymentLine(x.LabOrderId, x.AmountVnd)).ToArray();

    internal static DateOnly VietnamToday() => ClinicTime.DateOf(DateTimeOffset.UtcNow);

    internal static Task LockDossierAsync(DcmsDbContext db, Guid dossierId, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"TREATMENT_DOSSIER\" WHERE \"Id\" = {dossierId} FOR UPDATE", ct);

    internal static Task<Payment?> FindByRequestKeyAsync(DcmsDbContext db, Guid requestKey, CancellationToken ct) =>
        db.Payments.AsNoTracking().Include(x => x.Allocations).SingleOrDefaultAsync(x => x.RequestKey == requestKey, ct);

    internal static async Task<bool> TrySaveAsync(DcmsDbContext db, CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); return true; }
        catch (DbUpdateException exception) when (PaymentLedger.IsUniqueViolation(exception))
        {
            db.ChangeTracker.Clear();
            return false;
        }
    }

    internal static Task<bool> HasUnsettledPayOsOrderAsync(DcmsDbContext db, Guid dossierId, CancellationToken ct) =>
        db.PayOsOrders.AnyAsync(o => o.DossierId == dossierId && !db.Payments.Any(p => p.PayOsOrderId == o.Id), ct);

    internal static List<PaymentAllocation> Allocations(IEnumerable<TreatmentPaymentInput> lines,
        IEnumerable<TreatmentLabAllocation> labLines) =>
        lines.Select(x => new PaymentAllocation { ActivityId = x.ActivityId, AmountVnd = x.AmountVnd })
            .Concat(labLines.Select(x => new PaymentAllocation { LabOrderId = x.LabOrderId, AmountVnd = x.AmountVnd }))
            .Where(x => x.AmountVnd > 0).ToList();

    private static bool SameAllocations(Payment payment, IEnumerable<TreatmentPaymentInput> lines,
        IEnumerable<TreatmentLabAllocation> labLines) =>
        payment.Allocations.Where(x => x.ActivityId != null).Select(x => (x.ActivityId!.Value, x.AmountVnd)).Order()
            .SequenceEqual(lines.Select(x => (x.ActivityId, x.AmountVnd)).Order())
        && payment.Allocations.Where(x => x.LabOrderId != null).Select(x => (x.LabOrderId!.Value, x.AmountVnd)).Order()
            .SequenceEqual(labLines.Select(x => (x.LabOrderId, x.AmountVnd)).Order());
}

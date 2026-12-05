using DCMS.Application.Common;
using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DCMS.Application.Features.Authentication;
using DCMS.Domain.Features.Accounts;
using DCMS.Domain.Features.Finance;
using DCMS.Infrastructure.Features.Finance;
using DCMS.Infrastructure.Features.Treatment;
using DCMS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DCMS.Api.Features.Finance;

public sealed record TreatmentPaymentLine(Guid ActivityId, DateTimeOffset PerformedAt, string ServiceName,
    long PriceVnd, long PaidVnd, long DueVnd);
public sealed record TreatmentLabFee(Guid LabOrderId, Guid ActivityId, string WorkName,
    long TotalFeeVnd, long PaidVnd, long DueVnd, long ProviderPaidVnd,
    long Minimum30PercentVnd, long PriorityRemainingVnd, DateTimeOffset PerformedAt);
public sealed record TreatmentLabAllocation(Guid LabOrderId, long AmountVnd);
public sealed record TreatmentPaymentContext(Guid DossierId, int PatientId, int BranchId,
    IReadOnlyList<TreatmentPaymentLine> Lines, long AdvanceReceivedVnd, IReadOnlyList<TreatmentLabFee> LabFees,
    long TotalCostVnd, long LabReceivedVnd, long EstimatedTotalVnd = 0, long MaxAdvanceVnd = 0);
public sealed record TreatmentPaymentInput(Guid ActivityId, long AmountVnd);
public sealed record RecordTreatmentCashPayment(Guid RequestKey, DateOnly PaidOn,
    IReadOnlyList<TreatmentPaymentInput> Lines, IReadOnlyList<TreatmentLabAllocation>? LabLines);
public sealed record ApplyTreatmentAdvance(Guid RequestKey, IReadOnlyList<TreatmentPaymentInput> Lines,
    IReadOnlyList<TreatmentLabAllocation>? LabLines);
public sealed record ForfeitNoShowDeposit(Guid RequestKey, int ExpectedVersion, string Reason);
public sealed record CancelTreatmentDossier(Guid RequestKey, int ExpectedVersion, string? Reason = null);

public static class TreatmentPaymentEndpoints
{
    // The owner, or staff in an access group holding the grant (ALL-SCREENS-DYNAMIC-PERMISSIONS 19/11/2026);
    // unassigned staff keep the owner-only behavior.
    private static bool IsOwner(HttpContext context, string permission = "finance.payments.create") => context.Items["CurrentUser"] is CurrentUser user
        && (user.EffectiveRoles.Contains(AccountRoles.ClinicOwner) || user.AccessAssigned && user.Permissions.Contains(permission));

    public static void MapTreatmentPaymentEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/dossiers/{dossierId:guid}/payments")
            .RequireAuthorization().WithTags("Treatment payments");
        group.MapGet("/context", async (HttpContext context, Guid dossierId, DcmsDbContext db, CancellationToken ct) =>
        {
            if (!IsOwner(context, "finance.read")) return Results.Forbid();
            var result = await ContextAsync(db, dossierId, ct);
            return result is null ? Results.NotFound() : Results.Ok(result);
        });
        group.MapPost("", async (HttpContext context, Guid dossierId, RecordTreatmentCashPayment request,
            DcmsDbContext db, CancellationToken ct) =>
        {
            if (!IsOwner(context)) return Results.Forbid();
            var today = VietnamToday();
            if (request.RequestKey == Guid.Empty || request.PaidOn > today || (request.Lines.Count == 0 && (request.LabLines?.Count ?? 0) == 0)
                || request.Lines.Any(x => x.AmountVnd <= 0)
                || (request.LabLines?.Any(x => x.AmountVnd <= 0) ?? false)
                || (request.LabLines?.Select(x => x.LabOrderId).Distinct().Count() != request.LabLines?.Count) ||
                request.Lines.Select(x => x.ActivityId).Distinct().Count() != request.Lines.Count)
                return Results.BadRequest(SystemMessages.Get("MSG93"));
            long total;
            try { total = checked(request.Lines.Sum(x => x.AmountVnd) + (request.LabLines?.Sum(x => x.AmountVnd) ?? 0)); }
            catch (OverflowException) { return Results.BadRequest(SystemMessages.Get("MSG94")); }
            if (total > 1_000_000_000_000L) return Results.BadRequest(SystemMessages.Get("MSG95"));
            var actor = ((CurrentUser)context.Items["CurrentUser"]!).Id;
            var labLines = request.LabLines?.ToArray() ?? [];
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            await LockDossierAsync(db, dossierId, ct);
            var current = await ContextAsync(db, dossierId, ct);
            if (current is null) return Results.NotFound();
            var existing = await FindByRequestKeyAsync(db, request.RequestKey, ct);
            if (existing is not null)
            {
                if (existing.DossierId != dossierId) return Results.Conflict(SystemMessages.Get("MSG113"));
                if (existing.Kind != PaymentKinds.TreatmentPayment || existing.Method != PaymentMethods.Cash
                    || existing.PaidOn != request.PaidOn || !SameAllocations(existing, request.Lines, labLines))
                    return Results.Conflict(SystemMessages.Get("MSG114"));
                await transaction.CommitAsync(ct);
                return Results.Ok(current);
            }
            foreach (var line in request.Lines)
            {
                var service = current.Lines.SingleOrDefault(x => x.ActivityId == line.ActivityId);
                if (service is null || line.AmountVnd > service.DueVnd)
                    return Results.Conflict(SystemMessages.Get("MSG102"));
            }
            if (!ValidateLabPayment(current, request.Lines, labLines)) return Results.Conflict(SystemMessages.Get("MSG104"));
            db.Payments.Add(new Payment
            {
                Id = request.RequestKey, RequestKey = request.RequestKey, DossierId = dossierId,
                PatientId = current.PatientId, BranchId = current.BranchId,
                Kind = PaymentKinds.TreatmentPayment, Method = PaymentMethods.Cash, AmountVnd = total,
                PaidOn = request.PaidOn, RecordedAt = DateTimeOffset.UtcNow, ActorId = actor,
                ReceiptNo = await PaymentLedger.NextReceiptNoAsync(db, current.BranchId, ct),
                Allocations = Allocations(request.Lines, labLines)
            });
            if (!await TrySaveAsync(db, ct)) return Results.Conflict(SystemMessages.Get("MSG113"));
            var updated = await ContextAsync(db, dossierId, ct);
            await transaction.CommitAsync(ct);
            return Results.Ok(updated);
        });
        group.MapPost("/advance-allocations", async (HttpContext context, Guid dossierId,
            ApplyTreatmentAdvance request, DcmsDbContext db, CancellationToken ct) =>
        {
            if (!IsOwner(context)) return Results.Forbid();
            var labLines = request.LabLines?.OrderBy(x => x.LabOrderId).ToArray() ?? [];
            var lines = request.Lines.OrderBy(x => x.ActivityId).ToArray();
            if (request.RequestKey == Guid.Empty || (lines.Length == 0 && labLines.Length == 0)
                || lines.Any(x => x.AmountVnd <= 0) || labLines.Any(x => x.AmountVnd <= 0)
                || lines.Select(x => x.ActivityId).Distinct().Count() != lines.Length
                || labLines.Select(x => x.LabOrderId).Distinct().Count() != labLines.Length)
                return Results.BadRequest(SystemMessages.Get("MSG97"));
            long total;
            try { total = checked(lines.Sum(x => x.AmountVnd) + labLines.Sum(x => x.AmountVnd)); }
            catch (OverflowException) { return Results.BadRequest(SystemMessages.Get("MSG94")); }
            if (total > 1_000_000_000_000L) return Results.BadRequest(SystemMessages.Get("MSG95"));

            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            await LockDossierAsync(db, dossierId, ct);
            var current = await ContextAsync(db, dossierId, ct);
            if (current is null) return Results.NotFound();
            var existing = await FindByRequestKeyAsync(db, request.RequestKey, ct);
            if (existing is not null)
            {
                if (existing.DossierId != dossierId) return Results.Conflict(SystemMessages.Get("MSG113"));
                if (existing.Kind != PaymentKinds.AdvanceApplied || !SameAllocations(existing, lines, labLines))
                    return Results.Conflict(SystemMessages.Get("MSG115"));
                await transaction.CommitAsync(ct);
                return Results.Ok(current);
            }
            if (total > current.AdvanceReceivedVnd)
                return Results.Conflict(SystemMessages.Get("MSG106"));
            if (lines.Any(line => current.Lines.All(x => x.ActivityId != line.ActivityId || line.AmountVnd > x.DueVnd)))
                return Results.Conflict(SystemMessages.Get("MSG102"));
            if (!ValidateLabPayment(current, lines, labLines))
                return Results.Conflict(SystemMessages.Get("MSG105"));
            db.Payments.Add(new Payment
            {
                Id = request.RequestKey, RequestKey = request.RequestKey, DossierId = dossierId,
                PatientId = current.PatientId, BranchId = current.BranchId,
                Kind = PaymentKinds.AdvanceApplied, AmountVnd = total, PaidOn = VietnamToday(),
                RecordedAt = DateTimeOffset.UtcNow, ActorId = ((CurrentUser)context.Items["CurrentUser"]!).Id,
                Allocations = Allocations(lines, labLines)
            });
            if (!await TrySaveAsync(db, ct)) return Results.Conflict(SystemMessages.Get("MSG113"));
            var updated = await ContextAsync(db, dossierId, ct);
            await transaction.CommitAsync(ct);
            return Results.Ok(updated);
        });
        group.MapPost("/no-show-forfeit", async (HttpContext context, Guid dossierId,
            ForfeitNoShowDeposit request, DcmsDbContext db, CancellationToken ct) =>
        {
            if (!IsOwner(context)) return Results.Forbid();
            var reason = request.Reason?.Trim();
            if (request.RequestKey == Guid.Empty || request.ExpectedVersion < 1 ||
                string.IsNullOrWhiteSpace(reason) || reason.Length > 500)
                return Results.BadRequest(SystemMessages.Get("MSG98"));
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            await LockDossierAsync(db, dossierId, ct);
            var previous = await FindByRequestKeyAsync(db, request.RequestKey, ct);
            if (previous is not null)
            {
                if (previous.DossierId != dossierId || previous.Kind != PaymentKinds.AdvanceForfeited)
                    return Results.Conflict(SystemMessages.Get("MSG113"));
                if (previous.Note != reason || previous.ExpectedVersion != request.ExpectedVersion)
                    return Results.Conflict(SystemMessages.Get("MSG116"));
                await transaction.CommitAsync(ct);
                return Results.Ok(new { forfeitedVnd = previous.AmountVnd });
            }
            var dossier = await db.TreatmentDossiers.SingleOrDefaultAsync(x => x.Id == dossierId, ct);
            if (dossier is null) return Results.NotFound();
            if (dossier.State != "Open" || dossier.Version != request.ExpectedVersion)
                return Results.Conflict(SystemMessages.Get("MSG107"));
            if (await db.ClinicalActivities.AnyAsync(x => x.DossierId == dossierId, ct)
                || await (from x in db.LabOrders join a in db.ClinicalActivities on x.ActivityId equals a.Id where a.DossierId == dossierId select x.Id).AnyAsync(ct))
                return Results.Conflict(SystemMessages.Get("MSG108"));
            var current = await ContextAsync(db, dossierId, ct);
            if (current is null || current.AdvanceReceivedVnd <= 0)
                return Results.Conflict(SystemMessages.Get("MSG109"));
            if (await db.Payments.AnyAsync(x => x.DossierId == dossierId && x.Kind != PaymentKinds.AdvanceReceived, ct))
                return Results.Conflict(SystemMessages.Get("MSG110"));
            if (await HasUnsettledPayOsOrderAsync(db, dossierId, ct)) return Results.Conflict(SystemMessages.Get("MSG111"));
            var actor = ((CurrentUser)context.Items["CurrentUser"]!).Id;
            var now = DateTimeOffset.UtcNow;
            db.Payments.Add(new Payment
            {
                Id = request.RequestKey, RequestKey = request.RequestKey, DossierId = dossierId,
                PatientId = current.PatientId, BranchId = current.BranchId,
                Kind = PaymentKinds.AdvanceForfeited, AmountVnd = current.AdvanceReceivedVnd, PaidOn = VietnamToday(),
                RecordedAt = now, ActorId = actor, Note = reason, ExpectedVersion = request.ExpectedVersion
            });
            dossier.State = "Deleted";
            dossier.Version++;
            dossier.UpdatedAt = now;
            db.TreatmentEvents.Add(new DCMS.Domain.Features.Treatment.TreatmentEvent
            {
                DossierId = dossierId, ActorId = actor, Kind = "DossierNoShowDeleted", DossierVersion = dossier.Version,
                OccurredAt = now, PayloadJson = JsonSerializer.Serialize(new { kind = "AdvanceForfeited",
                    amountVnd = current.AdvanceReceivedVnd, expectedVersion = request.ExpectedVersion, reason }, WebJson)
            });
            if (!await TrySaveAsync(db, ct)) return Results.Conflict(SystemMessages.Get("MSG113"));
            await transaction.CommitAsync(ct);
            return Results.Ok(new { forfeitedVnd = current.AdvanceReceivedVnd });
        });
        group.MapPost("/cancel-dossier", async (HttpContext context, Guid dossierId,
            CancelTreatmentDossier request, DcmsDbContext db,
            DCMS.Application.Features.Settings.ISettingsAccess access, CancellationToken ct) =>
        {
            if (!IsOwner(context) && (context.Items["CurrentUser"] is not CurrentUser currentUser
                || !currentUser.Permissions.Contains("treatment.dossiers.update"))) return Results.Forbid();
            // Non-owners reach this endpoint, so the dossier must belong to a branch the caller is assigned to.
            var dossierBranchId = await db.TreatmentDossiers.AsNoTracking().Where(x => x.Id == dossierId && x.State != "Deleted")
                .Select(x => (int?)x.BranchId).SingleOrDefaultAsync(ct);
            if (dossierBranchId is null) return Results.NotFound();
            var scope = await access.ResolveAsync(((CurrentUser)context.Items["CurrentUser"]!).Id, ct);
            if (!scope.BranchIds.Contains(dossierBranchId.Value)) return Results.Forbid();
            var reason = string.IsNullOrWhiteSpace(request.Reason) ? "Hủy phiếu" : request.Reason.Trim();
            if (request.RequestKey == Guid.Empty || request.ExpectedVersion < 1 || reason.Length > 1000)
                return Results.BadRequest(SystemMessages.Get("MSG99"));
            // Cancelling is an event, not money: its replay record is a treatment command receipt.
            var fingerprint = Convert.ToHexStringLower(SHA256.HashData(
                Encoding.UTF8.GetBytes($"{request.ExpectedVersion}\n{reason}")));
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            await LockDossierAsync(db, dossierId, ct);
            var previous = await db.TreatmentReceipts.AsNoTracking()
                .SingleOrDefaultAsync(x => x.RequestKey == request.RequestKey, ct);
            if (previous is not null)
            {
                if (previous.Command != CancelDossierCommand || previous.DossierId != dossierId)
                    return Results.Conflict(SystemMessages.Get("MSG113"));
                if (previous.Fingerprint != fingerprint) return Results.Conflict(SystemMessages.Get("MSG116"));
                await transaction.CommitAsync(ct);
                return Results.Ok(new { status = "Cancelled" });
            }
            var dossier = await db.TreatmentDossiers.SingleOrDefaultAsync(x => x.Id == dossierId, ct);
            if (dossier is null || dossier.State == "Deleted") return Results.NotFound();
            if (dossier.State == "Cancelled" || dossier.Version != request.ExpectedVersion)
                return Results.Conflict(SystemMessages.Get("MSG107"));
            if (await HasUnsettledPayOsOrderAsync(db, dossierId, ct)) return Results.Conflict(SystemMessages.Get("MSG111"));
            var actor = ((CurrentUser)context.Items["CurrentUser"]!).Id;
            var now = DateTimeOffset.UtcNow;
            var payload = JsonSerializer.Serialize(new { kind = "DossierCancelled", reason,
                expectedVersion = request.ExpectedVersion }, WebJson);
            db.TreatmentReceipts.Add(new DCMS.Domain.Features.Treatment.TreatmentReceipt
            {
                RequestKey = request.RequestKey, Fingerprint = fingerprint, ActorId = actor, Command = CancelDossierCommand,
                DossierId = dossierId, ResultJson = JsonSerializer.Serialize(new { status = "Cancelled", reason,
                    expectedVersion = request.ExpectedVersion, at = now }, WebJson)
            });
            dossier.State = "Cancelled";
            dossier.Version++;
            dossier.UpdatedAt = now;
            db.TreatmentEvents.Add(new DCMS.Domain.Features.Treatment.TreatmentEvent
            {
                DossierId = dossierId, ActorId = actor, Kind = "DossierCancelled",
                DossierVersion = dossier.Version, OccurredAt = now, PayloadJson = payload
            });
            if (!await TrySaveAsync(db, ct)) return Results.Conflict(SystemMessages.Get("MSG113"));
            await transaction.CommitAsync(ct);
            return Results.Ok(new { status = "Cancelled" });
        });
        TreatmentPayOsEndpoints.Map(group);
    }

    internal static async Task<TreatmentPaymentContext?> ContextAsync(DcmsDbContext db, Guid dossierId, CancellationToken ct)
    {
        var dossier = await db.TreatmentDossiers.AsNoTracking()
            .Where(x => x.Id == dossierId && x.State != "Deleted" && x.State != "Cancelled")
            .Select(x => new { x.Id, x.PatientId, x.BranchId }).SingleOrDefaultAsync(ct);
        if (dossier is null) return null;
        var activities = await db.ClinicalActivities.AsNoTracking()
            .Where(x => x.DossierId == dossierId)
            .OrderBy(x => x.PerformedAt).ThenBy(x => x.Id).ToArrayAsync(ct);
        var overrides = await TreatmentActivitySnapshotReader.ReadOverridesAsync(db, dossierId, ct);
        var currentActivities = activities.Select(x => overrides.GetValueOrDefault(x.Id) ?? DCMS.Application.Features.Treatment.ActivityDto.From(x))
            .Where(x => !x.SheetDeleted).ToArray();
        var paidByActivity = await PaymentLedger.PaidByActivityAsync(db, [dossierId], ct);
        var lines = currentActivities.Select(activity =>
        {
            var gross = checked((long)Math.Round(activity.Quantity * activity.PriceSnapshotVnd, MidpointRounding.AwayFromZero));
            var price = Math.Max(0, gross - activity.DiscountSnapshotVnd);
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
        var labFees = labs.Select(x => {
            var target = checked((x.TotalFeeVnd * 3 + 9) / 10);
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
        {
            var gross = checked((long)Math.Round(item.Quantity * item.AgreedUnitPriceVnd, MidpointRounding.AwayFromZero));
            var discount = item.DiscountType == "Percent" && item.DiscountValue.HasValue
                ? (long)Math.Round(gross * (item.DiscountValue.Value / 100m), MidpointRounding.AwayFromZero)
                : (long)Math.Round(item.DiscountValue ?? 0m, MidpointRounding.AwayFromZero);
            plannedTotalVnd = checked(plannedTotalVnd + Math.Max(0L, gross - discount));
        }
        var totalCostVnd = checked(lines.Sum(x => x.PriceVnd) + labFees.Sum(x => x.TotalFeeVnd));
        var estimatedTotalVnd = Math.Max(totalCostVnd, plannedTotalVnd);
        var totalPaidVnd = checked(lines.Sum(x => x.PaidVnd) + labFees.Sum(x => x.PaidVnd));
        var maxAdvanceVnd = estimatedTotalVnd > 0
            ? Math.Max(0L, estimatedTotalVnd - totalPaidVnd - advance)
            : 0L;
        return new(dossier.Id, dossier.PatientId, dossier.BranchId, lines, advance, labFees,
            totalCostVnd, labFees.Sum(x => x.PaidVnd), estimatedTotalVnd, maxAdvanceVnd);
    }

    internal static bool ValidateLabPayment(TreatmentPaymentContext context,
        IReadOnlyList<TreatmentPaymentInput> lines, IReadOnlyList<TreatmentLabAllocation> labLines)
    {
        if (labLines.Any(x => x.AmountVnd <= 0 ||
            context.LabFees.All(lab => lab.LabOrderId != x.LabOrderId || x.AmountVnd > lab.DueVnd))) return false;
        if (labLines.Select(x => x.LabOrderId).Distinct().Count() != labLines.Count) return false;
        return lines.Count == 0 || context.LabFees.All(lab =>
            lab.PaidVnd + labLines.Where(x => x.LabOrderId == lab.LabOrderId).Sum(x => x.AmountVnd)
                >= lab.Minimum30PercentVnd);
    }

    internal static TreatmentLabAllocation[] AllocateAdvanceToLab(TreatmentPaymentContext context, long amount)
    {
        var result = new List<TreatmentLabAllocation>();
        foreach (var lab in context.LabFees)
        {
            var applied = Math.Min(amount, lab.PriorityRemainingVnd);
            if (applied > 0) result.Add(new(lab.LabOrderId, applied));
            amount -= applied;
        }
        return result.ToArray();
    }

    internal const string CancelDossierCommand = "PaymentCancelDossier";
    internal static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    internal static DateOnly VietnamToday() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(
        DateTimeOffset.UtcNow, "Asia/Ho_Chi_Minh").DateTime);

    internal static Task LockDossierAsync(DcmsDbContext db, Guid dossierId, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"TREATMENT_DOSSIER\" WHERE \"Id\" = {dossierId} FOR UPDATE", ct);

    internal static Task<Payment?> FindByRequestKeyAsync(DcmsDbContext db, Guid requestKey, CancellationToken ct) =>
        db.Payments.AsNoTracking().Include(x => x.Allocations).SingleOrDefaultAsync(x => x.RequestKey == requestKey, ct);

    // A unique key (request key, PayOS order) taken by a concurrent request means the command already ran.
    internal static async Task<bool> TrySaveAsync(DcmsDbContext db, CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); return true; }
        catch (DbUpdateException exception) when (PaymentLedger.IsUniqueViolation(exception))
        {
            db.ChangeTracker.Clear();
            return false;
        }
    }

    // A QR order not settled yet still blocks forfeiting or cancelling, as it did before the payment tables.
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

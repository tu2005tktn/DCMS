using DCMS.Domain.Features.Finance;
using DCMS.Infrastructure.Persistence;

namespace DCMS.UnitTests.Create;

// Seeds PAYMENT / PAYMENT_ALLOCATION rows directly, the way the payment endpoints record them.
public static class PaymentSeed
{
    public static async Task<Payment> AddPaymentAsync(this DcmsDbContext db, Guid dossierId, int patientId, int branchId,
        string kind = PaymentKinds.TreatmentPayment, long? amountVnd = null,
        IEnumerable<(Guid ActivityId, long AmountVnd)>? activities = null,
        IEnumerable<(Guid LabOrderId, long AmountVnd)>? labs = null,
        string? method = null, string? legacyTable = null, Guid? requestKey = null, DateOnly? paidOn = null)
    {
        var allocations = (activities ?? []).Select(x => new PaymentAllocation { ActivityId = x.ActivityId, AmountVnd = x.AmountVnd })
            .Concat((labs ?? []).Select(x => new PaymentAllocation { LabOrderId = x.LabOrderId, AmountVnd = x.AmountVnd }))
            .ToList();
        var counted = kind is PaymentKinds.TreatmentPayment or PaymentKinds.AdvanceReceived;
        var payment = new Payment
        {
            RequestKey = requestKey, DossierId = dossierId, PatientId = patientId, BranchId = branchId, Kind = kind,
            Method = counted ? method ?? PaymentMethods.Cash : null,
            AmountVnd = amountVnd ?? allocations.Sum(x => x.AmountVnd),
            PaidOn = paidOn ?? new DateOnly(2030, 1, 5), RecordedAt = DateTimeOffset.UtcNow,
            Note = kind == PaymentKinds.AdvanceForfeited ? "Không đến" : null,
            ExpectedVersion = kind == PaymentKinds.AdvanceForfeited ? 1 : null,
            Source = legacyTable == null ? PaymentSources.App : PaymentSources.Legacy, LegacyTable = legacyTable,
            Allocations = allocations
        };
        db.Payments.Add(payment);
        await db.SaveChangesAsync();
        return payment;
    }
}

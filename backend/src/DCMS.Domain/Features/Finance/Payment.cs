namespace DCMS.Domain.Features.Finance;

// One movement of money on a treatment dossier (SRS UC-39, UC-45; GBR-62..67). Refunds are out of scope.
//   TreatmentPayment  money received for services or lab fees (cash, or a settled PayOS transfer)
//   AdvanceReceived   a deposit received; its share auto-applied to lab fees (30% rule) is an allocation
//   AdvanceApplied    part of an earlier deposit used for services or lab fees (no new money)
//   AdvanceForfeited  the whole unused deposit kept when the patient did not come (no allocations)
public sealed class Payment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? RequestKey { get; set; }
    public Guid DossierId { get; set; }
    public int PatientId { get; set; }
    public int BranchId { get; set; }
    public string Kind { get; set; } = PaymentKinds.TreatmentPayment;
    public string? Method { get; set; }
    public long AmountVnd { get; set; }
    public DateOnly PaidOn { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
    public int? ActorId { get; set; }
    public Guid? PayOsOrderId { get; set; }
    public long? ReceiptNo { get; set; }
    public string? Note { get; set; }
    public int? ExpectedVersion { get; set; }
    public string Source { get; set; } = PaymentSources.App;
    public string? LegacyTable { get; set; }
    public List<PaymentAllocation> Allocations { get; set; } = [];
}

// The part of a payment that settles one clinical activity or one lab order (exactly one of the two).
public sealed class PaymentAllocation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PaymentId { get; set; }
    public Guid? ActivityId { get; set; }
    public Guid? LabOrderId { get; set; }
    public long AmountVnd { get; set; }
}

// A PayOS QR order. It is PAID when a Payment points at it, CANCELLED when CancelledAt is set,
// otherwise its status is read from PayOS.
public sealed class PayOsOrder
{
    public Guid Id { get; set; }
    public Guid DossierId { get; set; }
    public int PatientId { get; set; }
    public int BranchId { get; set; }
    public string Purpose { get; set; } = PayOsPurposes.Treatment;
    public int ActorId { get; set; }
    public long OrderCode { get; set; }
    public long AmountVnd { get; set; }
    public string PaymentLinkId { get; set; } = "";
    public string QrCode { get; set; } = "";
    public string BankBin { get; set; } = "";
    public string AccountNumber { get; set; } = "";
    public string AccountName { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
    public int? CancelledBy { get; set; }
    public List<PayOsOrderLine> Lines { get; set; } = [];
}

// What the QR order asks to pay, checked again when the transfer is settled. LabOrderId has no foreign key:
// an expired or cancelled order may still name a lab order that was deleted later.
public sealed class PayOsOrderLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrderId { get; set; }
    public Guid? ActivityId { get; set; }
    public Guid? LabOrderId { get; set; }
    public long AmountVnd { get; set; }
}

public static class PaymentKinds
{
    public const string TreatmentPayment = "TreatmentPayment";
    public const string AdvanceReceived = "AdvanceReceived";
    public const string AdvanceApplied = "AdvanceApplied";
    public const string AdvanceForfeited = "AdvanceForfeited";
}

public static class PaymentMethods
{
    public const string Cash = "Cash";
    public const string Transfer = "Transfer";
}

public static class PaymentSources
{
    public const string App = "App";
    public const string Legacy = "Legacy";
}

public static class PayOsPurposes
{
    public const string Treatment = "Treatment";
    public const string Advance = "Advance";
}

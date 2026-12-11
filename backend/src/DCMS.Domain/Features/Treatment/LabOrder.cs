namespace DCMS.Domain.Features.Treatment;

// One lab order (Phiếu labo) per treatment-sheet activity. Rules: docs/specs/LAB-ORDER.md, docs/specs/LAB-ORDER-TABLE-SIMPLIFICATION.vi.md.
public sealed class LabOrder
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ActivityId { get; set; }
    public string? Code { get; set; }
    public int DentistId { get; set; }
    public Guid? LabProviderId { get; set; }
    public Guid? LabWorkTypeId { get; set; }
    public string WorkName { get; set; } = "";
    public DateOnly OrderedOn { get; set; }
    public DateOnly? DueOn { get; set; }
    public DateOnly? DeliveredOn { get; set; }
    public int Quantity { get; set; } = 1;
    public long TotalFeeVnd { get; set; }
    public long PaidVnd { get; set; }
    public string? Note { get; set; }
    public string Status { get; set; } = LabOrderStatus.NotSent;
    public int Version { get; set; } = 1;
    public LabOrderSpec Spec { get; set; } = new();
    // Append-only status history, stored on the order row.
    public List<LabOrderStatusLog> StatusLogs { get; set; } = [];

    // Moves the order to `to` (the caller has checked LabOrderStatus.CanMove), logs the change and keeps the dates in step:
    // sending starts a new round (sent today, nothing received or delivered yet), receiving stamps today, rework clears what
    // was received, and delivery keeps an earlier delivery date if one was typed.
    public void MoveTo(string to, DateOnly today, DateTimeOffset now, int actorId, string? note)
    {
        StatusLogs.Add(new LabOrderStatusLog { LabOrderId = Id, FromStatus = Status, ToStatus = to, ChangedAt = now, ChangedBy = actorId, Note = note });
        var spec = Spec;
        var (sentOn, receivedOn) = to switch
        {
            LabOrderStatus.Sent => (today, (DateOnly?)null),
            LabOrderStatus.Received => (spec.SentOn, today),
            LabOrderStatus.Rework => (spec.SentOn, (DateOnly?)null),
            _ => (spec.SentOn, spec.ReceivedOn)
        };
        if (to == LabOrderStatus.Sent || to == LabOrderStatus.Rework) DeliveredOn = null;
        else if (to == LabOrderStatus.Delivered) DeliveredOn ??= today;
        // The spec is stored as JSON on the row: replace it rather than mutate it so the change is saved.
        if (sentOn != spec.SentOn || receivedOn != spec.ReceivedOn)
            Spec = new LabOrderSpec
            {
                MarginOuter = spec.MarginOuter, MarginInner = spec.MarginInner, MarginSide = spec.MarginSide,
                BridgeShapes = spec.BridgeShapes, IsChild = spec.IsChild, Teeth = spec.Teeth, Shade = spec.Shade,
                Material = spec.Material, Warranty = spec.Warranty, SentOn = sentOn, ReceivedOn = receivedOn
            };
        Status = to;
        Version++;
    }
}

public sealed class LabOrderSpec
{
    public string? MarginOuter { get; set; }
    public string? MarginInner { get; set; }
    public string? MarginSide { get; set; }
    public string[] BridgeShapes { get; set; } = [];
    public bool IsChild { get; set; }
    public string[] Teeth { get; set; } = [];
    public Dictionary<string, string> Shade { get; set; } = [];
    public string? Material { get; set; }
    public string? Warranty { get; set; }
    public DateOnly? SentOn { get; set; }
    public DateOnly? ReceivedOn { get; set; }
}

public static class LabOrderStatus
{
    public const string NotSent = "NotSent", Sent = "Sent", Received = "Received", Delivered = "Delivered", Rework = "Rework";
    public static readonly string[] All = [NotSent, Sent, Received, Delivered, Rework];
    private static readonly Dictionary<string, string[]> Next = new()
    {
        [NotSent] = [Sent], [Sent] = [Received, Rework], [Received] = [Delivered, Rework], [Delivered] = [Rework], [Rework] = [Sent],
    };
    public static IReadOnlyList<string> NextOf(string status) => Next.TryGetValue(status, out var n) ? n : [];
    public static bool CanMove(string from, string to) => NextOf(from).Contains(to);
    // Past its due date while still at the lab or waiting to be sent.
    public static bool IsOverdue(string status, DateOnly? due, DateOnly today) =>
        due is { } d && d < today && status is NotSent or Sent or Rework;
}

// Append-only status history of a lab order. Rules: docs/specs/LAB-ORDER-MANAGEMENT.md.
public sealed class LabOrderStatusLog
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid LabOrderId { get; set; }
    public string? FromStatus { get; set; }
    public string ToStatus { get; set; } = "";
    public DateTimeOffset ChangedAt { get; set; }
    public int ChangedBy { get; set; }
    public string? Note { get; set; }
}

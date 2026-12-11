namespace DCMS.Domain.Common;

// The clinic works on Vietnam time (UTC+7, no daylight saving). Dates typed by staff and patients are clinic dates,
// while instants are stored in UTC.
public static class ClinicTime
{
    public static readonly TimeSpan Offset = TimeSpan.FromHours(7);

    // The clinic date on which an instant falls.
    public static DateOnly DateOf(DateTimeOffset instant) => DateOnly.FromDateTime(instant.ToOffset(Offset).DateTime);

    // Midnight at the clinic at the start of `date`, as a UTC instant. The day ends at StartOfDay(date.AddDays(1)).
    public static DateTimeOffset StartOfDay(DateOnly date) =>
        new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), Offset).ToUniversalTime();
}

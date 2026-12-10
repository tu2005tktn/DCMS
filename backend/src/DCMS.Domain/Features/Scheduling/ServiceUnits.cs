namespace DCMS.Domain.Features.Scheduling;

// Units a clinic service is priced in (SchedulingService.Unit).
public static class ServiceUnits
{
    public const string Package = "gói";
    public static readonly string[] All = ["lần", "răng", "hàm", Package, "g", "ml"];
    // Units counted in whole pieces: a quantity in these units cannot have a fraction.
    public static readonly string[] Countable = ["răng", "hàm", "lần", Package];
}

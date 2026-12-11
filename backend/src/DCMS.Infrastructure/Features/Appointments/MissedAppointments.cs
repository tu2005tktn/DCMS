using DCMS.Domain.Features.Appointments;
using DCMS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DCMS.Infrastructure.Features.Appointments;

// Missed bookings the clinic may still revert or move; the time rules are AppointmentRules.NoShowUndoableSince and MissedToday.
internal static class MissedAppointments
{
    public static async Task<HashSet<Guid>> UndoableAsync(DcmsDbContext db, IEnumerable<Appointment> rows,
        DateTimeOffset now, CancellationToken ct)
    {
        var ids = rows.Where(x => x.Status == AppointmentStatuses.NoShow).Select(x => x.Id).ToArray();
        if (ids.Length == 0) return [];
        var since = AppointmentRules.NoShowUndoableSince(now);
        return (await db.AppointmentChanges.AsNoTracking()
            .Where(x => ids.Contains(x.AppointmentId) && x.Action == AppointmentChangeActions.NoShow && x.OccurredAt >= since)
            .Select(x => x.AppointmentId).ToListAsync(ct)).ToHashSet();
    }

    // A missed booking the clinic may move to another time: a no-show recorded today,
    // or a booking of today whose start has passed while nobody has been checked in.
    public static async Task<HashSet<Guid>> RebookableAsync(DcmsDbContext db, IEnumerable<Appointment> rows, DateTimeOffset now, CancellationToken ct)
    {
        var list = rows.ToArray();
        var result = await UndoableAsync(db, list, now, ct);
        result.UnionWith(list.Where(x => AppointmentRules.MissedToday(x.Status, x.StartAt, now))
            .Select(x => x.Id));
        return result;
    }
}

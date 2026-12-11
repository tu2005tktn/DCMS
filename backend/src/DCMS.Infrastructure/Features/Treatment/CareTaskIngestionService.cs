using System.Data;
using DCMS.Domain.Features.Treatment;
using DCMS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using DCMS.Domain.Features.Appointments;

namespace DCMS.Infrastructure.Features.Treatment;

// Turns missed bookings into callback tasks. It does not send messages.
public sealed class CareTaskIngestionService(DcmsDbContext db, TimeProvider clock)
{
    // A missed booking reaches customer care once the clinic day (UTC+7) it was recorded on is over:
    // until then the clinic can still undo it or move it to another time.
    public async Task<int> IngestAsync(CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await db.Database.ExecuteSqlRawAsync(
            $"SELECT pg_advisory_xact_lock({DCMS.Infrastructure.Features.Scheduling.WorkingScheduleService.TransactionLock})", ct);
        var now = clock.GetUtcNow();
        var today = DCMS.Domain.Common.ClinicTime.StartOfDay(DCMS.Domain.Common.ClinicTime.DateOf(now));
        var missed = await db.Appointments.AsNoTracking()
            .Where(a => a.Status == AppointmentStatuses.NoShow && a.StartAt < today
                && !db.AppointmentChanges.Any(c => c.AppointmentId == a.Id && c.Action == "NO_SHOW" && c.OccurredAt >= today)
                && !db.CareTasks.Any(t => t.AppointmentId == a.Id && t.Type == CareTaskTypes.MissedAppointment))
            .OrderBy(a => a.StartAt).ThenBy(a => a.Id)
            .Select(a => new { a.Id, a.PatientId, a.BranchId })
            .ToListAsync(ct);
        db.CareTasks.AddRange(missed.Select(a => new CareTask
        {
            PatientId = a.PatientId, BranchId = a.BranchId,
            AppointmentId = a.Id,
            Type = CareTaskTypes.MissedAppointment,
            Content = "Liên hệ hỗ trợ sau khi bệnh nhân vắng mặt theo lịch hẹn.",
            DueAt = now
        }));
        if (missed.Count > 0) await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return missed.Count;
    }
}

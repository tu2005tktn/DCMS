using System.Globalization;
using System.Text.Json;
using DCMS.Application.Features.Notifications;
using DCMS.Domain.Features.Appointments;
using DCMS.Domain.Features.PatientLinks;
using DCMS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using DCMS.Domain.Common;

namespace DCMS.Infrastructure.Features.Notifications;

public interface IAppointmentNotificationDispatcher
{
    Task<int> ProcessPendingAsync(CancellationToken ct);
}

/// <summary>
/// Consumes appointment outbox events only after their booking transaction commits.
/// Reprocessing is safe through notification/reminder unique dedupe keys.
/// </summary>
public sealed class AppointmentNotificationDispatcher(
    DcmsDbContext db, INotificationService notifications, INotificationStore store,
    IExternalNotificationAdapter external, TimeProvider clock) : IAppointmentNotificationDispatcher
{
    private static readonly int[] ReminderMinutes = [24 * 60, 2 * 60];
    private static readonly int[] RetryMinutes = [1, 5, 15];

    public async Task<int> ProcessPendingAsync(CancellationToken ct)
    {
        var processed = 0;
        var events = await db.AppointmentOutboxEvents.Where(x => x.Status == "Pending")
            .OrderBy(x => x.OccurredAt).Take(50).ToListAsync(ct);
        foreach (var item in events)
        {
            var appointment = await db.Appointments.SingleOrDefaultAsync(x => x.Id == item.AggregateId, ct);
            if (appointment == null) { item.DispatchedAt = clock.GetUtcNow(); continue; }

            if (item.EventType.StartsWith("support.", StringComparison.OrdinalIgnoreCase))
            {
                using var payload = JsonDocument.Parse(item.PayloadJson);
                var requestId = payload.RootElement.GetProperty("requestId").GetGuid();
                var request = await db.AppointmentSupportRequests.AsNoTracking()
                    .SingleOrDefaultAsync(x => x.Id == requestId, ct);
                if (request?.RequesterAccountId is int requesterId)
                {
                    var rejected = item.EventType.EndsWith("rejected", StringComparison.OrdinalIgnoreCase);
                    await notifications.CreateAsync(requesterId, appointment.BranchId,
                        NotificationKind.SupportRequestUpdate,
                        rejected ? "Yêu cầu hỗ trợ bị từ chối" : "Yêu cầu hỗ trợ đã được xử lý",
                        rejected ? "Yêu cầu hỗ trợ của bạn đã bị từ chối."
                            : "Yêu cầu hỗ trợ của bạn đã được xử lý.",
                        appointment.Id.ToString(), request.Id.ToString(), $"/appointments/{appointment.Code}",
                        [NotificationChannel.InApp], $"support-event:{item.Id}", ct);
                }
                item.DispatchedAt = clock.GetUtcNow(); await db.SaveChangesAsync(ct); processed++; continue;
            }

            // The patient sending or withdrawing a support request changes nothing on the booking: no booking notice,
            // and its reminders stay as they are.
            if (item.EventType.StartsWith("appointment.support_", StringComparison.OrdinalIgnoreCase))
            {
                item.DispatchedAt = clock.GetUtcNow(); await db.SaveChangesAsync(ct); processed++; continue;
            }

            // Several events of one booking can wait in the same batch, so reminders follow the booking as it is now
            // while each notice describes its own event.
            var recipients = await RecipientsAsync(appointment, ct);
            SyncReminders(appointment, recipients);

            if (item.EventType.Equals("appointment.attendance", StringComparison.OrdinalIgnoreCase))
            {
                item.DispatchedAt = clock.GetUtcNow(); await db.SaveChangesAsync(ct); processed++; continue;
            }

            if (recipients.Count > 0)
            {
                var (kind, title, body) = Notice(item, appointment);
                foreach (var accountId in recipients)
                    await notifications.CreateAsync(accountId, appointment.BranchId, kind,
                        title, body, appointment.Id.ToString(), null, $"/appointments/{appointment.Code}",
                        [NotificationChannel.InApp], $"appointment-event:{item.Id}:account:{accountId}", ct);
            }
            item.DispatchedAt = clock.GetUtcNow();
            await db.SaveChangesAsync(ct);
            processed++;
        }

        var now = clock.GetUtcNow();
        var due = await db.AppointmentReminders.Where(x => x.Status == "Pending" && x.DueAt <= now)
            .OrderBy(x => x.DueAt).Take(50).ToListAsync(ct);
        foreach (var candidate in due)
        {
            var appointment = await db.Appointments.SingleAsync(x => x.Id == candidate.AppointmentId, ct);
            var reminder = appointment.Reminders.Single(x => x.Id == candidate.Id);
            if (appointment == null || appointment.Version != reminder.AppointmentVersion
                || appointment.Status != AppointmentStatuses.Confirmed ||
                !(await RecipientsAsync(appointment, ct)).Contains(reminder.AccountId))
            {
                reminder.Status = "Superseded"; reminder.ProcessedAt = now;
            }
            else
            {
                var when = appointment.StartAt.ToOffset(ClinicTime.Offset)
                    .ToString("HH:mm dd/MM/yyyy", CultureInfo.InvariantCulture);
                await notifications.CreateAsync(reminder.AccountId, appointment.BranchId,
                    NotificationKind.ReminderUpcoming, "Nhắc lịch hẹn",
                    $"Bạn có lịch hẹn vào {when}.", appointment.Id.ToString(), null,
                    $"/appointments/{appointment.Code}", [NotificationChannel.InApp], $"reminder:{reminder.Id}", ct);
                reminder.Status = "Sent"; reminder.ProcessedAt = now;
            }
            await db.SaveChangesAsync(ct);
            processed++;
        }

        var deliveries = await db.NotificationDeliveries
            .Where(x => (x.Status == "Pending" || x.Status == "Retrying")
                && x.Channel != "InApp" && x.NextRetryAt <= now)
            .OrderBy(x => x.NextRetryAt).Take(50).ToListAsync(ct);
        foreach (var delivery in deliveries)
        {
            var row = await db.InAppNotifications.SingleAsync(x => x.Id == delivery.NotificationId, ct);
            var dto = await store.GetByIdAsync(row.PublicId, ct);
            if (dto == null) { delivery.Status = "Failed"; await db.SaveChangesAsync(ct); continue; }
            var channel = Enum.Parse<NotificationChannel>(delivery.Channel);
            var outcome = await external.SendAsync(channel, dto, ct);
            delivery.AttemptCount++;
            delivery.LastAttemptAt = now;
            if (outcome.Delivered)
            {
                delivery.Status = "Delivered"; delivery.NextRetryAt = null; delivery.LastError = null;
            }
            else if (delivery.AttemptCount >= 3)
            {
                delivery.Status = "Failed"; delivery.NextRetryAt = null;
                delivery.LastError = outcome.Error ?? "External delivery failed.";
                row.HasExternalFailure = true;
                db.StaffHandlingItems.Add(new StaffHandlingItem
                {
                    BranchId = row.BranchId, AppointmentId = row.AppointmentId, NotificationId = row.Id,
                    AttemptCount = delivery.AttemptCount, Error = delivery.LastError, CreatedAt = now
                });
            }
            else
            {
                delivery.Status = "Retrying"; delivery.LastError = outcome.Error ?? "External delivery failed.";
                delivery.NextRetryAt = now.AddMinutes(RetryMinutes[delivery.AttemptCount]);
            }
            await db.SaveChangesAsync(ct); processed++;
        }
        return processed;
    }

    // The notice of one outbox event, from the event type and the time it carries (falls back to the booking's time).
    private static (NotificationKind Kind, string Title, string Body) Notice(AppointmentOutboxEvent item, Appointment appointment)
    {
        var type = item.EventType;
        string When(params string[] names) => (EventTime(item.PayloadJson, names) ?? appointment.StartAt)
            .ToOffset(ClinicTime.Offset).ToString("HH:mm dd/MM/yyyy", CultureInfo.InvariantCulture);
        if (type.Equals("appointment.no_show_undone", StringComparison.OrdinalIgnoreCase))
            return (NotificationKind.NoShow, "Đã đính chính vắng mặt", $"Lịch hẹn vào {When("startAt")} không còn bị ghi nhận khách không tới.");
        if (type.Equals("appointment.no_show", StringComparison.OrdinalIgnoreCase))
            return (NotificationKind.NoShow, "Khách không tới", $"Lịch hẹn vào {When("startAt")} đã ghi nhận khách không tới.");
        if (type.Contains("cancel", StringComparison.OrdinalIgnoreCase))
            return (NotificationKind.AppointmentCancelled, "Lịch hẹn đã huỷ", $"Lịch hẹn vào {When("oldStart", "startAt")} đã được huỷ.");
        if (type.Contains("resched", StringComparison.OrdinalIgnoreCase))
            return (NotificationKind.AppointmentRescheduled, "Lịch hẹn đã đổi", $"Lịch hẹn của bạn đã được đổi sang {When("newStart")}.");
        return (NotificationKind.AppointmentBooked, "Đặt lịch thành công", $"Lịch hẹn của bạn vào {When("startAt")}.");
    }

    private static DateTimeOffset? EventTime(string payloadJson, string[] names)
    {
        if (string.IsNullOrWhiteSpace(payloadJson)) return null;
        try
        {
            using var payload = JsonDocument.Parse(payloadJson);
            if (payload.RootElement.ValueKind != JsonValueKind.Object) return null;
            foreach (var name in names)
                foreach (var property in payload.RootElement.EnumerateObject())
                    if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
                        && property.Value.ValueKind == JsonValueKind.String && property.Value.TryGetDateTimeOffset(out var value))
                        return value;
        }
        catch (JsonException) { }
        return null;
    }

    // Reminders of the booking as it is now: only a confirmed booking keeps them, one per current version, lead time and
    // recipient. Older versions and recipients no longer linked are superseded; reminders already sent stay sent.
    private void SyncReminders(Appointment appointment, IReadOnlyCollection<int> recipients)
    {
        var active = appointment.Status == AppointmentStatuses.Confirmed;
        foreach (var reminder in appointment.Reminders.Where(x => x.Status is "Pending" or "Retrying"))
            if (!active || reminder.AppointmentVersion != appointment.Version || !recipients.Contains(reminder.AccountId))
                reminder.Status = "Superseded";
        if (!active) return;
        foreach (var lead in ReminderMinutes)
        {
            var dueAt = appointment.StartAt.AddMinutes(-lead);
            if (dueAt <= clock.GetUtcNow()) continue;
            // One reminder per appointment version, lead time and recipient account (S26); reminders live in the appointment's JSONB.
            foreach (var accountId in recipients)
            {
                if (appointment.Reminders.Any(x => x.AppointmentVersion == appointment.Version && x.LeadMinutes == lead
                    && x.AccountId == accountId && x.Status != "Superseded")) continue;
                appointment.Reminders.Add(new AppointmentReminder
                {
                    AppointmentId = appointment.Id, AppointmentVersion = appointment.Version,
                    AccountId = accountId, LeadMinutes = lead,
                    DueAt = dueAt, CreatedAt = clock.GetUtcNow()
                });
            }
        }
    }

    private async Task<IReadOnlyList<int>> RecipientsAsync(Appointment appointment, CancellationToken ct)
    {
        var recipients = new HashSet<int>();
        if (appointment.BookerAccountId is { } booker) recipients.Add(booker);
        if (appointment.PatientId is { } patientId)
            foreach (var accountId in await db.PatientAccountLinks.AsNoTracking()
                .Where(x => x.PatientId == patientId && x.Status == PatientLinkStatus.Verified)
                .Select(x => x.AccountId).ToListAsync(ct))
                recipients.Add(accountId);
        return recipients.ToArray();
    }
}

public sealed class AppointmentNotificationWorker(
    IServiceScopeFactory scopes, ILogger<AppointmentNotificationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<IAppointmentNotificationDispatcher>()
                    .ProcessPendingAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
            catch (Exception error) { logger.LogError(error, "Appointment notification dispatcher failed."); }
            await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
        }
    }
}

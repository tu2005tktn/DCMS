using DCMS.Application.Features.Notifications;
using DCMS.Application.Features.Reception;
using Microsoft.AspNetCore.SignalR;

namespace DCMS.Api.Features.Realtime;

/// <summary>Tên các group SignalR, dùng chung cho hub (join) và notifier (gửi).</summary>
public static class RealtimeGroups
{
    public static string Account(int accountId) => $"account:{accountId}";
    public static string StaffBranch(int branchId) => $"staff:branch:{branchId}";
    public static string SupportHandlers(int branchId) => $"staff:support:branch:{branchId}";
    public static string ReceptionQueue(QueueWatch watch) => watch.DentistId is int dentistId
        ? $"staff:reception:branch:{watch.BranchId}:dentist:{dentistId}" : $"staff:reception:branch:{watch.BranchId}";
}

/// <summary>
/// SignalR implementation của <see cref="IRealtimeNotifier"/>.
/// Inject <see cref="IHubContext{NotificationsHub}"/> rồi forward tới groups tương ứng.
/// </summary>
public sealed class SignalRRealtimeNotifier(IHubContext<NotificationsHub> hub) : IRealtimeNotifier
{
    public Task SendToAccountAsync(int accountId, string method, object payload, CancellationToken ct = default)
        => hub.Clients.Group(RealtimeGroups.Account(accountId)).SendAsync(method, payload, ct);

    public Task SendToStaffBranchAsync(int branchId, string method, object payload, CancellationToken ct = default)
        => hub.Clients.Group(RealtimeGroups.StaffBranch(branchId)).SendAsync(method, payload, ct);

    public Task SendToSupportHandlersAsync(int branchId, string method, object payload, CancellationToken ct = default)
        => hub.Clients.Group(RealtimeGroups.SupportHandlers(branchId)).SendAsync(method, payload, ct);

    public Task SendToReceptionQueueAsync(int branchId, int dentistId, string method, object payload, CancellationToken ct = default)
        => hub.Clients.Groups([RealtimeGroups.ReceptionQueue(new(branchId, null)), RealtimeGroups.ReceptionQueue(new(branchId, dentistId))])
            .SendAsync(method, payload, ct);

    public Task SendToAllAsync(string method, object payload, CancellationToken ct = default)
        => hub.Clients.All.SendAsync(method, payload, ct);
}

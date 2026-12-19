using DCMS.Application.Features.Appointments;
using DCMS.Application.Features.Notifications;
using DCMS.Application.Features.Reception;
using Microsoft.AspNetCore.SignalR;

namespace DCMS.Api.Features.Realtime;

/// <summary>
/// Staff group resolver — các group nhân viên mà một kết nối được join:
///  - <c>staff:branch:{id}</c>: chi nhánh account staff đang được phân công (<see cref="IStaffBranchQuery"/>).
///  - <c>staff:support:branch:{id}</c>: chỉ những chi nhánh mà API hộp thư hỗ trợ cho account này xem
///    (quyền appointments.support.handle theo phạm vi chi nhánh), để sự kiện yêu cầu hỗ trợ không tới người không có quyền.
///  - <c>staff:reception:branch:{id}</c> / <c>staff:reception:branch:{id}:dentist:{employeeId}</c>: hàng chờ mà API
///    tiếp nhận cho account này đọc (quyền reception.read; bác sĩ chỉ lượt khám của mình).
/// Lỗi ở phần nào thì bỏ group của phần đó (kết nối vẫn được giữ).
/// </summary>
internal static class StaffBranchResolver
{
    public static async Task<IReadOnlyList<string>> ResolveAsync(int accountId, HubCallerContext context, IServiceProvider services)
    {
        var groups = new List<string>();
        using var scope = services.CreateScope();
        try
        {
            var branches = scope.ServiceProvider.GetRequiredService<IStaffBranchQuery>();
            groups.AddRange((await branches.ActiveBranchIdsAsync(accountId, context.ConnectionAborted))
                .Select(RealtimeGroups.StaffBranch));
        }
        catch { /* không join group chi nhánh */ }
        try
        {
            var support = scope.ServiceProvider.GetRequiredService<ISupportRequestService>();
            groups.AddRange((await support.HandlerBranchIdsAsync(accountId, context.ConnectionAborted))
                .Select(RealtimeGroups.SupportHandlers));
        }
        catch { /* không join group hỗ trợ */ }
        try
        {
            var reception = scope.ServiceProvider.GetRequiredService<IReceptionService>();
            groups.AddRange((await reception.QueueWatchesAsync(accountId, context.ConnectionAborted))
                .Select(RealtimeGroups.ReceptionQueue));
        }
        catch { /* không join group hàng chờ */ }
        return groups;
    }
}

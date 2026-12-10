using DCMS.Application.Features.Notifications;
using Microsoft.AspNetCore.SignalR;

namespace DCMS.Api.Features.Realtime;

/// <summary>
/// Staff branch resolver — hỏi <see cref="IStaffBranchQuery"/> các chi nhánh mà account staff đang được phân công,
/// để hub chỉ join đúng các group chi nhánh. Lỗi bất kỳ thì không join group nào (kết nối vẫn được giữ).
/// </summary>
internal static class StaffBranchResolver
{
    public static async Task<IReadOnlyList<int>> ResolveAsync(int accountId, HubCallerContext context, IServiceProvider services)
    {
        try
        {
            using var scope = services.CreateScope();
            var branches = scope.ServiceProvider.GetRequiredService<IStaffBranchQuery>();
            return await branches.ActiveBranchIdsAsync(accountId, context.ConnectionAborted);
        }
        catch
        {
            return Array.Empty<int>();
        }
    }
}

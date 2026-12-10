using DCMS.Application.Features.Notifications;
using DCMS.Domain.Features.Scheduling;
using DCMS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DCMS.Infrastructure.Features.Notifications;

// Branches whose realtime group a staff account joins: active scheduling memberships in active branches.
// Inactive accounts and non-staff accounts get none.
public sealed class StaffBranchQuery(DcmsDbContext db) : IStaffBranchQuery
{
    public async Task<IReadOnlyList<int>> ActiveBranchIdsAsync(int accountId, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == accountId, ct);
        if (user is null || !user.IsActive || user.AccountType != "Staff") return Array.Empty<int>();
        return await (from member in db.SchedulingMembers.AsNoTracking()
                      join employee in db.Employees.AsNoTracking() on member.EmployeeId equals employee.Id
                      join branch in db.Set<SchedulingBranch>().AsNoTracking() on member.BranchId equals branch.Id
                      where employee.AccountId == accountId && member.Active && branch.Active
                      select member.BranchId).Distinct().ToArrayAsync(ct);
    }
}

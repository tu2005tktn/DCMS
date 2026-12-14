using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using DCMS.Application.Common;
using DCMS.Application.Features.Accounts;
using DCMS.Domain.Features.Accounts;
using DCMS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace DCMS.Infrastructure.Features.Accounts;

public sealed partial class AccountService(DcmsDbContext db, UserManager<ApplicationUser> users, DCMS.Application.Features.SystemSettings.ISettingsAccess access) : IAccountService
{
    public async Task<AccountPage> ListAsync(string? search, int page, int pageSize, string? role, string? status,
        string? sortBy, string? sortDirection, CancellationToken ct)
    {
        if (page < 1 || pageSize is < 1 or > 100 || page > int.MaxValue / pageSize || search?.Length > 160) Invalid("Phân trang hoặc tìm kiếm");
        role = Clean(role); status = Clean(status); sortBy = Clean(sortBy) ?? "id";
        sortDirection = Clean(sortDirection) ?? "asc";
        if (role != null && !AccountRoles.All.Contains(role)) Invalid("Vai trò");
        if (status != null && status is not ("Active" or "Locked")) Invalid("Trạng thái");
        if (sortDirection is not ("asc" or "desc")) Invalid("Sắp xếp");
        var query = from user in db.Users.AsNoTracking()
                    join profile in db.Employees.AsNoTracking() on user.Id equals profile.AccountId into profiles
                    from profile in profiles.DefaultIfEmpty()
                    select new { User = user, EmployeeCode = profile == null ? null : profile.EmployeeCode };
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToUpperInvariant();
            var phone = ContactRules.NormalizePhone(search)!;
            query = query.Where(x => x.User.Id.ToString() == term || (x.User.UserName != null && x.User.UserName.ToUpper().Contains(term))
                || x.User.FullName.ToUpper().Contains(term) || (x.EmployeeCode != null && x.EmployeeCode.Contains(term))
                || (x.User.Email != null && x.User.Email.ToUpper().Contains(term))
                || (phone != "" && x.User.PhoneNumber != null && x.User.PhoneNumber.Trim().Replace(" ", "").Replace("-", "").Replace("(", "").Replace(")", "").Contains(phone)));
        }
        if (status != null) query = query.Where(x => x.User.IsActive == (status == "Active"));
        if (role != null) query = query.Where(x => db.UserRoles.Any(ur => ur.UserId == x.User.Id
            && db.Roles.Any(r => r.Id == ur.RoleId && r.Name == role)));
        var total = await query.CountAsync(ct);
        var descending = sortDirection == "desc";
        var ordered = sortBy switch
        {
            "id" => descending ? query.OrderByDescending(x => x.User.Id) : query.OrderBy(x => x.User.Id),
            "employeeCode" => descending ? query.OrderByDescending(x => x.EmployeeCode) : query.OrderBy(x => x.EmployeeCode),
            "userName" => descending ? query.OrderByDescending(x => x.User.UserName!.ToUpper()) : query.OrderBy(x => x.User.UserName!.ToUpper()),
            "fullName" => descending ? query.OrderByDescending(x => x.User.FullName) : query.OrderBy(x => x.User.FullName),
            "email" => descending ? query.OrderByDescending(x => x.User.Email == null ? null : x.User.Email.ToUpper()) : query.OrderBy(x => x.User.Email == null ? null : x.User.Email.ToUpper()),
            "phone" => descending ? query.OrderByDescending(x => x.User.PhoneNumber) : query.OrderBy(x => x.User.PhoneNumber),
            "isActive" => descending ? query.OrderByDescending(x => x.User.IsActive) : query.OrderBy(x => x.User.IsActive),
            "updatedAt" => descending ? query.OrderByDescending(x => x.User.UpdatedAt) : query.OrderBy(x => x.User.UpdatedAt),
            _ => throw new BusinessException(400, SystemMessages.Get("MSG04", "Sắp xếp"))
        };
        var items = await ordered.ThenBy(x => x.User.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var ids = items.Select(x => x.User.Id).ToArray();
        var roles = await (from ur in db.UserRoles join assignedRole in db.Roles on ur.RoleId equals assignedRole.Id
            where ids.Contains(ur.UserId) select new { ur.UserId, assignedRole.Name }).ToListAsync(ct);
        return new(items.Select(x => Map(x.User, roles.Where(r => r.UserId == x.User.Id).Select(r => r.Name!),
            x.EmployeeCode)).ToArray(), total, page, pageSize);
    }

    public async Task<AccountDto> DetailAsync(int id, CancellationToken ct)
    {
        var user = await GetAsync(id, ct);
        var code = await db.Employees.Where(x => x.AccountId == id).Select(x => x.EmployeeCode).SingleOrDefaultAsync(ct);
        return Map(user, await users.GetRolesAsync(user), code);
    }

    public async Task<AccountChange> CreateAsync(int actorId, CreateStaffRequest request, CancellationToken ct)
    {
        ValidateDetails(request.UserName, request.FullName, request.Email, request.Phone);
        ValidateRoles(request.Roles);
        if (string.IsNullOrWhiteSpace(request.EmployeeCode) || !EmployeeCodePattern().IsMatch(request.EmployeeCode.Trim()))
            Invalid("Mã nhân viên");
        if (string.IsNullOrWhiteSpace(request.Password)) Invalid("Mật khẩu");
        if (request.Password.Length > 256) Invalid("Mật khẩu");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await RequireAdminAsync(actorId, ct);
        await GuardPrivilegedAsync(actorId, request.Roles, ct);
        await CheckUserNameAsync(request.UserName, null, ct);
        var normalizedCode = request.EmployeeCode.Trim().ToUpperInvariant();
        if (await db.Employees.AnyAsync(x => x.EmployeeCode == normalizedCode, ct))
            throw new BusinessException(409, StaffAccountConflicts.ForField("employeeCode"));
        await CheckContactsAsync(request.Email, request.Phone, null, ct);
        var now = DateTimeOffset.UtcNow;
        var user = new ApplicationUser
        {
            UserName = request.UserName.Trim(), FullName = request.FullName.Trim(), Email = Clean(request.Email),
            PhoneNumber = Clean(request.Phone), AccountType = "Staff", CreatedAt = now, UpdatedAt = now
        };
        Check(await users.CreateAsync(user, request.Password));
        Check(await users.AddToRolesAsync(user, request.Roles.Distinct()));
        var employee = new EmployeeProfile
        {
            AccountId = user.Id, EmployeeCode = request.EmployeeCode.Trim().ToUpperInvariant(), FullName = user.FullName
        };
        db.Employees.Add(employee);
        var account = Map(user, request.Roles, employee.EmployeeCode);
        AddAudit(actorId, user.Id, "CreateStaff", "Tạo tài khoản nhân viên", null, account);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new(account, SystemMessages.Get("MSG11"));
    }

    public async Task<AccountChange> UpdateAsync(int actorId, int id, UpdateStaffRequest request, CancellationToken ct)
    {
        ValidateDetails(request.UserName, request.FullName, request.Email, request.Phone);
        ValidateRoles(request.Roles);
        ValidateReason(request.Reason);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await RequireAdminAsync(actorId, ct);
        var user = await GetAsync(id, ct);
        if (user.AccountType != "Staff") Forbidden();
        CheckVersion(user, request.Version);
        await CheckUserNameAsync(request.UserName, id, ct);
        await CheckContactsAsync(request.Email, request.Phone, id, ct);
        var employee = await db.Employees.SingleAsync(x => x.AccountId == id, ct);
        var oldRoles = await users.GetRolesAsync(user);
        // GBR-006: nobody raises (or drops) their own role, and privileged accounts are only touched by a peer.
        if (id == actorId && !oldRoles.ToHashSet().SetEquals(request.Roles)) Forbidden();
        await GuardPrivilegedAsync(actorId, oldRoles.Union(request.Roles), ct);
        if (user.IsActive && oldRoles.Contains(AccountRoles.ClinicOwner) && !request.Roles.Contains(AccountRoles.ClinicOwner))
            await KeepAnOwnerAsync(id, ct);
        await KeepGroupRoleAsync(id, request.Roles, ct);
        var before = Map(user, oldRoles, employee.EmployeeCode);
        user.UserName = request.UserName.Trim();
        user.FullName = request.FullName.Trim();
        user.Email = Clean(request.Email);
        user.PhoneNumber = Clean(request.Phone);
        // A contact edit must never imply new contact verification.
        if (before.Email != user.Email) user.EmailConfirmed = false;
        if (before.Phone != user.PhoneNumber) user.PhoneNumberConfirmed = false;
        user.Version++;
        user.UpdatedAt = DateTimeOffset.UtcNow;
        Check(await users.UpdateAsync(user));
        Check(await users.RemoveFromRolesAsync(user, oldRoles.Except(request.Roles)));
        Check(await users.AddToRolesAsync(user, request.Roles.Except(oldRoles)));
        employee.FullName = user.FullName;
        var account = Map(user, request.Roles, employee.EmployeeCode);
        AddAudit(actorId, id, "UpdateStaff", request.Reason.Trim(), before, account);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new(account, SystemMessages.Get("MSG11"));
    }

    public async Task<AccountChange> SetStateAsync(int actorId, int id, AccountStateRequest request, CancellationToken ct)
    {
        ValidateReason(request.Reason);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await RequireAdminAsync(actorId, ct);
        var user = await GetAsync(id, ct);
        CheckVersion(user, request.Version);
        var roles = await users.GetRolesAsync(user);
        if (id == actorId) Forbidden();   // locking or unlocking yourself is never allowed
        await GuardPrivilegedAsync(actorId, roles, ct);
        if (request.Locked && user.IsActive && roles.Contains(AccountRoles.ClinicOwner)) await KeepAnOwnerAsync(id, ct);
        var employeeCode = await db.Employees.Where(x => x.AccountId == id).Select(x => x.EmployeeCode).SingleOrDefaultAsync(ct);
        var before = Map(user, roles, employeeCode);
        user.IsActive = !request.Locked;
        user.Version++;
        user.UpdatedAt = DateTimeOffset.UtcNow;
        Check(await users.UpdateAsync(user));
        if (request.Locked)
        {
            var now = DateTimeOffset.UtcNow;
            AccountSessions.Revoke(user, now);
        }
        var account = Map(user, roles, employeeCode);
        AddAudit(actorId, id, request.Locked ? "Lock" : "Unlock", request.Reason.Trim(), before, account);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new(account, SystemMessages.Get(request.Locked ? "MSG12" : "MSG13"));
    }

    public async Task<IReadOnlyList<AccountAuditDto>> AuditAsync(int id, CancellationToken ct)
    {
        await GetAsync(id, ct);
        return await (from audit in db.AccountAudits.AsNoTracking()
                      join actor in db.Users on audit.ActorId equals actor.Id
                      where audit.TargetId == id orderby audit.Id descending
                      select new AccountAuditDto(audit.Id, audit.ActorId, audit.TargetId, audit.OccurredAt,
                          audit.Action, audit.Reason, audit.BeforeJson, audit.AfterJson,
                          actor.UserName!, actor.FullName)).Take(100).ToListAsync(ct);
    }

    private async Task CheckContactsAsync(string? email, string? phone, int? excludeId, CancellationToken ct)
    {
        var normalizedEmail = users.NormalizeEmail(Clean(email));
        var normalizedPhone = ContactRules.NormalizePhone(phone);
        if (normalizedEmail != null && await db.Users.AnyAsync(x => (!excludeId.HasValue || x.Id != excludeId.Value)
            && x.Email != null && x.Email.ToUpper() == normalizedEmail, ct))
            throw new BusinessException(409, StaffAccountConflicts.ForField("email"));
        if (normalizedPhone != null && await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (
                SELECT 1 FROM "USER_ACCOUNT"
                WHERE (CAST({excludeId} AS integer) IS NULL OR "Id" <> CAST({excludeId} AS integer))
                  AND NULLIF(regexp_replace(btrim("PhoneNumber"), '[ ()-]', '', 'g'), '') = {normalizedPhone}
            ) AS "Value"
            """).SingleAsync(ct))
            throw new BusinessException(409, StaffAccountConflicts.ForField("phone"));
    }

    private async Task CheckUserNameAsync(string name, int? excludeId, CancellationToken ct)
    {
        var normalized = users.NormalizeName(name.Trim());
        if (await db.Users.AnyAsync(x => (!excludeId.HasValue || x.Id != excludeId.Value)
            && x.UserName != null && x.UserName.ToUpper() == normalized, ct))
            throw new BusinessException(409, StaffAccountConflicts.ForField("userName"));
    }

    private async Task RequireAdminAsync(int actorId, CancellationToken ct)
    {
        var actor = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == actorId && x.IsActive, ct);
        if (actor == null) Forbidden();
        // Staff in an access group act through their accounts.* grants, never their role.
        var state = actor!.AccountType == "Staff" ? await access.ResolveAsync(actorId, ct) : null;
        if (state is { GrantDriven: true } ? !state.Permissions.Any(x => x.StartsWith("accounts.")) : !await users.IsInRoleAsync(actor!, AccountRoles.Admin)) Forbidden();
    }

    // Admin and Clinic Owner accounts are privileged: only an Admin, or someone who already holds that role,
    // may give it, take it away, or edit or lock an account that has it. An accounts.* grant alone is not enough.
    private static readonly string[] PrivilegedRoles = [AccountRoles.Admin, AccountRoles.ClinicOwner];

    private async Task GuardPrivilegedAsync(int actorId, IEnumerable<string> roles, CancellationToken ct)
    {
        var touched = roles.Intersect(PrivilegedRoles).ToArray();
        if (touched.Length == 0) return;
        var actor = await db.Users.AsNoTracking().SingleAsync(x => x.Id == actorId, ct);
        var own = await users.GetRolesAsync(actor);
        if (!own.Contains(AccountRoles.Admin) && touched.Any(x => !own.Contains(x))) Forbidden();
    }

    // An access group only works while the staff member holds its base role; dropping that role would silently
    // leave them with no permission at all, so the group must be changed first (system test 13/12/2026).
    private async Task KeepGroupRoleAsync(int id, string[] roles, CancellationToken ct)
    {
        var effective = AccountRoles.Effective(roles);
        if (effective.Contains(AccountRoles.ClinicOwner)) return;   // the owner does not use access groups
        var group = await (from a in db.Set<DCMS.Domain.Features.SystemSettings.StaffAccessAssignment>().AsNoTracking()
                           join g in db.Set<DCMS.Domain.Features.SystemSettings.AccessGroup>().AsNoTracking() on a.GroupId equals g.Id
                           where a.AccountId == id && g.Active
                           select new { g.Name, g.BaseRole }).SingleOrDefaultAsync(ct);
        if (group == null || effective.Contains(group.BaseRole)) return;
        throw new BusinessException(409, new SystemMessage("ACCOUNT_GROUP_ROLE",
            $"Nhân viên đang thuộc nhóm quyền \"{group.Name}\" có vai trò nền {RoleLabel(group.BaseRole)}. Hãy chuyển nhân viên sang nhóm quyền phù hợp trước khi bỏ vai trò này."));
    }

    private static string RoleLabel(string role) => role switch
    {
        AccountRoles.Dentist => "Nha sĩ", AccountRoles.ClinicAssistant => "Trợ lý phòng khám",
        AccountRoles.Admin => "Quản trị viên", AccountRoles.ClinicOwner => "Chủ phòng khám", _ => role
    };

    private async Task KeepAnOwnerAsync(int id, CancellationToken ct)
    {
        var owners = await users.GetUsersInRoleAsync(AccountRoles.ClinicOwner);
        if (!owners.Any(x => x.Id != id && x.IsActive))
            throw new BusinessException(409, new SystemMessage("ACCOUNT_LAST_OWNER",
                "Phòng khám cần ít nhất một Chủ phòng khám đang hoạt động. Vui lòng gán vai trò này cho người khác trước."));
    }

    private async Task<ApplicationUser> GetAsync(int id, CancellationToken ct) =>
        await db.Users.SingleOrDefaultAsync(x => x.Id == id, ct)
        ?? throw new BusinessException(404, SystemMessages.Get("MSG01"));

    private static void CheckVersion(ApplicationUser user, int version)
    {
        if (user.Version != version) throw new BusinessException(409, SystemMessages.Get("MSG41"));
    }

    private static void ValidateDetails(string? name, string? fullName, string? email, string? phone)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new BusinessException(400, SystemMessages.Get("MSG02", "Tên đăng nhập"));
        if (!UserNamePattern().IsMatch(name.Trim())) Invalid("Tên đăng nhập");
        if (string.IsNullOrWhiteSpace(fullName)) throw new BusinessException(400, SystemMessages.Get("MSG02", "Họ tên"));
        if (fullName.Length > 160) throw new BusinessException(400, SystemMessages.Get("MSG03", "Họ tên", 160));
        ContactRules.Validate(email, phone, required: true);
    }

    private static void ValidateRoles(string[]? roles)
    {
        if (roles == null || roles.Length == 0 || roles.Length > AccountRoles.Staff.Length
            || roles.Distinct().Count() != roles.Length || roles.Any(x => !AccountRoles.Staff.Contains(x))) Forbidden();
    }

    private static void ValidateReason(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessException(400, SystemMessages.Get("MSG02", "Lý do"));
        if (reason.Length > 500) throw new BusinessException(400, SystemMessages.Get("MSG03", "Lý do", 500));
    }

    private static void Check(IdentityResult result)
    {
        if (result.Succeeded) return;
        if (result.Errors.Any(x => x.Code == "ConcurrencyFailure")) throw new BusinessException(409, SystemMessages.Get("MSG41"));
        if (result.Errors.Any(x => x.Code == "DuplicateUserName")) throw new BusinessException(409, StaffAccountConflicts.ForField("userName"));
        if (result.Errors.Any(x => x.Code == "DuplicateEmail")) throw new BusinessException(409, StaffAccountConflicts.ForField("email"));
        if (result.Errors.Any(x => x.Code.StartsWith("Duplicate", StringComparison.Ordinal))) throw new BusinessException(409, SystemMessages.Get("MSG46"));
        if (result.Errors.Any(x => x.Code.StartsWith("Password", StringComparison.Ordinal))) throw new BusinessException(400, SystemMessages.Get("MSG39"));
        Invalid("Thông tin tài khoản");
    }

    private void AddAudit(int actor, int target, string action, string reason, AccountDto? before, AccountDto after) =>
        db.AccountAudits.Add(new AccountAudit
        {
            ActorId = actor, TargetId = target, Action = action, Reason = reason, OccurredAt = DateTimeOffset.UtcNow,
            BeforeJson = JsonSerializer.Serialize(before), AfterJson = JsonSerializer.Serialize(after)
        });

    private static AccountDto Map(ApplicationUser user, IEnumerable<string> roles, string? code) =>
        new(user.Id, user.UserName!, user.FullName, user.Email, user.PhoneNumber, user.AccountType, user.IsActive,
            user.Version, roles.Order(StringComparer.Ordinal).ToArray(), code, user.CreatedAt, user.UpdatedAt);
    private static string? Clean(string? value) => ContactRules.Clean(value);
    private static void Invalid(string field) => throw new BusinessException(400, SystemMessages.Get("MSG04", field));
    private static void Forbidden() => throw new BusinessException(403, SystemMessages.Get("MSG05"));
    [GeneratedRegex(@"^[A-Za-z0-9._-]{3,64}$")] private static partial Regex UserNamePattern();
    [GeneratedRegex(@"^[A-Za-z0-9_-]{1,40}$")] private static partial Regex EmployeeCodePattern();
}

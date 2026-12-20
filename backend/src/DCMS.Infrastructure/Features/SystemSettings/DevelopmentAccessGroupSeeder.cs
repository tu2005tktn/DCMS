using DCMS.Application.Features.SystemSettings;
using DCMS.Domain.Features.Accounts;
using DCMS.Domain.Features.SystemSettings;
using DCMS.Infrastructure.Features.Accounts;
using DCMS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace DCMS.Infrastructure.Features.SystemSettings;

// Development seed of the dynamic permissions (access groups) from the role/action matrix in
// docs/specs/PERMISSION-MATRIX-SEED.md. One group per staff role; demo staff without a group are assigned to the group of
// their single role for every branch they belong to. Clinic Owner is never limited by a group, so it has none.
public sealed class DevelopmentAccessGroupSeeder(DcmsDbContext db, UserManager<ApplicationUser> users, TimeProvider clock)
{
    public sealed record SeedGroup(Guid Id, string Code, string Name, string BaseRole, string Description, string[] Grants);

    public static readonly SeedGroup[] Groups =
    [
        new(Guid.Parse("6f1c2a4e-3b7d-4c55-9a10-0d5e7a11a001"), "MATRIX-ADMIN", "Quản trị hệ thống (ma trận)", AccountRoles.Admin,
            "Tài khoản nhân viên, vai trò / nhóm quyền và báo cáo phòng khám.",
        [
            "accounts.manage", "accounts.read", "accounts.create", "accounts.update", "accounts.state", "accounts.audit",
            "settings.read", "access-groups.read", "access-groups.manage", "staff.access.assign",
            "finance.read", "finance.statistics.read", "finance.work-statistics.read"
        ]),
        new(Guid.Parse("6f1c2a4e-3b7d-4c55-9a10-0d5e7a11a002"), "MATRIX-DENTIST", "Bác sĩ (ma trận)", AccountRoles.Dentist,
            "Lịch làm việc, khám, tài liệu lâm sàng, AI X-quang, điều trị, đơn thuốc, danh mục dịch vụ.",
        [
            "working-schedules.read", "working-schedules.manage",
            "appointments.read",
            // Read prerequisites: the clinical workspace opens the patient and the waiting queue.
            "patients.read", "reception.read",
            "examinations.read", "examinations.manage",
            "documents.read", "documents.upload", "documents.review", "documents.delete", "investigations.results.receive",
            "treatment.read", "treatment.dossiers.create", "treatment.dossiers.update", "treatment.dossiers.delete",
            "treatment.items.create", "treatment.items.update", "treatment.items.price", "treatment.items.delete",
            "treatment.plan.manage", "treatment.revisions.manage", "treatment.visits.manage",
            "treatment.actuals.create", "treatment.actuals.update", "treatment.actuals.delete", "treatment.progress.manage",
            "treatment.templates.read", "treatment.templates.manage",
            "treatment.lab.read", "treatment.lab.track", "treatment.lab.manage",
            "prescriptions.read", "prescriptions.manage",
            "settings.read", "treatment.prices.read", "treatment.prices.manage", "catalog.services.export", "catalog.materials.read",
            // A dentist may treat and settle the whole dossier alone (clinic decision).
            "finance.read", "finance.payments.create"
        ]),
        new(Guid.Parse("6f1c2a4e-3b7d-4c55-9a10-0d5e7a11a003"), "MATRIX-ASSISTANT", "Trợ lý phòng khám (ma trận)", AccountRoles.ClinicAssistant,
            "Lịch hẹn, tiếp nhận, hồ sơ hành chính, liên kết, tải tài liệu, nhận kết quả cận lâm sàng, thanh toán, CSKH, hỗ trợ, danh mục thuốc.",
        [
            "appointments.read", "appointments.create", "appointments.reschedule", "appointments.cancel", "appointments.no-show",
            "appointments.support.handle",
            "reception.read", "reception.check-in",
            "patients.read", "patients.manage", "patients.create", "patients.update", "patients.archive",
            "patient-links.read", "patient-links.verify",
            "examinations.read", "documents.read", "documents.upload",
            // Records results of outside lab / imaging orders into the visit (parent grant: examinations.read).
            "investigations.results.receive",
            // Payments live on the treatment sheet: view the dossier, record cash / PayOS payments, read prescriptions to dispense.
            "treatment.read", "finance.read", "finance.payments.create", "prescriptions.read",
            // Lab work: send the order to the lab and record it back (swimlane D, E); creating orders stays with the dentist.
            "treatment.lab.read", "treatment.lab.track",
            "care-tasks.read", "care-tasks.manage", "care-tasks.escalate",
            "settings.read", "catalog.medicines.read"
        ])
    ];

    private static readonly (string UserName, string Role)[] DemoAssignments =
    [
        ("admin.demo", AccountRoles.Admin), ("dentist.demo", AccountRoles.Dentist), ("dentist2.demo", AccountRoles.Dentist),
        ("dentist.b.demo", AccountRoles.Dentist), ("dentist.b2.demo", AccountRoles.Dentist),
        ("assistant.demo", AccountRoles.ClinicAssistant), ("assistant2.demo", AccountRoles.ClinicAssistant), ("assistant.b.demo", AccountRoles.ClinicAssistant)
    ];

    public async Task<string> SeedAsync(CancellationToken ct = default)
    {
        foreach (var group in Groups)
        {
            var unknown = group.Grants.Where(x => !SettingsGrants.Exists(x)).ToArray();
            if (unknown.Length > 0) throw new InvalidOperationException($"{group.Code}: unknown grants {string.Join(", ", unknown)}");
            var missingParent = SettingsGrants.Definitions.Where(x => group.Grants.Contains(x.Key) && x.Parent != null && !group.Grants.Contains(x.Parent)).Select(x => x.Key).ToArray();
            if (missingParent.Length > 0) throw new InvalidOperationException($"{group.Code}: parent grant missing for {string.Join(", ", missingParent)}");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var groupsCreated = 0; var groupsUpdated = 0; var assigned = 0;
        foreach (var seed in Groups)
        {
            var row = await db.Set<AccessGroup>().SingleOrDefaultAsync(x => x.Id == seed.Id || x.Code == seed.Code, ct);
            if (row == null)
            {
                row = new AccessGroup { Id = seed.Id, Code = seed.Code, Name = seed.Name, BaseRole = seed.BaseRole, Description = seed.Description };
                row.Grants.AddRange(seed.Grants.Select(x => new AccessGroupGrant { GroupId = seed.Id, Permission = x }));
                db.Add(row); groupsCreated++;
                continue;
            }
            // Repeatable: the matrix is the source of truth for these seed groups, so grants are reset to it.
            var changed = !row.Active || row.Name != seed.Name || row.Description != seed.Description
                || !row.Grants.Select(x => x.Permission).ToHashSet().SetEquals(seed.Grants);
            if (row.BaseRole != seed.BaseRole) throw new InvalidOperationException($"{seed.Code} exists with base role {row.BaseRole}.");
            if (!changed) continue;
            row.Name = seed.Name; row.Description = seed.Description; row.Active = true;
            // Grants is a jsonb column; assign a new list so the change is tracked.
            row.Grants = seed.Grants.Select(x => new AccessGroupGrant { GroupId = row.Id, Permission = x }).ToList();
            row.Version++; groupsUpdated++;
        }
        await db.SaveChangesAsync(ct);

        foreach (var (userName, role) in DemoAssignments)
        {
            var user = await db.Users.SingleOrDefaultAsync(x => x.UserName == userName && x.AccountType == "Staff", ct);
            if (user == null) continue;
            var roles = AccountRoles.Effective(await users.GetRolesAsync(user));
            // Only single-role demo staff; never override a group someone assigned by hand.
            if (roles.Contains(AccountRoles.ClinicOwner) || roles.Count(x => AccountRoles.Staff.Contains(x)) != 1 || !roles.Contains(role)) continue;
            if (await db.Set<StaffAccessAssignment>().AnyAsync(x => x.AccountId == user.Id, ct)) continue;
            var employee = await db.Employees.AsNoTracking().SingleOrDefaultAsync(x => x.AccountId == user.Id, ct);
            if (employee == null) continue;
            var branches = await db.SchedulingMembers.AsNoTracking().Where(x => x.EmployeeId == employee.Id && x.Active)
                .Select(x => x.BranchId).Distinct().OrderBy(x => x).ToArrayAsync(ct);
            var group = Groups.Single(x => x.BaseRole == role);
            var groupId = (await db.Set<AccessGroup>().SingleAsync(x => x.Code == group.Code, ct)).Id;
            db.Add(new StaffAccessAssignment { AccountId = user.Id, GroupId = groupId, BranchIds = branches });
            user.Version++; user.UpdatedAt = clock.GetUtcNow(); assigned++;
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return $"Access groups: {groupsCreated} created, {groupsUpdated} updated; {assigned} demo staff assigned.";
    }
}

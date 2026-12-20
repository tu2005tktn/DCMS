using DCMS.Application.Features.SystemSettings;
using DCMS.Domain.Features.Patients;
using DCMS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DCMS.Infrastructure.Features.Patients;

// Patients a staff member may open. Every service that acts on a patient id sent by the client uses this rule, so nobody
// writes for a patient whose profile answers 404 to them.
internal static class PatientScope
{
    // Chủ thấy tất cả; nhân viên khác thấy bệnh nhân có lịch hẹn/lượt khám/hồ sơ điều trị tại chi nhánh được gán,
    // hoặc chưa có hoạt động ở chi nhánh nào (docs/specs/S58-BRANCHES-AND-CHAIRS.md §5).
    public static IQueryable<PatientProfile> Visible(DcmsDbContext db, PermissionState scope)
    {
        var all = db.Patients.AsNoTracking();
        if (scope.Owner) return all;
        var branches = scope.BranchIds;
        var mine = db.Appointments.Where(a => a.PatientId != null && branches.Contains(a.BranchId)).Select(a => a.PatientId!.Value)
            .Union(db.Visits.Where(v => branches.Contains(v.BranchId)).Select(v => v.PatientId))
            .Union(db.TreatmentDossiers.Where(d => branches.Contains(d.BranchId)).Select(d => d.PatientId));
        var any = db.Appointments.Where(a => a.PatientId != null).Select(a => a.PatientId!.Value)
            .Union(db.Visits.Select(v => v.PatientId)).Union(db.TreatmentDossiers.Select(d => d.PatientId));
        return all.Where(x => mine.Contains(x.Id) || !any.Contains(x.Id));
    }
}

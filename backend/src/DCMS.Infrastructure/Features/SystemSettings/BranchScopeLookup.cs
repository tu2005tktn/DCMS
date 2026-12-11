using DCMS.Application.Features.SystemSettings;
using DCMS.Domain.Features.Scheduling;
using DCMS.Domain.Features.Treatment;
using DCMS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DCMS.Infrastructure.Features.SystemSettings;

// Queries behind the screen-permission branch check (Api ScreenPermissionScope). Each returns the owning branch of one
// record, or null when the record does not exist; the caller decides what a missing record means.
public sealed class BranchScopeLookup(DcmsDbContext db) : IBranchScopeLookup
{
    public Task<int?> VisitBranchAsync(Guid visitId, CancellationToken ct) =>
        db.Visits.Where(x => x.Id == visitId).Select(x => (int?)x.BranchId).SingleOrDefaultAsync(ct);

    public Task<int?> DossierBranchAsync(Guid dossierId, CancellationToken ct) =>
        db.TreatmentDossiers.Where(x => x.Id == dossierId).Select(x => (int?)x.BranchId).SingleOrDefaultAsync(ct);

    public Task<int?> AppointmentBranchAsync(Guid appointmentId, CancellationToken ct) =>
        db.Appointments.Where(x => x.Id == appointmentId).Select(x => (int?)x.BranchId).SingleOrDefaultAsync(ct);

    // Appointment routes accept either the public code or the id in the same segment.
    public Task<int?> AppointmentBranchByCodeAsync(string code, Guid appointmentId, CancellationToken ct) =>
        db.Appointments.Where(x => x.Code == code || x.Id == appointmentId).Select(x => (int?)x.BranchId).SingleOrDefaultAsync(ct);

    public Task<int?> TreatmentTemplateBranchAsync(Guid templateId, CancellationToken ct) =>
        db.Set<TreatmentTemplate>().Where(x => x.Id == templateId).Select(x => (int?)x.BranchId).SingleOrDefaultAsync(ct);

    public Task<int?> CareTaskBranchAsync(Guid careTaskId, CancellationToken ct) =>
        db.Set<CareTask>().Where(x => x.Id == careTaskId).Select(x => (int?)x.BranchId).SingleOrDefaultAsync(ct);

    public Task<int?> ServiceBranchAsync(int serviceId, CancellationToken ct) =>
        db.Set<SchedulingService>().Where(x => x.Id == serviceId).Select(x => (int?)x.BranchId).SingleOrDefaultAsync(ct);

    public async Task<string?> SheetDraftKindAsync(Guid rowId, CancellationToken ct) =>
        (await db.TreatmentSheetDrafts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == rowId, ct))?.Kind;
}

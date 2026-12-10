using System.Text.Json;
using DCMS.Application.Features.Examinations;
using DCMS.Domain.Features.Examinations;
using DCMS.Domain.Features.Scheduling;
using Microsoft.EntityFrameworkCore;

namespace DCMS.Infrastructure.Features.Examinations;

// Phiếu chỉ định cận lâm sàng (spec: docs/specs/INVESTIGATION-ORDER-FORM.vi.md). Read-only, same access as the
// investigation list; the web chooses which orders go on the paper.
public sealed partial class InvestigationService
{
    public async Task<InvestigationPrintForm> PrintFormAsync(int actorId, Guid visitId, CancellationToken ct)
    {
        var visit = await access.VisitAsync(actorId, visitId, false, ct);
        var branch = await db.Set<SchedulingBranch>().AsNoTracking().Where(x => x.Id == visit.BranchId)
            .Select(x => new { x.Name, x.Address, x.Phone }).SingleAsync(ct);
        var patient = await db.Patients.AsNoTracking().Where(x => x.Id == visit.PatientId)
            .Select(x => new { x.PatientCode, x.FullName, x.BirthDate, x.Gender, x.Phone, x.Address }).SingleAsync(ct);
        var dentist = await db.Employees.AsNoTracking().Where(x => x.Id == visit.DentistId)
            .Select(x => x.FullName).SingleOrDefaultAsync(ct);
        var appointmentCode = await db.Appointments.AsNoTracking().Where(x => x.Id == visit.AppointmentId)
            .Select(x => x.Code).SingleOrDefaultAsync(ct);

        // The saved examination (draft or confirmed); unsaved edits on the screen are not printed.
        var json = await db.Set<VisitExamination>().AsNoTracking().Where(x => x.VisitId == visitId)
            .Select(x => x.ContentJson).SingleOrDefaultAsync(ct);
        var content = json == null ? null
            : ExaminationService.WithDerivedDiagnoses(JsonSerializer.Deserialize<ExaminationContent>(json, ExaminationService.Json)!);
        var allergies = content?.Allergies is { State: "Present" } a ? a : null;

        var items = await db.Investigations.AsNoTracking().Where(x => x.VisitId == visitId)
            .OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)
            .Select(x => new InvestigationPrintItem(x.Id, x.Kind, x.Name, x.Region, x.Reason, x.RequiredForDiagnosis, x.State, x.CreatedAt))
            .ToArrayAsync(ct);

        return new InvestigationPrintForm(visit.Id, appointmentCode, visit.ArrivalAt, visit.Status,
            branch.Name, branch.Address, branch.Phone,
            patient.PatientCode, patient.FullName, patient.BirthDate, patient.Gender, patient.Phone, patient.Address,
            dentist, string.IsNullOrWhiteSpace(content?.Symptoms) ? null : content.Symptoms.Trim(),
            content?.Diagnoses ?? [], allergies?.Items ?? [], string.IsNullOrWhiteSpace(allergies?.Detail) ? null : allergies.Detail.Trim(),
            items);
    }
}

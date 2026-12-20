using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DCMS.Application.Common;
using DCMS.Application.Features.Examinations;
using DCMS.Application.Features.Reception;
using DCMS.Domain.Features.Examinations;
using DCMS.Domain.Features.Visits;
using DCMS.Infrastructure.Features.Scheduling;
using DCMS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using static DCMS.Infrastructure.Features.Examinations.ClinicalAccess;
using DCMS.Domain.Features.Appointments;
using DCMS.Domain.Features.Patients;
using DCMS.Domain.Common;

namespace DCMS.Infrastructure.Features.Examinations;

public sealed class ExaminationService(DcmsDbContext db, ClinicalAccess access, IReceptionService reception,
    IClinicalDocumentService documents, TimeProvider clock, IInvestigationService investigations, DCMS.Application.Features.SystemSettings.ISettingsAccess permissions) : IExaminationService
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    internal static string Hash(object value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value, Json))));
    private static readonly string[] SaveActions = ["SaveExamination", "ConfirmExamination", "AmendExamination"];
    private static ExaminationDto Dto(VisitExamination e, string visitStatus, int version = 0) => new(WithDerivedDiagnoses(JsonSerializer.Deserialize<ExaminationContent>(e.ContentJson, Json)!), VisitStatuses.HasConfirmedExamination.Contains(visitStatus), e.UpdatedBy, e.UpdatedAt, e.VisitId, version);
    public async Task<ExaminationWorkspace> GetAsync(int actorId, Guid visitId, CancellationToken ct)
    {
        var v = await access.VisitAsync(actorId, visitId, false, ct);
        var row = await db.Set<VisitExamination>().AsNoTracking().SingleOrDefaultAsync(x => x.VisitId == visitId, ct);
        var previous = await (from e in db.Set<VisitExamination>().AsNoTracking() join visit in db.Visits on e.VisitId equals visit.Id
            where visit.PatientId == v.PatientId && visit.BranchId == v.BranchId && visit.Id != v.Id && VisitStatuses.HasConfirmedExamination.Contains(visit.Status)
            orderby e.UpdatedAt descending select e).FirstOrDefaultAsync(ct);
        var prior = previous == null ? null : Dto(previous, VisitStatuses.Completed).Content;
        var patient = await db.Patients.AsNoTracking().Where(p => p.Id == v.PatientId)
            .Select(p => new { p.Id, p.PatientCode, p.FullName, p.BirthDate, p.Gender, p.Details }).SingleAsync(ct);
        MedicalFact initialHistory;
        if (prior != null)
        {
            initialHistory = prior.MedicalHistory with { Verified = false };
        }
        else if (patient.Details.IntakeHistoryIds.Length > 0 || !string.IsNullOrWhiteSpace(patient.Details.IntakeHistoryOther))
        {
            var intakeNames = patient.Details.IntakeHistoryIds.Length > 0
                ? await db.ReferenceEntries.AsNoTracking()
                    .Where(x => patient.Details.IntakeHistoryIds.Contains(x.Id))
                    .OrderBy(x => x.Name)
                    .Select(x => x.Name)
                    .ToArrayAsync(ct)
                : null;
            initialHistory = new MedicalFact("Present",
                string.IsNullOrWhiteSpace(patient.Details.IntakeHistoryOther) ? null : patient.Details.IntakeHistoryOther.Trim(),
                false, intakeNames is { Length: > 0 } ? intakeNames : null);
        }
        else
        {
            initialHistory = new MedicalFact();
        }
        var initial = new ExaminationContent(v.ArrivalReason ?? v.Note, initialHistory,
            prior == null ? new() : prior.Allergies with { Verified = false }, prior == null ? new() : prior.Medications with { Verified = false }, [], null, null);
        var own = await db.Employees.AnyAsync(x => x.Id == v.DentistId && x.AccountId == actorId, ct);
        var responsible = own && await access.BranchAsync(actorId, v.BranchId, false, ct) || !own && await access.ActsForAsync(actorId, v, ct);
        var state = await permissions.ResolveAsync(actorId, ct);
        var canWrite = responsible && state.Permissions.Contains("examinations.manage");
        string[] actions = canWrite
            ? ExaminationRules.Actions(v.Status, row != null, row == null ? null : Dto(row, v.Status).Content.Disposition)
            : [];
        var visitResult = await reception.VisitAsync(actorId, visitId, ct, clinical: true);
        var today = ClinicTime.DateOf(clock.GetUtcNow());
        // No age for a birth date in the future (bad data); see PatientRules.AgeOn.
        int? age = patient.BirthDate is { } birth && birth <= today ? PatientRules.AgeOn(birth, today) : null;
        var orders = (await investigations.ListAsync(actorId,visitId,ct)).Items;
        if(orders.Any(x=>InvestigationRules.BlocksDiagnosis(x.RequiredForDiagnosis, x.State))) actions = actions.Where(x=>x!="handoff").ToArray();
        if (!state.Permissions.Contains("treatment.dossiers.create")) actions = actions.Where(x => x != "handoff").ToArray();
        if (responsible && VisitStatuses.Open.Contains(v.Status) && state.Permissions.Contains("prescriptions.manage")) actions = [..actions, "prescribe"];
        var examinationVersion = await db.Set<VisitAudit>().CountAsync(x => x.VisitId == visitId && SaveActions.Contains(x.Action), ct);
        string? sourceTreatmentPath = null;
        if (v.SourceVisitId is { } sourceId)
        {
            var source = await (from s in db.Visits.AsNoTracking() join a in db.Appointments.AsNoTracking() on s.AppointmentId equals a.Id
                where s.Id == sourceId select new { s, a }).SingleOrDefaultAsync(ct);
            if (source != null) sourceTreatmentPath = DCMS.Infrastructure.Features.Reception.ReceptionService.OpenPathFor(source.s, source.a);
        }
        return new(visitResult, row == null ? null : Dto(row, v.Status, examinationVersion), initial, actions,
            new(patient.Id, patient.PatientCode, patient.FullName, patient.BirthDate, patient.Gender, age), Investigations: orders,
            SourceTreatmentPath: sourceTreatmentPath);
    }
    public Task<ExaminationWorkspace> StartAsync(int actorId, Guid visitId, StartExamination request, CancellationToken ct) =>
        CommandAsync(actorId, visitId, request.PatientId, request.ExpectedVersion, request.RequestKey, "Start", request, null, ct);
    public Task<ExaminationWorkspace> SaveAsync(int actorId, Guid visitId, SaveExamination request, CancellationToken ct) =>
        CommandAsync(actorId, visitId, request.PatientId, request.ExpectedVersion, request.RequestKey, "Save", request, request, ct);
    public Task<ExaminationWorkspace> AmendAsync(int actorId, Guid visitId, AmendExamination request, CancellationToken ct) =>
        CommandAsync(actorId, visitId, request.PatientId, request.ExpectedVersion, request.RequestKey, "Amend", request,
            new(request.PatientId, request.ExpectedVersion, request.RequestKey, request.Content, true), ct);
    public Task<ExaminationWorkspace> CompleteAsync(int actorId, Guid visitId, CompleteExaminationVisit request, CancellationToken ct) =>
        CommandAsync(actorId, visitId, request.PatientId, request.ExpectedVersion, request.RequestKey, "Complete", request, null, ct);

    // A new problem (another tooth hurts, a complication) found during a treatment-continuation visit gets a full
    // examination of its own: a walk-in appointment for the same dentist and chair starting now, and a visit already
    // in progress that points back at the treatment visit. No booking notification goes to the patient, and asking
    // again returns the visit already opened.
    public async Task<NewProblemExaminationResult> OpenNewProblemAsync(int actorId, Guid treatmentVisitId,
        OpenNewProblemExamination request, CancellationToken ct)
    {
        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (request.RequestKey == Guid.Empty || request.PatientId <= 0 || note?.Length > 500) throw Error("MSG04");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync($"SELECT pg_advisory_xact_lock({WorkingScheduleService.TransactionLock})", ct);
        var source = await access.VisitAsync(actorId, treatmentVisitId, true, ct);
        if (source.PatientId != request.PatientId) throw Error("MSG42", 404);
        var hash = Hash(new { treatmentVisitId, action = "OpenNewProblem", request.PatientId, note });
        var receipt = await db.Set<ExaminationReceipt>().SingleOrDefaultAsync(x => x.ActorId == actorId && x.RequestKey == request.RequestKey, ct);
        if (receipt != null)
        {
            if (receipt.Fingerprint != hash) throw Error("MSG41", 409);
            await tx.CommitAsync(ct); return new(receipt.VisitId, true);
        }
        var opened = await db.Visits.Where(x => x.SourceVisitId == source.Id && x.Status != VisitStatuses.Cancelled)
            .Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct);
        if (opened is { } openedId) { await tx.CommitAsync(ct); return new(openedId, true); }
        var now = clock.GetUtcNow();
        if (source.Purpose != AttendancePurposes.TreatmentContinuation || source.Status == VisitStatuses.Cancelled
            || ClinicTime.DateOf(source.ArrivalAt) != ClinicTime.DateOf(now))
            throw new BusinessException(409, new SystemMessage("MSG34",
                "Chỉ mở phiếu khám vấn đề mới từ lượt điều trị tiếp trong ngày hôm nay."));
        var sa = await db.Appointments.AsNoTracking().SingleAsync(x => x.Id == source.AppointmentId, ct);
        var code = await ShortCode.NewUniqueAsync("LH", now, (c, token) => db.Appointments.AnyAsync(x => x.Code == c, token), ct);
        var minimumEnd = now.AddMinutes(15);
        var appointment = new Appointment
        {
            Code = code, BranchId = source.BranchId, BookerAccountId = sa.BookerAccountId, FamilyMemberId = sa.FamilyMemberId,
            PatientId = source.PatientId, AttendeeName = sa.AttendeeName, Kind = AppointmentKinds.WalkIn,
            Source = AppointmentSources.InPerson, Reason = $"Khám vấn đề phát sinh trong buổi điều trị {sa.Code}",
            DentistId = source.DentistId, ChairId = sa.ChairId, StartAt = now,
            EndAt = sa.EndAt > minimumEnd ? sa.EndAt : minimumEnd, Status = AppointmentStatuses.InProgress, CreatedAt = now,
            BookingInfo = new AppointmentBookingInfo
            {
                BookerName = sa.BookingInfo.BookerName, BookerContact = sa.BookingInfo.BookerContact,
                AttendeeBirthDate = sa.BookingInfo.AttendeeBirthDate, AttendeeRelation = sa.BookingInfo.AttendeeRelation
            }
        };
        var visit = new Visit
        {
            AppointmentId = appointment.Id, PatientId = source.PatientId, BranchId = source.BranchId, DentistId = source.DentistId,
            Status = VisitStatuses.InProgress, ArrivalAt = now, RecordedBy = actorId, ArrivalReason = note,
            Purpose = AttendancePurposes.PeriodicOrNewProblem, SourceVisitId = source.Id
        };
        db.Add(appointment); db.Visits.Add(visit);
        db.Add(new VisitAudit { VisitId = visit.Id, ActorAccountId = actorId, Action = "OpenNewProblemExamination", OccurredAt = now,
            BeforeJson = "{}", AfterJson = JsonSerializer.Serialize(new { visit.Status, visit.Purpose, sourceVisitId = source.Id,
                appointmentId = appointment.Id, appointmentCode = code, visit.ArrivalReason }, Json) });
        db.Add(new ExaminationReceipt { ActorId = actorId, RequestKey = request.RequestKey, VisitId = visit.Id, Fingerprint = hash });
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return new(visit.Id, false);
    }

    private async Task<ExaminationWorkspace> CommandAsync(int actorId, Guid visitId, int patientId, int version, Guid key,
        string action, object payload, SaveExamination? save, CancellationToken ct)
    {
        if (key == Guid.Empty || patientId <= 0 || version <= 0) throw Error("MSG04");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync($"SELECT pg_advisory_xact_lock({WorkingScheduleService.TransactionLock})", ct);
        var v = await access.VisitAsync(actorId, visitId, true, ct);
        if (v.PatientId != patientId) throw Error("MSG42", 404);
        if(v.Purpose==AttendancePurposes.TreatmentContinuation && action!="Amend")
            throw new BusinessException(409,new SystemMessage("MSG73","Lượt này dành cho điều trị. Dùng các buổi trong hồ sơ điều trị để bắt đầu hoặc kết thúc, không tạo phiếu khám mới."));
        var hash = Hash(new { visitId, action, payload });
        var receipt = await db.Set<ExaminationReceipt>().SingleOrDefaultAsync(x => x.ActorId == actorId && x.RequestKey == key, ct);
        if (receipt != null) {
            if (receipt.VisitId != visitId || receipt.Fingerprint != hash) throw Error("MSG41", 409);
            await tx.CommitAsync(ct); return (await GetAsync(actorId, visitId, ct)) with { Replayed = true };
        }
        if (v.Version != version) throw Error("MSG41", 409);
        var a = await db.Appointments.SingleAsync(x => x.Id == v.AppointmentId, ct);
        var old = JsonSerializer.Serialize(new { v.Status, v.Version }, Json);
        var e = await db.Set<VisitExamination>().SingleOrDefaultAsync(x => x.VisitId == visitId, ct);
        if (action == "Complete") {
            var request = (CompleteExaminationVisit)payload;
            if (!request.WorkReviewed || e == null || v.Status != VisitStatuses.ExaminationConfirmed || a.Status != AppointmentStatuses.InProgress) throw new BusinessException(409, SystemMessages.Get("MSG56", field: "hoàn tất phiếu khám và kiểm tra công việc trước khi kết thúc lượt"));
            if (await db.Investigations.AnyAsync(x => x.VisitId == visitId && x.State != InvestigationStates.Reviewed && x.State != InvestigationStates.Cancelled, ct))
                throw new BusinessException(409, SystemMessages.Get("MSG56",field:"còn chỉ định cận lâm sàng chưa được bác sĩ đọc hoặc hủy") with { Field = "investigations" });
            var content = Dto(e, v.Status).Content;
            if (!HasDiagnosis(content) || string.IsNullOrWhiteSpace(content.Disposition)) throw new BusinessException(409, SystemMessages.Get("MSG56", field: "phiếu khám còn thiếu chẩn đoán hoặc hướng xử trí"));
            v.Status = VisitStatuses.Completed; a.Status = AppointmentStatuses.Completed; a.Version++;
        } else if (save == null) {
            if (v.Status != VisitStatuses.Queued || a.Status != AppointmentStatuses.CheckedIn) throw Error("MSG34", 409);
            v.Status = VisitStatuses.InProgress; a.Status = AppointmentStatuses.InProgress; a.Version++;
        } else {
            if (action == "Amend") {
                var amendment = (AmendExamination)payload;
                if (e == null || !VisitStatuses.HasConfirmedExamination.Contains(v.Status)) throw Error("MSG34", 409);
                if (!ExaminationRules.AmendmentReasonValid(amendment.Reason)) throw new BusinessException(400, SystemMessages.Get("MSG04", field: "Lý do đính chính (tối đa 1000 ký tự)"));
            } else if (v.Status != VisitStatuses.InProgress || a.Status != AppointmentStatuses.InProgress) throw Error("MSG34", 409);
            if (save.Confirm && await db.Investigations.AnyAsync(x => x.VisitId == visitId && x.RequiredForDiagnosis && x.State != InvestigationStates.Reviewed && x.State != InvestigationStates.Cancelled, ct))
                throw new BusinessException(409, SystemMessages.Get("MSG56",field:"cần nhận và đọc kết quả cận lâm sàng trước khi hoàn tất khám") with { Field = "investigations" });
            Validate(save.Content, save.Confirm);
            await ValidateDiagnosisReferences(save.Content,e == null ? null : JsonSerializer.Deserialize<ExaminationContent>(e.ContentJson,Json),ct);
            save = save with { Content = NormalizeDiagnoses(save.Content) };
            var stored = WithoutDerivedDiagnoses(save.Content);
            old = e?.ContentJson ?? "{}";
            if (e == null) { e = new VisitExamination { VisitId = visitId }; db.Add(e); }
            e.ContentJson = JsonSerializer.Serialize(stored, StoreJson);
            if (action != "Amend" && save.Confirm) v.Status = VisitStatuses.ExaminationConfirmed;
            e.UpdatedAt = clock.GetUtcNow(); e.UpdatedBy = actorId;
        }
        v.Version++;
        var auditAction = action == "Amend" ? "AmendExamination" : action == "Complete" ? "CompleteVisit" : save?.Confirm == true ? "ConfirmExamination" : action + "Examination";
        var nextExaminationVersion = save == null ? 0 : 1 + await db.Set<VisitAudit>().CountAsync(x => x.VisitId == visitId && SaveActions.Contains(x.Action), ct);
        db.Add(new VisitAudit { VisitId = v.Id, ActorAccountId = actorId, Action = auditAction,
            OccurredAt = clock.GetUtcNow(), BeforeJson = old, AfterJson = save == null
                ? JsonSerializer.Serialize(new { v.Status, v.Version, completedAt = action == "Complete" ? clock.GetUtcNow() : (DateTimeOffset?)null }, Json)
                : JsonSerializer.Serialize(new { examinationVersion = nextExaminationVersion, content = save.Content, confirmed = save.Confirm, reason = (payload as AmendExamination)?.Reason }, Json) });
        db.Add(new ExaminationReceipt { ActorId = actorId, RequestKey = key, VisitId = visitId, Fingerprint = hash });
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return await GetAsync(actorId, visitId, ct);
    }
    private async Task ValidateDiagnosisReferences(ExaminationContent content,ExaminationContent? previous,CancellationToken ct)
    {
        var references=content.DiagnosisReferences;
        if(references==null)return;
        if(references.Count>30 || references.Any(x=>x==null) || references.Select(x=>new{x.Id,x.Version,x.Name}).Distinct().Count()!=references.Count)throw Error("MSG04");
        var names=EffectiveDiagnoses(content);
        foreach(var reference in references){
            if(!names.Contains(reference.Name,StringComparer.OrdinalIgnoreCase))throw Error("MSG04");
            if(previous?.DiagnosisReferences?.Contains(reference)==true)continue;
            var entry=await db.ReferenceEntries.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==reference.Id&&x.Kind=="diagnoses",ct)??throw Error("MSG42",404);
            if(!entry.IsActive)throw Error("MSG51",409);
            if(entry.Version!=reference.Version||entry.Name!=reference.Name||entry.Code!=reference.Code)throw Error("MSG41",409);
        }
    }
    private static string[] EffectiveDiagnoses(ExaminationContent c) =>
        (c.UnscopedDiagnoses ?? c.Diagnoses ?? (string.IsNullOrWhiteSpace(c.Diagnosis) ? Array.Empty<string>() : new[] { c.Diagnosis }))
        .Concat((c.Findings ?? []).SelectMany(f => f.Diagnoses ?? Array.Empty<string>()))
        .Select(value => value.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    private static bool HasDiagnosis(ExaminationContent c) => EffectiveDiagnoses(c).Length > 0;
    // diagnoses, diagnosis and conclusion are derived from findings + unscopedDiagnoses and are not stored.
    internal static readonly JsonSerializerOptions StoreJson = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };
    // Legacy content stores only free-text Diagnosis without diagnosis lists; it is kept and returned as written.
    private static bool LegacyText(ExaminationContent c) =>
        c.UnscopedDiagnoses == null && c.Diagnoses == null && !(c.Findings ?? []).Any(f => f.Diagnoses is { Count: > 0 });
    internal static ExaminationContent WithDerivedDiagnoses(ExaminationContent c)
    {
        if (LegacyText(c)) return string.IsNullOrWhiteSpace(c.Conclusion) ? c with { Conclusion = c.Diagnosis } : c;
        var values = EffectiveDiagnoses(c);
        var text = string.Join("; ", values);
        return c with { Diagnoses = values, Diagnosis = string.IsNullOrWhiteSpace(c.Diagnosis) ? text : c.Diagnosis,
            Conclusion = string.IsNullOrWhiteSpace(c.Conclusion) ? text : c.Conclusion };
    }
    private static ExaminationContent WithoutDerivedDiagnoses(ExaminationContent c)
    {
        if (LegacyText(c)) return c.Conclusion == c.Diagnosis ? c with { Conclusion = null } : c;
        var values = EffectiveDiagnoses(c);
        var text = string.Join("; ", values);
        var scoped = (c.Findings ?? []).SelectMany(f => f.Diagnoses ?? Array.Empty<string>()).Select(x => x.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unscoped = c.UnscopedDiagnoses ?? values.Where(x => !scoped.Contains(x)).ToArray();
        // Keep a legacy free-text diagnosis/conclusion only when it says more than the derived text.
        string? Keep(string? value) => string.IsNullOrWhiteSpace(value) || value.Trim() == text ? null : value;
        return c with { UnscopedDiagnoses = unscoped, Diagnoses = null, Diagnosis = Keep(c.Diagnosis), Conclusion = Keep(c.Conclusion) };
    }
    private static bool NormalOnly(ExaminationContent c) => EffectiveDiagnoses(c) is [var only] && only.Equals(ExaminationRules.NoAbnormality, StringComparison.OrdinalIgnoreCase);
    private static ExaminationContent NormalizeDiagnoses(ExaminationContent c)
    {
        if (c.UnscopedDiagnoses == null && !c.Findings.Any(f => f.Diagnoses is { Count: > 0 })) {
            if (c.Diagnoses == null) return string.IsNullOrWhiteSpace(c.Conclusion) ? c with { Conclusion = c.Diagnosis } : c;
            var oldValues = c.Diagnoses.Select(value => value.Trim()).ToArray();
            var oldText = string.Join("; ", oldValues);
            return c with { Diagnoses = oldValues, Diagnosis = oldText, Conclusion = oldText };
        }
        var unscoped = (c.UnscopedDiagnoses ?? c.Diagnoses ?? (string.IsNullOrWhiteSpace(c.Diagnosis) ? Array.Empty<string>() : new[] { c.Diagnosis })).Select(value => value.Trim()).ToArray();
        var values = EffectiveDiagnoses(c);
        var text = string.Join("; ", values);
        return c with { UnscopedDiagnoses = unscoped, Findings = c.Findings.Select(f => f with { Diagnoses = f.Diagnoses?.Select(value => value.Trim()).ToArray() }).ToArray(), Diagnoses = values, Diagnosis = text, Conclusion = text };
    }
    private static void ValidateDiagnosisList(IReadOnlyList<string>? values)
    {
        if (!ExaminationRules.DiagnosisListValid(values)) throw Error("MSG04");
    }
    private static void Validate(ExaminationContent? c, bool confirm)
    {
        static void Required(bool missing, string label, string field) {
            if(missing) throw new BusinessException(400, SystemMessages.Get("MSG02",field:label) with { Field=field });
        }
        if (c == null || c.Symptoms?.Length > 4000 || c.Diagnosis?.Length > 4000 || c.Notes?.Length > 8000 || c.Findings == null || c.Findings.Count > ExaminationRules.MaxFindings) throw Error("MSG04");
        ValidateDiagnosisList(c.Diagnoses);
        ValidateDiagnosisList(c.UnscopedDiagnoses);
        foreach (var fact in new[] { c.MedicalHistory, c.Allergies, c.Medications })
            if (fact == null || !ExaminationRules.FactValid(fact.State, fact.Detail, fact.Items, fact.Severity))
                throw Error("MSG04");
        for (var index=0;index<c.Findings.Count;index++) {
            var f=c.Findings[index];
            if (f == null || f.Tooth is { } tooth && !DentalChart.IsTooth(tooth)
                || !DentalChart.SurfacesValid(f.Tooth, f.Surfaces)
                || f.Condition == null || f.Region?.Length > 200 || f.Condition?.Length > 2000) throw Error("MSG04");
            ValidateDiagnosisList(f.Diagnoses);
            if(confirm) {
                Required(f.Tooth==null && string.IsNullOrWhiteSpace(f.Region),$"vùng khám cho kết quả số {index+1}",$"findings.{index}.region");
                Required(string.IsNullOrWhiteSpace(f.Condition) && f.Diagnoses is not { Count: > 0 },$"tình trạng / kết quả khám số {index+1}",$"findings.{index}.condition");
            }
        }
        var effective = EffectiveDiagnoses(c);
        if (effective.Length > ExaminationRules.MaxDiagnoses || string.Join("; ", effective).Length > ExaminationRules.DiagnosisTextMaxLength) throw Error("MSG04");
        if (c.Conclusion?.Length > 4000 || c.Advice?.Length > 4000 || c.ReturnNeed?.Length > 2000 || c.ReferralDestination?.Length > 1000
            || c.Disposition != null && !ExaminationDispositions.All.Contains(c.Disposition)) throw Error("MSG04");
        if(confirm) {
            Required(string.IsNullOrWhiteSpace(c.Symptoms),"lý do khám / triệu chứng","symptoms");
            Required(!HasDiagnosis(c),"chẩn đoán / kết luận cuối cùng",c.Diagnoses == null ? "diagnosis" : "diagnoses");
            Required(c.Findings.Count==0 && !NormalOnly(c),"ít nhất một kết quả khám răng hoặc vùng (dùng Thêm vùng khám nếu khám tổng quát)","findings");
            Required(string.IsNullOrWhiteSpace(c.Advice),"dặn dò / lời khuyên","advice");
            Required(c.Disposition==null,"hướng xử trí","disposition");
            Required(c.Disposition==ExaminationDispositions.FollowUp && string.IsNullOrWhiteSpace(c.ReturnNeed),"nhu cầu quay lại","returnNeed");
            Required(c.Disposition==ExaminationDispositions.Referral && string.IsNullOrWhiteSpace(c.ReferralDestination),"nơi / lý do chuyển khám","referralDestination");
        }
    }
    public async Task<IReadOnlyList<ExaminationHistory>> HistoryAsync(int actorId, Guid visitId, CancellationToken ct)
    {
        await reception.VisitAsync(actorId, visitId, ct, clinical: true);
        var v = await access.VisitAsync(actorId, visitId, false, ct);
        var rows = await (from e in db.Set<VisitExamination>().AsNoTracking() join visit in db.Visits on e.VisitId equals visit.Id
            where visit.PatientId == v.PatientId && visit.BranchId == v.BranchId && visit.Id != visitId
            orderby visit.ArrivalAt descending select new { visit.Id, visit.ArrivalAt, visit.Status, Examination = e,
                Version = db.Set<VisitAudit>().Count(a => a.VisitId == visit.Id && SaveActions.Contains(a.Action)) }).Take(100).ToArrayAsync(ct);
        return rows.Select(x => new ExaminationHistory(x.Id, x.ArrivalAt, Dto(x.Examination, x.Status, x.Version))).ToArray();
    }
    public async Task<ClinicalHandoff> HandoffAsync(int actorId, Guid visitId, CancellationToken ct)
    {
        await access.VisitAsync(actorId, visitId, true, ct);
        var w = await GetAsync(actorId, visitId, ct);
        if (w.Examination?.Confirmed != true || !ExaminationRules.HandoffAllowed(w.Visit.Status, w.Examination.Content.Disposition)) throw Error("MSG34", 409);
        if(w.Investigations?.Any(x=>InvestigationRules.BlocksDiagnosis(x.RequiredForDiagnosis, x.State))==true) throw new BusinessException(409,SystemMessages.Get("MSG56",field:"cần nhận và đọc kết quả cận lâm sàng bổ sung") with {Field="investigations"});
        var files = new List<DocumentDto>();
        for (var pageNumber = 1; ; pageNumber++) {
            var page = await documents.ListAsync(actorId, new(w.Visit.PatientId, VisitId: visitId, Page: pageNumber, PageSize: 100), ct);
            files.AddRange(page.Items); if (files.Count >= page.Total) break;
        }
        return new(visitId, w.Visit.PatientId, w.Visit.BranchId, w.Visit.VisitVersion, w.Examination.Content,
            w.Examination.Content.Findings.Where(x => x.Tooth.HasValue).Select(x => x.Tooth!.Value).Distinct().ToArray(), files, w.Examination.Version, w.Visit.Status);
    }

    public async Task<IReadOnlyList<PatientExamination>> ListAsync(int actorId, int patientId, CancellationToken ct)
    {
        var branches = await access.BranchesAsync(actorId, ct);
        if (!await db.Patients.AnyAsync(p => p.Id == patientId, ct)) throw Error("MSG42", 404);
        var rows = await (from v in db.Visits.AsNoTracking()
            join a in db.Appointments on v.AppointmentId equals a.Id
            join b in db.Set<DCMS.Domain.Features.Scheduling.SchedulingBranch>() on v.BranchId equals b.Id
            join d in db.Employees on v.DentistId equals d.Id
            join e in db.Set<VisitExamination>() on v.Id equals e.VisitId into exams
            from e in exams.DefaultIfEmpty()
            where v.PatientId == patientId && branches.Contains(v.BranchId)
                && (v.Purpose == AttendancePurposes.InitialExamination || v.Purpose == AttendancePurposes.PeriodicOrNewProblem || e != null)
            orderby v.ArrivalAt descending, v.Id
            select new { Visit = v, a.Code, BranchName = b.Name, DentistName = d.FullName, Examination = e,
                CompletedAt = v.Status == VisitStatuses.Completed
                    ? db.Set<VisitAudit>().Where(audit => audit.VisitId == v.Id && audit.Action == "CompleteVisit")
                        .Select(audit => (DateTimeOffset?)audit.OccurredAt).Min()
                    : null,
                Version = db.Set<VisitAudit>().Count(audit => audit.VisitId == v.Id && SaveActions.Contains(audit.Action)) })
            .Take(100).ToArrayAsync(ct);
        return rows.Select(x => new PatientExamination(x.Visit.Id, x.Code, x.Visit.BranchId, x.BranchName, x.DentistName,
            x.Visit.ArrivalAt, x.Visit.Status, x.Examination == null ? null : Dto(x.Examination, x.Visit.Status, x.Version), x.CompletedAt)).ToArray();
    }

    public async Task<IReadOnlyList<ExaminationVersion>> VersionsAsync(int actorId, Guid visitId, CancellationToken ct)
    {
        await access.VisitAsync(actorId, visitId, false, ct);
        var audits = await db.Set<VisitAudit>().AsNoTracking().Where(a => a.VisitId == visitId && SaveActions.Contains(a.Action))
            .OrderBy(a => a.OccurredAt).ThenBy(a => a.Id).ToArrayAsync(ct);
        return audits.Select((a, i) => {
            using var doc = JsonDocument.Parse(a.AfterJson);
            var root = doc.RootElement;
            var wrapped = root.TryGetProperty("examinationVersion", out var version);
            var content = (wrapped ? root.GetProperty("content") : root).Deserialize<ExaminationContent>(Json)!;
            return new ExaminationVersion(wrapped ? version.GetInt32() : i + 1, content,
                a.Action != "SaveExamination", a.ActorAccountId, a.OccurredAt,
                wrapped && root.TryGetProperty("reason", out var reason) ? reason.GetString() : null);
        }).OrderByDescending(v => v.Version).ToArray();
    }
}

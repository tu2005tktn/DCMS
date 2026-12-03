using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DCMS.Application.Common;
using DCMS.Application.Features.Appointments;
using DCMS.Application.Features.Reception;
using DCMS.Application.Features.Scheduling;
using DCMS.Domain.Features.Accounts;
using DCMS.Domain.Features.Appointments;
using DCMS.Domain.Features.Scheduling;
using DCMS.Domain.Features.Visits;
using DCMS.Infrastructure.Features.Accounts;
using DCMS.Infrastructure.Features.Appointments;
using DCMS.Infrastructure.Features.PatientLinks;
using DCMS.Infrastructure.Features.Scheduling;
using DCMS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace DCMS.Infrastructure.Features.Reception;

public sealed class ReceptionService(DcmsDbContext db, UserManager<ApplicationUser> users,
    IAppointmentQueryService appointments, IAvailabilityService availability,
    TimeProvider clock, DCMS.Application.Features.Settings.ISettingsAccess settingsAccess) : IReceptionService
{
    private static readonly string[] AppointmentStatuses = ["Confirmed", "CheckedIn", "InProgress", "Completed", "Cancelled", "NoShow"];
    private static readonly TimeSpan ClinicOffset = TimeSpan.FromHours(7);
    private static BusinessException Error(string code, int status = 400) => new(status, SystemMessages.Get(code));
    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static DateOnly ClinicDate(DateTimeOffset instant) => DateOnly.FromDateTime(instant.ToOffset(ClinicOffset).DateTime);
    private static DateTimeOffset Midnight(DateOnly date) => new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), ClinicOffset).ToUniversalTime();
    private sealed record Actor(int EmployeeId, bool Assistant, bool CanBackdate);

    private async Task<Actor> ActorAsync(int actorId, CancellationToken ct)
    {
        var user = await users.FindByIdAsync(actorId.ToString());
        if (user == null || !user.IsActive || user.LockoutEnabled && user.LockoutEnd > clock.GetUtcNow()) throw Error("MSG06", 401);
        if (user.AccountType != "Staff") throw Error("MSG05", 403);
        var roles = AccountRoles.Effective(await users.GetRolesAsync(user));
        // Staff in an access group act through reception.* grants and assignment branches, never their role.
        var assistant = roles.Contains(AccountRoles.ClinicAssistant) || roles.Contains(AccountRoles.ClinicOwner)
            || (await settingsAccess.ResolveAsync(actorId, ct)).GrantDriven;
        if (!assistant && !roles.Contains(AccountRoles.Dentist)) throw Error("MSG05", 403);
        var employee = await db.Employees.AsNoTracking().SingleOrDefaultAsync(x => x.AccountId == actorId, ct) ?? throw Error("MSG05", 403);
        var backdate = assistant && (await users.GetClaimsAsync(user)).Any(x => x.Type == "permission" && x.Value == "reception.backdate");
        return new(employee.Id, assistant, backdate);
    }

    private async Task<Actor> ScopeAsync(int actorId, int branchId, bool write, CancellationToken ct, string? permission = null)
    {
        await settingsAccess.OperationalAsync(actorId,permission ?? (write ? "reception.check-in" : "reception.read"),branchId,ct);
        var actor = await ActorAsync(actorId, ct);
        if (write && !actor.Assistant) throw Error("MSG05", 403);
        if ((await settingsAccess.ResolveAsync(actorId, ct)).Owner)
        {
            if (!await db.Set<SchedulingBranch>().AnyAsync(x => x.Id == branchId && x.Active, ct)) throw Error("MSG05", 403);
            return actor;
        }
        if (!await (from m in db.SchedulingMembers join b in db.Set<SchedulingBranch>() on m.BranchId equals b.Id
            where m.EmployeeId == actor.EmployeeId && m.BranchId == branchId && m.Active && b.Active && (actor.Assistant || m.CanDentist)
            select m).AnyAsync(ct)) throw Error("MSG05", 403);
        return actor;
    }
    private static void Own(Actor actor, int dentistId)
    {
        if (!actor.Assistant && actor.EmployeeId != dentistId) throw Error("MSG05", 403);
    }

    public async Task<ReceptionOptions> OptionsAsync(int actorId, CancellationToken ct)
    {
        var permissionState = await settingsAccess.RequireAsync(actorId,"reception.read",ct);
        var actor = await ActorAsync(actorId, ct);
        var options = await appointments.OptionsAsync(actorId, ct);
        var branchIds = await (from m in db.SchedulingMembers join b in db.Set<SchedulingBranch>() on m.BranchId equals b.Id
            where m.EmployeeId == actor.EmployeeId && m.Active && b.Active && (actor.Assistant || m.CanDentist) select m.BranchId).ToArrayAsync(ct);
        branchIds = permissionState.Owner ? options.Branches.Select(x => x.Id).ToArray() : branchIds.Intersect(permissionState.BranchIds).ToArray();
        return new(options with
        {
            Branches = options.Branches.Where(x => branchIds.Contains(x.Id)).ToArray(),
            Dentists = options.Dentists.Where(x => branchIds.Contains(x.BranchId) && (actor.Assistant || x.Id == actor.EmployeeId)).ToArray(),
            Chairs = options.Chairs.Where(x => branchIds.Contains(x.BranchId)).ToArray(),
            Services = options.Services.Where(x => branchIds.Contains(x.BranchId)).ToArray(), OwnScheduleOnly = !actor.Assistant
        }, actor.Assistant, ClinicDate(clock.GetUtcNow()), clock.GetUtcNow());
    }

    private IQueryable<Appointment> Query(ReceptionQuery q, Actor actor, bool queue, bool anyDate = false)
    {
        if (q.Date.Year is < 2000 or > 2100 || q.Page < 1 || q.Page > 100000 || !new[] { 20, 50, 100 }.Contains(q.PageSize)
            || q.Keyword?.Length > 100 || q.DentistId is <= 0 || q.Status != null && !(queue ? VisitStatuses.All : AppointmentStatuses).Contains(q.Status)) throw Error("MSG04");
        var from = Midnight(q.Date); var to = Midnight(q.Date.AddDays(1));
        var rows = db.Appointments.AsNoTracking().Where(x => x.BranchId == q.BranchId);
        if (!anyDate) rows = rows.Where(x => x.StartAt >= from && x.StartAt < to);
        var dentist = actor.Assistant ? q.DentistId : actor.EmployeeId;
        if (dentist.HasValue) rows = rows.Where(x => x.DentistId == dentist);
        if (!queue && q.Status != null) rows = rows.Where(x => x.Status == q.Status);
        var keyword = Clean(q.Keyword);
        if (keyword != null)
        {
            var pattern = $"%{keyword}%";
            rows = rows.Where(x => EF.Functions.ILike(x.AttendeeName, pattern) || EF.Functions.ILike(x.Code, pattern)
                || db.Patients.Any(p => p.Id == x.PatientId && (EF.Functions.ILike(p.FullName, pattern) || EF.Functions.ILike(p.PatientCode, pattern))));
        }
        return rows;
    }

    public async Task<ReceptionPage<ReceptionAppointment>> AppointmentsAsync(int actorId, ReceptionQuery query, CancellationToken ct)
    {
        var actor = await ScopeAsync(actorId, query.BranchId, false, ct);
        var rows = Query(query, actor, false); var total = await rows.CountAsync(ct);
        var now = clock.GetUtcNow();
        // Work still to do comes first: missed bookings, upcoming ones, patients already in, then closed bookings.
        var page = await rows.OrderBy(x => x.Status == "Confirmed" ? (x.StartAt <= now ? 0 : 1)
                : x.Status == "CheckedIn" || x.Status == "InProgress" ? 2 : 3)
            .ThenBy(x => x.StartAt).ThenBy(x => x.Id).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToArrayAsync(ct);
        var items = await AppointmentDtosAsync(page, actor.Assistant, ct);
        return new(items, total, query.Page, query.PageSize, ClinicDate(now), now);
    }
    public async Task<ReceptionPage<ReceptionAppointment>> OverdueAsync(int actorId, ReceptionQuery query, CancellationToken ct)
    {
        var actor = await ScopeAsync(actorId, query.BranchId, false, ct);
        var now = clock.GetUtcNow();
        var rows = Query(query with { Status = null }, actor, false, anyDate: true)
            .Where(x => x.Status == "Confirmed" && x.EndAt <= now && !db.Visits.Any(v => v.AppointmentId == x.Id));
        var total = await rows.CountAsync(ct);
        var page = await rows.OrderByDescending(x => x.StartAt).ThenBy(x => x.Id)
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToArrayAsync(ct);
        return new(await AppointmentDtosAsync(page, actor.Assistant, ct), total, query.Page, query.PageSize, ClinicDate(now), now);
    }
    private static string? Ineligible(Appointment a, DateTimeOffset now) =>a.Status != "Confirmed" ? "Lịch không còn ở trạng thái đã xác nhận."
        : ClinicDate(a.StartAt) != ClinicDate(now) ? "Chỉ tiếp nhận lịch trong ngày hiện tại của phòng khám."
        : a.EndAt <= now ? "Khoảng đặt lịch đã kết thúc. Vui lòng xếp lại lịch hợp lệ trước khi tiếp nhận." : null;

    private static string OpenPathFor(Visit v, Appointment a) =>
        v.Purpose == AttendancePurposes.TreatmentContinuation
            ? a.DossierId.HasValue
                ? $"/patients/{v.PatientId}?tab=treatment&dossierId={a.DossierId}&visitId={v.Id}"
                : $"/patients/{v.PatientId}?tab=treatment&visitId={v.Id}"
            : $"/visits/{v.Id}";

    private async Task<ReceptionAppointment[]> AppointmentDtosAsync(Appointment[] rows, bool assistant, CancellationToken ct)
    {
        var ids = rows.Select(x => x.Id).ToArray(); var patientsIds = rows.Where(x => x.PatientId.HasValue).Select(x => x.PatientId!.Value).ToArray();
        var dentistIds = rows.Select(x => x.DentistId).ToArray(); var branchIds = rows.Select(x => x.BranchId).ToArray(); var chairIds = rows.Select(x => x.ChairId).ToArray();
        var patients = await db.Patients.AsNoTracking().Where(x => patientsIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var dentists = await db.Employees.AsNoTracking().Where(x => dentistIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
        var branches = await db.Set<SchedulingBranch>().AsNoTracking().Where(x => branchIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var chairs = await db.SchedulingChairs.AsNoTracking().Where(x => chairIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var visits = await db.Visits.AsNoTracking().Where(x => ids.Contains(x.AppointmentId)).ToDictionaryAsync(x => x.AppointmentId, ct);
        var now = clock.GetUtcNow();
        var undoable = await MissedAppointments.UndoableAsync(db, rows, now, ct);
        return rows.Select(a =>
        {
            var patient = a.PatientId.HasValue ? patients.GetValueOrDefault(a.PatientId.Value) : null;
            var visit = visits.GetValueOrDefault(a.Id);
            Guid? visitId = visit?.Id; var reason = Ineligible(a, now);
            return new ReceptionAppointment(a.Id, a.Code, a.BranchId, branches[a.BranchId], a.DentistId, dentists[a.DentistId], a.ChairId,
                chairs[a.ChairId], a.StartAt, a.EndAt, a.Status, a.Version, a.PatientId, patient?.PatientCode, patient?.FullName,
                a.BookingInfo.BookerName, a.BookingInfo.Phone(), a.BookingInfo.Email(), a.AttendeeName, a.BookingInfo.AttendeeBirthDate, a.BookingInfo.AttendeeRelation, visitId,
                assistant && visitId == null && reason == null, reason, undoable.Contains(a.Id),
                a.Kind, a.DossierId, visit?.Purpose, visit != null ? OpenPathFor(visit, a) : null);
        }).ToArray();
    }

    public async Task<ReceptionDetail> DetailAsync(int actorId, Guid appointmentId, CancellationToken ct)
    {
        var a = await db.Appointments.AsNoTracking().SingleOrDefaultAsync(x => x.Id == appointmentId, ct) ?? throw Error("MSG42", 404);
        var actor = await ScopeAsync(actorId, a.BranchId, false, ct); Own(actor, a.DentistId);
        var dto = (await AppointmentDtosAsync([a], actor.Assistant, ct))[0];
        return new(dto, dto.VisitId.HasValue ? await VisitAsync(actorId, dto.VisitId.Value, ct) : null,
            ClinicDate(clock.GetUtcNow()), clock.GetUtcNow(), actor.CanBackdate);
    }
    public async Task<ReceptionPage<VisitResult>> QueueAsync(int actorId, ReceptionQuery query, CancellationToken ct)
    {
        var actor = await ScopeAsync(actorId, query.BranchId, false, ct);
        var appointmentsQuery = Query(query, actor, true);
        var rows = db.Visits.AsNoTracking().Where(v => appointmentsQuery.Any(a => a.Id == v.AppointmentId));
        if (query.Status != null) rows = rows.Where(x => x.Status == query.Status);
        var total = await rows.CountAsync(ct);
        var page = await rows.OrderBy(x => x.ArrivalAt).ThenBy(x => x.Id).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToArrayAsync(ct);
        var items = await ResultsAsync(page, false, ct);
        return new(items, total, query.Page, query.PageSize, ClinicDate(clock.GetUtcNow()), clock.GetUtcNow());
    }
    public async Task<VisitResult> VisitAsync(int actorId, Guid visitId, CancellationToken ct, bool clinical = false)
    {
        var v = await db.Visits.AsNoTracking().SingleOrDefaultAsync(x => x.Id == visitId, ct) ?? throw Error("MSG42", 404);
        var state = await settingsAccess.ResolveAsync(actorId, ct);
        var permission = clinical ? state.Permissions.Contains("examinations.read") ? "examinations.read" : "treatment.read" : "reception.read";
        var actor = await ScopeAsync(actorId, v.BranchId, false, ct, permission);
        if (!clinical) Own(actor, v.DentistId);
        return await ResultAsync(v, false, ct);
    }
    private async Task<VisitResult> ResultAsync(Visit v, bool replayed, CancellationToken ct) => (await ResultsAsync([v], replayed, ct))[0];
    private async Task<VisitResult[]> ResultsAsync(Visit[] visits, bool replayed, CancellationToken ct)
    {
        var ids = visits.Select(x => x.AppointmentId).ToArray(); var patientIds = visits.Select(x => x.PatientId).ToArray();
        var dentistIds = visits.Select(x => x.DentistId).ToArray(); var branchIds = visits.Select(x => x.BranchId).ToArray();
        var appointmentsById = await db.Appointments.AsNoTracking().Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var patients = await db.Patients.AsNoTracking().Where(x => patientIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var dentists = await db.Employees.AsNoTracking().Where(x => dentistIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
        var branches = await db.Set<SchedulingBranch>().AsNoTracking().Where(x => branchIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var now = clock.GetUtcNow();
        return visits.Select(v => { var a = appointmentsById[v.AppointmentId]; var p = patients[v.PatientId];
        return new VisitResult(v.Id, p.Id, p.PatientCode, p.FullName, a.Id, a.Code, v.BranchId, branches[v.BranchId], v.DentistId, dentists[v.DentistId],
            a.ChairId, a.StartAt, v.ArrivalAt, v.Status, a.Status, v.Version, a.Version,
            v.Purpose, v.Note, v.ArrivalReason, v.Status == VisitStatuses.Queued ? Math.Max(0, (int)(now - v.ArrivalAt).TotalMinutes) : 0,
            replayed, OpenPathFor(v, a)); }).ToArray();
    }

    public async Task<VisitResult> CheckInAsync(int actorId, Guid appointmentId, CheckInRequest request, CancellationToken ct)
    {
        var note = Clean(request.Note); var arrivalReason = Clean(request.ArrivalReason);
        if (appointmentId == Guid.Empty || request.PatientId <= 0 || request.ExpectedVersion <= 0 || request.RequestKey == Guid.Empty
            || !request.IdentityConfirmed || !AttendancePurposes.All.Contains(request.Purpose) || note?.Length > 1000 || arrivalReason?.Length > 500) throw Error("MSG04");
        var canonical = new { appointmentId, request.PatientId, request.ExpectedVersion, request.IdentityConfirmed,
            ArrivalAt = request.ArrivalAt?.ToUniversalTime(), arrivalReason, request.Purpose, note };
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(canonical))));
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        // Same lock and ordering as booking/change; this also serializes newly identified Patient reservations.
        await db.Database.ExecuteSqlRawAsync($"SELECT pg_advisory_xact_lock({WorkingScheduleService.TransactionLock})", ct);
        var a = await db.Appointments.SingleOrDefaultAsync(x => x.Id == appointmentId, ct) ?? throw Error("MSG42", 404);
        var actor = await ScopeAsync(actorId, a.BranchId, true, ct);
        var patient = await db.Patients.FromSqlInterpolated($"SELECT * FROM \"PATIENT_PROFILE\" WHERE \"Id\" = {request.PatientId} FOR UPDATE")
            .SingleOrDefaultAsync(ct) ?? throw Error("MSG42", 404);
        if (patient.IsArchived) throw Error("MSG51", 409);
        if (a.PatientId.HasValue ? a.PatientId != patient.Id
            : PatientLinkSupport.NormalizeName(a.AttendeeName) != PatientLinkSupport.NormalizeName(patient.FullName)
                || a.BookingInfo.AttendeeBirthDate.HasValue && a.BookingInfo.AttendeeBirthDate != patient.BirthDate) throw Error("MSG35", 409);
        var receipt = await db.Set<ReceptionReceipt>().AsNoTracking().SingleOrDefaultAsync(x => x.ActorAccountId == actorId && x.RequestKey == request.RequestKey, ct);
        if (receipt != null && receipt.Fingerprint != fingerprint) throw Error("MSG41", 409);
        var existing = await db.Visits.AsNoTracking().SingleOrDefaultAsync(x => x.AppointmentId == a.Id, ct);
        if (receipt != null && (existing == null || receipt.VisitId != existing.Id)) throw Error("MSG41", 409);
        if (existing != null)
        {
            if (existing.PatientId != patient.Id) throw Error("MSG35", 409);
            if (receipt == null) db.Add(new ReceptionReceipt { ActorAccountId = actorId, RequestKey = request.RequestKey, VisitId = existing.Id, Fingerprint = fingerprint });
            await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
            return await ResultAsync(existing, true, ct);
        }
        var now = clock.GetUtcNow();
        if (a.Version != request.ExpectedVersion) throw Error("MSG41", 409);
        if (Ineligible(a, now) != null) throw Error(a.Status == "NoShow" ? "MSG36" : "MSG34", 409);
        var arrival = request.ArrivalAt?.ToUniversalTime() ?? now;
        if (arrival > now || ClinicDate(arrival) != ClinicDate(now)) throw Error("MSG04");
        if (request.ArrivalAt.HasValue)
        {
            if (!actor.CanBackdate) throw Error("MSG05", 403);
            if (arrivalReason == null) throw Error("MSG02");
        }
        await availability.ValidateReceptionAsync(a.Id, patient.Id, ct);
        var before = JsonSerializer.Serialize(new { a.PatientId, a.Status, a.Version });
        var visit = new Visit { AppointmentId = a.Id, BranchId = a.BranchId, PatientId = patient.Id, DentistId = a.DentistId,
            ArrivalAt = arrival, RecordedBy = actorId, ArrivalReason = arrivalReason, Purpose = request.Purpose, Note = note };
        a.PatientId = patient.Id; a.Status = "CheckedIn"; a.Version++;
        db.Visits.Add(visit);
        db.Add(new VisitAudit { VisitId = visit.Id, ActorAccountId = actorId, OccurredAt = now, BeforeJson = before,
            AfterJson = JsonSerializer.Serialize(new { visit.PatientId, visit.AppointmentId, visit.ArrivalAt, RecordedAt = now,
                visit.ArrivalReason, visit.Purpose, request.IdentityConfirmed, a.DossierId, visit.Note, a.Version }) });
        db.Add(new ReceptionReceipt { ActorAccountId = actorId, RequestKey = request.RequestKey, VisitId = visit.Id, Fingerprint = fingerprint });
        db.AppointmentChanges.Add(new AppointmentChange { AppointmentId = a.Id, ActorAccountId = actorId, ActorKind = "STAFF", Action = "CHECK_IN",
            OldStart = a.StartAt, OldEnd = a.EndAt, OldDentistId = a.DentistId, OldChairId = a.ChairId,
            Reason = "Đã đối chiếu đúng người đến khám", RequestKey = request.RequestKey, OccurredAt = now });
        await AutoLinkBookerAccountAsync(a, patient, visit, actor, actorId, now, ct);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return await ResultAsync(visit, false, ct);
    }

    private async Task AutoLinkBookerAccountAsync(Appointment a, DCMS.Domain.Features.Patients.PatientProfile patient,
        Visit visit, Actor actor, int actorId, DateTimeOffset now, CancellationToken ct)
    {
        if (!a.BookerAccountId.HasValue) return;
        var booker = await users.FindByIdAsync(a.BookerAccountId.Value.ToString());
        if (booker is not { IsActive: true, AccountType: "Public" }) return;

        var normalizedPatientName = PatientLinkSupport.NormalizeName(patient.FullName);

        if (!a.FamilyMemberId.HasValue && a.BookingInfo.AttendeeRelation == "Self")
        {
            var otherSelf = await db.Appointments
                .Where(x => x.Id != a.Id && x.BookerAccountId == booker.Id && x.PatientId == null
                    && x.FamilyMemberId == null && x.Status == "Confirmed")
                .ToListAsync(ct);
            foreach (var other in otherSelf)
            {
                if (other.BookingInfo.AttendeeRelation == "Self"
                    && PatientLinkSupport.NormalizeName(other.AttendeeName) == normalizedPatientName
                    && (!other.BookingInfo.AttendeeBirthDate.HasValue || other.BookingInfo.AttendeeBirthDate == patient.BirthDate))
                {
                    other.PatientId = patient.Id;
                    other.Version++;
                }
            }

            var hasVerified = await db.PatientAccountLinks.AsNoTracking().AnyAsync(x =>
                (x.AccountId == booker.Id || x.PatientId == patient.Id)
                && x.Status == DCMS.Domain.Features.PatientLinks.PatientLinkStatus.Verified, ct);
            var wasRevoked = await db.PatientAccountLinks.AsNoTracking().AnyAsync(x =>
                x.AccountId == booker.Id && x.PatientId == patient.Id
                && x.Status == DCMS.Domain.Features.PatientLinks.PatientLinkStatus.Revoked, ct);
            if (!hasVerified && !wasRevoked)
            {
                var pending = await db.PatientAccountLinks.SingleOrDefaultAsync(x =>
                    x.AccountId == booker.Id && x.Status == DCMS.Domain.Features.PatientLinks.PatientLinkStatus.Pending, ct);
                var note = $"Đã đối chiếu danh tính trực tiếp tại quầy khi tiếp nhận lịch {a.Code}.";
                if (pending != null)
                {
                    var matchesPending = PatientLinkSupport.NormalizeName(pending.DeclaredFullName) == normalizedPatientName
                        && (pending.DeclaredBirthDate == null || patient.BirthDate == null || pending.DeclaredBirthDate == patient.BirthDate)
                        && (pending.DeclaredPatientCode == null || string.Equals(pending.DeclaredPatientCode, patient.PatientCode, StringComparison.OrdinalIgnoreCase));
                    if (matchesPending)
                    {
                        var before = PatientLinkSupport.Snapshot(pending);
                        pending.Status = DCMS.Domain.Features.PatientLinks.PatientLinkStatus.Verified;
                        pending.PatientId = patient.Id;
                        pending.ReviewingEmployeeId = actor.EmployeeId;
                        pending.VerificationNote = note;
                        pending.ReviewedAt = now;
                        pending.Version++;
                        PatientLinkSupport.AddAudit(db, pending, actorId, "VerifyAtCheckIn", $"Tiếp nhận lịch {a.Code}", before, now);
                    }
                    else
                    {
                        var beforePending = PatientLinkSupport.Snapshot(pending);
                        pending.Status = DCMS.Domain.Features.PatientLinks.PatientLinkStatus.Withdrawn;
                        pending.WithdrawnAt = now;
                        pending.Version++;
                        PatientLinkSupport.AddAudit(db, pending, actorId, "WithdrawAtCheckIn",
                            $"Thay bằng hồ sơ đối chiếu trực tiếp tại quầy ({patient.PatientCode})", beforePending, now);
                        await db.SaveChangesAsync(ct);
                        pending = null;
                    }
                }
                if (pending == null)
                {
                    var link = new DCMS.Domain.Features.PatientLinks.PatientAccountLink
                    {
                        RequestCode = PatientLinkSupport.NewRequestCode(now),
                        AccountId = booker.Id,
                        PatientId = patient.Id,
                        Status = DCMS.Domain.Features.PatientLinks.PatientLinkStatus.Verified,
                        RequestedAt = now,
                        DeclaredFullName = patient.FullName,
                        DeclaredBirthDate = patient.BirthDate,
                        DeclaredPatientCode = patient.PatientCode,
                        RequestNote = $"Liên kết trực tiếp tại quầy từ lịch {a.Code}.",
                        ReviewingEmployeeId = actor.EmployeeId,
                        VerificationNote = note,
                        ReviewedAt = now
                    };
                    db.PatientAccountLinks.Add(link);
                    PatientLinkSupport.AddAudit(db, link, actorId, "VerifyAtCheckIn", $"Tiếp nhận lịch {a.Code}", null, now);
                }
                if (!await users.IsInRoleAsync(booker, AccountRoles.Patient))
                    await users.AddToRoleAsync(booker, AccountRoles.Patient);
            }
            return;
        }

        if (a.FamilyMemberId.HasValue)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(90121, {booker.Id})", ct);
            var member = await db.Set<DCMS.Domain.Features.FamilyMembers.FamilyMember>().AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == a.FamilyMemberId.Value && x.OwnerAccountId == booker.Id && x.DeletedAt == null, ct);
            if (member == null) return;

            var otherFamily = await db.Appointments
                .Where(x => x.Id != a.Id && x.BookerAccountId == booker.Id && x.FamilyMemberId == member.Id
                    && x.PatientId == null && x.Status == "Confirmed")
                .ToListAsync(ct);
            foreach (var other in otherFamily)
            {
                if (PatientLinkSupport.NormalizeName(other.AttendeeName) == normalizedPatientName
                    && (!other.BookingInfo.AttendeeBirthDate.HasValue || other.BookingInfo.AttendeeBirthDate == patient.BirthDate))
                {
                    other.PatientId = patient.Id;
                    other.Version++;
                }
            }

            var history = await db.Set<DCMS.Domain.Features.FamilyMembers.FamilyRecordAccess>()
                .Where(x => x.FamilyMemberId == member.Id && x.OwnerAccountId == booker.Id)
                .ToArrayAsync(ct);
            if (history.Any(x => x.Status != "Pending")) return;
            if (PatientLinkSupport.NormalizeName(member.FullName) != normalizedPatientName
                || (member.BirthDate.HasValue && member.BirthDate != patient.BirthDate)) return;

            var pendingAccess = history.SingleOrDefault();
            if (pendingAccess != null && (pendingAccess.DeclaredFullName != member.FullName
                || pendingAccess.DeclaredBirthDate != member.BirthDate
                || (pendingAccess.DeclaredPatientCode != null && !pendingAccess.DeclaredPatientCode.Equals(patient.PatientCode, StringComparison.OrdinalIgnoreCase))))
                return;

            var row = pendingAccess ?? new DCMS.Domain.Features.FamilyMembers.FamilyRecordAccess
            {
                FamilyMemberId = member.Id,
                OwnerAccountId = booker.Id,
                Code = "FA-" + Guid.NewGuid().ToString("N").ToUpperInvariant(),
                DeclaredFullName = member.FullName,
                DeclaredBirthDate = member.BirthDate,
                Relationship = member.Relationship,
                RequestedAt = now
            };
            if (pendingAccess == null) db.Add(row); else row.Version++;
            row.PatientId = patient.Id;
            row.BranchId = a.BranchId;
            row.Status = "Verified";
            row.Scopes = [.. DCMS.Domain.Features.FamilyMembers.FamilyRecordScopes.All];
            row.ExpiresAt = now.AddDays(365);
            row.DecidedAt = now;
            row.DecidedBy = actorId;
            row.SharingBasis = "DefaultFamilyBooking";
            row.VerificationNote = $"Liên kết mặc định từ lịch đặt hộ {a.Id} và lượt tiếp nhận {visit.Id}; không ghi nhận xác minh đồng ý riêng.";
            row.PublicNote = "Bạn được xem hồ sơ người thân mặc định từ lịch đặt hộ đã được phòng khám tiếp nhận.";
            db.Add(new DCMS.Domain.Features.FamilyMembers.FamilyRecordAudit
            {
                AccessId = row.Id,
                ActorAccountId = actorId,
                Action = "DefaultGranted",
                Reason = $"Appointment:{a.Id}; Visit:{visit.Id}; Patient:{patient.Id}; Branch:{a.BranchId}",
                OccurredAt = now
            });
        }
    }
}

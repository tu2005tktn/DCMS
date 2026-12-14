using System.Text.Json;
using DCMS.Application.Common;
using DCMS.Application.Features.Patients;
using DCMS.Application.Features.SystemSettings;
using DCMS.Domain.Features.PatientLinks;
using DCMS.Domain.Features.Patients;
using DCMS.Domain.Features.Visits;
using DCMS.Infrastructure.Features.SystemSettings;
using DCMS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using static DCMS.Infrastructure.Features.PatientLinks.PatientLinkSupport;

namespace DCMS.Infrastructure.Features.Patients;

// S05/S06 (UC-08, UC-09, UC-38). Search never creates, merges or changes a record; shared phones never merge identities.
public sealed class PatientService(DcmsDbContext db, DCMS.Application.Features.SystemSettings.ISettingsAccess access) : IPatientService
{
    private const string Entity = "bệnh nhân";

    public async Task<PatientPage> SearchAsync(int actorId, string? keyword, DateOnly? birthDate, bool includeArchived, int page, int pageSize, int? branchId,
        CancellationToken ct)
    {
        if (page < 1 || !PatientRules.PageSizes.Contains(pageSize) || page > int.MaxValue / pageSize) Invalid("Phân trang");
        var term = Optional(keyword, "Từ khóa", PatientRules.SearchMaxLength);
        var query = await ScopedAsync(actorId, ct, branchId);
        if (!includeArchived) query = query.Where(x => !x.IsArchived);
        if (birthDate is { } birth) query = query.Where(x => x.BirthDate == birth);
        if (term != null)
        {
            var code = term.ToUpperInvariant();
            var name = NormalizeName(term);
            var digits = PatientRules.Digits(term);
            query = digits.Length >= PatientRules.PhoneSearchMinDigits
                ? query.Where(x => x.PatientCode.Contains(code) || x.NormalizedName.Contains(name) || (x.Phone != null && x.Phone.Contains(digits)))
                : query.Where(x => x.PatientCode.Contains(code) || x.NormalizedName.Contains(name));
        }
        var total = await query.CountAsync(ct);
        var rows = await query.OrderBy(x => x.NormalizedName).ThenBy(x => x.PatientCode)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var lastVisits = await LastVisitsAsync(actorId, rows.Select(x => x.Id).ToArray(), branchId, ct);
        return new(rows.Select(x => ToItem(x) with { LastVisitAt = lastVisits.GetValueOrDefault(x.Id) }).ToArray(), total, page, pageSize);
    }

    // S05 "Lần khám gần nhất": latest started visit (not Queued/Cancelled) in the branches the actor may read
    // (docs/implementation/UC08-09-38-S05-S06.md §API).
    private async Task<Dictionary<int, DateTimeOffset?>> LastVisitsAsync(int actorId, int[] patientIds, int? branchId,
        CancellationToken ct)
    {
        if (patientIds.Length == 0) return [];
        var visits = db.Visits.AsNoTracking().Where(v => patientIds.Contains(v.PatientId) &&
            (v.Status == VisitStatuses.InProgress || v.Status == VisitStatuses.ExaminationConfirmed || v.Status == VisitStatuses.Completed));
        if (branchId is { } one) visits = visits.Where(v => v.BranchId == one);
        else
        {
            var scope = await access.ResolveAsync(actorId, ct);
            if (!scope.Owner)
            {
                var branches = scope.BranchIds;
                visits = visits.Where(v => branches.Contains(v.BranchId));
            }
        }
        return await visits.GroupBy(v => v.PatientId)
            .Select(g => new { PatientId = g.Key, At = g.Max(v => (DateTimeOffset?)v.ArrivalAt) })
            .ToDictionaryAsync(x => x.PatientId, x => x.At, ct);
    }

    public async Task<IReadOnlyList<DuplicateCandidate>> DuplicatesAsync(DuplicateCheckRequest request, CancellationToken ct)
    {
        var name = Required(request.FullName, "Họ tên", PatientRules.FullNameMaxLength)!;
        var phone = PatientRules.NormalizePhone(request.Phone);
        return await FindDuplicatesAsync(NormalizeName(name), request.BirthDate, phone, request.ExcludeId, ct);
    }

    public async Task<PatientDetail> GetAsync(int actorId, int id, CancellationToken ct) =>
        await DetailAsync(await (await ScopedAsync(actorId, ct)).SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw Missing(), ct);

    // Chủ thấy tất cả; nhân viên khác thấy bệnh nhân có lịch hẹn/lượt khám/hồ sơ điều trị tại chi nhánh được gán,
    // hoặc chưa có hoạt động ở chi nhánh nào (docs/specs/S58-BRANCHES-AND-CHAIRS.md §5).
    private async Task<IQueryable<PatientProfile>> ScopedAsync(int actorId, CancellationToken ct, int? branchId = null)
    {
        var all = db.Patients.AsNoTracking();
        var scope = await access.ResolveAsync(actorId, ct);
        if (branchId.HasValue)
        {
            if (!scope.Owner && !scope.BranchIds.Contains(branchId.Value)) throw new BusinessException(403, SystemMessages.Get("MSG05"));
            var one = db.Appointments.Where(a => a.PatientId != null && a.BranchId == branchId).Select(a => a.PatientId!.Value)
                .Union(db.Visits.Where(v => v.BranchId == branchId).Select(v => v.PatientId))
                .Union(db.TreatmentDossiers.Where(d => d.BranchId == branchId).Select(d => d.PatientId));
            return all.Where(x => one.Contains(x.Id));
        }
        if (scope.Owner) return all;
        var branches = scope.BranchIds;
        var mine = db.Appointments.Where(a => a.PatientId != null && branches.Contains(a.BranchId)).Select(a => a.PatientId!.Value)
            .Union(db.Visits.Where(v => branches.Contains(v.BranchId)).Select(v => v.PatientId))
            .Union(db.TreatmentDossiers.Where(d => branches.Contains(d.BranchId)).Select(d => d.PatientId));
        var any = db.Appointments.Where(a => a.PatientId != null).Select(a => a.PatientId!.Value)
            .Union(db.Visits.Select(v => v.PatientId)).Union(db.TreatmentDossiers.Select(d => d.PatientId));
        return all.Where(x => mine.Contains(x.Id) || !any.Contains(x.Id));
    }

    public async Task<PatientChange> CreateAsync(int actorId, CreatePatientRequest request, CancellationToken ct)
    {
        var input = Validate(request.FullName, request.BirthDate, request.Gender, request.Phone, request.Address,
            request.GuardianName, request.GuardianRelationship, request.GuardianPhone, request.Note);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // DCMS-122: a retried create (same actor + key + payload) returns the first patient; nothing new is issued.
        string? fingerprint = null;
        if (request.RequestKey is { } key)
        {
            if (key == Guid.Empty) throw new BusinessException(400, SystemMessages.Get("MSG04", "Mã yêu cầu") with { Field = "requestKey" });
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({$"patient-create:{actorId}:{key}"}, 0))", ct);
            fingerprint = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request with { RequestKey = null }))));
            var prior = await db.Set<PatientCreateReceipt>().AsNoTracking().SingleOrDefaultAsync(x => x.ActorId == actorId && x.RequestKey == key, ct);
            if (prior != null)
            {
                if (prior.Fingerprint != fingerprint) throw new BusinessException(409, SystemMessages.Get("MSG41") with { Field = "requestKey" });
                var existing = await db.Patients.AsNoTracking().SingleAsync(x => x.Id == prior.PatientId, ct);
                return new(await DetailAsync(existing, ct), SystemMessages.Get("MSG53", "hồ sơ bệnh nhân", value: existing.PatientCode));
            }
        }
        var policy = await PolicyAsync(request.PolicyVersion, ct);
        RequirePolicy(policy, input);
        var (extra, names) = await ValidateExtraAsync(request.ProfileDate, request.SourceId, request.CustomerGroupId, request.OccupationId,
            request.IntakeHistoryIds, request.IntakeHistoryOther, null, ct);
        RequireExtraPolicy(policy, extra);
        // S58 code mode (GBR-177): AutoOnly ignores client input, ManualOnly requires it.
        var manualCode = policy.PatientCode.Mode == PatientCodeModes.AutoOnly ? null
            : Optional(request.PatientCode, "Mã bệnh nhân", PatientRules.PatientCodeMaxLength)?.ToUpperInvariant();
        if (manualCode == null && policy.PatientCode.Mode == PatientCodeModes.ManualOnly) RequiredField("Mã bệnh nhân", "patientCode");
        if (manualCode != null && !PatientRules.CodeValid(manualCode)) Invalid("Mã bệnh nhân");
        await RequireReviewAsync(input, null, request.DuplicatesReviewed, ct);
        if (manualCode != null && await db.Patients.AnyAsync(x => x.PatientCode == manualCode, ct)) throw DuplicateCode();

        var now = DateTimeOffset.UtcNow;
        var patient = new PatientProfile { PatientCode = manualCode ?? await NextCodeAsync(policy.PatientCode.Prefix, ct), CreatedAt = now, UpdatedAt = now };
        var changes = Apply(patient, input).Concat(ApplyExtra(patient, extra, names, actorId, now)).ToList();
        await SaveAsync(() =>
        {
            db.Patients.Add(patient);
            return Task.CompletedTask;
        }, ct);
        if (request.RequestKey is { } receiptKey)
            db.Add(new PatientCreateReceipt { ActorId = actorId, RequestKey = receiptKey, Fingerprint = fingerprint!, PatientId = patient.Id, CreatedAt = now });
        await AuditAsync(patient.Id, actorId, PatientAuditActions.Create, null,
            [new("Mã bệnh nhân", null, patient.PatientCode), .. changes], now, ct);
        await transaction.CommitAsync(ct);
        return new(await DetailAsync(patient, ct), SystemMessages.Get("MSG53", "hồ sơ bệnh nhân", value: patient.PatientCode));
    }

    public async Task<PatientChange> UpdateAsync(int actorId, int id, UpdatePatientRequest request, CancellationToken ct)
    {
        // Same visibility as reading: a patient the actor cannot open cannot be edited or archived either.
        if (!await (await ScopedAsync(actorId, ct)).AnyAsync(x => x.Id == id, ct)) throw Missing();
        var patient = await db.Patients.SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw Missing();
        if (patient.IsArchived) throw new BusinessException(409, SystemMessages.Get("MSG51"));
        if (patient.Version != request.Version) throw Stale();
        var input = Validate(request.FullName, request.BirthDate, request.Gender, request.Phone, request.Address,
            request.GuardianName, request.GuardianRelationship, request.GuardianPhone, request.Note);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var policy = await PolicyAsync(request.PolicyVersion, ct);
        RequirePolicy(policy, input);
        var (extra, names) = await ValidateExtraAsync(request.ProfileDate, request.SourceId, request.CustomerGroupId, request.OccupationId,
            request.IntakeHistoryIds, request.IntakeHistoryOther, patient, ct);
        RequireExtraPolicy(policy, extra);
        await RequireReviewAsync(input, id, request.DuplicatesReviewed, ct);
        var now = DateTimeOffset.UtcNow;
        var changes = Apply(patient, input).Concat(ApplyExtra(patient, extra, names, actorId, now)).ToList();
        if (changes.Count == 0) return new(await DetailAsync(patient, ct), SystemMessages.Get("MSG44"));
        patient.UpdatedAt = now;
        patient.Version++;
        await SaveAsync(() => Task.CompletedTask, ct);
        await AuditAsync(patient.Id, actorId, PatientAuditActions.Update, null, changes, now, ct);
        await transaction.CommitAsync(ct);
        return new(await DetailAsync(patient, ct), SystemMessages.Get("MSG44"));
    }

    public async Task<PatientChange> ArchiveAsync(int actorId, int id, ArchivePatientRequest request, bool archive, CancellationToken ct)
    {
        var reason = Required(request.Reason, archive ? "Lý do ngừng sử dụng" : "Lý do khôi phục", PatientRules.ArchiveReasonMaxLength);
        // Same visibility as reading: a patient the actor cannot open cannot be edited or archived either.
        if (!await (await ScopedAsync(actorId, ct)).AnyAsync(x => x.Id == id, ct)) throw Missing();
        var patient = await db.Patients.SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw Missing();
        if (patient.Version != request.Version || patient.IsArchived == archive) throw Stale();
        var now = DateTimeOffset.UtcNow;
        patient.IsArchived = archive;
        patient.ArchivedAt = archive ? now : null;
        patient.ArchiveReason = archive ? reason : null;
        patient.UpdatedAt = now;
        patient.Version++;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await SaveAsync(() => Task.CompletedTask, ct);
        await AuditAsync(patient.Id, actorId, archive ? PatientAuditActions.Archive : PatientAuditActions.Restore, reason,
            [new("Trạng thái", archive ? "Đang sử dụng" : "Ngừng sử dụng", archive ? "Ngừng sử dụng" : "Đang sử dụng")], now, ct);
        await transaction.CommitAsync(ct);
        return new(await DetailAsync(patient, ct),
            SystemMessages.Get("MSG53", archive ? "ngừng sử dụng hồ sơ" : "khôi phục hồ sơ", value: patient.PatientCode));
    }

    public async Task<OwnPatientRecord> OwnAsync(int accountId, CancellationToken ct)
    {
        var (link, patient) = await OwnLinkAsync(accountId, tracked: false, ct);
        db.PatientLinkAudits.Add(new PatientLinkAudit
        {
            LinkId = link.Id, ActorAccountId = accountId, Action = "OwnRecordRead", OccurredAt = DateTimeOffset.UtcNow,
            AfterJson = $"{{\"patientId\":{patient.Id}}}"
        });
        await db.SaveChangesAsync(ct);
        return ToOwn(patient, link);
    }

    public async Task<OwnPatientChange> UpdateOwnAsync(int accountId, UpdateOwnPatientRequest request, CancellationToken ct)
    {
        var (link, patient) = await OwnLinkAsync(accountId, tracked: true, ct);
        if (patient.IsArchived) throw new BusinessException(409, SystemMessages.Get("MSG51"));
        if (patient.Version != request.Version) throw Stale();
        // The administrative note is internal to the clinic: kept as is, never shown or edited by the patient.
        var input = Validate(request.FullName, request.BirthDate, request.Gender, request.Phone, request.Address,
            request.GuardianName, request.GuardianRelationship, request.GuardianPhone, patient.Note);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Catalog-backed fields are not on the patient's own form: kept as is and not enforced here (S58 đợt 3).
        RequirePolicy(await PolicyAsync(null, ct), input);
        var changes = Apply(patient, input);
        if (changes.Count > 0)
        {
            var now = DateTimeOffset.UtcNow;
            patient.UpdatedAt = now;
            patient.Version++;
            await SaveAsync(() => Task.CompletedTask, ct);
            await AuditAsync(patient.Id, accountId, PatientAuditActions.Update, "Bệnh nhân tự cập nhật qua ứng dụng", changes, now, ct);
            await transaction.CommitAsync(ct);
        }
        return new(ToOwn(patient, link), SystemMessages.Get("MSG44"));
    }

    // Rechecked against the database on every request so a revoked link blocks the next read or save (GBR-075).
    private async Task<(PatientAccountLink Link, PatientProfile Patient)> OwnLinkAsync(int accountId, bool tracked, CancellationToken ct)
    {
        var link = await db.PatientAccountLinks.AsNoTracking()
            .SingleOrDefaultAsync(x => x.AccountId == accountId && x.Status == PatientLinkStatus.Verified, ct)
            ?? throw new BusinessException(403, SystemMessages.Get("MSG05"));
        var patients = tracked ? db.Patients : db.Patients.AsNoTracking();
        var patient = await patients.SingleAsync(x => x.Id == link.PatientId, ct);
        return (link, patient);
    }

    private static OwnPatientRecord ToOwn(PatientProfile x, PatientAccountLink link) =>
        new(x.PatientCode, x.FullName, x.BirthDate, x.Gender, x.Phone, x.Address, x.GuardianName, x.GuardianRelationship,
            x.GuardianPhone, x.IsArchived, link.ReviewedAt ?? link.RequestedAt, x.UpdatedAt, x.Version);

    public async Task<IReadOnlyList<PatientAuditEntry>> AuditAsync(int actorId, int id, CancellationToken ct)
    {
        if (!await (await ScopedAsync(actorId, ct)).AnyAsync(x => x.Id == id, ct)) throw Missing();
        var rows = await (from audit in db.PatientAudits.AsNoTracking()
                          join user in db.Users.AsNoTracking() on audit.ActorAccountId equals user.Id
                          where audit.PatientId == id
                          orderby audit.OccurredAt descending, audit.Id descending
                          select new { audit, user.FullName }).ToListAsync(ct);
        return rows.Select(x => new PatientAuditEntry(x.audit.Id, x.audit.Action, x.FullName, x.audit.Reason,
            JsonSerializer.Deserialize<PatientFieldChange[]>(x.audit.ChangesJson) ?? [], x.audit.OccurredAt)).ToArray();
    }

    private sealed record Input(string FullName, DateOnly? BirthDate, string? Gender, string? Phone, string? Address,
        string? GuardianName, string? GuardianRelationship, string? GuardianPhone, string? Note);

    private static Input Validate(string? fullName, DateOnly? birthDate, string? gender, string? phone, string? address,
        string? guardianName, string? guardianRelationship, string? guardianPhone, string? note)
    {
        var name = Required(fullName, "Họ tên", PatientRules.FullNameMaxLength)!;
        if (!PatientRules.DateValid(birthDate, ClinicToday())) Invalid("Ngày sinh");
        var sex = Optional(gender, "Giới tính", PatientRules.GenderMaxLength)?.ToUpperInvariant();
        if (sex != null && !PatientGenders.All.Contains(sex)) Invalid("Giới tính");
        var contact = ValidPhone(phone, "Số điện thoại");
        var guardian = Optional(guardianName, "Tên người giám hộ", PatientRules.GuardianNameMaxLength);
        var relationship = Optional(guardianRelationship, "Quan hệ với bệnh nhân", PatientRules.GuardianRelationshipMaxLength);
        var guardianContact = ValidPhone(guardianPhone, "Số điện thoại người giám hộ");
        switch (PatientRules.GuardianGapOf(guardian, relationship, guardianContact))
        {
            case GuardianGap.Name: Required(null, "tên người giám hộ", PatientRules.GuardianNameMaxLength); break;
            case GuardianGap.Relationship: Required(null, "quan hệ với bệnh nhân", PatientRules.GuardianRelationshipMaxLength); break;
        }
        return new(name, birthDate, sex, contact, Optional(address, "Địa chỉ", PatientRules.AddressMaxLength), guardian, relationship, guardianContact,
            Optional(note, "Ghi chú", PatientRules.NoteMaxLength));
    }

    private static string? ValidPhone(string? value, string field)
    {
        var trimmed = Optional(value, field, PatientRules.PhoneMaxLength);
        if (trimmed == null) return null;
        if (!PatientRules.PhoneValid(trimmed)) Invalid(field);
        return PatientRules.NormalizePhone(trimmed)!;
    }

    private static List<PatientFieldChange> Apply(PatientProfile patient, Input input)
    {
        var changes = new List<PatientFieldChange>();
        void Set(string field, string? before, string? after, Action assign)
        {
            if (before == after) return;
            changes.Add(new(field, before, after));
            assign();
        }
        Set("Họ tên", Empty(patient.FullName), input.FullName, () =>
        {
            patient.FullName = input.FullName;
            patient.NormalizedName = NormalizeName(input.FullName);
        });
        Set("Ngày sinh", patient.BirthDate?.ToString("yyyy-MM-dd"), input.BirthDate?.ToString("yyyy-MM-dd"), () => patient.BirthDate = input.BirthDate);
        Set("Giới tính", patient.Gender, input.Gender, () => patient.Gender = input.Gender);
        Set("Số điện thoại", patient.Phone, input.Phone, () => patient.Phone = input.Phone);
        Set("Địa chỉ", patient.Address, input.Address, () => patient.Address = input.Address);
        Set("Tên người giám hộ", patient.GuardianName, input.GuardianName, () => patient.GuardianName = input.GuardianName);
        Set("Quan hệ với bệnh nhân", patient.GuardianRelationship, input.GuardianRelationship, () => patient.GuardianRelationship = input.GuardianRelationship);
        Set("SĐT người giám hộ", patient.GuardianPhone, input.GuardianPhone, () => patient.GuardianPhone = input.GuardianPhone);
        Set("Ghi chú", patient.Note, input.Note, () => patient.Note = input.Note);
        return changes;
    }

    private static string? Empty(string value) => value.Length == 0 ? null : value;

    // Possible duplicates require human review; nothing is merged automatically (GBR-033, UC-38 A2).
    private async Task RequireReviewAsync(Input input, int? excludeId, bool reviewed, CancellationToken ct)
    {
        if (reviewed) return;
        if ((await FindDuplicatesAsync(NormalizeName(input.FullName), input.BirthDate, input.Phone, excludeId, ct)).Count > 0)
            Required(null, "xác nhận đã đối chiếu hồ sơ nghi trùng", 0);
    }

    private async Task<IReadOnlyList<DuplicateCandidate>> FindDuplicatesAsync(string name, DateOnly? birthDate, string? phone,
        int? excludeId, CancellationToken ct)
    {
        var given = PatientRules.GivenName(name);
        var spacedGiven = " " + given;
        var rows = await db.Patients.AsNoTracking()
            .Where(x => x.Id != excludeId)
            .Where(x => x.NormalizedName == name || (phone != null && x.Phone == phone)
                || (birthDate != null && x.BirthDate == birthDate && (x.NormalizedName == given || x.NormalizedName.EndsWith(spacedGiven))))
            .OrderBy(x => x.PatientCode).Take(PatientRules.MaxDuplicates).ToListAsync(ct);
        return rows.Select(x => new DuplicateCandidate(ToItem(x), PatientRules.DuplicateMatches(x.NormalizedName, x.Phone, x.BirthDate, name, phone, birthDate)
            .Select(match => match switch
            {
                DuplicateMatch.Name => "Trùng họ tên",
                DuplicateMatch.Phone => "Trùng số điện thoại",
                _ => "Trùng ngày sinh"
            }).ToList())).ToArray();
    }

    public Task<PatientFormPolicy> FormPolicyAsync(CancellationToken ct) => ClinicSettingsStore.PolicyAsync(db, ct);

    // Called inside the save transaction: the shared lock waits for an in-flight S58 write, so the policy cannot change before commit.
    private async Task<PatientFormPolicy> PolicyAsync(int? expectedVersion, CancellationToken ct)
    {
        await db.Database.ExecuteSqlRawAsync(ClinicSettingsStore.SharedLock, ct);
        var policy = await ClinicSettingsStore.PolicyAsync(db, ct);
        if (expectedVersion is { } version && version != policy.Version)
            throw new BusinessException(409, SystemMessages.Get("MSG41") with { Field = "policyVersion" });
        return policy;
    }

    // S58 required fields (GBR-176) apply to the next administrative save only; old records stay readable and are never backfilled.
    private static void RequirePolicy(PatientFormPolicy policy, Input input)
    {
        var required = policy.RequiredFields;
        if (required.BirthDate && input.BirthDate == null) RequiredField("Ngày sinh", "birthDate");
        if (required.Gender && input.Gender == null) RequiredField("Giới tính", "gender");
        if (required.Phone && input.Phone == null) RequiredField("Số điện thoại", "phone");
        if (required.Address && input.Address == null) RequiredField("Địa chỉ", "address");
    }

    private sealed record Extra(DateOnly? ProfileDate, Guid? SourceId, Guid? CustomerGroupId, Guid? OccupationId, Guid[] IntakeIds, string? IntakeOther);

    // A new choice must be an active entry of the right kind; a value already on the record stays valid after deactivation (SET-01).
    private async Task<(Extra Extra, IReadOnlyDictionary<Guid, string> Names)> ValidateExtraAsync(DateOnly? profileDate, Guid? sourceId,
        Guid? customerGroupId, Guid? occupationId, IReadOnlyList<Guid>? intake, string? other, PatientProfile? current, CancellationToken ct)
    {
        if (!PatientRules.DateValid(profileDate, ClinicToday())) InvalidField("Ngày lập hồ sơ", "profileDate");
        var intakeIds = (intake ?? []).Distinct().ToArray();
        if (intakeIds.Length != (intake?.Count ?? 0)) InvalidField("Tiền sử", "intakeHistoryIds");
        var wanted = new List<(Guid Id, string Kind, string Label, string Field, bool Kept)>();
        void Want(Guid? id, bool kept, string kind, string label, string field) { if (id is { } value) wanted.Add((value, kind, label, field, kept)); }
        Want(sourceId, sourceId == current?.SourceId, ReferenceKinds.PatientSources, "Nguồn", "sourceId");
        Want(customerGroupId, customerGroupId == current?.CustomerGroupId, ReferenceKinds.CustomerGroups, "Phân nhóm khách hàng", "customerGroupId");
        Want(occupationId, occupationId == current?.OccupationId, ReferenceKinds.Occupations, "Nghề nghiệp", "occupationId");
        foreach (var id in intakeIds) Want(id, current?.IntakeHistoryIds.Contains(id) == true, ReferenceKinds.IntakeHistory, "Tiền sử", "intakeHistoryIds");
        var ids = wanted.Select(x => x.Id).Distinct().ToArray();
        var entries = await db.ReferenceEntries.AsNoTracking().Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        foreach (var item in wanted)
            if (!entries.TryGetValue(item.Id, out var entry) || entry.Kind != item.Kind || (!entry.IsActive && !item.Kept)) InvalidField(item.Label, item.Field);
        // Names of values being replaced, for the audit trail.
        Guid?[] previous = [current?.SourceId, current?.CustomerGroupId, current?.OccupationId];
        var old = previous.OfType<Guid>().Concat(current?.IntakeHistoryIds ?? []).Where(x => !entries.ContainsKey(x)).Distinct().ToArray();
        var names = entries.ToDictionary(x => x.Key, x => x.Value.Name);
        foreach (var row in await db.ReferenceEntries.AsNoTracking().Where(x => old.Contains(x.Id)).Select(x => new { x.Id, x.Name }).ToListAsync(ct))
            names[row.Id] = row.Name;
        return (new(profileDate, sourceId, customerGroupId, occupationId, intakeIds, Optional(other, "Tiền sử khác", PatientRules.IntakeOtherMaxLength)), names);
    }

    private static void RequireExtraPolicy(PatientFormPolicy policy, Extra extra)
    {
        var required = policy.RequiredFields;
        if (required.ProfileDate && extra.ProfileDate == null) RequiredField("Ngày lập hồ sơ", "profileDate");
        if (required.Source && extra.SourceId == null) RequiredField("Nguồn", "sourceId");
        if (required.CustomerGroup && extra.CustomerGroupId == null) RequiredField("Phân nhóm khách hàng", "customerGroupId");
    }

    private static List<PatientFieldChange> ApplyExtra(PatientProfile patient, Extra extra, IReadOnlyDictionary<Guid, string> names, int actorId, DateTimeOffset now)
    {
        var changes = new List<PatientFieldChange>();
        string? Name(Guid? id) => id is { } value ? names.GetValueOrDefault(value, value.ToString()) : null;
        void Set(string field, string? before, string? after, Action assign)
        {
            changes.Add(new(field, before, after));
            assign();
        }
        if (patient.ProfileDate != extra.ProfileDate)
            Set("Ngày lập hồ sơ", patient.ProfileDate?.ToString("yyyy-MM-dd"), extra.ProfileDate?.ToString("yyyy-MM-dd"), () => patient.ProfileDate = extra.ProfileDate);
        if (patient.SourceId != extra.SourceId) Set("Nguồn", Name(patient.SourceId), Name(extra.SourceId), () => patient.SourceId = extra.SourceId);
        if (patient.CustomerGroupId != extra.CustomerGroupId)
            Set("Phân nhóm khách hàng", Name(patient.CustomerGroupId), Name(extra.CustomerGroupId), () => patient.CustomerGroupId = extra.CustomerGroupId);
        if (patient.OccupationId != extra.OccupationId)
            Set("Nghề nghiệp", Name(patient.OccupationId), Name(extra.OccupationId), () => patient.OccupationId = extra.OccupationId);
        if (!patient.IntakeHistoryIds.Order().SequenceEqual(extra.IntakeIds.Order()))
            Set("Tiền sử", Empty(string.Join(", ", patient.IntakeHistoryIds.Select(x => Name(x)))), Empty(string.Join(", ", extra.IntakeIds.Select(x => Name(x)))),
                () => patient.IntakeHistoryIds = extra.IntakeIds);
        if (patient.IntakeHistoryOther != extra.IntakeOther)
            Set("Tiền sử khác", patient.IntakeHistoryOther, extra.IntakeOther, () => patient.IntakeHistoryOther = extra.IntakeOther);
        // Intake answers are patient-reported: keep who recorded the latest change and when.
        if (changes.Any(x => x.Field.StartsWith("Tiền sử"))) { patient.IntakeRecordedAt = now; patient.IntakeRecordedBy = actorId; }
        return changes;
    }

    private static void InvalidField(string label, string field) =>
        throw new BusinessException(400, SystemMessages.Get("MSG04", label) with { Field = field });

    private static void RequiredField(string label, string field) =>
        throw new BusinessException(400, SystemMessages.Get("MSG02", label) with { Field = field });

    private async Task<string> NextCodeAsync(string prefix, CancellationToken ct)
    {
        while (true)
        {
            var next = await db.Database.SqlQuery<long>($"SELECT nextval('patient_code_seq') AS \"Value\"").SingleAsync(ct);
            var code = $"{prefix}{next:000000}";
            if (!await db.Patients.AnyAsync(x => x.PatientCode == code, ct)) return code;
        }
    }

    private async Task SaveAsync(Func<Task> change, CancellationToken ct)
    {
        await change();
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw Stale(); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw DuplicateCode();
        }
    }

    private async Task AuditAsync(int patientId, int actorId, string action, string? reason, IReadOnlyList<PatientFieldChange> changes,
        DateTimeOffset at, CancellationToken ct)
    {
        db.PatientAudits.Add(new PatientAudit
        {
            PatientId = patientId, ActorAccountId = actorId, Action = action, Reason = reason, OccurredAt = at,
            ChangesJson = JsonSerializer.Serialize(changes)
        });
        await db.SaveChangesAsync(ct);
    }

    private async Task<PatientDetail> DetailAsync(PatientProfile x, CancellationToken ct)
    {
        var verified = await (from link in db.PatientAccountLinks.AsNoTracking()
                              join user in db.Users.AsNoTracking() on link.AccountId equals user.Id
                              where link.PatientId == x.Id && link.Status == PatientLinkStatus.Verified
                              select new { user.UserName, ReviewedAt = link.Details.ReviewedAt }).FirstOrDefaultAsync(ct);
        var now = DateTimeOffset.UtcNow;
        var delegated = await (from access in db.Set<DCMS.Domain.Features.FamilyMembers.FamilyRecordAccess>().AsNoTracking()
                               join user in db.Users.AsNoTracking() on access.OwnerAccountId equals user.Id
                               where access.PatientId == x.Id && access.Status == DCMS.Domain.Features.FamilyMembers.FamilyAccessStatuses.Verified
                                   && (access.ExpiresAt == null || access.ExpiresAt > now)
                               orderby access.Details.DecidedAt descending
                               select new PatientDelegatedLinkInfo(user.UserName!, user.FullName, access.Details.Relationship,
                                   access.Details.DecidedAt, access.ExpiresAt)).ToArrayAsync(ct);
        Guid?[] single = [x.SourceId, x.CustomerGroupId, x.OccupationId];
        var ids = single.OfType<Guid>().Concat(x.IntakeHistoryIds).Distinct().ToArray();
        var entries = await db.ReferenceEntries.AsNoTracking().Where(e => ids.Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, e => new PatientReference(e.Id, e.Name, e.IsActive), ct);
        PatientReference? Ref(Guid? id) => id is { } value ? entries.GetValueOrDefault(value) : null;
        var recorder = x.IntakeRecordedBy is { } by
            ? await db.Users.AsNoTracking().Where(u => u.Id == by).Select(u => u.FullName).SingleOrDefaultAsync(ct) : null;
        return new(x.Id, x.PatientCode, x.FullName, x.BirthDate, x.Gender, x.Phone, x.Address, x.GuardianName,
            x.GuardianRelationship, x.GuardianPhone, x.Note, x.IsArchived, x.ArchivedAt, x.ArchiveReason, x.CreatedAt, x.UpdatedAt,
            x.Version, new(verified?.UserName, verified?.ReviewedAt, delegated.Length == 0 ? null : delegated), x.ProfileDate, Ref(x.SourceId), Ref(x.CustomerGroupId), Ref(x.OccupationId),
            x.IntakeHistoryIds.Select(id => entries.GetValueOrDefault(id)).OfType<PatientReference>().ToArray(), x.IntakeHistoryOther,
            x.IntakeRecordedAt, recorder);
    }

    // LastVisitAt is filled by SearchAsync (LastVisitsAsync); other callers leave it null.
    private static PatientListItem ToItem(PatientProfile x) =>
        new(x.Id, x.PatientCode, x.FullName, x.BirthDate, x.Gender, x.Phone, x.IsArchived, null, x.UpdatedAt);

    private static BusinessException Missing() => new(404, SystemMessages.Get("MSG42"));
    private static BusinessException DuplicateCode() => new(409, SystemMessages.Get("MSG50", Entity));
}

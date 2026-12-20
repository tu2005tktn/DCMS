using System.Text.Json;
using DCMS.Application.Features.Examinations;
using DCMS.Application.Features.SystemSettings;
using DCMS.Domain.Common;
using DCMS.Domain.Features.Appointments;
using DCMS.Domain.Features.Examinations;
using DCMS.Domain.Features.Finance;
using DCMS.Domain.Features.Patients;
using DCMS.Domain.Features.Prescriptions;
using DCMS.Domain.Features.Scheduling;
using DCMS.Domain.Features.SystemSettings;
using DCMS.Domain.Features.Treatment;
using DCMS.Domain.Features.Visits;
using DCMS.Infrastructure.Features.Examinations;
using DCMS.Infrastructure.Features.Treatment;
using Microsoft.EntityFrameworkCore;

namespace DCMS.Infrastructure.DevelopmentData;

public sealed partial class ClinicDataSeeder
{
    // What the clock says about an appointment.
    private enum Stage { Upcoming, Waiting, Running, Done }

    private readonly record struct Slot(DateOnly Date, int Start, int Minutes)
    {
        public int End => Start + Minutes;
        public DateTimeOffset StartAt => At(Date, Start);
        public DateTimeOffset EndAt => At(Date, End);
    }

    // What one performed service or lab order costs the patient and how much of it is paid.
    private sealed class Charge
    {
        public required Guid Id { get; init; }
        public required bool IsLab { get; init; }
        public required long PriceVnd { get; init; }
        public long PaidVnd { get; set; }
        public long DueVnd => PriceVnd - PaidVnd;
    }

    private sealed class Story
    {
        public required Case Case { get; init; }
        public required TreatmentDossier Dossier { get; init; }
        public required PatientProfile Patient { get; init; }
        public required StaffMember Dentist { get; init; }
        public List<Charge> Charges { get; } = [];
        public List<LabOrder> OpenLabs { get; } = [];
        public long DepositLeftVnd { get; set; }
        public long PlannedVnd { get; set; }
    }

    private readonly Dictionary<(string Dentist, DateOnly Date), List<(int Start, int End)>> busy = [];
    private readonly HashSet<(string Patient, DateOnly Date)> attending = [];
    private readonly HashSet<string> usedCodes = new(StringComparer.Ordinal);
    private readonly List<Payment> payments = [];
    private readonly List<LabOrder> labOrders = [];
    private Dictionary<(int BranchId, int Number), int> chairIds = [];

    private async Task SeedOperationsAsync(CancellationToken ct)
    {
        chairIds = (await db.SchedulingChairs.AsNoTracking().ToListAsync(ct)).ToDictionary(x => (x.BranchId, int.Parse(x.Code!.Split("-G")[1])), x => x.Id);
        // Stories with a fixed time of day first, so nothing else takes their slot; then in order of time.
        foreach (var story in Cases().OrderBy(x => x.At == null && x.Sessions.All(s => s.At == null)).ThenBy(x => x.Day)) Play(story);
        SeedOtherBookings();

        foreach (var branch in branches.Values)
        {
            // Receipts are numbered per branch in the order the money came in, without gaps.
            long number = 0;
            foreach (var payment in payments.Where(x => x.BranchId == branch.Branch.Id
                && x.Kind is PaymentKinds.TreatmentPayment or PaymentKinds.AdvanceReceived).OrderBy(x => x.RecordedAt))
                payment.ReceiptNo = ++number;
            await db.Database.ExecuteSqlAsync($"UPDATE \"SCHEDULING_BRANCH\" SET \"LastPaymentReceiptNo\" = {number} WHERE \"Id\" = {branch.Branch.Id}", ct);
        }
        var labNumber = 0;
        foreach (var lab in labOrders.OrderBy(x => x.OrderedOn)) lab.Code = $"LB-{++labNumber:000}";
        await db.SaveChangesAsync(ct);
    }

    // ---- Time ----

    private Stage StageOf(Slot slot) =>
        slot.EndAt.AddMinutes(10) <= now ? Stage.Done
        : slot.StartAt <= now ? Stage.Running
        : slot.Date == today && slot.StartAt <= now.AddMinutes(35) ? Stage.Waiting
        : Stage.Upcoming;

    // The nearest day to `day` (earlier for the past, later from today on) on which the dentist has room, after `after`.
    private Slot Reserve(StaffMember dentist, string? patient, int day, int minutes, int? at, DateOnly? after)
    {
        minutes = Math.Clamp((minutes + 14) / 15 * 15, 15, 150);
        var date = today.AddDays(day);
        var step = day < 0 ? -1 : 1;
        for (var attempt = 0; attempt < 90; attempt++)
        {
            if (date <= after) { date = after.Value.AddDays(1); step = 1; }
            if ((patient == null || !attending.Contains((patient, date))) && FreeStart(dentist, date, minutes, at) is { } start)
            {
                if (patient != null) attending.Add((patient, date));
                return Take(dentist, date, start, minutes);
            }
            date = date.AddDays(step);
        }
        throw new InvalidOperationException($"No free time for {dentist.UserName} around day {day}.");
    }

    private Slot Take(StaffMember dentist, DateOnly date, int start, int minutes)
    {
        if (!busy.TryGetValue((dentist.UserName, date), out var taken)) busy[(dentist.UserName, date)] = taken = [];
        taken.Add((start, start + minutes));
        return new Slot(date, start, minutes);
    }

    private int? FreeStart(StaffMember dentist, DateOnly date, int minutes, int? at)
    {
        if (!Works(dentist, date) || ShiftOn(dentist, date) is not { } shift) return null;
        var taken = busy.GetValueOrDefault((dentist.UserName, date)) ?? [];
        bool Free(int start) => start >= shift.Start && start + minutes <= shift.End
            && !(shift.Start < LunchStart && start < LunchEnd && start + minutes > LunchStart)
            && taken.All(x => start >= x.End || start + minutes <= x.Start);
        if (at is { } wanted) return Free(wanted) ? wanted : null;
        var options = Enumerable.Range(0, (shift.End - shift.Start) / 15).Select(x => shift.Start + x * 15).Where(Free).ToArray();
        return options.Length == 0 ? null : options[random.Next(options.Length)];
    }

    private string Code(string prefix, DateTimeOffset at)
    {
        string code;
        do code = ShortCode.New(prefix, at); while (!usedCodes.Add(code));
        return code;
    }

    private int ServiceMinutes(StaffMember dentist, IEnumerable<string> services) =>
        services.Sum(x => branches[dentist.Branch].Services[x].PublicDurationMinutes);

    // ---- One treatment story ----

    private void Play(Case c)
    {
        var dentist = staff[c.Dentist];
        var patient = patients[c.Patient];
        // X-rays are ordered in the examination, taken at once and billed as items of the plan.
        var filmWork = c.Plan.Length == 0 ? [] : c.Films.Select(x => Do(x.Service, x.Result)).ToArray();
        var first = c.Sessions.FirstOrDefault(x => x.Day == c.Day) ?? new Session(c.Day, []);
        first = first with { Work = [.. filmWork, .. first.Work] };
        var later = c.Sessions.Where(x => x.Day != c.Day).ToArray();

        // All times are fixed before anything is written: the plan shows when each item is expected.
        var examination = Reserve(dentist, c.Patient, c.Day, 30 + ServiceMinutes(dentist, c.Films.Select(x => x.Service).Concat(first.Work.Skip(filmWork.Length).Select(x => x.Service))), c.At, null);
        var slots = new List<Slot>();
        var last = examination;
        foreach (var session in later)
        {
            if (StageOf(last) != Stage.Done) break;
            last = Reserve(dentist, c.Patient, session.Day, Math.Max(20, ServiceMinutes(dentist, session.Work.Select(x => x.Service))), session.At, last.Date);
            slots.Add(last);
        }

        var appointment = BookExamination(c, dentist, patient, examination);
        var visit = Arrive(appointment, examination, patient, null, examination.StartAt);
        if (visit == null || !Examine(c, dentist, patient, appointment, visit, examination)) return;
        if (c.Rx != null) Prescribe(c.Rx, patient, dentist, examination.EndAt.AddMinutes(-3));
        if (c.Plan.Length == 0) { Complete(c, appointment, visit, dentist, examination); return; }

        var planned = later.Select((session, index) => (session, Date: index < slots.Count ? slots[index].Date
            : Latest(today.AddDays(session.Day), last.Date.AddDays(7 * (index - slots.Count + 1))))).Prepend((session: first, examination.Date)).ToArray();
        var story = OpenDossier(c, dentist, patient, visit, examination, planned);
        Treat(story, first, examination, examination.StartAt.AddMinutes(28));
        Complete(c, appointment, visit, dentist, examination);

        var previous = examination;
        var allDone = true;
        for (var index = 0; index < slots.Count; index++)
        {
            var (session, slot) = (later[index], slots[index]);
            allDone = FollowUp(story, session, slot, previous.EndAt.AddMinutes(5));
            if (!allDone) return;
            previous = slot;
        }
        if (slots.Count < later.Length) return;
        var dossier = story.Dossier;
        if (c.Close)
        {
            if (dossier.Items.Any(x => !x.DisplayCompleted))
                throw new InvalidOperationException($"{c.Patient}: the dossier is closed with unfinished items.");
            dossier.State = TreatmentDossierStates.Completed;
            AddEvent(story, "DossierClosed", previous.EndAt.AddMinutes(3), new { Outcome = TreatmentCloseOutcomes.CompletedAsAgreed, reason = (string?)null }, raise: true);
        }
        else if (c.StopReason != null)
        {
            dossier.State = TreatmentDossierStates.Stopped;
            AddEvent(story, "DossierClosed", previous.EndAt.AddDays(12), new { Outcome = TreatmentCloseOutcomes.StoppedIncomplete, reason = c.StopReason }, raise: true);
        }
        else if (c.DeleteReason != null) Forfeit(story);
        AddCareTasks(story, previous);
    }

    private static DateOnly Latest(DateOnly a, DateOnly b) => a > b ? a : b;

    private Appointment BookExamination(Case c, StaffMember dentist, PatientProfile patient, Slot slot)
    {
        var walkIn = slot.Date < today && random.Next(5) == 0;
        string[] channels = [AppointmentSources.Phone, AppointmentSources.Phone, AppointmentSources.Zalo, AppointmentSources.Facebook, AppointmentSources.InPerson];
        var source = walkIn ? AppointmentSources.InPerson : channels[random.Next(channels.Length)];
        var createdAt = walkIn ? slot.StartAt.AddMinutes(-12) : At(slot.Date.AddDays(-1 - random.Next(3)), 9 * 60 + random.Next(480));
        return Book(dentist, slot, c.Patient, patient, branches[dentist.Branch].Services["Khám"], c.Symptoms,
            walkIn ? AppointmentKinds.WalkIn : AppointmentKinds.Standard, source, createdAt, null);
    }

    private Appointment Book(StaffMember dentist, Slot slot, string attendee, PatientProfile? patient, SchedulingService? service, string? reason,
        string kind, string source, DateTimeOffset createdAt, Guid? dossierId, string? phone = null, int? bookerAccountId = null, string? bookerName = null)
    {
        var guardian = patient?.Details.GuardianName;
        var appointment = new Appointment
        {
            Code = Code("LH", createdAt), BranchId = branches[dentist.Branch].Branch.Id, BookerAccountId = bookerAccountId ?? AssistantOf(dentist.Branch).AccountId,
            PatientId = patient?.Id, AttendeeName = attendee, Kind = kind, Source = source, ServiceId = service?.Id, Reason = reason,
            DentistId = dentist.EmployeeId, ChairId = chairIds[(branches[dentist.Branch].Branch.Id, dentist.Chair)],
            StartAt = slot.StartAt, EndAt = slot.EndAt, DossierId = dossierId, CreatedAt = Earlier(createdAt, now),
            BookingInfo = new AppointmentBookingInfo
            {
                BookerName = bookerName ?? guardian ?? attendee, BookerContact = phone ?? patient?.Phone, AttendeeBirthDate = patient?.BirthDate,
                AttendeeRelation = bookerName != null || guardian != null ? AttendeeRelations.Relative : AttendeeRelations.Self,
                ExceptionReason = kind == AppointmentKinds.WalkIn ? "Khách đến trực tiếp, còn ghế trống" : null
            }
        };
        db.Add(appointment);
        return appointment;
    }

    private static DateTimeOffset Earlier(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;

    // Check-in at the front desk; null while the appointment is still to come.
    private Visit? Arrive(Appointment appointment, Slot slot, PatientProfile patient, Story? story, DateTimeOffset startedAt)
    {
        var stage = StageOf(slot);
        if (stage == Stage.Upcoming) return null;
        var receptionist = AssistantOf(branches.Single(x => x.Value.Branch.Id == appointment.BranchId).Key);
        var arrival = Earlier(slot.StartAt.AddMinutes(-5 - random.Next(10)), now.AddMinutes(-2));
        var purpose = story != null ? AttendancePurposes.TreatmentContinuation
            : db.Visits.Local.Any(x => x.PatientId == patient.Id) ? AttendancePurposes.PeriodicOrNewProblem : AttendancePurposes.InitialExamination;
        var visit = new Visit
        {
            AppointmentId = appointment.Id, PatientId = patient.Id, BranchId = appointment.BranchId, DentistId = appointment.DentistId,
            ArrivalAt = arrival, RecordedBy = receptionist.AccountId, Purpose = purpose
        };
        db.Add(visit);
        var before = JsonSerializer.Serialize(new { appointment.PatientId, appointment.Status, appointment.Version });
        appointment.Status = AppointmentStatuses.CheckedIn; appointment.Version++;
        db.Add(new VisitAudit
        {
            VisitId = visit.Id, ActorAccountId = receptionist.AccountId, OccurredAt = arrival, BeforeJson = before,
            AfterJson = JsonSerializer.Serialize(new
            {
                visit.PatientId, visit.AppointmentId, visit.ArrivalAt, RecordedAt = arrival, visit.ArrivalReason, visit.Purpose,
                IdentityConfirmed = true, appointment.DossierId, visit.Note, appointment.Version
            })
        });
        AddChange(appointment, "CHECK_IN", receptionist.AccountId, "Đã đối chiếu đúng người đến khám", arrival);
        if (stage == Stage.Waiting) return visit;

        var beforeStart = JsonSerializer.Serialize(new { VisitStatus = visit.Status, VisitVersion = visit.Version, AppointmentStatus = appointment.Status, AppointmentVersion = appointment.Version });
        var dentist = staff.Values.Single(x => x.EmployeeId == appointment.DentistId);
        visit.Status = VisitStatuses.InProgress; visit.Version++;
        appointment.Status = AppointmentStatuses.InProgress; appointment.Version++;
        if (story == null) AddVisitAudit(visit, dentist, "StartExamination", startedAt, new { visit.Status, visit.Version, completedAt = (DateTimeOffset?)null });
        else AddTreatmentVisitAudit(story, appointment, visit, "StartTreatmentVisit", beforeStart, startedAt, "Bắt đầu điều trị theo kế hoạch");
        return visit;
    }

    private void AddChange(Appointment appointment, string action, int actorId, string reason, DateTimeOffset at, Slot? moved = null, string actorKind = "STAFF", Guid? requestKey = null)
    {
        // The booking holds the new time already; a reschedule names the old one.
        db.Add(new AppointmentChange
        {
            AppointmentId = appointment.Id, ActorAccountId = actorId, ActorKind = actorKind, Action = action, Reason = reason, OccurredAt = at,
            RequestKey = requestKey ?? Guid.NewGuid(),
            Old = new AppointmentSlotSnapshot
            {
                Start = moved?.StartAt ?? appointment.StartAt, End = moved?.EndAt ?? appointment.EndAt, DentistId = appointment.DentistId, ChairId = appointment.ChairId
            },
            New = moved == null ? null : new AppointmentSlotSnapshot
            {
                Start = appointment.StartAt, End = appointment.EndAt, DentistId = appointment.DentistId, ChairId = appointment.ChairId
            }
        });
    }

    private void AddVisitAudit(Visit visit, StaffMember actor, string action, DateTimeOffset at, object after) =>
        db.Add(new VisitAudit { VisitId = visit.Id, ActorAccountId = actor.AccountId, Action = action, OccurredAt = at, AfterJson = Json(after) });

    private void AddTreatmentVisitAudit(Story story, Appointment appointment, Visit visit, string action, string before, DateTimeOffset at, string reason) =>
        db.Add(new VisitAudit
        {
            VisitId = visit.Id, ActorAccountId = story.Dentist.AccountId, DecidingDentistId = story.Dentist.EmployeeId, Action = action, Reason = reason,
            OccurredAt = at, BeforeJson = before,
            AfterJson = JsonSerializer.Serialize(new
            {
                VisitStatus = visit.Status, VisitVersion = visit.Version, AppointmentStatus = appointment.Status, AppointmentVersion = appointment.Version, DossierId = story.Dossier.Id
            })
        });

    // ---- Examination ----

    // Writes the examination form and the X-ray orders; false while the examination is not finished.
    private bool Examine(Case c, StaffMember dentist, PatientProfile patient, Appointment appointment, Visit visit, Slot slot)
    {
        var stage = StageOf(slot);
        if (stage == Stage.Waiting) return false;
        var assistant = AssistantOf(dentist.Branch);
        foreach (var film in c.Films)
        {
            var orderedAt = slot.StartAt.AddMinutes(6);
            if (orderedAt > now) return false;
            var order = new InvestigationOrder
            {
                VisitId = visit.Id, Kind = film.Service == ConeBeam ? "Imaging" : "XRay", Name = film.Service, Region = film.Region, Reason = film.Reason,
                CreatedBy = dentist.AccountId, CreatedAt = orderedAt, CreateRequestKey = Guid.NewGuid()
            };
            visit.Investigations.Add(order);
            visit.Version++;
            AddVisitAudit(visit, dentist, "CreateInvestigation", orderedAt, new { order.Id, order.State, order.Version, visitVersion = visit.Version });
            if (stage != Stage.Done) continue;
            order.State = InvestigationStates.Reviewed; order.ResultText = film.Result; order.Interpretation = film.Reading; order.Version = 3;
            (order.ResultBy, order.ResultAt) = (assistant.AccountId, orderedAt.AddMinutes(7));
            (order.ReviewedBy, order.ReviewedAt) = (dentist.AccountId, orderedAt.AddMinutes(11));
            visit.Version++;
            AddVisitAudit(visit, assistant, "ReceiveInvestigationResult", order.ResultAt.Value, new { order.Id, state = InvestigationStates.ResultAvailable, version = 2, visitVersion = visit.Version });
            visit.Version++;
            AddVisitAudit(visit, dentist, "ReviewInvestigation", order.ReviewedAt.Value, new { order.Id, order.State, order.Version, visitVersion = visit.Version });
        }
        if (stage != Stage.Done) return false;

        var confirmedAt = slot.StartAt.AddMinutes(20);
        var content = Content(c, patient);
        db.Add(new VisitExamination
        {
            VisitId = visit.Id, ContentJson = JsonSerializer.Serialize(content, ExaminationService.StoreJson), UpdatedBy = dentist.AccountId, UpdatedAt = confirmedAt
        });
        visit.Status = VisitStatuses.ExaminationConfirmed; visit.Version++;
        AddVisitAudit(visit, dentist, "ConfirmExamination", confirmedAt, new
        {
            examinationVersion = 1, content = ExaminationService.WithDerivedDiagnoses(content), confirmed = true, reason = (string?)null
        });
        return true;
    }

    private ExaminationContent Content(Case c, PatientProfile patient)
    {
        var findings = new List<ToothFinding>();
        foreach (var finding in c.Findings)
        {
            var parts = finding.Where.Split(", ");
            string[] surfaces = finding.Surfaces.Length == 0 ? [] : finding.Surfaces.Split(", ");
            if (!diagnoses.ContainsKey(finding.Diagnosis)) throw new InvalidOperationException($"Unknown diagnosis '{finding.Diagnosis}'.");
            if (parts.All(x => int.TryParse(x, out _)))
                findings.AddRange(parts.Select(x => new ToothFinding(int.Parse(x), null, finding.Condition, surfaces, [finding.Diagnosis])));
            else findings.Add(new ToothFinding(null, finding.Where, finding.Condition, [], [finding.Diagnosis]));
        }
        var row = PatientRows.Single(x => x.Name == patient.FullName);
        var history = (row.History ?? []).Where(x => x != "TS02").Select(x => historyNames[x]).ToArray();
        var allergic = row.History?.Contains("TS02") == true;
        var references = c.Findings.Select(x => diagnoses[x.Diagnosis]).DistinctBy(x => x.Id).Select(x => new ReferenceSnapshot(x.Id, x.Version, x.Name, x.Code)).ToArray();
        return new ExaminationContent(c.Symptoms,
            history.Length == 0 ? new MedicalFact(MedicalFactStates.None, null, true) : new MedicalFact(MedicalFactStates.Present, "Đang điều trị, ổn định", true, history),
            allergic ? new MedicalFact(MedicalFactStates.Present, "Nổi mẩn khi dùng Penicillin", true, ["Penicillin"], "Moderate") : new MedicalFact(MedicalFactStates.None, null, true),
            history.Length == 0 ? new MedicalFact(MedicalFactStates.None, null, true) : new MedicalFact(MedicalFactStates.Present, "Thuốc theo đơn của bác sĩ chuyên khoa", true),
            findings, null, c.Notes, Advice: c.Advice,
            Disposition: c.Plan.Length > 0 ? ExaminationDispositions.ProceedToTreatment : c.Referral != null ? ExaminationDispositions.Referral
                : c.ReturnNeed != null ? ExaminationDispositions.FollowUp : ExaminationDispositions.ConsultationOnly,
            ReturnNeed: c.ReturnNeed, ReferralDestination: c.Referral, UnscopedDiagnoses: [], DiagnosisReferences: references);
    }

    private static readonly Dictionary<string, string> historyNames = new()
    {
        ["TS04"] = "Huyết áp cao", ["TS05"] = "Huyết áp thấp", ["TS06"] = "Tiểu đường", ["TS07"] = "Bệnh tim", ["TS08"] = "Bệnh gan", ["TS09"] = "Bệnh phổi"
    };

    private void Complete(Case c, Appointment appointment, Visit visit, StaffMember dentist, Slot slot)
    {
        visit.Status = VisitStatuses.Completed; visit.Version++;
        appointment.Status = AppointmentStatuses.Completed; appointment.Version++;
        AddVisitAudit(visit, dentist, "CompleteVisit", slot.EndAt, new { visit.Status, visit.Version, completedAt = (DateTimeOffset?)slot.EndAt });
    }

    // ---- Treatment ----

    private Story OpenDossier(Case c, StaffMember dentist, PatientProfile patient, Visit visit, Slot slot, (Session Session, DateOnly Date)[] planned)
    {
        var at = slot.StartAt.AddMinutes(23);
        var branch = branches[dentist.Branch];
        var dossier = new TreatmentDossier
        {
            SourceExaminationVisitId = visit.Id, Code = Code("HS", at), PatientId = patient.Id, BranchId = branch.Branch.Id, DentistId = dentist.EmployeeId,
            StartedOn = slot.Date, Diagnosis = string.Join("; ", c.Findings.Select(x => x.Diagnosis).Distinct()), CreatedAt = at, UpdatedAt = at
        };
        var story = new Story { Case = c, Dossier = dossier, Patient = patient, Dentist = dentist };
        var lines = c.Films.Select(x => new PlanLine(x.Service, x.Region)).Concat(c.Plan).ToArray();
        foreach (var (line, index) in lines.Select((x, i) => (x, i)))
        {
            var service = branch.Services[line.Service];
            dossier.Items.Add(new TreatmentItem
            {
                DossierId = dossier.Id, PlannedOrder = index + 1, ServiceId = service.Id, ServiceName = service.Name, Region = line.Region, Unit = service.Unit,
                Quantity = line.Quantity, EstimatedMinutes = service.PublicDurationMinutes,
                EstimatedStart = planned.Where(x => x.Session.Work.Any(w => !w.Extra && w.Service == line.Service)).Select(x => (DateOnly?)x.Date).FirstOrDefault(),
                ResponsibleDentistId = dentist.EmployeeId, AssistantId = AssistantOf(dentist.Branch).EmployeeId, AgreedUnitPriceVnd = service.ReferenceUnitPriceVnd ?? 0,
                DiscountType = line.DiscountPercent > 0 ? "Percent" : null, DiscountValue = line.DiscountPercent > 0 ? line.DiscountPercent : null, DiscountReason = line.DiscountReason
            });
        }
        story.PlannedVnd = dossier.Items.Sum(x => PaymentRules.PlannedItemVnd(x.Quantity, x.AgreedUnitPriceVnd, x.DiscountType, x.DiscountValue));
        db.Add(dossier);
        AddEvent(story, "ExaminationSourceCaptured", at, new
        {
            sourceVisitId = visit.Id, sourceVisitVersion = visit.Version, content = ExaminationService.WithDerivedDiagnoses(Content(c, patient))
        });
        AddEvent(story, "DossierCreated", at, new { dossier.Code, dossier.Diagnosis });
        AddEvent(story, "PlanCommitted", at.AddMinutes(3), new { planVersion = 1, items = dossier.Items.Select(TreatmentDossierService.ItemDto).ToArray() }, raise: true);
        return story;
    }

    private void AddEvent(Story story, string kind, DateTimeOffset at, object payload, bool raise = false)
    {
        if (raise) story.Dossier.Version++;
        story.Dossier.UpdatedAt = at;
        db.Add(new TreatmentEvent
        {
            DossierId = story.Dossier.Id, Kind = kind, ActorId = story.Dentist.AccountId, OccurredAt = at, DossierVersion = story.Dossier.Version, PayloadJson = Json(payload)
        });
    }

    // A follow-up appointment of the dossier; false unless it is over.
    private bool FollowUp(Story story, Session session, Slot slot, DateTimeOffset bookedAt)
    {
        var next = session.Work.Length == 0 ? story.Dossier.Items.First(x => !x.DisplayCompleted).ServiceName : session.Work[0].Service;
        var service = branches[story.Dentist.Branch].Services[next];
        var appointment = Book(story.Dentist, slot, story.Patient.FullName, story.Patient, service, $"Điều trị theo kế hoạch: {next}",
            AppointmentKinds.FollowUp, random.Next(4) == 0 ? AppointmentSources.Phone : AppointmentSources.InPerson, bookedAt, story.Dossier.Id);
        if (session.Missed != null)
        {
            Miss(appointment, session.Missed, done: true);
            return true;
        }
        var visit = Arrive(appointment, slot, story.Patient, story, slot.StartAt.AddMinutes(2));
        if (StageOf(slot) != Stage.Done) return false;
        Treat(story, session, slot, slot.StartAt.AddMinutes(5));
        var before = JsonSerializer.Serialize(new { VisitStatus = visit!.Status, VisitVersion = visit.Version, AppointmentStatus = appointment.Status, AppointmentVersion = appointment.Version });
        visit.Status = VisitStatuses.Completed; visit.Version++;
        appointment.Status = AppointmentStatuses.Completed; appointment.Version++;
        AddTreatmentVisitAudit(story, appointment, visit, "CompleteTreatmentVisit", before, slot.EndAt, "Đã ghi nhận hạng mục điều trị thực hiện");
        return true;
    }

    private void Treat(Story story, Session session, Slot slot, DateTimeOffset from)
    {
        var assistant = AssistantOf(story.Dentist.Branch);
        var moneyAt = slot.EndAt.AddMinutes(-2);
        var span = (moneyAt - from) / (session.Work.Length + 1);
        for (var index = 0; index < session.Work.Length; index++)
        {
            var work = session.Work[index];
            var at = from + span * (index + 1);
            var service = branches[story.Dentist.Branch].Services[work.Service];
            var item = work.Extra ? null : story.Dossier.Items.FirstOrDefault(x => x.ServiceName == work.Service && !x.DisplayCompleted)
                ?? throw new InvalidOperationException($"{story.Case.Patient}: '{work.Service}' is not in the plan.");
            var price = item?.AgreedUnitPriceVnd ?? service.ReferenceUnitPriceVnd ?? 0;
            var quantity = item?.Quantity ?? 1;
            var gross = TreatmentPlanRules.Gross(quantity, price);
            var activity = new ClinicalActivity
            {
                DossierId = story.Dossier.Id, ItemId = item?.Id, PlanVersion = item == null ? null : 1, IsPlanTransfer = item != null, ServiceId = service.Id,
                ServiceNameSnapshot = service.Name, Region = item?.Region, Unit = service.Unit, Quantity = quantity, PerformedAt = at, PerformerId = story.Dentist.EmployeeId,
                AssistantId = assistant.EmployeeId, Outcome = work.Note, PriceSnapshotVnd = price,
                DiscountSnapshotVnd = item?.DiscountValue is { } percent ? TreatmentPlanRules.Discount(gross, "Percent", percent) : 0,
                FeeStatus = price == 0 ? ClinicalFeeStatuses.NotRequested : ClinicalFeeStatuses.Posted, Version = 2, CreatedAt = at,
                LabWorkSnapshot = work.Lab == null ? null : labWorkTypes[work.Lab.Type].Name
            };
            db.Add(activity);
            var cost = PaymentRules.ActivityPriceVnd(activity.Quantity, activity.PriceSnapshotVnd, activity.DiscountSnapshotVnd);
            if (cost > 0) story.Charges.Add(new Charge { Id = activity.Id, IsLab = false, PriceVnd = cost });
            if (item != null) item.DisplayCompleted = true;
            if (item != null) AddEvent(story, "SheetItemPerformed", at, new { itemId = item.Id, activity.Id }, raise: true);
            else AddEvent(story, "DossierActualRecorded", at, new { activityId = activity.Id, itemId = (Guid?)null }, raise: true);
            UseMaterials(activity, assistant, firstOfVisit: index == 0);
            if (work.Lab != null) OrderLab(story, work.Lab, activity, slot);
            if (work.Deliver) DeliverLabs(story, at);
        }
        foreach (var money in session.Money ?? []) Receive(story, money, moneyAt);
        if (session.Rx != null) Prescribe(session.Rx, story.Patient, story.Dentist, slot.EndAt.AddMinutes(-3));
    }

    private void Prescribe(RxSet set, PatientProfile patient, StaffMember dentist, DateTimeOffset at)
    {
        var rx = new PatientPrescription
        {
            PatientId = patient.Id, BranchId = branches[dentist.Branch].Branch.Id, PrescriberEmployeeId = dentist.EmployeeId, PrescribedOn = ClinicTime.DateOf(at),
            Diagnosis = set.Diagnosis, Advice = set.Advice, CreatedAt = at
        };
        rx.Items = set.Items.Select((item, index) =>
        {
            var medicine = medicines[item.Code];
            return new PatientPrescriptionItem
            {
                PrescriptionId = rx.Id, MedicineId = medicine.Id, MedicineCode = medicine.Code, MedicineName = medicine.Name, Strength = medicine.Spec.Strength,
                DosageForm = medicine.Spec.DosageForm, Unit = medicine.BaseUnit, Quantity = item.Quantity, Instructions = item.Instructions, Position = index
            };
        }).ToList();
        db.Add(rx);
        db.Add(new PrescriptionAudit
        {
            ActorId = dentist.AccountId, BranchId = rx.BranchId, Action = "PatientPrescriptionCreate", Reason = "Kê đơn tại hồ sơ bệnh nhân", At = at,
            AfterJson = Json(new { rx.Id, rx.PatientId, rx.BranchId, rx.PrescriberEmployeeId, rx.PrescribedOn, rx.Diagnosis, rx.OtherDiagnosis, rx.Advice, rx.Items })
        });
    }

    // ---- Lab ----

    private void OrderLab(Story story, Lab lab, ClinicalActivity activity, Slot slot)
    {
        var type = labWorkTypes[lab.Type];
        string[] teeth = lab.Teeth.Length == 0 ? [] : lab.Teeth.Split(", ");
        var quantity = lab.Jaws > 0 ? lab.Jaws : teeth.Length;
        var bridge = type.Code is "LW-04" or "LW-10";
        var fixedWork = lab.Jaws == 0;
        var order = new LabOrder
        {
            ActivityId = activity.Id, DentistId = story.Dentist.EmployeeId, LabProviderId = providerIds[type.Code is "LW-02" or "LW-06" or "LW-08" or "LW-10" or "LW-15" ? "LAB-02" : "LAB-01"],
            LabWorkTypeId = type.Id, WorkName = type.Name, OrderedOn = slot.Date, DueOn = slot.Date.AddDays(lab.Days), Quantity = quantity,
            TotalFeeVnd = checked(quantity * (long)(type.ReferencePrice ?? 0)), Note = activity.Outcome,
            Spec = new LabOrderSpec
            {
                Teeth = teeth, IsChild = teeth.Any(x => x[0] >= '5'), Warranty = type.Warranty, MarginOuter = fixedWork ? "Vai" : null, MarginInner = fixedWork ? "Vát" : null,
                MarginSide = fixedWork ? "Vát" : null, BridgeShapes = bridge ? ["ovoid"] : [],
                Shade = lab.Shade == null ? [] : fixedWork ? new() { ["1"] = lab.Shade, ["2"] = lab.Shade } : new() { ["1"] = lab.Shade }
            }
        };
        db.Add(order);
        labOrders.Add(order);
        story.OpenLabs.Add(order);
        if (order.TotalFeeVnd > 0) story.Charges.Add(new Charge { Id = order.Id, IsLab = true, PriceVnd = order.TotalFeeVnd });

        var clerk = AssistantOf(story.Dentist.Branch).AccountId;
        bool Move(string to, DateOnly date, int minute, string? note)
        {
            var at = At(date, minute);
            if (at > now) return false;
            order.MoveTo(to, date, at, clerk, note);
            return true;
        }
        // Sent after the visit (the courier leaves at 20:00 at the latest), back on the due date.
        if (!Move(LabOrderStatus.Sent, slot.Date, Math.Min(slot.End + 60, CloseMinute), "Giao dấu cho nhân viên labo") || lab.Late) return;
        var received = slot.Date.AddDays(lab.Days);
        if (!Move(LabOrderStatus.Received, received, 10 * 60, "Nhận hàng, kiểm tra đủ số lượng") || lab.Rework == null) return;
        if (Move(LabOrderStatus.Rework, received, 16 * 60, lab.Rework) && Move(LabOrderStatus.Sent, received.AddDays(1), 9 * 60, "Gửi lại labo chỉnh sửa"))
            Move(LabOrderStatus.Received, received.AddDays(1 + lab.Days), 10 * 60, "Nhận hàng đã chỉnh sửa");
    }

    private void DeliverLabs(Story story, DateTimeOffset at)
    {
        foreach (var order in story.OpenLabs)
        {
            if (!LabOrderStatus.CanMove(order.Status, LabOrderStatus.Delivered))
                throw new InvalidOperationException($"{story.Case.Patient}: lab work is delivered before it came back ({order.Status}).");
            order.MoveTo(LabOrderStatus.Delivered, ClinicTime.DateOf(at), at, story.Dentist.AccountId, "Đã giao cho bệnh nhân");
            // The clinic settles with the lab at the end of the month; the latest deliveries are still owed.
            order.PaidVnd = order.DeliveredOn < today.AddDays(-30) ? order.TotalFeeVnd : order.DeliveredOn < today.AddDays(-15) ? order.TotalFeeVnd / 2 : 0;
        }
        story.OpenLabs.Clear();
    }

    // ---- Money ----

    private void Receive(Story story, Money money, DateTimeOffset at)
    {
        if (money.Kind == "Deposit")
        {
            var estimate = PaymentRules.EstimatedTotalVnd(story.Charges.Sum(x => x.PriceVnd), story.PlannedVnd);
            var cap = PaymentRules.MaxAdvanceVnd(estimate, story.Charges.Sum(x => x.PaidVnd), story.DepositLeftVnd);
            if (!PaymentRules.AdvanceWithinCap(money.AmountVnd, estimate, cap)) throw new InvalidOperationException($"{story.Case.Patient}: the deposit is above the estimate.");
            var labs = story.Charges.Where(x => x.IsLab).Select(x => new LabDue(x.Id, x.DueVnd, x.PaidVnd, PaymentRules.LabMinimumVnd(x.PriceVnd)));
            var lines = PaymentRules.AdvanceToLabs(labs, money.AmountVnd);
            AddPayment(story, PaymentKinds.AdvanceReceived, money.Method, money.AmountVnd, at, lines, "Đặt cọc điều trị");
            story.DepositLeftVnd += money.AmountVnd - lines.Sum(x => x.AmountVnd);
            return;
        }
        // The deposit is used up before new money is taken.
        var due = story.Charges.Sum(x => x.DueVnd);
        var wanted = money.Kind == "Full" ? due : Math.Min(due, money.AmountVnd + story.DepositLeftVnd);
        var applied = Math.Min(story.DepositLeftVnd, wanted);
        if (applied > 0)
        {
            AddPayment(story, PaymentKinds.AdvanceApplied, null, applied, at.AddMinutes(-1), Spread(story, applied), "Cấn trừ tiền cọc");
            story.DepositLeftVnd -= applied;
        }
        if (wanted > applied) AddPayment(story, PaymentKinds.TreatmentPayment, money.Method, wanted - applied, at, Spread(story, wanted - applied), null);
    }

    // Lab orders up to their 30% first, then services from the oldest, then the rest of the lab fees.
    private static PaymentLine[] Spread(Story story, long amount)
    {
        var planned = new Dictionary<Guid, long>();
        void Put(Charge charge, long limit)
        {
            var part = Math.Min(amount, Math.Max(0, limit - charge.PaidVnd - planned.GetValueOrDefault(charge.Id)));
            if (part <= 0) return;
            planned[charge.Id] = planned.GetValueOrDefault(charge.Id) + part;
            amount -= part;
        }
        foreach (var lab in story.Charges.Where(x => x.IsLab)) Put(lab, PaymentRules.LabMinimumVnd(lab.PriceVnd));
        foreach (var service in story.Charges.Where(x => !x.IsLab)) Put(service, service.PriceVnd);
        foreach (var lab in story.Charges.Where(x => x.IsLab)) Put(lab, lab.PriceVnd);
        return planned.Select(x => new PaymentLine(x.Key, x.Value)).ToArray();
    }

    private Payment AddPayment(Story story, string kind, string? method, long amount, DateTimeOffset at, PaymentLine[] lines, string? note)
    {
        var payment = new Payment
        {
            DossierId = story.Dossier.Id, PatientId = story.Patient.Id, BranchId = story.Dossier.BranchId, Kind = kind, Method = method, AmountVnd = amount,
            PaidOn = ClinicTime.DateOf(at), RecordedAt = at, ActorId = AssistantOf(story.Dentist.Branch).AccountId, Note = note
        };
        foreach (var line in lines)
        {
            var charge = story.Charges.Single(x => x.Id == line.TargetId);
            charge.PaidVnd += line.AmountVnd;
            payment.Allocations.Add(new PaymentAllocation
            {
                PaymentId = payment.Id, ActivityId = charge.IsLab ? null : charge.Id, LabOrderId = charge.IsLab ? charge.Id : null, AmountVnd = line.AmountVnd
            });
        }
        db.Add(payment);
        payments.Add(payment);
        return payment;
    }

    private void Forfeit(Story story)
    {
        var at = At(today.AddDays(story.Case.DeleteDay), 16 * 60);
        var version = story.Dossier.Version;
        var payment = AddPayment(story, PaymentKinds.AdvanceForfeited, null, story.DepositLeftVnd, at, [], story.Case.DeleteReason);
        payment.ExpectedVersion = version;
        payment.ActorId = story.Dentist.AccountId;
        story.DepositLeftVnd = 0;
        story.Dossier.State = TreatmentDossierStates.Deleted;
        AddEvent(story, "DossierNoShowDeleted", at, new { kind = PaymentKinds.AdvanceForfeited, payment.AmountVnd, expectedVersion = version, reason = story.Case.DeleteReason }, raise: true);
    }

    // ---- Stock ----

    // Used per unit of the service.
    private static readonly Dictionary<string, (string Material, decimal Quantity)[]> Usage = new(StringComparer.Ordinal)
    {
        ["Trám răng composite"] = [("Composite đặc", 0.5m), ("Axit etching", 0.3m), ("Keo dán composite", 0.2m), ("Giấy cắn", 2), ("Bông cuộn nha khoa", 4)],
        ["Trám composite thẩm mỹ răng trước"] = [("Composite thẩm mỹ", 0.6m), ("Axit etching", 0.3m), ("Keo dán composite", 0.2m), ("Giấy cắn", 2)],
        ["Đóng khe thưa bằng composite"] = [("Composite thẩm mỹ", 1.2m), ("Axit etching", 0.5m), ("Keo dán composite", 0.3m)],
        ["Hàn cổ răng"] = [("Composite thẩm mỹ", 0.3m), ("Axit etching", 0.2m), ("Keo dán composite", 0.1m), ("Bông cuộn nha khoa", 3)],
        ["Trám răng sữa"] = [("Glass ionomer (GIC) viên nang", 1), ("Bông cuộn nha khoa", 3)],
        ["Trám bít hố rãnh"] = [("Axit etching", 0.2m), ("Bông cuộn nha khoa", 2)],
        ["Trám tạm"] = [("Glass ionomer (GIC) viên nang", 1)],
        ["Bôi fluor"] = [("Vecni fluor", 1), ("Bông cuộn nha khoa", 4)],
        ["Điều trị ê buốt răng"] = [("Chất chống ê buốt ngà", 1)],
        ["Che tủy răng (MTA/Biodentin)"] = [("Biodentine che tủy (viên nang)", 1), ("Đê cao su cách ly", 1)],
        ["Mở tủy giảm đau"] = [("Thuốc tê Lidocaine 2% (ống 1,8 mL)", 1), ("Kim tê nha khoa", 1), ("Đê cao su cách ly", 1), ("Dung dịch NaOCl 3%", 10)],
        ["Điều trị tủy răng hàm lớn"] = [("Trâm máy NiTi", 1), ("Trâm nội nha tay K-file", 2), ("Gutta-percha", 8), ("Côn giấy", 12), ("Dung dịch NaOCl 3%", 30), ("Đê cao su cách ly", 1), ("Kim bơm rửa ống tủy", 2)],
        ["Điều trị tủy răng hàm nhỏ"] = [("Trâm máy NiTi", 1), ("Trâm nội nha tay K-file", 1), ("Gutta-percha", 4), ("Côn giấy", 8), ("Dung dịch NaOCl 3%", 20), ("Đê cao su cách ly", 1), ("Kim bơm rửa ống tủy", 1)],
        ["Điều trị tủy răng 1 chân"] = [("Trâm nội nha tay K-file", 1), ("Gutta-percha", 2), ("Côn giấy", 4), ("Calcium hydroxide đặt ống tủy", 0.5m), ("Dung dịch NaOCl 3%", 15), ("Đê cao su cách ly", 1)],
        ["Lấy tủy răng sữa và trám"] = [("Thuốc tê Lidocaine 2% (ống 1,8 mL)", 1), ("Kim tê nha khoa", 1), ("Glass ionomer (GIC) viên nang", 1)],
        ["Chốt sợi, cùi giả"] = [("Chốt sợi", 1), ("Composite đặc", 0.8m), ("Keo dán composite", 0.2m)],
        ["Tái tạo cùi răng bằng composite"] = [("Composite đặc", 0.8m), ("Axit etching", 0.3m), ("Keo dán composite", 0.2m)],
        ["Lấy dấu, thử khung phục hình"] = [("Alginate lấy dấu", 30), ("Khay lấy dấu", 1), ("Sáp cắn", 1), ("Chỉ co nướu", 5)],
        ["Nhổ răng nhiều chân, nhổ chân răng còn sót"] = [("Thuốc tê Lidocaine 2% (ống 1,8 mL)", 2), ("Kim tê nha khoa", 1), ("Chỉ khâu không tiêu", 1), ("Xốp cầm máu", 1)],
        ["Nhổ răng khôn hàm dưới độ 1-2"] = [("Thuốc tê Lidocaine 2% (ống 1,8 mL)", 3), ("Kim tê nha khoa", 1), ("Lưỡi dao mổ", 1), ("Chỉ khâu không tiêu", 1), ("Xốp cầm máu", 1)],
        ["Nhổ răng khôn hàm trên độ 1-2"] = [("Thuốc tê Lidocaine 2% (ống 1,8 mL)", 2), ("Kim tê nha khoa", 1), ("Chỉ khâu không tiêu", 1), ("Xốp cầm máu", 1)],
        ["Nhổ răng sữa"] = [("Gel tê bề mặt", 0.5m), ("Thuốc tê Lidocaine 2% (ống 1,8 mL)", 1), ("Kim tê nha khoa", 1)],
        ["Rạch dẫn lưu áp xe lợi"] = [("Thuốc tê Lidocaine 2% (ống 1,8 mL)", 1), ("Kim tê nha khoa", 1), ("Lưỡi dao mổ", 1)],
        ["Nạo túi nha chu (túi không quá 5 mm)"] = [("Thuốc tê Lidocaine 2% (ống 1,8 mL)", 1), ("Kim tê nha khoa", 1)],
        ["Cắm trụ Implant (ca đơn giản)"] = [("Trụ Implant", 1), ("Trụ lành thương", 1), ("Thuốc tê Lidocaine 2% (ống 1,8 mL)", 3), ("Kim tê nha khoa", 1), ("Lưỡi dao mổ", 1), ("Chỉ khâu không tiêu", 2)],
        ["Ghép xương nhân tạo ổ răng đơn giản"] = [("Bột xương nhân tạo", 0.5m), ("Màng collagen tự tiêu", 1)],
        ["Abutment Implant"] = [("Abutment Implant", 1)],
        ["Gắn phục hình, giao hàm"] = [("Giấy cắn", 4), ("Bông cuộn nha khoa", 4)],
        ["Tẩy trắng răng tại ghế"] = [("Gel tẩy trắng tại ghế", 1), ("Gel bảo vệ nướu khi tẩy trắng", 1), ("Bông cuộn nha khoa", 8)],
        ["Tẩy trắng răng tại nhà"] = [("Gel tẩy trắng tại nhà", 4)],
        ["Đính đá lên răng"] = [("Đá đính răng", 1), ("Axit etching", 0.1m), ("Keo dán composite", 0.1m)],
        ["Niềng răng mắc cài kim loại (ca đơn giản)"] = [("Mắc cài kim loại", 1), ("Dây cung NiTi", 2), ("Thun buộc chỉnh nha", 28), ("Axit etching", 2), ("Keo dán composite", 1)],
        ["Niềng răng mắc cài sứ, tự buộc (ca đơn giản)"] = [("Mắc cài sứ tự buộc", 1), ("Dây cung NiTi", 2), ("Axit etching", 2), ("Keo dán composite", 1)],
        ["Cắm Minivis chỉnh nha"] = [("Minivis chỉnh nha", 1), ("Thuốc tê Lidocaine 2% (ống 1,8 mL)", 0.5m)],
        ["Tái khám siết niềng răng"] = [("Dây cung NiTi", 1), ("Thun buộc chỉnh nha", 28)],
    };
    // Disposables of every visit, booked on its first service.
    private static readonly (string Material, decimal Quantity)[] PerVisit =
        [("Găng tay y tế", 4), ("Khẩu trang y tế", 2), ("Ống hút nước bọt", 1), ("Khăn trải bệnh nhân", 1), ("Túi hấp tiệt trùng", 1)];

    private void UseMaterials(ClinicalActivity activity, StaffMember assistant, bool firstOfVisit)
    {
        var used = Usage.GetValueOrDefault(activity.ServiceNameSnapshot!, []).Select(x => (x.Material, Quantity: x.Quantity * activity.Quantity));
        foreach (var (material, quantity) in firstOfVisit ? used.Concat(PerVisit) : used)
            db.Add(new MaterialUsage
            {
                ActivityId = activity.Id, MaterialId = materialIds[material], Quantity = quantity, UsedAt = activity.PerformedAt, RecordedBy = assistant.AccountId
            });
    }

    // ---- Customer care ----

    private void AddCareTasks(Story story, Slot last)
    {
        var extracted = story.Dossier.Items.Any(x => x.ServiceName.StartsWith("Nhổ răng", StringComparison.Ordinal));
        var major = story.Dossier.Items.Any(x => x.ServiceName.Contains("Implant", StringComparison.Ordinal) || x.ServiceName.StartsWith("Điều trị tủy", StringComparison.Ordinal)
            || x.ServiceName.StartsWith("Hàm tháo lắp", StringComparison.Ordinal));
        if (story.Dossier.State != TreatmentDossierStates.Completed) return;
        if (extracted) AddCareTask(story.Patient.Id, story.Dossier.BranchId, "CS-SAUNHO", "Hỏi thăm sau nhổ răng: chảy máu, sưng đau, dùng thuốc đúng đơn.",
            story.Dossier.StartedOn.AddDays(1), "Bệnh nhân ổn, hết chảy máu, dùng thuốc đúng đơn.");
        else if (major) AddCareTask(story.Patient.Id, story.Dossier.BranchId, "CS-SAUDT", "Hỏi thăm sau điều trị: ăn nhai, khớp cắn, mức độ hài lòng.",
            last.Date.AddDays(5), "Bệnh nhân ăn nhai tốt, hài lòng.");
        else if (story.Dossier.Items.Any(x => x.ServiceName == Scale))
            AddCareTask(story.Patient.Id, story.Dossier.BranchId, "CS-DINHKY", "Nhắc lịch khám và cạo vôi răng định kỳ 6 tháng.", story.Dossier.StartedOn.AddDays(140), "Bệnh nhân sẽ tự đặt lịch khi sắp xếp được.");
    }

    // Tasks due before the last two days are done; later ones are the work list of today.
    private void AddCareTask(int patientId, int branchId, string type, string content, DateOnly due, string result)
    {
        if (due > today.AddDays(21)) return;
        var owner = AssistantOf(branches.Single(x => x.Value.Branch.Id == branchId).Key);
        var task = new CareTask { PatientId = patientId, BranchId = branchId, Type = type, Content = content, DueAt = At(due, 10 * 60), OwnerAccountId = owner.AccountId };
        if (due < today.AddDays(-2)) Contacted(task, "Reached", result, At(due, 10 * 60 + random.Next(240)), owner.AccountId, done: true);
        db.Add(task);
    }

    private static void Contacted(CareTask task, string result, string? next, DateTimeOffset at, int actorId, bool done)
    {
        task.ContactAttempts.Add(new CareContactAttempt { TaskId = task.Id, Channel = "Phone", Result = result, NextAction = next, ActorId = actorId, OccurredAt = at });
        task.Status = done ? CareTaskStatuses.Done : CareTaskStatuses.InProgress;
        task.Version++;
    }

    private void Miss(Appointment appointment, string note, bool done)
    {
        var branch = branches.Single(x => x.Value.Branch.Id == appointment.BranchId).Key;
        var clerk = AssistantOf(branch);
        appointment.Status = AppointmentStatuses.NoShow; appointment.Version++;
        AddChange(appointment, AppointmentChangeActions.NoShow, clerk.AccountId, "Quá giờ hẹn, bệnh nhân không đến", Earlier(appointment.EndAt.AddMinutes(15), now));
        var due = At(ClinicTime.DateOf(appointment.StartAt).AddDays(1), 9 * 60);
        var task = new CareTask
        {
            PatientId = appointment.PatientId, BranchId = appointment.BranchId, AppointmentId = appointment.Id, Type = CareTaskTypes.MissedAppointment,
            Content = "Liên hệ hỗ trợ sau khi bệnh nhân vắng mặt theo lịch hẹn.", DueAt = due, OwnerAccountId = clerk.AccountId
        };
        Contacted(task, "NoAnswer", "Gọi lại vào buổi chiều", Earlier(due.AddMinutes(30), now), clerk.AccountId, done: false);
        if (done) Contacted(task, "Other", note, Earlier(due.AddHours(6), now), clerk.AccountId, done: true);
        db.Add(task);
    }

    // ---- Bookings outside the stories ----

    // People who have booked but were never registered as patients; their phone numbers are made up.
    private static readonly string[] Prospects =
    [
        "Đặng Thảo My", "Lê Công Vinh", "Nguyễn Hải Đăng", "Trần Ngọc Bích", "Phạm Đức Long", "Hồ Anh Thư", "Võ Minh Nhật", "Bùi Thị Hà", "Đỗ Quang Huy", "Phan Thị Thủy",
        "Huỳnh Tấn Phát", "Ngô Mỹ Lệ", "Dương Văn Tài", "Lý Thu Trang", "Trương Gia Bảo", "Mai Xuân Phúc", "Đinh Thị Loan", "Cao Minh Đức", "Tạ Bích Phương", "Vũ Hoàng Sơn",
        "Lưu Khánh Ly", "Đoàn Nhật Nam", "Hà Phương Anh", "Trịnh Công Danh", "Kiều Thanh Vân", "Nguyễn Đình Trọng", "Trần Yến Nhi", "Lâm Quốc Khánh"
    ];
    private static readonly (string Service, string Reason)[] CommonRequests =
    [
        ("Khám", "Khám tổng quát răng miệng"), (Scale, "Cạo vôi răng định kỳ"), ("Khám", "Đau răng hàm khi nhai"), ("Khám", "Tư vấn niềng răng"),
        ("Tẩy trắng răng tại ghế", "Muốn tẩy trắng răng"), ("Khám", "Tư vấn trồng răng Implant"), ("Trám bít hố rãnh", "Trám phòng ngừa cho bé"), ("Khám", "Răng khôn đau")
    ];

    private void SeedOtherBookings()
    {
        var prospects = new Queue<(string Name, string Phone)>(Prospects.Select((name, index) => (name, $"09000010{index + 1:00}")));
        Appointment Prospect(string userName, int day, int request, DateTimeOffset createdAt, out Slot slot)
        {
            var dentist = staff[userName];
            var (service, reason) = CommonRequests[request % CommonRequests.Length];
            var (name, phone) = prospects.Dequeue();
            slot = Reserve(dentist, name, day, branches[dentist.Branch].Services[service].PublicDurationMinutes, null, null);
            string[] channels = [AppointmentSources.Phone, AppointmentSources.Zalo, AppointmentSources.Facebook];
            return Book(dentist, slot, name, null, branches[dentist.Branch].Services[service], reason, AppointmentKinds.Standard, channels[request % 3], createdAt, null, phone);
        }

        // The past: missed and cancelled bookings.
        foreach (var (userName, day, note) in new[]
        {
            ("dentist.demo", -61, "Khách bận việc đột xuất, hẹn gọi lại khi sắp xếp được."), ("dentist.b.demo", -37, "Khách đã khám ở nơi khác."),
            ("dentist.demo", -17, "Khách quên lịch, sẽ tự đặt lại qua Zalo."), ("dentist.demo", -1, "")
        })
            Miss(Prospect(userName, day, -day, At(today.AddDays(day - 3), 10 * 60), out _), note, done: note.Length > 0);
        foreach (var (userName, day, reason) in new[]
        {
            ("dentist.demo", -74, "Bệnh nhân bận công tác"), ("owner.demo", -52, "Bệnh nhân đổi ý, chưa sắp xếp được chi phí"),
            ("dentist.b.demo", -31, "Bệnh nhân bị ốm"), ("dentist2.demo", -12, "Bác sĩ bận đột xuất, bệnh nhân hẹn lại sau")
        })
        {
            var appointment = Prospect(userName, day, -day, At(today.AddDays(day - 4), 14 * 60), out var slot);
            appointment.Status = AppointmentStatuses.Cancelled; appointment.Version++;
            AddChange(appointment, AppointmentChangeActions.Cancel, appointment.BookerAccountId!.Value, reason, slot.StartAt.AddHours(-20));
            // A cancelled booking frees its time.
            busy[(userName, slot.Date)].RemoveAll(x => x.Start == slot.Start);
        }

        SeedAppBookings();

        // The next two weeks: patients due for a check-up without a coming appointment, and new people.
        var returning = new Queue<string>(PatientRows.Select(x => x.Name).Where(name => attending.All(x => x.Patient != name || x.Date < today))
            .Where(name => name is not ("Nguyễn Minh Khang" or "Nghiêm Xuân Sơn" or "Vương Thị Thanh")).OrderBy(_ => random.Next()));
        var request = 0;
        string[] dentists = ["dentist.demo", "dentist.b.demo", "owner.demo", "dentist2.demo", "dentist.demo", "dual.demo", "dentist.b2.demo"];
        for (var day = 1; day <= 14; day++)
            for (var turn = 0; turn < (day <= 5 ? 4 : 2); turn++)
            {
                var userName = dentists[request % dentists.Length];
                var createdAt = now.AddDays(-random.Next(1, 6)).AddMinutes(-random.Next(400));
                if (request++ % 2 == 0 && returning.TryDequeue(out var name))
                {
                    // A patient keeps to the branch they know.
                    var branch = db.Visits.Local.First(x => x.PatientId == patients[name].Id).BranchId;
                    if (branches[staff[userName].Branch].Branch.Id != branch) userName = branches[MainBranchCode].Branch.Id == branch ? "dentist.demo" : "dentist.b.demo";
                    var services = branches[staff[userName].Branch].Services;
                    var slot = Reserve(staff[userName], name, day, 40, null, null);
                    Book(staff[userName], slot, name, patients[name], services[Scale], "Khám và cạo vôi răng định kỳ", AppointmentKinds.Standard,
                        request % 3 == 0 ? AppointmentSources.Zalo : AppointmentSources.Phone, createdAt, null);
                }
                else if (prospects.Count > 0)
                {
                    var appointment = Prospect(userName, day, request, createdAt, out var slot);
                    if (request % 6 != 0) continue;
                    // Was booked a day later at first.
                    appointment.Version++;
                    AddChange(appointment, AppointmentChangeActions.Reschedule, appointment.BookerAccountId!.Value, "Bệnh nhân xin đổi giờ", createdAt.AddHours(5),
                        slot with { Date = slot.Date.AddDays(1) });
                }
            }
    }

    // Bookings made in the patient app. The outbox events make the worker write the confirmations and reminders.
    private void SeedAppBookings()
    {
        var dentist = staff["dentist.demo"];
        var services = branches[MainBranchCode].Services;
        var bookedAt = now.AddHours(-30);
        Appointment App(string account, string name, PatientProfile? patient, int day, string service, string reason, string phone, string? bookerName = null)
        {
            var slot = Reserve(dentist, name, day, services[service].PublicDurationMinutes, null, null);
            var appointment = Book(dentist, slot, name, patient, services[service], reason, AppointmentKinds.Standard, AppointmentSources.App, bookedAt, null, phone,
                publicAccounts[account], bookerName);
            db.Add(new AppointmentOutboxEvent { AggregateId = appointment.Id, EventType = "appointment.confirmed", PayloadJson = "{}", OccurredAt = bookedAt });
            return appointment;
        }

        var (an, khang, binh) = (patients["Nguyễn Văn An"], patients["Nguyễn Minh Khang"], patients["Trần Thị Bình"]);
        var child = App("patient.demo", khang.FullName, null, 8, "Bôi fluor", "Bôi fluor định kỳ cho bé", an.Phone!, an.FullName);
        child.FamilyMemberId = familyMemberId;
        child.BookingInfo.AttendeeBirthDate = khang.BirthDate;
        App("patient2.demo", binh.FullName, binh, 9, "Khám", "Kiểm tra lại răng hàm trên", binh.Phone!);
        var asked = App("guest.demo", "Đỗ Khánh Vy", null, 1, "Khám", "Đau răng khôn hàm dưới", "0900001099");
        AddSupportRequest(asked, SupportRequestKinds.Change, "Tôi có việc đột xuất, xin dời sang buổi chiều hôm sau.", now.AddHours(-2));

        // An older request that was carried out.
        var oldSlot = Reserve(dentist, "Đỗ Khánh Vy", -20, 30, null, null);
        var old = Book(dentist, oldSlot, "Đỗ Khánh Vy", null, services["Khám"], "Khám tổng quát", AppointmentKinds.Standard, AppointmentSources.App,
            oldSlot.StartAt.AddDays(-3), null, "0900001099", publicAccounts["guest.demo"]);
        old.Status = AppointmentStatuses.Cancelled; old.Version++;
        busy[(dentist.UserName, oldSlot.Date)].RemoveAll(x => x.Start == oldSlot.Start);
        var clerk = staff["assistant.demo"];
        var request = AddSupportRequest(old, SupportRequestKinds.Cancel, "Tôi bị sốt, xin hủy lịch.", oldSlot.StartAt.AddHours(-6));
        var key = Guid.NewGuid();
        var decidedAt = oldSlot.StartAt.AddHours(-5);
        AddChange(old, AppointmentChangeActions.Cancel, clerk.AccountId, "Hủy theo yêu cầu hỗ trợ của khách", decidedAt, requestKey: key);
        request.Status = SupportRequestStatuses.Resolved; request.Version = 2; request.AppointmentActionRequestKey = key;
        (request.RequesterVerifiedAt, request.RequesterVerifiedBy, request.RequesterVerification) = (decidedAt, clerk.AccountId, "Đã gọi lại số điện thoại đặt lịch");
        (request.DecidedAt, request.DecidedBy, request.UpdatedAt) = (decidedAt, clerk.AccountId, decidedAt);
        (request.DecisionReason, request.PublicNote) = ("Đã hủy lịch theo yêu cầu", "Phòng khám đã hủy lịch. Chúc bạn mau khỏe.");
        db.Add(new AppointmentSupportHistory
        {
            RequestId = request.Id, AppointmentId = old.Id, ActorAccountId = clerk.AccountId, ActorKind = "Staff", Action = "Resolved", Notes = request.DecisionReason, OccurredAt = decidedAt
        });
    }

    private AppointmentSupportRequest AddSupportRequest(Appointment appointment, string kind, string reason, DateTimeOffset at)
    {
        string code;
        do code = $"SR-{Guid.NewGuid():N}"[..11].ToUpperInvariant(); while (!usedCodes.Add(code));
        var request = new AppointmentSupportRequest
        {
            Code = code, AppointmentId = appointment.Id, Kind = kind, RequestKey = Guid.NewGuid(), RequesterAccountId = appointment.BookerAccountId,
            RequesterName = appointment.AttendeeName, RequesterPhone = appointment.BookingInfo.Phone(), Reason = reason, ProposedReason = reason, CreatedAt = at, UpdatedAt = at
        };
        appointment.SupportRequests.Add(request);
        db.Add(new AppointmentSupportHistory
        {
            RequestId = request.Id, AppointmentId = appointment.Id, ActorAccountId = appointment.BookerAccountId, ActorKind = "SELF", Action = "RequestSubmitted", Notes = reason, OccurredAt = at
        });
        return request;
    }
}

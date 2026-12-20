import { Alert, Button, Checkbox, Descriptions, Form, Input, InputNumber, Modal, Radio, Select, Space, Spin, Tag, Typography } from 'antd';
import { useEffect, useRef, useState } from 'react';
import { api, ApiError } from '../../services/api';
import { useAuth } from '../authentication/AuthContext';
import BookingSlotPicker from './BookingSlotPicker';
import type { NextVisitCandidate } from './NextVisitBookingDrawer';
import {
  clinicToday, clock, formatClock, formatDate, kindLabels, localMinute, newRequestKey, sourceLabels,
  type AppointmentListItem, type AppointmentOptions, type AppointmentResult, type AvailabilitySlot,
} from './types';
import { useCanPickBranch } from '../authentication/useCanPickBranch';
import { errorMessage } from '../../services/errors';

export type BookingPrefill = { branchId: number; dentistId?: number; date: string; minute?: number;
  kind?: 'Standard' | 'WalkIn' | 'FollowUp'; source?: string; serviceId?: number; durationMinutes?: number };
type Values = {
  kind: 'Standard' | 'WalkIn' | 'FollowUp'; source: string; bookerContact: string; patientId?: number;
  attendeeName?: string; attendeeBirthDate?: string; relation: 'Self' | 'Relative'; serviceId?: number; reason?: string;
  branchId: number; dentistId?: number; date: string; duration: number; exceptionReason?: string;
};
type PatientOption = { id: number; patientCode: string; fullName: string; birthDate: string | null; phone: string | null };
// docs/specs/CHAIR-CAPACITY-ANY-DENTIST-BOOKING.vi.md: 0 = any on-shift dentist with a free chair.
const ANY_DENTIST = 0;
const slotChangedCodes = ['MSG20', 'MSG22', 'MSG23', 'MSG29'];
const candidateKey = (c: NextVisitCandidate) => `${c.dossierId}:${c.itemId}`;

function followUpBounds(c: NextVisitCandidate) {
  const today = clinicToday();
  const min = c.windowFrom && c.windowFrom > today ? c.windowFrom : today;
  const max = c.windowTo ?? undefined;
  const target = c.targetOn ?? c.estimatedStart;
  let anchor = target && target >= min ? target : min;
  if (max && anchor > max) anchor = max;
  return { min, max, anchor };
}

// S11 counter booking (UC-04 / UC-16 & UC-19 follow-up). Slots come from availability for the booking duration;
// the booking itself uses POST /api/appointments with the staff session. Contract: docs/specs/FR-3-Staff-Appointments.md §3.3.
export default function BookingDrawer({ open, prefill, options, replacement, onClose, onBooked }: {
  open: boolean; prefill: BookingPrefill | null; options: AppointmentOptions | null;
  replacement?: AppointmentListItem | null;
  onClose: () => void; onBooked: (result: AppointmentResult) => void;
}) {
  const auth = useAuth();
  const canPickBranch = useCanPickBranch();
  const canSearchPatients = auth.user?.permissions.includes('patients.read') ?? false;
  // Counter booking is for assistants, the owner and access groups; a plain dentist books only follow-ups of their own plan.
  const canBookCounter = !!auth.user?.accessAssigned
    || (auth.user?.effectiveRoles.some(role => role === 'ClinicAssistant' || role === 'ClinicOwner') ?? false);
  const [form] = Form.useForm<Values>();
  const values = Form.useWatch([], form) as Values | undefined;
  const [slots, setSlots] = useState<AvailabilitySlot[] | null>(null);
  const [slotsError, setSlotsError] = useState<string | null>(null);
  const [loadingSlots, setLoadingSlots] = useState(false);
  const [slot, setSlot] = useState<AvailabilitySlot | null>(null);
  const [reviewing, setReviewing] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<ApiError | null>(null);
  const [patients, setPatients] = useState<PatientOption[]>([]);
  const [chosenPatient, setChosenPatient] = useState<PatientOption | null>(null);
  const [candidates, setCandidates] = useState<NextVisitCandidate[] | null>(null);
  const [loadingCandidates, setLoadingCandidates] = useState(false);
  const [candidatesError, setCandidatesError] = useState<string | null>(null);
  const [selectedCandidateId, setSelectedCandidateId] = useState<string | null>(null);
  const [patientConsent, setPatientConsent] = useState(false);
  const requestKey = useRef<string | null>(null);
  const requestPayload = useRef<string | null>(null);
  const slotRevision = useRef(0);
  const candidateRevision = useRef(0);
  // Giờ bấm trên lưới lịch: giữ đến khi người dùng tự chọn khung khác hoặc đổi ngày, để chọn dịch vụ xong vẫn tự chọn đúng giờ.
  const wantedMinute = useRef<number | undefined>(undefined);
  const [pinnedMinute, setPinnedMinute] = useState<number | undefined>(undefined);
  const pinMinute = (minute: number | undefined) => { wantedMinute.current = minute; setPinnedMinute(minute); };

  useEffect(() => {
    if (!open || !prefill) return;
    form.resetFields();
    form.setFieldsValue({ kind: replacement || canBookCounter ? prefill.kind ?? 'Standard' : 'FollowUp', source: prefill.source ?? 'Phone', relation: 'Self',
      branchId: prefill.branchId, dentistId: prefill.dentistId, date: prefill.date, serviceId: prefill.serviceId, duration: prefill.durationMinutes ?? 30,
      exceptionReason: replacement ? `Đặt thay khung giờ của lịch khách không tới ${replacement.code}.` : undefined });
    pinMinute(prefill.minute);
    setSlots(null); setSlot(null); setReviewing(false); setError(null); setSlotsError(null);
    setCandidates(null); setLoadingCandidates(false); setCandidatesError(null); setSelectedCandidateId(null); setPatientConsent(false);
    setChosenPatient(null);
    requestKey.current = null; requestPayload.current = null;
  }, [open, prefill, replacement, canBookCounter]);

  const effectiveKind = values?.kind;
  const isFollowUp = effectiveKind === 'FollowUp' && !replacement;
  const selectedCandidate = isFollowUp ? (candidates?.find(c => candidateKey(c) === selectedCandidateId) ?? null) : null;
  const followUpWindow = selectedCandidate ? followUpBounds(selectedCandidate) : null;
  const branchId = isFollowUp && selectedCandidate ? selectedCandidate.branchId : values?.branchId;
  const branchDentists = options?.dentists.filter(x => x.branchId === branchId) ?? [];
  const branchServices = options?.services.filter(x => x.branchId === branchId) ?? [];
  const effectiveServiceId = isFollowUp ? selectedCandidate?.serviceId : values?.serviceId;
  const effectiveDentistId = isFollowUp ? selectedCandidate?.dentistId : values?.dentistId;
  // A standard/walk-in counter booking lasts as long as its service; replacement and follow-up bookings allow custom duration.
  const effectiveDuration = replacement || isFollowUp ? values?.duration : branchServices.find(s => s.id === values?.serviceId)?.publicDurationMinutes;
  const remainingMinutes = replacement
    ? Math.min(480, Math.max(1, Math.floor((Date.parse(replacement.endAt) - Date.now()) / 60000))) : 480;
  // main (CLINIC-SLOTS-AND-SERVICE-DURATIONS.vi.md §27/§33) thay quy tắc 15–480 bội 15 bằng số phút nguyên 1–480;
  // server dùng chung ScheduleRules.ValidDuration nên client không được lệch về phía chặt hơn.
  const durationValid = !!effectiveDuration && Number.isInteger(effectiveDuration) && effectiveDuration >= 1 && effectiveDuration <= 480;
  const dateInFollowUpWindow = !isFollowUp || !followUpWindow || (!!values?.date && values.date >= followUpWindow.min && (!followUpWindow.max || values.date <= followUpWindow.max));
  const canQuery = isFollowUp
    ? (!!selectedCandidate && !!branchId && effectiveDentistId != null && !!effectiveServiceId && !!values?.date && durationValid && dateInFollowUpWindow)
    : (!!branchId && effectiveDentistId != null && !!effectiveServiceId && !!values?.date && durationValid);
  const needsException = !!slot && Date.parse(slot.start) < Date.now() + 60 * 60_000;

  function applyCandidate(candidate: NextVisitCandidate | null) {
    pinMinute(undefined);
    setSelectedCandidateId(candidate ? candidateKey(candidate) : null);
    setPatientConsent(false);
    setSlot(null); setSlots(null); setSlotsError(null); setReviewing(false);
    requestKey.current = null; requestPayload.current = null;
    if (!candidate) return;
    const { anchor } = followUpBounds(candidate);
    form.setFieldsValue({
      branchId: candidate.branchId,
      dentistId: candidate.dentistId,
      date: anchor,
      duration: candidate.durationMinutes,
      reason: `Điều trị theo kế hoạch: ${candidate.serviceName}${candidate.region ? ` · ${candidate.region}` : ''}`,
    });
  }

  async function loadCandidates(patientId: number) {
    const revision = ++candidateRevision.current;
    setLoadingCandidates(true); setCandidatesError(null); setCandidates(null); setSelectedCandidateId(null); setPatientConsent(false);
    setSlots(null); setSlot(null); setSlotsError(null);
    try {
      const result = await api<{ items: NextVisitCandidate[] }>(`/api/patients/${patientId}/next-visit-candidates`);
      if (revision !== candidateRevision.current) return;
      const items = result.items ?? [];
      setCandidates(items);
      const initial = items.find(x => x.status === 'Ready') ?? items[0] ?? null;
      applyCandidate(initial);
    } catch (failure) {
      if (revision === candidateRevision.current) {
        setCandidates(null);
        setCandidatesError(errorMessage(failure));
      }
    } finally {
      if (revision === candidateRevision.current) setLoadingCandidates(false);
    }
  }

  useEffect(() => {
    if (!open || !isFollowUp || !values?.patientId) {
      candidateRevision.current++;
      setCandidates(null); setLoadingCandidates(false); setCandidatesError(null); setSelectedCandidateId(null); setPatientConsent(false);
      return;
    }
    void loadCandidates(values.patientId);
    return () => { candidateRevision.current++; };
  }, [open, isFollowUp, values?.patientId]);

  // Any change to the resource selection invalidates the chosen slot; the server rechecks everything on confirm anyway.
  async function loadSlots() {
    const revision = ++slotRevision.current;
    if (!canQuery || !values || !branchId || effectiveDentistId == null || !effectiveServiceId) return;
    setLoadingSlots(true); setSlotsError(null); setSlot(null); setReviewing(false);
    try {
      const query = new URLSearchParams({ branchId: String(branchId), dentistId: String(effectiveDentistId),
        serviceId: String(effectiveServiceId), date: values.date, durationMinutes: String(effectiveDuration) });
      const result = await api<{ slots: AvailabilitySlot[] }>(`/api/availability?${query}`);
      if (revision !== slotRevision.current) return;
      const available = replacement ? result.slots.filter(value => Date.parse(value.start) > Date.now() && Date.parse(value.end) <= Date.parse(replacement.endAt)) : result.slots;
      setSlots(available);
      const wanted = wantedMinute.current;
      if (wanted !== undefined) setSlot(available.find(s => localMinute(s.start) === wanted) ?? null);
    } catch (failure) { if (revision === slotRevision.current) { setSlots(null); setSlotsError(errorMessage(failure)); } }
    finally { if (revision === slotRevision.current) setLoadingSlots(false); }
  }

  useEffect(() => {
    if (open && canQuery) void loadSlots(); else { setSlots(null); setSlot(null); setLoadingSlots(false); }
    return () => { slotRevision.current++; };
  },
    [open, isFollowUp, selectedCandidateId, branchId, effectiveDentistId, effectiveServiceId, values?.date, effectiveDuration, dateInFollowUpWindow]);

  async function searchPatients(keyword: string) {
    if (!canSearchPatients || keyword.trim().length < 2) return;
    try { setPatients((await api<{ items: PatientOption[] }>(`/api/patients?keyword=${encodeURIComponent(keyword.trim())}&pageSize=20`)).items); }
    catch { setPatients([]); }
  }

  async function review() {
    setError(null);
    try { await form.validateFields(); } catch { return; }
    if (!slot) return;
    if (isFollowUp && (!selectedCandidate || !patientConsent)) return;
    if (needsException && !form.getFieldValue('exceptionReason')?.trim()) {
      form.setFields([{ name: 'exceptionReason', errors: ['Vui lòng nhập Lý do ngoại lệ.'] }]); return;
    }
    setReviewing(true);
  }

  async function confirm() {
    if (!slot || !values || busy || !branchId) return;
    if (isFollowUp && (!selectedCandidate || !patientConsent)) return;
    setBusy(true); setError(null);
    const contact = values.bookerContact.trim();
    const patient = values.patientId ? chosenPatient : null;
    // Không còn nhập tên người đặt riêng: tên người khám được dùng làm tên người đặt (API vẫn bắt buộc booker.name).
    const attendeeName = patient?.fullName ?? values.attendeeName?.trim() ?? '';
    try {
      const payload = {
        branchId,
        booker: { name: attendeeName, phone: contact.includes('@') ? null : contact, email: contact.includes('@') ? contact : null },
        attendee: { patientId: values.patientId ?? null, name: attendeeName || null,
          birthDate: values.patientId ? null : values.attendeeBirthDate || null },
        attendeeRelation: values.relation, kind: effectiveKind,
        source: values.source, serviceId: effectiveServiceId ?? null,
        reason: values.reason?.trim() || null, dentistId: slot.dentistId, chairId: slot.chairId,
        startAt: slot.start, durationMinutes: effectiveDuration,
        dossierId: isFollowUp ? selectedCandidate!.dossierId : null, bookingSettingsVersion: slot.bookingSettingsVersion,
        ...(isFollowUp ? { patientConsentConfirmed: true } : {}),
        ...(replacement ? { replacesAppointmentId: replacement.id } : {}),
        exceptionReason: needsException ? values.exceptionReason?.trim() : null,
        scheduleVersion: slot.scheduleVersion, assistantScheduleVersion: slot.assistantScheduleVersion,
      };
      const fingerprint = JSON.stringify(payload);
      if (requestPayload.current !== fingerprint || !requestKey.current) { requestPayload.current = fingerprint; requestKey.current = newRequestKey(); }
      const result = await api<AppointmentResult>('/api/appointments', { method: 'POST', body: JSON.stringify({ ...payload, requestKey: requestKey.current }) });
      requestKey.current = null;
      onBooked(result);
    } catch (failure) {
      const apiError = failure as ApiError;
      setError(apiError);
      // A connection failure keeps the key so a retry cannot book twice; a rejected command gets a new key next time.
      if (apiError.status !== 0) requestKey.current = null;
      if (slotChangedCodes.includes(apiError.code)) { setReviewing(false); void loadSlots(); }
    } finally { setBusy(false); }
  }

  const anyDentist = effectiveDentistId === ANY_DENTIST;
  const dentistLabel = (id: number) => branchDentists.find(x => x.id === id)?.name
    ?? (selectedCandidate?.dentistId === id ? selectedCandidate.dentistName : `Nha sĩ ${id}`);
  const dentistName = slot ? dentistLabel(slot.dentistId)
    : isFollowUp && selectedCandidate ? selectedCandidate.dentistName
    : branchDentists.find(x => x.id === effectiveDentistId)?.name;
  const serviceName = isFollowUp && selectedCandidate
    ? `${selectedCandidate.serviceName}${selectedCandidate.region ? ` · ${selectedCandidate.region}` : ''}`
    : branchServices.find(s => s.id === values?.serviceId)?.name;
  const followUpDentistOptions = selectedCandidate && !branchDentists.some(d => d.id === selectedCandidate.dentistId)
    ? [...branchDentists, { id: selectedCandidate.dentistId, branchId: selectedCandidate.branchId, name: selectedCandidate.dentistName }]
    : branchDentists;

  return <Modal open={open} onCancel={() => { if (!busy) onClose(); }} width={760} centered maskClosable={false} destroyOnClose styles={{ body: { maxHeight: '70vh', overflowY: 'auto', paddingRight: 4 } }}
    title={replacement ? 'Đặt lịch thay thế' : 'Đặt lịch tại quầy'} aria-label={replacement ? 'Đặt lịch thay thế' : 'Đặt lịch tại quầy'}
    footer={<Space><Button onClick={onClose} disabled={busy}>Hủy</Button>
      {reviewing ? <Button type="primary" loading={busy} onClick={() => void confirm()}>Xác nhận đặt lịch</Button>
        : <Button type="primary" disabled={!slot || (isFollowUp && (!selectedCandidate || !patientConsent))} onClick={() => void review()}>Xem lại</Button>}</Space>}>
    {replacement && <Alert className="form-alert" type="info" showIcon message={`Lịch ${replacement.code}: khách không tới. Nhập thông tin khách mới; thời gian phải kết thúc trước ${formatClock(replacement.endAt)}.`} />}
    {error && <Alert className="form-alert" type="error" showIcon message={error.message}
      description={slotChangedCodes.includes(error.code) ? 'Khung giờ đã thay đổi. Danh sách khung giờ đã được tải lại; thông tin đã nhập được giữ nguyên.'
        : error.code === 'MSG05' ? 'Phiên không còn quyền với bệnh nhân này — dữ liệu được giữ nguyên.'
        : undefined} />}
    <Form<Values> className="booking-form" form={form} layout="vertical" disabled={reviewing || busy} style={{ display: reviewing ? 'none' : undefined }}
      onValuesChange={changed => { if ('date' in changed) pinMinute(undefined); }}>
      <div className="patient-form-grid">
        <Form.Item name="kind" label="Loại lịch"><Radio.Group disabled={!!replacement} optionType="button"
          onChange={e => {
            pinMinute(e.target.value === 'FollowUp' ? undefined : prefill?.minute);
            setSlot(null); setSlots(null); setSlotsError(null); setError(null); setPatientConsent(false);
            requestKey.current = null; requestPayload.current = null;
            if (e.target.value !== 'FollowUp' && prefill) {
              form.setFieldsValue({
                branchId: prefill.branchId,
                dentistId: prefill.dentistId,
                date: prefill.date,
                serviceId: prefill.serviceId,
                duration: prefill.durationMinutes ?? 30,
              });
            }
          }}
          options={[
            { value: 'Standard', label: kindLabels.Standard, disabled: !canBookCounter },
            { value: 'WalkIn', label: kindLabels.WalkIn, disabled: !canBookCounter },
            { value: 'FollowUp', label: kindLabels.FollowUp, disabled: !!replacement }]} /></Form.Item>
        <Form.Item name="source" label="Nguồn">
          <Select disabled={!!replacement} options={Object.entries(sourceLabels).map(([value, label]) => ({ value, label }))} />
        </Form.Item>
      </div>
      <Typography.Title level={5}>Người khám</Typography.Title>
      <>
        <div className="patient-form-grid">
          <Form.Item name="relation" label="Quan hệ với người đặt"><Radio.Group options={[{ value: 'Self', label: 'Bản thân' }, { value: 'Relative', label: 'Người thân' }]} /></Form.Item>
          {(canSearchPatients || isFollowUp) && <Form.Item name="patientId" label="Hồ sơ bệnh nhân có sẵn"
            rules={isFollowUp ? [{ required: true, message: 'Vui lòng chọn Hồ sơ bệnh nhân có sẵn.' }] : []}>
            <Select showSearch allowClear filterOption={false} placeholder="Gõ mã, tên hoặc SĐT"
              disabled={!canSearchPatients}
              onSearch={value => void searchPatients(value)}
              onChange={(id?: number) => {
                const picked = patients.find(p => p.id === id) ?? null;
                setChosenPatient(picked);
                if (picked?.phone && !form.getFieldValue('bookerContact')?.trim()) form.setFieldsValue({ bookerContact: picked.phone });
              }}
              notFoundContent={null} options={patients.map(p => ({ value: p.id, label: `${p.patientCode} · ${p.fullName}${p.birthDate ? ` · ${formatDate(p.birthDate)}` : ''}` }))} /></Form.Item>}
        </div>
        {isFollowUp && !canSearchPatients && <Alert className="form-alert" type="warning" showIcon message="Tài khoản chưa có quyền tra cứu hồ sơ bệnh nhân để chọn hồ sơ tái khám." />}
        {isFollowUp && canSearchPatients && !values?.patientId && <Alert className="form-alert" type="info" showIcon message="Chọn hồ sơ bệnh nhân có sẵn để tải phiếu điều trị và hạng mục kế tiếp cần hẹn." />}
        {!isFollowUp && !values?.patientId && <div className="patient-form-grid">
          <Form.Item name="attendeeName" label="Họ tên người khám" rules={[{ required: true, whitespace: true, message: 'Vui lòng nhập Họ tên người khám.' },
            { max: 100, message: 'Họ tên người khám không được vượt quá 100 ký tự.' }]}><Input maxLength={100} /></Form.Item>
          <Form.Item name="attendeeBirthDate" label="Ngày sinh"><Input type="date" max={clinicToday()} /></Form.Item>
        </div>}
        <div className="patient-form-grid">
          <Form.Item name="bookerContact" label="SĐT (10 số) hoặc email liên hệ" rules={[{ required: true, whitespace: true, message: 'Vui lòng nhập SĐT hoặc email liên hệ.' },
            { validator: (_, v?: string) => !v || /^0\d{9}$/.test(v.trim()) || /^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(v.trim())
              ? Promise.resolve() : Promise.reject(new Error('SĐT hoặc email liên hệ không đúng định dạng.')) }]}><Input maxLength={254} /></Form.Item>
        </div>
      </>
      {isFollowUp && values?.patientId && <>
        <Typography.Title level={5}>Phiếu điều trị / hạng mục kế tiếp</Typography.Title>
        {loadingCandidates ? <Spin />
          : candidatesError ? <Alert className="form-alert" type="error" showIcon message={candidatesError} action={<Button size="small" onClick={() => void loadCandidates(values.patientId!)}>Thử lại</Button>} />
          : !candidates?.length ? <Alert className="form-alert" type="info" showIcon message="Bệnh nhân chưa có phiếu điều trị đang mở hoặc hạng mục kế hoạch cần hẹn. Vui lòng chọn loại Thường (Khám) hoặc lập kế hoạch điều trị trước." />
          : <Radio.Group style={{ display: 'flex', flexDirection: 'column', gap: 8, marginBottom: 12 }} value={selectedCandidateId}
              onChange={e => applyCandidate(candidates.find(c => candidateKey(c) === e.target.value) ?? null)}>
              {candidates.map(c => {
                const target = c.targetOn ?? c.estimatedStart;
                return <Radio key={candidateKey(c)} value={candidateKey(c)}>
                  <strong>{c.dossierCode} · {c.serviceName}{c.region ? ` · ${c.region}` : ''}</strong>
                  {c.status === 'Booked' && c.appointment && <Tag color="blue" style={{ marginLeft: 8 }}>Đã có lịch ({c.appointment.code})</Tag>}
                  <div><Typography.Text type="secondary">
                    Ngày dự kiến: {target ? formatDate(target) : 'Chưa có'}
                    {c.windowFrom && c.windowTo ? ` · Khoảng cho phép: ${formatDate(c.windowFrom)} – ${formatDate(c.windowTo)}` : ''}
                    {` · Bác sĩ ${c.dentistName} · ${c.durationMinutes} phút`}
                  </Typography.Text></div>
                </Radio>;
              })}
            </Radio.Group>}
      </>}
      <Typography.Title level={5}>Dịch vụ và tài nguyên</Typography.Title>
      <div className="patient-form-grid">
        {isFollowUp ? (
          <Form.Item label="Dịch vụ">
            <Input readOnly value={selectedCandidate ? `${selectedCandidate.serviceName}${selectedCandidate.region ? ` · ${selectedCandidate.region}` : ''}` : 'Chọn hạng mục kế tiếp'} />
          </Form.Item>
        ) : (
          <Form.Item name="serviceId" label="Dịch vụ" rules={[{ required: true, message: 'Vui lòng nhập Dịch vụ.' }]}>
            <Select disabled={!!replacement} options={branchServices.map(s => ({ value: s.id, label: `${s.name} · ${s.publicDurationMinutes} phút` }))} /></Form.Item>
        )}
        <Form.Item name="reason" label="Lý do khám (tùy chọn)" rules={[{ max: 1000, message: 'Lý do không được vượt quá 1000 ký tự.' }]}><Input maxLength={1000} /></Form.Item>
        <Form.Item name="branchId" label="Chi nhánh" hidden={!canPickBranch || (options?.branches.length ?? 0) <= 1} rules={[{ required: true, message: 'Vui lòng nhập Chi nhánh.' }]}>
          <Select disabled={!!replacement || isFollowUp} options={options?.branches.map(b => ({ value: b.id, label: b.name }))}
            onChange={() => form.setFieldsValue({ dentistId: undefined, serviceId: undefined })} />
        </Form.Item>
        <Form.Item name="dentistId" label="Nha sĩ" rules={[{ required: true, message: 'Vui lòng nhập Nha sĩ.' }]}>
          <Select disabled={!!replacement || isFollowUp}
            options={isFollowUp ? followUpDentistOptions.map(d => ({ value: d.id, label: d.name }))
              : [{ value: ANY_DENTIST, label: "Bất kỳ nha sĩ (ghế trống)" }, ...branchDentists.map(d => ({ value: d.id, label: d.name }))]} />
        </Form.Item>
        <Form.Item name="date" label="Ngày" rules={[
          { required: true, message: 'Vui lòng nhập Ngày.' },
          ...(isFollowUp && followUpWindow ? [{
            validator: (_: unknown, v?: string) => !v || (v >= followUpWindow.min && (!followUpWindow.max || v <= followUpWindow.max))
              ? Promise.resolve()
              : Promise.reject(new Error(`Ngày hẹn phải trong khoảng ${formatDate(followUpWindow.min)}${followUpWindow.max ? ` – ${formatDate(followUpWindow.max)}` : ''}.`)),
          }] : []),
        ]}>
          <Input type="date" disabled={!!replacement || (isFollowUp && !selectedCandidate)}
            min={isFollowUp && followUpWindow ? followUpWindow.min : clinicToday()}
            max={isFollowUp && followUpWindow?.max ? followUpWindow.max : undefined} />
        </Form.Item>
        {(replacement || isFollowUp) && <Form.Item name="duration" label="Thời lượng (phút)" rules={[{ required: true, message: 'Vui lòng nhập Thời lượng.' },
          { validator: (_, v?: number) => !v || (Number.isInteger(v) && v >= 1 && v <= (replacement ? remainingMinutes : 480)) ? Promise.resolve()
            : Promise.reject(new Error(`Thời lượng phải từ 1 đến ${replacement ? remainingMinutes : 480} phút.`)) }]}>
          <InputNumber min={1} max={replacement ? remainingMinutes : 480} precision={0} step={1} style={{ width: '100%' }}
            disabled={isFollowUp && !selectedCandidate} />
        </Form.Item>}
      </div>
      {pinnedMinute !== undefined && !reviewing && (!canQuery
        ? <Alert className="form-alert" type="info" showIcon
            message={`Khung giờ chọn trên lịch: ${clock(pinnedMinute)}${values?.date ? ` ngày ${formatDate(values.date)}` : ''}.`}
            description={isFollowUp ? 'Chọn bệnh nhân và hạng mục kế tiếp để xem khung giờ.' : 'Chọn dịch vụ để giữ khung giờ này.'} />
        : !loadingSlots && slots && !slot && <Alert className="form-alert" type="warning" showIcon
            message={`Khung giờ ${clock(pinnedMinute)} không đủ chỗ cho dịch vụ và thời lượng này.`}
            description="Chọn khung giờ khác bên dưới, hoặc đổi nha sĩ (có thể chọn Bất kỳ nha sĩ)." />)}
      <BookingSlotPicker
        className={!isFollowUp && anyDentist ? 'staff-schedule-times staff-schedule-times-wide' : 'staff-schedule-times'}
        slotsClassName="booking-slots"
        title="Chọn khung giờ khám"
        titleId="staff-booking-schedule-times-title"
        slots={slots}
        selectedSlot={slot}
        onSelect={value => { pinMinute(undefined); setSlot(value); }}
        loading={loadingSlots}
        error={slotsError}
        onRetry={() => void loadSlots()}
        canQuery={canQuery}
        promptText={isFollowUp
          ? 'Chọn bệnh nhân, hạng mục kế tiếp và ngày hợp lệ để xem khung giờ.'
          : 'Chọn chi nhánh, nha sĩ, dịch vụ và ngày để xem khung giờ.'}
        emptyText={`Không còn khung giờ đủ tài nguyên cho thời lượng này. ${replacement ? 'Chọn thời lượng ngắn hơn.' : 'Chọn ngày, nha sĩ hoặc dịch vụ khác.'}`}
        slotSubLabel={!isFollowUp && anyDentist ? s => dentistLabel(s.dentistId) : undefined}
      />
      {slot && <Typography.Paragraph className="patient-section">Đã chọn {formatClock(slot.start)}–{formatClock(slot.end)} · {dentistLabel(slot.dentistId)} · kết thúc dự kiến {clock(localMinute(slot.end))}</Typography.Paragraph>}
      {needsException && <Form.Item name="exceptionReason" label="Lý do ngoại lệ (bắt đầu trong vòng 60 phút)" rules={[{ max: 500, message: 'Lý do ngoại lệ không được vượt quá 500 ký tự.' }]}>
        <Input.TextArea rows={2} maxLength={500} /></Form.Item>}
      {isFollowUp && selectedCandidate && <div className="patient-section">
        <Checkbox checked={patientConsent} onChange={event => setPatientConsent(event.target.checked)}>
          Đã có sự đồng ý của bệnh nhân
        </Checkbox>
      </div>}
    </Form>
    {reviewing && slot && values && <>
      <Typography.Title level={5}>Xem lại trước khi xác nhận</Typography.Title>
      <Descriptions column={1} bordered size="small" items={[
        { label: 'Loại / nguồn', children: `${kindLabels[effectiveKind ?? 'Standard']} · ${sourceLabels[values.source]}` },
        { label: 'Người khám', children: <>{(values.patientId ? chosenPatient?.fullName : null) ?? values.attendeeName} <Tag>{values.relation === 'Self' ? 'Bản thân' : 'Người thân'}</Tag></> },
        { label: 'Liên hệ', children: values.bookerContact },
        ...(isFollowUp && selectedCandidate ? [{ label: 'Phiếu điều trị', children: selectedCandidate.dossierCode }] : []),
        { label: 'Dịch vụ', children: serviceName },
        { label: 'Nha sĩ', children: dentistName },
        { label: 'Thời gian', children: `${formatDate(values.date)} · ${formatClock(slot.start)}–${formatClock(slot.end)} (${effectiveDuration} phút)` },
        ...(isFollowUp ? [{ label: 'Đồng ý của bệnh nhân', children: 'Đã xác nhận' }] : []),
        ...(needsException ? [{ label: 'Lý do ngoại lệ', children: values.exceptionReason }] : []),
      ]} />
      <Button className="patient-section" disabled={busy} onClick={() => setReviewing(false)}>Sửa thông tin</Button>
    </>}
  </Modal>;
}

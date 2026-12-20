import { usePermissions } from '../authentication/usePermissions';
import { useAuth } from '../authentication/AuthContext';
import { Alert, Button, Dropdown, Input, Modal, Pagination, Skeleton, Tooltip } from 'antd';
import { ExperimentOutlined, ToolOutlined } from '@ant-design/icons';
import { useEffect, useRef, useState } from 'react';
import PatientImageGallery from '../clinical-documents/PatientImageGallery';
import { Link, useNavigate } from 'react-router-dom';
import { api, ApiError } from '../../services/api';
import type { AppointmentOptions, TreatmentDossier, TreatmentItem } from './types';
import { money } from './types';
import TreatmentSheetDraftRow, { type SheetActualPreview } from './TreatmentSheetDraftForms';
import ApplyItemPlanModal from './ApplyItemPlanModal';
import LabOrderModal, { type LabOrderSummary } from './LabOrderModal';
import MaterialNotePicker, { mergeMaterialUses, type MaterialUse } from './MaterialNotePicker';
import DossierPaymentModal from './DossierPaymentModal';
import type { ActivityPage, SheetActivity, SheetContext } from './sheetTypes';
import { errorMessage } from '../../services/errors';
import './treatmentSheet.css';

type Draft = { id: string; kind: 'Plan' | 'Actual'; row: SheetActualPreview; version: number };
type Editor = { kind: 'plan' | 'actual'; row?: SheetActualPreview; itemId?: string; activity?: SheetActivity; transferItemId?: string };
const date = (v: string) => new Date(v).toLocaleDateString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' });
const visitStates: Record<string, string> = { Queued: 'chờ khám', InProgress: 'đang khám', ExaminationConfirmed: 'đã kết luận', Completed: 'đã xong' };
const fees: Record<string, string> = { Pending: 'Chưa ghi nhận phí', Posted: 'Đã ghi nhận phí', Included: 'Đã bao gồm', Free: 'Miễn phí', NotRequested: 'Chưa yêu cầu phí', NeedsRule: 'Chờ quy tắc phí gói', NeedsAdjustment: 'Chờ điều chỉnh phí' };

export default function TreatmentSheet({ patientId, dossierId, dossierVersion, options, onLoaded, onPlanTotalChange, onUnsavedChange }: {
  patientId: number; dossierId: string; dossierVersion: number; visitId?: string; options: AppointmentOptions | null;
  onUnsavedChange?: (dirty: boolean) => void; onLoaded: (v: TreatmentDossier | null) => void; onPlanTotalChange?: (id: string, total: number) => void;
}) {
  const has = usePermissions();
  const { user } = useAuth();
  const navigate = useNavigate();
  const [newProblem, setNewProblem] = useState<{ key: string; busy: boolean; error?: string } | null>(null);
  // Owner, or staff in an access group granted treatment payments (ALL-SCREENS-DYNAMIC-PERMISSIONS 19/11/2026).
  const canCollect = !!user?.effectiveRoles.includes('ClinicOwner') || !!user?.accessAssigned && has('finance.payments.create');
  const canReadFinance = canCollect || has('finance.read');
  const [paymentOpen, setPaymentOpen] = useState(false);
  const [billableService, setBillableService] = useState<{ dossierId: string; available: boolean } | null>(null);
  const [paymentSummary, setPaymentSummary] = useState<{ dossierId: string; totalCostVnd: number; paidVnd: number; dueVnd: number; advanceReceivedVnd: number; paidActivityIds: Set<string> } | null>(null);
  const [dossier, setDossier] = useState<TreatmentDossier | null>(null), [context, setContext] = useState<SheetContext | null>(null);
  const [drafts, setDrafts] = useState<Draft[]>([]), [activities, setActivities] = useState<ActivityPage | null>(null);
  const [error, setError] = useState<string>(), [activityError, setActivityError] = useState<string>();
  const [reload, setReload] = useState(0), [page, setPage] = useState(1), [editor, setEditor] = useState<Editor | null>(null);
  const [selectPlan, setSelectPlan] = useState(false);
  const [deletingActivity, setDeletingActivity] = useState<SheetActivity | null>(null);
  const [deleting, setDeleting] = useState<TreatmentItem | null>(null);
  const [busy, setBusy] = useState(false), actionGuard = useRef(false);
  const actionKey = useRef<{ payload: string; key: string } | null>(null);
  const write = useRef<{ id: string; payload: string; key: string; expected: number; saved?: number } | null>(null);
  const copying = useRef<{ sourceId: string; row: SheetActualPreview; draftKey: string; confirmKey: string; expected: number; saved?: number } | null>(null);
  const [copyError, setCopyError] = useState<{ message: string; stale: boolean } | null>(null);
  const [note, setNote] = useState(''), [noteBusy, setNoteBusy] = useState(false), [noteError, setNoteError] = useState<string>();
  const noteDirty = useRef(false), noteSaved = useRef('');
  const noteKey = useRef<{ text: string; key: string; version: number } | null>(null);
  const refresh = () => setReload(v => v + 1);
  const [materialFor, setMaterialFor] = useState<SheetActivity | null>(null);
  const [labFor, setLabFor] = useState<SheetActivity | null>(null), [labOrders, setLabOrders] = useState<LabOrderSummary[]>([]);
  const materialKey = useRef<{ payload: string; key: string } | null>(null);
  async function load() {
    const [value, ctx, rows] = await Promise.all([api<TreatmentDossier>(`/api/dossiers/${dossierId}`),
      api<SheetContext>(`/api/dossiers/${dossierId}/sheet-context`), api<Draft[]>(`/api/dossiers/${dossierId}/sheet-drafts`)]);
    if (value.patientId !== patientId) throw new ApiError(403, 'ACCESS_DENIED', 'Phiếu không thuộc bệnh nhân này.');
    return { value, ctx, rows };
  }
  function accept({ value, ctx, rows }: Awaited<ReturnType<typeof load>>) {
    setDossier(value); setContext(ctx); setDrafts(rows.map(r => ({ ...r, row: { ...r.row, id: r.id, draftVersion: r.version } })));
    onLoaded(value); onPlanTotalChange?.(value.id, value.items.reduce((s,i) => s + Math.round(i.quantity * i.agreedUnitPriceVnd) - (i.discount?.amountVnd ?? 0), 0));
    if (!noteDirty.current) { setNote(value.note ?? ''); noteSaved.current = value.note ?? ''; }
  }
  useEffect(() => { let live = true; setError(undefined); void load().then(v => { if (live) accept(v); }).catch(e => { if (live) setError(e.message); }); return () => { live = false; }; }, [dossierId, dossierVersion, reload, patientId]);
  useEffect(() => { let live = true; void api<LabOrderSummary[]>(`/api/dossiers/${dossierId}/lab-orders`).then(v => { if (live) setLabOrders(v); }).catch(() => undefined); return () => { live = false; }; }, [dossierId, reload]);
  useEffect(() => {
    if (!canReadFinance || dossier?.state === 'Cancelled') { setBillableService(null); setPaymentSummary(null); return; }
    let live = true;
    void api<{ lines: { activityId: string; priceVnd: number; paidVnd: number }[]; labFees?: { activityId: string; totalFeeVnd: number; paidVnd: number }[]; totalCostVnd: number; advanceReceivedVnd: number }>(`/api/dossiers/${dossierId}/payments/context`)
      .then(value => {
        if (!live) return;
        const paidVnd = value.lines.reduce((s, l) => s + l.paidVnd, 0) + (value.labFees ?? []).reduce((s, l) => s + l.paidVnd, 0);
        const totalCostVnd = value.totalCostVnd ?? (value.lines.reduce((s, l) => s + l.priceVnd, 0) + (value.labFees ?? []).reduce((s, l) => s + l.totalFeeVnd, 0));
        const paidActivityIds = new Set<string>();
        value.lines.forEach(l => { if (l.paidVnd > 0) paidActivityIds.add(l.activityId); });
        (value.labFees ?? []).forEach(l => { if (l.paidVnd > 0) paidActivityIds.add(l.activityId); });
        setBillableService({ dossierId, available: value.lines.some(line => line.priceVnd > 0) || !!value.labFees?.some(lab => lab.totalFeeVnd > 0) });
        setPaymentSummary({ dossierId, totalCostVnd, paidVnd, dueVnd: Math.max(0, totalCostVnd - paidVnd), advanceReceivedVnd: value.advanceReceivedVnd ?? 0, paidActivityIds });
      })
      .catch(() => { if (live) { setBillableService({ dossierId, available: false }); setPaymentSummary(null); } });
    return () => { live = false; };
  }, [dossierId, dossier?.state, reload, canReadFinance]);
  useEffect(() => {
    let live = true; setActivityError(undefined); setActivities(null);
    void api<ActivityPage>(`/api/dossiers/${dossierId}/activities?page=${page}&pageSize=20`).then(v => { if (live) setActivities(v); }).catch(e => { if (live) setActivityError(e.message); });
    return () => { live = false; };
  }, [dossierId, page, reload]);
  useEffect(() => { const warn = (e: BeforeUnloadEvent) => { if (noteDirty.current) e.preventDefault(); }; window.addEventListener('beforeunload', warn); return () => window.removeEventListener('beforeunload', warn); }, []);
  useEffect(() => { onUnsavedChange?.(!!editor || noteDirty.current); return () => onUnsavedChange?.(false); }, [editor, note, onUnsavedChange]);
  async function openNewProblem() {
    const session = context?.session, current = newProblem;
    if (!session || !current || current.busy) return;
    setNewProblem({ ...current, busy: true, error: undefined });
    try {
      const result = await api<{ visitId: string; replayed: boolean }>(`/api/visits/${session.visitId}/new-problem-examination`, {
        method: 'POST', body: JSON.stringify({ patientId, requestKey: current.key }) });
      setNewProblem(null);
      navigate(`/visits/${result.visitId}`);
    } catch (e) {
      setNewProblem(v => v && { ...v, busy: false, error: errorMessage(e) });
      refresh();
    }
  }
  async function reloadSource() {
    const loaded = await load(); accept(loaded);
    const latestActivities = await api<ActivityPage>(`/api/dossiers/${dossierId}/activities?page=${page}&pageSize=20`);
    setActivities(latestActivities);
    setEditor(current => current?.activity ? { ...current, activity: latestActivities.items.find(a => a.id === current.activity?.id) ?? current.activity } : current);
    if (write.current) {
      const row = loaded.rows.find(r => r.id === write.current?.id);
      if (row) write.current = { ...write.current, payload: '', expected: row.version, saved: row.version };
    }
  }
  async function saveRow(kind: 'plan' | 'actual', row: SheetActualPreview, version: number, key: string) {
    if (!dossier || !editor) throw new Error('Chưa tải được phiếu.');
    if (editor.activity) {
      await api(`/api/dossiers/${dossierId}/sheet-activities/${editor.activity.id}`, { method: 'PUT', body: JSON.stringify({ row,
        expectedVersion: dossier.version, expectedActivityVersion: editor.activity.version,
        expectedSheetVersion: editor.activity.sheetVersion ?? 0, requestKey: key }) });
    } else if (editor.transferItemId) {
      await api(`/api/dossiers/${dossierId}/sheet-items/${editor.transferItemId}/perform`, { method: 'POST',
        body: JSON.stringify({ row, expectedVersion: dossier.version, requestKey: key }) });
    } else if (editor.itemId) {
      await api(`/api/dossiers/${dossierId}/sheet-items/${editor.itemId}`, { method: 'PUT', body: JSON.stringify({ row, expectedVersion: dossier.version, requestKey: key }) });
    } else {
      const payload = JSON.stringify({ ...row, draftVersion: undefined });
      if (write.current?.payload !== payload) write.current = { id: row.id, payload, key: crypto.randomUUID(),
        expected: write.current?.id === row.id ? write.current.saved ?? write.current.expected : version };
      if (write.current.saved === undefined) {
        const saved = await api<Draft>(`/api/dossiers/${dossierId}/sheet-drafts/${row.id}`, { method: 'PUT', body: JSON.stringify({ kind: kind === 'plan' ? 'Plan' : 'Actual', row, expectedVersion: write.current.expected, requestKey: write.current.key }) });
        write.current.saved = saved.version;
      }
      await api(`/api/dossiers/${dossierId}/sheet-drafts/${row.id}/confirm-${kind}`, { method: 'POST', body: JSON.stringify({
        expectedVersion: dossier.version, expectedDraftVersion: write.current.saved, requestKey: key,
      }) });
    }
    setEditor(null); write.current = null; refresh();
  }
  async function act(item: TreatmentItem, command: 'perform' | 'mark' | 'delete') {
    if (!dossier || actionGuard.current) return;
    actionGuard.current = true; setBusy(true); setError(undefined);
    const body = { expectedVersion: dossier.version, ...(command === 'mark' ? { completed: !item.displayCompleted } : {}) };
    const payload = JSON.stringify({ id: item.id, command, body });
    if (actionKey.current?.payload !== payload) actionKey.current = { payload, key: crypto.randomUUID() };
    try {
      await api(`/api/dossiers/${dossierId}/sheet-items/${item.id}${command === 'perform' ? '/perform' : command === 'mark' ? '/display-completion' : ''}`, {
        method: command === 'perform' ? 'POST' : command === 'mark' ? 'PATCH' : 'DELETE', body: JSON.stringify({ ...body, requestKey: actionKey.current.key }) });
      actionKey.current = null; refresh(); return true;
    } catch (e) { setError(errorMessage(e)); return false; }
    finally { actionGuard.current = false; setBusy(false); }
  }
  function planRow(item: TreatmentItem, id = item.id): SheetActualPreview {
    const percent = item.discount?.type === 'Percent';
    return { id, serviceId: item.serviceId, serviceName: item.serviceName,
      date: item.estimatedStart ?? undefined, regions: (item.region ?? '').split(/[,;\s]+/).filter(Boolean), quantity: item.quantity,
      dentistId: item.responsibleDentistId ?? dossier!.dentistId, dentistName: '', assistantId: item.assistantId ?? undefined,
      note: item.note ?? undefined, estimatedMinutes: item.estimatedMinutes ?? undefined, unitPriceVnd: item.agreedUnitPriceVnd,
      costVnd: Math.round(item.quantity * item.agreedUnitPriceVnd), discountType: percent ? 'Percent' : 'VND',
      discountValue: item.discount?.value ?? 0, discountNote: item.discount?.reason };
  }
  function edit(item: TreatmentItem) {
    setError(undefined); write.current = null;
    setEditor({ kind: 'plan', itemId: item.id, row: planRow(item) });
  }
  async function copyItem(item?: TreatmentItem) {
    if (!dossier || !context || editor || actionGuard.current) return;
    if (!copying.current) {
      if (!item) return;
      copying.current = { sourceId: item.id, row: planRow(item, crypto.randomUUID()),
        draftKey: crypto.randomUUID(), confirmKey: crypto.randomUUID(), expected: dossier.version };
    }
    const attempt = copying.current;
    actionGuard.current = true; setBusy(true); setCopyError(null);
    try {
      if (attempt.saved === undefined) {
        const draft = await api<Draft>(`/api/dossiers/${dossierId}/sheet-drafts/${attempt.row.id}`, { method: 'PUT',
          body: JSON.stringify({ kind: 'Plan', row: attempt.row, expectedVersion: 0, requestKey: attempt.draftKey }) });
        attempt.saved = draft.version;
      }
      const result = await api<{ dossier: TreatmentDossier }>(`/api/dossiers/${dossierId}/sheet-drafts/${attempt.row.id}/confirm-plan`, { method: 'POST',
        body: JSON.stringify({ expectedVersion: attempt.expected, expectedDraftVersion: attempt.saved,
          requestKey: attempt.confirmKey }) });
      accept({ value: result.dossier, ctx: context, rows: drafts.filter(d => d.id !== attempt.row.id) });
      copying.current = null; refresh();
    } catch (e) { setCopyError({ message: errorMessage(e), stale: e instanceof ApiError && e.code === 'MSG41' }); }
    finally { actionGuard.current = false; setBusy(false); }
  }
  async function reloadCopy() {
    if (actionGuard.current) return;
    actionGuard.current = true; setBusy(true);
    try {
      const loaded = await load(); accept(loaded);
      const attempt = copying.current;
      if (attempt && loaded.value.items.some(i => i.id === attempt.row.id)) { copying.current = null; setCopyError(null); }
      else if (attempt) {
        attempt.expected = loaded.value.version; attempt.confirmKey = crypto.randomUUID();
        setCopyError({ message: 'Đã đọc phiên bản mới. Bạn có thể thử lại sao chép.', stale: false });
      }
    } catch (e) { setCopyError({ message: errorMessage(e), stale: true }); }
    finally { actionGuard.current = false; setBusy(false); }
  }
  // Saves the picked materials straight into the note of a saved activity (same PUT as editing a row).
  async function saveMaterials(activity: SheetActivity, note: string, picked: MaterialUse[]) {
    if (!dossier) throw new Error('Chưa tải được phiếu.');
    // The server replaces the activity's usage lines, so send the lines already deducted plus the newly picked ones.
    const existing = await api<MaterialUse[]>(`/api/dossiers/${dossierId}/sheet-activities/${activity.id}/materials`);
    const materials = mergeMaterialUses(existing, picked);
    const row = { ...activityRow(activity), note, materials };
    const payload = JSON.stringify({ id: activity.id, note, materials });
    if (materialKey.current?.payload !== payload) materialKey.current = { payload, key: crypto.randomUUID() };
    await api(`/api/dossiers/${dossierId}/sheet-activities/${activity.id}`, { method: 'PUT', body: JSON.stringify({ row,
      expectedVersion: dossier.version, expectedActivityVersion: activity.version,
      expectedSheetVersion: activity.sheetVersion ?? 0, requestKey: materialKey.current.key }) });
    materialKey.current = null; setMaterialFor(null); refresh();
  }
  function editActivity(activity: SheetActivity) { setEditor({ kind: 'actual', activity, row: activityRow(activity) }); }
  function activityRow(activity: SheetActivity): SheetActualPreview {
    return { id: activity.id, serviceId: activity.serviceId,
      serviceName: activity.serviceNameSnapshot ?? '', date: new Intl.DateTimeFormat('sv-SE', {timeZone:'Asia/Ho_Chi_Minh'}).format(new Date(activity.performedAt)),
      regions: (activity.region ?? '').split(/[,;\s]+/).filter(Boolean), quantity: activity.quantity,
      dentistId: activity.performerId, dentistName: '', assistantId: activity.assistantId, note: activity.outcome,
      labWork: activity.labWorkSnapshot, costVnd: Math.round(activity.quantity * activity.priceSnapshotVnd),
      unitPriceVnd: activity.priceSnapshotVnd, discountType: activity.sheetDiscountType === 'Percent' ? 'Percent' : 'VND',
      discountValue: activity.sheetDiscountValue ?? activity.discountSnapshotVnd ?? 0, discountNote: activity.sheetDiscountReason };
  }
  function beginTransfer(item: TreatmentItem) {
    const existing = activities?.items.find(a => a.itemId === item.id);
    if (existing) { editActivity(existing); return; }
    setEditor({ kind: 'actual', transferItemId: item.id, row: { id: crypto.randomUUID(), sourceItemId: item.id,
      date: new Intl.DateTimeFormat('sv-SE', {timeZone:'Asia/Ho_Chi_Minh'}).format(new Date()), serviceId: item.serviceId,
      serviceName: item.serviceName, regions: (item.region ?? '').split(/[,;\s]+/).filter(Boolean), quantity: item.quantity,
      dentistId: item.responsibleDentistId ?? dossier!.dentistId, dentistName: '', assistantId: item.assistantId,
      note: item.note ?? undefined, costVnd: Math.round(item.quantity * item.agreedUnitPriceVnd),
      unitPriceVnd: item.agreedUnitPriceVnd, discountType: item.discount?.type === 'Percent' ? 'Percent' : 'VND',
      discountValue: item.discount?.value ?? 0, discountNote: item.discount?.reason } });
  }
  async function deleteActivity(activity: SheetActivity) {
    if (!dossier || actionGuard.current) return false;
    actionGuard.current = true; setBusy(true); setError(undefined);
    const body = { expectedVersion: dossier.version, expectedActivityVersion: activity.version, expectedSheetVersion: activity.sheetVersion ?? 0 };
    const payload = JSON.stringify({ activityId: activity.id, body });
    if (actionKey.current?.payload !== payload) actionKey.current = { payload, key: crypto.randomUUID() };
    try {
      await api(`/api/dossiers/${dossierId}/sheet-activities/${activity.id}`, { method: 'DELETE', body: JSON.stringify({ ...body, requestKey: actionKey.current.key }) });
      actionKey.current = null; refresh(); return true;
    } catch (e) { setError(errorMessage(e)); return false; }
    finally { actionGuard.current = false; setBusy(false); }
  }
  async function saveNote() {
    if (!dossier || noteBusy || note === noteSaved.current) return;
    if (noteKey.current?.text !== note) noteKey.current = { text: note, key: crypto.randomUUID(), version: dossier.version };
    setNoteBusy(true); setNoteError(undefined);
    try {
      const result = await api<{ dossier: TreatmentDossier }>(`/api/dossiers/${dossierId}/note`, { method: 'PATCH', body: JSON.stringify({ note, expectedVersion: noteKey.current.version, requestKey: noteKey.current.key }) });
      noteSaved.current = note; noteDirty.current = false; noteKey.current = null; setDossier(result.dossier); onLoaded(result.dossier);
    } catch (e) { setNoteError(errorMessage(e)); } finally { setNoteBusy(false); }
  }
  if (!dossier || !context) return error ? <Alert type="error" message={error} action={<Button onClick={refresh}>Thử lại</Button>} /> : <Skeleton active />;
  const items = dossier.items;
  const planRows = [
    ...items.map((item,index)=>({id:item.id,day:item.estimatedStart?.slice(0,10) ?? '',order:item.plannedOrder ?? index,item,draft:null as Draft|null})),
    ...drafts.filter(d=>d.kind==='Plan').map(draft=>({id:draft.id,day:draft.row.date?.slice(0,10) ?? '',order:1000000,item:null as TreatmentItem|null,draft}))
  ].sort((a,b)=>a.day===b.day ? a.order-b.order || a.id.localeCompare(b.id) : !a.day ? 1 : !b.day ? -1 : a.day.localeCompare(b.day));  const gross = items.reduce((s,i) => s + Math.round(i.quantity * i.agreedUnitPriceVnd), 0);
  const discount = items.reduce((s,i) => s + (i.discount?.amountVnd ?? 0), 0);
  // Payment (including a deposit) opens as soon as the plan or the work done carries money.
  const planHasMoney = items.some(i => Math.round(i.quantity * i.agreedUnitPriceVnd) - (i.discount?.amountVnd ?? 0) > 0);
  const actualHasMoney = (activities?.items.some(a => Math.round(a.quantity * a.priceSnapshotVnd) - (a.discountSnapshotVnd ?? 0) > 0) ?? false)
    || labOrders.some(o => o.totalFeeVnd > 0);
  const canPay = dossier.id === dossierId && dossier.state === 'Open'
    && (planHasMoney || actualHasMoney || (billableService?.dossierId === dossierId && billableService.available));
  const member = (id?: number | null) => context.members.find(m => m.id === id)?.name ?? '—';
  const canWrite = context.allowedActions.includes('Draft');
  const closeEditor = () => { setEditor(null); write.current = null; refresh(); };
  const rowEditor = (kind: 'plan' | 'actual') => editor?.kind === kind && <TreatmentSheetDraftRow key={editor.row?.id ?? `new-${kind}`} kind={kind}
    dossier={dossier} options={options} context={context} initialPlan={kind === 'plan' ? editor.row : undefined} initialActual={kind === 'actual' ? editor.row : undefined}
    onCancel={closeEditor} onSubmit={(r,v,_values,key) => saveRow(kind,r,v,key)} onReload={reloadSource} />;
  return <div className="treatment-sheet-body">
    {error && <Alert type="error" message={error} action={<Button onClick={() => void reloadSource().catch(e => setError(e.message))}>Đọc lại phiên bản</Button>} />}
    {copyError && <Alert type="error" message={copyError.message} action={copyError.stale
      ? <Button disabled={busy} onClick={() => void reloadCopy()}>Đọc lại phiên bản sao chép</Button>
      : <Button disabled={busy} onClick={() => void copyItem()}>Thử lại sao chép</Button>} />}
    <div className="treatment-sheet-tools">
      {dossier.sourceExaminationVisitId && <Link to={`/visits/${dossier.sourceExaminationVisitId}`}>Mở nguồn khám</Link>}
      {context.session?.newProblemVisitId
        ? <Link to={`/visits/${context.session.newProblemVisitId}`}>Mở phiếu khám vấn đề mới ({visitStates[context.session.newProblemStatus ?? ''] ?? 'đã tạo'})</Link>
        : context.session && has('examinations.manage') && <Button size="small" disabled={busy || !!editor}
          title="Bệnh nhân có vấn đề mới (răng khác đau, biến chứng): mở phiếu khám đầy đủ, xong quay lại cập nhật kế hoạch."
          onClick={() => setNewProblem({ key: crypto.randomUUID(), busy: false })}>Khám vấn đề mới</Button>}</div>
    <Modal open={!!newProblem} title="Khám vấn đề mới" okText="Mở phiếu khám" cancelText="Hủy"
      confirmLoading={newProblem?.busy} onCancel={() => { if (!newProblem?.busy) setNewProblem(null); }} onOk={() => void openNewProblem()}>
      <p>Tạo lượt khám mới cho bệnh nhân này, cùng bác sĩ và ghế, bắt đầu ngay. Lượt điều trị hôm nay vẫn giữ nguyên.
        Khám xong, quay lại phiếu điều trị để cập nhật kế hoạch.</p>
      {newProblem?.error && <Alert type="error" showIcon message={newProblem.error} style={{ marginTop: 12 }} />}
    </Modal>
    <h2 className="treatment-sheet-print-title">Phiếu điều trị {dossier.code}</h2>
    <section><div className="treatment-sheet-band"><div className="treatment-sheet-band-title"><h3>KẾ HOẠCH ĐIỀU TRỊ/DỊCH VỤ</h3><Button size="small" disabled={!has('treatment.items.create') || !has('treatment.templates.read') || !canWrite || !!editor || busy || noteBusy} title={editor ? 'Lưu hoặc hủy hàng đang nhập trước khi chọn kế hoạch.' : undefined} onClick={() => setSelectPlan(true)}>Kế hoạch điều trị mẫu</Button></div><div><span>Tổng dự toán: {money(gross)}</span><span>Giảm giá: {money(discount)}</span><strong>Thành tiền: {money(gross-discount)}</strong></div></div>
      <div className="treatment-sheet-table-scroll"><table className="treatment-sheet-table treatment-sheet-plan-table"><thead><tr>
        <th>Ngày</th><th>Răng</th><th>Điều trị/dịch vụ</th><th>Thời gian dự kiến (phút)</th><th>Ghi chú</th><th>Bác sĩ & phụ tá</th><th>Chi phí</th><th>Giảm giá</th>
        <th><button className="treatment-sheet-plus" aria-label="Thêm hạng mục kế hoạch" disabled={!has('treatment.items.create') || !canWrite || !!editor || busy} onClick={() => setEditor({ kind: 'plan' })}>+</button></th>
      </tr></thead><tbody>{planRows.map(entry => { if ((entry.item && entry.id===editor?.itemId) || (entry.draft && entry.id===editor?.row?.id)) return rowEditor('plan'); if(entry.draft){const d=entry.draft;return <tr key={d.id}><td>{d.row.date || '—'}</td><td>{d.row.regions?.join(', ')}</td><td>{d.row.serviceName}<small>Nháp</small></td><td>{d.row.estimatedMinutes ?? '—'}</td><td>{d.row.note}</td><td>{member(d.row.dentistId)}</td><td>{money(d.row.costVnd)}</td><td>—</td><td><Button size="small" disabled={!has('treatment.items.create')} onClick={() => setEditor({ kind:'plan',row:d.row })}>Sửa nháp</Button></td></tr>;}const item=entry.item!;return <tr key={item.id} className={item.displayCompleted ? 'treatment-sheet-row-completed' : undefined}>
        <td>{item.estimatedStart ? date(item.estimatedStart) : '—'}</td><td>{item.region || '—'}</td><td>{item.serviceName}</td><td>{item.estimatedMinutes ?? '—'}</td><td>{item.note || '—'}</td>
        <td>{member(item.responsibleDentistId ?? dossier.dentistId)}<small>{member(item.assistantId)}</small></td>
        <td>{money(Math.round(item.quantity*item.agreedUnitPriceVnd))}</td><td>{item.discount ? money(item.discount.amountVnd) : '—'}</td>
        <td><Dropdown trigger={['click']} menu={{ items: [
          { key: 'perform', label: 'Thực hiện', disabled: !has('treatment.actuals.create') || !canWrite || busy || !!editor, onClick: () => beginTransfer(item) },
          { key: 'complete', label: item.displayCompleted ? 'Bỏ hoàn tất' : 'Hoàn tất', disabled: !has('treatment.items.update') || !canWrite || busy || !!editor, onClick: () => void act(item,'mark') },
          { key: 'copy', label: 'Sao chép', disabled: !has('treatment.items.create') || !canWrite || busy || !!editor || !!copyError, onClick: () => void copyItem(item) },
          { key: 'edit', label: 'Sửa', disabled: !has('treatment.items.update') || !canWrite || busy || !!editor, onClick: () => edit(item) },
          { key: 'delete', label: (() => {
              const linkedPaid = paymentSummary?.dossierId === dossierId && !!activities?.items.some(a => a.itemId === item.id && paymentSummary.paidActivityIds.has(a.id));
              const itemNet = Math.max(0, Math.round(item.quantity * item.agreedUnitPriceVnd) - (item.discount?.amountVnd ?? 0));
              const depositLocked = paymentSummary?.dossierId === dossierId && paymentSummary.advanceReceivedVnd > 0 && (gross - discount - itemNet) < paymentSummary.advanceReceivedVnd;
              return linkedPaid || depositLocked ? 'Xóa (đã thanh toán/trả trước)' : 'Xóa';
            })(), disabled: !has('treatment.items.delete') || !canWrite || busy || !!editor || (paymentSummary?.dossierId === dossierId && (!!activities?.items.some(a => a.itemId === item.id && paymentSummary.paidActivityIds.has(a.id)) || (paymentSummary.advanceReceivedVnd > 0 && (gross - discount - Math.max(0, Math.round(item.quantity * item.agreedUnitPriceVnd) - (item.discount?.amountVnd ?? 0))) < paymentSummary.advanceReceivedVnd))), onClick: () => { setError(undefined); setDeleting(item); } },
        ] }}><button className="treatment-sheet-row-action" aria-label={`Chức năng ${item.serviceName}`}>⋯</button></Dropdown></td>
      </tr>;})}{editor?.kind === 'plan' && !planRows.some(r=>r.id===(editor.itemId ?? editor.row?.id)) && rowEditor('plan')}
      {!items.length && !editor && !drafts.some(d => d.kind === 'Plan') && <tr><td colSpan={9}>Chưa có hạng mục. Nhấn + để thêm.</td></tr>}</tbody></table></div></section>
    <section><div className="treatment-sheet-band"><h3>QUÁ TRÌNH ĐIỀU TRỊ/DỊCH VỤ</h3>
      {paymentSummary?.dossierId === dossierId && (paymentSummary.totalCostVnd > 0 || paymentSummary.advanceReceivedVnd > 0) && <div>
        <span>Tổng chi phí (DV + Labo): {money(paymentSummary.totalCostVnd)}</span>
        <span>Đã trả: {money(paymentSummary.paidVnd)}</span>
        <strong>Còn thu: {money(paymentSummary.dueVnd)}</strong>
        {paymentSummary.advanceReceivedVnd > 0 && <span>Tiền cọc: {money(paymentSummary.advanceReceivedVnd)}</span>}
      </div>}
    </div>
      {activityError && <Alert type="error" message={activityError} action={<Button onClick={refresh}>Thử lại</Button>} />}
      <div className="treatment-sheet-table-scroll"><table className="treatment-sheet-table treatment-sheet-actual-table"><thead><tr><th>Ngày</th><th>Răng</th><th>Điều trị/dịch vụ</th><th>Ghi chú</th><th>Bác sĩ & phụ tá</th><th>Labo</th><th>Chi phí</th><th>Giảm giá</th><th /></tr></thead><tbody>
        {activities?.items.filter(a => a.id !== editor?.activity?.id).map(a => <tr key={a.id}><td>{date(a.performedAt)}</td><td>{a.region || '—'}</td><td>{a.serviceNameSnapshot ?? dossier.items.find(i => i.id === a.itemId)?.serviceName ?? context.services.find(s => s.id === a.serviceId)?.name ?? 'Dịch vụ đã lưu'}</td><td><div className="treatment-sheet-note-input"><span>{a.outcome || '—'}</span>
            <Tooltip title="Chọn vật liệu dùng"><Button className="material-note-trigger" type="text" size="small" icon={<ToolOutlined />} aria-label={`Chọn vật liệu dùng cho ${a.serviceNameSnapshot ?? 'điều trị'}`}
              disabled={!has('treatment.actuals.update') || !canWrite || busy || !!editor} onClick={() => setMaterialFor(a)} /></Tooltip></div></td>
          <td>{member(a.performerId)}<small>{member(a.assistantId)}</small></td><td><div className="treatment-sheet-lab-cell"><span>{(() => { const lab = labOrders.find(o => o.activityId === a.id); return lab ? <>{lab.workName}{lab.dueOn && <small>Hẹn {date(lab.dueOn)}</small>}</> : a.labWorkSnapshot || '—'; })()}</span>
            <Tooltip title="Phiếu labo"><Button className="lab-order-trigger" type="text" size="small" icon={<ExperimentOutlined />} aria-label={`Phiếu labo cho ${a.serviceNameSnapshot ?? 'điều trị'}`}
              disabled={!has('treatment.read') || busy || !!editor} onClick={() => setLabFor(a)} /></Tooltip></div></td><td>{money(Math.round(a.quantity*a.priceSnapshotVnd))}<small>{fees[a.feeStatus] ?? a.feeStatus}</small>{labOrders.find(o => o.activityId === a.id && o.totalFeeVnd > 0) && <small>Phí labo: {money(labOrders.find(o => o.activityId === a.id)!.totalFeeVnd)}</small>}</td><td>{money(a.discountSnapshotVnd ?? 0)}</td>
          <td><div className="treatment-sheet-edit-actions"><Button size="small" title="Sửa" aria-label={`Sửa quá trình ${a.serviceNameSnapshot ?? 'điều trị'}`} disabled={!has('treatment.actuals.update') || !canWrite || busy || !!editor} onClick={() => editActivity(a)}>✎</Button>
            {(() => { const isPaid = paymentSummary?.dossierId === dossierId && paymentSummary.paidActivityIds.has(a.id); return (
            <Button size="small" title={isPaid ? 'Không thể xóa vì mục này đã được thanh toán hoặc trả trước một phần' : 'Xóa'} aria-label={`Xóa quá trình ${a.serviceNameSnapshot ?? 'điều trị'}`} disabled={!has('treatment.actuals.delete') || !canWrite || busy || !!editor || isPaid} onClick={() => { setError(undefined); setDeletingActivity(a); }}>×</Button>
            ); })()}</div></td></tr>)}
        {activities?.total === 0 && <tr><td colSpan={9}>Phiếu chưa có việc điều trị.</td></tr>}
        {!activities && !activityError && <tr><td colSpan={9}><Skeleton active paragraph={{rows:1}} /></td></tr>}
        {drafts.filter(d => d.kind === 'Actual' && d.id !== editor?.row?.id).map(d => <tr key={d.id}><td>{d.row.date || '—'}</td><td>{d.row.regions?.join(', ')}</td><td>{d.row.serviceName}<small>Nháp</small></td><td>{d.row.note}</td><td>{member(d.row.dentistId)}</td><td>{d.row.labWork}</td><td>{money(d.row.costVnd)}</td><td>—</td><td><Button size="small" disabled={!has('treatment.actuals.create')} onClick={() => setEditor({kind:'actual',row:d.row})}>Sửa nháp</Button></td></tr>)}
        {rowEditor('actual')}
      </tbody></table></div><div className="treatment-sheet-actions-bar"><Button className="treatment-sheet-create" aria-label="Thêm quá trình điều trị" disabled={!has('treatment.actuals.create') || !canWrite || !!editor || busy} onClick={() => setEditor({kind:'actual'})}>+ Thêm việc đã làm</Button>
      {canCollect && <Button type="primary" className="treatment-sheet-pay"
        disabled={!canPay} title={!canPay ? 'Chưa có khoản nào có phí trong kế hoạch hoặc quá trình điều trị nên chưa thu tiền được.' : undefined}
        onClick={() => { if (canPay) setPaymentOpen(true); }}>Trả tiền</Button>}
      {(activities?.total ?? 0) > 20 && <Pagination current={page} total={activities?.total} pageSize={20} onChange={setPage} />}</div></section>
    <section className="treatment-sheet-images"><h3 className="treatment-sheet-section-title">HÌNH ẢNH</h3>{has('documents.read') && <PatientImageGallery patientId={patientId} dossierId={dossierId} canUpload={has('documents.upload')} canDelete={has('documents.delete')} />}</section>
    <section className="treatment-sheet-notes"><h3 className="treatment-sheet-minor-heading">GHI CHÚ</h3><Input.TextArea aria-label="Ghi chú hồ sơ" value={note} maxLength={4000} disabled={!has('treatment.dossiers.update') || !canWrite || noteBusy}
      onChange={e => { setNote(e.target.value); noteDirty.current = e.target.value !== noteSaved.current; }} /><Button size="small" loading={noteBusy} disabled={!has('treatment.dossiers.update') || !canWrite || note === noteSaved.current} onClick={() => void saveNote()}>Lưu ghi chú</Button>{noteError && <Alert type="error" message={noteError} />}</section>
    <Modal open={!!deleting} title="Bạn có muốn xóa dòng này không?" okText="Đồng ý" cancelText="Không đồng ý" confirmLoading={busy}
      closable={!busy} cancelButtonProps={{ disabled: busy }} onCancel={() => setDeleting(null)} onOk={() => { if (deleting) void act(deleting,'delete').then(ok => { if (ok) setDeleting(null); }); }}>
      <p>{deleting?.serviceName}</p>{error && <Alert type="error" message={error} />}</Modal>
    <DossierPaymentModal dossierId={dossierId} open={paymentOpen && canPay} onClose={() => setPaymentOpen(false)} onSaved={refresh} />
    {materialFor && <MaterialNotePicker note={materialFor.outcome ?? ''} onCancel={() => { materialKey.current = null; setMaterialFor(null); }}
      onApply={(value, uses) => saveMaterials(materialFor, value, uses)} />}
    {labFor && <LabOrderModal dossierId={dossierId} activityId={labFor.id} serviceName={labFor.serviceNameSnapshot ?? 'điều trị'} canEdit={has('treatment.lab.manage') && canWrite}
      onClose={() => setLabFor(null)} onSaved={() => { setLabFor(null); refresh(); }} />}
    {selectPlan && <ApplyItemPlanModal branchId={dossier.branchId} dossierId={dossierId} version={dossier.version} onReload={reloadSource} onClose={() => setSelectPlan(false)} onApplied={() => { setSelectPlan(false); refresh(); }} />}
    <Modal open={!!deletingActivity} title="Bạn có muốn xóa dòng này không?" okText="Đồng ý" cancelText="Không đồng ý" confirmLoading={busy}
      closable={!busy} cancelButtonProps={{disabled:busy}} onCancel={() => setDeletingActivity(null)} onOk={() => { if (deletingActivity) void deleteActivity(deletingActivity).then(ok => { if (ok) setDeletingActivity(null); }); }}>
      <p>{deletingActivity?.serviceNameSnapshot}</p>{error && <Alert type="error" message={error} />}</Modal>
  </div>;
}

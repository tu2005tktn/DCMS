import { usePermissions } from '../authentication/usePermissions';
import { Alert, Button, Dropdown, Empty, Modal, Select, Skeleton, Typography } from 'antd';
import { useEffect, useRef, useState } from 'react';

import { api, type ApiError } from '../../services/api';
import { useAuth } from '../authentication/AuthContext';
import type { AppointmentOptions, DossierListItem, DossierPage, TreatmentChange, TreatmentDossier } from './types';
import TreatmentSheet from './TreatmentSheet';
import ConsentFormPrintModal from './ConsentFormPrintModal';
import { errorMessage } from '../../services/errors';
import './treatmentSheet.css';


const displayTime = (value: string) => new Intl.DateTimeFormat('vi-VN', {
  dateStyle: 'short', timeStyle: 'short', timeZone: 'Asia/Ho_Chi_Minh',
}).format(new Date(value));

type CreateContext = { dentistId: number; branches: { id: number; name: string }[]; dentists?: { id: number; name: string; branchId: number }[] | null };

export default function DossierList({ patientId, visitId, initialDossierId, sourceVisitVersion, branchId: contextBranchId,
  patientName, patientCode, patientAge }: { patientId: number; visitId?: string; initialDossierId?: string; diagnosis?: string | null;
  branchId?: number; dentistId?: number; sourceVisitVersion?: number; patientName?: string; patientCode?: string; patientAge?: number | null }) {
  const has = usePermissions();
  const auth = useAuth();

  const [page, setPage] = useState<DossierPage | null>(null);
  const [options, setOptions] = useState<AppointmentOptions | null>(null);
  const [optionsError, setOptionsError] = useState<string | null>(null);
  const [error, setError] = useState<ApiError | null>(null);
  const [revision, setRevision] = useState(0);
  const [pageNumber, setPageNumber] = useState(1);
  const [activeId, setActiveId] = useState<string | null>(null);
  const [selected, setSelected] = useState<TreatmentDossier | null>(null);

  const [busy, setBusy] = useState(false);
  const [saveError, setSaveError] = useState<string | null>(null);
  const [deleteTarget, setDeleteTarget] = useState<DossierListItem | null>(null);
  const [deleteError, setDeleteError] = useState<string | null>(null);
  const [deleteBusy, setDeleteBusy] = useState(false);
  const deleteKey = useRef(crypto.randomUUID());
  const [statusError, setStatusError] = useState<{ id: string; message: string } | null>(null);
  const [statusBusyId, setStatusBusyId] = useState<string | null>(null);
  // Cancelling cannot be undone, so it is confirmed first instead of running straight from the status menu.
  const [cancelTarget, setCancelTarget] = useState<DossierListItem | null>(null);
  const [consentId, setConsentId] = useState<string | null>(null);
  // dentists comes only for a non-dentist in an access group, who creates the dossier for a dentist of the branch.
  const [createContext,setCreateContext] = useState<CreateContext | null>(null);
  const [dentistChoice,setDentistChoice] = useState<number>();
  const [branchId,setBranchId] = useState<number>();
  const [unsaved,setUnsaved] = useState(false);
  const [contextRetry,setContextRetry]=useState(0);
  const created = useRef<DossierListItem | null>(null);
  const sending = useRef(false);
  const createPayload = useRef('');
  const createKey = useRef(crypto.randomUUID());

  const canUse = has('treatment.read') && ((auth.user?.accessAssigned || auth.user?.effectiveRoles.includes('Dentist') || auth.user?.effectiveRoles.includes('ClinicOwner')) ?? false);
  const canCreate = has('treatment.dossiers.create');

  useEffect(() => {
    if (!canUse) return;
    let active = true;
    setSelected(null);
    if (!(created.current?.patientId === patientId && pageNumber === 1)) setPage(null);
    setError(null);
    void (async () => {
      try {
        const result = await api<DossierPage>(`/api/patients/${patientId}/dossiers?page=${pageNumber}&pageSize=20`);
        if (!active) return;
        const pinned = created.current?.patientId === patientId ? created.current : null;
        let items = pinned && pageNumber === 1 && !result.items.some(x => x.id === pinned.id) ? [pinned, ...result.items] : result.items;
        if (initialDossierId && pageNumber === 1 && !items.some(x => x.id === initialDossierId)) {
          const target = await api<TreatmentDossier>(`/api/dossiers/${initialDossierId}`).catch(() => null);
          if (!active) return;
          if (target && target.patientId === patientId) items = [target, ...items];
        }
        setPage({ ...result, items });
        setActiveId(current => {
          if (pinned && pageNumber === 1) return pinned.id;
          if (current && items.some(x => x.id === current)) return current;
          if (initialDossierId && items.some(x => x.id === initialDossierId)) return initialDossierId;
          return items[0]?.id ?? null;
        });
      } catch (failure) {
        if (active) setError(failure as ApiError);
      }
    })();
    return () => { active = false; };
  }, [patientId, pageNumber, revision, canUse, initialDossierId]);
  useEffect(() => {
    if (!canUse) return;
    let active = true;
    setOptionsError(null);
    api<AppointmentOptions>('/api/appointments/options')
      .then(value => { if (active) setOptions(value); })
      .catch(failure => { if (active) setOptionsError(errorMessage(failure)); });
    return () => { active = false; };
  }, [canUse, revision]);

  useEffect(() => {
    if (!canUse || !canCreate) { setCreateContext(null); return; } let active=true; setCreateContext(null);
    void api<CreateContext>(`/api/patients/${patientId}/dossiers/create-context`).then(value=>{
      if (active) { setCreateContext(value); setBranchId(previous => value.branches.some(b=>b.id===previous) ? previous : contextBranchId && value.branches.some(b=>b.id===contextBranchId) ? contextBranchId : value.branches.length===1 ? value.branches[0].id : undefined); }
    }).catch(e=>{if(active)setSaveError(e.message);});
    return ()=>{active=false;};
  },[patientId,canUse,canCreate,contextBranchId,contextRetry]);
  async function create() {
    if (sending.current || !branchId) return;
    if (unsaved && !window.confirm('Bỏ các thay đổi chưa lưu để tạo phiếu mới?')) return;
    sending.current=true; setBusy(true); setSaveError(null);
    const body={branchId,...(visitId && sourceVisitVersion ? {sourceVisitId:visitId,expectedSourceVisitVersion:sourceVisitVersion}:{}),...(createContext?.dentists && dentistChoice ? {dentistId:dentistChoice}:{})};
    const payload=JSON.stringify(body); if(createPayload.current!==payload){createPayload.current=payload;createKey.current=crypto.randomUUID();}
    try {
      const result=await api<TreatmentChange>(`/api/patients/${patientId}/dossiers/quick`,{method:'POST',body:JSON.stringify({...body,requestKey:createKey.current})});
      created.current={...result.dossier}; setPage(current=>({items:[created.current!,...(current?.items ?? []).filter(x=>x.id!==result.dossier.id)],total:(current?.total ?? 0)+1,page:1,pageSize:20})); setUnsaved(false);setSelected(result.dossier);setActiveId(result.dossier.id);setPageNumber(1);setRevision(v=>v+1);
      createKey.current=crypto.randomUUID();createPayload.current='';
    } catch(e){setSaveError(errorMessage(e));}finally{sending.current=false;setBusy(false);}
  }
  useEffect(()=>{if(activeId && (created.current?.id===activeId || initialDossierId===activeId) && page?.items.some(x=>x.id===activeId))document.getElementById(`treatment-sheet-${activeId}`)?.scrollIntoView({behavior:'smooth',block:'start'});},[activeId,page,initialDossierId]);
  async function deleteDossier() {
    if (!deleteTarget || deleteBusy) return;
    setDeleteBusy(true); setDeleteError(null);
    try {
      await api<TreatmentChange>(`/api/dossiers/${deleteTarget.id}`, {
        method: 'DELETE', body: JSON.stringify({ expectedVersion: deleteTarget.version,
          requestKey: deleteKey.current }),
      });
      if(created.current?.id===deleteTarget.id)created.current=null;
      setDeleteTarget(null); setSelected(null); setRevision(value => value + 1);
      deleteKey.current = crypto.randomUUID();
    } catch (failure) { setDeleteError(errorMessage(failure)); }
    finally { setDeleteBusy(false); }
  }

  async function changeStatus(item: DossierListItem, completed: boolean) {
    if ((item.state === 'Open' && !completed) || item.state === 'Cancelled' || statusBusyId) return;
    setStatusBusyId(item.id); setStatusError(null);
    try {
      const value = await api<TreatmentDossier>(`/api/dossiers/${item.id}`);
      const payload = completed
        ? { expectedVersion: value.version, outcome: 'CompletedAsAgreed', reason: null, requestKey: crypto.randomUUID() }
        : { expectedVersion: value.version, reason: 'Mở lại phiếu điều trị', requestKey: crypto.randomUUID() };
      await api(`/api/dossiers/${item.id}/${completed ? 'close' : 'reopen'}`, {
        method: 'POST', body: JSON.stringify(payload),
      });
      setRevision(v => v + 1);
    } catch (failure) { setStatusError({ id: item.id, message: errorMessage(failure) }); }
    finally { setStatusBusyId(null); }
  }

  async function cancelDossier(item: DossierListItem) {
    if (item.state === 'Cancelled' || statusBusyId) return;
    setStatusBusyId(item.id); setStatusError(null);
    try {
      const value = await api<TreatmentDossier>(`/api/dossiers/${item.id}`);
      await api(`/api/dossiers/${item.id}/payments/cancel-dossier`, {
        method: 'POST',
        body: JSON.stringify({ requestKey: crypto.randomUUID(), expectedVersion: value.version, reason: 'Hủy phiếu' }),
      });
      setRevision(v => v + 1);
    } catch (failure) {
      setStatusError({ id: item.id, message: errorMessage(failure) });
    } finally {
      setStatusBusyId(null);
    }
  }

  if (!canUse) return <Alert type="info" message="Bạn chưa được cấp quyền xem hồ sơ điều trị." />;
  return <section className="treatment-list treatment-sheets" aria-label="Các phiếu điều trị">
    <div className="treatment-sheets-heading"><div>
      <Typography.Title level={4}>DS PHIẾU ĐIỀU TRỊ/DỊCH VỤ</Typography.Title>
      <Typography.Paragraph>{patientName || 'Bệnh nhân'} (MSKH: {patientCode || `#${patientId}`},
        {' '}{patientAge !== null && patientAge !== undefined ? `${patientAge} tuổi` : 'chưa rõ tuổi'})</Typography.Paragraph>
    </div>
    </div>
    {error && <Alert type="error" showIcon message={error.message}
      action={<Button onClick={() => setRevision(value => value + 1)}>Thử lại</Button>} />
      }{!page ? (error ? null : <Skeleton active />) : page.items.length === 0
        ? <Empty description="Chưa có phiếu điều trị. Bác sĩ có thể tạo phiếu mới cho bệnh nhân này." />
        : <><div className="treatment-list-cards">{page.items.map(item => <article key={item.id}
          className={`treatment-sheet-card${activeId === item.id ? ' is-open' : ''}`}>
          <div className="treatment-sheet-card-top">
            <span className="treatment-sheet-created"><strong>Ngày lập phiếu</strong>{' '}
              {activeId === item.id && selected?.id === item.id ? displayTime(selected.createdAt) : `Phiếu ${item.code}`}</span>
            <div className="treatment-sheet-card-actions">
              <Dropdown trigger={['click']} menu={{ items: [
                { key: 'pending', label: 'Chưa xong', disabled: item.state === 'Cancelled', onClick: () => void changeStatus(item, false) },
                { key: 'complete', label: 'Hoàn tất', disabled: item.state === 'Cancelled', onClick: () => void changeStatus(item, true) },
                { key: 'cancel', label: 'Hủy phiếu', disabled: item.state === 'Cancelled', onClick: () => setCancelTarget(item) },
              ] }}><button type="button"
                className={`treatment-sheet-state ${item.state === 'Completed' ? 'is-complete' : item.state === 'Cancelled' ? 'is-cancelled' : 'is-pending'}`}
                aria-label={`Trạng thái phiếu: ${item.state === 'Completed' ? 'Hoàn tất' : item.state === 'Cancelled' ? 'Hủy phiếu' : item.state === 'Stopped' ? 'Đã ngừng' : 'Chưa xong'}`}
                aria-busy={statusBusyId === item.id} disabled={!has('treatment.dossiers.update') || statusBusyId === item.id}
                title="Chọn trạng thái phiếu">
                {item.state === 'Completed' ? 'Hoàn tất' : item.state === 'Cancelled' ? 'Hủy phiếu' : item.state === 'Stopped' ? 'Đã ngừng' : 'Chưa xong'} <span aria-hidden="true">⌄</span>
              </button></Dropdown>
              <Button disabled={!has('treatment.dossiers.delete')} aria-label={`Xóa phiếu ${item.code}`} onClick={() => {
                setDeleteTarget(item); setDeleteError(null); deleteKey.current = crypto.randomUUID();
              }}>
                <svg viewBox="0 0 16 16" width="12" height="12" fill="none" stroke="currentColor" strokeWidth="1.4" aria-hidden="true">
                  <path d="M3 4h10M6 4V2.5h4V4M5 5.5l.5 8h5l.5-8M7 7v4.5M9 7v4.5" />
                </svg></Button>
              <Dropdown trigger={['click']} menu={{ items: [
                { key: 'sheet', label: 'In phiếu điều trị', disabled: activeId !== item.id || selected?.id !== item.id, onClick: () => window.print() },
                { key: 'consent', label: 'In phiếu đồng ý điều trị', onClick: () => setConsentId(item.id) },
              ] }}><Button aria-label={`In phiếu ${item.code}`} title="In phiếu">
                <svg viewBox="0 0 16 16" width="12" height="12" fill="none" stroke="currentColor" strokeWidth="1.4" aria-hidden="true">
                  <path d="M4 5V2h8v3M4 11H2V6h12v5h-2M4 9h8v5H4zM11.5 7.5h.5" />
                </svg></Button></Dropdown>
              <button type="button" className="treatment-sheet-toggle" aria-label={`${activeId === item.id ? 'Thu gọn' : 'Mở'} phiếu ${item.code}`}
                aria-expanded={activeId === item.id} aria-controls={`treatment-sheet-${item.id}`}
                onClick={() => { setActiveId(value => value === item.id ? null : item.id); setSelected(null); }}>
                {activeId === item.id ? '−' : '+'}
              </button>
            </div>
          </div>
          {statusError?.id === item.id && <Alert type="error" showIcon message={statusError.message}
            action={<Button size="small" onClick={() => setRevision(value => value + 1)}>Tải lại</Button>} />}
          {activeId === item.id && <div id={`treatment-sheet-${item.id}`}>
            <TreatmentSheet patientId={patientId} dossierId={item.id} dossierVersion={item.version} visitId={visitId}
              options={options} onUnsavedChange={setUnsaved} onLoaded={setSelected} />
          </div>}
        </article>)}</div>
        {page.total > page.page * page.pageSize && <Button onClick={() => setPageNumber(value => value + 1)}>Xem thêm phiếu</Button>}
        {page.page > 1 && <Button onClick={() => setPageNumber(value => value - 1)}>Trang trước</Button>}</>}
    <div className="treatment-sheet-create-row">
      <label>Chi nhánh <Select aria-label="Chi nhánh tạo phiếu" style={{minWidth:200}} value={branchId} disabled={busy || !!contextBranchId} placeholder="Chọn chi nhánh" options={createContext?.branches.map(x=>({value:x.id,label:x.name})) ?? []} onChange={value=>{setBranchId(value);setDentistChoice(undefined);}}/></label>
      {createContext?.dentists && <label>Bác sĩ phụ trách <Select aria-label="Bác sĩ phụ trách phiếu" style={{minWidth:200}} allowClear value={dentistChoice} disabled={busy || !branchId}
        placeholder={visitId ? 'Bác sĩ của lượt khám' : 'Chọn bác sĩ'} options={createContext.dentists.filter(x=>x.branchId===branchId).map(x=>({value:x.id,label:x.name}))} onChange={setDentistChoice}/></label>}
      <Button className="treatment-sheet-create" aria-label="Tạo phiếu mới" loading={busy} disabled={!has('treatment.dossiers.create') || !branchId || !createContext?.branches.length || (!!createContext?.dentists && !visitId && !dentistChoice)} onClick={()=>void create()}>+ TẠO PHIẾU MỚI</Button>
      {saveError && <Alert type="error" message={saveError} action={<Button onClick={()=>createContext && branchId ? void create() : setContextRetry(v=>v+1)}>Thử lại</Button>}/>}
      {optionsError && <Alert type="error" message={optionsError}/>}
    </div>
    <Modal open={!!deleteTarget} title={`Xóa phiếu ${deleteTarget?.code ?? ''}?`}
      okText="Xóa phiếu" okButtonProps={{ danger: true, loading: deleteBusy }}
      onOk={() => void deleteDossier()} onCancel={() => { if (!deleteBusy) setDeleteTarget(null); }}>
      <Typography.Paragraph>Chỉ xóa được phiếu còn trống, chưa có kế hoạch hoặc dữ liệu điều trị. Phiếu đã có nghiệp vụ cần dùng quy trình đóng hồ sơ.</Typography.Paragraph>
      {deleteError && <Alert type="error" showIcon message={deleteError} />}
    </Modal>
    <Modal open={!!cancelTarget} title={`Hủy phiếu ${cancelTarget?.code ?? ''}?`}
      okText="Hủy phiếu" cancelText="Không hủy" okButtonProps={{ danger: true }}
      onOk={() => { const target = cancelTarget; setCancelTarget(null); if (target) void cancelDossier(target); }}
      onCancel={() => setCancelTarget(null)}>
      <Typography.Paragraph>Phiếu đã hủy không mở lại được. Các khoản đã thu được giữ nguyên, phần chưa thu sẽ được xóa nợ.</Typography.Paragraph>
    </Modal>
    <ConsentFormPrintModal dossierId={consentId} onClose={() => setConsentId(null)} />
  </section>;
}

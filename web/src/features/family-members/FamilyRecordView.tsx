import { CalendarOutlined, DownloadOutlined, FileTextOutlined, PhoneOutlined } from '@ant-design/icons';
import { Alert, Button, Modal, Spin, Tabs, type TabsProps } from 'antd';
import { useEffect, useRef, useState, type ReactNode } from 'react';
import { ApiError } from '../../services/api';
import { documentTypeLabels, type DocumentType } from '../clinical-documents/types';
import { useCustomerAuth } from '../customer-auth/CustomerAuthContext';
import { BasicTab, date, ImagesTab, PrescriptionsTab, RecordHero, TreatmentTab, VisitsTab, type RecordDossier, type RecordImage,
  type RecordPrescription, type RecordStat, type RecordVisit, type RecordVisitDetail } from '../customer-treatment/recordViews';
import { useFamilyApi } from './types';
import type { RecordHeader, RecordPage } from './recordTypes';
import { errorMessage } from '../../services/errors';

type Examination = Omit<RecordVisit, 'diagnosisSummary'> & RecordVisitDetail['examination'] & { investigations: RecordVisitDetail['investigations'] };
type Treatment = { id: string; code: string; diagnosis: string; state: string; startedOn: string;
  items: { serviceName: string; region?: string; progress: string; quantity: number; unit: string }[];
  performedItems: RecordDossier['performedItems']; payments: RecordDossier['payments']; advanceBalanceVnd: number };
type Prescription = { id: string; prescribedOn: string; prescriberName: string; diagnosis: string | null; advice: string | null;
  items: { medicineName: string; strength: string | null; unit: string; quantity: number; instructions: string }[] };
type RecordFile = { id: string; fileName: string; contentType: string; documentType: string; sourceDate: string; sizeBytes: number };
type Data = { examinations: Examination[]; treatment: Treatment[]; prescriptions: Prescription[]; documents: RecordFile[] };

const toDossier = (item: Treatment): RecordDossier => ({
  dossierId: item.id, code: item.code, state: item.state, diagnosis: item.diagnosis, startedOn: item.startedOn,
  agreedItems: item.items.map((line, index) => ({ id: `${item.id}-${index}`, serviceName: line.serviceName, region: line.region,
    quantity: line.quantity, unit: line.unit, displayCompleted: line.progress === 'Completed' })),
  performedItems: item.performedItems ?? [], payments: item.payments ?? [], advanceBalanceVnd: item.advanceBalanceVnd,
});
const toPrescription = (item: Prescription): RecordPrescription => ({
  id: item.id, prescribedOn: item.prescribedOn, prescriberName: item.prescriberName, diagnosis: item.diagnosis ?? '',
  items: item.items.map((line, index) => ({ id: `${item.id}-${index}`, medicineName: [line.medicineName, line.strength].filter(Boolean).join(' '),
    quantity: line.quantity, unit: line.unit, instructions: line.instructions })),
});

type Props = { memberId: string; header: RecordHeader; reload: number; denied: () => void; status: ReactNode; bookings: ReactNode };

// A granted family record, laid out like the patient's own record. Only the granted scopes are requested and shown.
export default function FamilyRecordView({ memberId, header, reload, denied, status, bookings }: Props) {
  const request = useFamilyApi(); const { state, expire } = useCustomerAuth();
  const [data, setData] = useState<Data | null>(null), [error, setError] = useState(''), [attempt, setAttempt] = useState(0);
  const [tab, setTab] = useState('basic');
  const [preview, setPreview] = useState<{ url: string; name: string } | null>(null), [opening, setOpening] = useState<string | null>(null);
  const deniedRef = useRef(denied); deniedRef.current = denied;
  const fileRequest = useRef<AbortController | null>(null);
  const scopes = header.scopes.join(',');
  useEffect(() => () => { fileRequest.current?.abort(); }, []);
  useEffect(() => () => { if (preview) URL.revokeObjectURL(preview.url); }, [preview]);
  useEffect(() => {
    let active = true; const controller = new AbortController(); setData(null); setError('');
    async function read<T>(scope: string, section: string): Promise<T[]> {
      const items: T[] = [];
      if (!scopes.split(',').includes(scope)) return items;
      for (let page = 1; ; page++) {
        const result = await request<RecordPage<T>>(`/${memberId}/record/${section}?page=${page}&pageSize=50`, { signal: controller.signal });
        items.push(...result.items);
        if (!result.items.length || items.length >= result.total) return items;
      }
    }
    void Promise.all([read<Examination>('Examinations', 'examinations'), read<Treatment>('Treatment', 'treatment'),
      read<Prescription>('Prescriptions', 'prescriptions'), read<RecordFile>('Documents', 'documents')])
      .then(([examinations, treatment, prescriptions, documents]) => { if (active) setData({ examinations, treatment, prescriptions, documents }); })
      .catch(failure => {
        if (!active) return; setError(errorMessage(failure));
        if (failure instanceof ApiError && [403, 404].includes(failure.status)) deniedRef.current();
      });
    return () => { active = false; controller.abort(); };
  }, [memberId, scopes, request, reload, attempt]);

  async function openFile(documentId: string, fileName: string, show: boolean) {
    if (state.status !== 'authenticated' || opening) return;
    const controller = new AbortController(); fileRequest.current = controller;
    setOpening(documentId); setError('');
    try {
      const response = await fetch(`${(import.meta.env.VITE_API_BASE_URL ?? 'http://localhost:5080').replace(/\/$/, '')}/api/me/family-members/${memberId}/record/documents/${documentId}/content`, {
        headers: { Authorization: `Bearer ${state.accessToken}` }, cache: 'no-store', signal: controller.signal,
      });
      if (!response.ok) {
        if (response.status === 401) expire();
        if ([403, 404].includes(response.status)) deniedRef.current();
        throw new Error('Không thể tải tài liệu. Quyền truy cập có thể đã thay đổi, vui lòng tải lại.');
      }
      const blob = await response.blob(); if (controller.signal.aborted) return;
      const url = URL.createObjectURL(blob);
      if (show) { setPreview({ url, name: fileName }); return; }
      try { const anchor = window.document.createElement('a'); anchor.href = url; anchor.download = fileName; anchor.click(); }
      finally { URL.revokeObjectURL(url); }
    } catch (failure) { if (!controller.signal.aborted) setError(errorMessage(failure)); }
    finally { if (!controller.signal.aborted) setOpening(null); }
  }

  const patient = { patientCode: header.patientCode, fullName: header.fullName, birthDate: header.birthDate ?? undefined, gender: header.gender,
    phone: header.phone, address: header.address, guardianName: header.guardianName, guardianRelationship: header.guardianRelationship,
    guardianPhone: header.guardianPhone };
  const images: RecordImage[] = (data?.documents ?? []).filter(item => item.contentType?.startsWith('image/'))
    .map(item => ({ documentId: item.id, fileName: item.fileName, contentType: item.contentType, documentType: item.documentType, sourceDate: item.sourceDate }));
  // Documents that are not pictures (for example PDF) cannot be previewed, so they stay downloadable.
  const files = (data?.documents ?? []).filter(item => !item.contentType?.startsWith('image/'));
  const sections: { scope: string; key: string; label: string; stat: string; count: number; children: () => ReactNode }[] = data ? [
    { scope: 'Examinations', key: 'visits', label: 'Khám', stat: 'Lượt khám', count: data.examinations.length, children: () => <VisitsTab onError={setError}
      visits={data.examinations.map(item => ({ ...item, diagnosisSummary: item.diagnoses.join('; ') || undefined }))}
      loadDetail={async id => {
        const item = data.examinations.find(x => x.visitId === id)!;
        return { examination: { ...item, findings: item.findings ?? [] }, investigations: item.investigations ?? [] };
      }} /> },
    { scope: 'Treatment', key: 'treatment', label: 'Điều trị & Thanh toán', stat: 'Đợt điều trị', count: data.treatment.length,
      children: () => <TreatmentTab dossiers={data.treatment.map(toDossier)} /> },
    { scope: 'Documents', key: 'images', label: 'Hình ảnh', stat: 'Hình ảnh', count: images.length, children: () => <div className="record-list">
      {(images.length > 0 || !files.length) && <ImagesTab images={images} onOpen={item => void openFile(item.documentId, item.fileName, true)} />}
      {files.length > 0 && <section className="record-panel"><h3>Tài liệu khác</h3>
        <ul className="record-rows family-files">{files.map(item => <li key={item.id}>
          <span className="record-row-icon"><FileTextOutlined aria-hidden="true" /></span>
          <div><strong>{item.fileName}</strong><span>{documentTypeLabels[item.documentType as DocumentType] ?? item.documentType} · {date(item.sourceDate)} · {Math.ceil(item.sizeBytes / 1024)} KB</span></div>
          <Button icon={<DownloadOutlined aria-hidden="true" />} loading={opening === item.id} disabled={opening !== null && opening !== item.id}
            onClick={() => void openFile(item.id, item.fileName, false)}>Tải tài liệu</Button>
        </li>)}</ul></section>}
    </div> },
    { scope: 'Prescriptions', key: 'rx', label: 'Đơn thuốc', stat: 'Đơn thuốc', count: data.prescriptions.length,
      children: () => <PrescriptionsTab prescriptions={data.prescriptions.map(toPrescription)} footer={rx => {
        const advice = data.prescriptions.find(x => x.id === rx.id)?.advice;
        return advice ? <div className="record-advice family-rx-advice"><strong>Lời dặn</strong><p>{advice}</p></div> : null;
      }} /> },
  ] : [];
  const granted = sections.filter(section => header.scopes.includes(section.scope));
  const stats: RecordStat[] = granted.map(section => ({ key: section.key, label: section.stat, count: section.count }));
  const tabs: TabsProps['items'] = [{ key: 'basic', label: 'Thông tin cơ bản', children: <BasicTab patient={patient} /> },
    ...granted.map(section => ({ key: section.key, label: section.label, children: section.children() })),
    { key: 'appointments', label: 'Lịch đặt hộ', children: bookings }];

  return <>
    <Modal open={!!preview} title={preview?.name} footer={null} width={800} onCancel={() => setPreview(null)}>
      {preview && <img src={preview.url} alt="Hình ảnh hồ sơ bệnh án" className="record-preview" />}
    </Modal>
    <RecordHero name={header.fullName} stats={stats} tab={tab} onTab={setTab}>
      <p>Mã bệnh nhân: <strong>{header.patientCode}</strong></p>
      {(header.phone || header.birthDate) && <p className="record-contact">
        {header.phone && <span><PhoneOutlined aria-hidden="true" /> {header.phone}</span>}
        {header.birthDate && <span><CalendarOutlined aria-hidden="true" /> {date(header.birthDate)}</span>}
      </p>}
    </RecordHero>
    {status}
    {error && <Alert type="error" showIcon message={error} action={<Button onClick={() => setAttempt(value => value + 1)}>Thử lại</Button>} />}
    {data ? <Tabs activeKey={tab} onChange={setTab} destroyInactiveTabPane items={tabs} />
      : !error && <div className="family-loading" role="status"><Spin /></div>}
  </>;
}

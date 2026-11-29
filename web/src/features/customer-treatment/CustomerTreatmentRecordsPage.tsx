import { CalendarOutlined, PhoneOutlined } from '@ant-design/icons';
import { Alert, Button, Modal, Spin, Tabs, Typography } from 'antd';
import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { ApiError } from '../../services/api';
import { customerApi } from '../../services/customerApi';
import { errorMessage } from '../../services/errors';
import { useCustomerAuth } from '../customer-auth/CustomerAuthContext';
import { BasicTab, date, ImagesTab, PrescriptionsTab, RecordHero, TreatmentTab, VisitsTab, type RecordDossier as Dossier,
  type RecordImage as Document, type RecordPatient as Patient, type RecordPrescription as Prescription, type RecordVisit as Visit,
  type RecordVisitDetail } from './recordViews';

type Data = { patient: Patient; visits: Visit[]; documents: Document[]; prescriptions: Prescription[]; dossiers: Dossier[] };

async function allPages<T>(path: string, token: string): Promise<T[]> {
  const items: T[] = [];
  for (let page = 1; ; page++) {
    const result = await customerApi<{ items: T[]; total: number }>(`${path}?page=${page}&pageSize=50`, {}, token);
    items.push(...result.items);
    if (!result.items.length || items.length >= result.total) return items;
  }
}

export default function CustomerTreatmentRecordsPage() {
  const { state, expire } = useCustomerAuth();
  const token = state.status === 'authenticated' ? state.accessToken : null;
  const [data, setData] = useState<Data | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [unlinked, setUnlinked] = useState(false);
  const [revision, setRevision] = useState(0);
  const [tab, setTab] = useState('basic');
  const [preview, setPreview] = useState<{ url: string; name: string } | null>(null);
  useEffect(() => {
    if (!token) return;
    let active = true;
    setData(null); setError(null); setUnlinked(false);
    void Promise.all([
      customerApi<Patient>('/api/patients/me', {}, token),
      allPages<Visit>('/api/patients/me/visits', token),
      allPages<Document>('/api/patients/me/documents', token),
      customerApi<Prescription[]>('/api/patients/me/prescriptions', {}, token),
      customerApi<Dossier[]>('/api/patients/me/treatment-summary', {}, token),
    ]).then(([patient, visits, documents, prescriptions, dossiers]) => {
      if (active) setData({ patient, visits, documents, prescriptions, dossiers });
    }).catch((failure: unknown) => {
      if (!active) return;
      if (failure instanceof ApiError && failure.status === 401) { expire(); return; }
      const forbidden = failure instanceof ApiError && failure.status === 403;
      setUnlinked(forbidden);
      setError(forbidden ? 'Hãy xác minh liên kết hồ sơ để xem bệnh án.' : errorMessage(failure));
    });
    return () => { active = false; };
  }, [token, revision, expire]);

  async function openDocument(item: Document) {
    if (!token) return;
    try {
      const base = (import.meta.env.VITE_API_BASE_URL ?? 'http://localhost:5080').replace(/\/$/, '');
      const response = await fetch(`${base}/api/patients/me/documents/${encodeURIComponent(item.documentId)}/content`,
        { headers: { Authorization: `Bearer ${token}` }, cache: 'no-store' });
      if (!response.ok) throw new Error('Không mở được hình ảnh.');
      setPreview({ url: URL.createObjectURL(await response.blob()), name: item.fileName });
    } catch (failure) { setError(errorMessage(failure)); }
  }
  function closePreview() { if (preview) URL.revokeObjectURL(preview.url); setPreview(null); }

  const images = data?.documents.filter(item => item.contentType.startsWith('image/')) ?? [];

  return <section className="customer-records">
    <Modal open={!!preview} title={preview?.name} footer={null} width={800} onCancel={closePreview}>
      {preview && <img src={preview.url} alt="Hình ảnh hồ sơ bệnh án" className="record-preview" />}
    </Modal>
    <div className="customer-page-heading">
      <Typography.Title level={2}>Hồ sơ bệnh án</Typography.Title>
      <p>Thông tin khám, điều trị và đơn thuốc phòng khám đã ghi nhận cho bạn.</p>
    </div>
    {error && <Alert className="record-alert" type="error" showIcon message={error}
      description={unlinked ? <Link to="/customer/patient-link">Đến trang Liên kết hồ sơ</Link> : undefined}
      action={<Button onClick={() => setRevision(x => x + 1)}>Thử lại</Button>} />}
    {!error && !data && <div className="record-loading" role="status"><Spin /><span>Đang tải hồ sơ…</span></div>}
    {data && token && <>
      <RecordHero name={data.patient.fullName} tab={tab} onTab={setTab} stats={[
        { key: 'visits', label: 'Lượt khám', count: data.visits.length }, { key: 'treatment', label: 'Đợt điều trị', count: data.dossiers.length },
        { key: 'images', label: 'Hình ảnh', count: images.length }, { key: 'rx', label: 'Đơn thuốc', count: data.prescriptions.length },
      ]}>
        <p>Mã bệnh nhân: <strong>{data.patient.patientCode}</strong></p>
        {(data.patient.phone || data.patient.birthDate) && <p className="record-contact">
          {data.patient.phone && <span><PhoneOutlined aria-hidden="true" /> {data.patient.phone}</span>}
          {data.patient.birthDate && <span><CalendarOutlined aria-hidden="true" /> {date(data.patient.birthDate)}</span>}
        </p>}
      </RecordHero>
      <Tabs activeKey={tab} onChange={setTab} items={[
        { key: 'basic', label: 'Thông tin cơ bản', children: <BasicTab patient={data.patient} /> },
        { key: 'visits', label: 'Khám', children: <VisitsTab visits={data.visits} onError={setError}
          loadDetail={id => customerApi<RecordVisitDetail>(`/api/patients/me/visits/${encodeURIComponent(id)}`, {}, token)} /> },
        { key: 'treatment', label: 'Điều trị & Thanh toán', children: <TreatmentTab dossiers={data.dossiers} /> },
        { key: 'images', label: 'Hình ảnh', children: <ImagesTab images={images} onOpen={item => void openDocument(item)} /> },
        { key: 'rx', label: 'Đơn thuốc', children: <PrescriptionsTab prescriptions={data.prescriptions}
          action={rx => <Link to={`/customer/prescriptions/${rx.id}`}>Xem đơn thuốc →</Link>} /> },
      ]} />
    </>}
  </section>;
}

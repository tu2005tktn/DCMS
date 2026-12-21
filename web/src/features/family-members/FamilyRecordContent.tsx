import { ReloadOutlined } from '@ant-design/icons';
import { Alert, Button, Collapse, Form, Input, Popconfirm, Spin, Tabs, Tag } from 'antd';
import { useEffect, useRef, useState } from 'react';
import { ApiError } from '../../services/api';
import { RecordHero } from '../customer-treatment/recordViews';
import { familyDate, relationshipLabel, useFamilyApi, type FamilyMember } from './types';
import { accessLabels, type FamilyAccess, type FamilyAccessOverview, type RecordHeader } from './recordTypes';
import FamilyBookings from './FamilyRecordSection';
import FamilyRecordView from './FamilyRecordView';
import './familyRecords.css';
import { errorMessage } from '../../services/errors';

export type RecordMember = Pick<FamilyMember, 'id' | 'fullName'> & Partial<Pick<FamilyMember, 'relationship' | 'birthDate'>>;

const accessColors: Record<string, string> = { Verified: 'green', Pending: 'gold', Rejected: 'red' };
const expiry = (value: string) => new Date(value).toLocaleString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh', day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' });

export default function FamilyRecordContent({ member }: { member: RecordMember }) {
  const request = useFamilyApi();
  const [overview, setOverview] = useState<FamilyAccessOverview | null>(null), [header, setHeader] = useState<RecordHeader | null>(null);
  const [error, setError] = useState(''), [busy, setBusy] = useState(true), [saving, setSaving] = useState(false), [revision, setRevision] = useState(0);
  // Only the reload button reloads the record content; the periodic check refreshes the access status alone.
  const [reload, setReload] = useState(0);
  const [patientCode, setPatientCode] = useState(''), [matchingInformation, setMatchingInformation] = useState('');
  const pending = useRef<{ text: string; key: string } | null>(null), sending = useRef(false);
  const base = `/${member.id}`;
  useEffect(() => {
    if (!header) return;
    const timer = window.setTimeout(() => { setHeader(null); setRevision(v => v + 1); }, Math.min(2147483647, Math.max(0, Date.parse(header.expiresAt) - Date.now())));
    return () => window.clearTimeout(timer);
  }, [header?.expiresAt]);
  useEffect(() => {
    const refresh = () => setRevision(v => v + 1);
    window.addEventListener('focus', refresh); const timer = window.setInterval(refresh, 15000);
    return () => { window.removeEventListener('focus', refresh); window.clearInterval(timer); };
  }, []);
  useEffect(() => {
    let active = true; const controller = new AbortController(); setError('');
    void request<FamilyAccessOverview>(`${base}/record-access`, { signal: controller.signal }).then(async value => {
      if (!active) return; setOverview(value);
      if (value.current?.status !== 'Verified') { setHeader(null); return; }
      const record = await request<RecordHeader>(`${base}/record`, { signal: controller.signal });
      if (active) setHeader(record);
    }).catch(failure => { if (active) { setHeader(null); setError(errorMessage(failure)); } }).finally(() => { if (active) setBusy(false); });
    return () => { active = false; controller.abort(); };
  }, [base, request, revision]);
  const denied = () => { setHeader(null); setRevision(v => v + 1); };
  async function mutate(action: 'submit' | 'withdraw', current?: FamilyAccess) {
    if (sending.current) return; sending.current = true; setSaving(true); setError('');
    const payload = action === 'submit' ? { patientCode: patientCode.trim() || null, matchingInformation: matchingInformation.trim() || null } : { expectedVersion: current!.version };
    const text = JSON.stringify({ action, id: current?.id, payload });
    if (pending.current?.text !== text) pending.current = { text, key: crypto.randomUUID() };
    try {
      await request(`${base}/record-access/requests${action === 'withdraw' ? `/${current!.id}/withdraw` : ''}`, { method: 'POST', body: JSON.stringify({ ...payload, requestKey: pending.current.key }) });
      pending.current = null; setHeader(null); setRevision(v => v + 1);
    } catch (failure) { setError(errorMessage(failure)); if (failure instanceof ApiError && [403, 404].includes(failure.status)) denied(); }
    finally { sending.current = false; setSaving(false); }
  }
  const current = overview?.current;
  // Only a request still waiting for the clinic can be taken back here; a granted access is ended by the clinic.
  const canWithdraw = current?.status === 'Pending';
  const about = [member.relationship && relationshipLabel(member.relationship), member.birthDate && `Sinh ngày ${familyDate(member.birthDate)}`].filter(Boolean).join(' · ');
  const bookings = <FamilyBookings memberId={member.id} denied={denied} />;

  const status = <>
    {!busy && overview && <div className="family-status">
      <Tag color={current ? accessColors[current.status] : undefined}>{current ? accessLabels[current.status] : 'Chưa có hồ sơ liên kết'}</Tag>
      {header && <span>{[member.relationship && relationshipLabel(member.relationship), header.branchName, `Có hiệu lực đến ${expiry(header.expiresAt)}`].filter(Boolean).join(' · ')}</span>}
      <Button size="small" icon={<ReloadOutlined aria-hidden="true" />} onClick={() => { setRevision(v => v + 1); setReload(v => v + 1); }}>Tải lại trạng thái</Button>
    </div>}
    {!busy && overview?.canRequest && <Collapse items={[{ key: 'existing-record', label: 'Liên kết hồ sơ đã có tại phòng khám', children: <Form layout="vertical" onFinish={() => void mutate('submit')}>
      <Form.Item label="Mã hồ sơ người thân (nếu biết)" htmlFor="family-access-patient-code"><Input id="family-access-patient-code" maxLength={40} value={patientCode} onChange={e => setPatientCode(e.target.value)} /></Form.Item>
      <Form.Item label="Thông tin giúp phòng khám đối chiếu" htmlFor="family-access-matching"><Input.TextArea id="family-access-matching" maxLength={1000} showCount value={matchingInformation} onChange={e => setMatchingInformation(e.target.value)} /></Form.Item>
      <Button type="primary" htmlType="submit" loading={saving}>Yêu cầu quyền xem hồ sơ</Button>
    </Form> }]} />}
    {error && <Alert type="error" showIcon message={error} action={<Button onClick={() => setRevision(v => v + 1)}>Thử lại</Button>} />}
  </>;

  return <div className="family-view customer-records">
    {header ? <FamilyRecordView key={`${current?.id}:${current?.version}`} memberId={member.id} header={header} reload={reload} denied={denied}
      status={status} bookings={bookings} /> : <>
      <RecordHero name={member.fullName}>{about && <p>{about}</p>}</RecordHero>
      <Alert type="info" showIcon message="Người thân không cần tài khoản Nha khoa Ngọc Khang" description={<>
        Hồ sơ được xem mặc định sau khi phòng khám tiếp nhận đúng người thân từ lịch bạn đặt hộ. Bạn không cần gửi yêu cầu hoặc chờ duyệt riêng cho lịch này.
        {overview && !current && ' Nếu đã có hồ sơ từ trước, bạn có thể yêu cầu phòng khám liên kết bên dưới.'}
      </>} />
      {/* The clinic's note explains a pending or ended request; a granted access needs no notice. */}
      {!busy && current?.publicNote && current.status !== 'Verified' && <Alert type="info" showIcon message={current.publicNote} />}
      {!busy && current?.status === 'Pending' && <Alert type="warning" showIcon message="Yêu cầu đã gửi. Khi người thân đến khám, vui lòng phối hợp với phòng khám để đối chiếu danh tính và xác nhận phạm vi chia sẻ." />}
      {status}
      {busy ? <div className="family-loading"><Spin /></div> : overview && <>
        <Tabs items={[{ key: 'appointments', label: 'Lịch đặt hộ', children: bookings }]} />
        {canWithdraw && <div className="family-manage">
          <Popconfirm title="Rút yêu cầu xác minh?" okText="Xác nhận" cancelText="Hủy" onConfirm={() => mutate('withdraw', current)}>
            <Button type="text" danger loading={saving}>Rút yêu cầu</Button>
          </Popconfirm>
        </div>}
      </>}
    </>}
  </div>;
}

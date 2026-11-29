import { EnvironmentOutlined, UserOutlined } from '@ant-design/icons';
import { Alert, Button, Empty, Pagination, Spin, Tag } from 'antd';
import { useEffect, useRef, useState } from 'react';
import { Link } from 'react-router-dom';
import { ApiError } from '../../services/api';
import { useFamilyApi } from './types';
import type { RecordPage } from './recordTypes';
import { errorMessage } from '../../services/errors';

type Booking = { code: string; startAt: string; status: string; branchName: string; dentistName: string };
const appointmentLabels: Record<string, string> = { Confirmed: 'Đã đặt', CheckedIn: 'Đã đến khám', Queued: 'Chờ khám', ExaminationConfirmed: 'Đã xác nhận phiếu khám', InProgress: 'Đang khám', Completed: 'Đã hoàn thành', Cancelled: 'Đã hủy', NoShow: 'Không đến' };
const appointmentColors: Record<string, string> = { Confirmed: 'blue', CheckedIn: 'cyan', Queued: 'gold', InProgress: 'blue', ExaminationConfirmed: 'cyan', Completed: 'green', NoShow: 'red' };

const clinicParts = (value: string) => Object.fromEntries(new Intl.DateTimeFormat('vi-VN',
  { timeZone: 'Asia/Ho_Chi_Minh', day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit', hourCycle: 'h23' })
  .formatToParts(new Date(value)).map(part => [part.type, part.value]));

// Appointments booked for this relative. They are the booker's own bookings, so no record access is needed.
export default function FamilyBookings({ memberId, denied }: { memberId: string; denied: () => void }) {
  const request = useFamilyApi();
  const [page, setPage] = useState(1), [revision, setRevision] = useState(0), [data, setData] = useState<RecordPage<Booking> | null>(null);
  const [busy, setBusy] = useState(true), [error, setError] = useState('');
  const deniedRef = useRef(denied); deniedRef.current = denied;
  useEffect(() => {
    let active = true; const controller = new AbortController(); setBusy(true); setError(''); setData(null);
    void request<RecordPage<Booking>>(`/${memberId}/appointments?page=${page}&pageSize=10`, { signal: controller.signal }).then(value => { if (active) setData(value); })
      .catch(failure => { if (active) { setError(errorMessage(failure)); if (failure instanceof ApiError && [403, 404].includes(failure.status)) deniedRef.current(); } })
      .finally(() => { if (active) setBusy(false); });
    return () => { active = false; controller.abort(); };
  }, [memberId, request, page, revision]);
  if (busy) return <div className="family-loading"><Spin /></div>;
  const items = data?.items ?? [];
  return <div className="record-list family-bookings">
    {error && <Alert type="error" showIcon message={error} action={<Button onClick={() => setRevision(v => v + 1)}>Thử lại</Button>} />}
    {!error && !items.length && <div className="record-panel record-empty"><Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="Chưa có lịch đặt hộ được liên kết với người thân này." /></div>}
    {items.map(item => {
      const { day, month, year, hour, minute } = clinicParts(item.startAt);
      return <article className="record-panel family-booking" key={item.code}>
        <div className="record-date"><strong>{day}</strong><span>{month}/{year}</span></div>
        <div className="record-visit-info">
          <div className="record-title-row"><h4>{hour}:{minute}</h4><Tag color={appointmentColors[item.status]}>{appointmentLabels[item.status] ?? item.status}</Tag></div>
          <p className="record-muted"><UserOutlined aria-hidden="true" /> {item.dentistName}</p>
          <p className="record-muted"><EnvironmentOutlined aria-hidden="true" /> {item.branchName}</p>
        </div>
        <Link className="family-code" title={item.code} to={`/customer/appointments/${item.code}`}>{item.code}</Link>
      </article>;
    })}
    {!!data && data.total > 10 && <Pagination current={page} pageSize={10} total={data.total} showSizeChanger={false} onChange={setPage} />}
  </div>;
}

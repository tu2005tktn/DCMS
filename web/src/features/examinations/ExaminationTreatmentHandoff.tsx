import { Alert, Button, Spin, notification } from 'antd';
import { useEffect, useRef, useState } from 'react';
import { Link } from 'react-router-dom';
import { api } from '../../services/api';
import type { ExaminationContent } from './types';
import DossierList from '../treatment/DossierList';
import { errorMessage } from '../../services/errors';

type Handoff = { patientId: number; branchId: number; visitId: string; version: number; examinationVersion: number; visitStatus: string; examination: ExaminationContent };
export default function ExaminationTreatmentHandoff({ patientId, visitId, version, patientName, patientCode, patientAge }: {
  patientId: number; visitId: string; version: string | null; patientName?: string; patientCode?: string; patientAge?: number | null }) {
  const [source, setSource] = useState<Handoff>(); const [error, setError] = useState<string>(); const [retry, setRetry] = useState(0);
  const [notify, notifyContext] = notification.useNotification();
  const shownKeyRef = useRef<string | null>(null);

  useEffect(() => {
    let current = true; setSource(undefined); setError(undefined);
    api<Handoff>(`/api/visits/${visitId}/clinical-handoff`).then(value => {
      if (!current) return;
      if (value.patientId !== patientId || value.visitId !== visitId || version && Number(version) !== value.examinationVersion) {
        setError('Nguồn khám đã thay đổi hoặc không khớp bệnh nhân. Mở lại phiếu khám để kiểm tra trước khi chuyển tiếp.'); return;
      }
      setSource(value);
    }).catch(e => { if (current) setError(errorMessage(e)); });
    return () => { current = false; };
  }, [patientId, visitId, version, retry]);

  useEffect(() => {
    if (!source || source.visitStatus !== 'Completed') return;
    const toastKey = `${visitId}:${source.examinationVersion}`;
    if (shownKeyRef.current === toastKey) return;
    shownKeyRef.current = toastKey;
    notify.info({
      key: `exam-handoff-${visitId}`,
      message: `Chuyển từ phiếu khám · phiên bản ${source.examinationVersion}`,
      description: (
        <>
          {source.examination.diagnosis && <div style={{ marginBottom: 4 }}>{source.examination.diagnosis}</div>}
          <Link to={`/visits/${visitId}`}>Xem kết quả khám gốc</Link>
        </>
      ),
      duration: 6,
    });
  }, [source, visitId, notify]);

  const body = error
    ? <Alert type="error" showIcon message={error} description={<Link to={`/visits/${visitId}`}>Mở lại phiếu khám</Link>} action={<Button onClick={() => setRetry(r => r + 1)}>Thử lại</Button>} />
    : !source
      ? <Spin />
      : source.visitStatus !== 'Completed'
        ? <Alert type="info" showIcon message="Cần kết thúc lượt khám trước khi lập kế hoạch điều trị từ phiếu này." description={<Link to={`/visits/${visitId}`}>Về lượt khám</Link>} />
        : (
          <DossierList patientId={patientId} visitId={visitId} sourceVisitVersion={source.version} diagnosis={source.examination.diagnosis} branchId={source.branchId}
            patientName={patientName} patientCode={patientCode} patientAge={patientAge} />
        );

  return <>{notifyContext}{body}</>;
}

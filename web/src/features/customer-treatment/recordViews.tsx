// How a medical record looks in the patient portal, shared by the patient's own record and a family member's record.
import { ExperimentOutlined, FileImageOutlined, MedicineBoxOutlined, UserOutlined } from '@ant-design/icons';
import { Button, Empty, Progress, Tag } from 'antd';
import { useState, type ReactNode } from 'react';
import { documentTypeLabels, type DocumentType } from '../clinical-documents/types';
import { surfaceText } from '../examinations/odontogram';
import { dispositionLabels } from '../examinations/types';
import { genderText } from '../prescriptions/PrescriptionSheet';
import { visitLabels } from '../reception/types';
import './customerRecords.css';
import { errorMessage } from '../../services/errors';

export type RecordPatient = { patientCode: string; fullName: string; birthDate?: string; gender?: string; phone?: string; address?: string;
  guardianName?: string; guardianRelationship?: string; guardianPhone?: string };
export type RecordVisit = { visitId: string; arrivalAt: string; branchName: string; dentistName: string; visitStatus: string; diagnosisSummary?: string };
export type RecordVisitDetail = { examination: { symptoms?: string; diagnoses: string[]; conclusion?: string; advice?: string;
  returnNeed?: string; disposition?: string; referralDestination?: string;
  findings: { tooth?: number; region?: string; condition: string; surfaces?: string[]; diagnoses: string[] }[] };
  investigations: { id: string; name: string; state: string; resultText?: string; interpretation?: string }[] };
export type RecordImage = { documentId: string; fileName: string; contentType: string; documentType?: string; sourceDate: string };
export type RecordPrescription = { id: string; prescribedOn: string; diagnosis: string; prescriberName: string;
  items: { id: string; medicineName: string; quantity: number; unit: string; instructions: string }[] };
export type RecordDossier = { dossierId: string; code: string; state: string; diagnosis: string; startedOn: string;
  agreedItems: { id: string; serviceName: string; region?: string; quantity: number; unit: string; displayCompleted?: boolean }[];
  performedItems: { id: string; performedAt: string; serviceName: string; region?: string; quantity: number; unit: string; outcome?: string }[];
  payments: { id: string; paidOn: string; method: string; totalVnd: number; source?: string }[]; advanceBalanceVnd?: number };

const investigationLabels: Record<string, string> = { Ordered: 'Đã chỉ định', ResultAvailable: 'Đã có kết quả, chờ bác sĩ đọc', Reviewed: 'Bác sĩ đã đọc kết quả' };
const methodLabels: Record<string, string> = { Cash: 'Tiền mặt', Transfer: 'Chuyển khoản', BankTransfer: 'Chuyển khoản' };
const dossierStates: Record<string, { label: string; color: string }> = { Open: { label: 'Đang điều trị', color: 'blue' }, Cancelled: { label: 'Đã hủy', color: 'default' } };
const statusColors: Record<string, string> = { Queued: 'gold', InProgress: 'blue', ExaminationConfirmed: 'cyan', Completed: 'green', Cancelled: 'default' };

const dateParts = (value: string) => Object.fromEntries(new Intl.DateTimeFormat('vi-VN',
  { day: '2-digit', month: '2-digit', year: 'numeric', timeZone: 'Asia/Ho_Chi_Minh' }).formatToParts(new Date(value)).map(p => [p.type, p.value]));
export const date = (value?: string) => { if (!value) return '—'; const p = dateParts(value); return `${p.day}/${p.month}/${p.year}`; };
const money = (value: number) => `${value.toLocaleString('vi-VN')} đ`;
const initials = (name: string) => name.trim().split(/\s+/).slice(-2).map(part => part[0]?.toLocaleUpperCase('vi')).join('');
const place = (name: string, region?: string) => region ? `${name} · ${region}` : name;

export type RecordStat = { key: string; label: string; count: number };

export function RecordHero({ name, children, stats = [], tab, onTab }:
  { name: string; children?: ReactNode; stats?: RecordStat[]; tab?: string; onTab?: (key: string) => void }) {
  return <div className="record-hero">
    <div className="record-identity">
      <span className="record-avatar" aria-hidden="true">{initials(name)}</span>
      <div><h3>{name}</h3>{children}</div>
    </div>
    {stats.length > 0 && <div className="record-stats">{stats.map(({ key, label, count }) =>
      <button type="button" key={key} aria-pressed={tab === key} onClick={() => onTab?.(key)}>
        <strong>{count}</strong><span>{label}</span></button>)}</div>}
  </div>;
}

function Field({ label, children, wide }: { label: string; children: ReactNode; wide?: boolean }) {
  return <div className={wide ? 'record-field wide' : 'record-field'}><dt>{label}</dt><dd>{children || '—'}</dd></div>;
}

function Nothing({ children }: { children: string }) {
  return <div className="record-panel record-empty"><Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={children} /></div>;
}

export function BasicTab({ patient }: { patient: RecordPatient }) {
  return <div className="record-list">
    <section className="record-panel"><h3>Thông tin cá nhân</h3>
      <dl className="record-fields">
        <Field label="Mã bệnh nhân">{patient.patientCode}</Field>
        <Field label="Họ tên">{patient.fullName}</Field>
        <Field label="Ngày sinh">{date(patient.birthDate)}</Field>
        <Field label="Giới tính">{genderText(patient.gender)}</Field>
        <Field label="Số điện thoại">{patient.phone}</Field>
        <Field label="Địa chỉ" wide>{patient.address}</Field>
      </dl>
    </section>
    <section className="record-panel"><h3>Người giám hộ</h3>
      {patient.guardianName ? <dl className="record-fields">
        <Field label="Họ tên">{patient.guardianName}</Field>
        <Field label="Quan hệ">{patient.guardianRelationship}</Field>
        <Field label="Số điện thoại">{patient.guardianPhone}</Field>
      </dl> : <p className="record-muted">Chưa khai báo người giám hộ.</p>}
    </section>
  </div>;
}

function VisitResult({ detail }: { detail: RecordVisitDetail }) {
  const exam = detail.examination;
  // Newer examinations copy the diagnoses into the conclusion; only show it when it adds something.
  const conclusion = exam.conclusion && ![exam.diagnoses.join('; '), exam.diagnoses.join(', ')].includes(exam.conclusion) ? exam.conclusion : '';
  return <div className="record-result">
    {exam.advice && <div className="record-advice"><strong>Lời dặn của bác sĩ</strong><p>{exam.advice}</p></div>}
    <dl className="record-fields">
      {exam.symptoms && <Field label="Triệu chứng" wide>{exam.symptoms}</Field>}
      <Field label="Chẩn đoán" wide>{exam.diagnoses.length ? exam.diagnoses.map(name => <Tag key={name} color="blue">{name}</Tag>) : null}</Field>
      {conclusion && <Field label="Kết luận" wide>{conclusion}</Field>}
      {exam.disposition && <Field label="Hướng xử trí">{dispositionLabels[exam.disposition] ?? exam.disposition}</Field>}
      {exam.returnNeed && <Field label="Tái khám">{exam.returnNeed}</Field>}
      {exam.referralDestination && <Field label="Chuyển khám">{exam.referralDestination}</Field>}
    </dl>
    {exam.findings.length > 0 && <><h4>Kết quả tại răng / vùng</h4>
      <ul className="record-rows">{exam.findings.map((finding, index) => <li key={index}>
        <span className="record-tooth">{finding.tooth ? `Răng ${finding.tooth}` : finding.region || 'Vùng khám'}</span>
        <div><strong>{[...finding.diagnoses, finding.condition].filter(Boolean).join(' · ') || '—'}</strong>
          {!!finding.surfaces?.length && <span>Mặt răng: {surfaceText(finding.surfaces)}</span>}</div>
      </li>)}</ul></>}
    {detail.investigations.length > 0 && <><h4>Cận lâm sàng</h4>
      <ul className="record-rows">{detail.investigations.map(result => <li key={result.id}>
        <span className="record-row-icon"><ExperimentOutlined aria-hidden="true" /></span>
        <div><strong>{result.name}</strong><span>{result.resultText || investigationLabels[result.state] || result.state}</span>
          {result.interpretation && <span>Bác sĩ nhận định: {result.interpretation}</span>}</div>
      </li>)}</ul></>}
  </div>;
}

export function VisitsTab({ visits, loadDetail, onError }:
  { visits: RecordVisit[]; loadDetail: (visitId: string) => Promise<RecordVisitDetail>; onError: (message: string) => void }) {
  const [details, setDetails] = useState<Record<string, RecordVisitDetail>>({});
  const [openIds, setOpenIds] = useState<string[]>([]);
  const [loading, setLoading] = useState<string[]>([]);
  async function toggle(id: string) {
    if (openIds.includes(id)) { setOpenIds(old => old.filter(x => x !== id)); return; }
    if (!details[id]) {
      setLoading(old => [...old, id]);
      try {
        const detail = await loadDetail(id);
        setDetails(old => ({ ...old, [id]: detail }));
      } catch (failure) { onError(errorMessage(failure)); return; }
      finally { setLoading(old => old.filter(x => x !== id)); }
    }
    setOpenIds(old => [...old, id]);
  }
  if (!visits.length) return <Nothing>Chưa có lượt khám</Nothing>;
  return <div className="record-list">{visits.map(visit => {
    const open = openIds.includes(visit.visitId);
    const parts = dateParts(visit.arrivalAt);
    return <article key={visit.visitId} className="record-panel record-visit">
      <div className="record-visit-head">
        <div className="record-date"><strong>{parts.day}</strong><span>{parts.month}/{parts.year}</span></div>
        <div className="record-visit-info">
          <div className="record-title-row"><h3>{visit.branchName}</h3>
            <Tag color={statusColors[visit.visitStatus]}>{visitLabels[visit.visitStatus] ?? visit.visitStatus}</Tag></div>
          <p><UserOutlined aria-hidden="true" /> Bác sĩ {visit.dentistName}</p>
          {visit.diagnosisSummary && <p className="record-diagnosis">Chẩn đoán: {visit.diagnosisSummary}</p>}
        </div>
        <Button loading={loading.includes(visit.visitId)} aria-expanded={open} onClick={() => void toggle(visit.visitId)}>
          {open ? 'Ẩn kết quả khám' : 'Xem kết quả khám'}</Button>
      </div>
      {open && details[visit.visitId] && <VisitResult detail={details[visit.visitId]} />}
    </article>;
  })}</div>;
}

export function TreatmentTab({ dossiers }: { dossiers: RecordDossier[] }) {
  if (!dossiers.length) return <Nothing>Chưa có hồ sơ điều trị đã xác nhận</Nothing>;
  return <div className="record-list">{dossiers.map(dossier => {
    const planned = dossier.agreedItems ?? [];
    const done = planned.filter(item => item.displayCompleted).length;
    const received = (dossier.payments ?? []).reduce((sum, payment) => sum + payment.totalVnd, 0);
    // A deposit counts as paid only once the clinic applies it to a service or lab fee.
    const deposit = dossier.advanceBalanceVnd ?? 0;
    const paid = Math.max(0, received - deposit);
    return <article key={dossier.dossierId} className="record-panel">
      <div className="record-title-row"><h3>{dossier.diagnosis || dossier.code}</h3>
        <Tag color={dossierStates[dossier.state]?.color ?? 'green'}>{dossierStates[dossier.state]?.label ?? 'Đã kết thúc'}</Tag></div>
      <p className="record-muted">{dossier.code} · Bắt đầu {date(dossier.startedOn)}</p>
      {planned.length > 0 && <div className="record-progress">
        <span>Đã hoàn thành {done}/{planned.length} hạng mục</span>
        <Progress percent={Math.round(done / planned.length * 100)} aria-label="Tiến độ điều trị" />
      </div>}

      <h4>Hạng mục bác sĩ đã làm</h4>
      {dossier.performedItems?.length ? <ul className="record-rows">{dossier.performedItems.map(item => <li key={item.id}>
        <span className="record-row-date">{date(item.performedAt)}</span>
        <div><strong>{place(item.serviceName, item.region)}</strong><span>Số lượng: {item.quantity} {item.unit}</span>
          {item.outcome && <span>Kết quả: {item.outcome}</span>}</div>
      </li>)}</ul> : <p className="record-muted">Chưa có hạng mục đã ghi nhận</p>}

      <h4>Kế hoạch đã đồng ý</h4>
      {planned.length ? <ul className="record-rows">{planned.map(item => <li key={item.id}>
        <div><strong>{place(item.serviceName, item.region)}</strong><span>Số lượng: {item.quantity} {item.unit}</span></div>
        <Tag color={item.displayCompleted ? 'green' : 'default'}>{item.displayCompleted ? 'Đã hoàn thành' : 'Chưa hoàn thành'}</Tag>
      </li>)}</ul> : <p className="record-muted">Chưa có hạng mục đã đồng ý</p>}

      <div className="record-title-row"><h4>Thanh toán đã ghi</h4>{received > 0 && <div className="record-totals">
        <span className="record-total">Đã thanh toán: {money(paid)}</span>
        {deposit > 0 && <span className="record-deposit">Tiền cọc còn lại: {money(deposit)}</span>}
      </div>}</div>
      {dossier.payments?.length ? <ul className="record-rows">{dossier.payments.map(payment => <li key={payment.id}>
        <div><strong>{date(payment.paidOn)}</strong>
          <span>{payment.source === 'Advance' ? 'Tiền cọc · ' : ''}{methodLabels[payment.method] ?? payment.method}</span></div>
        <strong className="record-amount">{money(payment.totalVnd)}</strong>
      </li>)}</ul> : <p className="record-muted">Chưa có khoản thanh toán trên phiếu điều trị</p>}
    </article>;
  })}</div>;
}

export function ImagesTab({ images, onOpen }: { images: RecordImage[]; onOpen: (item: RecordImage) => void }) {
  if (!images.length) return <Nothing>Chưa có hình ảnh đã công bố</Nothing>;
  return <div className="record-gallery">{images.map(item => <article key={item.documentId} className="record-panel record-image">
    <span className="record-image-icon"><FileImageOutlined aria-hidden="true" /></span>
    <strong title={item.fileName}>{item.fileName}</strong>
    <span className="record-muted">{documentTypeLabels[item.documentType as DocumentType] ?? 'Hình ảnh'} · {date(item.sourceDate)}</span>
    <Button onClick={() => onOpen(item)}>Xem ảnh</Button>
  </article>)}</div>;
}

export function PrescriptionsTab({ prescriptions, action, footer }: { prescriptions: RecordPrescription[];
  action?: (prescription: RecordPrescription) => ReactNode; footer?: (prescription: RecordPrescription) => ReactNode }) {
  if (!prescriptions.length) return <Nothing>Chưa có đơn thuốc</Nothing>;
  return <div className="record-list">{prescriptions.map(rx => <article key={rx.id} className="record-panel">
    <div className="record-title-row"><h3>{date(rx.prescribedOn)}</h3>{action?.(rx)}</div>
    <p className="record-muted">Bác sĩ {rx.prescriberName}</p>
    {rx.diagnosis && <p className="record-diagnosis">Chẩn đoán: {rx.diagnosis}</p>}
    <ul className="record-rows">{rx.items.map(item => <li key={item.id}>
      <span className="record-row-icon"><MedicineBoxOutlined aria-hidden="true" /></span>
      <div><strong>{item.medicineName}</strong><span>{item.instructions}</span></div>
      <span className="record-quantity">{item.quantity} {item.unit}</span>
    </li>)}</ul>
    {footer?.(rx)}
  </article>)}</div>;
}

import { Alert, Button, Checkbox, Input, Modal, Segmented, Spin, Typography } from 'antd';
import { Fragment, useEffect, useState } from 'react';
import { api, ApiError } from '../../services/api';
import { PatientIdentity, PrintHead, PrintLine, todayParts, vnDate } from '../../components/printSheet';
import { investigationKindLabels, type Investigation } from './types';

// Phiếu chỉ định cận lâm sàng: in các chỉ định của một lượt khám để người bệnh mang đi chụp phim / xét nghiệm.
// Không lưu gì trên hệ thống. Spec: docs/specs/INVESTIGATION-ORDER-FORM.vi.md.
type PrintItem = { id: string; kind: Investigation['kind']; name: string; region: string | null; reason: string;
  requiredForDiagnosis: boolean; state: Investigation['state']; createdAt: string };
type PrintForm = {
  visitId: string; appointmentCode: string | null; arrivalAt: string; visitStatus: string;
  branchName: string; branchAddress: string | null; branchPhone: string | null;
  patientCode: string; patientName: string; birthDate: string | null; gender: string | null;
  patientPhone: string | null; patientAddress: string | null; dentistName: string | null;
  symptoms: string | null; diagnoses: string[]; allergies: string[]; allergyDetail: string | null; items: PrintItem[];
};
const COPIES = ['Liên 1: Lưu tại phòng khám', 'Liên 2: Giao người bệnh / nơi thực hiện'];
const stateLabels: Record<Investigation['state'], string> = { Ordered: 'Chờ kết quả', ResultAvailable: 'Đã có kết quả', Reviewed: 'Bác sĩ đã đọc', Cancelled: 'Đã hủy' };

function Sheet({ f, items, note, copy }: { f: PrintForm; items: PrintItem[]; note: string; copy?: string }) {
  const allergies = [...f.allergies, ...(f.allergyDetail ? [f.allergyDetail] : [])];
  return <section className="print-sheet">
    <PrintHead branchName={f.branchName} branchAddress={f.branchAddress} branchPhone={f.branchPhone}
      refs={[['Lượt khám', f.appointmentCode], ['Mã khách hàng', f.patientCode], ['Ngày khám', vnDate(f.arrivalAt)]]} />
    <div className="print-title">
      <h2>PHIẾU CHỈ ĐỊNH CẬN LÂM SÀNG</h2>
      {copy && <p className="print-copy">{copy}</p>}
    </div>

    <h3>I. Thông tin người bệnh</h3>
    <PatientIdentity name={f.patientName} birthDate={f.birthDate} gender={f.gender} />
    <PrintLine label="Điện thoại" value={f.patientPhone} />
    <PrintLine label="Địa chỉ" value={f.patientAddress} />

    <h3>II. Lâm sàng</h3>
    <PrintLine label="Lý do khám / triệu chứng" value={f.symptoms} />
    <PrintLine label="Chẩn đoán sơ bộ" value={f.diagnoses.length ? f.diagnoses.join('; ') : null} />
    {allergies.length > 0 && <PrintLine label="Dị ứng" value={allergies.join('; ')} />}

    <h3>III. Nội dung chỉ định</h3>
    <table className="print-table">
      <thead><tr><th>STT</th><th>Chỉ định</th><th>Răng / vùng</th><th>Lý do / yêu cầu</th></tr></thead>
      <tbody>{items.map((item, i) => <tr key={item.id}>
        <td>{i + 1}</td>
        <td><strong>{item.name}</strong><br /><small>{investigationKindLabels[item.kind]}</small></td>
        <td>{item.region ?? ''}</td><td>{item.reason}</td>
      </tr>)}</tbody>
    </table>
    {note.trim() && <PrintLine label="Ghi chú" value={note.trim()} />}
    <p className="print-text"><em>Vui lòng mang phiếu này khi thực hiện, và mang kết quả (phim, tệp, bản in) quay lại phòng khám để bác sĩ đọc.</em></p>

    <p className="print-date"><em>{todayParts()}</em></p>
    <div className="print-signs print-signs-right">
      <div><strong>Bác sĩ chỉ định</strong><em>(Ký, ghi rõ họ tên)</em><span className="print-sign-name">{f.dentistName ?? ''}</span></div>
    </div>
  </section>;
}

export default function InvestigationOrderPrintModal({ visitId, open, onClose }: { visitId: string; open: boolean; onClose: () => void }) {
  const [form, setForm] = useState<PrintForm | null>(null);
  const [error, setError] = useState('');
  const [copies, setCopies] = useState(1);
  const [selected, setSelected] = useState<string[]>([]);
  const [note, setNote] = useState('');

  useEffect(() => {
    if (!open) return;
    let active = true;
    setForm(null); setError(''); setNote('');
    api<PrintForm>(`/api/visits/${visitId}/investigations/print-form`)
      .then(value => {
        if (!active) return;
        setForm(value);
        // Orders still waiting for a result are what the patient takes away; others can be ticked by hand.
        setSelected(value.items.filter(item => item.state === 'Ordered').map(item => item.id));
      })
      .catch(reason => { if (active) setError(reason instanceof ApiError ? reason.message : 'Không tải được phiếu chỉ định.'); });
    return () => { active = false; };
  }, [open, visitId]);

  const printable = form?.items.filter(item => item.state !== 'Cancelled') ?? [];
  const items = printable.filter(item => selected.includes(item.id));

  return <Modal open={open} onCancel={onClose} footer={null} width={900} destroyOnClose className="print-sheet-modal" wrapClassName="print-sheet-wrap"
    title={<span className="print-noprint">In phiếu chỉ định cận lâm sàng</span>}>
    <div className="print-toolbar print-noprint">
      <span>Số liên:</span>
      <Segmented value={copies} onChange={value => setCopies(Number(value))} options={[1, 2].map(n => ({ label: `${n} liên`, value: n }))} />
      <Button type="primary" disabled={!items.length} onClick={() => window.print()}>In phiếu chỉ định</Button>
    </div>
    {error && <Alert className="print-noprint" type="error" showIcon message={error} />}
    {!form && !error && <div className="print-loading"><Spin /></div>}
    {form && <>
      {!printable.length && <Alert className="print-noprint" type="info" showIcon message="Lượt khám chưa có chỉ định cận lâm sàng nào còn hiệu lực." />}
      {printable.length > 0 && <div className="print-noprint print-edit-fields print-edit">
        <Typography.Text strong>Chỉ định đưa vào phiếu</Typography.Text>
        <Checkbox.Group value={selected} onChange={values => setSelected(values as string[])}
          options={printable.map(item => ({ value: item.id,
            label: `${item.name}${item.region ? ` · ${item.region}` : ''} (${stateLabels[item.state]})` }))} />
        <label>Ghi chú cho nơi thực hiện (chỉ dùng cho bản in, không lưu)
          <Input.TextArea aria-label="Ghi chú cho nơi thực hiện" value={note} onChange={event => setNote(event.target.value)} autoSize={{ minRows: 1, maxRows: 4 }} maxLength={500} /></label>
      </div>}
      {items.length > 0 && <div className="print-pages">
        {Array.from({ length: copies }, (_, i) => <Fragment key={i}><Sheet f={form} items={items} note={note} copy={copies > 1 ? COPIES[i] : undefined} /></Fragment>)}
      </div>}
    </>}
  </Modal>;
}

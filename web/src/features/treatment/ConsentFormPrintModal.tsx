import { Alert, Button, Collapse, Input, Modal, Segmented, Spin } from 'antd';
import { Fragment, useEffect, useState, type ChangeEvent } from 'react';
import { api, ApiError } from '../../services/api';
import { ageOn, DOTS, PatientIdentity, PrintHead, PrintLine, todayParts } from '../../components/printSheet';
import { money } from './types';

// Phiếu đồng ý điều trị: in từ kế hoạch đã thống nhất của phiếu điều trị. Không lưu gì trên hệ thống;
// bản đã ký được scan và tải lên Tài liệu lâm sàng (loại Phiếu đồng thuận). Spec: docs/specs/TREATMENT-CONSENT-FORM.vi.md.
type ConsentForm = {
  dossierId: string; dossierCode: string; dossierState: string; startedOn: string; diagnosis: string; planVersion: number;
  branchName: string; branchAddress: string | null; branchPhone: string | null;
  patientCode: string; patientName: string; birthDate: string | null; gender: string | null;
  patientPhone: string | null; patientAddress: string | null;
  guardianName: string | null; guardianRelationship: string | null; guardianPhone: string | null;
  medicalHistory: string[]; medicalHistoryOther: string | null; dentistName: string | null;
  items: { order: number; serviceName: string; region: string | null; unit: string; quantity: number;
    unitPriceVnd: number; discountVnd: number; netVnd: number; estimatedStart: string | null }[];
  grossVnd: number; discountVnd: number; netVnd: number; netInWords: string; advanceReceivedVnd: number;
};
type Texts = { risks: string; alternatives: string; deposit: string };

const DEFAULT_TEXTS: Texts = {
  risks: 'Đau, ê buốt, sưng nề, chảy máu hoặc bầm tím sau thủ thuật; phản ứng với thuốc tê; nhiễm trùng; '
    + 'cần điều trị bổ sung hoặc làm lại nếu đáp ứng điều trị không như dự kiến.',
  alternatives: 'Phương án khác (nếu có) và lựa chọn không điều trị đã được bác sĩ giải thích.',
  deposit: 'Tiền đặt cọc (nếu có) được trừ vào chi phí điều trị. Nếu tôi không đến theo lịch hẹn mà không báo trước, '
    + 'phòng khám có thể giữ lại tiền đặt cọc theo chính sách đã được giải thích.',
};
const COPIES = ['Liên 1: Lưu tại phòng khám', 'Liên 2: Giao người bệnh'];
const dots = DOTS;
const qty = (value: number) => new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 2 }).format(value);

function Sheet({ f, texts, copy }: { f: ConsentForm; texts: Texts; copy?: string }) {
  const age = ageOn(f.birthDate);
  const minor = age !== null && age < 18;
  const showGuardian = minor || !!f.guardianName;
  const history = [...f.medicalHistory, ...(f.medicalHistoryOther ? [f.medicalHistoryOther] : [])];
  return <section className="print-sheet">
    <PrintHead branchName={f.branchName} branchAddress={f.branchAddress} branchPhone={f.branchPhone}
      refs={[['Phiếu điều trị', f.dossierCode], ['Mã khách hàng', f.patientCode]]} />
    <div className="print-title">
      <h2>PHIẾU ĐỒNG Ý ĐIỀU TRỊ NHA KHOA</h2>
      {copy && <p className="print-copy">{copy}</p>}
    </div>

    <h3>I. Thông tin người bệnh</h3>
    <PatientIdentity name={f.patientName} birthDate={f.birthDate} gender={f.gender} />
    <PrintLine label="Điện thoại" value={f.patientPhone} />
    <PrintLine label="Địa chỉ" value={f.patientAddress} />
    {showGuardian && <>
      <p className="print-line"><span>Người đại diện hợp pháp{minor ? ' (người bệnh dưới 18 tuổi)' : ''}:</span>{' '}
        {f.guardianName ? <strong>{f.guardianName}</strong> : <span className="print-dots">{dots}</span>}
        {' · '}<span>Quan hệ:</span> {f.guardianRelationship ? <strong>{f.guardianRelationship}</strong> : <span className="print-dots">..............</span>}
        {' · '}<span>Điện thoại:</span> {f.guardianPhone ? <strong>{f.guardianPhone}</strong> : <span className="print-dots">..............</span>}</p>
    </>}

    <h3>II. Tình trạng và chẩn đoán</h3>
    <PrintLine label="Chẩn đoán" value={f.diagnosis || null} />
    <PrintLine label="Tiền sử bệnh đã khai" value={history.length ? history.join('; ') : null} />
    <PrintLine label="Dị ứng, thuốc đang dùng" value={null} />
    <PrintLine label="Bác sĩ điều trị" value={f.dentistName} />

    <h3>III. Kế hoạch điều trị và chi phí dự kiến</h3>
    <table className="print-table">
      <thead><tr><th>STT</th><th>Dịch vụ</th><th>Răng / vùng</th><th className="num">SL</th>
        <th className="num">Đơn giá</th><th className="num">Giảm</th><th className="num">Thành tiền</th></tr></thead>
      <tbody>{f.items.length ? f.items.map(item => <tr key={item.order}>
        <td>{item.order}</td><td>{item.serviceName}</td><td>{item.region ?? ''}</td>
        <td className="num">{qty(item.quantity)} {item.unit}</td><td className="num">{money(item.unitPriceVnd)}</td>
        <td className="num">{item.discountVnd ? money(item.discountVnd) : ''}</td><td className="num">{money(item.netVnd)}</td>
      </tr>) : <tr><td colSpan={7} className="print-empty">{dots}</td></tr>}</tbody>
      <tfoot><tr><td colSpan={6}>Tổng chi phí dự kiến{f.discountVnd ? ` (đã giảm ${money(f.discountVnd)})` : ''}</td>
        <td className="num"><strong>{money(f.netVnd)}</strong></td></tr></tfoot>
    </table>
    <PrintLine label="Bằng chữ" value={f.items.length ? f.netInWords : null} />
    {f.advanceReceivedVnd > 0 && <PrintLine label="Đã đặt cọc" value={money(f.advanceReceivedVnd)} />}

    <h3>IV. Rủi ro, biến chứng có thể gặp và phương án khác</h3>
    <p className="print-text">{texts.risks}</p>
    {texts.alternatives.trim() && <p className="print-text">{texts.alternatives}</p>}

    <h3>V. Cam kết của người bệnh</h3>
    <ol className="print-clauses">
      <li>Tôi đã được bác sĩ giải thích rõ tình trạng răng miệng, phương pháp điều trị, lợi ích, rủi ro, phương án khác và được hỏi lại những điều chưa rõ.</li>
      <li>Chi phí trên là dự kiến theo kế hoạch hiện tại. Nếu cần thay đổi kế hoạch hoặc phát sinh chi phí, phòng khám sẽ thông báo và chỉ thực hiện khi tôi đồng ý.</li>
      <li>Tôi đã khai trung thực tiền sử bệnh, thuốc đang dùng, dị ứng; cam kết làm theo hướng dẫn của bác sĩ và tái khám đúng hẹn.</li>
      {texts.deposit.trim() && <li>{texts.deposit}</li>}
      <li>Tôi có quyền dừng điều trị bất cứ lúc nào; chi phí các phần việc đã thực hiện vẫn được thanh toán theo thỏa thuận.</li>
    </ol>
    <p className="print-text">Sau khi được giải thích, tôi tự nguyện đồng ý điều trị theo kế hoạch trên.</p>

    <p className="print-date"><em>{todayParts()}</em></p>
    <div className="print-signs">
      <div><strong>{showGuardian ? 'Người bệnh / Người đại diện hợp pháp' : 'Người bệnh'}</strong><em>(Ký, ghi rõ họ tên)</em>
        <span className="print-sign-name">{showGuardian ? (f.guardianName ?? '') : f.patientName}</span></div>
      <div><strong>Bác sĩ điều trị</strong><em>(Ký, ghi rõ họ tên)</em><span className="print-sign-name">{f.dentistName ?? ''}</span></div>
    </div>
  </section>;
}

export default function ConsentFormPrintModal({ dossierId, onClose }: { dossierId: string | null; onClose: () => void }) {
  const [form, setForm] = useState<ConsentForm | null>(null);
  const [error, setError] = useState('');
  const [copies, setCopies] = useState(2);
  const [texts, setTexts] = useState<Texts>(DEFAULT_TEXTS);

  useEffect(() => {
    if (!dossierId) return;
    let active = true;
    setForm(null); setError(''); setTexts(DEFAULT_TEXTS);
    api<ConsentForm>(`/api/dossiers/${dossierId}/consent-form`)
      .then(value => { if (active) setForm(value); })
      .catch(reason => { if (active) setError(reason instanceof ApiError ? reason.message : 'Không tải được phiếu đồng ý điều trị.'); });
    return () => { active = false; };
  }, [dossierId]);

  const edit = (key: keyof Texts) => (event: ChangeEvent<HTMLTextAreaElement>) =>
    setTexts(current => ({ ...current, [key]: event.target.value }));

  return <Modal open={!!dossierId} onCancel={onClose} footer={null} width={900} destroyOnClose className="print-sheet-modal" wrapClassName="print-sheet-wrap"
    title={<span className="print-noprint">In phiếu đồng ý điều trị</span>}>
    <div className="print-toolbar print-noprint">
      <span>Số liên:</span>
      <Segmented value={copies} onChange={value => setCopies(Number(value))} options={[1, 2].map(n => ({ label: `${n} liên`, value: n }))} />
      <Button type="primary" disabled={!form || !texts.risks.trim()} onClick={() => window.print()}>In phiếu đồng ý</Button>
    </div>
    {error && <Alert className="print-noprint" type="error" showIcon message={error} />}
    {!form && !error && <div className="print-loading"><Spin /></div>}
    {form && <>
      {form.items.length === 0 && <Alert className="print-noprint" type="warning" showIcon style={{ marginBottom: 12 }}
        message="Phiếu chưa có kế hoạch điều trị đã xác nhận. Bảng dịch vụ sẽ để trống để ghi tay." />}
      {form.dossierState === 'Cancelled' && <Alert className="print-noprint" type="warning" showIcon style={{ marginBottom: 12 }}
        message="Phiếu điều trị này đã hủy." />}
      <Collapse className="print-noprint print-edit" defaultActiveKey={['texts']} items={[{
        key: 'texts', label: 'Nội dung bác sĩ giải thích (chỉ dùng cho bản in, không lưu)',
        children: <div className="print-edit-fields">
          <label>Rủi ro, biến chứng có thể gặp<Input.TextArea aria-label="Rủi ro, biến chứng có thể gặp" value={texts.risks} onChange={edit('risks')} autoSize={{ minRows: 2, maxRows: 6 }} maxLength={2000} status={texts.risks.trim() ? undefined : 'error'} /></label>
          <label>Phương án khác<Input.TextArea aria-label="Phương án khác" value={texts.alternatives} onChange={edit('alternatives')} autoSize={{ minRows: 1, maxRows: 4 }} maxLength={1000} /></label>
          <label>Điều khoản tiền đặt cọc<Input.TextArea aria-label="Điều khoản tiền đặt cọc" value={texts.deposit} onChange={edit('deposit')} autoSize={{ minRows: 1, maxRows: 4 }} maxLength={1000} /></label>
          <p>Sau khi người bệnh ký, scan và tải bản ký lên Tài liệu lâm sàng với loại "Phiếu đồng thuận".</p>
        </div>,
      }]} />
      <div className="print-pages">
        {Array.from({ length: copies }, (_, i) => <Fragment key={i}><Sheet f={form} texts={texts} copy={copies > 1 ? COPIES[i] : undefined} /></Fragment>)}
      </div>
    </>}
  </Modal>;
}

import { Alert, Button, Modal, Segmented, Spin } from 'antd';
import { Fragment, useEffect, useState } from 'react';
import { api, ApiError } from '../../services/api';
import type { ReceiptPrint } from '../system-settings/generalSettings';
import { money } from './types';
import './receiptPrint.css';

// Phiếu thu nội bộ, mẫu gọn cho hộ kinh doanh (Thông tư 152/2025/TT-BTC không ban hành mẫu phiếu thu).
// Spec: docs/specs/INTERNAL-RECEIPT-PRINT.vi.md.
export type ReceiptSummary = {
  paymentId: string; receiptNo: number; receiptCode: string; kind: string; method: string; amountVnd: number;
  paidOn: string; recordedAt: string; collectorName: string | null;
};
type Receipt = ReceiptSummary & {
  amountInWords: string; branchName: string; branchAddress: string | null; branchPhone: string | null;
  patientCode: string; patientName: string; patientAddress: string | null; patientPhone: string | null;
  dossierCode: string; dentistName: string | null; reason: string; note: string | null;
  lines: { description: string; amountVnd: number }[];
  dossierTotalVnd: number | null; paidBeforeVnd: number; settledByThisVnd: number; remainingVnd: number | null;
  patientOutstandingVnd: number | null; print: ReceiptPrint;
};

export const methodLabel = (method: string) => method === 'Transfer' ? 'Chuyển khoản' : 'Tiền mặt';
export const kindLabel = (kind: string) => kind === 'AdvanceReceived' ? 'Nhận trước (cọc)' : 'Thu tiền điều trị';
const COPIES = ['Liên 1: Lưu tại phòng khám', 'Liên 2: Giao người nộp tiền'];
const dots = '......................................................';

function dateParts(value: string) {
  const [y, m, d] = (value.length > 10 ? new Date(value).toLocaleDateString('sv-SE', { timeZone: 'Asia/Ho_Chi_Minh' }) : value).split('-');
  return `Ngày ${d} tháng ${m} năm ${y}`;
}

function Sheet({ r, copy }: { r: Receipt; copy?: string }) {
  const p = r.print;
  // The payment stores no separate payer: the patient is printed only when the clinic chose it as default payer.
  // The collector is the staff account that recorded the payment (actual data, not a default).
  const payer = p.defaultPayerToPatient ? r.patientName : '';
  const collector = r.collectorName ?? '';
  const Line = ({ label, value }: { label: string; value?: string | null }) =>
    <p className="receipt-line"><span>{label}:</span> {value ? <strong>{value}</strong> : <span className="receipt-dots">{dots}</span>}</p>;
  return <section className="receipt-sheet">
    <header className="receipt-head">
      <div className="receipt-unit">
        <p><strong>{r.branchName}</strong></p>
        {r.branchAddress && <p>Địa chỉ: {r.branchAddress}</p>}
        {r.branchPhone && <p>Điện thoại: {r.branchPhone}</p>}
      </div>
      <div className="receipt-book">
        <p>Số: <strong>{p.showReceiptNumber ? r.receiptCode : dots.slice(0, 16)}</strong></p>
        <p><em>{dateParts(r.paidOn)}</em></p>
      </div>
    </header>
    <div className="receipt-title">
      <h2>PHIẾU THU</h2>
      {copy && <p className="receipt-copy">{copy}</p>}
    </div>

    <Line label="Người nộp tiền" value={payer} />
    {p.patientAddress && <Line label="Địa chỉ" value={r.patientAddress} />}
    {p.patientPhone && <Line label="Điện thoại" value={r.patientPhone} />}
    <Line label="Lý do nộp" value={r.reason} />
    <p className="receipt-line"><span>Bệnh nhân:</span> <strong>{r.patientName}</strong> ({r.patientCode})
      {p.dentistAssistant && r.dentistName && <> · <span>Bác sĩ:</span> <strong>{r.dentistName}</strong></>}
      {p.paymentMethod && <> · <span>Hình thức thu:</span> <strong>{methodLabel(r.method)}</strong></>}</p>

    {r.lines.length > 0 && <table className="receipt-table">
      <thead><tr><th>STT</th><th>Nội dung</th><th className="num">Số tiền</th></tr></thead>
      <tbody>{r.lines.map((line, i) => <tr key={i}><td>{i + 1}</td><td>{line.description}</td><td className="num">{money(line.amountVnd)}</td></tr>)}</tbody>
    </table>}

    <p className="receipt-line receipt-amount"><span>Số tiền:</span> <strong>{money(r.amountVnd)}</strong></p>
    <p className="receipt-line"><span>Bằng chữ:</span> <strong><em>{r.amountInWords}</em></strong></p>

    {(p.totalFee || p.previouslyPaid || p.remaining || p.patientTotalOutstanding) && <div className="receipt-balance">
      {p.totalFee && r.dossierTotalVnd !== null && <span>Tổng phí phiếu {r.dossierCode} (đến lần thu này): <strong>{money(r.dossierTotalVnd)}</strong></span>}
      {p.previouslyPaid && <span>Đã thanh toán trước: <strong>{money(r.paidBeforeVnd)}</strong></span>}
      {p.remaining && r.remainingVnd !== null && <span>Còn lại sau lần thu: <strong>{money(r.remainingVnd)}</strong></span>}
      {p.patientTotalOutstanding && r.patientOutstandingVnd !== null && <span>Công nợ bệnh nhân tại thời điểm in ({new Date().toLocaleString('vi-VN')}): <strong>{money(r.patientOutstandingVnd)}</strong></span>}
    </div>}
    {p.paymentNote && r.note && <Line label="Ghi chú" value={r.note} />}

    {p.signatureLines && <div className="receipt-signs">
      {[['Người nộp tiền', payer], ['Người thu tiền', collector]].map(([role, name]) =>
        <div key={role}><strong>{role}</strong><em>(Ký, ghi rõ họ tên)</em><span className="receipt-sign-name">{name}</span></div>)}
    </div>}
    {p.internalUseNote && <p className="receipt-internal">Chứng từ thu nội bộ của phòng khám, không phải hóa đơn.</p>}
  </section>;
}

export default function ReceiptPrintModal({ dossierId, paymentId, onClose }: { dossierId: string; paymentId: string | null; onClose: () => void }) {
  const [receipt, setReceipt] = useState<Receipt | null>(null);
  const [error, setError] = useState('');
  const [copies, setCopies] = useState(1);

  useEffect(() => {
    if (!paymentId) return;
    let active = true;
    setReceipt(null); setError('');
    api<Receipt>(`/api/dossiers/${dossierId}/payments/receipts/${paymentId}`)
      .then(value => { if (active) setReceipt(value); })
      .catch(reason => { if (active) setError(reason instanceof ApiError ? reason.message : 'Không tải được phiếu thu.'); });
    return () => { active = false; };
  }, [dossierId, paymentId]);

  return <Modal open={!!paymentId} onCancel={onClose} footer={null} width={860} destroyOnClose className="receipt-print-modal" wrapClassName="receipt-print-wrap"
    title={<span className="receipt-noprint">In phiếu thu nội bộ</span>}>
    <div className="receipt-toolbar receipt-noprint">
      <span>Số liên:</span>
      <Segmented value={copies} onChange={value => setCopies(Number(value))} options={[1, 2].map(n => ({ label: `${n} liên`, value: n }))} />
      <Button type="primary" disabled={!receipt} onClick={() => window.print()}>In phiếu thu</Button>
    </div>
    {receipt && !receipt.print.signatureLines && <Alert className="receipt-noprint" type="warning" showIcon style={{ marginBottom: 12 }}
      message="Phiếu chưa có chỗ ký của người nộp và người thu tiền. Bật “Dòng ký tên” trong Thiết lập chung › Mẫu in phiếu thu nội bộ." />}
    {error && <Alert className="receipt-noprint" type="error" showIcon message={error} />}
    {!receipt && !error && <div className="receipt-loading"><Spin /></div>}
    {receipt && <div className="receipt-pages">
      {Array.from({ length: copies }, (_, i) => <Fragment key={i}><Sheet r={receipt} copy={copies > 1 ? COPIES[i] : undefined} /></Fragment>)}
    </div>}
  </Modal>;
}

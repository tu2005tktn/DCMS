import { Alert, Button, Input, Modal, QRCode, Segmented, Spin, Tabs } from 'antd';
import { useEffect, useRef, useState } from 'react';
import { api, ApiError } from '../../services/api';
import ReceiptPrintModal, { kindLabel, methodLabel, type ReceiptSummary } from './ReceiptPrintModal';
import { money } from './types';
import './treatmentSheet.css';

type PaymentLine = { activityId: string; performedAt: string; serviceName: string; priceVnd: number; paidVnd: number; dueVnd: number };
type LabFee = { labOrderId: string; activityId: string; workName: string; totalFeeVnd: number; paidVnd: number; dueVnd: number; providerPaidVnd: number; minimum30PercentVnd: number; priorityRemainingVnd: number };
type PaymentContext = {
  dossierId: string; lines: PaymentLine[]; advanceReceivedVnd: number; labFees: LabFee[];
  totalCostVnd: number; labReceivedVnd: number; estimatedTotalVnd?: number; maxAdvanceVnd?: number;
};
type PayOsState = { order: { id: string; purpose: string; amountVnd: number; qrCode: string; bankBin: string; accountNumber: string; accountName: string; expiresAt: string; lines: { activityId: string; amountVnd: number }[]; labLines: { labOrderId: string; amountVnd: number }[] }; status: string; context: PaymentContext };

const formatVndDots = (value: number) => (value > 0 ? Math.trunc(value).toString().replace(/\B(?=(\d{3})+(?!\d))/g, '.') : '');

/** Ô nhập tiền VND thuần số nguyên có dấu chấm tách hàng nghìn (tránh lỗi dấu chấm thập phân của InputNumber). */
function VndInput({ value, max, disabled, ariaLabel, width = '100%', onChange }: {
  value: number; max?: number; disabled?: boolean; ariaLabel: string; width?: number | string;
  onChange: (next: number) => void;
}) {
  // Never lower a typed amount to the maximum: say why it cannot be used (system test 5.3 BUG-04).
  const over = max !== undefined && value > max;
  return <><Input
    aria-label={ariaLabel}
    status={over ? 'error' : undefined}
    inputMode="numeric"
    disabled={disabled}
    placeholder="0"
    style={{ width, minWidth: 120, textAlign: 'right', fontVariantNumeric: 'tabular-nums' }}
    value={formatVndDots(value)}
    onChange={e => {
      const digits = e.target.value.replace(/\D/g, '');
      let num = digits ? parseInt(digits, 10) : 0;
      if (!Number.isFinite(num) || num < 0) num = 0;
      onChange(num);
    }}
  />
  {over && <div className="ant-form-item-explain-error" role="alert">Số tiền không được lớn hơn {money(max!)}.</div>}</>;
}


export default function DossierPaymentModal({ dossierId, open, onClose, onSaved }: {
  dossierId: string; open: boolean; onClose: () => void; onSaved: () => void;
}) {
  const [context, setContext] = useState<PaymentContext | null>(null);
  const [loading, setLoading] = useState(false);
  const [saving, setSaving] = useState(false);
  const [cancellingQr, setCancellingQr] = useState(false);
  const [checkingQr, setCheckingQr] = useState(false);
  const [error, setError] = useState('');
  const [tab, setTab] = useState('due');
  const [amounts, setAmounts] = useState<Record<string, number>>({});
  const [labAmounts, setLabAmounts] = useState<Record<string, number>>({});
  const [advanceAmount, setAdvanceAmount] = useState(0);
  const [method, setMethod] = useState<'Cash' | 'Transfer'>('Cash');
  const [order, setOrder] = useState<PayOsState | null>(null);
  const [receipts, setReceipts] = useState<ReceiptSummary[] | null>(null);
  const [receiptError, setReceiptError] = useState('');
  const [printing, setPrinting] = useState<string | null>(null);
  const pending = useRef<{ signature: string; key: string } | null>(null);
  const onSavedRef = useRef(onSaved);
  onSavedRef.current = onSaved;

  useEffect(() => {
    if (!open) return;
    let active = true;
    setContext(null); setReceipts(null); setPrinting(null); setAmounts({}); setLabAmounts({}); setAdvanceAmount(0); setOrder(null); setTab('due'); setError(''); setLoading(true); pending.current = null;
    api<PaymentContext>(`/api/dossiers/${dossierId}/payments/context`)
      .then(value => {
        if (!active) return;
        setContext(prev => prev ?? value);
        // Nothing has been performed yet: the only possible collection is a deposit.
        if (!value.lines.length && !value.labFees.length) setTab('advance');
      })
      .catch(reason => { if (active) setError(reason instanceof ApiError ? reason.message : 'Không tải được dữ liệu thanh toán.'); })
      .finally(() => { if (active) setLoading(false); });
    Promise.all(['payos-orders', 'advance-payos-orders'].map(kind => api<PayOsState | null>(`/api/dossiers/${dossierId}/payments/${kind}/active`)))
      .then(states => {
        if (!active) return;
        const settled = states.find(s => s && s.status === 'PAID');
        if (settled) {
          setOrder(settled);
          if (settled.context) setContext(settled.context);
          setAmounts({}); setLabAmounts({}); setAdvanceAmount(0);
          onSavedRef.current();
          return;
        }
        const found = states.find(s => s && (s.status === 'PENDING' || s.status === 'PROCESSING')) ?? null;
        setOrder(found);
        if (found) setMethod('Transfer');
      }).catch(() => { /* Context error is displayed separately. */ });
    return () => { active = false; };
  }, [dossierId, open]);

  useEffect(() => {
    if (!open || !context) return;
    let active = true;
    api<ReceiptSummary[]>(`/api/dossiers/${dossierId}/payments/receipts`)
      .then(value => { if (active) { setReceipts(value); setReceiptError(''); } })
      .catch(reason => { if (active) setReceiptError(reason instanceof ApiError ? reason.message : 'Không tải được danh sách phiếu thu.'); });
    return () => { active = false; };
  }, [dossierId, open, context]);

  const checkQrStatus = async (target: PayOsState, manual = false) => {
    if (manual) setCheckingQr(true);
    try {
      const kind = target.order.purpose === 'Advance' ? 'advance-payos-orders' : 'payos-orders';
      const value = await api<PayOsState>(`/api/dossiers/${dossierId}/payments/${kind}/${target.order.id}`);
      if (value.status === 'CANCELLED') { setOrder(null); return; }
      setOrder(value);
      if (value.status === 'PAID') {
        if (value.context) setContext(value.context);
        setAmounts({}); setLabAmounts({}); setAdvanceAmount(0);
        if (target.order.purpose === 'Treatment') setTab('paid');
        onSavedRef.current();
      }
    } catch (reason) {
      setError(reason instanceof ApiError ? reason.message : 'Không kiểm tra được trạng thái payOS.');
    } finally {
      if (manual) setCheckingQr(false);
    }
  };

  const activeOrderId = order?.order.id;
  const activeOrderPurpose = order?.order.purpose;
  const activeOrderStatus = order?.status;
  useEffect(() => {
    if (!open || !activeOrderId || !activeOrderPurpose || (activeOrderStatus !== 'PENDING' && activeOrderStatus !== 'PROCESSING')) return;
    let alive = true;
    const poll = () => {
      const kind = activeOrderPurpose === 'Advance' ? 'advance-payos-orders' : 'payos-orders';
      void api<PayOsState>(`/api/dossiers/${dossierId}/payments/${kind}/${activeOrderId}`)
        .then(value => {
          if (!alive) return;
          if (value.status === 'CANCELLED') { setOrder(null); return; }
          setOrder(value);
          if (value.status === 'PAID') {
            if (value.context) setContext(value.context);
            setAmounts({}); setLabAmounts({}); setAdvanceAmount(0);
            if (activeOrderPurpose === 'Treatment') setTab('paid');
            onSavedRef.current();
          }
        }).catch(reason => {
          if (alive) setError(reason instanceof ApiError ? reason.message : 'Không kiểm tra được trạng thái payOS.');
        });
    };
    const timer = window.setInterval(poll, 2500);
    return () => { alive = false; window.clearInterval(timer); };
  }, [dossierId, open, activeOrderId, activeOrderPurpose, activeOrderStatus]);

  const due = context?.lines.filter(line => line.dueVnd > 0) ?? [];
  const paid = context?.lines.filter(line => line.priceVnd > 0 && line.dueVnd === 0) ?? [];
  const paidLabs = context?.labFees.filter(lab => lab.totalFeeVnd > 0 && lab.dueVnd === 0) ?? [];
  const selected = due.map(line => ({ activityId: line.activityId, amountVnd: amounts[line.activityId] ?? 0 }))
    .filter(line => line.amountVnd > 0);
  const selectedLabs = (context?.labFees ?? []).filter(lab => lab.dueVnd > 0)
    .map(lab => ({ labOrderId: lab.labOrderId, amountVnd: labAmounts[lab.labOrderId] ?? 0 }))
    .filter(lab => lab.amountVnd > 0);
  const total = selected.reduce((sum, line) => sum + line.amountVnd, 0)
    + selectedLabs.reduce((sum, lab) => sum + lab.amountVnd, 0);
  const labFees = context?.labFees.filter(lab => lab.dueVnd > 0) ?? [];
  const labRemaining = labFees.reduce((sum, lab) => sum + lab.priorityRemainingVnd, 0);
  const violatesLabPriority = selected.length > 0 && labFees.some(lab =>
    lab.paidVnd + (labAmounts[lab.labOrderId] ?? 0) < lab.minimum30PercentVnd);
  const exceedsLineDue = due.some(line => (amounts[line.activityId] ?? 0) > line.dueVnd)
    || labFees.some(lab => (labAmounts[lab.labOrderId] ?? 0) > lab.dueVnd);
  const estimatedTotal = context?.estimatedTotalVnd ?? context?.totalCostVnd ?? 0;
  const maxAdvance = context?.maxAdvanceVnd ?? (estimatedTotal > 0
    ? Math.max(0, estimatedTotal - (context?.lines.reduce((s, l) => s + l.paidVnd, 0) ?? 0) - (context?.labFees.reduce((s, l) => s + l.paidVnd, 0) ?? 0) - (context?.advanceReceivedVnd ?? 0))
    : undefined);
  const exceedsAdvanceCap = estimatedTotal > 0 && maxAdvance !== undefined && advanceAmount > maxAdvance;

  const clearActionError = () => { if (context) setError(''); };

  async function cancelPendingQr(): Promise<boolean> {
    if (!order || order.status !== 'PENDING' || cancellingQr) return true;
    setCancellingQr(true); setError('');
    try {
      const kind = order.order.purpose === 'Advance' ? 'advance-payos-orders' : 'payos-orders';
      const result = await api<PayOsState>(`/api/dossiers/${dossierId}/payments/${kind}/${order.order.id}/cancel`, { method: 'POST' });
      if (result.status === 'PAID') {
        setOrder(result);
        setContext(result.context); setAmounts({}); setLabAmounts({}); setAdvanceAmount(0);
        onSaved();
        return false;
      }
      setOrder(null);
      pending.current = null;
      return true;
    } catch (reason) {
      setError(reason instanceof ApiError ? reason.message : 'Không thể hủy mã QR đang chờ. Vui lòng thử lại.');
      return false;
    } finally {
      setCancellingQr(false);
    }
  }

  async function chooseMethod(value: string | number) {
    const next = value as 'Cash' | 'Transfer';
    clearActionError();
    if (next === 'Cash' && order?.status === 'PENDING') {
      const cancelled = await cancelPendingQr();
      if (!cancelled) return;
    }
    setMethod(next);
  }

  async function save() {
    if ((tab === 'advance' ? advanceAmount <= 0 || exceedsAdvanceCap : total <= 0 || violatesLabPriority || exceedsLineDue) || saving || cancellingQr) return;
    setSaving(true); setError('');
    try {
      const signature = JSON.stringify({ tab, method, selected, selectedLabs, advanceAmount });
      if (pending.current?.signature !== signature) pending.current = { signature, key: crypto.randomUUID() };
      const advance = tab === 'advance';
      const transfer = method === 'Transfer';
      const path = transfer ? (advance ? 'advance-payos-orders' : 'payos-orders') : (advance ? 'advances' : '');
      const updated = await api<PaymentContext | PayOsState>(`/api/dossiers/${dossierId}/payments${path ? `/${path}` : ''}`, {
        method: 'POST', headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ requestKey: pending.current.key, paidOn: new Date().toLocaleDateString('sv-SE', { timeZone: 'Asia/Ho_Chi_Minh' }),
          lines: advance ? [] : selected, labLines: advance ? [] : selectedLabs, amountVnd: advance ? advanceAmount : null }),
      });
      pending.current = null;
      if (transfer) { setOrder(updated as PayOsState); }
      else {
        const value = updated as PaymentContext;
        setContext(value); setAmounts({}); setLabAmounts({}); setAdvanceAmount(0);
        if (selected.some(item => value.lines.some(line => line.activityId === item.activityId && line.dueVnd === 0))) setTab('paid');
        onSaved();
      }
    } catch (reason) {
      setError(reason instanceof ApiError ? reason.message : 'Không thể lưu khoản thu. Vui lòng thử lại.');
    } finally { setSaving(false); }
  }

  async function applyAdvance() {
    if (saving || cancellingQr || total <= 0 || violatesLabPriority || exceedsLineDue || total > (context?.advanceReceivedVnd ?? 0)
      || order?.status === 'PENDING') return;
    setSaving(true); setError('');
    try {
      const signature = JSON.stringify({ action: 'AdvanceApplied', selected, selectedLabs });
      if (pending.current?.signature !== signature) pending.current = { signature, key: crypto.randomUUID() };
      const value = await api<PaymentContext>(`/api/dossiers/${dossierId}/payments/advance-allocations`, {
        method: 'POST', headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ requestKey: pending.current.key, lines: selected, labLines: selectedLabs }),
      });
      pending.current = null;
      setContext(value); setAmounts({}); setLabAmounts({});
      if (selected.some(item => value.lines.some(line => line.activityId === item.activityId && line.dueVnd === 0))
        || selectedLabs.some(item => value.labFees.some(lab => lab.labOrderId === item.labOrderId && lab.dueVnd === 0)))
        setTab('paid');
      onSaved();
    } catch (reason) {
      setError(reason instanceof ApiError ? reason.message : 'Không thể dùng cọc để thanh toán. Vui lòng thử lại.');
    } finally { setSaving(false); }
  }

  const columns = (lines: PaymentLine[], editable: boolean) => lines.length ? <div className="dossier-pay-table-scroll"><table className="dossier-pay-table">
    <thead><tr><th>Ngày điều trị</th><th>Dịch vụ</th><th className="num">Chi phí</th><th className="num">Đã trả</th><th className="num">Còn nợ</th>{editable && <th className="num">Thu lần này (₫)</th>}</tr></thead>
    <tbody>{lines.map(line => <tr key={line.activityId}>
      <td>{new Date(line.performedAt).toLocaleDateString('vi-VN')}</td><td className="service">{line.serviceName}</td>
      <td className="num">{money(line.priceVnd)}</td><td className="num paid">{money(line.paidVnd)}</td><td className={line.dueVnd > 0 ? 'num due' : 'num'}>{money(line.dueVnd)}</td>
      {editable && <td className="num"><VndInput ariaLabel={`Số tiền thu cho ${line.serviceName}`} max={line.dueVnd}
        value={amounts[line.activityId] ?? 0} disabled={saving || cancellingQr}
        onChange={value => setAmounts(previous => ({ ...previous, [line.activityId]: value }))} /></td>}
    </tr>)}</tbody></table></div> : <p className="dossier-pay-empty">{editable ? 'Không còn dịch vụ cần thanh toán.' : 'Chưa có dịch vụ đã thanh toán đủ.'}</p>;
  const qrOpen = order?.status === 'PENDING' || order?.status === 'PROCESSING';

  return <Modal open={open} title="Thanh toán phiếu điều trị" onCancel={onClose} width={960} footer={null} destroyOnClose className="dossier-pay-modal">
    <Alert type="info" showIcon style={{ marginBottom: 14 }}
      message="Chứng từ nội bộ: Bảng kê chi phí, khoản thu và QR chuyển khoản chỉ phục vụ theo dõi thanh toán nội bộ phòng khám, không phải hóa đơn điện tử / hóa đơn GTGT và không bao gồm thuế." />
    {error && <Alert type="error" showIcon message={error} />}
    {order && <div className={order.status === 'PAID' ? 'dossier-pay-bill is-paid' : 'dossier-pay-bill'}>
      <div className="dossier-pay-bill-head">
        <h3>Bảng kê &amp; QR chuyển khoản nội bộ ({order.order.purpose === 'Advance' ? 'tiền cọc' : 'dịch vụ điều trị'})</h3>
        {qrOpen && <div className="dossier-pay-bill-actions">
          <Button size="small" loading={checkingQr} onClick={() => { void checkQrStatus(order, true); }}>Kiểm tra thanh toán</Button>
          <Button danger size="small" loading={cancellingQr} onClick={() => { void cancelPendingQr(); }}>Hủy mã QR</Button>
        </div>}
      </div>
      {order.order.purpose === 'Treatment' && <ul>{order.order.lines.map(line => <li key={line.activityId}>
        {context?.lines.find(item => item.activityId === line.activityId)?.serviceName ?? 'Dịch vụ'}: {money(line.amountVnd)}</li>)}</ul>}
      <p className="dossier-pay-bill-total"><strong>Tổng tiền: {money(order.order.amountVnd)}</strong></p>
      <p className={order.status === 'PAID' ? 'dossier-pay-bill-status is-paid' : 'dossier-pay-bill-status'}>Trạng thái: {order.status === 'PAID' ? 'Đã thanh toán thành công' : order.status === 'PROCESSING' ? 'Đang xử lý giao dịch…' : order.status === 'PENDING' ? 'Đang chờ chuyển khoản' : order.status}</p>
      <p className="dossier-pay-note">Phiếu xác nhận chuyển khoản nội bộ (không phải hóa đơn thuế / hóa đơn điện tử).</p>
      {qrOpen && <div className="dossier-pay-qr">
        <QRCode value={order.order.qrCode} size={200} /><div><p>Ngân hàng BIN: {order.order.bankBin}</p><p>Số tài khoản: {order.order.accountNumber}</p><p>Chủ tài khoản: {order.order.accountName}</p>
        <p>Hết hạn: {new Date(order.order.expiresAt).toLocaleString('vi-VN')}</p></div></div>}
    </div>}
    {loading ? <div className="dossier-pay-loading"><Spin /></div> : <Tabs activeKey={tab} onChange={key => { setTab(key); clearActionError(); }} items={[
      { key: 'due', label: `Cần thanh toán (${due.length + labFees.length})`, children: <div className="dossier-pay-pane">
        <p className="dossier-pay-summary"><strong>Tổng chi phí gồm dịch vụ và labo: {money(context?.totalCostVnd ?? 0)}</strong></p>
        {!!labFees.length && <div className="dossier-pay-section"><h4>Phí labo cần thu riêng</h4>
          <div className="dossier-pay-table-scroll"><table className="dossier-pay-table"><thead><tr><th>Phiếu labo</th><th className="num">Chi phí</th><th className="num">Đã thu</th><th className="num">Còn nợ</th><th className="num">Thu lần này (₫)</th></tr></thead>
          <tbody>{labFees.map(lab => <tr key={lab.labOrderId}><td className="service">{lab.workName}</td><td className="num">{money(lab.totalFeeVnd)}</td>
            <td className="num paid">{money(lab.paidVnd)}</td><td className="num due">{money(lab.dueVnd)}</td><td className="num"><VndInput max={lab.dueVnd}
            ariaLabel={`Số tiền thu cho labo ${lab.workName}`} value={labAmounts[lab.labOrderId] ?? 0} disabled={saving || cancellingQr}
            onChange={value => setLabAmounts(previous => ({ ...previous, [lab.labOrderId]: value }))} /></td></tr>)}</tbody></table></div>
          {labRemaining > 0 && <p className="dossier-pay-note">Trước khi thu dịch vụ, cần thu tối thiểu {money(labRemaining)} phí labo. Tiền thu labo không tính vào doanh thu.</p>}
        </div>}
        {columns(due, true)}{violatesLabPriority && <Alert type="warning" showIcon message="Cần thu đủ ít nhất 30% phí labo trước khi thu dịch vụ." />}
        {exceedsLineDue && <Alert type="error" showIcon message="Số tiền thu không được vượt quá số tiền còn nợ của từng hạng mục." />}
        <div className="dossier-pay-footer">
        <strong>Phân bổ lần này: {money(total)}</strong>
        <span>Số dư cọc: {money(context?.advanceReceivedVnd ?? 0)}</span>
        <Button loading={saving} disabled={total <= 0 || total > (context?.advanceReceivedVnd ?? 0) || violatesLabPriority || exceedsLineDue || order?.status === 'PENDING' || cancellingQr}
          onClick={() => void applyAdvance()}>Dùng cọc</Button>
        <Segmented value={method} disabled={saving || cancellingQr} onChange={value => void chooseMethod(value)} options={[{ label: 'Tiền mặt', value: 'Cash' }, { label: 'Chuyển khoản', value: 'Transfer' }]} />
        <Button type="primary" loading={saving || cancellingQr} disabled={total <= 0 || violatesLabPriority || exceedsLineDue || order?.status === 'PENDING'} onClick={() => void save()}>{method === 'Cash' ? 'Xác nhận thu tiền mặt' : 'Tạo QR & xem bảng kê'}</Button>
      </div></div> },
      { key: 'paid', label: `Lịch sử dịch vụ đã thanh toán (${paid.length + paidLabs.length})`, children: <div className="dossier-pay-pane">{columns(paid, false)}{paidLabs.length > 0 && <div className="dossier-pay-section"><h4>Phí labo đã thanh toán</h4><ul className="dossier-pay-paid-labs">{paidLabs.map(lab => <li key={lab.labOrderId}><span>{lab.workName}:</span> <strong>{money(lab.paidVnd)}</strong></li>)}</ul></div>}</div> },
      { key: 'receipts', label: `Phiếu thu (${receipts?.length ?? 0})`, children: <div className="dossier-pay-pane">
        {receiptError && <Alert type="error" showIcon message={receiptError} />}
        {receipts && !receipts.length && <p className="dossier-pay-empty">Chưa có phiếu thu. Mỗi lần thu tiền mặt, chuyển khoản đã xác nhận hoặc nhận cọc sẽ có một phiếu thu đánh số liên tục theo chi nhánh.</p>}
        {!!receipts?.length && <div className="dossier-pay-table-scroll"><table className="receipt-list">
          <thead><tr><th>Số phiếu</th><th>Ngày thu</th><th>Loại</th><th>Hình thức</th><th>Người lập</th><th className="num">Số tiền</th><th /></tr></thead>
          <tbody>{receipts.map(item => <tr key={item.paymentId}>
            <td><strong>{item.receiptCode}</strong></td><td>{new Date(`${item.paidOn}T00:00:00`).toLocaleDateString('vi-VN')}</td>
            <td>{kindLabel(item.kind)}</td><td>{methodLabel(item.method)}</td><td>{item.collectorName ?? '—'}</td>
            <td className="num">{money(item.amountVnd)}</td>
            <td><Button size="small" onClick={() => setPrinting(item.paymentId)}>In phiếu thu</Button></td>
          </tr>)}</tbody></table></div>}
      </div> },
      { key: 'advance', label: 'Nhận trước (cọc)', children: <div className="dossier-pay-pane"><p className="dossier-pay-advance-balance"><span>Số dư cọc có thể dùng: <strong>{money(context?.advanceReceivedVnd ?? 0)}</strong>. Để dùng cọc, chọn số tiền cho từng dịch vụ hoặc labo tại tab Cần thanh toán rồi bấm Dùng cọc.</span></p>
        {estimatedTotal > 0 && <p className="dossier-pay-note">Tổng dự toán phiếu: <strong>{money(estimatedTotal)}</strong> · Có thể nhận cọc thêm tối đa: <strong>{money(maxAdvance ?? 0)}</strong>.</p>}
        {!!labFees.length && <p className="dossier-pay-note">Khoản nhận trước mới sẽ ưu tiên thu riêng tối đa {money(labRemaining)} phí labo; phần còn lại ghi là tiền cọc.</p>}
        {exceedsAdvanceCap && <Alert type="error" showIcon message={`Số tiền cọc không được vượt quá tổng dự toán còn lại (${money(maxAdvance ?? 0)}).`} />}
        <div className="dossier-pay-advance">
          <VndInput ariaLabel="Số tiền cọc" max={estimatedTotal > 0 ? maxAdvance : undefined} width={200}
            value={advanceAmount} disabled={saving || cancellingQr} onChange={setAdvanceAmount} />
          <Segmented value={method} disabled={saving || cancellingQr} onChange={value => void chooseMethod(value)} options={[{ label: 'Tiền mặt', value: 'Cash' }, { label: 'Chuyển khoản', value: 'Transfer' }]} />
          <Button type="primary" loading={saving || cancellingQr} disabled={advanceAmount <= 0 || exceedsAdvanceCap || (estimatedTotal > 0 && (maxAdvance ?? 0) <= 0) || order?.status === 'PENDING'} onClick={() => void save()}>{method === 'Cash' ? 'Ghi nhận tiền cọc' : 'Tạo QR cọc'}</Button>
        </div></div> },
    ]} />}
    <ReceiptPrintModal dossierId={dossierId} paymentId={printing} onClose={() => setPrinting(null)} />
  </Modal>;
}

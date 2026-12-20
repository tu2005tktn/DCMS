import { Alert, Button, Input, Modal, QRCode, Segmented, Spin, Tabs } from 'antd';
import { useEffect, useRef, useState } from 'react';
import { api, ApiError } from '../../services/api';
import EInvoicePanel from './EInvoicePanel';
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
  return <Input
    aria-label={ariaLabel}
    inputMode="numeric"
    disabled={disabled}
    placeholder="0"
    style={{ width, minWidth: 120, textAlign: 'right', fontVariantNumeric: 'tabular-nums' }}
    value={formatVndDots(value)}
    onChange={e => {
      const digits = e.target.value.replace(/\D/g, '');
      let num = digits ? parseInt(digits, 10) : 0;
      if (!Number.isFinite(num) || num < 0) num = 0;
      if (max !== undefined && num > max) num = max;
      onChange(num);
    }}
  />;
}

/** Splits the entered amounts, in order, into the part the deposit covers and the part still to collect. */
function takeDeposit<T extends { amountVnd: number }>(items: T[], deposit: number) {
  const used: T[] = [];
  const rest: T[] = [];
  let left = deposit;
  for (const item of items) {
    const part = Math.min(left, item.amountVnd);
    if (part > 0) used.push({ ...item, amountVnd: part });
    if (item.amountVnd > part) rest.push({ ...item, amountVnd: item.amountVnd - part });
    left -= part;
  }
  return { used, rest, left };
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
  const [receiptCount, setReceiptCount] = useState(0);
  const pending = useRef<{ signature: string; key: string } | null>(null);
  const onSavedRef = useRef(onSaved);
  onSavedRef.current = onSaved;

  useEffect(() => {
    if (!open) return;
    let active = true;
    setContext(null); setReceiptCount(0); setAmounts({}); setLabAmounts({}); setAdvanceAmount(0); setOrder(null); setTab('due'); setError(''); setLoading(true); pending.current = null;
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
  const deposit = context?.advanceReceivedVnd ?? 0;
  const fromDeposit = Math.min(total, deposit);
  const toCollect = total - fromDeposit;
  const qrOpen = order?.status === 'PENDING' || order?.status === 'PROCESSING';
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

  const requestKey = (signature: string) => {
    if (pending.current?.signature !== signature) pending.current = { signature, key: crypto.randomUUID() };
    return pending.current.key;
  };

  async function save() {
    const advance = tab === 'advance';
    if ((advance ? advanceAmount <= 0 || exceedsAdvanceCap : total <= 0 || violatesLabPriority || exceedsLineDue) || saving || cancellingQr || qrOpen) return;
    setSaving(true); setError('');
    try {
      let lines = selected;
      let labLines = selectedLabs;
      if (!advance && fromDeposit > 0) {
        // The deposit is used first, on lab fees and then services, so that the 30% lab rule still holds.
        const labSplit = takeDeposit(selectedLabs, fromDeposit);
        const lineSplit = takeDeposit(selected, labSplit.left);
        const value = await api<PaymentContext>(`/api/dossiers/${dossierId}/payments/advance-allocations`, {
          method: 'POST', headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({
            requestKey: requestKey(JSON.stringify({ action: 'AdvanceApplied', lines: lineSplit.used, labLines: labSplit.used })),
            lines: lineSplit.used, labLines: labSplit.used,
          }),
        });
        pending.current = null;
        lines = lineSplit.rest; labLines = labSplit.rest;
        // Keep only the uncovered part on screen: if collecting it fails, a retry does not use the deposit again.
        setContext(value);
        setAmounts(Object.fromEntries(lines.map(line => [line.activityId, line.amountVnd])));
        setLabAmounts(Object.fromEntries(labLines.map(lab => [lab.labOrderId, lab.amountVnd])));
        onSaved();
        if (!lines.length && !labLines.length) { showPaidTab(value); return; }
      }
      const transfer = method === 'Transfer';
      const path = transfer ? (advance ? 'advance-payos-orders' : 'payos-orders') : (advance ? 'advances' : '');
      const updated = await api<PaymentContext | PayOsState>(`/api/dossiers/${dossierId}/payments${path ? `/${path}` : ''}`, {
        method: 'POST', headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          requestKey: requestKey(JSON.stringify(advance ? { tab, method, advanceAmount } : { tab, method, lines, labLines })),
          paidOn: new Date().toLocaleDateString('sv-SE', { timeZone: 'Asia/Ho_Chi_Minh' }),
          lines: advance ? [] : lines, labLines: advance ? [] : labLines, amountVnd: advance ? advanceAmount : null }),
      });
      pending.current = null;
      if (transfer) { setOrder(updated as PayOsState); }
      else {
        const value = updated as PaymentContext;
        setContext(value); setAmounts({}); setLabAmounts({}); setAdvanceAmount(0);
        if (!advance) showPaidTab(value);
        onSaved();
      }
    } catch (reason) {
      setError(reason instanceof ApiError ? reason.message : 'Không thể lưu khoản thu. Vui lòng thử lại.');
    } finally { setSaving(false); }
  }

  /** Opens the paid list when this collection settled at least one service or lab fee in full. */
  function showPaidTab(value: PaymentContext) {
    if (selected.some(item => value.lines.some(line => line.activityId === item.activityId && line.dueVnd === 0))
      || selectedLabs.some(item => value.labFees.some(lab => lab.labOrderId === item.labOrderId && lab.dueVnd === 0)))
      setTab('paid');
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

  return <Modal open={open} title="Thanh toán phiếu điều trị" onCancel={onClose} width={960} footer={null} destroyOnClose className="dossier-pay-modal">
    <Alert type="info" showIcon style={{ marginBottom: 14 }}
      message="Bảng kê chi phí, khoản thu và QR chuyển khoản phục vụ theo dõi thanh toán nội bộ phòng khám. Hóa đơn điện tử của từng khoản thu được xuất ở tab Hóa đơn." />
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
        {deposit > 0 && <span>Trừ cọc: {money(fromDeposit)} (đang có {money(deposit)}) · Thu thêm: <strong>{money(toCollect)}</strong></span>}
        <Segmented value={method} disabled={saving || cancellingQr || (total > 0 && toCollect === 0)} onChange={value => void chooseMethod(value)} options={[{ label: 'Tiền mặt', value: 'Cash' }, { label: 'Chuyển khoản', value: 'Transfer' }]} />
        <Button type="primary" loading={saving || cancellingQr} disabled={total <= 0 || violatesLabPriority || exceedsLineDue || qrOpen} onClick={() => void save()}>
          {total > 0 && toCollect === 0 ? 'Thanh toán bằng tiền cọc'
            : `${fromDeposit > 0 ? 'Trừ cọc & ' : ''}${method === 'Cash' ? (fromDeposit > 0 ? 'thu tiền mặt' : 'Xác nhận thu tiền mặt') : (fromDeposit > 0 ? 'tạo QR' : 'Tạo QR & xem bảng kê')}`}
        </Button>
      </div></div> },
      { key: 'paid', label: `Lịch sử dịch vụ đã thanh toán (${paid.length + paidLabs.length})`, children: <div className="dossier-pay-pane">{columns(paid, false)}{paidLabs.length > 0 && <div className="dossier-pay-section"><h4>Phí labo đã thanh toán</h4><ul className="dossier-pay-paid-labs">{paidLabs.map(lab => <li key={lab.labOrderId}><span>{lab.workName}:</span> <strong>{money(lab.paidVnd)}</strong></li>)}</ul></div>}</div> },
      // Hóa đơn điện tử SePay thay phiếu thu nội bộ (phiếu thu vẫn dùng khi máy chủ chưa cấu hình SePay).
      { key: 'receipts', label: `Hóa đơn (${receiptCount})`, forceRender: true, children: <div className="dossier-pay-pane">
        {open && context && <EInvoicePanel dossierId={dossierId} reloadKey={context} onCount={setReceiptCount} />}
      </div> },
      { key: 'advance', label: 'Nhận trước (cọc)', children: <div className="dossier-pay-pane"><p className="dossier-pay-advance-balance"><span>Số dư cọc có thể dùng: <strong>{money(context?.advanceReceivedVnd ?? 0)}</strong>. Khi thu tiền ở tab Cần thanh toán, tiền cọc luôn được trừ trước, khách chỉ trả thêm phần còn thiếu.</span></p>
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
  </Modal>;
}

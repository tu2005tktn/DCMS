import { Alert, Button, Checkbox, Form, Input, Modal, Spin, Tag, Tooltip } from 'antd';
import { useCallback, useEffect, useRef, useState } from 'react';
import { api, apiBlob, ApiError } from '../../services/api';
import ReceiptPrintModal, { kindLabel, methodLabel } from './ReceiptPrintModal';
import { money } from './types';
import './receiptPrint.css';

// Hóa đơn điện tử (SePay) thay cho phiếu thu nội bộ (Nghị định 254/2026 Điều 9, theo cách kế toán phòng khám chốt):
//   thu tiền điều trị → hóa đơn khi thu; nhận cọc → phiếu thu nội bộ, chỉ phần tự bù 30% labo được xuất hóa đơn;
//   dùng cọc cho dịch vụ/labo → hóa đơn ghi đúng tên dịch vụ; bỏ cọc → thu nhập khác, không xuất hóa đơn.
// Khi máy chủ chưa cấu hình SePay (enabled = false) vẫn in phiếu thu nội bộ như cũ.
// Spec: docs/specs/E-INVOICE-SEPAY.vi.md.
type InvoiceStatus = 'Pending' | 'Issued' | 'Failed' | 'Unknown';
export type EInvoiceEntry = {
  paymentId: string; receiptCode: string | null; kind: string; method: string | null; amountVnd: number; invoiceAmountVnd: number; paidOn: string;
  collectorName: string | null; status: InvoiceStatus | null; invoiceSeries: string | null; invoiceNumber: string | null;
  issuedOn: string | null; buyerName: string | null; message: string | null; requestedAt: string | null;
};
type EInvoiceList = { enabled: boolean; buyer: { name: string; address: string | null; phone: string | null }; items: EInvoiceEntry[] };
type BuyerForm = { buyerName: string; company: boolean; legalName?: string; taxCode?: string; address?: string; email?: string };

const POLL_MS = 4000;
const POLL_LIMIT_MS = 3 * 60_000;
const day = (value: string) => new Date(`${value}T00:00:00`).toLocaleDateString('vi-VN');
const KIND: Record<string, string> = { AdvanceApplied: 'Dùng cọc', AdvanceForfeited: 'Bỏ cọc' };
const kindText = (item: EInvoiceEntry) => KIND[item.kind] ?? kindLabel(item.kind);
const methodText = (item: EInvoiceEntry) =>
  item.kind === 'AdvanceApplied' ? 'Cấn trừ cọc' : item.method ? methodLabel(item.method) : '—';
const noInvoiceText = (item: EInvoiceEntry) =>
  item.kind === 'AdvanceForfeited' ? 'Thu nhập khác, không xuất hóa đơn' : 'Đặt cọc: chỉ phiếu thu nội bộ';

function StatusTag({ item }: { item: EInvoiceEntry }) {
  if (item.invoiceAmountVnd <= 0) return <Tag>{noInvoiceText(item)}</Tag>;
  switch (item.status) {
    case 'Issued': return <Tag color="green">Số {item.invoiceNumber ?? '—'} · {item.invoiceSeries}</Tag>;
    case 'Pending': return <Tag color="processing" icon={<Spin size="small" style={{ marginRight: 6 }} />}>Đang phát hành</Tag>;
    case 'Failed': return <Tooltip title={item.message}><Tag color="red">Lỗi, chưa có hóa đơn</Tag></Tooltip>;
    case 'Unknown': return <Tooltip title={item.message}><Tag color="orange">Chưa rõ kết quả</Tag></Tooltip>;
    default: return <Tag>Chưa xuất</Tag>;
  }
}

export default function EInvoicePanel({ dossierId, reloadKey, onCount }: {
  dossierId: string; reloadKey: unknown; onCount: (count: number) => void;
}) {
  const [list, setList] = useState<EInvoiceList | null>(null);
  const [error, setError] = useState('');
  const [issuing, setIssuing] = useState<EInvoiceEntry | null>(null);
  const [submitting, setSubmitting] = useState(false);
  const [formError, setFormError] = useState('');
  const [printing, setPrinting] = useState<string | null>(null);
  const [viewer, setViewer] = useState<{ entry: EInvoiceEntry; url: string | null; error: string } | null>(null);
  const [form] = Form.useForm<BuyerForm>();
  const company = Form.useWatch('company', form);
  const pollStarted = useRef<number | null>(null);
  const onCountRef = useRef(onCount);
  onCountRef.current = onCount;

  const replace = useCallback((entry: EInvoiceEntry) =>
    setList(prev => prev && { ...prev, items: prev.items.map(x => x.paymentId === entry.paymentId ? entry : x) }), []);

  useEffect(() => {
    let active = true;
    api<EInvoiceList>(`/api/dossiers/${dossierId}/payments/einvoices`)
      .then(value => { if (active) { setList(value); setError(''); onCountRef.current(value.items.length); } })
      .catch(reason => { if (active) setError(reason instanceof ApiError ? reason.message : 'Không tải được danh sách hóa đơn.'); });
    return () => { active = false; };
  }, [dossierId, reloadKey]);

  // SePay issues asynchronously: refresh the pending rows for a few minutes; the server worker keeps checking after that.
  const pendingIds = list?.items.filter(x => x.status === 'Pending').map(x => x.paymentId).join(',') ?? '';
  useEffect(() => {
    if (!pendingIds) { pollStarted.current = null; return; }
    pollStarted.current ??= Date.now();
    if (Date.now() - pollStarted.current > POLL_LIMIT_MS) return;
    const timer = window.setTimeout(() => {
      void Promise.all(pendingIds.split(',').map(id =>
        api<EInvoiceEntry>(`/api/dossiers/${dossierId}/payments/einvoices/${id}/refresh`, { method: 'POST' }).then(replace).catch(() => undefined)))
        .then(() => setList(prev => prev && { ...prev }));
    }, POLL_MS);
    return () => window.clearTimeout(timer);
  }, [dossierId, pendingIds, list, replace]);

  useEffect(() => () => { if (viewer?.url) URL.revokeObjectURL(viewer.url); }, [viewer?.url]);

  const openIssue = (entry: EInvoiceEntry) => {
    setFormError('');
    form.setFieldsValue({ buyerName: list?.buyer.name ?? '', company: false, legalName: '', taxCode: '', address: list?.buyer.address ?? '', email: '' });
    setIssuing(entry);
  };

  const issue = async (values: BuyerForm) => {
    if (!issuing) return;
    setSubmitting(true); setFormError('');
    try {
      const entry = await api<EInvoiceEntry>(`/api/dossiers/${dossierId}/payments/einvoices/${issuing.paymentId}`, {
        method: 'POST', headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          buyerName: values.buyerName, address: values.address || null, email: values.email || null,
          legalName: values.company ? values.legalName || null : null, taxCode: values.company ? values.taxCode || null : null,
        }),
      });
      pollStarted.current = null;
      replace(entry);
      setIssuing(null);
    } catch (reason) {
      setFormError(reason instanceof ApiError ? reason.message : 'Không xuất được hóa đơn.');
    } finally { setSubmitting(false); }
  };

  const view = async (entry: EInvoiceEntry) => {
    setViewer({ entry, url: null, error: '' });
    try {
      const blob = await apiBlob(`/api/dossiers/${dossierId}/payments/einvoices/${entry.paymentId}/pdf`);
      setViewer(prev => prev?.entry.paymentId === entry.paymentId ? { entry, url: URL.createObjectURL(blob), error: '' } : prev);
    } catch (reason) {
      setViewer(prev => prev && { ...prev, error: reason instanceof ApiError ? reason.message : 'Không tải được hóa đơn.' });
    }
  };

  const download = () => {
    if (!viewer?.url) return;
    const a = document.createElement('a');
    a.href = viewer.url;
    a.download = `HD_${viewer.entry.invoiceSeries ?? ''}_${viewer.entry.invoiceNumber ?? viewer.entry.receiptCode ?? viewer.entry.paymentId}.pdf`;
    a.click();
  };

  const invoiceAction = (item: EInvoiceEntry) => {
    if (!list?.enabled || item.invoiceAmountVnd <= 0) return null;
    if (item.status === 'Issued') return <Button size="small" type="primary" ghost onClick={() => void view(item)}>Xem hóa đơn</Button>;
    if (item.status === null) return <Button size="small" type="primary" onClick={() => openIssue(item)}>Xuất hóa đơn</Button>;
    if (item.status === 'Failed') return <Button size="small" danger onClick={() => openIssue(item)}>Xuất lại</Button>;
    return null;
  };
  // Every receipted payment keeps its internal receipt (phiếu thu nội bộ): the only document of a deposit, and what a
  // patient who takes no invoice gets (NĐ 254/2026 Điều 9 khoản 4 điểm m). Deposit uses and forfeits have no receipt.
  const actions = (item: EInvoiceEntry) => <div className="einvoice-actions">
    {item.receiptCode && <Button size="small" onClick={() => setPrinting(item.paymentId)}>In phiếu thu</Button>}
    {invoiceAction(item)}
  </div>;

  return <>
    {error && <Alert type="error" showIcon message={error} />}
    {list && !list.enabled && <Alert type="info" showIcon style={{ marginBottom: 12 }}
      message="Máy chủ chưa cấu hình hóa đơn điện tử SePay nên đang dùng phiếu thu nội bộ." />}
    {list?.items.some(x => x.status === 'Unknown') && <Alert type="warning" showIcon style={{ marginBottom: 12 }}
      message="Có hóa đơn SePay chưa xác nhận được kết quả với nhà cung cấp. Không xuất lại; liên hệ SePay kèm số phiếu thu để kiểm tra." />}
    {list && !list.items.length && <p className="dossier-pay-empty">Chưa có khoản thu nào. Thu tiền điều trị và dùng cọc cho dịch vụ được xuất hóa đơn; nhận cọc chỉ lập phiếu thu nội bộ (trừ phần tự bù 30% labo).</p>}
    {!list && !error && <div className="receipt-loading"><Spin /></div>}
    {!!list?.items.length && <div className="dossier-pay-table-scroll"><table className="receipt-list">
      <thead><tr><th>Số phiếu</th><th>Ngày thu</th><th>Loại</th><th>Hình thức</th><th className="num">Số tiền</th>
        {list.enabled && <th>Hóa đơn điện tử</th>}<th /></tr></thead>
      <tbody>{list.items.map(item => <tr key={item.paymentId}>
        <td><strong>{item.receiptCode ?? '—'}</strong></td><td>{day(item.paidOn)}</td>
        <td>{kindText(item)}</td><td>{methodText(item)}</td>
        <td className="num">{money(item.amountVnd)}
          {list.enabled && item.invoiceAmountVnd > 0 && item.invoiceAmountVnd !== item.amountVnd
            && <div className="einvoice-buyer">Xuất hóa đơn (labo): {money(item.invoiceAmountVnd)}</div>}</td>
        {list.enabled && <td><StatusTag item={item} />{item.buyerName && item.status && <div className="einvoice-buyer">{item.buyerName}</div>}</td>}
        <td>{actions(item)}</td>
      </tr>)}</tbody></table></div>}

    <Modal open={!!issuing} title={`Xuất hóa đơn điện tử · ${issuing?.receiptCode ?? `dùng cọc ${issuing ? day(issuing.paidOn) : ''}`}`} onCancel={() => setIssuing(null)}
      okText="Xuất hóa đơn" cancelText="Hủy" confirmLoading={submitting} onOk={() => form.submit()} destroyOnClose>
      {issuing && <p>Số tiền trên hóa đơn: <strong>{money(issuing.invoiceAmountVnd)}</strong> · {kindText(issuing)} · {methodText(issuing)}.
        Dịch vụ nha khoa thuộc diện không chịu thuế GTGT. Hóa đơn đã phát hành không sửa được tại đây.</p>}
      {formError && <Alert type="error" showIcon message={formError} style={{ marginBottom: 12 }} />}
      <Form form={form} layout="vertical" onFinish={values => void issue(values)} requiredMark="optional">
        <Form.Item name="buyerName" label="Tên người mua" rules={[{ required: true, whitespace: true, message: 'Vui lòng nhập tên người mua.' }, { max: 200 }]}>
          <Input />
        </Form.Item>
        <Form.Item name="company" valuePropName="checked"><Checkbox>Xuất cho đơn vị (công ty) có mã số thuế</Checkbox></Form.Item>
        {company && <>
          <Form.Item name="legalName" label="Tên đơn vị" rules={[{ required: true, whitespace: true, message: 'Vui lòng nhập tên đơn vị.' }, { max: 400 }]}><Input /></Form.Item>
          <Form.Item name="taxCode" label="Mã số thuế" rules={[{ required: true, message: 'Vui lòng nhập mã số thuế.' },
            { pattern: /^\d{10}(-\d{3})?$/, message: 'Mã số thuế gồm 10 chữ số, hoặc 10 chữ số kèm -XXX.' }]}><Input inputMode="numeric" /></Form.Item>
        </>}
        <Form.Item name="address" label="Địa chỉ" rules={[{ required: !!company, whitespace: true, message: 'Hóa đơn cho đơn vị cần có địa chỉ.' }, { max: 400 }]}><Input /></Form.Item>
        <Form.Item name="email" label="Email nhận hóa đơn" rules={[{ type: 'email', message: 'Email không hợp lệ.' }, { max: 200 }]}><Input /></Form.Item>
      </Form>
    </Modal>

    <Modal open={!!viewer} width="min(960px, calc(100vw - 24px))" className="einvoice-modal" transitionName="" footer={null} onCancel={() => setViewer(null)} destroyOnClose
      title={viewer && <div className="einvoice-title">
        <span>{`Hóa đơn số ${viewer.entry.invoiceNumber ?? '—'} · ký hiệu ${viewer.entry.invoiceSeries ?? ''}`}</span>
        {viewer.url && <Button type="primary" onClick={download}>Tải PDF</Button>}
      </div>}>
      {viewer?.error && <Alert type="error" showIcon message={viewer.error} />}
      {viewer && !viewer.url && !viewer.error && <div className="receipt-loading"><Spin /></div>}
      {/* view=FitH: the page fills the frame's width. The modal opens without animation, as the browser's PDF viewer
          measures the frame while loading and would keep a zoom taken from a half-opened modal. */}
      {viewer?.url && <iframe className="einvoice-frame" src={`${viewer.url}#view=FitH&navpanes=0`} title="Hóa đơn điện tử" />}
    </Modal>

    <ReceiptPrintModal dossierId={dossierId} paymentId={printing} onClose={() => setPrinting(null)} />
  </>;
}

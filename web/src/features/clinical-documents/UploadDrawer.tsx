import { Alert, Button, Collapse, Drawer, Form, Input, Modal, Progress, Select, Space, Table, Tag, Typography, Upload } from 'antd';
import { useEffect, useRef, useState } from 'react';
import { ApiError } from '../../services/api';
import { documentsApi } from './documents.api';
import {
  documentTypeLabels, fileStateColors, fileStateLabels, formatBytes, newRequestKey, sourceLabels,
  type DocumentConstraints, type DocumentItem, type DocumentSource, type DocumentType, type PatientDocumentContexts,
} from './types';

export type UploadContext = { visitId?: string; dossierId?: string; investigationId?: string; investigationLabel?: string; documentType?: DocumentType; consentVersion?: string };
type Row = {
  key: string; file: File; requestKey: string; status: 'ready' | 'uploading' | 'done' | 'failed' | 'invalid';
  progress: number; error?: string; result?: DocumentItem; previewUrl?: string;
};
type Values = { documentType: DocumentType; source: DocumentSource; sourceDate: string; description?: string; visitId?: string; dossierId?: string };

const today = () => new Date(Date.now() + 7 * 3_600_000).toISOString().slice(0, 10);
const extensionTypes: Record<string, string> = { jpg: 'image/jpeg', jpeg: 'image/jpeg', png: 'image/png', pdf: 'application/pdf' };
const isImageFile = (file: File) => file.type.startsWith('image/') || /\.(jpe?g|png)$/i.test(file.name);

// Early client checks only; the server decides on content signature and validation.
function clientError(file: File, c: DocumentConstraints) {
  const extensionType = extensionTypes[file.name.split('.').pop()?.toLowerCase() ?? ''];
  if (!extensionType || !c.contentTypes.includes(file.type || extensionType)) return 'Chỉ nhận JPEG, PNG hoặc PDF.';
  if (file.size > c.maxBytes) return `Tệp vượt quá ${formatBytes(c.maxBytes)}.`;
  if (file.size === 0) return 'Tệp rỗng.';
  return undefined;
}

function revokeRowUrls(rows: Row[]) {
  for (const r of rows) {
    if (r.previewUrl) URL.revokeObjectURL(r.previewUrl);
  }
}

// S20 upload form: auto-uploads selected files with prefilled context/metadata and previews Ready files immediately.
// Every file is its own request with its own requestKey, progress and result, so one failure never marks the others
// as failed and a retry after a lost connection cannot create a duplicate.
export default function UploadDrawer({ open, patientId, contexts, initialContext, constraints, onClose, onUploaded, onViewDocument, lockedVisitId }: {
  open: boolean; patientId: number; contexts: PatientDocumentContexts | null; initialContext: UploadContext;
  constraints: DocumentConstraints; onClose: () => void; onUploaded: () => void;
  onViewDocument?: (documentId: string) => void; lockedVisitId?: string;
}) {
  const [form] = Form.useForm<Values>();
  const [modal, modalContext] = Modal.useModal();
  const [rows, setRows] = useState<Row[]>([]);
  const rowsRef = useRef<Row[]>([]);
  const [selectionError, setSelectionError] = useState<string | null>(null);
  const [busyCount, setBusyCount] = useState(0);
  const [previewKey, setPreviewKey] = useState<string | null>(null);
  const aborts = useRef(new Map<string, AbortController>());

  const defaultVisitId = lockedVisitId
    ?? initialContext.visitId
    ?? contexts?.visits.find(v => v.acceptsUpload)?.id
    ?? contexts?.visits[0]?.id;

  function applyRows(updater: (previous: Row[]) => Row[]) {
    setRows(previous => {
      const next = updater(previous);
      rowsRef.current = next;
      return next;
    });
  }

  useEffect(() => {
    if (!open) {
      revokeRowUrls(rowsRef.current);
      rowsRef.current = [];
      setRows([]);
      setPreviewKey(null);
      return;
    }
    revokeRowUrls(rowsRef.current);
    rowsRef.current = [];
    form.resetFields();
    form.setFieldsValue({
      documentType: initialContext.documentType ?? 'XRay',
      source: 'Clinic',
      sourceDate: today(),
      visitId: defaultVisitId,
      dossierId: initialContext.dossierId,
      description: '',
    });
    setRows([]);
    setSelectionError(null);
    setPreviewKey(null);
  }, [open]);

  useEffect(() => {
    if (!open || !defaultVisitId) return;
    if (!form.getFieldValue('visitId')) {
      form.setFieldValue('visitId', defaultVisitId);
    }
  }, [open, contexts, lockedVisitId, initialContext.visitId, defaultVisitId, form]);

  useEffect(() => () => {
    aborts.current.forEach(c => c.abort());
    revokeRowUrls(rowsRef.current);
  }, []);

  const readyRows = rows.filter(r => r.status === 'ready');
  const failedRows = rows.filter(r => r.status === 'failed');
  const pending = rows.filter(r => r.status === 'ready' || r.status === 'failed');
  const uploading = busyCount > 0 || rows.some(r => r.status === 'uploading');
  const done = rows.filter(r => r.status === 'done').length;
  const failed = failedRows.length;
  const hasPendingScan = rows.some(r => r.result?.fileState === 'PendingScan');
  const previewRow = rows.find(r => r.key === previewKey && r.status === 'done' && r.result?.fileState === 'Ready' && r.previewUrl);

  const updateRow = (key: string, patch: Partial<Row>) =>
    applyRows(previous => previous.map(r => r.key === key ? { ...r, ...patch } : r));

  function removeRow(row: Row) {
    if (row.previewUrl) URL.revokeObjectURL(row.previewUrl);
    if (previewKey === row.key) setPreviewKey(null);
    applyRows(previous => previous.filter(x => x.key !== row.key));
  }

  async function send(row: Row, values: Values): Promise<boolean> {
    const controller = new AbortController();
    aborts.current.set(row.key, controller);
    updateRow(row.key, { status: 'uploading', progress: 0, error: undefined });
    try {
      const result = await documentsApi.upload({
        patientId,
        visitId: lockedVisitId ?? values.visitId ?? null,
        dossierId: values.dossierId ?? null,
        investigationId: initialContext.investigationId ?? null,
        consentVersion: initialContext.consentVersion ?? null,
        documentType: values.documentType ?? initialContext.documentType ?? 'XRay',
        source: values.source ?? 'Clinic',
        sourceDate: values.sourceDate || today(),
        description: values.description?.trim() ?? '',
        requestKey: row.requestKey,
      }, row.file, progress => updateRow(row.key, { progress }), controller.signal);
      updateRow(row.key, { status: 'done', progress: 100, result });
      if (result.fileState === 'Ready' && row.previewUrl) setPreviewKey(row.key);
      return true;
    } catch (failure) {
      // The same requestKey is kept for retry, so the server returns the earlier result instead of a second copy.
      updateRow(row.key, { status: 'failed', error: (failure as ApiError).message });
      return false;
    } finally {
      aborts.current.delete(row.key);
    }
  }

  async function startUpload(targetRows: Row[]) {
    if (targetRows.length === 0) return;
    let values: Values;
    try { values = await form.validateFields(); } catch { return; }
    setBusyCount(c => c + 1);
    try {
      // Two at a time keeps progress readable without one slow file blocking the rest.
      const queue = [...targetRows];
      let anySucceeded = false;
      await Promise.all([0, 1].map(async () => {
        for (let next = queue.shift(); next; next = queue.shift()) {
          if (await send(next, values)) anySucceeded = true;
        }
      }));
      if (anySucceeded) onUploaded();
    } finally {
      setBusyCount(c => Math.max(0, c - 1));
    }
  }

  function add(files: File[]) {
    setSelectionError(null);
    const room = constraints.maxFiles - rowsRef.current.length;
    if (files.length > room) setSelectionError(`Mỗi lần tối đa ${constraints.maxFiles} tệp. ${files.length - Math.max(room, 0)} tệp đã không được thêm.`);
    const accepted = files.slice(0, Math.max(room, 0)).map<Row>(file => {
      const error = clientError(file, constraints);
      return {
        key: newRequestKey(),
        file,
        requestKey: newRequestKey(),
        status: error ? 'invalid' : 'ready',
        progress: 0,
        error,
        previewUrl: error ? undefined : URL.createObjectURL(file),
      };
    });
    if (accepted.length === 0) return;
    applyRows(previous => [...previous, ...accepted]);
    const toUpload = accepted.filter(r => r.status === 'ready');
    if (toUpload.length > 0) void startUpload(toUpload);
  }

  function close() {
    if (!uploading && pending.length === 0) {
      revokeRowUrls(rowsRef.current);
      rowsRef.current = [];
      onClose();
      return;
    }
    modal.confirm({
      title: uploading ? 'Đang tải lên. Hủy các tệp đang tải?' : 'Còn tệp chưa tải lên. Bỏ lựa chọn?',
      okText: 'Bỏ và đóng', cancelText: 'Ở lại', okButtonProps: { danger: true },
      onOk: () => {
        aborts.current.forEach(c => c.abort());
        revokeRowUrls(rowsRef.current);
        rowsRef.current = [];
        onClose();
      },
    });
  }

  return <Drawer open={open} onClose={close} width={760} destroyOnClose title="Tải tài liệu lên"
    extra={<Space>
      {failed > 0 && <Button type="primary" loading={uploading} disabled={uploading} onClick={() => void startUpload(failedRows)}>
        Thử lại {failed} tệp lỗi</Button>}
      {failed === 0 && readyRows.length > 0 && <Button type="primary" loading={uploading} disabled={uploading} onClick={() => void startUpload(readyRows)}>
        Tải lên {readyRows.length} tệp</Button>}
      <Button type={done > 0 && !uploading && pending.length === 0 && failed === 0 ? 'primary' : 'default'} onClick={close}>
        {done > 0 && !uploading && pending.length === 0 ? 'Xong' : 'Đóng'}</Button>
    </Space>}>
    {modalContext}
    <Form<Values> form={form} layout="vertical">
      <div className={lockedVisitId ? 'upload-quick-bar upload-quick-bar-single' : 'upload-quick-bar'}>
        <Form.Item name="documentType" label="Loại tài liệu" rules={[{ required: true, message: 'Vui lòng nhập Loại tài liệu.' }]}>
          <Select disabled={uploading} options={(Object.keys(documentTypeLabels) as DocumentType[]).map(v => ({ value: v, label: documentTypeLabels[v] }))} />
        </Form.Item>
        {!lockedVisitId && <Form.Item name="visitId" label="Lượt khám" rules={[{ required: true, message: 'Chọn lượt khám.' }]}>
          <Select disabled={uploading} placeholder="Chọn lượt khám" options={contexts?.visits.map(v => ({ value: v.id, label: v.label }))} />
        </Form.Item>}
      </div>
      {lockedVisitId && <Form.Item name="visitId" hidden><Input /></Form.Item>}
      {(initialContext.investigationId || initialContext.consentVersion) && <Typography.Paragraph type="secondary" style={{ marginBottom: 12 }}>
        Ngữ cảnh được truyền vào: {initialContext.investigationId ? `chỉ định cận lâm sàng: ${initialContext.investigationLabel ?? 'đã chọn'}` : ''}
        {initialContext.consentVersion ? ` · phiên bản đồng thuận ${initialContext.consentVersion}` : ''}
      </Typography.Paragraph>}
      <Upload.Dragger multiple showUploadList={false} accept=".jpg,.jpeg,.png,.pdf" disabled={rows.length >= constraints.maxFiles}
        beforeUpload={(file, list) => { if (list[0] && file === list[0]) add(list as File[]); return false; }}>
        <p>Kéo thả hoặc bấm để chọn tệp — tải lên tự động ngay</p>
        <Typography.Text type="secondary">
          JPEG, PNG, PDF · tối đa {constraints.maxFiles} tệp, {formatBytes(constraints.maxBytes)}/tệp
          {rows.length > 0 ? ` · đã chọn ${rows.length}` : ''}
        </Typography.Text>
      </Upload.Dragger>
      <Collapse ghost size="small" className="upload-optional-collapse" items={[{
        key: 'optional',
        forceRender: true,
        label: 'Thông tin bổ sung (nguồn, ngày nguồn, hồ sơ, mô tả)',
        children: <>
          <div className="patient-form-grid">
            <Form.Item name="source" label="Nguồn" rules={[{ required: true, message: 'Vui lòng nhập Nguồn.' }]}>
              <Select disabled={uploading} options={(Object.keys(sourceLabels) as DocumentSource[]).map(v => ({ value: v, label: sourceLabels[v] }))} />
            </Form.Item>
            <Form.Item name="sourceDate" label="Ngày nguồn" rules={[{ required: true, message: 'Vui lòng nhập Ngày nguồn.' }]}>
              <Input disabled={uploading} type="date" max={today()} />
            </Form.Item>
            <Form.Item name="dossierId" label="Hồ sơ điều trị">
              <Select disabled={uploading} allowClear placeholder="Không gắn hồ sơ" options={contexts?.dossiers.map(d => ({ value: d.id, label: d.label }))} />
            </Form.Item>
          </div>
          <Form.Item name="description" label={`Mô tả (tối đa ${constraints.descriptionMax} ký tự)`}
            rules={[{ max: constraints.descriptionMax, message: `Mô tả không được vượt quá ${constraints.descriptionMax} ký tự.` }]}>
            <Input.TextArea disabled={uploading} rows={2} maxLength={constraints.descriptionMax} showCount />
          </Form.Item>
        </>,
      }]} />
    </Form>
    {selectionError && <Alert className="patient-section" type="warning" showIcon message={selectionError} />}
    {rows.length > 0 && <Table<Row> className="patient-section" size="small" rowKey="key" pagination={false} dataSource={rows} columns={[
      {
        title: 'Tệp',
        render: (_, r) => {
          const canInline = r.status === 'done' && r.result?.fileState === 'Ready' && !!r.previewUrl;
          return <div className={canInline ? 'upload-row-file upload-row-file-clickable' : 'upload-row-file'}
            onClick={() => { if (canInline) setPreviewKey(r.key); }}>
            {r.previewUrl && isImageFile(r.file)
              ? <img className="upload-row-thumb" src={r.previewUrl} alt={r.file.name} />
              : /\.pdf$/i.test(r.file.name) ? <span className="upload-row-pdf-badge">PDF</span> : null}
            <div>
              <Typography.Text strong={previewKey === r.key}>{r.file.name}</Typography.Text>
              <br />
              <Typography.Text type="secondary">{formatBytes(r.file.size)}</Typography.Text>
            </div>
          </div>;
        },
      },
      {
        title: 'Tiến trình / kết quả',
        width: 240,
        render: (_, r) => r.status === 'invalid' ? <Typography.Text type="danger">{r.error}</Typography.Text>
          : r.status === 'failed' ? <Typography.Text type="danger">{r.error}</Typography.Text>
          : r.status === 'done' && r.result ? <Tag color={fileStateColors[r.result.fileState]}>{fileStateLabels[r.result.fileState]}</Tag>
          : <Progress percent={r.progress} size="small" status={r.status === 'uploading' ? 'active' : 'normal'} />,
      },
      {
        title: '',
        width: 140,
        render: (_, r) => {
          if (r.status === 'uploading') return null;
          if (r.status === 'done') {
            if (r.result?.fileState !== 'Ready') return null;
            const docId = r.result.documentId;
            return <Button size="small" type="link" onClick={() => {
              if (!uploading && onViewDocument) onViewDocument(docId);
              else setPreviewKey(r.key);
            }}>Xem</Button>;
          }
          if (r.status === 'failed') {
            return <Space size={4}>
              <Button size="small" type="link" onClick={() => void startUpload([r])}>Thử lại</Button>
              <Button size="small" type="link" onClick={() => removeRow(r)}>Bỏ</Button>
            </Space>;
          }
          return <Button size="small" type="link" onClick={() => removeRow(r)}>Bỏ</Button>;
        },
      },
    ]} />}
    {previewRow && previewRow.previewUrl && previewRow.result && <div className="upload-inline-preview">
      <div className="upload-inline-preview-header">
        <Typography.Text strong>Xem trước: {previewRow.file.name}</Typography.Text>
        {onViewDocument && <Button size="small" disabled={uploading} onClick={() => onViewDocument(previewRow.result!.documentId)}>
          Mở chi tiết
        </Button>}
      </div>
      {isImageFile(previewRow.file)
        ? <img src={previewRow.previewUrl} alt={previewRow.file.name} />
        : <iframe src={previewRow.previewUrl} title={previewRow.file.name} />}
    </div>}
    {rows.length > 0 && !uploading && (done > 0 || failed > 0) && <Alert className="patient-section" showIcon
      type={failed > 0 ? 'warning' : 'success'}
      message={failed > 0
        ? `${done} tệp đã tải lên, ${failed} tệp lỗi. Các tệp lỗi được giữ lại để thử lại.`
        : hasPendingScan ? `${done} tệp đã gửi.` : `${done} tệp đã tải lên sẵn sàng.`}
      description={hasPendingScan ? 'Tệp đang kiểm tra an toàn chỉ mở được khi chuyển sang Sẵn sàng.' : undefined} />}
  </Drawer>;
}

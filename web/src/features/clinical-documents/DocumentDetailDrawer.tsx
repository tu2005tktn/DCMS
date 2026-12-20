import { Alert, Button, Descriptions, Drawer, Empty, Skeleton, Space, Spin, Tabs, Tag, Timeline, Typography } from 'antd';
import { useEffect, useRef, useState } from 'react';
import { ApiError } from '../../services/api';
import { usePermissions } from '../authentication/usePermissions';
import AiCariesPanel, { supportsAiAnalysis } from './AiCariesPanel';
import { documentsApi } from './documents.api';
import {
  contextLabel, documentTypeLabels, fileStateColors, fileStateLabels, formatBytes, formatDay, formatStamp, newRequestKey, sourceLabels,
  type DocumentHistoryEntry, type DocumentItem,
} from './types';

const historyLabels: Record<string, string> = {
  Uploaded: 'Tải lên', ScanPassed: 'Kiểm tra an toàn đạt', ScanSkipped: 'Không quét virus (đã tắt)', ScanRejected: 'Bị từ chối khi kiểm tra', Viewed: 'Xem', Downloaded: 'Tải về',
};
const accessMessage = (e: ApiError) => e.status === 403 ? 'Bạn không có quyền xem tệp này.'
  : e.status === 401 ? 'Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.' : e.message;

// S20 detail/viewer/history. Content is fetched with the session and shown through a temporary blob: URL that is
// revoked on close; only Ready files with the server-granted action are auto-previewed and opened.
export default function DocumentDetailDrawer({ documentId, onClose }: { documentId: string | null; onClose: () => void }) {
  const [doc, setDoc] = useState<DocumentItem | null>(null);
  const [history, setHistory] = useState<DocumentHistoryEntry[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [viewUrl, setViewUrl] = useState<string | null>(null);
  const [viewType, setViewType] = useState('');
  const [viewError, setViewError] = useState<string | null>(null);
  const [opening, setOpening] = useState(false);
  const [downloading, setDownloading] = useState(false);
  const [analyzing, setAnalyzing] = useState(false);
  const [aiError, setAiError] = useState<string | null>(null);
  const has = usePermissions();
  const openId = useRef(documentId);
  openId.current = documentId;

  useEffect(() => {
    setViewUrl(null);
    setViewType('');
    setViewError(null);
    setAiError(null); setAnalyzing(false);
    if (!documentId) {
      setDoc(null);
      setHistory(null);
      setError(null);
      return;
    }
    let active = true;
    setDoc(null); setHistory(null); setError(null);
    Promise.all([documentsApi.detail(documentId), documentsApi.history(documentId)])
      .then(([d, h]) => { if (active) { setDoc(d); setHistory(h); } })
      .catch(e => { if (active) setError(accessMessage(e as ApiError)); });
    return () => { active = false; };
  }, [documentId]);

  useEffect(() => () => { if (viewUrl) URL.revokeObjectURL(viewUrl); }, [viewUrl]);

  const canView = doc?.fileState === 'Ready' && doc.allowedActions.includes('view');
  const canDownload = doc?.fileState === 'Ready' && doc.allowedActions.includes('download');

  useEffect(() => {
    if (!doc || !canView) return;
    let active = true;
    setOpening(true);
    setViewError(null);
    documentsApi.content(doc.documentId, 'inline')
      .then(blob => {
        if (!active) return;
        const url = URL.createObjectURL(blob);
        setViewUrl(url);
        setViewType(blob.type || doc.contentType);
      })
      .catch(e => {
        if (active) setViewError(accessMessage(e as ApiError));
      })
      .finally(() => {
        if (active) setOpening(false);
      });
    return () => { active = false; };
    // Not keyed on version: an AI run bumps it, and the file content does not change.
  }, [doc?.documentId, canView]);

  function closeAll() {
    setViewUrl(null);
    setViewType('');
    onClose();
  }

  async function loadInline() {
    if (!doc || !canView) return;
    setOpening(true); setViewError(null);
    try {
      const blob = await documentsApi.content(doc.documentId, 'inline');
      const url = URL.createObjectURL(blob);
      setViewUrl(url);
      setViewType(blob.type || doc.contentType);
    } catch (e) { setViewError(accessMessage(e as ApiError)); }
    finally { setOpening(false); }
  }

  const canAnalyze = !!doc && supportsAiAnalysis(doc) && has('documents.review');
  // Once there is something AI to show, the preview itself carries the boxes and findings (no separate tab).
  const showAi = !!doc && canView && supportsAiAnalysis(doc) && (!!doc.aiAnalyses?.length || analyzing || !!aiError);

  // Run straight from the viewer: the boxes are drawn on the preview the doctor is already looking at.
  async function analyze() {
    if (!doc || !canAnalyze || analyzing) return;
    const documentId = doc.documentId;
    setAnalyzing(true); setAiError(null);
    try {
      const a = await documentsApi.analyze(documentId, newRequestKey());
      setDoc(d => d && d.documentId === documentId
        ? { ...d, version: d.version + 1, aiAnalyses: [a, ...(d.aiAnalyses ?? []).filter(x => x.analysisId !== a.analysisId)] } : d);
      void documentsApi.history(documentId).then(setHistory).catch(() => undefined);
    } catch (e) { if (openId.current === documentId) setAiError((e as ApiError).message); }
    finally { setAnalyzing(false); }
  }

  async function downloadFile() {
    if (!doc || !canDownload) return;
    setDownloading(true); setViewError(null);
    try {
      const blob = await documentsApi.content(doc.documentId, 'attachment');
      const url = URL.createObjectURL(blob);
      const a = document.createElement('a');
      a.href = url; a.download = doc.fileName; a.click();
      setTimeout(() => URL.revokeObjectURL(url), 1000);
    } catch (e) { setViewError(accessMessage(e as ApiError)); }
    finally { setDownloading(false); }
  }

  return <Drawer open={documentId !== null} onClose={closeAll} width={820} destroyOnClose title={doc?.fileName ?? 'Tài liệu'}
    extra={doc && <Space>
      {canAnalyze && <Button loading={analyzing} onClick={() => void analyze()}>{doc.aiAnalyses?.length ? 'Phân tích AI lại' : 'Phân tích AI'}</Button>}
      {canView && viewUrl && <Button onClick={() => window.open(viewUrl, '_blank', 'noopener,noreferrer')}>Mở tab mới</Button>}
      <Button type="primary" disabled={!canDownload} loading={downloading} onClick={() => void downloadFile()}>Tải về</Button>
    </Space>}>
    {error ? <Alert type="error" showIcon message={error} /> : !doc ? <Skeleton active /> : <Tabs items={[
      { key: 'info', label: 'Thông tin', children: <>
        {doc.fileState !== 'Ready' && <Alert className="form-alert" showIcon type={doc.fileState === 'Rejected' ? 'error' : 'info'}
          message={doc.fileState === 'Rejected' ? `Tệp bị từ chối: ${doc.rejectReason ?? 'không đạt kiểm tra'}` : 'Tệp đang được kiểm tra an toàn, chưa thể mở.'} />}
        {showAi ? <>
            {viewError && <Alert className="form-alert" type="error" showIcon message={viewError}
              action={<Button size="small" onClick={() => void loadInline()}>Thử lại</Button>} />}
            <AiCariesPanel doc={doc} imageUrl={viewType.startsWith('image/') ? viewUrl : null} canRun={canAnalyze} running={analyzing} error={aiError} />
          </>
          : canView && (viewError
          ? <Alert className="form-alert" type="error" showIcon message={viewError}
              action={<Button size="small" onClick={() => void loadInline()}>Thử lại</Button>} />
          : opening && !viewUrl
            ? <div className="document-viewer-loading"><Spin tip="Đang tải xem trước..." /></div>
            : viewUrl && <div className="document-viewer">
                {viewType.startsWith('image/') ? <img src={viewUrl} alt={doc.fileName} />
                  : <iframe src={viewUrl} title={doc.fileName} />}
              </div>)}
        {!canView && viewError && <Alert className="form-alert" type="error" showIcon message={viewError} />}
        <Descriptions bordered size="small" column={1} items={[
          { label: 'Trạng thái', children: <Tag color={fileStateColors[doc.fileState]}>{fileStateLabels[doc.fileState]}</Tag> },
          { label: 'Loại', children: documentTypeLabels[doc.documentType] ?? doc.documentType },
          { label: 'Nguồn / ngày nguồn', children: `${sourceLabels[doc.source] ?? doc.source} · ${formatDay(doc.sourceDate)}` },
          { label: 'Ngữ cảnh', children: contextLabel(doc.context) },
          ...(doc.context.investigationLabel || doc.context.investigationId ? [{ label: 'Chỉ định cận lâm sàng', children: doc.context.investigationLabel ?? doc.context.investigationId }] : []),
          ...(doc.context.consentVersion ? [{ label: 'Phiên bản đồng thuận', children: doc.context.consentVersion }] : []),
          { label: 'Mô tả', children: doc.description || '—' },
          { label: 'Tệp', children: `${doc.contentType} · ${formatBytes(doc.sizeBytes)}` },
          { label: 'Người tải / lúc', children: `${doc.uploaderName} · ${formatStamp(doc.uploadedAt)}` },
        ]} />
      </> },
      { key: 'history', label: 'Lịch sử', children: !history ? <Skeleton active /> : history.length === 0 ? <Empty description="Chưa có lịch sử." />
        : <Timeline items={history.map((h, i) => ({ key: i, children: <>
          <Typography.Text strong>{historyLabels[h.action] ?? h.action}</Typography.Text> · {h.actorName} ·{' '}
          <Typography.Text type="secondary">{formatStamp(h.occurredAt)}</Typography.Text>{h.note ? <div>{h.note}</div> : null}</> }))} /> },
    ]} />}
  </Drawer>;
}

import { Alert, Button, DatePicker, Descriptions, Drawer, Empty, Form, Input, Modal, Select, Space, Spin, Tabs, Tag, Timeline, Typography, message } from 'antd';
import dayjs, { type Dayjs } from 'dayjs';
import { useEffect, useRef, useState } from 'react';
import {
  appointmentStatusLabels,
  formatDateTime,
  kindLabels,
  reasonLabels,
  statusColors,
  statusLabels,
  type ChangeReason,
  type StaffChangeCommand,
  type StaffChangeResult,
  type StaffResolveCommand,
  type StaffResolveResult,
  type SupportRequestDetail,
} from './types';
import { supportInboxApi } from './supportInbox.api';

type Props = {
  id: string | null;
  refreshToken: number;
  onClose: () => void;
  onChanged: () => void;
};

type ChangeFormValues = {
  newStartAt: Dayjs;
  reason: ChangeReason;
  notes?: string;
};

type RejectFormValues = {
  decisionReason: string;
  publicNote?: string;
};

/** Drawer chi tiết + command bar cho staff xử lý yêu cầu (TV4/TV5). */
export default function RequestDrawer({ id, refreshToken, onClose, onChanged }: Props) {
  const [toast, toastContext] = message.useMessage();
  const [modal, modalContext] = Modal.useModal();
  const [detail, setDetail] = useState<SupportRequestDetail | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const [decision, setDecision] = useState<'resolve' | 'reject' | null>(null);
  const [actionNotice, setActionNotice] = useState<{ kind: 'success' | 'warning' | 'error'; message: string } | null>(null);
  const [changeForm] = Form.useForm<ChangeFormValues>();
  const [rejectForm] = Form.useForm<RejectFormValues>();
  const latest = useRef(0);
  const loadedId = useRef<string | null>(null);
  const retryKeys = useRef<Record<string, { fingerprint: string; key: string }>>({});

  function requestKey(action: string, fingerprint: string): string {
    const previous = retryKeys.current[action];
    if (previous?.fingerprint === fingerprint) return previous.key;
    const key = crypto.randomUUID();
    retryKeys.current[action] = { fingerprint, key };
    return key;
  }

  function finishRequest(action: string, errorCode?: string) {
    if (!errorCode || !['NETWORK', 'SERVER'].includes(errorCode)) delete retryKeys.current[action];
  }

  useEffect(() => {
    if (id == null) {
      latest.current += 1;
      setDetail(null);
      setError(null);
      setActionNotice(null);
      retryKeys.current = {};
      loadedId.current = null;
      return;
    }
    const shouldResetForms = loadedId.current !== id;
    const request = ++latest.current;
    setLoading(true);
    setError(null);
    // A reload of the same request (after an action) keeps the action's result message.
    if (shouldResetForms) setActionNotice(null);
    supportInboxApi.getRequest(id)
      .then(result => {
        if (request !== latest.current) return;
        setDetail(result);
        loadedId.current = id;
        if (shouldResetForms) {
          changeForm.resetFields();
          rejectForm.resetFields();
        }
      })
      .catch((failure: Error) => {
        if (request !== latest.current) return;
        setError(failure.message || 'Không thể tải chi tiết yêu cầu.');
      })
      .finally(() => {
        if (request === latest.current) setLoading(false);
      });
  }, [id, refreshToken, changeForm, rejectForm]);

  const verifyNote = 'Đã đối chiếu người yêu cầu với thông tin đặt lịch.';

  async function reloadAfterStale(current: SupportRequestDetail, errorCode?: string) {
    if (errorCode !== 'STALE_VERSION') return;
    const refreshed = await supportInboxApi.getRequest(current.id).catch(() => null);
    if (refreshed) setDetail(refreshed);
  }

  /** Xác minh người yêu cầu (ghi lịch sử); trả về detail mới hoặc null khi lỗi. */
  async function verify(current: SupportRequestDetail): Promise<SupportRequestDetail | null> {
    try {
      const fingerprint = JSON.stringify({ id: current.id, version: current.expectedVersion, notes: verifyNote });
      const refreshed = await supportInboxApi.verifyRequester(current.id, {
        requestKey: requestKey('verify', fingerprint),
        expectedVersion: current.expectedVersion,
        notes: verifyNote,
      });
      finishRequest('verify');
      setDetail(refreshed);
      return refreshed;
    } catch (failure) {
      const code = (failure as { status?: number }).status;
      if (code && code < 500) finishRequest('verify', 'BAD_REQUEST');
      const messageText = failure instanceof Error ? failure.message : 'Không thể xác minh người yêu cầu.';
      setActionNotice({ kind: 'error', message: messageText });
      return null;
    }
  }

  async function change(current: SupportRequestDetail, values: ChangeFormValues): Promise<SupportRequestDetail | null> {
    const fingerprint = JSON.stringify({ id: current.id, version: current.expectedVersion, values });
    const command: StaffChangeCommand = {
      requestKey: requestKey('change', fingerprint),
      expectedVersion: current.expectedVersion,
      reason: values.reason,
      notes: values.notes,
      newStartAt: current.kind === 'Change' ? values.newStartAt.toDate().toISOString() : undefined,
    };
    const result: StaffChangeResult = await supportInboxApi.staffChange(current.id, command);
    if (!result.ok) {
      finishRequest('change', result.errorCode);
      setActionNotice({ kind: 'error', message: result.errorMessage ?? 'Không thể thay đổi lịch.' });
      await reloadAfterStale(current, result.errorCode);
      return null;
    }
    finishRequest('change');
    const refreshed = result.request ?? await supportInboxApi.getRequest(current.id);
    setDetail(refreshed);
    return refreshed;
  }

  async function resolve(current: SupportRequestDetail, decisionKind: 'Resolve' | 'Reject',
    values: RejectFormValues): Promise<StaffResolveResult | null> {
    const fingerprint = JSON.stringify({ id: current.id, version: current.expectedVersion, decisionKind, values });
    const command: StaffResolveCommand = {
      requestKey: requestKey(`decision-${decisionKind}`, fingerprint),
      expectedVersion: current.expectedVersion,
      decision: decisionKind,
      decisionReason: values.decisionReason,
      notes: values.publicNote,
    };
    const result = await supportInboxApi.resolveRequest(current.id, command);
    if (!result.ok || !result.request) {
      finishRequest(`decision-${decisionKind}`, result.errorCode);
      setActionNotice({ kind: 'error', message: result.errorMessage ?? 'Không thể xử lý yêu cầu.' });
      await reloadAfterStale(current, result.errorCode);
      return null;
    }
    finishRequest(`decision-${decisionKind}`);
    setDetail(result.request);
    return result;
  }

  /** Một lần bấm: xác minh (nếu chưa) → đổi/huỷ lịch → đóng yêu cầu (nếu có quyền). */
  async function runChangeAndResolve(values: ChangeFormValues): Promise<void> {
    if (!detail) return;
    setSaving(true); setError(null); setActionNotice(null);
    let touched = false;
    try {
      let current: SupportRequestDetail | null = detail;
      if (!current.requesterVerifiedAt) {
        current = await verify(current);
        if (!current) return;
        touched = true;
      }
      if (!current.appointmentActionCommitted) {
        current = await change(current, values);
        if (!current) return;
        touched = true;
      }
      if (!canResolve) {
        setActionNotice({ kind: 'success', message: 'Đã thay đổi lịch. Cần người có quyền xử lý để đóng yêu cầu.' });
        return;
      }
      const result = await resolve(current, 'Resolve', { decisionReason: '' });
      if (!result) return;
      setActionNotice({ kind: 'success', message: detail.kind === 'Cancel'
        ? 'Đã huỷ lịch và xử lý yêu cầu.' : 'Đã đổi lịch và xử lý yêu cầu.' });
      void toast.success(notificationMessage(result.notificationCode));
    } finally {
      setSaving(false);
      if (touched) onChanged();
    }
  }

  async function confirmChange() {
    if (!detail) return;
    const values = await changeForm.validateFields().catch(() => null);
    if (!values) return;
    const isChange = detail.kind === 'Change';
    const closing = canResolve ? ' và đóng yêu cầu' : '';
    modal.confirm({
      title: isChange ? 'Đổi lịch hẹn?' : 'Huỷ lịch hẹn?',
      content: isChange
        ? `Lịch ${detail.appointment.code} sẽ được chuyển sang ${formatDateTime(values.newStartAt.toISOString())}${closing}. Người yêu cầu sẽ nhận thông báo.`
        : `Lịch ${detail.appointment.code} sẽ bị huỷ${closing}. Người yêu cầu sẽ nhận thông báo.`,
      okText: isChange ? 'Đổi lịch' : 'Huỷ lịch', cancelText: 'Đóng',
      okButtonProps: isChange ? { type: 'primary' } : { danger: true },
      onOk: () => runChangeAndResolve(values),
    });
  }

  async function runResolve(decisionKind: 'Resolve' | 'Reject'): Promise<void> {
    if (!detail) return;
    const values = decisionKind === 'Reject'
      ? await rejectForm.validateFields().catch(() => null)
      : ({ decisionReason: '', publicNote: undefined } as RejectFormValues);
    if (!values) return;
    setSaving(true); setError(null); setActionNotice(null);
    try {
      const result = await resolve(detail, decisionKind, values);
      if (!result) return;
      setActionNotice({
        kind: 'success',
        message: decisionKind === 'Resolve' ? 'Đã xử lý yêu cầu thành công.' : 'Đã từ chối yêu cầu.',
      });
      void toast.success(notificationMessage(result.notificationCode));
      setDecision(null);
      rejectForm.resetFields();
      onChanged();
    } finally {
      setSaving(false);
    }
  }

  function confirmResolve() {
    if (!detail) return;
    modal.confirm({
      title: 'Xử lý yêu cầu?',
      content: 'Yêu cầu sẽ được đóng. Người yêu cầu sẽ nhận thông báo.',
      okText: 'Xử lý', cancelText: 'Hủy', okButtonProps: { type: 'primary' },
      onOk: () => runResolve('Resolve'),
    });
  }

  const open = id != null;
  const permission = detail?.permission;
  const canEdit = !!permission?.canEdit && !!permission?.branchMatch && (detail?.status === 'Pending' || detail?.status === 'InReview');
  const canResolve = !!permission?.canResolve && (detail?.status === 'Pending' || detail?.status === 'InReview');
  const isWithdrawn = detail?.status === 'Withdrawn';
  const isOpen = detail?.status === 'Pending' || detail?.status === 'InReview';
  const needsChange = !!detail && (detail.kind === 'Change' || detail.kind === 'Cancel');
  const showChangeForm = needsChange && canEdit;
  const hasChangeCommitted = !!detail?.appointmentActionCommitted;

  return (
    <Drawer
      open={open}
      onClose={onClose}
      width={960}
      destroyOnClose
      title={detail
        ? <Space size="small">
          <Typography.Text strong>{detail.appointmentCode}</Typography.Text>
          <Tag color={statusColors[detail.status]}>{statusLabels[detail.status]}</Tag>
        </Space>
        : 'Chi tiết yêu cầu'}
    >
      {toastContext}{modalContext}
      {error && <Alert className="form-alert" type="error" showIcon message={error}
        action={detail && <Button size="small" onClick={() => { setError(null); }}>Đóng cảnh báo</Button>} />}

      {loading && !detail && <div className="support-drawer-spin"><Spin /></div>}

      {detail && <Tabs
        items={[
          {
            key: 'overview',
            label: 'Tổng quan',
            children: <Spin spinning={loading}>
              <Descriptions title="Yêu cầu" column={2} size="small" bordered items={[
                { label: 'Mã yêu cầu', children: <Typography.Text strong>{detail.id}</Typography.Text> },
                { label: 'Loại', children: kindLabels[detail.kind] },
                { label: 'Trạng thái', children: <Tag color={statusColors[detail.status]}>{statusLabels[detail.status]}</Tag> },
                { label: 'Người yêu cầu', children: <>{detail.requester.name}{detail.requester.isAnonymous && ' (vãng lai)'}</> },
                { label: 'SĐT liên hệ', children: detail.requester.phone ?? '—' },
                { label: 'Gửi lúc', children: formatDateTime(detail.createdAt) },
                { label: 'Cập nhật', children: formatDateTime(detail.updatedAt) },
                { label: 'Xác minh requester', children: detail.requesterVerifiedAt
                  ? `Đã xác minh — ${formatDateTime(detail.requesterVerifiedAt)}`
                  : <Tag color="warning">Chưa xác minh</Tag> },
                { label: 'Lý do bệnh nhân', children: detail.reason
                  ? <span className="multiline">{detail.reason}</span>
                  : <Typography.Text type="secondary">—</Typography.Text>, span: 2 },
                { label: 'Khung giờ đề xuất', children: detail.proposedChange?.newStartAt
                  ? formatDateTime(detail.proposedChange.newStartAt)
                  : <Typography.Text type="secondary">—</Typography.Text>, span: 2 },
              ]} />

              <Descriptions title="Lịch hẹn" className="support-section" column={2} size="small" bordered items={[
                { label: 'Mã lịch', children: <Typography.Text strong>{detail.appointment.code}</Typography.Text> },
                { label: 'Trạng thái lịch', children: appointmentStatusLabels[detail.appointment.status] ?? detail.appointment.status },
                { label: 'Chi nhánh', children: detail.appointment.branchName },
                { label: 'Nha sĩ', children: detail.appointment.dentistName },
                { label: 'Dịch vụ', children: detail.appointment.serviceName },
                { label: 'Thời lượng', children: `${detail.appointment.durationMinutes} phút` },
                { label: 'Bắt đầu', children: formatDateTime(detail.appointment.startAt) },
                { label: 'Kết thúc', children: formatDateTime(detail.appointment.endAt) },
                { label: 'Bệnh nhân', children: `${detail.appointment.attendee.name}${detail.appointment.attendee.relation === 'Relative' ? ' (người thân)' : ''}` },
                { label: 'Booker', children: <>{detail.appointment.booker.name}{detail.appointment.booker.isAnonymous && ' (vãng lai)'}</> },
                { label: 'Phiên bản lịch', children: `v${detail.appointment.version}` },
              ]} />

              {(detail.decisionReason || detail.decidedAt) && <Descriptions title="Kết quả xử lý" className="support-section" column={1} size="small" bordered items={[
                { label: 'Người xử lý', children: detail.deciderName ? `${detail.deciderName} — ${formatDateTime(detail.decidedAt)}` : '—' },
                { label: 'Lý do (nội bộ)', children: detail.decisionReason ? <span className="multiline">{detail.decisionReason}</span> : '—' },
              ]} />}

              {!permission?.branchMatch && <Alert className="form-alert" type="warning" showIcon
                message="Bạn không thuộc chi nhánh của lịch hẹn này — chỉ đọc." />}
              {isWithdrawn && <Alert className="form-alert" type="info" showIcon
                message="Yêu cầu đã được rút bởi người gửi. Không thể resolve/reject." />}

              {showChangeForm && <>
                <Typography.Title level={5} className="support-section">
                  {detail.kind === 'Change' ? 'Đổi lịch' : 'Huỷ lịch'}
                </Typography.Title>
                <Form
                  form={changeForm}
                  layout="vertical"
                  initialValues={{
                    reason: detail.proposedChange?.reason ?? 'PatientRequest',
                    newStartAt: detail.proposedChange?.newStartAt
                      ? dayjs(detail.proposedChange.newStartAt)
                      : dayjs(detail.appointment.startAt),
                  }}
                >
                  {detail.kind === 'Change' && <Form.Item name="newStartAt" label="Khung giờ mới"
                    rules={[{ required: true, message: 'Vui lòng chọn khung giờ mới.' }]}>
                    <DatePicker
                      showTime={{ format: 'HH:mm', minuteStep: 5 }}
                      format="DD/MM/YYYY HH:mm"
                      style={{ width: '100%' }}
                      disabled={!canEdit || hasChangeCommitted}
                    />
                  </Form.Item>}
                  <Form.Item name="reason" label="Lý do thay đổi"
                    rules={[{ required: true, message: 'Vui lòng chọn lý do.' }]}>
                    <Select
                      disabled={!canEdit || hasChangeCommitted}
                      options={Object.entries(reasonLabels).map(([value, label]) => ({ value, label }))}
                    />
                  </Form.Item>
                  <Form.Item name="notes" label="Ghi chú nội bộ (tùy chọn)">
                    <Input.TextArea rows={2} maxLength={500} showCount disabled={!canEdit || hasChangeCommitted} />
                  </Form.Item>
                </Form>
                {hasChangeCommitted && isOpen && <Alert className="form-alert" type="success" showIcon
                  message="Lịch đã được thay đổi thành công. Bấm “Xử lý yêu cầu” để đóng yêu cầu." />}
              </>}

              {actionNotice && <Alert className="form-alert support-section" showIcon type={actionNotice.kind}
                message={actionNotice.message} />}

              {isOpen && (canEdit || canResolve) && <Space wrap className="support-section">
                {showChangeForm && !hasChangeCommitted && <Button type="primary" danger={detail.kind === 'Cancel'}
                  loading={saving} onClick={() => void confirmChange()}>
                  {detail.kind === 'Change' ? 'Đổi lịch' : 'Huỷ lịch'}{canResolve ? ' & xử lý' : ''}
                </Button>}
                {canResolve && (!needsChange || hasChangeCommitted) && <Button type="primary" disabled={saving}
                  onClick={confirmResolve}>
                  Xử lý yêu cầu
                </Button>}
                {canResolve && <Button danger disabled={saving} onClick={() => setDecision('reject')}>
                  Từ chối
                </Button>}
              </Space>}
            </Spin>,
          },
          {
            key: 'history',
            label: `Lịch sử (${detail.history.length})`,
            children: detail.history.length === 0
              ? <Empty description="Chưa có lịch sử." />
              : <Timeline items={detail.history.map(entry => ({
                children: <>
                  <Typography.Text strong>{historyActionLabel(entry.action)}</Typography.Text>
                  <Typography.Text type="secondary"> — {historyActorLabel(entry.actor)} — {formatDateTime(entry.at)}</Typography.Text>
                  {entry.after?.status && <div>Trạng thái lịch: <Tag>{appointmentStatusLabels[entry.after.status] ?? entry.after.status}</Tag></div>}
                  {entry.after?.startAt && <div>Thời gian mới: {formatDateTime(entry.after.startAt)}</div>}
                  {entry.after?.reason && <div>Lý do: {reasonLabels[entry.after.reason] ?? entry.after.reason}</div>}
                  {entry.notes && <div>Ghi chú: {entry.notes}</div>}
                </>,
              }))} />,
          },
        ]}
      />}

      <Modal
        open={decision === 'reject'}
        title="Từ chối yêu cầu"
        okText="Xác nhận từ chối"
        okButtonProps={{ danger: true, loading: saving }}
        cancelText="Hủy"
        onCancel={() => setDecision(null)}
        onOk={async () => { await runResolve('Reject'); }}
        destroyOnClose
      >
        <Form form={rejectForm} layout="vertical">
          <Form.Item name="decisionReason" label="Lý do từ chối"
            rules={[{ required: true, whitespace: true, message: 'Vui lòng nhập lý do.' },
              { max: 500, message: 'Lý do không được vượt quá 500 ký tự.' }]}>
            <Input.TextArea rows={3} maxLength={500} showCount placeholder="Ví dụ: khung giờ đã kín, đề nghị bệnh nhân chọn khung khác." />
          </Form.Item>
          <Form.Item name="publicNote" label="Nội dung gửi người dùng (tùy chọn)"
            extra="Không ghi thông tin hồ sơ của người khác hoặc ghi chú nội bộ.">
            <Input.TextArea rows={2} maxLength={500} showCount />
          </Form.Item>
        </Form>
      </Modal>
    </Drawer>
  );
}

// ----------------------------------------------------------------------------
// Helpers
// ----------------------------------------------------------------------------

function notificationMessage(code: string | undefined): string {
  switch (code) {
    case 'MSG26': return 'Đã đổi lịch và thông báo cho bệnh nhân.';
    case 'MSG27': return 'Đã gửi thông báo xác nhận cho bệnh nhân.';
    case 'MSG28': return 'Đã gửi lời nhắc cho bệnh nhân.';
    case 'MSG29': return 'Đã đổi lịch và thông báo cho bệnh nhân.';
    case 'MSG30': return 'Đã huỷ lịch và thông báo cho bệnh nhân.';
    case 'MSG31': return 'Đã xử lý yêu cầu và thông báo cho bệnh nhân.';
    case 'MSG32': return 'Đã từ chối yêu cầu và thông báo cho bệnh nhân.';
    default: return 'Đã ghi nhận thao tác.';
  }
}

function historyActionLabel(action: string): string {
  switch (action) {
    case 'Created': return 'Tạo lịch';
    case 'Rescheduled': return 'Đổi lịch';
    case 'Cancelled': return 'Huỷ lịch';
    case 'Completed': return 'Hoàn thành';
    case 'NoShow': return 'Không đến';
    case 'ConfirmedToAttend': return 'Xác nhận tham dự';
    case 'RequestSubmitted': return 'Gửi yêu cầu';
    case 'RequestResolved': return 'Đã xử lý yêu cầu';
    case 'RequestRejected': return 'Đã từ chối yêu cầu';
    case 'RequestWithdrawn': return 'Đã rút yêu cầu';
    case 'ScheduleReduced': return 'Giảm giờ làm';
    default: return action;
  }
}

function historyActorLabel(actor: string): string {
  switch (actor) {
    case 'System': return 'Hệ thống';
    case 'Staff': return 'Nhân viên';
    case 'Patient': return 'Bệnh nhân';
    case 'Booker': return 'Người đặt lịch';
    default: return actor;
  }
}

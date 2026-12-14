import { Alert, Button, Checkbox, Divider, Form, Input, Modal, Select, Space, Table, Tag, Typography } from 'antd';
import { useEffect, useRef, useState } from 'react';
import { Link } from 'react-router-dom';
import { api, ApiError } from '../../services/api';
import { errorMessage } from '../../services/errors';
import { roleLabels } from '../accounts/types';

type Member = {
  employeeId: number; accountId: number; employeeCode: string; name: string; roles: string[];
  accountActive: boolean; active: boolean; canDentist: boolean; canManageSchedules: boolean;
};
type Candidate = { employeeId: number; employeeCode: string; name: string; roles: string[] };
type Members = { branchId: number; version: number; members: Member[]; candidates: Candidate[] };
type Editor = { employeeId?: number; member?: Member; active: boolean; canDentist: boolean; canManageSchedules: boolean; reason: string };

const blockerLabels: Record<string, string> = { Appointments: 'Lịch hẹn', Visits: 'Lượt khám', TreatmentDossiers: 'Hồ sơ điều trị' };
const isDentist = (roles: string[]) => roles.includes('Dentist') || roles.includes('ClinicOwner');
const rolesText = (roles: string[]) => roles.map(role => roleLabels[role] ?? role).join(', ');

// Staff of one branch (S58): a staff account works in a branch only after it is added here. Until then it cannot
// receive an access group, be booked as dentist or get a working schedule in that branch.
export default function BranchMembersSection({ branchId, branchActive, canManage }: { branchId: number; branchActive: boolean; canManage: boolean }) {
  const [data, setData] = useState<Members>();
  const [loadError, setLoadError] = useState<string>();
  const [editor, setEditor] = useState<Editor>();
  const [failure, setFailure] = useState<ApiError>();
  const [busy, setBusy] = useState(false);
  const [query, setQuery] = useState('');
  const pending = useRef<{ fingerprint: string; key: string } | null>(null);
  const path = `/api/settings/branches/${branchId}/members`;

  const load = async () => {
    setLoadError(undefined);
    try { setData(await api<Members>(path)); } catch (e) { setLoadError(errorMessage(e)); }
  };
  useEffect(() => { void load(); }, [branchId]);

  const open = (value: Editor) => { pending.current = null; setFailure(undefined); setEditor(value); };
  const candidate = data?.candidates.find(x => x.employeeId === editor?.employeeId);
  const editorRoles = editor?.member?.roles ?? candidate?.roles ?? [];
  const stopping = !!editor?.member?.active && !editor.active;

  const save = async () => {
    if (!editor?.employeeId || !data) return;
    const body = { expectedVersion: data.version, active: editor.active, canDentist: editor.canDentist && isDentist(editorRoles),
      canManageSchedules: editor.canManageSchedules, reason: editor.reason.trim() || null };
    const fingerprint = JSON.stringify({ employeeId: editor.employeeId, ...body });
    if (pending.current?.fingerprint !== fingerprint) pending.current = { fingerprint, key: crypto.randomUUID() };
    setBusy(true); setFailure(undefined);
    try {
      setData(await api<Members>(`${path}/${editor.employeeId}`, { method: 'PUT', body: JSON.stringify({ ...body, requestKey: pending.current.key }) }));
      setEditor(undefined);
    } catch (e) {
      setFailure(e as ApiError);
      if ((e as ApiError).code === 'MSG41') void load();
    } finally { setBusy(false); }
  };

  const visible = (data?.members ?? []).filter(m => !query.trim()
    || `${m.name} ${m.employeeCode}`.toLowerCase().includes(query.trim().toLowerCase()));

  return <>
    <Divider />
    <Space style={{ justifyContent: 'space-between', width: '100%', marginBottom: 12 }} wrap>
      <Typography.Title level={5} style={{ margin: 0 }}>
        Nhân sự chi nhánh ({data?.members.filter(m => m.active).length ?? 0} đang làm)
      </Typography.Title>
      {canManage && branchActive && <Button size="small" type="primary" disabled={!data?.candidates.length}
        onClick={() => open({ active: true, canDentist: false, canManageSchedules: false, reason: '' })}>Thêm nhân sự</Button>}
    </Space>
    <Typography.Paragraph type="secondary" style={{ fontSize: 12 }}>
      Nhân viên chỉ làm việc ở chi nhánh sau khi được thêm vào đây: khi đó mới gán được nhóm quyền theo chi nhánh, xếp lịch làm việc
      và (với bác sĩ được đánh dấu nhận khám) đặt lịch hẹn.
    </Typography.Paragraph>
    {loadError && <Alert type="error" showIcon message={loadError} action={<Button size="small" onClick={() => void load()}>Tải lại</Button>} style={{ marginBottom: 12 }} />}
    <Input.Search allowClear placeholder="Tìm tên hoặc mã nhân viên" aria-label="Tìm nhân sự chi nhánh" value={query}
      onChange={e => setQuery(e.target.value)} style={{ marginBottom: 8, maxWidth: 320 }} />
    <Table<Member> size="small" rowKey="employeeId" dataSource={visible} loading={!data && !loadError} pagination={{ pageSize: 10, hideOnSinglePage: true }}
      columns={[
        { title: 'Mã NV', dataIndex: 'employeeCode', width: 110, render: v => <code>{v}</code> },
        { title: 'Nhân viên', render: (_, m) => <div><strong>{m.name}</strong>{!m.accountActive && <Tag style={{ marginLeft: 6 }}>Tài khoản đã khóa</Tag>}
          <div style={{ fontSize: 12, color: '#666' }}>{rolesText(m.roles)}</div></div> },
        { title: 'Nhận khám', width: 95, render: (_, m) => m.canDentist ? <Tag color="blue">Bác sĩ</Tag> : '—' },
        { title: 'Quản lý lịch', width: 105, render: (_, m) => m.canManageSchedules ? <Tag color="purple">Có</Tag> : '—' },
        { title: 'Trạng thái', width: 105, render: (_, m) => m.active ? <Tag color="success">Đang làm</Tag> : <Tag>Đã ngừng</Tag> },
        ...(canManage ? [{
          title: 'Thao tác', width: 160,
          render: (_: unknown, m: Member) => <Space size="small">
            <Button size="small" aria-label={`Sửa nhân sự ${m.name}`} disabled={!m.active}
              onClick={() => open({ employeeId: m.employeeId, member: m, active: true, canDentist: m.canDentist, canManageSchedules: m.canManageSchedules, reason: '' })}>Sửa</Button>
            <Button size="small" danger={m.active} aria-label={`${m.active ? 'Ngừng' : 'Khôi phục'} nhân sự ${m.name}`} disabled={!m.active && !branchActive}
              onClick={() => open({ employeeId: m.employeeId, member: m, active: !m.active, canDentist: m.canDentist, canManageSchedules: m.canManageSchedules, reason: '' })}>
              {m.active ? 'Ngừng' : 'Khôi phục'}</Button>
          </Space>,
        }] : []),
      ]} />

    <Modal open={!!editor} confirmLoading={busy} cancelButtonProps={{ disabled: busy }} closable={!busy}
      title={editor?.member ? `${stopping ? 'Ngừng' : 'Cập nhật'} nhân sự · ${editor.member.name}` : 'Thêm nhân sự vào chi nhánh'}
      okText={stopping ? 'Ngừng làm ở chi nhánh' : 'Lưu nhân sự'} okButtonProps={{ danger: stopping, 'aria-label': stopping ? 'Ngừng làm ở chi nhánh' : 'Lưu nhân sự',
        disabled: busy || !editor?.employeeId || (stopping && !editor.reason.trim()) }}
      onCancel={() => { if (!busy) setEditor(undefined); }} onOk={() => void save()}>
      {editor && <Form layout="vertical" disabled={busy}>
        {!editor.member && <Form.Item label="Nhân viên" required>
          <Select aria-label="Nhân viên thêm vào chi nhánh" showSearch optionFilterProp="label" value={editor.employeeId} placeholder="Chọn nhân viên"
            options={data?.candidates.map(c => ({ value: c.employeeId, label: `${c.name} (${c.employeeCode}) · ${rolesText(c.roles)}` }))}
            onChange={employeeId => {
              const picked = data?.candidates.find(x => x.employeeId === employeeId);
              setFailure(undefined); setEditor({ ...editor, employeeId, canDentist: !!picked && isDentist(picked.roles) });
            }} />
        </Form.Item>}
        {!stopping && <>
          <Form.Item extra={isDentist(editorRoles) ? 'Bác sĩ nhận khám được đặt lịch hẹn và xếp lịch khám tại chi nhánh.' : 'Chỉ tài khoản có vai trò Nha sĩ mới nhận khám.'}>
            <Checkbox checked={editor.canDentist && isDentist(editorRoles)} disabled={!isDentist(editorRoles)}
              onChange={e => setEditor({ ...editor, canDentist: e.target.checked })}>Nhận khám (bác sĩ)</Checkbox>
          </Form.Item>
          <Form.Item>
            <Checkbox checked={editor.canManageSchedules} onChange={e => setEditor({ ...editor, canManageSchedules: e.target.checked })}>
              Quản lý lịch làm việc của chi nhánh</Checkbox>
          </Form.Item>
        </>}
        {stopping && <Alert type="warning" showIcon style={{ marginBottom: 12 }}
          message="Nhân viên sẽ không còn được đặt lịch, xếp lịch hay thao tác theo nhóm quyền tại chi nhánh này." />}
        <Form.Item label={stopping ? 'Lý do ngừng' : 'Lý do (không bắt buộc)'} required={stopping}>
          <Input.TextArea aria-label="Lý do thay đổi nhân sự" rows={2} maxLength={1000} value={editor.reason}
            onChange={e => setEditor({ ...editor, reason: e.target.value })} />
        </Form.Item>
      </Form>}
      {failure && <Alert type="error" showIcon role="alert"
        message={failure.code === 'MSG41' ? 'Chi nhánh vừa được thay đổi ở nơi khác. Danh sách đã được tải lại; kiểm tra rồi lưu tiếp.' : failure.message}
        description={failure.blockers?.length ? <ul style={{ paddingLeft: 18, margin: 0 }}>{failure.blockers.map((b, i) =>
          <li key={i}><Tag color="red">{b.count}</Tag><strong>{blockerLabels[b.kind] ?? b.kind}:</strong> {b.message} <Link to={b.navigationUrl}>Mở để xử lý</Link></li>)}</ul> : undefined} />}
    </Modal>
  </>;
}

import { AppstoreOutlined, BankOutlined, ExperimentOutlined, RightOutlined, SearchOutlined, FileSearchOutlined, HistoryOutlined, MedicineBoxOutlined, SafetyCertificateOutlined, SettingOutlined, ShopOutlined, TeamOutlined } from '@ant-design/icons';
import { Alert, Button, Card, Form, Input, Modal, Result, Select, Space, Table, Typography } from 'antd';
import CommercialTreatmentPage from '../treatment/CommercialTreatmentPage';
import { useEffect, useRef, useState, type ReactNode } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { api } from '../../services/api';
import { useAuth } from '../authentication/AuthContext';
import GeneralSettingsPanel from './GeneralSettingsPanel';
import ReferenceCatalogPanel from './ReferenceCatalogPanel';
import SupplyCatalogPanel from './SupplyCatalogPanel';
import SettingsAuditPanel from './SettingsAuditPanel';
import { downloadExport } from './exportFile';
import AccessGroupsPanel from './AccessGroupsPanel';
import BranchesPanel from './BranchesPanel';
import type { SettingsCapabilities } from './generalSettings';
import './systemSettings.css';
import { errorMessage } from '../../services/errors';

type Kind = 'materials' | 'material-categories';
type Row = { id: string; name: string; version: number; categoryId?: string; categoryName?: string; itemCount?: number; usageUnit?: string | null };
type Page = { items: Row[]; total: number; page: number; pageSize: number };
type Values = { name: string; categoryId?: string; usageUnit?: string };
const base = '/api/system-settings';
const referenceKinds = ['diagnoses', 'patient-sources', 'occupations', 'intake-history', 'care-types', 'expense-categories', 'customer-groups'];

async function allCategories() {
  const result: Row[] = [];
  for (let page = 1; ; page++) {
    const batch = await api<Page>(`${base}/material-categories?page=${page}&pageSize=100`);
    result.push(...batch.items);
    if (!batch.items.length || result.length >= batch.total) return result;
  }
}

// S58 shell (DCMS-120): 11 standard groups in exact order, deep link /settings/{section}.
export default function SystemSettingsPage() {
  const { user } = useAuth();
  const { section } = useParams<{ section?: string }>();
  const [search] = useSearchParams();
  const navigate = useNavigate();
  const [modal, modalContext] = Modal.useModal();

  const [capabilities, setCapabilities] = useState<SettingsCapabilities | null>(null);
  const [error, setError] = useState<string>();
  const [revision, setRevision] = useState(0);
  const [query, setQuery] = useState('');
  const dirty = useRef(false);

  const owner = user?.effectiveRoles.includes('ClinicOwner') ?? false;
  const has = (p: string) => owner || (user?.permissions.includes(p) ?? false);

  useEffect(() => {
    let live = true;
    setError(undefined);
    void api<SettingsCapabilities>('/api/system-settings/settings/capabilities')
      .then(v => { if (live) setCapabilities(v); })
      .catch(e => { if (live) setError(errorMessage(e)); });
    return () => { live = false; };
  }, [revision]);

  if (error) return <Alert type="error" showIcon message={error} action={<Button onClick={() => setRevision(v => v + 1)}>Thử lại</Button>} />;
  if (!capabilities) return <Card loading />;

  // 11 standard groups in exact order
  const tabs = [
    // 1. general
    ...(capabilities.sections.some(x => x.key === 'general') || has('settings.general.read')
      ? [{ key: 'general', label: 'Thiết lập chung', children: <GeneralSettingsPanel onDirtyChange={v => { dirty.current = v; }} /> }]
      : []),

    // 2. diagnoses: the card opens every reference catalog the user can read (ReferenceCatalogPanel menu).
    // settings.read alone opens the settings shell, not a catalog, so it must not show this card.
    ...(referenceKinds.some(k => has(`catalog.${k}.read`))
      ? [{ key: 'diagnoses', label: 'Chẩn đoán / Tên bệnh', children: <ReferenceCatalogPanel initialKind="diagnoses" /> }]
      : []),

    // 12. treatment-services (moved from the Chuyên môn menu)
    ...(has('treatment.prices.read') || has('treatment.commercial.read')
      ? [{ key: 'treatment-services', label: 'Dịch vụ điều trị', children: <CommercialTreatmentPage /> }]
      : []),

    // 4. material-suppliers
    ...(has('catalog.providers.read')
      ? [{ key: 'material-suppliers', label: 'Công ty cung cấp vật liệu', children: <SupplyCatalogPanel initialKey="suppliers" /> }]
      : []),

    // 5. materials
    ...(has('catalog.materials.read')
      ? [{ key: 'materials', label: 'Loại dụng cụ / Vật liệu', children: <MaterialCatalog /> }]
      : []),

    // 6. lab-providers
    ...(has('catalog.lab-work-types.read') || has('catalog.providers.read')
      ? [{ key: 'lab-providers', label: 'Công ty labo', children: <SupplyCatalogPanel initialKey="labs" /> }]
      : []),

    // 7. lab-work-types
    ...(has('catalog.lab-work-types.read')
      ? [{ key: 'lab-work-types', label: 'Loại công việc labo', children: <SupplyCatalogPanel initialKey="lab-work-types" /> }]
      : []),

    // 8. customer-groups
    ...(has('catalog.customer-groups.read') || owner
      ? [{ key: 'customer-groups', label: 'Nhóm khách hàng', children: <ReferenceCatalogPanel initialKind="customer-groups" /> }]
      : []),

    // 9. medicines
    ...(has('catalog.medicines.read')
      ? [{ key: 'medicines', label: 'Thuốc / Dược phẩm', children: <SupplyCatalogPanel initialKey="medicines" /> }]
      : []),

    // 10. access-groups
    ...(user?.permissions.includes('access-groups.read') || owner
      ? [{ key: 'access-groups', label: 'Phân quyền truy cập', children: <AccessGroupsPanel /> }]
      : []),

    // 11. branches
    ...(has('branches.read') || owner
      ? [{ key: 'branches', label: 'Chi nhánh & Ghế điều trị', children: <BranchesPanel /> }]
      : []),

    // 12. settings history (DCMS-132)
    ...(capabilities.sections.some(x => x.key === 'audit') || has('settings.audit.read')
      ? [{ key: 'audit', label: 'Lịch sử thiết lập', children: <SettingsAuditPanel /> }]
      : []),
  ];

  if (!tabs.length) {
    return <Result status="403" title="Bạn không có quyền thực hiện thao tác này." extra={<Link to="/">Về trang chủ</Link>} />;
  }

  // Current active section resolution: from route param :section, or ?tab= query param, or first available tab
  const requestedKey = section || search.get('tab');
  const current = tabs.find(x => x.key === requestedKey);

  function change(key: string) {
    const go = () => {
      dirty.current = false;
      navigate(key ? `/settings/${key}` : '/settings', { replace: !!key });
    };
    if (!dirty.current) {
      go();
      return;
    }
    modal.confirm({
      title: 'Bỏ thay đổi chưa lưu?',
      content: 'Thiết lập hoặc bản nhập vừa sửa sẽ không được lưu nếu bạn chuyển mục.',
      okText: 'Bỏ thay đổi',
      cancelText: 'Tiếp tục sửa',
      onOk: go,
    });
  }

  const meta: Record<string, { icon: ReactNode; desc: string }> = {
    general: { icon: <SettingOutlined />, desc: 'Thời gian chờ phiên, tiền tố mã và các tùy chọn chung của phòng khám' },
    branches: { icon: <BankOutlined />, desc: 'Chi nhánh, ghế điều trị và thông tin liên hệ' },
    'customer-groups': { icon: <TeamOutlined />, desc: 'Phân nhóm khách hàng để chăm sóc và thống kê' },
    diagnoses: { icon: <FileSearchOutlined />, desc: 'Danh mục chẩn đoán, tên bệnh và loại chăm sóc khách hàng' },
    'treatment-services': { icon: <MedicineBoxOutlined />, desc: 'Giá tham chiếu và duyệt giảm trừ cho dịch vụ điều trị' },
    medicines: { icon: <MedicineBoxOutlined />, desc: 'Danh mục thuốc, hoạt chất và đơn vị tính' },
    'material-suppliers': { icon: <ShopOutlined />, desc: 'Công ty cung cấp dụng cụ và vật liệu cho phòng khám' },
    materials: { icon: <ExperimentOutlined />, desc: 'Loại dụng cụ, vật liệu và nhóm vật tư' },
    'lab-providers': { icon: <ShopOutlined />, desc: 'Công ty labo hợp tác làm răng giả, phục hình' },
    'lab-work-types': { icon: <ExperimentOutlined />, desc: 'Các loại công việc đặt labo và đơn giá tham chiếu' },
    'access-groups': { icon: <SafetyCertificateOutlined />, desc: 'Nhóm quyền và phân quyền truy cập cho nhân viên' },
    audit: { icon: <HistoryOutlined />, desc: 'Lịch sử thay đổi các thiết lập hệ thống' },
  };
  const plain = (label: string) => label.replace(/^\d+\.\s*/, '');
  const groups = [
    { name: 'Phòng khám', tone: 'blue', keys: ['general', 'branches', 'customer-groups'] },
    { name: 'Danh mục chuyên môn', tone: 'teal', keys: ['diagnoses', 'treatment-services', 'medicines'] },
    { name: 'Vật liệu và labo', tone: 'amber', keys: ['material-suppliers', 'materials', 'lab-providers', 'lab-work-types'] },
    { name: 'Bảo mật và lịch sử', tone: 'violet', keys: ['access-groups', 'audit'] },
  ].map(g => ({ ...g, items: g.keys.map(k => tabs.find(t => t.key === k)).filter((t): t is (typeof tabs)[number] => !!t) })).filter(g => g.items.length > 0);
  const fold = (v: string) => v.normalize('NFD').replace(/[̀-ͯ]/g, '').replace(/đ/g, 'd').toLowerCase();
  const needle = fold(query.trim());
  const matches = (t: (typeof tabs)[number]) => !needle || fold(plain(t.label)).includes(needle) || fold(meta[t.key]?.desc ?? '').includes(needle);
  const shown = groups.map(g => ({ ...g, items: g.items.filter(matches) })).filter(g => g.items.length > 0);
  const group = current ? groups.find(g => g.items.some(t => t.key === current.key)) : undefined;
  const total = groups.reduce((n, g) => n + g.items.length, 0);

  const nav = <nav className="settings-nav" aria-label="Mục thiết lập">
    <Input className="settings-nav-search" allowClear prefix={<SearchOutlined />} aria-label="Tìm mục thiết lập"
      placeholder="Tìm mục thiết lập…" value={query} onChange={e => setQuery(e.target.value)} />
    <button type="button" className={`settings-nav-item${current ? '' : ' is-active'}`} aria-current={current ? undefined : 'page'}
      aria-label="Quay lại thiết lập hệ thống" onClick={() => change('')}>
      <span className="settings-nav-icon"><AppstoreOutlined /></span><span>Tổng quan</span>
    </button>
    {shown.map(g => <div key={g.name} className={`settings-nav-group tone-${g.tone}`}>
      <div className="settings-nav-heading">{g.name}</div>
      {g.items.map(t => <button key={t.key} type="button" className={`settings-nav-item${current?.key === t.key ? ' is-active' : ''}`}
        aria-current={current?.key === t.key ? 'page' : undefined} onClick={() => change(t.key)}>
        <span className="settings-nav-icon">{meta[t.key]?.icon}</span><span>{plain(t.label)}</span>
      </button>)}
    </div>)}
    {shown.length === 0 && <Typography.Text type="secondary" className="settings-nav-empty">Không có mục phù hợp.</Typography.Text>}
  </nav>;

  return (
    <div className="system-settings-page">
      {modalContext}
      <header className="settings-hero">
        <div>
          <Typography.Title level={2}>Thiết lập hệ thống</Typography.Title>
          <Typography.Text type="secondary">Cấu hình phòng khám, danh mục chuyên môn, vật liệu và phân quyền.</Typography.Text>
        </div>
        <Select className="settings-mobile-picker" aria-label="Chọn mục thiết lập" value={current?.key ?? ''} onChange={v => change(String(v))}
          options={[{ value: '', label: 'Tổng quan' }, ...groups.map(g => ({ label: g.name, options: g.items.map(t => ({ value: t.key, label: plain(t.label) })) }))]} />
      </header>
      <div className="settings-layout">
        <aside className="settings-aside">{nav}</aside>
        <main className="settings-main">
          {!current ? <>
            <div className="settings-overview-head">
              <Typography.Title level={4}>Tổng quan</Typography.Title>
              <Typography.Text type="secondary">{total} mục thiết lập bạn có quyền truy cập</Typography.Text>
            </div>
            {shown.length === 0 && <Typography.Paragraph type="secondary">Không có mục phù hợp.</Typography.Paragraph>}
            {shown.map(g => <section key={g.name} className={`settings-group tone-${g.tone}`}>
              <h3 className="settings-group-title">{g.name}<span>{g.items.length}</span></h3>
              <div className="settings-card-grid">
                {g.items.map(t => <button key={t.key} type="button" className="settings-card" onClick={() => change(t.key)}>
                  <span className="settings-card-icon" aria-hidden="true">{meta[t.key]?.icon}</span>
                  <span className="settings-card-text"><strong>{plain(t.label)}</strong><small>{meta[t.key]?.desc}</small></span>
                  <RightOutlined className="settings-card-arrow" aria-hidden="true" />
                </button>)}
              </div>
            </section>)}
          </> : <section className={`settings-panel tone-${group?.tone ?? 'blue'}`}>
            <div className="settings-panel-head">
              <span className="settings-panel-icon" aria-hidden="true">{meta[current.key]?.icon}</span>
              <div>
                {group && <div className="settings-panel-eyebrow">{group.name}</div>}
                <Typography.Title level={3}>{plain(current.label)}</Typography.Title>
                <Typography.Text type="secondary">{meta[current.key]?.desc}</Typography.Text>
              </div>
            </div>
            <div className="settings-panel-body" key={current.key}>{current.children}</div>
          </section>}
        </main>
      </div>
    </div>
  );
}

function MaterialCatalog() {
  const { user } = useAuth();
  const allowed = user?.accountType === 'Staff' && user.permissions.includes('catalog.materials.read');
  const canCreate = user?.permissions.includes('catalog.materials.create'), canUpdate = user?.permissions.includes('catalog.materials.update'), canDelete = user?.permissions.includes('catalog.materials.deactivate');
  const [kind, setKind] = useState<Kind>('materials'), [query, setQuery] = useState(''), [search, setSearch] = useState('');
  const [categoryId, setCategoryId] = useState<string>(), [page, setPage] = useState(1), [size, setSize] = useState(20);
  const [data, setData] = useState<Page | null>(null), [loading, setLoading] = useState(false), [error, setError] = useState<string>();
  const [categories, setCategories] = useState<Row[] | null>(null), [categoryError, setCategoryError] = useState<string>();
  const [revision, setRevision] = useState(0);
  const [dialog, setDialog] = useState<{ kind: Kind; row?: Row } | null>(null), [deleting, setDeleting] = useState<{kind: Kind; row: Row} | null>(null);
  const [formError, setFormError] = useState<string>(), [deleteError, setDeleteError] = useState<string>();
  const [busy, setBusy] = useState(false), guard = useRef(false);
  const pending = useRef<{ body: string; key: string } | null>(null), deletePending = useRef<{body: string; key: string} | null>(null);
  const [form] = Form.useForm<Values>();
  useEffect(() => {
    if (!allowed) return;
    let live = true; setLoading(true); setError(undefined);
    const params = new URLSearchParams({ q: query, page: String(page), pageSize: String(size) });
    if (kind === 'materials' && categoryId) params.set('categoryId', categoryId);
    void api<Page>(`${base}/${kind}?${params}`).then(v => {
      if (!live) return;
      if (!v.items.length && v.total && page > 1) { setPage(Math.max(1, Math.ceil(v.total/size))); return; }
      setData(v);
    }).catch(e => { if (live) { setError(e.message); setData(null); } }).finally(() => { if (live) setLoading(false); });
    return () => { live = false; };
  }, [allowed, kind, query, categoryId, page, size, revision]);
  useEffect(() => {
    if (!allowed) return;
    let live = true; setCategoryError(undefined);
    void allCategories().then(v => { if (live) setCategories(v); }).catch(e => { if (live) { setCategoryError(e.message); setCategories(null); } });
    return () => { live = false; };
  }, [allowed, revision]);
  function tab(value: string) { setKind(value as Kind); setPage(1); setQuery(''); setSearch(''); setCategoryId(undefined); setData(null); }
  const [exportError, setExportError] = useState<string>();
  async function exportMaterials() {
    setExportError(undefined);
    const params = new URLSearchParams({ q: query }); if (categoryId) params.set('categoryId', categoryId);
    try { await downloadExport(`${base}/materials/export?${params}`, 'danh-muc-vat-lieu.xlsx'); }
    catch (e) { setExportError(errorMessage(e)); }
  }
  function open(row?: Row) {
    pending.current = null; setFormError(undefined); form.resetFields();
    form.setFieldsValue({ name: row?.name ?? '', categoryId: row?.categoryId, usageUnit: row?.usageUnit ?? undefined }); setDialog({kind, row});
  }
  async function save(values: Values) {
    if (guard.current) return;
    const body = JSON.stringify(values);
    if (pending.current?.body !== body) pending.current = { body, key: crypto.randomUUID() };
    guard.current = true; setBusy(true); setFormError(undefined);
    const isEdit = dialog?.row !== undefined;
    const path = isEdit ? `${base}/${dialog!.kind}/${dialog!.row!.id}` : `${base}/${dialog!.kind}`;
    try {
      await api(path, { method: isEdit ? 'PUT' : 'POST', body: JSON.stringify({ ...values, requestKey: pending.current.key, expectedVersion: dialog?.row?.version ?? 0 }) });
      setDialog(null); setRevision(v => v + 1);
    } catch (e) { setFormError(errorMessage(e)); }
    finally { guard.current = false; setBusy(false); }
  }
  async function remove() {
    if (!deleting || guard.current) return;
    const body = JSON.stringify({ reason: 'Xóa danh mục' });
    if (deletePending.current?.body !== body) deletePending.current = { body, key: crypto.randomUUID() };
    guard.current = true; setBusy(true); setDeleteError(undefined);
    try {
      await api(`${base}/${deleting.kind}/${deleting.row.id}`, { method: 'DELETE', body: JSON.stringify({ requestKey: deletePending.current.key, expectedVersion: deleting.row.version }) });
      setDeleting(null); setRevision(v => v + 1);
    } catch (e) { setDeleteError(errorMessage(e)); }
    finally { guard.current = false; setBusy(false); }
  }
  if (!allowed) return <Result status="403" title="Bạn không có quyền xem danh mục này." />;
  return <div>
    <div style={{ display: 'flex', justifyContent: 'space-between', gap: 12, flexWrap: 'wrap', marginBottom: 16 }}>
      <Space wrap>
        <Button type={kind === 'materials' ? 'primary' : 'default'} onClick={() => tab('materials')}>Dụng cụ / Vật liệu</Button>
        <Button type={kind === 'material-categories' ? 'primary' : 'default'} onClick={() => tab('material-categories')}>Nhóm dụng cụ / vật liệu</Button>
      </Space>
      <Space wrap>
        <Input.Search allowClear maxLength={100} placeholder="Tìm theo tên..." value={search} style={{ width: 240 }}
          onChange={e => setSearch(e.target.value)} onSearch={v => { setQuery(v.trim()); setPage(1); }} />
        {kind === 'materials' && <Select allowClear placeholder="Lọc theo nhóm" style={{ width: 200 }} value={categoryId}
          onChange={v => { setCategoryId(v); setPage(1); }} options={categories?.map(c => ({ value: c.id, label: c.name }))} />}
        {canCreate && <Button type="primary" onClick={() => open()}>+ Thêm mới</Button>}
        {kind === 'materials' && user?.permissions.includes('catalog.materials.export') && <Button disabled={busy} onClick={() => void exportMaterials()}>Xuất Excel</Button>}
      </Space>
    </div>
    {error && <Alert type="error" showIcon message={error} style={{ marginBottom: 16 }} />}
    {exportError && <Alert type="error" showIcon closable message={exportError} onClose={() => setExportError(undefined)} style={{ marginBottom: 16 }} />}
    {categoryError && <Alert type="warning" showIcon message={`Không tải được nhóm vật liệu: ${categoryError}`} style={{ marginBottom: 16 }} />}
    <Table
      loading={loading}
      dataSource={data?.items}
      rowKey="id"
      pagination={{ current: page, pageSize: size, total: data?.total ?? 0, showSizeChanger: true, pageSizeOptions: [20, 50, 100],
        onChange: (p, s) => { setPage(s !== size ? 1 : p); setSize(s); } }}
      columns={[
        { title: 'Tên', dataIndex: 'name' },
        ...(kind === 'materials' ? [{ title: 'Nhóm', dataIndex: 'categoryName' }, { title: 'Đơn vị sử dụng', dataIndex: 'usageUnit' }] : []),
        ...(canUpdate || canDelete ? [{
          title: 'Thao tác',
          render: (_: any, r: Row) => <Space>
            {canUpdate && <Button size="small" onClick={() => open(r)}>Sửa</Button>}
            {canDelete && <Button size="small" danger onClick={() => setDeleting({ kind, row: r })}>Ngừng dùng</Button>}
          </Space>
        }] : [])
      ]}
    />
    <Modal open={dialog !== null} title={dialog?.row ? 'Sửa' : 'Thêm mới'} onCancel={() => setDialog(null)} onOk={() => form.submit()} confirmLoading={busy}>
      {formError && <Alert type="error" showIcon message={formError} style={{ marginBottom: 12 }} />}
      <Form form={form} layout="vertical" onFinish={save}>
        <Form.Item name="name" label="Tên" rules={[{ required: true, message: 'Vui lòng nhập tên.' }]}><Input /></Form.Item>
        {dialog?.kind === 'materials' && (
          <>
            <Form.Item name="categoryId" label="Nhóm"><Select allowClear options={categories?.map(c => ({ value: c.id, label: c.name }))} /></Form.Item>
            <Form.Item name="usageUnit" label="Đơn vị sử dụng"><Input placeholder="cái, hộp, ống..." /></Form.Item>
          </>
        )}
      </Form>
    </Modal>
    <Modal open={deleting !== null} title={`Ngừng dùng "${deleting?.row.name ?? ''}"?`} okText="Ngừng dùng" okButtonProps={{ danger: true }}
      confirmLoading={busy} onOk={() => void remove()} onCancel={() => { if (!busy) { setDeleting(null); setDeleteError(undefined); } }}>
      {deleteError && <Alert type="error" showIcon message={deleteError} style={{ marginBottom: 12 }} />}
      <Typography.Paragraph>Mục sẽ không còn được chọn cho giao dịch mới; dữ liệu đã ghi nhận vẫn giữ nguyên.</Typography.Paragraph>
    </Modal>
  </div>;
}

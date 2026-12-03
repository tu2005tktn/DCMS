import { Table, Typography } from 'antd';

/**
 * Hiển thị dữ liệu trước/sau của một dòng nhật ký dưới dạng bảng "Thông tin | Trước | Sau"
 * thay cho JSON thô. Chỉ liệt kê trường thay đổi (khi có cả trước và sau).
 */

const fieldLabels: Record<string, string> = {
  fullName: 'Họ tên', name: 'Tên', userName: 'Tên đăng nhập', email: 'Email', phone: 'Số điện thoại', phoneNumber: 'Số điện thoại',
  birthDate: 'Ngày sinh', dateOfBirth: 'Ngày sinh', gender: 'Giới tính', address: 'Địa chỉ', note: 'Ghi chú', notes: 'Ghi chú',
  reason: 'Lý do', status: 'Trạng thái', state: 'Trạng thái', active: 'Đang hoạt động', isActive: 'Đang hoạt động', locked: 'Bị khóa',
  roles: 'Vai trò', role: 'Vai trò', branchId: 'Chi nhánh', branchIds: 'Chi nhánh', branchName: 'Chi nhánh', code: 'Mã', description: 'Mô tả',
  version: 'Phiên bản', patientId: 'Bệnh nhân', patientCode: 'Mã bệnh nhân', accessGroupId: 'Nhóm quyền', accessGroupName: 'Nhóm quyền',
  price: 'Giá', unit: 'Đơn vị', quantity: 'Số lượng', relationship: 'Quan hệ', publicNote: 'Nội dung gửi người dùng',
  createdAt: 'Tạo lúc', updatedAt: 'Cập nhật lúc', settings: 'Thiết lập', nextCode: 'Mã kế tiếp', permissions: 'Quyền',
};

function label(path: string) {
  const parts = path.split('.');
  return parts.map(part => fieldLabels[part] ?? part.replace(/([a-z])([A-Z])/g, '$1 $2')).join(' › ');
}

function parse(value: unknown): unknown {
  if (typeof value !== 'string') return value;
  try { return JSON.parse(value); } catch { return value; }
}

function flatten(value: unknown, prefix = '', out: Record<string, unknown> = {}): Record<string, unknown> {
  if (value && typeof value === 'object' && !Array.isArray(value)) {
    for (const [key, child] of Object.entries(value as Record<string, unknown>)) flatten(child, prefix ? `${prefix}.${key}` : key, out);
  } else if (prefix) out[prefix] = value;
  return out;
}

function show(value: unknown): string {
  if (value === undefined || value === null || value === '') return '—';
  if (typeof value === 'boolean') return value ? 'Có' : 'Không';
  if (Array.isArray(value)) return value.length ? value.map(item => typeof item === 'object' ? Object.values(item ?? {}).join(' ') : String(item)).join(', ') : '—';
  if (typeof value === 'string' && /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}/.test(value)) {
    const date = new Date(value);
    if (!Number.isNaN(date.getTime())) return date.toLocaleString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' });
  }
  return String(value);
}

export default function AuditDiff({ before, after }: { before: unknown; after: unknown }) {
  const b = flatten(parse(before)), a = flatten(parse(after));
  const both = Object.keys(b).length > 0 && Object.keys(a).length > 0;
  const keys = [...new Set([...Object.keys(b), ...Object.keys(a)])]
    .filter(key => !both || show(b[key]) !== show(a[key]));
  if (!keys.length) return <Typography.Text type="secondary">Không có thay đổi dữ liệu.</Typography.Text>;
  return <Table size="small" pagination={false} rowKey="key" className="audit-diff-table"
    dataSource={keys.map(key => ({ key, field: label(key), before: show(b[key]), after: show(a[key]) }))}
    columns={[
      { title: 'Thông tin', dataIndex: 'field', width: '30%' },
      { title: 'Trước', dataIndex: 'before', render: (v: string) => <span className="audit-diff-old">{v}</span> },
      { title: 'Sau', dataIndex: 'after', render: (v: string) => <span className="audit-diff-new">{v}</span> },
    ]} />;
}

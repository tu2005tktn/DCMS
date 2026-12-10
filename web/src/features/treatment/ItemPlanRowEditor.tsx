import { Button, Input, InputNumber, Select } from 'antd';
import { useState } from 'react';
import type { ItemPlanInput, ItemPlanOptions, ItemPlanRow } from './itemPlanTypes';

export default function ItemPlanRowEditor({ initial, options, busy, onDirty, onSave, onCancel }: {
  initial: ItemPlanRow | null; options: ItemPlanOptions; busy: boolean; onDirty: () => void;
  onSave: (value: ItemPlanInput) => Promise<void>; onCancel: () => void;
}) {
  const [value, setValue] = useState<ItemPlanInput>(() => initial
    ? { serviceId: initial.serviceId, estimatedMinutes: initial.estimatedMinutes, note: initial.note, costVnd: initial.costVnd }
    : { serviceId: 0, estimatedMinutes: null, note: null, costVnd: 0 });
  const [issues, setIssues] = useState<string[]>([]);
  function update(patch: Partial<ItemPlanInput>) { setValue(v => ({ ...v, ...patch })); onDirty(); setIssues([]); }
  const services = [...options.services];
  if (initial && !services.some(x => x.id === initial.serviceId)) services.push({ id: initial.serviceId, name: `${initial.serviceName} (đã ngừng)`, referenceUnitPriceVnd: null });
  async function save() {
    const errors: string[] = [];
    if (!value.serviceId) errors.push('Chọn điều trị/dịch vụ.');
    if (value.estimatedMinutes !== null && (!Number.isInteger(value.estimatedMinutes) || value.estimatedMinutes < 1 || value.estimatedMinutes > 480)) errors.push('Thời gian dự kiến phải là số phút nguyên từ 1 đến 480.');
    if (value.costVnd == null || !Number.isInteger(value.costVnd) || value.costVnd < 0 || value.costVnd > 999999999999) errors.push('Chi phí phải là số VND nguyên không âm, tối đa 999999999999.');
    if ((value.note?.length ?? 0) > 1000) errors.push('Ghi chú tối đa 1.000 ký tự.');
    setIssues(errors); if (!errors.length) await onSave(value);
  }
  return <tr className="item-plan-edit-row" aria-label={initial ? 'Sửa hạng mục' : 'Thêm hạng mục'}>
    <td><Select disabled={busy} aria-label="Điều trị/dịch vụ" showSearch optionFilterProp="label" placeholder="Chọn dịch vụ" value={value.serviceId || undefined}
      options={services.map(x => ({ value: x.id, label: x.name }))} onChange={id => {
        const selected = options.services.find(x => x.id === id);
        update({ serviceId: id, ...(selected?.referenceUnitPriceVnd != null ? { costVnd: selected.referenceUnitPriceVnd } : {}) });
      }} /></td>
    <td><InputNumber disabled={busy} aria-label="Thời gian dự kiến (phút)" changeOnBlur={false} value={value.estimatedMinutes} onChange={v => update({ estimatedMinutes: v })} /></td>
    <td><Input.TextArea disabled={busy} aria-label="Ghi chú" rows={2} maxLength={1000} value={value.note ?? ''} onChange={e => update({ note: e.target.value || null })} /></td>
    <td><InputNumber<number> disabled={busy} aria-label="Chi phí" changeOnBlur={false} decimalSeparator="," value={value.costVnd}
      formatter={v => (v == null ? '' : `${v}`.replace(/\B(?=(\d{3})+(?!\d))/g, '.'))}
      parser={v => Number((v ?? '').replace(/[^\d]/g, '') || '0')}
      onChange={v => update({ costVnd: v as number })} /></td>
    <td><Button disabled={busy} loading={busy} type="primary" aria-label="Đồng ý" onClick={() => void save()}>✓</Button>
      <Button disabled={busy} aria-label="Hủy sửa hạng mục" onClick={onCancel}>×</Button>
      {!!issues.length && <ul role="alert">{issues.map(x => <li key={x}>{x}</li>)}</ul>}</td>
  </tr>;
}

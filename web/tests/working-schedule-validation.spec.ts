import { expect, test } from '@playwright/test';
import { validateSchedulePeriods } from '../src/features/working-schedules/validation';
import type { Period } from '../src/features/working-schedules/contracts';

const sample: Period[] = [
  { day: 0, startMinute: 480, endMinute: 1020, kind: 'Work', reason: '' },
  { day: 0, startMinute: 720, endMinute: 780, kind: 'Break', reason: 'Nghỉ trưa' },
  { day: 0, startMinute: 900, endMinute: 930, kind: 'Break', reason: 'Họp nội bộ' },
];
test('reported Work and Break sample is valid', () => expect(validateSchedulePeriods(sample)).toEqual([]));
test('forgotten Work type identifies overlapping interval numbers and correction', () => {
  const errors = validateSchedulePeriods(sample.map((p, i) => i === 1 ? { ...p, kind: 'Work' } : p));
  expect(errors).toHaveLength(1); expect(errors[0]).toContain('Khoảng 1 (Thứ 2)'); expect(errors[0]).toContain('Khoảng 2 (Thứ 2)'); expect(errors[0]).toContain('đổi Loại khoảng');
});
test('reversed clock explains actual 24 hour values', () => {
  expect(validateSchedulePeriods([{ ...sample[0], endMinute: 300 }])[0]).toContain('kết thúc 05:00 phải sau bắt đầu 08:00');
});
test('exclusions need reasons and must fit one work interval', () => {
  const errors = validateSchedulePeriods([sample[0], { ...sample[1], endMinute: 1080, reason: '' }]);
  expect(errors.some(e => e.includes('nhập lý do'))).toBe(true); expect(errors.some(e => e.includes('nằm hoàn toàn'))).toBe(true);
});
test('all seven days are validated, exclusions cannot overlap and grid is enforced', () => {
  expect(validateSchedulePeriods([...sample, { ...sample[0], day: 1, endMinute: 480 }]).some(e => e.includes('Thứ 3'))).toBe(true);
  expect(validateSchedulePeriods([sample[0], sample[1], { ...sample[2], startMinute: 750, endMinute: 795 }]).some(e => e.includes('chồng nhau'))).toBe(true);
  expect(validateSchedulePeriods([{ ...sample[0], startMinute: 481 }]).some(e => e.includes('15 phút'))).toBe(true);
});

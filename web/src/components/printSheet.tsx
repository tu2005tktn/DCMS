// Small helpers shared by the printed clinical forms (phiếu đồng ý điều trị, phiếu chỉ định cận lâm sàng).
// Layout and @media print rules live in printSheet.css.
import { genderLabels, type Gender } from '../features/patients/types';
import './printSheet.css';

export const DOTS = '..............................................';

/** 2026-03-14 → 14/03/2026 */
export const vnDate = (value: string) => { const [y, m, d] = value.slice(0, 10).split('-'); return `${d}/${m}/${y}`; };

/** "Ngày 08 tháng 12 năm 2026" for today in the clinic's time zone. */
export function todayParts() {
  const [y, m, d] = new Date().toLocaleDateString('sv-SE', { timeZone: 'Asia/Ho_Chi_Minh' }).split('-');
  return `Ngày ${d} tháng ${m} năm ${y}`;
}

/** Whole years on the given day, or null without a birth date. */
export function ageOn(birthDate: string | null, today = new Date()) {
  if (!birthDate) return null;
  const [y, m, d] = birthDate.slice(0, 10).split('-').map(Number);
  let age = today.getFullYear() - y;
  if (today.getMonth() + 1 < m || (today.getMonth() + 1 === m && today.getDate() < d)) age--;
  return age;
}

export const genderText = (gender: string | null) => gender ? genderLabels[gender as Gender] ?? gender : null;

/** "Label: value", or a dotted line to fill in by hand when the value is missing. */
export function PrintLine({ label, value }: { label: string; value?: string | null }) {
  return <p className="print-line"><span>{label}:</span> {value ? <strong>{value}</strong> : <span className="print-dots">{DOTS}</span>}</p>;
}

/** Name, birth date (age) and gender on one line. */
export function PatientIdentity({ name, birthDate, gender }: { name: string; birthDate: string | null; gender: string | null }) {
  const age = ageOn(birthDate);
  return <p className="print-line"><span>Họ và tên:</span> <strong>{name}</strong>
    {' · '}<span>Ngày sinh:</span> {birthDate ? <strong>{vnDate(birthDate)}{age !== null ? ` (${age} tuổi)` : ''}</strong> : <span className="print-dots">..............</span>}
    {' · '}<span>Giới tính:</span> <strong>{genderText(gender) ?? '......'}</strong></p>;
}

/** Branch block on the left and reference lines on the right. */
export function PrintHead({ branchName, branchAddress, branchPhone, refs }: {
  branchName: string; branchAddress: string | null; branchPhone: string | null; refs: [string, string | null | undefined][];
}) {
  return <header className="print-head">
    <div className="print-unit">
      <p><strong>{branchName}</strong></p>
      {branchAddress && <p>Địa chỉ: {branchAddress}</p>}
      {branchPhone && <p>Điện thoại: {branchPhone}</p>}
    </div>
    <div className="print-book">{refs.filter(([, value]) => value).map(([label, value]) => <p key={label}>{label}: <strong>{value}</strong></p>)}</div>
  </header>;
}

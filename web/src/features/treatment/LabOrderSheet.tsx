import { PrintHead, PrintLine, genderText, todayParts, vnDate } from '../../components/printSheet';

// Tờ phiếu labo in ra giấy A4. Chỉ hiện khi in; trên màn hình người dùng thấy form nhập liệu trong LabOrderModal.
export type LabBranch = { name: string; address: string | null; phone: string | null };
export type LabSheetData = {
  code: string; orderedOn: string; dueOn: string; deliveredOn: string; dentistName?: string; labName?: string; workName: string;
  margins: [string, string | undefined][]; bridgeShapes: string[]; isChild: boolean; teeth: string[]; rows: { upper: string[]; lower: string[] };
  shade: Record<string, string>; note: string; material: string; quantity: number; totalFeeVnd: number; paidVnd: number; warranty: string;
};
const money = (value: number) => `${value.toLocaleString('vi-VN')} ₫`;

function TeethRow({ teeth, selected }: { teeth: string[]; selected: string[] }) {
  return <tr>{teeth.map((tooth, i) => <td key={tooth} className={i === teeth.length / 2 ? 'mid' : undefined}>
    <span className={selected.includes(tooth) ? 'on' : undefined}>{tooth}</span></td>)}</tr>;
}

export default function LabOrderSheet({ branch, patient, data: d }: {
  branch?: LabBranch; patient: { name: string; code: string; age: number | null; gender: string | null }; data: LabSheetData;
}) {
  const all = [...d.rows.upper, ...d.rows.lower];
  const teeth = all.filter(tooth => d.teeth.includes(tooth));
  const margins = d.margins.filter(([, value]) => value).map(([label, value]) => `${label}: ${value}`).join('; ');
  const rows: [string, string][] = [
    ['Công việc labo', d.workName], ['Răng', teeth.length ? `${teeth.join(', ')}${d.isChild ? ' (răng sữa)' : ''}` : ''],
    ['Chất liệu', d.material], ['Số lượng', `${d.quantity}`], ['Đường hoàn tất', margins], ['Nhịp cầu răng', d.bridgeShapes.join(', ')],
    ['Bảo hành', d.warranty], ['Ghi chú', d.note], ['Tổng phí', money(d.totalFeeVnd)], ['Đã trả', money(d.paidVnd)],
  ];
  return <section className="print-sheet lab-sheet">
    <PrintHead branchName={branch?.name ?? ''} branchAddress={branch?.address ?? null} branchPhone={branch?.phone ?? null}
      refs={[['Mã phiếu', d.code], ['Ngày lập', d.orderedOn && vnDate(d.orderedOn)], ['Hẹn trả', d.dueOn && vnDate(d.dueOn)], ['Ngày giao', d.deliveredOn && vnDate(d.deliveredOn)]]} />
    <div className="print-title"><h2>PHIẾU LABO</h2></div>
    <PrintLine label="Cty cung cấp" value={d.labName} />
    <PrintLine label="Bác sĩ chỉ định" value={d.dentistName} />
    <p className="print-line"><span>Khách hàng:</span> <strong>{patient.name}</strong> · <span>Mã KH:</span> <strong>{patient.code}</strong>
      {' · '}<span>Tuổi:</span> <strong>{patient.age ?? '......'}</strong> · <span>Giới tính:</span> <strong>{genderText(patient.gender) ?? '......'}</strong></p>

    <h3>Yêu cầu thực hiện</h3>
    <table className="lab-sheet-table"><tbody>{rows.filter(([, value]) => value.trim()).map(([label, value]) =>
      <tr key={label}><th scope="row">{label}</th><td>{value}</td></tr>)}</tbody></table>

    <div className="lab-sheet-charts">
      <div><h3>Sơ đồ răng</h3>
        <table className="lab-sheet-teeth"><tbody><TeethRow teeth={d.rows.upper} selected={d.teeth} /><TeethRow teeth={d.rows.lower} selected={d.teeth} /></tbody></table>
        <p className="lab-sheet-sides"><span>Phải</span><span>Trái</span></p></div>
      <div><h3>Màu răng</h3>
        <table className="lab-sheet-shade"><tbody>{[['1', '2'], ['3', '4'], ['5', '6']].map(pair =>
          <tr key={pair[0]}>{pair.map(zone => <td key={zone}><small>{zone}</small>{d.shade[zone]?.trim()}</td>)}</tr>)}</tbody></table></div>
    </div>

    <p className="print-date"><em>{todayParts()}</em></p>
    <div className="print-signs">
      <div><strong>Đại diện labo</strong><em>(Ký, ghi rõ họ tên)</em></div>
      <div><strong>Bác sĩ chỉ định</strong><em>(Ký, ghi rõ họ tên)</em><span className="print-sign-name">{d.dentistName ?? ''}</span></div>
    </div>
  </section>;
}

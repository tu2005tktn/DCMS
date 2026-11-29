// What each part of a family member's record shows. Examinations and payments use the same views as the patient's own record.
import { useState } from 'react';
import { StyleSheet, Text, View } from 'react-native';
import { Button, formatTime, palette } from '@/features/patient-link/components/LinkUi';
import PaymentList from '@/features/medical-records/PaymentList';
import { genderLabel } from '@/features/prescriptions/prescriptions.types';
import { ExaminationFields, InvestigationList } from '@/features/visit-results/ExaminationResultView';
import { visitStatusLabels } from '@/features/visit-results/visit-results.types';
import { spacing } from '@/theme/spacing';
import { displayDate, dossierStateLabel, type FamilyExamination, type FamilyPrescription, type FamilyTreatment, type RecordHeader } from './family-members.types';

export function BasicInfo({ header }: { header: RecordHeader }) {
  return <View style={styles.list}>
    <Text style={styles.section}>Thông tin cá nhân</Text>
    <Row label="Mã bệnh nhân" value={header.patientCode} />
    <Row label="Họ tên" value={header.fullName} />
    <Row label="Ngày sinh" value={displayDate(header.birthDate)} />
    <Row label="Giới tính" value={genderLabel(header.gender)} />
    <Row label="Số điện thoại" value={header.phone} />
    <Row label="Địa chỉ" value={header.address} />
    <Text style={styles.section}>Người giám hộ</Text>
    {header.guardianName ? <>
      <Row label="Họ tên" value={header.guardianName} />
      <Row label="Quan hệ" value={header.guardianRelationship} />
      <Row label="Số điện thoại" value={header.guardianPhone} />
    </> : <Text style={styles.muted}>Chưa khai báo người giám hộ.</Text>}
  </View>;
}

export function ExaminationItem({ item }: { item: FamilyExamination }) {
  const [open, setOpen] = useState(false);
  return <View style={styles.item}>
    <Text style={styles.strong}>{formatTime(item.arrivalAt)} · {item.dentistName}</Text>
    <Text style={styles.muted}>{item.branchName} · {visitStatusLabels[item.visitStatus] ?? item.visitStatus}</Text>
    {item.diagnoses.length > 0 && <Text style={styles.text}>Chẩn đoán: {item.diagnoses.join('; ')}</Text>}
    <Button title={open ? 'Ẩn kết quả khám' : 'Xem kết quả khám'} variant="secondary" onPress={() => setOpen(value => !value)} />
    {open && <View style={styles.list}>
      <ExaminationFields exam={{ ...item, findings: item.findings ?? [] }} />
      {item.investigations?.length > 0 && <><Text style={styles.section}>Cận lâm sàng</Text><InvestigationList investigations={item.investigations} /></>}
    </View>}
  </View>;
}

export function TreatmentItem({ item }: { item: FamilyTreatment }) {
  const done = item.items.filter(line => line.progress === 'Completed').length;
  return <View style={styles.item}>
    <Text style={styles.strong}>{item.diagnosis || item.code}</Text>
    <Text style={styles.muted}>{item.code} · Bắt đầu {displayDate(item.startedOn)} · {dossierStateLabel(item.state)}</Text>
    {item.items.length > 0 && <Text style={styles.text}>Đã hoàn thành {done}/{item.items.length} hạng mục</Text>}

    <Text style={styles.section}>Hạng mục bác sĩ đã làm</Text>
    {item.performedItems.length === 0 ? <Text style={styles.muted}>Chưa có hạng mục đã ghi nhận.</Text>
      : item.performedItems.map(row => <View key={row.id} style={styles.line}>
        <Text style={styles.strong}>{row.serviceName}{row.region ? ` · ${row.region}` : ''}</Text>
        <Text style={styles.muted}>{new Date(row.performedAt).toLocaleDateString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' })} · {row.quantity} {row.unit}</Text>
        {!!row.outcome && <Text style={styles.muted}>Kết quả: {row.outcome}</Text>}
      </View>)}

    <Text style={styles.section}>Kế hoạch đã đồng ý</Text>
    {item.items.length === 0 ? <Text style={styles.muted}>Chưa có hạng mục đã đồng ý.</Text>
      : item.items.map((line, index) => <View key={index} style={styles.line}>
        <Text style={styles.strong}>{line.serviceName}{line.region ? ` · ${line.region}` : ''}</Text>
        <Text style={styles.muted}>Số lượng: {line.quantity} {line.unit} · {line.progress === 'Completed' ? 'Đã hoàn thành' : 'Chưa hoàn thành'}</Text>
      </View>)}

    <Text style={styles.section}>Thanh toán đã ghi</Text>
    <PaymentList payments={item.payments} advanceBalanceVnd={item.advanceBalanceVnd} />
  </View>;
}

export function PrescriptionItem({ item }: { item: FamilyPrescription }) {
  return <View style={styles.item}>
    <Text style={styles.strong}>Đơn ngày {displayDate(item.prescribedOn)}</Text>
    <Text style={styles.muted}>Bác sĩ {item.prescriberName}</Text>
    {!!item.diagnosis && <Text style={styles.text}>Chẩn đoán: {item.diagnosis}</Text>}
    {item.items.map((line, index) => <View key={index} style={styles.line}>
      <Text style={styles.strong}>{line.medicineName}{line.strength ? ` ${line.strength}` : ''} · {line.quantity} {line.unit}</Text>
      {!!line.instructions && <Text style={styles.muted}>{line.instructions}</Text>}
    </View>)}
    {!!item.advice && <Text style={styles.text}>Lời dặn: {item.advice}</Text>}
  </View>;
}

function Row({ label, value }: { label: string; value: string | null }) {
  return <View style={styles.row}><Text style={styles.muted}>{label}</Text><Text style={styles.value}>{value || '—'}</Text></View>;
}

const styles = StyleSheet.create({
  list: { gap: spacing.sm },
  item: { gap: 6, borderTopWidth: 1, borderTopColor: palette.border, paddingTop: spacing.sm },
  line: { gap: 2, paddingLeft: spacing.sm },
  section: { color: palette.text, fontSize: 15, fontWeight: '700', marginTop: spacing.xs },
  row: { flexDirection: 'row', justifyContent: 'space-between', gap: spacing.md },
  value: { color: palette.text, fontWeight: '600', flexShrink: 1, textAlign: 'right' },
  muted: { color: palette.muted, lineHeight: 20 },
  text: { color: palette.text, lineHeight: 20 },
  strong: { color: palette.text, fontWeight: '700' },
});

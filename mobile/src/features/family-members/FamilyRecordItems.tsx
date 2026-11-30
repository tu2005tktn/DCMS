// What each part of a family member's record shows. Examinations and payments use the same views as the patient's own record.
import { useState } from 'react';
import { StyleSheet, Text, View } from 'react-native';
import { Button, formatTime, palette } from '@/features/patient-link/components/LinkUi';
import TreatmentDossierView from '@/features/medical-records/TreatmentDossierView';
import { genderLabel } from '@/features/prescriptions/prescriptions.types';
import { ExaminationFields, InvestigationList } from '@/features/visit-results/ExaminationResultView';
import { visitStatusLabels } from '@/features/visit-results/visit-results.types';
import { spacing } from '@/theme/spacing';
import { displayDate, type FamilyExamination, type FamilyPrescription, type FamilyTreatment, type RecordHeader } from './family-members.types';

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
  return (
    <TreatmentDossierView
      dossier={{
        code: item.code,
        state: item.state,
        diagnosis: item.diagnosis,
        startedOn: item.startedOn,
        plannedItems: (item.items ?? []).map((line, index) => ({
          id: `${item.code}-plan-${index}`,
          serviceName: line.serviceName,
          region: line.region,
          quantity: line.quantity,
          unit: line.unit,
          completed: line.progress === 'Completed',
        })),
        performedItems: item.performedItems ?? [],
        payments: item.payments ?? [],
        advanceBalanceVnd: item.advanceBalanceVnd,
      }}
    />
  );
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

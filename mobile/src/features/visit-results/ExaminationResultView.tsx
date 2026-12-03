// How a confirmed examination reads on mobile, shared by the patient's own visit and a family member's record.
import { StyleSheet, Text, View } from 'react-native';
import { palette } from '@/features/patient-link/components/LinkUi';
import { spacing } from '@/theme/spacing';
import { dispositionLabels, investigationStateLabels, type OwnExaminationResult, type OwnInvestigation } from './visit-results.types';

const surfaceLabels: Record<string, string> = { M: 'gần', D: 'xa', O: 'nhai', B: 'ngoài', L: 'trong', I: 'cắn' };

export function ExaminationFields({ exam }: { exam: Omit<OwnExaminationResult, 'version'> }) {
  return <>
    <Item label="Lý do khám" value={exam.symptoms} />
    {exam.findings.length > 0 && <View style={styles.block}>
      <Text style={styles.label}>Kết quả theo răng / vùng</Text>
      {exam.findings.map((f, i) => <View key={i} style={styles.finding}>
        <Text style={styles.findingTitle}>{f.tooth ? `Răng ${f.tooth}` : f.region || 'Vùng khám'}{f.surfaces.length ? ` · mặt ${f.surfaces.map(s => surfaceLabels[s] ?? s).join(', ')}` : ''}</Text>
        {f.diagnoses.length > 0 && <Text style={styles.value}>{f.diagnoses.join('; ')}</Text>}
        {!!f.condition?.trim() && <Text style={styles.muted}>{f.condition}</Text>}
      </View>)}
    </View>}
    <Item label="Chẩn đoán" value={exam.diagnoses.join('; ')} />
    {exam.conclusion && exam.conclusion !== exam.diagnoses.join('; ') && <Item label="Kết luận" value={exam.conclusion} />}
    <Item label="Dặn dò" value={exam.advice} />
    <Item label="Hướng xử trí" value={exam.disposition ? dispositionLabels[exam.disposition] ?? exam.disposition : null} />
    <Item label="Nhu cầu quay lại" value={exam.returnNeed} />
    <Item label="Chuyển khám" value={exam.referralDestination} />
  </>;
}

export function InvestigationList({ investigations }: { investigations: OwnInvestigation[] }) {
  return <>{investigations.map(o => <View key={o.id} style={styles.finding}>
    <Text style={styles.findingTitle}>{o.name}{o.region ? ` · ${o.region}` : ''}</Text>
    <Text style={styles.muted}>{investigationStateLabels[o.state] ?? o.state}</Text>
    {o.resultText && <Text style={styles.value}>Kết quả: {o.resultText}</Text>}
    {o.interpretation && <Text style={styles.value}>Nhận định: {o.interpretation}</Text>}
  </View>)}</>;
}

function Item({ label, value }: { label: string; value: string | null | undefined }) {
  if (!value?.trim()) return null;
  return <View style={styles.block}><Text style={styles.label}>{label}</Text><Text style={styles.value}>{value}</Text></View>;
}

const styles = StyleSheet.create({
  muted: { color: palette.muted, fontSize: 13 },
  block: { gap: 2 },
  label: { color: palette.muted, fontSize: 13, fontWeight: '600' },
  value: { color: palette.text, fontSize: 15 },
  finding: { borderLeftWidth: 3, borderLeftColor: palette.primary, paddingLeft: spacing.sm, gap: 2, marginTop: 4 },
  findingTitle: { color: palette.text, fontWeight: '600', fontSize: 14 },
});

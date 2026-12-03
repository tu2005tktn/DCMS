// Recorded payments of one treatment sheet, shared by the patient's own record and a family member's record.
import { StyleSheet, Text, View } from 'react-native';
import { palette } from '@/features/patient-link/components/LinkUi';
import { spacing } from '@/theme/spacing';
import { money, type OwnTreatmentSummaryItem } from './medical-records.types';

const methodLabels: Record<string, string> = { Cash: 'Tiền mặt', Transfer: 'Chuyển khoản', BankTransfer: 'Chuyển khoản' };
const dateText = (value: string) => value.slice(0, 10).split('-').reverse().join('/');

export default function PaymentList({ payments, advanceBalanceVnd }:
  { payments: OwnTreatmentSummaryItem['payments']; advanceBalanceVnd: number }) {
  if (!payments.length) return <Text style={styles.muted}>Chưa có khoản thanh toán trên phiếu điều trị.</Text>;
  // A deposit counts as paid only once the clinic applies it to a service or lab fee.
  const deposit = advanceBalanceVnd ?? 0;
  const paid = Math.max(0, payments.reduce((sum, payment) => sum + payment.totalVnd, 0) - deposit);
  return <>
    <View style={styles.totals}>
      <Text style={styles.paid}>Đã thanh toán: {money(paid)}</Text>
      {deposit > 0 && <Text style={styles.deposit}>Tiền cọc còn lại: {money(deposit)}</Text>}
    </View>
    {payments.map(payment => <View key={`${payment.source}:${payment.id}`} style={styles.row}>
      <Text style={styles.amount}>{money(payment.totalVnd)}</Text>
      <Text style={styles.muted}>{dateText(payment.paidOn)} · {payment.source === 'Advance' ? 'Tiền cọc · ' : ''}{methodLabels[payment.method] ?? payment.method}</Text>
    </View>)}
  </>;
}

const styles = StyleSheet.create({
  muted: { color: palette.muted, fontSize: 14, lineHeight: 20 },
  totals: { gap: 2 },
  paid: { color: palette.success, fontSize: 15, fontWeight: '700' },
  deposit: { color: '#B54708', fontSize: 15, fontWeight: '700' },
  row: { borderTopWidth: 1, borderTopColor: palette.border, paddingTop: spacing.sm, gap: 4 },
  amount: { fontSize: 15, fontWeight: '600', color: palette.text },
});

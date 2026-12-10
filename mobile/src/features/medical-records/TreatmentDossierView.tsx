/**
 * Shared read-only Treatment Dossier card matching Web (`web/src/features/customer-treatment/recordViews.tsx`).
 * Used for both the patient's own medical record (`MedicalRecordDetailScreen`) and family members (`FamilyRecordItems`).
 */
import { StyleSheet, Text, View } from 'react-native';

export type DossierPlannedItem = {
  id?: string;
  serviceName: string;
  region?: string | null;
  quantity: number;
  unit: string;
  completed: boolean;
};

export type DossierPerformedItem = {
  id: string;
  performedAt: string;
  serviceName: string;
  region?: string | null;
  quantity: number;
  unit: string;
  outcome?: string | null;
};

export type DossierPaymentItem = {
  id: string;
  paidOn: string;
  method: string;
  totalVnd: number;
  source?: string;
};

export type TreatmentDossierViewData = {
  code: string;
  state: string;
  diagnosis?: string | null;
  startedOn: string;
  plannedItems: DossierPlannedItem[];
  performedItems: DossierPerformedItem[];
  payments: DossierPaymentItem[];
  advanceBalanceVnd?: number;
};

const methodLabels: Record<string, string> = {
  Cash: 'Tiền mặt',
  Transfer: 'Chuyển khoản',
  BankTransfer: 'Chuyển khoản',
};

const stateBadge: Record<string, { label: string; bg: string; border: string; color: string }> = {
  Open: { label: 'Đang điều trị', bg: '#E6F4FF', border: '#91CAFF', color: '#0958D9' },
  Cancelled: { label: 'Đã hủy', bg: '#F2F4F7', border: '#D0D5DD', color: '#344054' },
  Stopped: { label: 'Đã kết thúc', bg: '#F6FFED', border: '#B7EB8F', color: '#389E0D' },
  Completed: { label: 'Đã kết thúc', bg: '#F6FFED', border: '#B7EB8F', color: '#389E0D' },
};

function formatDate(value?: string | null): string {
  if (!value) return '—';
  if (/^\d{4}-\d{2}-\d{2}$/.test(value)) {
    return `${value.slice(8, 10)}/${value.slice(5, 7)}/${value.slice(0, 4)}`;
  }
  const d = new Date(value);
  if (Number.isNaN(d.getTime())) return value;
  try {
    const parts = Object.fromEntries(
      new Intl.DateTimeFormat('vi-VN', {
        day: '2-digit',
        month: '2-digit',
        year: 'numeric',
        timeZone: 'Asia/Ho_Chi_Minh',
      })
        .formatToParts(d)
        .map(p => [p.type, p.value]),
    );
    return `${parts.day}/${parts.month}/${parts.year}`;
  } catch {
    return d.toLocaleDateString('vi-VN');
  }
}

function formatMoney(value: number): string {
  return `${Math.round(value).toLocaleString('vi-VN')} đ`;
}

function place(name: string, region?: string | null): string {
  return region ? `${name} · ${region}` : name;
}

export default function TreatmentDossierView({
  dossier,
  lastSyncAt,
}: {
  dossier: TreatmentDossierViewData;
  lastSyncAt?: string | null;
}) {
  const badge = stateBadge[dossier.state] ?? stateBadge.Completed;
  const planned = dossier.plannedItems ?? [];
  const performed = dossier.performedItems ?? [];
  const payments = dossier.payments ?? [];
  const done = planned.filter(x => x.completed).length;
  const pct = planned.length > 0 ? Math.round((done / planned.length) * 100) : 0;
  const received = payments.reduce((sum, p) => sum + p.totalVnd, 0);
  const deposit = dossier.advanceBalanceVnd ?? 0;
  const paid = Math.max(0, received - deposit);

  return (
    <View style={styles.panel}>
      {/* Header */}
      <View style={styles.headerRow}>
        <View style={styles.headerLeft}>
          <Text style={styles.title}>{dossier.diagnosis || dossier.code}</Text>
          <Text style={styles.subtitle}>
            {dossier.code} · Bắt đầu {formatDate(dossier.startedOn)}
          </Text>
          {lastSyncAt ? (
            <Text style={styles.syncMeta}>
              Cập nhật: {new Date(lastSyncAt).toLocaleString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' })}
            </Text>
          ) : null}
        </View>
        <View style={[styles.tag, { backgroundColor: badge.bg, borderColor: badge.border }]}>
          <Text style={[styles.tagText, { color: badge.color }]}>{badge.label}</Text>
        </View>
      </View>

      {/* Progress */}
      {planned.length > 0 && (
        <View style={styles.progressBlock}>
          <Text style={styles.progressLabel}>
            Đã hoàn thành {done}/{planned.length} hạng mục
          </Text>
          <View style={styles.progressRow}>
            <View style={styles.progressTrack}>
              <View
                style={[
                  styles.progressFill,
                  { width: `${pct}%`, backgroundColor: pct === 100 ? '#52C41A' : '#1677FF' },
                ]}
              />
            </View>
            {pct === 100 ? (
              <View style={styles.checkCircle}>
                <Text style={styles.checkMark}>✓</Text>
              </View>
            ) : (
              <Text style={styles.progressPct}>{pct}%</Text>
            )}
          </View>
        </View>
      )}

      {/* Hạng mục bác sĩ đã làm */}
      <View style={styles.section}>
        <Text style={styles.sectionTitle}>Hạng mục bác sĩ đã làm</Text>
        {performed.length === 0 ? (
          <Text style={styles.muted}>Chưa có hạng mục đã ghi nhận</Text>
        ) : (
          <View style={styles.rowsBox}>
            {performed.map((item, idx) => (
              <View key={item.id} style={[styles.performedRow, idx > 0 && styles.rowDivider]}>
                <Text style={styles.rowDate}>{formatDate(item.performedAt)}</Text>
                <View style={styles.rowBody}>
                  <Text style={styles.rowTitle}>{place(item.serviceName, item.region)}</Text>
                  <Text style={styles.rowMeta}>
                    Số lượng: {item.quantity} {item.unit}
                  </Text>
                  {!!item.outcome && <Text style={styles.rowMeta}>Kết quả: {item.outcome}</Text>}
                </View>
              </View>
            ))}
          </View>
        )}
      </View>

      {/* Kế hoạch đã đồng ý */}
      <View style={styles.section}>
        <Text style={styles.sectionTitle}>Kế hoạch đã đồng ý</Text>
        {planned.length === 0 ? (
          <Text style={styles.muted}>Chưa có hạng mục đã đồng ý</Text>
        ) : (
          <View style={styles.rowsBox}>
            {planned.map((item, idx) => (
              <View key={item.id ?? `${item.serviceName}-${idx}`} style={[styles.planRow, idx > 0 && styles.rowDivider]}>
                <View style={styles.rowBody}>
                  <Text style={styles.rowTitle}>{place(item.serviceName, item.region)}</Text>
                  <Text style={styles.rowMeta}>
                    Số lượng: {item.quantity} {item.unit}
                  </Text>
                </View>
                <View
                  style={[
                    styles.tag,
                    item.completed ? styles.tagDone : styles.tagPending,
                  ]}
                >
                  <Text style={[styles.tagText, item.completed ? styles.tagDoneText : styles.tagPendingText]}>
                    {item.completed ? 'Đã hoàn thành' : 'Chưa hoàn thành'}
                  </Text>
                </View>
              </View>
            ))}
          </View>
        )}
      </View>

      {/* Thanh toán đã ghi */}
      <View style={styles.section}>
        <View style={styles.paymentHeaderRow}>
          <Text style={styles.sectionTitle}>Thanh toán đã ghi</Text>
          {received > 0 && (
            <View style={styles.paymentTotals}>
              <Text style={styles.paidTotal}>Đã thanh toán: {formatMoney(paid)}</Text>
              {deposit > 0 && <Text style={styles.depositTotal}>Tiền cọc còn lại: {formatMoney(deposit)}</Text>}
            </View>
          )}
        </View>
        {payments.length === 0 ? (
          <Text style={styles.muted}>Chưa có khoản thanh toán trên phiếu điều trị</Text>
        ) : (
          <View style={styles.rowsBox}>
            {payments.map((payment, idx) => (
              <View key={`${payment.source ?? 'p'}:${payment.id}`} style={[styles.paymentRow, idx > 0 && styles.rowDivider]}>
                <View style={styles.rowBody}>
                  <Text style={styles.rowTitle}>{formatDate(payment.paidOn)}</Text>
                  <Text style={styles.rowMeta}>
                    {payment.source === 'Advance' ? 'Tiền cọc · ' : ''}
                    {methodLabels[payment.method] ?? payment.method}
                  </Text>
                </View>
                <Text style={styles.paymentAmount}>{formatMoney(payment.totalVnd)}</Text>
              </View>
            ))}
          </View>
        )}
      </View>
    </View>
  );
}

const styles = StyleSheet.create({
  panel: {
    backgroundColor: '#FFFFFF',
    borderRadius: 14,
    borderWidth: 1,
    borderColor: '#E4E7EC',
    padding: 16,
    gap: 16,
  },
  headerRow: {
    flexDirection: 'row',
    justifyContent: 'space-between',
    alignItems: 'flex-start',
    gap: 10,
  },
  headerLeft: { flex: 1, gap: 3 },
  title: { fontSize: 18, fontWeight: '800', color: '#101828' },
  subtitle: { fontSize: 13, color: '#667085' },
  syncMeta: { fontSize: 12, color: '#98A2B3', marginTop: 2 },
  tag: {
    borderRadius: 6,
    borderWidth: 1,
    paddingHorizontal: 9,
    paddingVertical: 3,
    alignSelf: 'flex-start',
  },
  tagText: { fontSize: 12, fontWeight: '600' },
  tagDone: { backgroundColor: '#F6FFED', borderColor: '#B7EB8F' },
  tagDoneText: { color: '#389E0D' },
  tagPending: { backgroundColor: '#FAFAFA', borderColor: '#D9D9D9' },
  tagPendingText: { color: '#595959' },
  progressBlock: { gap: 6 },
  progressLabel: { fontSize: 13, fontWeight: '600', color: '#101828' },
  progressRow: { flexDirection: 'row', alignItems: 'center', gap: 8 },
  progressTrack: {
    flex: 1,
    height: 8,
    borderRadius: 999,
    backgroundColor: '#EAECF0',
    overflow: 'hidden',
  },
  progressFill: { height: '100%', borderRadius: 999 },
  checkCircle: {
    width: 18,
    height: 18,
    borderRadius: 9,
    backgroundColor: '#52C41A',
    alignItems: 'center',
    justifyContent: 'center',
  },
  checkMark: { color: '#FFFFFF', fontSize: 11, fontWeight: '800', lineHeight: 13 },
  progressPct: { fontSize: 12, fontWeight: '700', color: '#475467', minWidth: 32, textAlign: 'right' },
  section: { gap: 8 },
  sectionTitle: { fontSize: 15, fontWeight: '700', color: '#101828' },
  muted: { fontSize: 13, color: '#667085', lineHeight: 20 },
  rowsBox: {
    borderRadius: 10,
    borderWidth: 1,
    borderColor: '#EAECF0',
    backgroundColor: '#FFFFFF',
    overflow: 'hidden',
  },
  rowDivider: { borderTopWidth: 1, borderTopColor: '#EAECF0' },
  performedRow: {
    flexDirection: 'row',
    alignItems: 'flex-start',
    padding: 12,
    gap: 12,
  },
  rowDate: { fontSize: 13, color: '#667085', width: 78, paddingTop: 1 },
  rowBody: { flex: 1, gap: 2 },
  rowTitle: { fontSize: 14, fontWeight: '700', color: '#101828' },
  rowMeta: { fontSize: 13, color: '#475467', lineHeight: 19 },
  planRow: {
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'space-between',
    padding: 12,
    gap: 10,
  },
  paymentHeaderRow: {
    flexDirection: 'row',
    justifyContent: 'space-between',
    alignItems: 'baseline',
    flexWrap: 'wrap',
    gap: 6,
  },
  paymentTotals: { alignItems: 'flex-end', gap: 2 },
  paidTotal: { fontSize: 13, fontWeight: '700', color: '#067647' },
  depositTotal: { fontSize: 12, fontWeight: '700', color: '#B54708' },
  paymentRow: {
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'space-between',
    padding: 12,
    gap: 10,
  },
  paymentAmount: { fontSize: 14, fontWeight: '700', color: '#101828' },
});

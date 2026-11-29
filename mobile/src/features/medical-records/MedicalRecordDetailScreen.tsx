/**
 * MedicalRecordDetailScreen — S41 chi tiết một hồ sơ điều trị chính thức (read-only).
 * Hiển thị đầy đủ 3 mục giống Web: Hạng mục bác sĩ đã làm, Kế hoạch đã đồng ý, Thanh toán đã ghi.
 */

import { useLocalSearchParams, useRouter } from 'expo-router';
import { useCallback, useEffect, useMemo, useState } from 'react';
import { ActivityIndicator, Pressable, RefreshControl, ScrollView, StyleSheet, Text, View } from 'react-native';
import { Banner, Button, palette } from '@/features/patient-link/components/LinkUi';
import { patientLinkApi } from '@/features/patient-link/patient-link.api';
import { formatDate } from '@/features/appointments/appointments.rules';
import { useSession } from '@/features/auth/session/useSession';
import { colors } from '@/theme/colors';
import { spacing } from '@/theme/spacing';
import { medicalRecordsApi, RecordApiError } from './medical-records.api';
import { dossierStateLabels, money, progressLabel, type OwnTreatmentSummaryItem } from './medical-records.types';

function paymentMethodLabel(method: string) {
  if (method === 'Cash') return 'Tiền mặt';
  if (method === 'Transfer' || method === 'BankTransfer') return 'Chuyển khoản';
  return method;
}

export default function MedicalRecordDetailScreen() {
  const { dossierId } = useLocalSearchParams<{ dossierId: string }>();
  const router = useRouter();
  const session = useSession();
  const token = session.state.status === 'authenticated' ? session.state.accessToken : null;

  const [item, setItem] = useState<OwnTreatmentSummaryItem | null>(null);
  const [missing, setMissing] = useState(false);
  const [error, setError] = useState<RecordApiError | null>(null);
  const [denied, setDenied] = useState(false);
  const [loading, setLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const [lastSyncAt, setLastSyncAt] = useState<string | null>(null);
  const [showContact, setShowContact] = useState(false);

  const load = useCallback(
    async (currentToken: string, isRefresh = false) => {
      if (isRefresh) setRefreshing(true);
      else setLoading(true);
      setError(null);
      setMissing(false);
      try {
        const [summary] = await Promise.all([
          medicalRecordsApi.treatmentSummary(currentToken),
          patientLinkApi.ownRecord(currentToken),
        ]);
        const found = summary.find(x => x.dossierId === dossierId) ?? null;
        setItem(found);
        setDenied(false);
        if (!found) setMissing(true);
        else setLastSyncAt(new Date().toISOString());
      } catch (failure) {
        if (failure instanceof RecordApiError && failure.status === 401) {
          void session.signOut('expired');
          return;
        }
        if (failure instanceof RecordApiError && failure.status === 403) {
          setItem(null);
          setLastSyncAt(null);
          setDenied(true);
          return;
        }
        setError(failure as RecordApiError);
      } finally {
        setLoading(false);
        setRefreshing(false);
      }
    },
    [dossierId, session.signOut],
  );

  useEffect(() => {
    if (token) void load(token);
  }, [token, load]);

  const totalPaid = useMemo(
    () => (item?.payments ?? []).reduce((acc, p) => acc + p.totalVnd, 0),
    [item?.payments],
  );

  if (!token) return null;
  if (loading && !item) {
    return (
      <View style={styles.center}>
        <ActivityIndicator size="large" color={palette.primary} />
        <Text style={styles.muted}>Đang tải hồ sơ điều trị…</Text>
      </View>
    );
  }

  if (denied) {
    return (
      <View style={styles.container}>
        <Banner tone="error" message="Quyền xem hồ sơ đã bị thu hồi — dữ liệu đang hiển thị đã được xóa." />
        <Button title="Quay lại danh sách hồ sơ" onPress={() => router.back()} />
      </View>
    );
  }

  if (error && !item) {
    return (
      <View style={styles.container}>
        <Banner tone="error" message={error.message} />
        <Button title="Thử lại" onPress={() => token && void load(token)} />
        <Button title="Quay lại" variant="secondary" onPress={() => router.back()} />
      </View>
    );
  }

  if (missing || !item) {
    return (
      <View style={styles.container}>
        <Banner
          tone="error"
          message="Không tìm thấy hồ sơ này trong danh sách hồ sơ chính thức của bạn."
          action={{ label: 'Quay lại', onPress: () => router.back() }}
        />
      </View>
    );
  }

  const open = item.state === 'Open';
  const performed = item.performedItems ?? [];
  const agreed = item.agreedItems ?? [];
  const payments = item.payments ?? [];

  return (
    <ScrollView
      contentContainerStyle={styles.container}
      refreshControl={<RefreshControl refreshing={refreshing} onRefresh={() => void load(token, true)} tintColor={palette.primary} />}
    >
      {/* Header tóm tắt hồ sơ */}
      <View style={styles.heroCard}>
        <View style={styles.headerRow}>
          <Text style={styles.heroCode}>{item.code}</Text>
          <View style={[styles.pill, { backgroundColor: open ? '#EFF6FF' : '#ECFDF3' }]}>
            <Text style={[styles.pillText, { color: open ? '#175CD3' : '#067647' }]}>
              {dossierStateLabels[item.state]}
            </Text>
          </View>
        </View>
        <Text style={styles.heroDiagnosis}>{item.diagnosis || 'Chưa ghi chẩn đoán'}</Text>
        <Text style={styles.heroDate}>Ngày bắt đầu: {formatDate(item.startedOn)}</Text>

        <View style={styles.metricsRow}>
          <View style={styles.metricBox}>
            <Text style={styles.metricValue}>{performed.length}</Text>
            <Text style={styles.metricLabel}>Đã làm</Text>
          </View>
          <View style={styles.metricBox}>
            <Text style={styles.metricValue}>{agreed.length}</Text>
            <Text style={styles.metricLabel}>Kế hoạch</Text>
          </View>
          <View style={[styles.metricBox, { flex: 1.4 }]}>
            <Text style={[styles.metricValue, { color: colors.primary }]} numberOfLines={1}>
              {money(totalPaid)}
            </Text>
            <Text style={styles.metricLabel}>Đã thanh toán</Text>
          </View>
        </View>
      </View>

      {/* 1. Hạng mục bác sĩ đã làm */}
      <View style={styles.sectionCard}>
        <View style={styles.sectionHeader}>
          <Text style={styles.sectionTitle}>Hạng mục bác sĩ đã làm</Text>
          <Text style={styles.sectionCount}>{performed.length}</Text>
        </View>
        {performed.length === 0 ? (
          <Text style={styles.muted}>Chưa có hạng mục điều trị đã ghi nhận.</Text>
        ) : (
          performed.map((row, idx) => (
            <View key={row.id} style={[styles.itemBox, idx === 0 && styles.itemBoxFirst]}>
              <Text style={styles.itemTitle}>
                {row.serviceName}
                {row.region ? ` · ${row.region}` : ''}
              </Text>
              <Text style={styles.muted}>
                {new Date(row.performedAt).toLocaleDateString('vi-VN')} · {row.quantity} {row.unit}
              </Text>
              {row.outcome ? <Text style={styles.outcome}>Kết quả: {row.outcome}</Text> : null}
            </View>
          ))
        )}
      </View>

      {/* 2. Kế hoạch đã đồng ý (đồng bộ Web) */}
      <View style={styles.sectionCard}>
        <View style={styles.sectionHeader}>
          <Text style={styles.sectionTitle}>Kế hoạch đã đồng ý</Text>
          <Text style={styles.sectionCount}>{agreed.length}</Text>
        </View>
        {agreed.length === 0 ? (
          <Text style={styles.muted}>Chưa có hạng mục kế hoạch đã đồng ý.</Text>
        ) : (
          agreed.map((row, idx) => (
            <View key={row.id} style={[styles.itemBox, idx === 0 && styles.itemBoxFirst]}>
              <View style={styles.itemHead}>
                <Text style={[styles.itemTitle, { flex: 1 }]}>
                  {row.serviceName}
                  {row.region ? ` · ${row.region}` : ''}
                </Text>
                <View style={styles.progressPill}>
                  <Text style={styles.progressText}>{progressLabel(row.progress)}</Text>
                </View>
              </View>
              <Text style={styles.muted}>
                Số lượng: {row.quantity} {row.unit}
              </Text>
            </View>
          ))
        )}
      </View>

      {/* 3. Thanh toán đã ghi */}
      <View style={styles.sectionCard}>
        <View style={styles.sectionHeader}>
          <Text style={styles.sectionTitle}>Thanh toán đã ghi</Text>
          <Text style={styles.sectionCount}>{payments.length}</Text>
        </View>
        {payments.length === 0 ? (
          <Text style={styles.muted}>Chưa có khoản thanh toán trên phiếu điều trị.</Text>
        ) : (
          payments.map((payment, idx) => (
            <View key={payment.id} style={[styles.paymentRow, idx === 0 && styles.itemBoxFirst]}>
              <View style={{ flex: 1, gap: 2 }}>
                <Text style={styles.itemTitle}>{paymentMethodLabel(payment.method)}</Text>
                <Text style={styles.muted}>{formatDate(payment.paidOn)}</Text>
              </View>
              <Text style={styles.paymentAmount}>{money(payment.totalVnd)}</Text>
            </View>
          ))
        )}
      </View>

      {/* Lối tắt liên quan */}
      <View style={styles.quickActions}>
        <Pressable
          accessibilityRole="button"
          onPress={() => router.push('/(account)/prescriptions')}
          style={({ pressed }) => [styles.actionBtn, pressed && styles.pressed]}
        >
          <Text style={styles.actionBtnText}>Xem đơn thuốc →</Text>
        </Pressable>
        <Pressable
          accessibilityRole="button"
          onPress={() => router.push('/(account)/visit-results')}
          style={({ pressed }) => [styles.actionBtn, pressed && styles.pressed]}
        >
          <Text style={styles.actionBtnText}>Xem kết quả khám →</Text>
        </Pressable>
      </View>

      {showContact ? (
        <Banner
          tone="info"
          message="Ứng dụng chỉ đọc. Hãy liên hệ phòng khám (quầy lễ tân hoặc số điện thoại trên lịch hẹn) để yêu cầu sửa đổi thông tin lâm sàng hoặc tài chính."
          action={{ label: 'Đóng', onPress: () => setShowContact(false) }}
        />
      ) : (
        <Pressable onPress={() => setShowContact(true)} style={styles.contactLink} accessibilityRole="button">
          <Text style={styles.contactLinkText}>Cần hỗ trợ về hồ sơ này? Liên hệ phòng khám</Text>
        </Pressable>
      )}

      {lastSyncAt && (
        <Text style={styles.syncText}>
          Cập nhật: {new Date(lastSyncAt).toLocaleString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' })}
        </Text>
      )}
    </ScrollView>
  );
}

const styles = StyleSheet.create({
  center: { flex: 1, alignItems: 'center', justifyContent: 'center', backgroundColor: '#F4F7FB', gap: spacing.sm },
  container: { padding: 16, gap: 14, paddingBottom: 40, backgroundColor: '#F4F7FB', flexGrow: 1 },
  muted: { color: '#617187', fontSize: 13, lineHeight: 19 },
  pressed: { opacity: 0.8 },

  heroCard: {
    backgroundColor: '#FFFFFF',
    borderRadius: 18,
    borderWidth: 1,
    borderColor: '#E0E7F0',
    padding: 16,
    gap: 8,
  },
  headerRow: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 8 },
  heroCode: { fontSize: 15, fontWeight: '800', color: colors.primary },
  heroDiagnosis: { fontSize: 18, fontWeight: '800', color: '#17233D', lineHeight: 24 },
  heroDate: { fontSize: 13, color: '#617187' },

  metricsRow: { flexDirection: 'row', gap: 8, marginTop: 6 },
  metricBox: {
    flex: 1,
    backgroundColor: '#F7FAFF',
    borderRadius: 12,
    borderWidth: 1,
    borderColor: '#E2ECFA',
    paddingVertical: 10,
    paddingHorizontal: 8,
    alignItems: 'center',
    gap: 2,
  },
  metricValue: { fontSize: 15, fontWeight: '800', color: '#17233D' },
  metricLabel: { fontSize: 11, color: '#617187', fontWeight: '600' },

  sectionCard: {
    backgroundColor: '#FFFFFF',
    borderRadius: 16,
    borderWidth: 1,
    borderColor: '#E0E7F0',
    padding: 16,
    gap: 10,
  },
  sectionHeader: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between' },
  sectionTitle: { fontSize: 16, fontWeight: '800', color: '#17233D' },
  sectionCount: {
    fontSize: 12,
    fontWeight: '700',
    color: colors.primary,
    backgroundColor: '#EFF6FF',
    paddingHorizontal: 8,
    paddingVertical: 2,
    borderRadius: 999,
  },

  itemBox: { borderTopWidth: 1, borderTopColor: '#EEF2F6', paddingTop: 10, gap: 4 },
  itemBoxFirst: { borderTopWidth: 0, paddingTop: 0 },
  itemHead: { flexDirection: 'row', alignItems: 'flex-start', justifyContent: 'space-between', gap: 8 },
  itemTitle: { fontSize: 15, fontWeight: '700', color: '#17233D' },
  outcome: { fontSize: 13, color: '#344054', lineHeight: 19 },
  progressPill: { backgroundColor: '#F2F4F7', borderRadius: 999, paddingHorizontal: 8, paddingVertical: 3 },
  progressText: { fontSize: 11, fontWeight: '700', color: '#344054' },

  paymentRow: {
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'space-between',
    gap: 10,
    borderTopWidth: 1,
    borderTopColor: '#EEF2F6',
    paddingTop: 10,
  },
  paymentAmount: { fontSize: 15, fontWeight: '800', color: colors.primary },

  quickActions: { flexDirection: 'row', gap: 10 },
  actionBtn: {
    flex: 1,
    minHeight: 46,
    borderRadius: 12,
    borderWidth: 1,
    borderColor: '#D0D8E4',
    backgroundColor: '#FFFFFF',
    alignItems: 'center',
    justifyContent: 'center',
    paddingHorizontal: 10,
  },
  actionBtnText: { color: colors.primary, fontWeight: '700', fontSize: 13 },

  pill: { borderRadius: 999, paddingHorizontal: 10, paddingVertical: 4 },
  pillText: { fontSize: 12, fontWeight: '700' },
  contactLink: { alignItems: 'center', paddingVertical: 6 },
  contactLinkText: { color: colors.primary, fontSize: 13, fontWeight: '600' },
  syncText: { fontSize: 12, color: '#8A96A8', textAlign: 'center' },
});

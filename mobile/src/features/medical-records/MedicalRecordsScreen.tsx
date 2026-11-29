/**
 * MedicalRecordsScreen — S41 Hồ sơ bệnh án của tôi (Mobile).
 *
 * Gate: chỉ VERIFIED xem dữ liệu. 401 → signOut('expired'); 403 → xóa dữ liệu nhạy cảm.
 * Giao diện tối ưu cho di động theo bố cục thẻ + tab giống Web:
 *  - Thẻ định danh bệnh nhân + 3 lối tắt nhanh (Kết quả khám, Đơn thuốc, Thông tin BN)
 *  - 3 tab gọn: Điều trị | Lượt khám | Thanh toán
 */

import { useRouter } from 'expo-router';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { ActivityIndicator, Pressable, RefreshControl, ScrollView, StyleSheet, Text, View } from 'react-native';
import { formatTime, Banner, Button, Card, StatusBadge, palette } from '@/features/patient-link/components/LinkUi';
import { patientLinkApi } from '@/features/patient-link/patient-link.api';
import type { LinkStatus, OwnRecordSummary, SelfLinkOverview } from '@/features/patient-link/patient-link.types';
import { formatClock, formatDate, statusColors, statusLabels } from '@/features/appointments/appointments.rules';
import { useSession } from '@/features/auth/session/useSession';
import { colors } from '@/theme/colors';
import { spacing } from '@/theme/spacing';
import { medicalRecordsApi, RecordApiError } from './medical-records.api';
import { dossierStateLabels, money, type OwnTreatmentSummaryItem, type VisitCard, type VisitScope } from './medical-records.types';

type TabKey = 'treatment' | 'visits' | 'payments';

const linkMessages: Record<Exclude<LinkStatus, 'VERIFIED'>, string> = {
  NOT_LINKED: 'Bạn chưa liên kết hồ sơ bệnh nhân. Gửi yêu cầu liên kết để xem hồ sơ y tế chính thức của mình.',
  PENDING: 'Yêu cầu liên kết đang chờ phòng khám xác minh. Hồ sơ sẽ hiển thị sau khi liên kết được xác minh.',
  REJECTED: 'Yêu cầu liên kết chưa được chấp thuận. Bạn có thể gửi lại yêu cầu tại màn liên kết hồ sơ.',
  REVOKED: 'Liên kết hồ sơ đã bị thu hồi. Gửi yêu cầu liên kết mới để tiếp tục xem hồ sơ.',
  WITHDRAWN: 'Bạn đã rút yêu cầu liên kết. Gửi yêu cầu mới tại màn liên kết hồ sơ.',
};

const visitScopeLabels: Record<VisitScope, string> = { HISTORY: 'Lịch sử khám', UPCOMING: 'Lịch sắp tới' };

function paymentMethodLabel(method: string) {
  if (method === 'Cash') return 'Tiền mặt';
  if (method === 'Transfer' || method === 'BankTransfer') return 'Chuyển khoản';
  return method;
}

function formatBirthDate(value?: string | null) {
  if (!value) return 'Chưa rõ';
  return /^\d{4}-\d{2}-\d{2}$/.test(value) ? value.split('-').reverse().join('/') : value;
}

function paymentHistory(dossiers: OwnTreatmentSummaryItem[]) {
  const seen = new Set<string>();
  return dossiers
    .flatMap(dossier => (dossier.payments ?? []).map(payment => ({ ...payment, dossierCode: dossier.code })))
    .filter(payment => {
      const key = `${payment.source}:${payment.id}`;
      if (seen.has(key)) return false;
      seen.add(key);
      return true;
    })
    .sort((a, b) => b.paidOn.localeCompare(a.paidOn) || b.id.localeCompare(a.id));
}

export default function MedicalRecordsScreen() {
  const router = useRouter();
  const session = useSession();
  const token = session.state.status === 'authenticated' ? session.state.accessToken : null;

  const [tab, setTab] = useState<TabKey>('treatment');
  const [overview, setOverview] = useState<SelfLinkOverview | null>(null);
  const [gateError, setGateError] = useState<RecordApiError | null>(null);
  const [record, setRecord] = useState<OwnRecordSummary | null>(null);
  const [summary, setSummary] = useState<OwnTreatmentSummaryItem[] | null>(null);
  const [visits, setVisits] = useState<VisitCard[] | null>(null);
  const [visitsScope, setVisitsScope] = useState<VisitScope>('HISTORY');
  const [visitsError, setVisitsError] = useState<RecordApiError | null>(null);
  const [loadError, setLoadError] = useState<RecordApiError | null>(null);
  const [loading, setLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const [lastSyncAt, setLastSyncAt] = useState<string | null>(null);
  const [syncError, setSyncError] = useState<string | null>(null);
  const [denied, setDenied] = useState(false);
  const [showContact, setShowContact] = useState(false);
  const [showAllPayments, setShowAllPayments] = useState(false);
  const loadOrder = useRef(0);
  const hasLoadedOnce = useRef(false);

  const clearSensitive = useCallback(() => {
    setRecord(null);
    setSummary(null);
    setVisits(null);
    setLastSyncAt(null);
    hasLoadedOnce.current = false;
  }, []);

  const handleAuthFailure = useCallback(
    (failure: unknown): boolean => {
      if (failure instanceof RecordApiError && failure.status === 401) {
        void session.signOut('expired');
        return true;
      }
      if (failure instanceof RecordApiError && failure.status === 403) {
        clearSensitive();
        setDenied(true);
        setLoadError(null);
        setVisitsError(null);
        setSyncError(null);
        return true;
      }
      return false;
    },
    [clearSensitive, session.signOut],
  );

  const loadVisits = useCallback(
    async (scope: VisitScope, currentToken: string) => {
      const id = loadOrder.current;
      setVisitsError(null);
      try {
        const page = await medicalRecordsApi.visits(currentToken, scope);
        if (id !== loadOrder.current) return;
        setVisits(page.items);
      } catch (failure) {
        if (id !== loadOrder.current || handleAuthFailure(failure)) return;
        setVisitsError(failure as RecordApiError);
      }
    },
    [handleAuthFailure],
  );

  const loadRecords = useCallback(
    async (currentToken: string, mode: 'initial' | 'refresh') => {
      const id = ++loadOrder.current;
      if (mode === 'refresh') setRefreshing(true);
      else setLoading(true);
      setLoadError(null);
      try {
        const [own, treatment] = await Promise.all([
          patientLinkApi.ownRecord(currentToken),
          medicalRecordsApi.treatmentSummary(currentToken),
        ]);
        if (id !== loadOrder.current) return;
        setRecord(own);
        setSummary(treatment);
        setDenied(false);
        hasLoadedOnce.current = true;
        setLastSyncAt(new Date().toISOString());
        setSyncError(null);
      } catch (failure) {
        if (id !== loadOrder.current || handleAuthFailure(failure)) return;
        setLoadError(failure as RecordApiError);
        if (hasLoadedOnce.current) setSyncError(failure instanceof RecordApiError ? failure.message : null);
      } finally {
        if (id === loadOrder.current) {
          setLoading(false);
          setRefreshing(false);
        }
      }
    },
    [handleAuthFailure],
  );

  const loadGate = useCallback(
    async (currentToken: string) => {
      setLoading(true);
      setGateError(null);
      try {
        const next = await patientLinkApi.overview(currentToken);
        setOverview(next);
        if (next.linkStatus === 'VERIFIED') await loadRecords(currentToken, 'initial');
        else clearSensitive();
      } catch (failure) {
        if (handleAuthFailure(failure)) return;
        setGateError(failure as RecordApiError);
      } finally {
        setLoading(false);
      }
    },
    [clearSensitive, handleAuthFailure, loadRecords],
  );

  useEffect(() => {
    if (token) void loadGate(token);
  }, [token, loadGate]);
  useEffect(() => {
    if (token && overview?.linkStatus === 'VERIFIED') void loadVisits(visitsScope, token);
  }, [token, overview?.linkStatus, visitsScope, loadVisits]);

  function refresh() {
    if (!token) return;
    if (overview?.linkStatus === 'VERIFIED') {
      void loadRecords(token, 'refresh').then(() => loadVisits(visitsScope, token));
    } else void loadGate(token);
  }

  const transactions = useMemo(() => (summary ? paymentHistory(summary) : []), [summary]);
  const totalPaid = useMemo(() => transactions.reduce((acc, item) => acc + item.totalVnd, 0), [transactions]);

  if (!token) return null;
  if (loading && !overview) {
    return (
      <View style={styles.center}>
        <ActivityIndicator size="large" color={palette.primary} />
        <Text style={styles.muted}>Đang tải hồ sơ bệnh án…</Text>
      </View>
    );
  }

  if (gateError) {
    return (
      <View style={styles.container}>
        <Banner tone="error" message={gateError.message} />
        <Button title="Thử lại" onPress={() => void loadGate(token)} />
      </View>
    );
  }

  const status = overview?.linkStatus ?? 'NOT_LINKED';
  if (status !== 'VERIFIED') {
    return (
      <ScrollView contentContainerStyle={styles.container}>
        <Card title="Hồ sơ bệnh án của tôi">
          <View style={styles.badgeRow}>
            <StatusBadge status={status} />
          </View>
          <Banner
            tone={status === 'PENDING' ? 'info' : 'error'}
            message={
              denied
                ? 'Quyền xem hồ sơ vừa bị thu hồi — dữ liệu đang hiển thị đã được xóa.'
                : linkMessages[status]
            }
          />
          <Text style={styles.muted}>
            Màn hình này chỉ đọc; việc liên kết và xác minh được thực hiện tại màn Liên kết hồ sơ.
          </Text>
          <Button title="Mở màn liên kết hồ sơ" onPress={() => router.push('/(account)/account-link')} />
        </Card>
      </ScrollView>
    );
  }

  const initials = (record?.fullName ?? 'BN')
    .split(' ')
    .filter(Boolean)
    .slice(-2)
    .map(p => p[0])
    .join('')
    .toUpperCase();

  return (
    <ScrollView
      contentContainerStyle={styles.container}
      refreshControl={<RefreshControl refreshing={refreshing} onRefresh={refresh} tintColor={palette.primary} />}
    >
      {/* Thẻ thông tin bệnh nhân nổi bật */}
      <View style={styles.heroCard}>
        <View style={styles.heroTop}>
          <View style={styles.avatar}>
            <Text style={styles.avatarText}>{initials}</Text>
          </View>
          <View style={{ flex: 1, gap: 3 }}>
            <Text style={styles.heroName}>{record?.fullName ?? 'Đang tải…'}</Text>
            <View style={styles.heroMetaRow}>
              <View style={styles.codePill}>
                <Text style={styles.codePillText}>{record?.patientCode ?? '—'}</Text>
              </View>
              <Text style={styles.heroMeta}>Ngày sinh: {formatBirthDate(record?.birthDate)}</Text>
            </View>
          </View>
        </View>
        {record?.linkedAt && (
          <Text style={styles.heroFooter}>Đã xác minh liên kết · {formatTime(record.linkedAt)}</Text>
        )}
      </View>

      {/* 3 lối tắt nhanh */}
      <View style={styles.quickRow}>
        <Pressable
          accessibilityRole="button"
          onPress={() => router.push('/(account)/visit-results')}
          style={({ pressed }) => [styles.quickBtn, pressed && styles.pressed]}
        >
          <Text style={styles.quickTitle}>Kết quả khám</Text>
          <Text style={styles.quickSub}>Phiếu khám & ảnh</Text>
        </Pressable>
        <Pressable
          accessibilityRole="button"
          onPress={() => router.push('/(account)/prescriptions')}
          style={({ pressed }) => [styles.quickBtn, pressed && styles.pressed]}
        >
          <Text style={styles.quickTitle}>Đơn thuốc</Text>
          <Text style={styles.quickSub}>Toa đã kê</Text>
        </Pressable>
        <Pressable
          accessibilityRole="button"
          onPress={() => router.push('/(account)/my-record')}
          style={({ pressed }) => [styles.quickBtn, pressed && styles.pressed]}
        >
          <Text style={styles.quickTitle}>Thông tin BN</Text>
          <Text style={styles.quickSub}>Hồ sơ cá nhân</Text>
        </Pressable>
      </View>

      {denied && (
        <Banner
          tone="error"
          message="Quyền xem hồ sơ vừa bị thu hồi — dữ liệu đang hiển thị đã được xóa."
          action={{
            label: 'Kiểm tra lại liên kết',
            onPress: () => {
              setDenied(false);
              if (token) void loadGate(token);
            },
          }}
        />
      )}
      {loadError && !syncError && (
        <Banner
          tone="error"
          message={loadError.message}
          action={{ label: 'Thử lại', onPress: () => token && void loadRecords(token, 'refresh') }}
        />
      )}
      {syncError && lastSyncAt && (
        <Banner
          tone="error"
          message={`Đồng bộ gặp lỗi — đang hiển thị bản tải gần nhất (${formatTime(lastSyncAt)}).`}
          action={{ label: 'Thử lại', onPress: () => token && void loadRecords(token, 'refresh') }}
        />
      )}

      {/* Thanh Tab chọn mục */}
      <View style={styles.tabBar} accessibilityRole="tablist">
        {(
          [
            { key: 'treatment', label: `Điều trị (${summary?.length ?? 0})` },
            { key: 'visits', label: 'Lượt khám' },
            { key: 'payments', label: `Thanh toán (${transactions.length})` },
          ] as { key: TabKey; label: string }[]
        ).map(item => {
          const active = tab === item.key;
          return (
            <Pressable
              key={item.key}
              accessibilityRole="tab"
              accessibilityState={{ selected: active }}
              onPress={() => setTab(item.key)}
              style={[styles.tabItem, active && styles.tabItemActive]}
            >
              <Text style={[styles.tabText, active && styles.tabTextActive]} numberOfLines={1}>
                {item.label}
              </Text>
            </Pressable>
          );
        })}
      </View>

      {/* TAB 1: HỒ SƠ ĐIỀU TRỊ */}
      {tab === 'treatment' && (
        <View style={styles.tabContent}>
          {summary === null ? (
            <View style={styles.emptyCard}>
              <ActivityIndicator color={palette.primary} />
              <Text style={styles.muted}>Đang tải hồ sơ điều trị…</Text>
            </View>
          ) : summary.length === 0 ? (
            <View style={styles.emptyCard}>
              <Text style={styles.emptyTitle}>Chưa có hồ sơ điều trị</Text>
              <Text style={styles.muted}>
                Khi bác sĩ lập kế hoạch điều trị chính thức, hồ sơ sẽ hiển thị tại đây.
              </Text>
            </View>
          ) : (
            summary.map(item => {
              const open = item.state === 'Open';
              const paidCount = item.payments?.length ?? 0;
              const doneCount = item.performedItems?.length ?? 0;
              const planCount = item.agreedItems?.length ?? 0;
              return (
                <Pressable
                  key={item.dossierId}
                  accessibilityRole="button"
                  onPress={() => router.push(`/(account)/medical-records/${item.dossierId}`)}
                  style={({ pressed }) => [styles.dossierCard, pressed && styles.pressed]}
                >
                  <View style={styles.dossierHead}>
                    <Text style={styles.dossierCode}>{item.code}</Text>
                    <View style={[styles.pill, { backgroundColor: open ? '#EFF6FF' : '#ECFDF3' }]}>
                      <Text style={[styles.pillText, { color: open ? '#175CD3' : '#067647' }]}>
                        {dossierStateLabels[item.state]}
                      </Text>
                    </View>
                  </View>
                  <Text style={styles.dossierDiagnosis}>{item.diagnosis || 'Chưa ghi chẩn đoán'}</Text>
                  <Text style={styles.dossierDate}>Bắt đầu ngày {formatDate(item.startedOn)}</Text>
                  <View style={styles.statsRow}>
                    <StatChip label="Đã làm" value={String(doneCount)} />
                    <StatChip label="Kế hoạch" value={String(planCount)} />
                    <StatChip label="Thanh toán" value={String(paidCount)} />
                  </View>
                  <Text style={styles.cardLink}>Xem chi tiết hồ sơ →</Text>
                </Pressable>
              );
            })
          )}
        </View>
      )}

      {/* TAB 2: LƯỢT KHÁM */}
      {tab === 'visits' && (
        <View style={styles.tabContent}>
          <View style={styles.chipRow}>
            {(Object.keys(visitScopeLabels) as VisitScope[]).map(scope => {
              const active = visitsScope === scope;
              return (
                <Pressable
                  key={scope}
                  accessibilityRole="button"
                  accessibilityState={{ selected: active }}
                  onPress={() => setVisitsScope(scope)}
                  style={[styles.chip, active && styles.chipSelected]}
                >
                  <Text style={[styles.chipText, active && styles.chipTextSelected]}>
                    {visitScopeLabels[scope]}
                  </Text>
                </Pressable>
              );
            })}
          </View>

          {visitsError ? (
            <Banner
              tone="error"
              message={visitsError.message}
              action={{ label: 'Thử lại', onPress: () => token && void loadVisits(visitsScope, token) }}
            />
          ) : visits === null ? (
            <View style={styles.emptyCard}>
              <ActivityIndicator color={palette.primary} />
              <Text style={styles.muted}>Đang tải lượt khám…</Text>
            </View>
          ) : visits.length === 0 ? (
            <View style={styles.emptyCard}>
              <Text style={styles.emptyTitle}>Chưa có lượt khám</Text>
              <Text style={styles.muted}>Chưa có lượt khám nào trong mục này.</Text>
            </View>
          ) : (
            visits.map(visit => {
              const [color, background] =
                statusColors[visit.status as keyof typeof statusColors] ?? ['#344054', '#F2F4F7'];
              return (
                <Pressable
                  key={visit.code}
                  accessibilityRole="button"
                  onPress={() => router.push(`/(account)/appointments/${visit.code}`)}
                  style={({ pressed }) => [styles.listCard, pressed && styles.pressed]}
                >
                  <View style={styles.dossierHead}>
                    <Text style={styles.visitDate}>
                      {formatDate(visit.start)} · {formatClock(visit.start)}
                    </Text>
                    <View style={[styles.pill, { backgroundColor: background }]}>
                      <Text style={[styles.pillText, { color }]}>
                        {statusLabels[visit.status as keyof typeof statusLabels] ?? visit.status}
                      </Text>
                    </View>
                  </View>
                  <Text style={styles.muted}>
                    Bác sĩ: {visit.dentistName} · {visit.durationMinutes} phút
                  </Text>
                  <Text style={styles.cardLink}>Xem chi tiết lịch hẹn →</Text>
                </Pressable>
              );
            })
          )}
        </View>
      )}

      {/* TAB 3: THANH TOÁN */}
      {tab === 'payments' && (
        <View style={styles.tabContent}>
          <View style={styles.totalCard}>
            <Text style={styles.totalLabel}>Tổng thanh toán đã ghi nhận</Text>
            <Text style={styles.totalValue}>{money(totalPaid)}</Text>
            <Text style={styles.totalSub}>{transactions.length} giao dịch trên các hồ sơ điều trị</Text>
          </View>

          {summary === null ? (
            <View style={styles.emptyCard}>
              <ActivityIndicator color={palette.primary} />
              <Text style={styles.muted}>Đang tải lịch sử thanh toán…</Text>
            </View>
          ) : transactions.length === 0 ? (
            <View style={styles.emptyCard}>
              <Text style={styles.emptyTitle}>Chưa có giao dịch</Text>
              <Text style={styles.muted}>Chưa có khoản thanh toán nào được ghi nhận.</Text>
            </View>
          ) : (
            <View style={styles.listGroup}>
              {transactions.slice(0, showAllPayments ? undefined : 10).map((payment, idx) => (
                <View
                  key={`${payment.source}:${payment.id}`}
                  style={[styles.paymentRow, idx === 0 && { borderTopWidth: 0, paddingTop: 0 }]}
                >
                  <View style={{ flex: 1, gap: 3 }}>
                    <Text style={styles.paymentMethod}>{paymentMethodLabel(payment.method)}</Text>
                    <Text style={styles.muted}>
                      {formatDate(payment.paidOn)} · Hồ sơ {payment.dossierCode}
                    </Text>
                  </View>
                  <Text style={styles.paymentAmount}>{money(payment.totalVnd)}</Text>
                </View>
              ))}
              {transactions.length > 10 && (
                <Button
                  title={showAllPayments ? 'Thu gọn' : `Xem tất cả ${transactions.length} giao dịch`}
                  variant="secondary"
                  onPress={() => setShowAllPayments(value => !value)}
                />
              )}
            </View>
          )}
        </View>
      )}

      {showContact ? (
        <Banner
          tone="info"
          message="Ứng dụng chỉ đọc. Hãy liên hệ quầy lễ tân hoặc số điện thoại phòng khám trên lịch hẹn nếu cần hỗ trợ về hồ sơ."
          action={{ label: 'Đóng', onPress: () => setShowContact(false) }}
        />
      ) : (
        <Pressable onPress={() => setShowContact(true)} style={styles.contactLink} accessibilityRole="button">
          <Text style={styles.contactLinkText}>Cần chỉnh sửa thông tin hồ sơ? Liên hệ phòng khám</Text>
        </Pressable>
      )}

      {lastSyncAt && <Text style={styles.syncText}>Cập nhật gần nhất: {formatTime(lastSyncAt)}</Text>}
    </ScrollView>
  );
}

function StatChip({ label, value }: { label: string; value: string }) {
  return (
    <View style={styles.statChip}>
      <Text style={styles.statValue}>{value}</Text>
      <Text style={styles.statLabel}>{label}</Text>
    </View>
  );
}

const styles = StyleSheet.create({
  center: { flex: 1, alignItems: 'center', justifyContent: 'center', backgroundColor: '#F4F7FB', gap: spacing.sm },
  container: { padding: 16, gap: 14, paddingBottom: 40, backgroundColor: '#F4F7FB', flexGrow: 1 },
  badgeRow: { flexDirection: 'row' },
  muted: { color: '#617187', fontSize: 13, lineHeight: 19 },
  pressed: { opacity: 0.8 },

  heroCard: {
    backgroundColor: '#123F91',
    borderRadius: 20,
    padding: 18,
    gap: 12,
  },
  heroTop: { flexDirection: 'row', alignItems: 'center', gap: 14 },
  avatar: {
    width: 52,
    height: 52,
    borderRadius: 26,
    backgroundColor: 'rgba(255,255,255,0.18)',
    alignItems: 'center',
    justifyContent: 'center',
  },
  avatarText: { color: '#FFFFFF', fontSize: 18, fontWeight: '800' },
  heroName: { color: '#FFFFFF', fontSize: 19, fontWeight: '800' },
  heroMetaRow: { flexDirection: 'row', alignItems: 'center', gap: 8, flexWrap: 'wrap' },
  codePill: { backgroundColor: 'rgba(255,255,255,0.2)', paddingHorizontal: 8, paddingVertical: 2, borderRadius: 6 },
  codePillText: { color: '#FFFFFF', fontSize: 12, fontWeight: '700' },
  heroMeta: { color: '#D9E8FF', fontSize: 13 },
  heroFooter: { color: '#BFD7FF', fontSize: 12, borderTopWidth: 1, borderTopColor: 'rgba(255,255,255,0.15)', paddingTop: 10 },

  quickRow: { flexDirection: 'row', gap: 8 },
  quickBtn: {
    flex: 1,
    backgroundColor: '#FFFFFF',
    borderRadius: 14,
    borderWidth: 1,
    borderColor: '#E0E7F0',
    paddingVertical: 12,
    paddingHorizontal: 10,
    gap: 2,
  },
  quickTitle: { color: '#17233D', fontSize: 13, fontWeight: '800' },
  quickSub: { color: '#617187', fontSize: 11 },

  tabBar: {
    flexDirection: 'row',
    backgroundColor: '#E6EEF8',
    borderRadius: 14,
    padding: 4,
    gap: 4,
  },
  tabItem: {
    flex: 1,
    minHeight: 40,
    borderRadius: 10,
    alignItems: 'center',
    justifyContent: 'center',
    paddingHorizontal: 6,
  },
  tabItemActive: { backgroundColor: '#FFFFFF' },
  tabText: { color: '#475467', fontSize: 13, fontWeight: '600' },
  tabTextActive: { color: colors.primary, fontWeight: '800' },
  tabContent: { gap: 12 },

  emptyCard: {
    backgroundColor: '#FFFFFF',
    borderRadius: 16,
    borderWidth: 1,
    borderColor: '#E0E7F0',
    padding: 24,
    alignItems: 'center',
    gap: 6,
  },
  emptyTitle: { fontSize: 16, fontWeight: '700', color: '#17233D' },

  dossierCard: {
    backgroundColor: '#FFFFFF',
    borderRadius: 16,
    borderWidth: 1,
    borderColor: '#E0E7F0',
    padding: 16,
    gap: 8,
  },
  dossierHead: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 8 },
  dossierCode: { fontSize: 15, fontWeight: '800', color: colors.primary },
  dossierDiagnosis: { fontSize: 16, fontWeight: '700', color: '#17233D', lineHeight: 22 },
  dossierDate: { fontSize: 13, color: '#617187' },
  statsRow: { flexDirection: 'row', gap: 8, marginTop: 4 },
  statChip: {
    flex: 1,
    backgroundColor: '#F7FAFF',
    borderRadius: 10,
    borderWidth: 1,
    borderColor: '#E2ECFA',
    paddingVertical: 8,
    alignItems: 'center',
  },
  statValue: { fontSize: 16, fontWeight: '800', color: '#17233D' },
  statLabel: { fontSize: 11, color: '#617187', fontWeight: '600' },
  cardLink: { color: colors.primary, fontSize: 13, fontWeight: '700', marginTop: 2 },

  chipRow: { flexDirection: 'row', gap: 8 },
  chip: {
    borderWidth: 1,
    borderColor: '#D0D8E4',
    borderRadius: 999,
    minHeight: 38,
    justifyContent: 'center',
    paddingHorizontal: 14,
    backgroundColor: '#FFFFFF',
  },
  chipSelected: { backgroundColor: colors.primary, borderColor: colors.primary },
  chipText: { fontSize: 13, color: '#344054', fontWeight: '600' },
  chipTextSelected: { color: '#FFFFFF', fontWeight: '700' },

  listCard: {
    backgroundColor: '#FFFFFF',
    borderRadius: 16,
    borderWidth: 1,
    borderColor: '#E0E7F0',
    padding: 14,
    gap: 6,
  },
  visitDate: { fontSize: 15, fontWeight: '700', color: '#17233D' },

  totalCard: {
    backgroundColor: '#EFF6FF',
    borderRadius: 16,
    borderWidth: 1,
    borderColor: '#BFDBFE',
    padding: 16,
    gap: 4,
  },
  totalLabel: { fontSize: 13, fontWeight: '700', color: colors.primary },
  totalValue: { fontSize: 24, fontWeight: '800', color: '#17233D' },
  totalSub: { fontSize: 12, color: '#475467' },

  listGroup: {
    backgroundColor: '#FFFFFF',
    borderRadius: 16,
    borderWidth: 1,
    borderColor: '#E0E7F0',
    padding: 14,
    gap: 12,
  },
  paymentRow: {
    flexDirection: 'row',
    justifyContent: 'space-between',
    alignItems: 'center',
    gap: 10,
    borderTopWidth: 1,
    borderTopColor: '#EEF2F6',
    paddingTop: 12,
  },
  paymentMethod: { color: '#17233D', fontSize: 15, fontWeight: '700' },
  paymentAmount: { color: colors.primary, fontSize: 15, fontWeight: '800' },

  pill: { borderRadius: 999, paddingHorizontal: 10, paddingVertical: 4 },
  pillText: { fontSize: 12, fontWeight: '700' },

  contactLink: { alignItems: 'center', paddingVertical: 8 },
  contactLinkText: { color: colors.primary, fontSize: 13, fontWeight: '600' },
  syncText: { fontSize: 12, color: '#8A96A8', textAlign: 'center' },
});

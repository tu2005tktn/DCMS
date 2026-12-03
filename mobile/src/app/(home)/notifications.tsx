/**
 * S26 — NotificationListScreen (Mobile parity with Web NotificationBell).
 *
 * Hiển thị toàn bộ thông báo của khách hàng từ `/api/notifications`:
 * - Đặt lịch / nhắc lịch / thay đổi lịch hẹn
 * - Kết quả khám đã cập nhật / Lượt khám đã hoàn tất / Tài liệu khám đã sẵn sàng
 * - Kế hoạch điều trị đã cập nhật / Hồ sơ điều trị đã cập nhật
 * - Đơn thuốc mới của bạn
 *
 * Mở deep link luôn kiểm tra quyền lại qua `POST /api/notifications/check-deep-link`
 * và điều hướng tới đúng màn hình trong ứng dụng.
 */

import { useFocusEffect, useRouter } from 'expo-router';
import * as Notifications from 'expo-notifications';
import { useCallback, useEffect, useRef, useState } from 'react';
import { ActivityIndicator, AppState, FlatList, Platform, Pressable, RefreshControl, StyleSheet, Text, View } from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';
import { useSession } from '@/features/auth/session/useSession';
import { notificationRepo } from '@/features/appointments/notification.repo';
import { formatNotificationTime, mobileRouteFor } from '@/features/appointments/notification-routes';
import type { NotificationDto } from '@/features/appointments/notification.types';
import { colors } from '@/theme/colors';
import { spacing } from '@/theme/spacing';
import { typography } from '@/theme/typography';

type LoadState =
  | { kind: 'loading' }
  | { kind: 'empty' }
  | { kind: 'error'; message: string }
  | { kind: 'ready'; items: NotificationDto[]; nextCursor: string | null };

export default function NotificationListScreen() {
  const router = useRouter();
  const { state } = useSession();
  const accountId = state.status === 'authenticated' ? state.user.id : null;
  const accessToken = state.status === 'authenticated' ? state.accessToken : null;

  const [load, setLoad] = useState<LoadState>({ kind: 'loading' });
  const [refreshing, setRefreshing] = useState(false);
  const [loadingMore, setLoadingMore] = useState(false);
  const [markingAll, setMarkingAll] = useState(false);
  const [unreadOnly, setUnreadOnly] = useState(false);
  const [actionError, setActionError] = useState<string | null>(null);
  const requestSeq = useRef(0);

  const reload = useCallback(async (silent = false) => {
    if (accountId === null || !accessToken) {
      setLoad({ kind: 'empty' });
      return;
    }
    const seq = ++requestSeq.current;
    if (!silent) {
      setLoad(prev => (prev.kind === 'ready' ? prev : { kind: 'loading' }));
    }
    try {
      const result = await notificationRepo.list(accountId, { limit: 30, unreadOnly }, accessToken);
      if (seq !== requestSeq.current) return;
      const items = result.items;
      setLoad(items.length === 0 ? { kind: 'empty' } : { kind: 'ready', items, nextCursor: result.nextCursor });
    } catch {
      if (seq !== requestSeq.current) return;
      setLoad({ kind: 'error', message: 'Không thể kết nối máy chủ. Vui lòng thử lại.' });
    }
  }, [accountId, accessToken, unreadOnly]);

  const loadMore = useCallback(async () => {
    if (load.kind !== 'ready' || !load.nextCursor || loadingMore || accountId === null || !accessToken) return;
    setLoadingMore(true);
    try {
      const page = await notificationRepo.list(accountId, { limit: 30, unreadOnly, cursor: load.nextCursor }, accessToken);
      setLoad(current => {
        if (current.kind !== 'ready') return current;
        const merged = [...current.items, ...page.items.filter(item => !current.items.some(x => x.id === item.id))];
        return { kind: 'ready', items: merged, nextCursor: page.nextCursor };
      });
    } catch {
      setActionError('Không tải thêm được thông báo. Vui lòng thử lại.');
    } finally {
      setLoadingMore(false);
    }
  }, [load, loadingMore, accountId, accessToken, unreadOnly]);

  useFocusEffect(useCallback(() => {
    void reload();
    const timer = setInterval(() => { void reload(true); }, 30_000);
    const appStateSub = AppState.addEventListener('change', next => {
      if (next === 'active') void reload(true);
    });
    const pushSub = Platform.OS === 'android'
      ? Notifications.addNotificationReceivedListener(() => { void reload(true); })
      : null;
    return () => {
      clearInterval(timer);
      appStateSub.remove();
      pushSub?.remove();
    };
  }, [reload]));

  useEffect(() => {
    setActionError(null);
  }, [unreadOnly]);

  const markAllRead = useCallback(async () => {
    if (load.kind !== 'ready' || accountId === null || !accessToken || markingAll) return;
    const ids = load.items.filter(item => item.readAt === null).map(item => item.id).slice(0, 100);
    if (ids.length === 0) return;
    setMarkingAll(true);
    setActionError(null);
    try {
      await notificationRepo.markReadBatch({ notificationIds: ids, expectedAccountId: accountId }, accessToken);
      await reload(true);
    } catch {
      setActionError('Không thể đánh dấu tất cả đã đọc. Vui lòng thử lại.');
    } finally {
      setMarkingAll(false);
    }
  }, [load, accountId, accessToken, markingAll, reload]);

  const openNotification = useCallback(async (n: NotificationDto) => {
    setActionError(null);
    if (accountId !== null && n.readAt === null) {
      const result = await notificationRepo.markReadOne(n.id, accountId, accessToken);
      if (!result.ok) {
        setActionError('Chưa đánh dấu đã đọc được. Vui lòng thử lại.');
        return;
      }
      const readAt = new Date().toISOString();
      setLoad(current => {
        if (current.kind !== 'ready') return current;
        const nextItems = unreadOnly
          ? current.items.filter(x => x.id !== n.id)
          : current.items.map(x => (x.id === n.id ? { ...x, readAt } : x));
        return nextItems.length === 0 ? { kind: 'empty' } : { ...current, items: nextItems };
      });
    }
    const target = mobileRouteFor(n.deepLink);
    if (n.deepLink && target && accountId !== null) {
      const check = await notificationRepo.checkDeepLink({ deepLink: n.deepLink }, accountId, accessToken);
      if (!check.allowed) {
        setActionError(check.reason ?? 'Không có quyền mở thông báo này.');
        return;
      }
      router.push(target);
    }
  }, [accountId, accessToken, unreadOnly, router]);

  const hasUnreadShown = load.kind === 'ready' && load.items.some(item => item.readAt === null);

  if (load.kind === 'loading') {
    return (
      <SafeAreaView style={styles.center} edges={['top']}>
        <ActivityIndicator color={colors.primary} />
        <Text style={styles.muted}>Đang tải thông báo…</Text>
      </SafeAreaView>
    );
  }

  return (
    <SafeAreaView style={styles.safe} edges={['top']}>
      <View style={styles.header}>
        <View style={styles.headerRow}>
          <Text style={styles.title}>Thông báo</Text>
          <Pressable
            onPress={() => void markAllRead()}
            disabled={!hasUnreadShown || markingAll}
            accessibilityRole="button"
            style={styles.markAllBtn}
          >
            <Text style={[styles.markAllText, (!hasUnreadShown || markingAll) && styles.markAllDisabled]}>
              {markingAll ? 'Đang cập nhật…' : 'Đánh dấu tất cả đã đọc'}
            </Text>
          </Pressable>
        </View>
        <View style={styles.filters}>
          <Pressable onPress={() => setUnreadOnly(false)} style={[styles.filter, !unreadOnly && styles.filterActive]} accessibilityRole="button">
            <Text style={[styles.filterText, !unreadOnly && styles.filterTextActive]}>Tất cả</Text>
          </Pressable>
          <Pressable onPress={() => setUnreadOnly(true)} style={[styles.filter, unreadOnly && styles.filterActive]} accessibilityRole="button">
            <Text style={[styles.filterText, unreadOnly && styles.filterTextActive]}>Chưa đọc</Text>
          </Pressable>
        </View>
        {actionError ? <Text style={styles.actionError}>{actionError}</Text> : null}
      </View>

      <FlatList
        data={load.kind === 'ready' ? load.items : []}
        keyExtractor={(item) => item.id}
        contentContainerStyle={styles.listContent}
        ItemSeparatorComponent={() => <View style={styles.sep} />}
        refreshControl={
          <RefreshControl refreshing={refreshing} onRefresh={async () => { setRefreshing(true); await reload(true); setRefreshing(false); }} tintColor={colors.primary} />
        }
        ListEmptyComponent={
          load.kind === 'error' ? (
            <View style={styles.errorBox}>
              <Text style={styles.errorTitle}>Lỗi</Text>
              <Text style={styles.errorBody}>{load.message}</Text>
              <Pressable onPress={() => void reload()} style={styles.retryBtn}><Text style={styles.retryText}>Thử lại</Text></Pressable>
            </View>
          ) : (
            <View style={styles.emptyBox}>
              <Text style={styles.emptyTitle}>Chưa có thông báo</Text>
              <Text style={styles.emptyBody}>
                {unreadOnly
                  ? 'Bạn đã đọc hết thông báo.'
                  : 'Khi có lịch hẹn mới, kết quả khám, kế hoạch điều trị hoặc đơn thuốc, thông báo sẽ xuất hiện ở đây.'}
              </Text>
            </View>
          )
        }
        ListFooterComponent={
          load.kind === 'ready' && load.nextCursor ? (
            <Pressable onPress={() => void loadMore()} disabled={loadingMore} style={styles.loadMoreBtn} accessibilityRole="button">
              <Text style={styles.loadMoreText}>{loadingMore ? 'Đang tải thêm…' : 'Xem thêm thông báo'}</Text>
            </Pressable>
          ) : null
        }
        renderItem={({ item }) => {
          const unread = item.readAt === null;
          return (
            <Pressable
              onPress={() => void openNotification(item)}
              style={({ pressed }) => [styles.card, unread && styles.cardUnread, pressed && styles.cardPressed]}
              accessibilityRole="button"
            >
              <View style={styles.cardTop}>
                {unread ? <View style={styles.dot} /> : null}
                <Text style={styles.cardTitle}>{item.title}</Text>
              </View>
              <Text style={styles.cardBody}>{item.body}</Text>
              <View style={styles.cardFooter}>
                <Text style={styles.cardTime}>{formatNotificationTime(item.createdAt)}</Text>
                {item.hasExternalFailure ? (
                  <View style={styles.failBadge}>
                    <Text style={styles.failText}>Gửi email/push thất bại</Text>
                  </View>
                ) : null}
              </View>
            </Pressable>
          );
        }}
      />
    </SafeAreaView>
  );
}

const styles = StyleSheet.create({
  safe: { flex: 1, backgroundColor: '#F4F7FB' },
  center: { flex: 1, alignItems: 'center', justifyContent: 'center', gap: spacing.sm, backgroundColor: '#F4F7FB' },
  header: { paddingHorizontal: spacing.lg, paddingTop: spacing.md, paddingBottom: spacing.md, gap: spacing.xs, borderBottomWidth: 1, borderBottomColor: '#E0E7F0', backgroundColor: '#FFFFFF' },
  headerRow: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center', gap: spacing.sm },
  title: { fontSize: typography.heading, fontWeight: '800', color: '#17233D' },
  markAllBtn: { paddingVertical: 6, paddingHorizontal: 4 },
  markAllText: { fontSize: 13, fontWeight: '700', color: '#175CD3' },
  markAllDisabled: { color: '#98A2B3' },
  filters: { flexDirection: 'row', gap: spacing.sm, marginTop: spacing.xs },
  filter: { flex: 1, minHeight: 40, alignItems: 'center', justifyContent: 'center', paddingHorizontal: spacing.md, borderRadius: 10, backgroundColor: '#F2F4F7', borderWidth: 1, borderColor: '#E4E7EC' },
  filterActive: { backgroundColor: '#175CD3', borderColor: '#175CD3' },
  filterText: { color: '#344054', fontWeight: '600', fontSize: 14 },
  filterTextActive: { color: '#FFFFFF' },
  actionError: { color: colors.danger, paddingTop: spacing.xs, fontSize: 13 },
  listContent: { padding: spacing.md, paddingBottom: spacing.xl },
  card: { backgroundColor: '#FFFFFF', borderRadius: 12, padding: 14, gap: 6, borderWidth: 1, borderColor: '#E4E7EC' },
  cardUnread: { borderColor: '#C7DCFF', backgroundColor: '#F0F6FF' },
  cardPressed: { opacity: 0.85 },
  cardTop: { flexDirection: 'row', alignItems: 'center', gap: 8 },
  dot: { width: 8, height: 8, borderRadius: 4, backgroundColor: '#175CD3' },
  cardTitle: { fontSize: 15, fontWeight: '700', color: '#101828', flex: 1 },
  cardBody: { fontSize: 14, color: '#344054', lineHeight: 20 },
  cardFooter: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center', marginTop: 2 },
  cardTime: { color: '#667085', fontSize: 12 },
  failBadge: { paddingHorizontal: 8, paddingVertical: 2, borderRadius: 6, backgroundColor: '#FEF3C7' },
  failText: { fontSize: 11, color: '#B45309', fontWeight: '600' },
  sep: { height: 10 },
  loadMoreBtn: { marginTop: 12, paddingVertical: 12, borderRadius: 10, backgroundColor: '#FFFFFF', borderWidth: 1, borderColor: '#D0D5DD', alignItems: 'center' },
  loadMoreText: { color: '#175CD3', fontWeight: '700', fontSize: 14 },
  emptyBox: { padding: spacing.lg, backgroundColor: '#FFFFFF', borderRadius: 12, gap: spacing.xs, borderWidth: 1, borderColor: '#E4E7EC' },
  emptyTitle: { fontSize: typography.body + 1, fontWeight: '700', color: '#101828' },
  emptyBody: { color: '#667085', fontSize: 14, lineHeight: 20 },
  errorBox: { padding: spacing.lg, backgroundColor: colors.dangerSoft ?? '#FBDADA', borderRadius: 12, gap: spacing.xs },
  errorTitle: { fontSize: typography.body, fontWeight: '700', color: colors.danger },
  errorBody: { color: colors.text, fontSize: typography.caption + 1 },
  retryBtn: { marginTop: spacing.sm, paddingVertical: spacing.sm, alignItems: 'center', backgroundColor: colors.primary, borderRadius: 8 },
  retryText: { color: colors.onPrimary, fontWeight: '600' },
  muted: { color: colors.muted },
});

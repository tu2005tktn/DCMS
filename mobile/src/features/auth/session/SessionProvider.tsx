/**
 * SessionProvider — quản lý vòng đời phiên cho cả app.
 *
 * Tích hợp:
 *  - Hydrate lúc khởi động: đọc token từ SecureStore (native) / sessionStorage (web), gọi /me.
 *  - Auto refresh: cứ 30s gọi /me (giống web UC01-UC31.md), kèm khi app focus. Trước đó, nếu access token
 *    sắp hết hạn (< 2 phút) thì đổi refresh token lấy token mới (POST /api/auth/refresh, xoay vòng, một lượt một lúc).
 *  - 401 từ /me -> thử làm mới một lần; vẫn 401 -> tự động sign out (khoá, phiên bị thu hồi, hoặc không thao tác
 *    quá thời gian "Tự đăng xuất" của phòng khám — docs/specs/SESSION-IDLE-TIMEOUT.vi.md).
 *  - Cung cấp signIn / signOut / refresh qua context.
 *
 * Lưu ý: Provider không can thiệp vào form "thay đổi chưa lưu". Mỗi form cần tự phát hiện
 * dirty state và gọi useUnsavedChanges() nếu cần chặn navigation.
 */

import { createContext, useCallback, useEffect, useMemo, useRef, useState, type PropsWithChildren } from 'react';
import { AppState, type AppStateStatus, Platform } from 'react-native';
import { ApiError } from '@/services/api/api-error';
import { signInApi } from '@/features/auth/sign-in/sign-in.api';
import { tokenStorage } from '@/services/storage/token-storage';
import { unregisterPushDevice } from '@/features/appointments/push-notifications';
import type { SessionContextValue, SessionState } from './session.types';

export const SessionContext = createContext<SessionContextValue | undefined>(undefined);

const REFRESH_INTERVAL_MS = 30_000;
/** Làm mới access token khi còn ít hơn chừng này (mili giây). */
const RENEW_BEFORE_MS = 120_000;

function expiresSoon(expiresAt: string): boolean {
  const at = Date.parse(expiresAt);
  return Number.isFinite(at) && at - Date.now() <= RENEW_BEFORE_MS;
}

type Renewed = { accessToken: string; expiresAt: string };

// eslint-disable-next-line no-console
const debug = (...args: unknown[]) => console.log('[SessionProvider]', ...args);

interface SessionProviderProps extends PropsWithChildren {
  /**
   * Bật auto refresh. Mặc định bật; tắt để test/SSR.
   */
  enableAutoRefresh?: boolean;
}

export function SessionProvider({ children, enableAutoRefresh = true }: SessionProviderProps) {
  const [state, setState] = useState<SessionState>({ status: 'initializing' });
  /** Lưu interval id để cleanup đúng. */
  const intervalRef = useRef<ReturnType<typeof setInterval> | null>(null);
  /** Tránh gọi refresh chồng nhau. */
  const inFlightRef = useRef<Promise<boolean> | null>(null);
  /** Refresh token hiện tại (cũng nằm trong SecureStore). */
  const refreshTokenRef = useRef<string | null>(null);
  /** Một lượt đổi token tại một thời điểm: dùng lại refresh token cũ sẽ làm server thu hồi cả phiên. */
  const renewRef = useRef<Promise<Renewed | null> | null>(null);

  /** Đổi refresh token lấy access token mới. null = không có refresh token hoặc phiên đã hết (401/403). */
  const renew = useCallback(async (): Promise<Renewed | null> => {
    if (renewRef.current) return renewRef.current;
    const task = (async () => {
      const token = refreshTokenRef.current ?? await tokenStorage.getRefresh();
      if (!token) return null;
      try {
        const result = await signInApi.refresh(token);
        refreshTokenRef.current = result.refreshToken;
        await tokenStorage.set(result.accessToken);
        await tokenStorage.setRefresh(result.refreshToken);
        return { accessToken: result.accessToken, expiresAt: result.expiresAt };
      } catch (error) {
        if (error instanceof ApiError && (error.status === 401 || error.status === 403)) {
          refreshTokenRef.current = null;
          return null;
        }
        throw error;
      } finally {
        renewRef.current = null;
      }
    })();
    renewRef.current = task;
    return task;
  }, []);

  const clearTimer = useCallback(() => {
    if (intervalRef.current !== null) {
      clearInterval(intervalRef.current);
      intervalRef.current = null;
    }
  }, []);

  /** Bản refresh mới nhất: timer được tạo một lần nên phải đọc qua ref, không giữ closure của lần render đầu. */
  const refreshRef = useRef<() => Promise<boolean>>(async () => false);

  const startTimer = useCallback(() => {
    clearTimer();
    if (!enableAutoRefresh) return;
    intervalRef.current = setInterval(() => {
      void refreshRef.current();
    }, REFRESH_INTERVAL_MS);
  }, [clearTimer, enableAutoRefresh]);

  const refresh = useCallback(async (): Promise<boolean> => {
    if (inFlightRef.current) return inFlightRef.current;
    const task = (async () => {
      if (state.status !== 'authenticated') return false;
      let token = state.accessToken;
      const apply = (next: Renewed) => {
        token = next.accessToken;
        setState((prev) => prev.status === 'authenticated' ? { ...prev, ...next } : prev);
      };
      try {
        if (expiresSoon(state.expiresAt)) {
          const next = await renew();
          if (next) apply(next);
        }
        let user;
        try {
          user = await signInApi.me(token);
        } catch (error) {
          // Access token đã hết hạn (ví dụ app nằm nền lâu): làm mới một lần rồi thử lại.
          if (!(error instanceof ApiError && error.status === 401)) throw error;
          const next = await renew();
          if (!next) throw error;
          apply(next);
          user = await signInApi.me(token);
        }
        setState((prev) =>
          prev.status === 'authenticated'
            ? { ...prev, user }
            : prev,
        );
        return true;
      } catch (error) {
        if (error instanceof ApiError && (error.status === 401 || error.status === 403)) {
          refreshTokenRef.current = null;
          // Phiên hết hạn hoặc bị thu hồi — tự đăng xuất, KHÔNG báo lỗi cho người dùng.
          await tokenStorage.clear();
          setState({ status: 'anonymous' });
          return false;
        }
        if (error instanceof ApiError && error.status >= 500) {
          setState({ status: 'error', message: 'Máy chủ đang bận. Vui lòng thử lại sau.' });
          return false;
        }
        // Lỗi mạng — không thay đổi state, giữ phiên, lần refresh sau sẽ thử lại.
        return true;
      } finally {
        inFlightRef.current = null;
      }
    })();
    inFlightRef.current = task;
    return task;
  }, [state, renew]);
  refreshRef.current = refresh;

  // Hydrate khi mount.
  useEffect(() => {
    let cancelled = false;
    (async () => {
      try {
        const token = await tokenStorage.get();
        if (!token) {
          if (!cancelled) setState({ status: 'anonymous' });
          return;
        }
        let accessToken = token;
        let expiresAt = '';
        let user;
        try {
          user = await signInApi.me(token);
        } catch (error) {
          if (!(error instanceof ApiError && error.status === 401)) throw error;
          const next = await renew();
          if (!next) throw error;
          ({ accessToken, expiresAt } = next);
          user = await signInApi.me(accessToken);
        }
        if (cancelled) return;
        setState({ status: 'authenticated', accessToken, expiresAt, user });
      } catch (error) {
        if (cancelled) return;
        if (error instanceof ApiError && (error.status === 401 || error.status === 403)) {
          await tokenStorage.clear().catch(() => undefined);
          setState({ status: 'anonymous' });
          return;
        }
        setState({ status: 'error', message: 'Không thể kết nối máy chủ. Vui lòng thử lại.' });
      }
    })();
    return () => {
      cancelled = true;
    };
  }, []);

  // Bật timer khi authenticated, tắt khi không còn.
  useEffect(() => {
    if (state.status === 'authenticated') {
      startTimer();
    } else {
      clearTimer();
    }
    return clearTimer;
  }, [state.status, startTimer, clearTimer]);

  // Focus / foreground -> refresh.
  useEffect(() => {
    if (!enableAutoRefresh) return;
    const sub = AppState.addEventListener('change', (next: AppStateStatus) => {
      if (next === 'active' && state.status === 'authenticated') {
        void refresh();
      }
    });
    return () => sub.remove();
  }, [enableAutoRefresh, refresh, state.status]);

  // Web visibility change.
  useEffect(() => {
    if (!enableAutoRefresh || Platform.OS !== 'web') return;
    const handler = () => {
      if (document.visibilityState === 'visible' && state.status === 'authenticated') {
        void refresh();
      }
    };
    document.addEventListener('visibilitychange', handler);
    return () => document.removeEventListener('visibilitychange', handler);
  }, [enableAutoRefresh, refresh, state.status]);

  const signIn = useCallback<SessionContextValue['signIn']>(async (snapshot) => {
    await tokenStorage.set(snapshot.accessToken);
    refreshTokenRef.current = snapshot.refreshToken ?? null;
    if (snapshot.refreshToken) await tokenStorage.setRefresh(snapshot.refreshToken);
    setState({
      status: 'authenticated',
      user: snapshot.user,
      accessToken: snapshot.accessToken,
      expiresAt: snapshot.expiresAt,
    });
  }, []);

  const signOut = useCallback<SessionContextValue['signOut']>(async (reason = 'user') => {
    const current = state;
    debug('signOut called', { reason, status: current.status });
    if (current.status === 'authenticated') {
      await unregisterPushDevice(current.accessToken).catch(() => undefined);
      try {
        const result = await signInApi.signOut(current.accessToken);
        debug('signOut API response', { revoked: result.revoked, status: result.status });
      } catch (error) {
        // ignore — vẫn phải clear local để bảo vệ tài khoản
        debug('signOut API error (continuing)', error);
      }
    }
    refreshTokenRef.current = null;
    try {
      await tokenStorage.clear();
    } catch (e) {
      debug('tokenStorage.clear error', e);
    }
    setState({ status: 'anonymous' });
    debug('state -> anonymous');
    // Lý do có thể được UI dùng để hiển thị thông báo (ví dụ "Phiên đã hết hạn").
    if (reason === 'expired' || reason === 'role-revoked') {
      // Đẩy thông báo qua global event — screen đang hiển thị sẽ tự subscribe nếu cần.
      // Ở đây giữ đơn giản: SessionProvider không gắn message, để screen S01 tự dịch.
    }
  }, [state]);

  const value = useMemo<SessionContextValue>(
    () => ({ state, signIn, signOut, refresh }),
    [state, signIn, signOut, refresh],
  );

  return <SessionContext.Provider value={value}>{children}</SessionContext.Provider>;
}

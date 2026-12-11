import { createContext, useCallback, useContext, useEffect, useRef, useState, type ReactNode } from 'react';
import { ApiError, expiresSoon } from '../../services/api';
import { customerApi } from '../../services/customerApi';
import { errorMessage } from '../../services/errors';

export type CustomerUser = {
  id: number; userName: string; fullName: string; accountType: string; roles: string[];
  effectiveRoles: string[]; permissions: string[]; hasVerifiedPatientLink: boolean;
  phoneNumber?: string | null; email?: string | null;
};
type SignInResponse = { accessToken: string; refreshToken?: string; user: CustomerUser };
type RefreshResponse = { accessToken: string; refreshToken: string };
type CustomerState =
  | { status: 'initializing' }
  | { status: 'error'; message: string }
  | { status: 'anonymous'; message?: string }
  | { status: 'authenticated'; user: CustomerUser; accessToken: string };
type CustomerAuth = {
  state: CustomerState;
  signIn: (userName: string, password: string) => Promise<void>;
  signInWithGoogle: (idToken: string) => Promise<void>;
  signOut: () => Promise<void>;
  expire: () => void;
  reload: () => Promise<void>;
};

// The tab keeps the customer session across reloads (sessionStorage), like the staff client; closing the tab ends it.
const storageKey = 'dcms.customer.accessToken';
const refreshKey = 'dcms.customer.refreshToken';
// The access token lives 15 minutes: renew it this long before it expires (the session check runs every 30 s).
const renewMarginMs = 120_000;
const Context = createContext<CustomerAuth | null>(null);
function readToken() { try { return sessionStorage.getItem(storageKey); } catch { return null; } }
function readRefresh() { try { return sessionStorage.getItem(refreshKey); } catch { return null; } }
function storeToken(value: string, refresh?: string) {
  try {
    sessionStorage.setItem(storageKey, value);
    if (refresh) sessionStorage.setItem(refreshKey, refresh); else sessionStorage.removeItem(refreshKey);
  } catch { /* Memory state still works. */ }
}
function clearToken() {
  try { sessionStorage.removeItem(storageKey); sessionStorage.removeItem(refreshKey); } catch { /* No stored token. */ }
}

export function CustomerAuthProvider({ children }: { children: ReactNode }) {
  const [state, setState] = useState<CustomerState>({ status: 'initializing' });
  const activeToken = useRef<string | null>(readToken());

  const expire = useCallback((expectedToken?: string) => {
    if (expectedToken && activeToken.current !== expectedToken) return;
    activeToken.current = null;
    clearToken();
    setState({ status: 'anonymous', message: 'Phiên khách hàng đã hết hạn. Vui lòng đăng nhập lại.' });
  }, []);

  // Swaps the refresh token for a new pair shortly before the access token expires, one swap at a time (the server
  // rotates refresh tokens and treats a reused one as theft). Returns the token to use, or null once the session ended.
  const renewing = useRef<{ token: string; promise: Promise<string | null> } | null>(null);
  const renew = useCallback(async (token: string): Promise<string | null> => {
    if (!expiresSoon(token, renewMarginMs)) return token;
    if (renewing.current?.token === token) return renewing.current.promise;
    const refreshToken = readRefresh();
    if (!refreshToken) return token;
    const promise = customerApi<RefreshResponse>('/api/auth/refresh', { method: 'POST', body: JSON.stringify({ refreshToken }) })
      .then(result => {
        // Signed out or signed in again meanwhile: the new pair belongs to a session nobody uses.
        if (activeToken.current !== token) return activeToken.current;
        activeToken.current = result.accessToken;
        storeToken(result.accessToken, result.refreshToken);
        setState(current => current.status === 'authenticated' ? { ...current, accessToken: result.accessToken } : current);
        return result.accessToken;
      })
      .catch(error => {
        if (error instanceof ApiError && error.status === 401) { expire(token); return null; }
        return token; // Offline or server busy: keep the session and try again at the next check.
      })
      .finally(() => { if (renewing.current?.token === token) renewing.current = null; });
    renewing.current = { token, promise };
    return promise;
  }, [expire]);

  const reload = useCallback(async () => {
    const stored = readToken();
    if (!stored) { setState({ status: 'anonymous' }); return; }
    activeToken.current = stored;
    setState({ status: 'initializing' });
    const token = await renew(stored);
    if (!token || activeToken.current !== token) return;
    try {
      const user = await customerApi<CustomerUser>('/api/auth/me', {}, token);
      if (activeToken.current !== token) return;
      if (user.accountType !== 'Public') {
        activeToken.current = null; clearToken(); setState({ status: 'anonymous' }); return;
      }
      setState({ status: 'authenticated', user, accessToken: token });
    } catch (error) {
      if (activeToken.current !== token) return;
      if (error instanceof ApiError && (error.status === 401 || error.status === 403)) {
        expire(token);
      } else {
        setState({ status: 'error', message: errorMessage(error) });
      }
    }
  }, [expire, renew]);

  useEffect(() => { void reload(); }, [reload]);
  useEffect(() => {
    if (state.status !== 'authenticated') return;
    const { accessToken } = state;
    const check = async () => {
      // A renewed token changes the state, which restarts this effect with the new token.
      if (await renew(accessToken) !== accessToken) return;
      void customerApi<CustomerUser>('/api/auth/me', {}, accessToken)
        .then(user => {
          if (user.accountType !== 'Public') { expire(accessToken); return; }
          setState(current => current.status === 'authenticated' && current.accessToken === accessToken
            ? { ...current, user } : current);
        })
        .catch(error => {
          if (error instanceof ApiError && (error.status === 401 || error.status === 403)) expire(accessToken);
        });
    };
    const run = () => { void check(); };
    const timer = window.setInterval(run, 30_000);
    window.addEventListener('focus', run);
    return () => { window.clearInterval(timer); window.removeEventListener('focus', run); };
  }, [state.status === 'authenticated' ? state.accessToken : null, expire, renew]);

  async function acceptSession(response: SignInResponse) {
    if (!response.accessToken || !response.user) throw new ApiError(502, 'MSG49', 'Phản hồi đăng nhập không hợp lệ.');
    if (response.user.accountType !== 'Public') {
      await customerApi<void>('/api/auth/sign-out', { method: 'POST' }, response.accessToken).catch(() => undefined);
      throw new ApiError(403, 'MSG05', 'Đây là tài khoản nhân viên. Vui lòng chọn đăng nhập Nhân viên.');
    }
    activeToken.current = response.accessToken;
    storeToken(response.accessToken, response.refreshToken);
    setState({ status: 'authenticated', user: response.user, accessToken: response.accessToken });
  }

  async function signIn(userName: string, password: string) {
    const response = await customerApi<SignInResponse>('/api/auth/sign-in', {
      method: 'POST', body: JSON.stringify({ userName: userName.trim(), password }),
    });
    await acceptSession(response);
  }

  async function signInWithGoogle(idToken: string) {
    const response = await customerApi<SignInResponse>('/api/auth/google/sign-in', {
      method: 'POST', body: JSON.stringify({ idToken }),
    });
    await acceptSession(response);
  }

  async function signOut() {
    const token = state.status === 'authenticated' ? state.accessToken : readToken();
    activeToken.current = null;
    clearToken();
    setState({ status: 'anonymous' });
    if (token) await customerApi<void>('/api/auth/sign-out', { method: 'POST' }, token).catch(() => undefined);
  }

  return <Context.Provider value={{ state, signIn, signInWithGoogle, signOut, expire, reload }}>{children}</Context.Provider>;
}

export function useCustomerAuth() {
  const value = useContext(Context);
  if (!value) throw new Error('CustomerAuthProvider is required');
  return value;
}

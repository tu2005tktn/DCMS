/**
 * Web HTTP client + session storage.
 *
 * S26+ — lưu accessToken vào sessionStorage để giữ session qua F5. Khi đóng tab,
 * sessionStorage tự xoá → bắt buộc đăng nhập lại (khớp đặc tả S01 mà RUN-ACCOUNTS.vi.md
 * đã ghi: "đóng tab cần đăng nhập lại").
 *
 * `request(path, options)` — anonymous (cho /api/auth/sign-in, /api/auth/policy).
 * `authedRequest(path, token, options)` — gắn Authorization: Bearer.
 *
 * ApiError giữ status + code để các tầng trên rẽ nhánh theo mã (MSG41…); `message` luôn là
 * nội dung tiếng Việt đã làm sạch (không kèm mã, không tiếng Anh) — xem services/errors.ts.
 * KHÔNG log body request/response vì có thể chứa token.
 */


import { cleanMessage, connectionMessage, readErrorBody, statusMessage } from './errors';

export type Blocker = { kind: string; message: string; count: number; navigationUrl: string };
export type SystemMessage = { code: string; message: string; field?: string; currentVersion?: number; blockers?: Blocker[] };

export class ApiError extends Error {
  constructor(public status: number, public code: string, message: string, public field?: string,
    public currentVersion?: number, public blockers?: Blocker[]) { super(cleanMessage(message, statusMessage(status))); }
}

/** Dựng ApiError từ response lỗi bất kỳ (SystemMessage, ProblemDetails, rỗng, HTML). */
export async function apiErrorFrom(response: Response, fallback = statusMessage(response.status)): Promise<ApiError> {
  const body = await readErrorBody(response);
  const blockers = Array.isArray(body.blockers) ? body.blockers as Blocker[] : undefined;
  return new ApiError(response.status, typeof body.code === 'string' ? body.code : 'MSG49',
    cleanMessage(body.message, fallback), typeof body.field === 'string' ? body.field : undefined,
    typeof body.currentVersion === 'number' ? body.currentVersion : undefined, blockers);
}

export const networkError = () => new ApiError(0, 'MSG49', connectionMessage);

const base = (import.meta.env.VITE_API_BASE_URL ?? 'http://localhost:5080').replace(/\/$/, '');

// S26+ — sessionStorage hydrate. Tách key để không va chạm với các mục khác trong tương lai.
const SESSION_KEY = 'dcms.web.access-token';
const REFRESH_KEY = 'dcms.web.refresh-token';

/** Đọc accessToken từ sessionStorage. Trả null nếu không có hoặc storage lỗi. */
export function readAccessToken(): string | null {
  try {
    return globalThis.sessionStorage?.getItem(SESSION_KEY) ?? null;
  } catch {
    return null;
  }
}

/** Lưu accessToken vào sessionStorage. */
function writeAccessToken(token: string | null): void {
  try {
    if (token) globalThis.sessionStorage?.setItem(SESSION_KEY, token);
    else globalThis.sessionStorage?.removeItem(SESSION_KEY);
  } catch {
    // sessionStorage có thể bị tắt (private mode / quota) — bỏ qua, app vẫn chạy trong session hiện tại.
  }
}

let accessToken: string | null = readAccessToken();
function readRefreshToken(): string | null {
  try { return globalThis.sessionStorage?.getItem(REFRESH_KEY) ?? null; } catch { return null; }
}
let refreshToken = readRefreshToken();
let sessionGeneration = 0;
let refreshing: { generation: number; promise: Promise<void> } | undefined;
let sessionLost: ((error: ApiError) => void) | undefined;

/** Cập nhật accessToken (lưu cả vào memory + sessionStorage). AuthContext gọi khi sign-in. */
export const setAccessToken = (token: string | null) => {
  sessionGeneration++;
  accessToken = token;
  writeAccessToken(token);
  if (!token) {
    refreshToken = null;
    try { globalThis.sessionStorage?.removeItem(REFRESH_KEY); } catch { /* Memory state still works. */ }
  }
};

export function setSessionTokens(session: { accessToken: string; refreshToken?: string }, renewal = false) {
  if (renewal) { accessToken = session.accessToken; writeAccessToken(accessToken); }
  else setAccessToken(session.accessToken);
  refreshToken = session.refreshToken ?? null;
  try {
    if (refreshToken) globalThis.sessionStorage?.setItem(REFRESH_KEY, refreshToken);
    else globalThis.sessionStorage?.removeItem(REFRESH_KEY);
  } catch { /* Memory state still works. */ }
}

/** True when the JWT expires within `marginMs` (unreadable tokens count as not expiring; the server decides). */
export function expiresSoon(token: string, marginMs = 60_000) {
  try {
    const payload = JSON.parse(atob(token.split('.')[1].replace(/-/g, '+').replace(/_/g, '/'))) as { exp?: number };
    return typeof payload.exp === 'number' && payload.exp * 1000 <= Date.now() + marginMs;
  } catch { return false; }
}

async function renewSession() {
  if (refreshing?.generation === sessionGeneration) { await refreshing.promise; return; }
  if (!accessToken || !refreshToken || !expiresSoon(accessToken)) return;
  const generation = sessionGeneration;
  const token = refreshToken;
  const renewal = (async () => {
    // Refresh is anonymous and must not recursively enter the authenticated client.
    const result = await api<{ accessToken: string; refreshToken: string }>('/api/auth/refresh', {
      method: 'POST', body: JSON.stringify({ refreshToken: token }),
    }, false).catch(error => {
      if (generation === sessionGeneration && error instanceof ApiError && error.status === 401) {
        setAccessToken(null); sessionLost?.(error);
      }
      throw error;
    });
    if (generation === sessionGeneration) setSessionTokens(result, true);
  })();
  refreshing = { generation, promise: renewal };
  try { await renewal; } finally { if (refreshing?.promise === renewal) refreshing = undefined; }
}

export const onSessionLost = (handler: typeof sessionLost) => { sessionLost = handler; };

/** For requests not sent through api() (the XHR upload): renews the session first, like api() does. */
export async function freshAccessToken(): Promise<string | null> {
  await renewSession();
  return accessToken;
}

/** A 401 on a request sent with `requestToken` ends the staff session, unless the user already signed in again. */
export function reportUnauthorized(error: ApiError, requestToken: string | null) {
  if (error.status !== 401 || requestToken !== accessToken) return;
  setAccessToken(null);
  sessionLost?.(error);
}

export async function api<T>(path: string, init: RequestInit = {}, authenticated = true): Promise<T> {
  const generation = sessionGeneration;
  if (authenticated) {
    await renewSession();
    // A sign-out/account switch while renewal was pending must cancel the old action.
    if (generation !== sessionGeneration) throw new ApiError(401, 'MSG06', 'Phiên đăng nhập đã thay đổi. Vui lòng thử lại thao tác.');
  }
  const requestToken = accessToken;
  const headers = new Headers(init.headers);
  if (init.body && !(init.body instanceof FormData)) headers.set('Content-Type', 'application/json');
  if (authenticated && accessToken) headers.set('Authorization', `Bearer ${accessToken}`);
  let response: Response;
  try { response = await fetch(base + path, { ...init, headers, cache: 'no-store' }); }
  catch { throw networkError(); }
  if (!response.ok) {
    const error = await apiErrorFrom(response);
    // S26+ — token invalid/expired → xoá khỏi storage, gọi sessionLost callback.
    if (authenticated) reportUnauthorized(error, requestToken);
    throw error;
  }
  return response.status === 204 ? undefined as T : await response.json() as T;
}

/** Authenticated binary download shown through a temporary blob: URL (never a token in the URL). */
export async function apiBlob(path: string): Promise<Blob> {
  await renewSession();
  const requestToken = accessToken;
  const headers = new Headers();
  if (requestToken) headers.set('Authorization', `Bearer ${requestToken}`);
  let response: Response;
  try { response = await fetch(base + path, { headers, cache: 'no-store' }); }
  catch { throw networkError(); }
  if (!response.ok) {
    const error = await apiErrorFrom(response, response.status === 404 ? 'Không tìm thấy tệp hoặc tệp đã bị xóa.' : undefined);
    reportUnauthorized(error, requestToken);
    throw error;
  }
  return await response.blob();
}

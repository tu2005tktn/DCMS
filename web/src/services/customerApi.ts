import { ApiError, apiErrorFrom, networkError } from './api';

const base = (import.meta.env.VITE_API_BASE_URL ?? 'http://localhost:5080').replace(/\/$/, '');

// Customer requests carry their own token. Never use the staff client's module-level token.
export async function customerApi<T>(path: string, init: RequestInit = {}, token?: string): Promise<T> {
  if (import.meta.env.DEV && globalThis.location?.pathname.startsWith('/__preview/clinical'))
    throw new ApiError(404, 'MSG42', 'Chế độ xem thử không kết nối API khách hàng.');
  const headers = new Headers(init.headers);
  headers.set('Accept', 'application/json');
  if (init.body) headers.set('Content-Type', 'application/json');
  if (token) headers.set('Authorization', `Bearer ${token}`);

  let response: Response;
  try { response = await fetch(base + path, { ...init, headers, cache: 'no-store' }); }
  catch { throw networkError(); }

  if (!response.ok) throw await apiErrorFrom(response);
  return response.status === 204 ? undefined as T : await response.json() as T;
}

/** Customer file download (shown or saved through a temporary blob: URL; never a token in the URL). */
export async function customerBlob(path: string, token?: string, signal?: AbortSignal): Promise<Blob> {
  const headers = new Headers();
  if (token) headers.set('Authorization', `Bearer ${token}`);
  let response: Response;
  try { response = await fetch(base + path, { headers, cache: 'no-store', signal }); }
  catch (failure) { if (signal?.aborted) throw failure; throw networkError(); }
  if (!response.ok) throw await apiErrorFrom(response);
  return await response.blob();
}

import type { ApiEnvelope, ApiError, ListParams, TokenResponse } from '../types/api';
import { tokenStore } from './tokenStore';

export class HttpError extends Error {
  constructor(public status: number, public error: ApiError, public traceId?: string | null) { super(error.message); }
  get fieldErrors(): Record<string, string> {
    const out: Record<string, string> = {};
    for (const [k, v] of Object.entries(this.error.details ?? {})) out[k.charAt(0).toLowerCase() + k.slice(1)] = v[0];
    return out;
  }
}

const BASE = import.meta.env.VITE_API_BASE ?? '';
/** ok: rotated · invalid: server rejected the token (session over) · error: transient (network/429/5xx) – keep the token. */
export type RefreshResult = 'ok' | 'invalid' | 'error';
let refreshing: Promise<RefreshResult> | null = null;
let onSessionExpired: () => void = () => {};
export const setSessionExpiredHandler = (fn: () => void) => { onSessionExpired = fn; };
let onPasswordChangeRequired: () => void = () => {};
/** The server refuses every call except /auth/me|change-password|logout while the account must change its password. */
export const setPasswordChangeRequiredHandler = (fn: () => void) => { onPasswordChangeRequired = fn; };

/** Single-flight refresh: concurrent 401s wait for one rotation (the server revokes a reused refresh token family). */
async function refreshTokens(): Promise<RefreshResult> {
  const rt = tokenStore.refreshToken;
  if (!rt) return 'invalid';
  refreshing ??= (async () => {
    try {
      const res = await fetch(`${BASE}/api/auth/refresh`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ refreshToken: rt }) });
      if (res.status === 429 || res.status >= 500) return 'error';
      if (!res.ok) return 'invalid';
      const env = (await res.json()) as ApiEnvelope<TokenResponse>;
      if (!env.success || !env.data) return 'invalid';
      tokenStore.set(env.data);
      return 'ok';
    } catch { return 'error'; } finally { setTimeout(() => { refreshing = null; }, 0); }
  })();
  return refreshing;
}

export function toQuery(params?: ListParams): string {
  if (!params) return '';
  const qs = new URLSearchParams();
  for (const [k, v] of Object.entries(params)) if (v !== undefined && v !== null && v !== '') qs.set(k, String(v));
  const s = qs.toString();
  return s ? `?${s}` : '';
}

async function raw(path: string, init: RequestInit = {}, retry = true): Promise<Response> {
  const headers = new Headers(init.headers);
  if (tokenStore.accessToken) headers.set('Authorization', `Bearer ${tokenStore.accessToken}`);
  if (tokenStore.companyId) headers.set('X-Company-Id', String(tokenStore.companyId));
  if (init.body && !(init.body instanceof FormData) && !headers.has('Content-Type')) headers.set('Content-Type', 'application/json');
  const res = await fetch(`${BASE}${path}`, { ...init, headers });
  if (res.status === 401 && retry && tokenStore.refreshToken) {
    const r = await refreshTokens();
    if (r === 'ok') return raw(path, init, false);
    if (r === 'invalid') { tokenStore.clear(); onSessionExpired(); }
  }
  return res;
}

async function parse<T>(res: Response): Promise<T> {
  let env: ApiEnvelope<T> | null = null;
  try { env = (await res.json()) as ApiEnvelope<T>; } catch { /* non-JSON */ }
  if (!res.ok || !env || !env.success) {
    const err: ApiError = env?.error ?? { code: `HTTP_${res.status}`, message: res.status === 429 ? 'Quá nhiều yêu cầu, vui lòng thử lại sau.' : 'Không kết nối được máy chủ.' };
    if (res.status === 403 && err.code === 'PASSWORD_CHANGE_REQUIRED') onPasswordChangeRequired();
    throw new HttpError(res.status, err, env?.traceId);
  }
  return env.data as T;
}

export const http = {
  get: async <T>(path: string, params?: ListParams) => parse<T>(await raw(path + toQuery(params))),
  post: async <T>(path: string, body?: unknown) => parse<T>(await raw(path, { method: 'POST', body: body === undefined ? undefined : body instanceof FormData ? body : JSON.stringify(body) })),
  put: async <T>(path: string, body: unknown) => parse<T>(await raw(path, { method: 'PUT', body: JSON.stringify(body) })),
  del: async <T>(path: string) => parse<T>(await raw(path, { method: 'DELETE' })),
  /** Downloads a binary (Excel export / document) using the authenticated session and triggers a browser save. */
  download: async (path: string, params?: ListParams, fallbackName = 'download') => {
    const res = await raw(path + toQuery(params));
    if (!res.ok) await parse(res);
    const blob = await res.blob();
    const cd = res.headers.get('Content-Disposition') ?? '';
    const m = /filename\*=UTF-8''([^;]+)|filename="?([^";]+)"?/i.exec(cd);
    const name = m ? decodeURIComponent(m[1] ?? m[2]) : fallbackName;
    const url = URL.createObjectURL(blob);
    const a = Object.assign(document.createElement('a'), { href: url, download: name });
    document.body.appendChild(a); a.click(); a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
  },
  /** Fetches a binary with the authenticated session (e.g. a site photo shown in an <img> through an object URL). */
  blob: async (path: string) => {
    const res = await raw(path);
    if (!res.ok) await parse(res);
    return res.blob();
  },
  refreshTokens,
};

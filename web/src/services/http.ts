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
let onMfaEnrollmentRequired: () => void = () => {};
/** The tenant requires a second factor this account has not set up yet: only the Security Center is reachable. */
export const setMfaEnrollmentRequiredHandler = (fn: () => void) => { onMfaEnrollmentRequired = fn; };

/** `secondFactor`: the export policy needs a recent second factor (authenticator code) – a password alone is not enough. */
export interface StepUpRequest { secondFactor?: boolean; reason?: string }
let onStepUpRequired: ((req?: StepUpRequest) => Promise<boolean>) | null = null;
/** Opens the app-wide "confirm your identity" dialog; resolves true once the server accepted a step-up, false when cancelled. */
export const setStepUpHandler = (fn: ((req?: StepUpRequest) => Promise<boolean>) | null) => { onStepUpRequired = fn; };

/**
 * Runs an action the tenant policy may guard with a recent re-authentication (e.g. bulk exports when "export requires step-up"
 * is on). The server decides; on STEP_UP_REQUIRED the dialog is shown and, once confirmed, the action is retried exactly once.
 */
export async function withStepUp<T>(fn: () => Promise<T>): Promise<T> {
  try { return await fn(); } catch (e) {
    if (!(e instanceof HttpError) || e.error.code !== 'STEP_UP_REQUIRED' || !onStepUpRequired) throw e;
    if (!(await onStepUpRequired())) throw new HttpError(403, { code: 'STEP_UP_CANCELLED', message: 'Đã hủy xác nhận danh tính.' });
    return fn();
  }
}

// ── Export Security Pipeline (V091): generic handling of the EXPORT_* refusals for every file download ──────────────
/** Scope of an export, when the caller knows it: lets the client ask the server's preflight for a warning (e.g. CSV of a confidential document). */
export interface ExportScope { module: string; documentType: string; format: string; purpose?: string }
export type ExportNotice =
  | { kind: 'approval'; message: string; requestNo?: string; status?: string }
  | { kind: 'warning'; message: string };
let onExportNotice: ((n: ExportNotice) => Promise<boolean>) | null = null;
/** Shows the app-wide export notice (approval requested → info, resolves true; warning → confirm, resolves the user's answer). */
export const setExportNoticeHandler = (fn: ((n: ExportNotice) => Promise<boolean>) | null) => { onExportNotice = fn; };

/**
 * Runs a guarded export: EXPORT_MFA_REQUIRED opens the step-up dialog in authenticator-code mode and retries once;
 * EXPORT_APPROVAL_REQUIRED shows the "approval requested" notice (the request was created by the server through the workflow
 * engine) and resolves to null. EXPORT_DENIED / EXPORT_TOO_MANY_ROWS / EXPORT_TOO_LARGE are rethrown with the server's message.
 */
export async function withExportGuards<T>(fn: () => Promise<T>): Promise<T | null> {
  const attempt = async (retried: boolean): Promise<T | null> => {
    try { return await withStepUp(fn); } catch (e) {
      if (!(e instanceof HttpError)) throw e;
      if (e.error.code === 'EXPORT_MFA_REQUIRED' && !retried && onStepUpRequired) {
        if (!(await onStepUpRequired({ secondFactor: true, reason: e.message })))
          throw new HttpError(422, { code: 'STEP_UP_CANCELLED', message: 'Đã hủy xác thực hai lớp – chưa xuất tài liệu.' });
        return attempt(true);
      }
      if (e.error.code === 'EXPORT_APPROVAL_REQUIRED' && onExportNotice) {
        const d = (e.error.details ?? {}) as unknown as Record<string, unknown>;
        await onExportNotice({ kind: 'approval', message: e.message, requestNo: str(d.requestNo), status: str(d.status) });
        return null;
      }
      throw e;
    }
  };
  return attempt(false);
}
const str = (v: unknown) => (Array.isArray(v) ? String(v[0] ?? '') : v == null ? undefined : String(v)) || undefined;

/** Asks the server whether this export is allowed and whether it carries a warning; a warning needs the user's confirmation. */
async function confirmExport(scope: ExportScope): Promise<boolean> {
  if (!onExportNotice) return true;
  const q = new URLSearchParams({ module: scope.module, documentType: scope.documentType, format: scope.format, purpose: scope.purpose ?? 'EXPORT' });
  const pre = await parse<{ allowed: boolean; warning?: string | null; denyMessage?: string | null }>(await raw(`/api/security/exports/preflight?${q}`));
  if (!pre.allowed) throw new HttpError(403, { code: 'EXPORT_DENIED', message: pre.denyMessage ?? 'Bạn không được phép xuất tài liệu này.' });
  return pre.warning ? onExportNotice({ kind: 'warning', message: pre.warning }) : true;
}
// ── end Export Security Pipeline ─────────────────────────────────────────────────────────────────────────────────────

/** Marks the web client: the server then keeps the refresh token in its HttpOnly cookie and never returns it in a body. */
export const CLIENT_HEADER = { 'X-Conbase-Client': 'web' } as const;

async function rotate(): Promise<RefreshResult> {
  try {
    const res = await fetch(`${BASE}/api/auth/refresh`, { method: 'POST', credentials: 'same-origin', headers: { 'Content-Type': 'application/json', ...CLIENT_HEADER }, body: '{}' });
    if (res.status === 429 || res.status >= 500) return 'error';
    if (!res.ok) return 'invalid';
    const env = (await res.json()) as ApiEnvelope<TokenResponse>;
    if (!env.success || !env.data) return 'invalid';
    tokenStore.set(env.data);
    return 'ok';
  } catch { return 'error'; }
}

/**
 * Single-flight refresh. In one tab concurrent 401s share one rotation; across tabs (which share the cookie) the Web Locks API
 * serialises rotations, because the server treats a second use of an already-rotated token as theft and revokes the session.
 */
async function refreshTokens(): Promise<RefreshResult> {
  if (!tokenStore.hasSession) return 'invalid';
  refreshing ??= (async () => {
    try {
      const locks = typeof navigator !== 'undefined' ? navigator.locks : undefined;
      return locks ? await locks.request('conbase-refresh', rotate) : await rotate();
    } finally { setTimeout(() => { refreshing = null; }, 0); }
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
  headers.set('X-Conbase-Client', 'web');
  if (tokenStore.accessToken) headers.set('Authorization', `Bearer ${tokenStore.accessToken}`);
  if (tokenStore.companyId) headers.set('X-Company-Id', String(tokenStore.companyId));
  if (init.body && !(init.body instanceof FormData) && !headers.has('Content-Type')) headers.set('Content-Type', 'application/json');
  const res = await fetch(`${BASE}${path}`, { credentials: 'same-origin', ...init, headers });
  // only an expired access token is worth a refresh – a 401 from an anonymous sign-in step is a real answer
  if (res.status === 401 && retry && headers.has('Authorization') && tokenStore.hasSession) {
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
    if (res.status === 403 && err.code === 'MFA_ENROLLMENT_REQUIRED') onMfaEnrollmentRequired();
    throw new HttpError(res.status, err, env?.traceId);
  }
  return env.data as T;
}

export const http = {
  get: async <T>(path: string, params?: ListParams) => parse<T>(await raw(path + toQuery(params))),
  post: async <T>(path: string, body?: unknown) => parse<T>(await raw(path, { method: 'POST', body: body === undefined ? undefined : body instanceof FormData ? body : JSON.stringify(body) })),
  /** POST that creates a document, with an Idempotency-Key (M-18): sent again with the same key, the server returns the first document. */
  postIdempotent: async <T>(path: string, body: unknown, key?: string | null) =>
    parse<T>(await raw(path, { method: 'POST', body: JSON.stringify(body), headers: key ? { 'Idempotency-Key': key } : undefined })),
  put: async <T>(path: string, body: unknown) => parse<T>(await raw(path, { method: 'PUT', body: JSON.stringify(body) })),
  del: async <T>(path: string) => parse<T>(await raw(path, { method: 'DELETE' })),
  /** Downloads a binary (Excel export / document) using the authenticated session and triggers a browser save. */
  download: async (path: string, params?: ListParams, fallbackName = 'download', scope?: ExportScope) => {
    if (scope && !(await confirmExport(scope))) return;
    const res = await withExportGuards(async () => {
      const r = await raw(path + toQuery(params));
      if (!r.ok) await parse(r);
      return r;
    });
    if (!res) return; // waiting for approval – the notice already told the user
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

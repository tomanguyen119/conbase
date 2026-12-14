import { http } from './http';
import type {
  AlertView, DeviceView, EnrollResult, LoginHistoryItem, LoginResponse, MfaMethod, PasskeyAssertion, PasskeyAttestation, PasskeyView,
  QrPollResponse, QrScanResponse, QrStartResponse, RecoveryCodesResponse, SecurityEventView, SecurityOverview, SessionView, TenantSecurityPolicy,
  TotpSetupResponse, UserMfaStatus, WebAuthnOptionsResponse, MonitorSummary, TenantEvent, TenantAlert, IncidentRow, IncidentDetail, IncidentStatus,
  Responder, Severity,
} from '../types/security';
import type { PagedResult } from '../types/api';

/** Anonymous sign-in steps (second factor, passkey, QR, password reset). */
export const signInApi = {
  verifyMfa: (b: { mfaToken: string; method: MfaMethod; code?: string; rememberDevice?: boolean; passkey?: PasskeyAssertion }) =>
    http.post<LoginResponse>('/api/auth/mfa/verify', b),
  sendMfaEmail: (mfaToken: string) => http.post<boolean>('/api/auth/mfa/email', { mfaToken }),
  mfaPasskeyOptions: (mfaToken: string) => http.post<WebAuthnOptionsResponse>('/api/auth/mfa/passkey-options', { mfaToken }),
  passkeyOptions: (tenantCode?: string) => http.post<WebAuthnOptionsResponse>('/api/auth/passkey/options', { tenantCode: tenantCode || null }),
  passkeyLogin: (tenantCode: string | undefined, assertion: PasskeyAssertion) =>
    http.post<LoginResponse>('/api/auth/passkey/login', { tenantCode: tenantCode || null, assertion }),
  qrStart: (tenantCode?: string) => http.post<QrStartResponse>('/api/auth/qr/start', { tenantCode: tenantCode || null }),
  qrPoll: (pollSecret: string) => http.post<QrPollResponse>('/api/auth/qr/poll', { pollSecret }),
  qrCancel: (pollSecret: string) => http.post<string>('/api/auth/qr/cancel', { pollSecret }),
  forgotPassword: (tenantCode: string, userNameOrEmail: string) => http.post<boolean>('/api/auth/password/forgot', { tenantCode, userNameOrEmail }),
  resetPassword: (token: string, newPassword: string) => http.post<boolean>('/api/auth/password/reset', { token, newPassword }),
};

/** The signed-in user's own security settings (Cài đặt → Bảo mật) and the phone side of QR sign-in. */
export const securityApi = {
  stepUp: (b: { password?: string; code?: string }) => http.post<{ until: string }>('/api/security/step-up', b),
  overview: () => http.get<SecurityOverview>('/api/security/me/overview'),
  sessions: () => http.get<SessionView[]>('/api/security/me/sessions'),
  revokeSession: (id: string) => http.del<boolean>(`/api/security/me/sessions/${id}`),
  revokeOtherSessions: () => http.post<number>('/api/security/me/sessions/revoke-others'),
  devices: () => http.get<DeviceView[]>('/api/security/me/devices'),
  removeDevice: (id: number) => http.del<boolean>(`/api/security/me/devices/${id}`),
  untrustDevice: (id: number) => http.post<boolean>(`/api/security/me/devices/${id}/untrust`),
  loginHistory: () => http.get<LoginHistoryItem[]>('/api/security/me/login-history'),
  events: () => http.get<SecurityEventView[]>('/api/security/me/events'),
  alerts: () => http.get<AlertView[]>('/api/security/me/alerts'),
  totpSetup: () => http.post<TotpSetupResponse>('/api/security/me/totp/setup'),
  totpConfirm: (code: string) => http.post<EnrollResult>('/api/security/me/totp/confirm', { code }),
  totpDisable: () => http.del<boolean>('/api/security/me/totp'),
  emailOtpStart: () => http.post<{ requestId: string }>('/api/security/me/email-otp/start'),
  emailOtpConfirm: (requestId: string, code: string) => http.post<EnrollResult>('/api/security/me/email-otp/confirm', { requestId, code }),
  emailOtpDisable: () => http.del<boolean>('/api/security/me/email-otp'),
  regenerateRecoveryCodes: () => http.post<RecoveryCodesResponse>('/api/security/me/recovery-codes'),
  passkeys: () => http.get<PasskeyView[]>('/api/security/me/passkeys'),
  passkeyRegisterOptions: () => http.post<WebAuthnOptionsResponse>('/api/security/me/passkeys/options'),
  passkeyRegister: (a: PasskeyAttestation) => http.post<EnrollResult>('/api/security/me/passkeys', a),
  passkeyDelete: (id: number) => http.del<boolean>(`/api/security/me/passkeys/${id}`),
  qrScan: (code: string) => http.post<QrScanResponse>('/api/security/qr/scan', { code }),
  qrApprove: (code: string, matchNumber: number) => http.post<boolean>('/api/security/qr/approve', { code, matchNumber }),
  qrReject: (code: string) => http.post<boolean>('/api/security/qr/reject', { code }),
};

/** Tenant administration: Quản trị doanh nghiệp → Chính sách bảo mật. */
export const securityAdminApi = {
  policy: () => http.get<TenantSecurityPolicy>('/api/security/policy'),
  savePolicy: (p: TenantSecurityPolicy) => http.put<TenantSecurityPolicy>('/api/security/policy', p),
  users: (search?: string) => http.get<UserMfaStatus[]>('/api/security/users', search ? { search } : undefined),
  resetMfa: (userId: number) => http.post<boolean>(`/api/security/users/${userId}/reset-mfa`),
  revokeSessions: (userId: number) => http.post<number>(`/api/security/users/${userId}/revoke-sessions`),
};

/** Quản trị doanh nghiệp → Giám sát bảo mật. Reading: sec.monitor.view; every change: sec.incident.manage (checked by the API). */
type Q = Record<string, string | number | boolean | undefined | null>;
const clean = (q: Q) => Object.fromEntries(Object.entries(q).filter(([, v]) => v !== undefined && v !== null && v !== '')) as Record<string, string | number | boolean>;
export const securityMonitorApi = {
  summary: (days: number) => http.get<MonitorSummary>('/api/security/monitor/summary', { days }),
  events: (q: Q) => http.get<PagedResult<TenantEvent>>('/api/security/monitor/events', clean(q)),
  alerts: (q: Q) => http.get<PagedResult<TenantAlert>>('/api/security/monitor/alerts', clean(q)),
  acknowledge: (id: number, note?: string) => http.post<boolean>(`/api/security/monitor/alerts/${id}/acknowledge`, { note: note || null }),
  resolve: (id: number, note: string) => http.post<boolean>(`/api/security/monitor/alerts/${id}/resolve`, { note }),
  responders: () => http.get<Responder[]>('/api/security/monitor/responders'),
  incidents: (q: Q) => http.get<PagedResult<IncidentRow>>('/api/security/monitor/incidents', clean(q)),
  incident: (id: number) => http.get<IncidentDetail>(`/api/security/monitor/incidents/${id}`),
  createIncident: (b: { title: string; severity: Severity; category: string; summary?: string; ownerId?: number | null; alertIds?: number[] }) =>
    http.post<IncidentDetail>('/api/security/monitor/incidents', b),
  updateIncident: (id: number, b: { title: string; severity: Severity; category: string; summary?: string | null; ownerId?: number | null }) =>
    http.put<IncidentDetail>(`/api/security/monitor/incidents/${id}`, b),
  transition: (id: number, b: { status: IncidentStatus; note?: string; resolution?: string; rootCause?: string; lessonsLearned?: string }) =>
    http.post<IncidentDetail>(`/api/security/monitor/incidents/${id}/status`, b),
  addNote: (id: number, note: string) => http.post<IncidentDetail>(`/api/security/monitor/incidents/${id}/notes`, { note }),
  linkAlerts: (id: number, alertIds: number[]) => http.post<IncidentDetail>(`/api/security/monitor/incidents/${id}/alerts`, { alertIds }),
  contain: (id: number, b: { action: 'REVOKE_SESSIONS' | 'RESET_MFA' | 'LOCK_ACCOUNT'; userId: number; reason: string }) =>
    http.post<IncidentDetail>(`/api/security/monitor/incidents/${id}/contain`, b),
};

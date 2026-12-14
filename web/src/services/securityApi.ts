import { http } from './http';
import type {
  AlertView, DeviceView, EnrollResult, LoginHistoryItem, LoginResponse, MfaMethod, PasskeyAssertion, PasskeyAttestation, PasskeyView,
  QrPollResponse, QrScanResponse, QrStartResponse, RecoveryCodesResponse, SecurityEventView, SecurityOverview, SessionView, TenantSecurityPolicy,
  TotpSetupResponse, UserMfaStatus, WebAuthnOptionsResponse,
} from '../types/security';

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

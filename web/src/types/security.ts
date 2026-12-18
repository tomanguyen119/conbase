// Mirrors Conbase.Application.Identity records (camelCase JSON).
export type MfaMethod = 'TOTP' | 'EMAIL' | 'RECOVERY' | 'PASSKEY';

/** A sign-in answer: either a session (accessToken) or the next step (mfaRequired). The refresh token never reaches the web app. */
/** GET /api/auth/site: the enterprise the current link (host name) belongs to (V083). */
export interface SiteInfo { resolved: boolean; tenantName: string | null }

export interface LoginResponse {
  accessToken: string | null; accessTokenExpiresAt: string | null; refreshToken: string | null; refreshTokenExpiresAt: string | null;
  mfaRequired: boolean; mfaToken: string | null; mfaMethods: MfaMethod[] | null; mfaEnrollRequired: boolean; emailHint: string | null;
}
export interface WebAuthnOptionsResponse { requestId: string; publicKey: Record<string, unknown> }
export interface PasskeyAssertion { requestId: string; credentialId: string; clientDataJson: string; authenticatorData: string; signature: string; userHandle: string | null }
export interface PasskeyAttestation { requestId: string; name: string; clientDataJson: string; attestationObject: string; transports: string[] | null }

export interface QrStartResponse { code: string; pollSecret: string; matchNumber: number; expiresAt: string; expiresInSeconds: number }
export type QrStatus = 'PENDING' | 'SCANNED' | 'APPROVED' | 'REJECTED' | 'EXPIRED' | 'CONSUMED' | 'CANCELLED';
export interface QrPollResponse { status: QrStatus; login: LoginResponse | null }
export interface QrScanResponse { requestIp: string | null; device: string | null; requestedAt: string; expiresAt: string; numberChoices: number[] }

export interface SecurityOverview {
  totpEnabled: boolean; emailOtpEnabled: boolean; emailOtpAllowed: boolean; passkeyCount: number; recoveryCodesRemaining: number;
  mfaRequiredByPolicy: boolean; mfaEnrollRequired: boolean; activeSessions: number; devices: number; openAlerts: number;
  qrLoginEnabled: boolean; passkeyEnabled: boolean; email: string | null; stepUpUntil: string | null;
}
export interface SessionView {
  sessionId: string; deviceName: string | null; ipAddress: string | null; userAgent: string | null; authMethod: string; mfaMethod: string | null;
  createdAt: string; lastSeenAt: string; expiresAt: string; isCurrent: boolean;
}
export interface DeviceView {
  id: number; deviceName: string | null; os: string | null; browser: string | null; lastIp: string | null; firstSeenAt: string; lastSeenAt: string;
  trustedUntil: string | null; activeSessions: number; isCurrent: boolean;
}
export interface LoginHistoryItem { createdAt: string; isSuccess: boolean; failureReason: string | null; ipAddress: string | null; userAgent: string | null }
export interface SecurityEventView { createdAt: string; eventType: string; result: string; riskLevel: string; ipAddress: string | null; detail: string | null }
export interface AlertView { id: number; alertType: string; severity: string; title: string; detail: string | null; status: string; createdAt: string; userName: string | null }
export interface PasskeyView { id: number; name: string; createdAt: string; lastUsedAt: string | null; userVerified: boolean }
export interface TotpSetupResponse { secret: string; otpAuthUri: string; expiresAt: string }
export interface EnrollResult { enabled: boolean; recoveryCodes: string[] | null }
export interface RecoveryCodesResponse { codes: string[] }

export interface TenantSecurityPolicy {
  tenantId: number; mfaMode: 'OPTIONAL' | 'REQUIRED'; mfaForAdmins: boolean; mfaForFinance: boolean; mfaForSensitive: boolean;
  mfaOnNewDevice: boolean; trustedDeviceDays: number; sessionMaxHours: number; idleTimeoutMinutes: number; maxSessionsPerUser: number;
  qrLoginEnabled: boolean; passkeyEnabled: boolean; emailOtpEnabled: boolean; passwordMinLength: number; alertOnNewDevice: boolean;
  ipAllowlist: string | null; exportRequiresStepUp: boolean; updatedAt: string | null;
}
export interface UserMfaStatus {
  userId: number; userName: string; fullName: string; isTenantAdmin: boolean; totpEnabled: boolean; emailOtpEnabled: boolean;
  passkeyCount: number; lastLoginAt: string | null; activeSessions: number;
}

// ---------------------------------------------------------------- tenant monitoring & incident response (sec.monitor.view / sec.incident.manage)
export type Severity = 'LOW' | 'MEDIUM' | 'HIGH' | 'CRITICAL';
export type IncidentStatus = 'OPEN' | 'CONTAINED' | 'RESOLVED' | 'CLOSED';
export type AlertStatus = 'OPEN' | 'ACKNOWLEDGED' | 'RESOLVED';

export interface MonitorSummary {
  days: number; from: string;
  totals: { signInSuccess: number; signInFailed: number; blocked: number; highRiskEvents: number; distinctFailingIps: number; exports: number };
  daily: { day: string; success: number; failed: number }[];
  topIps: { ipAddress: string; failures: number; accounts: number; successes: number; lastAt: string }[];
  topAccounts: { userId: number | null; userName: string; failures: number; distinctIps: number; lastAt: string }[];
  openAlerts: { severity: Severity; count: number }[];
  openIncidents: number;
  posture: { activeUsers: number; usersWithMfa: number; adminsWithoutMfa: number; lockedOut: number; activeSessions: number; singleFactorSessions: number };
  eventTypes: { eventType: string; count: number }[];
}
export interface TenantEvent {
  id: number; createdAt: string; eventType: string; result: 'SUCCESS' | 'FAILURE' | 'BLOCKED'; riskLevel: string; userId: number | null; userName: string | null;
  ipAddress: string | null; userAgent: string | null; resource: string | null; detail: string | null;
}
export interface TenantAlert {
  id: number; alertType: string; severity: Severity; title: string; detail: string | null; status: AlertStatus; createdAt: string; lastSeenAt: string | null;
  occurrences: number; userId: number | null; userName: string | null; acknowledgedByName: string | null; acknowledgedAt: string | null;
  handledByName: string | null; handledAt: string | null; note: string | null; incidentId: number | null; incidentNo: string | null;
}
export interface IncidentRow {
  id: number; incidentNo: string; title: string; severity: Severity; category: string; status: IncidentStatus; summary: string | null; ownerId: number | null;
  ownerName: string | null; detectedAt: string; containedAt: string | null; resolvedAt: string | null; closedAt: string | null; resolution: string | null;
  rootCause: string | null; lessonsLearned: string | null; createdBy: number; createdByName: string; createdAt: string; updatedAt: string; alertCount: number;
}
export interface IncidentLogItem {
  id: number; action: string; fromStatus: string | null; toStatus: string | null; targetUserId: number | null; targetUserName: string | null;
  note: string | null; byUserName: string; createdAt: string;
}
export interface IncidentDetail { incident: IncidentRow; alerts: TenantAlert[]; timeline: IncidentLogItem[]; allowedTransitions: IncidentStatus[] }
export interface Responder { id: number; userName: string; fullName: string }

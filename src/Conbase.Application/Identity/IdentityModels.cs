namespace Conbase.Application.Identity;

/// <summary>Security:Identity. AppUrl is the public web address used in password-reset links (never taken from the request's Host header).</summary>
public sealed class IdentityOptions
{
    public string? AppUrl { get; set; }
    public string TotpIssuer { get; set; } = "CONBASE";
    public int QrLifetimeSeconds { get; set; } = 90;
    /// <summary>
    /// How long a node caches a user's role grants (audit AZ-8). Changes made on THIS node apply at once (the tenant's
    /// cache version is bumped); other nodes of a farm see them after at most this many seconds. 5–300, default 30.
    /// </summary>
    public int PermissionCacheSeconds { get; set; } = 30;
    public int QrMaxScans { get; set; } = 5;
    public int QrStartsPerIpPer10Min { get; set; } = 30;
    public int StepUpMinutes { get; set; } = 5;
    public int MfaChallengeMinutes { get; set; } = 5;
    public int MfaMaxAttempts { get; set; } = 5;
    public int EmailOtpMinutes { get; set; } = 10;
    public int EmailOtpMaxSends { get; set; } = 3;
    public int EmailOtpResendSeconds { get; set; } = 60;
    public int PasswordResetMinutes { get; set; } = 30;
    public int PasswordResetPerHour { get; set; } = 3;
}

/// <summary>What the server knows about the caller's client. The device key is a random value from an HttpOnly cookie; IP and User-Agent are
/// recorded for the user's information only and are never treated as proof of identity.</summary>
public sealed record ClientInfo(string? Ip, string? UserAgent, string? DeviceKey);

public static class MfaMethods
{
    public const string Totp = "TOTP", Email = "EMAIL", Recovery = "RECOVERY", Passkey = "PASSKEY", Qr = "QR", TrustedDevice = "TRUSTED_DEVICE";
}

public static class AuthMethods
{
    public const string Password = "PASSWORD", Qr = "QR", Passkey = "PASSKEY";
}

public static class ChallengePurpose
{
    public const string MfaLogin = "MFA_LOGIN", WebAuthnReg = "WEBAUTHN_REG", WebAuthnAuth = "WEBAUTHN_AUTH", PasswordReset = "PASSWORD_RESET", EmailVerify = "EMAIL_VERIFY";
}

// ---------------------------------------------------------------- API shapes

/// <summary>Login answer: either tokens, or a second-factor challenge (MfaRequired + MfaToken), never both.</summary>
public sealed record LoginResponse(
    string? AccessToken, DateTime? AccessTokenExpiresAt, string? RefreshToken, DateTime? RefreshTokenExpiresAt,
    bool MfaRequired = false, string? MfaToken = null, IReadOnlyList<string>? MfaMethods = null, bool MfaEnrollRequired = false,
    string? EmailHint = null);

/// <summary>Service result: the body plus values the HTTP layer turns into HttpOnly cookies.</summary>
public sealed record AuthOutcome(LoginResponse Response, string? DeviceKey);

public sealed record MfaVerifyRequest(string MfaToken, string Method, string? Code, bool RememberDevice, PasskeyAssertion? Passkey);
public sealed record MfaTokenRequest(string MfaToken);
public sealed record PasskeyAssertion(string RequestId, string CredentialId, string ClientDataJson, string AuthenticatorData, string Signature, string? UserHandle);
public sealed record PasskeyAttestation(string RequestId, string? Name, string ClientDataJson, string AttestationObject, IReadOnlyList<string>? Transports);
public sealed record PasskeyLoginOptionsRequest(string? TenantCode);
public sealed record PasskeyLoginRequest(string? TenantCode, PasskeyAssertion Assertion);
public sealed record WebAuthnOptionsResponse(string RequestId, object PublicKey);

public sealed record StepUpRequest(string? Password, string? Code);
public sealed record CodeRequest(string Code);
public sealed record TotpSetupResponse(string Secret, string OtpAuthUri, DateTime ExpiresAt);
public sealed record RecoveryCodesResponse(IReadOnlyList<string> Codes);
public sealed record EnrollResult(bool Enabled, IReadOnlyList<string>? RecoveryCodes);

public sealed record QrStartRequest(string? TenantCode);
public sealed record QrStartResponse(string Code, string PollSecret, int MatchNumber, DateTime ExpiresAt, int ExpiresInSeconds);
public sealed record QrPollRequest(string PollSecret);
public sealed record QrPollResponse(string Status, LoginResponse? Login);
public sealed record QrCodeRequest(string Code);
public sealed record QrApproveRequest(string Code, int MatchNumber);
public sealed record QrScanResponse(string? RequestIp, string? Device, DateTime RequestedAt, DateTime ExpiresAt, IReadOnlyList<int> NumberChoices);

public sealed record ForgotPasswordRequest(string? TenantCode, string UserNameOrEmail);
public sealed record ResetPasswordRequest(string Token, string NewPassword);

public sealed record SecurityOverview(
    bool TotpEnabled, bool EmailOtpEnabled, bool EmailOtpAllowed, int PasskeyCount, int RecoveryCodesRemaining, bool MfaRequiredByPolicy,
    bool MfaEnrollRequired, int ActiveSessions, int Devices, int OpenAlerts, bool QrLoginEnabled, bool PasskeyEnabled, string? Email,
    DateTime? StepUpUntil);

public sealed record SessionView(Guid SessionId, string? DeviceName, string? IpAddress, string? UserAgent, string AuthMethod, string? MfaMethod,
    DateTime CreatedAt, DateTime LastSeenAt, DateTime ExpiresAt, bool IsCurrent);

public sealed record DeviceView(long Id, string DeviceName, string? Os, string? Browser, string? LastIp, DateTime FirstSeenAt, DateTime LastSeenAt,
    DateTime? TrustedUntil, int ActiveSessions, bool IsCurrent);

public sealed record LoginHistoryItem(DateTime CreatedAt, bool IsSuccess, string? FailureReason, string? IpAddress, string? UserAgent);
public sealed record SecurityEventView(DateTime CreatedAt, string EventType, string Result, string RiskLevel, string? IpAddress, string? Detail);
public sealed record AlertView(long Id, string AlertType, string Severity, string Title, string? Detail, string Status, DateTime CreatedAt, string? UserName);
public sealed record PasskeyView(long Id, string Name, DateTime CreatedAt, DateTime? LastUsedAt, bool UserVerified);

public sealed record UserMfaStatus(long UserId, string UserName, string FullName, bool IsTenantAdmin, bool TotpEnabled, bool EmailOtpEnabled,
    int PasskeyCount, DateTime? LastLoginAt, int ActiveSessions);

public sealed class TenantSecurityPolicy
{
    public long TenantId { get; set; }
    public string MfaMode { get; set; } = "OPTIONAL";
    public bool MfaForAdmins { get; set; }
    public bool MfaForFinance { get; set; }
    public bool MfaForSensitive { get; set; }
    public bool MfaOnNewDevice { get; set; }
    public int TrustedDeviceDays { get; set; } = 30;
    public int SessionMaxHours { get; set; } = 336;
    public int IdleTimeoutMinutes { get; set; }
    public int MaxSessionsPerUser { get; set; }
    public bool QrLoginEnabled { get; set; } = true;
    public bool PasskeyEnabled { get; set; } = true;
    public bool EmailOtpEnabled { get; set; } = true;
    public int PasswordMinLength { get; set; } = 10;
    public bool AlertOnNewDevice { get; set; } = true;
    public string? IpAllowlist { get; set; }
    public bool ExportRequiresStepUp { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

// ---------------------------------------------------------------- storage rows

public sealed class DeviceRow
{
    public long Id { get; init; }
    public long UserId { get; init; }
    public string DeviceName { get; init; } = "";
    public DateTime? TrustedUntil { get; init; }
    public DateTime? RevokedAt { get; init; }
}

public sealed class SessionRow
{
    public long Id { get; init; }
    public Guid SessionId { get; init; }
    public long TenantId { get; init; }
    public long UserId { get; init; }
    public long? DeviceId { get; init; }
    public string AuthMethod { get; init; } = "";
    public string? MfaMethod { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime LastSeenAt { get; init; }
    public DateTime ExpiresAt { get; init; }
    public DateTime? RevokedAt { get; init; }
    public DateTime? StepUpUntil { get; init; }
    public bool MfaEnrollRequired { get; init; }
}

public sealed class MfaRow
{
    public long UserId { get; init; }
    public string? TotpSecretEnc { get; init; }
    public DateTime? TotpEnabledAt { get; init; }
    public string? TotpPendingEnc { get; init; }
    public DateTime? TotpPendingAt { get; init; }
    public long? TotpLastStep { get; init; }
    public bool EmailOtpEnabled { get; init; }
}

public sealed class ChallengeRow
{
    public long Id { get; init; }
    public long? TenantId { get; init; }
    public long? UserId { get; init; }
    public string Purpose { get; init; } = "";
    public Guid? SessionId { get; init; }
    public string? OtpHash { get; init; }
    public DateTime? OtpExpiresAt { get; init; }
    public int OtpSends { get; init; }
    public int Attempts { get; init; }
    public string? Payload { get; init; }
    public string? IpAddress { get; init; }
    public DateTime ExpiresAt { get; init; }
    public DateTime CreatedAt { get; init; }
}

public sealed class PasskeyRow
{
    public long Id { get; init; }
    public long TenantId { get; init; }
    public long UserId { get; init; }
    public byte[] CredentialId { get; init; } = [];
    public byte[] PublicKey { get; init; } = [];
    public int Algorithm { get; init; }
    public long SignCount { get; init; }
    public Guid? Aaguid { get; init; }
    public string Name { get; init; } = "";
    public string? Transports { get; init; }
    public bool UserVerified { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? LastUsedAt { get; init; }
}

public sealed class QrRow
{
    public long Id { get; init; }
    public int MatchNumber { get; init; }
    public string Status { get; init; } = "";
    public string? TenantCode { get; init; }
    public string? RequestIp { get; init; }
    public string? RequestUserAgent { get; init; }
    public int ScanCount { get; init; }
    public long? ScannedByUserId { get; init; }
    public long? ApprovedByUserId { get; init; }
    public long? ApprovedTenantId { get; init; }
    public Guid? ApproverSessionId { get; init; }
    public DateTime ExpiresAt { get; init; }
    public DateTime CreatedAt { get; init; }
}

public sealed class UserContact
{
    public long Id { get; init; }
    public long TenantId { get; init; }
    public string TenantCode { get; init; } = "";
    public string UserName { get; init; } = "";
    public string FullName { get; init; } = "";
    public string? Email { get; init; }
    public bool IsTenantAdmin { get; init; }
    public string UserType { get; init; } = "";
}

public sealed record SecurityEventEntry(
    string EventType, string Result, string RiskLevel, long? TenantId, long? UserId, string? Ip = null, string? UserAgent = null,
    long? DeviceId = null, Guid? SessionId = null, string? Resource = null, string? Detail = null, string? CorrelationId = null);

// ---------------------------------------------------------------- ports

public interface ISecurityMailer
{
    bool Configured { get; }
    /// <summary>Sends immediately (never through the outbox, whose bodies are stored): used for one-time codes and reset links.</summary>
    Task SendAsync(string to, string subject, string body, CancellationToken ct = default);
}

/// <summary>Drops cached session/stamp checks so a revocation takes effect on the next request of this instance.</summary>
public interface ISessionStateCache
{
    void InvalidateSession(Guid sessionId);
    void InvalidateUser(long userId);
}

public interface ISecurityRepository
{
    // policy & users
    Task<TenantSecurityPolicy?> GetPolicyAsync(long tenantId);
    Task SavePolicyAsync(TenantSecurityPolicy p, long by);
    Task<IReadOnlyList<string>> PermissionCodesAsync(long tenantId, long userId, DateOnly today);
    Task<UserContact?> ContactAsync(long userId);
    Task<UserContact?> FindUserInTenantAsync(long tenantId, long userId);
    Task<IReadOnlyList<UserMfaStatus>> UsersMfaAsync(long tenantId, string? search, int limit);
    Task ResetPasswordAsync(long userId, string hash);

    // devices
    Task<DeviceRow?> FindDeviceAsync(long userId, string keyHash);
    Task<int> CountDevicesAsync(long userId);
    Task<long> InsertDeviceAsync(long tenantId, long userId, string keyHash, string name, string? os, string? browser, string? ip);
    Task TouchDeviceAsync(long id, string? ip, DateTime? trustedUntil);
    Task<IReadOnlyList<DeviceView>> ListDevicesAsync(long userId, long? currentDeviceId);
    Task<bool> SetDeviceRevokedAsync(long userId, long deviceId);
    Task<bool> UntrustDeviceAsync(long userId, long deviceId);

    // sessions
    Task InsertSessionAsync(Guid sessionId, long tenantId, long userId, long? deviceId, string authMethod, string? mfaMethod, string? ip,
        string? userAgent, DateTime expiresAt, DateTime? stepUpUntil, bool enrollRequired);
    Task<SessionRow?> FindSessionAsync(Guid sessionId);
    Task TouchSessionAsync(Guid sessionId, string? ip);
    /// <summary>Revokes matching active sessions and their refresh-token families; returns the session ids revoked.</summary>
    Task<IReadOnlyList<Guid>> RevokeSessionsAsync(long userId, string reason, Guid? only = null, Guid? except = null, long? deviceId = null);
    Task<IReadOnlyList<Guid>> ActiveSessionsOldestFirstAsync(long userId);
    Task<IReadOnlyList<SessionView>> ListSessionsAsync(long userId, Guid? current);
    /// <param name="method">How it was confirmed (PASSWORD / TOTP …), V091: "MFA before export" needs a second factor.</param>
    Task SetStepUpAsync(Guid sessionId, DateTime until, string? method = null);
    Task<IReadOnlyList<Guid>> ClearEnrollRequiredAsync(long userId);

    // MFA
    Task<MfaRow?> GetMfaAsync(long userId);
    Task SetTotpPendingAsync(long tenantId, long userId, string enc);
    Task<bool> EnableTotpAsync(long userId, string pendingEnc, long step);
    Task<bool> AcceptTotpStepAsync(long userId, long step);
    Task DisableTotpAsync(long userId);
    Task SetEmailOtpAsync(long tenantId, long userId, bool enabled);
    Task ResetMfaAsync(long userId);
    Task ReplaceRecoveryCodesAsync(long tenantId, long userId, IReadOnlyList<string> hashes);
    Task<int> RecoveryRemainingAsync(long userId);
    Task<bool> UseRecoveryCodeAsync(long userId, string hash);

    // passkeys
    Task<IReadOnlyList<PasskeyRow>> ActivePasskeysAsync(long userId);
    Task<PasskeyRow?> FindPasskeyAsync(byte[] credentialId);
    Task<long> InsertPasskeyAsync(long tenantId, long userId, RegisteredCredential c, string name, string? transports);
    Task<bool> UpdatePasskeyUseAsync(long id, long oldCount, long newCount);
    Task<bool> RevokePasskeyAsync(long userId, long id);

    // challenges
    Task InsertChallengeAsync(long? tenantId, long? userId, string purpose, string tokenHash, Guid? sessionId, string? payload, string? ip, DateTime expiresAt);
    /// <summary>Counts one attempt and returns the challenge if it is still usable (not consumed, not expired, attempts left).</summary>
    Task<ChallengeRow?> AttemptChallengeAsync(string tokenHash, string purpose, int maxAttempts);
    Task<ChallengeRow?> FindChallengeAsync(string tokenHash, string purpose);
    Task<bool> ConsumeChallengeAsync(long id);
    Task<bool> SetChallengeOtpAsync(long id, string otpHash, DateTime otpExpiresAt, int maxSends, DateTime notSentAfter);
    Task<int> CountRecentChallengesAsync(long userId, string purpose, DateTime since);
    Task ConsumeOpenChallengesAsync(long userId, string purpose);

    // QR login
    Task InsertQrAsync(string codeHash, string pollHash, int matchNumber, string? tenantCode, string? ip, string? userAgent, DateTime expiresAt);
    Task<int> CountRecentQrAsync(string? ip, DateTime since);
    Task<QrRow?> FindQrByPollAsync(string pollHash);
    Task<QrRow?> FindQrByCodeAsync(string codeHash);
    Task ExpireQrAsync(long id);
    Task<bool> ScanQrAsync(long id, long userId, int maxScans);
    Task<bool> ApproveQrAsync(long id, long userId, long tenantId, Guid? approverSession, int matchNumber, DateTime consumeBefore);
    Task<bool> RejectQrAsync(long id, long userId);
    Task<bool> CancelQrAsync(long id);
    Task<bool> ConsumeQrAsync(long id, Guid issuedSession);

    // events & alerts
    Task<long> InsertEventAsync(SecurityEventEntry e);
    /// <summary>Creates the alert, or bumps Occurrences/LastSeenAt of the open alert with the same key. True when a new alert was created.</summary>
    Task<bool> RaiseAlertAsync(long tenantId, long? userId, string type, string severity, string title, string? detail, long? eventId, string dedupKey);
    Task<IReadOnlyList<AlertView>> AlertsForUserAsync(long userId, int limit);
    Task<int> OpenAlertsForUserAsync(long userId);
    Task<IReadOnlyList<LoginHistoryItem>> LoginHistoryAsync(long userId, int limit);
    Task<IReadOnlyList<SecurityEventView>> EventsForUserAsync(long userId, int limit);
}

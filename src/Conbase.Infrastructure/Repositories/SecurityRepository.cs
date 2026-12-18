using Conbase.Application.Abstractions;
using Conbase.Application.Identity;
using Conbase.Infrastructure.Data;
using Dapper;
using Microsoft.Data.SqlClient;

namespace Conbase.Infrastructure.Repositories;

public sealed class SecurityRepository(IDbSession db) : RepositoryBase(db), ISecurityRepository
{
    // ================================================================ policy & users

    public Task<TenantSecurityPolicy?> GetPolicyAsync(long tenantId) =>
        FirstAsync<TenantSecurityPolicy>("""
            SELECT TenantId, MfaMode, MfaForAdmins, MfaForFinance, MfaForSensitive, MfaOnNewDevice, TrustedDeviceDays, SessionMaxHours, IdleTimeoutMinutes,
                   MaxSessionsPerUser, QrLoginEnabled, PasskeyEnabled, EmailOtpEnabled, PasswordMinLength, AlertOnNewDevice, IpAllowlist, ExportRequiresStepUp, UpdatedAt
            FROM sec.TenantPolicy WHERE TenantId = @tenantId
            """, new { tenantId });

    public Task SavePolicyAsync(TenantSecurityPolicy p, long by) =>
        ExecAsync("""
            MERGE sec.TenantPolicy WITH (HOLDLOCK) AS t
            USING (SELECT @TenantId AS TenantId) AS s ON t.TenantId = s.TenantId
            WHEN MATCHED THEN UPDATE SET MfaMode = @MfaMode, MfaForAdmins = @MfaForAdmins, MfaForFinance = @MfaForFinance, MfaForSensitive = @MfaForSensitive,
                MfaOnNewDevice = @MfaOnNewDevice, TrustedDeviceDays = @TrustedDeviceDays, SessionMaxHours = @SessionMaxHours, IdleTimeoutMinutes = @IdleTimeoutMinutes,
                MaxSessionsPerUser = @MaxSessionsPerUser, QrLoginEnabled = @QrLoginEnabled, PasskeyEnabled = @PasskeyEnabled, EmailOtpEnabled = @EmailOtpEnabled,
                PasswordMinLength = @PasswordMinLength, AlertOnNewDevice = @AlertOnNewDevice, IpAllowlist = @IpAllowlist, ExportRequiresStepUp = @ExportRequiresStepUp,
                UpdatedBy = @by, UpdatedAt = sysutcdatetime()
            WHEN NOT MATCHED THEN INSERT (TenantId, MfaMode, MfaForAdmins, MfaForFinance, MfaForSensitive, MfaOnNewDevice, TrustedDeviceDays, SessionMaxHours,
                IdleTimeoutMinutes, MaxSessionsPerUser, QrLoginEnabled, PasskeyEnabled, EmailOtpEnabled, PasswordMinLength, AlertOnNewDevice, IpAllowlist,
                ExportRequiresStepUp, UpdatedBy)
            VALUES (@TenantId, @MfaMode, @MfaForAdmins, @MfaForFinance, @MfaForSensitive, @MfaOnNewDevice, @TrustedDeviceDays, @SessionMaxHours,
                @IdleTimeoutMinutes, @MaxSessionsPerUser, @QrLoginEnabled, @PasskeyEnabled, @EmailOtpEnabled, @PasswordMinLength, @AlertOnNewDevice, @IpAllowlist,
                @ExportRequiresStepUp, @by);
            """, new
        {
            p.TenantId, p.MfaMode, p.MfaForAdmins, p.MfaForFinance, p.MfaForSensitive, p.MfaOnNewDevice, p.TrustedDeviceDays, p.SessionMaxHours,
            p.IdleTimeoutMinutes, p.MaxSessionsPerUser, p.QrLoginEnabled, p.PasskeyEnabled, p.EmailOtpEnabled, p.PasswordMinLength, p.AlertOnNewDevice,
            p.IpAllowlist, p.ExportRequiresStepUp, by,
        });

    public async Task<IReadOnlyList<string>> PermissionCodesAsync(long tenantId, long userId, DateOnly today) =>
        (await QueryAsync<string>("""
            SELECT DISTINCT p.PermissionCode
            FROM core.RoleAssignment a
            JOIN core.Role r ON r.Id = a.RoleId AND r.TenantId = @tenantId AND r.IsDeleted = 0
            JOIN core.RolePermission rp ON rp.RoleId = a.RoleId
            JOIN core.Permission p ON p.Id = rp.PermissionId
            WHERE a.TenantId = @tenantId AND a.IsDeleted = 0
              AND (a.ValidFrom IS NULL OR a.ValidFrom <= @today) AND (a.ValidTo IS NULL OR a.ValidTo >= @today)
              AND (a.UserId = @userId OR a.GroupId IN (SELECT gm.GroupId FROM core.UserGroupMember gm WHERE gm.UserId = @userId))
            """, new { tenantId, userId, today })).ToList();

    private const string ContactSelect = """
        SELECT u.Id, u.TenantId, t.TenantCode, u.UserName, u.FullName, NULLIF(u.Email, N'') AS Email, u.IsTenantAdmin, u.UserType
        FROM core.AppUser u JOIN core.Tenant t ON t.Id = u.TenantId
        """;

    public Task<UserContact?> ContactAsync(long userId) =>
        FirstAsync<UserContact>($"{ContactSelect} WHERE u.Id = @userId AND u.IsDeleted = 0", new { userId });

    public Task<UserContact?> FindUserInTenantAsync(long tenantId, long userId) =>
        FirstAsync<UserContact>($"{ContactSelect} WHERE u.Id = @userId AND u.TenantId = @tenantId AND u.IsDeleted = 0 AND u.UserType <> N'SYSTEM'",
            new { tenantId, userId });

    public async Task<IReadOnlyList<UserMfaStatus>> UsersMfaAsync(long tenantId, string? search, int limit) =>
        (await QueryAsync<UserMfaStatus>("""
            SELECT TOP (@limit) u.Id AS UserId, u.UserName, u.FullName, u.IsTenantAdmin,
                   CAST(CASE WHEN m.TotpEnabledAt IS NOT NULL THEN 1 ELSE 0 END AS bit) AS TotpEnabled,
                   CAST(ISNULL(m.EmailOtpEnabled, 0) AS bit) AS EmailOtpEnabled,
                   (SELECT COUNT(*) FROM sec.Passkey k WHERE k.UserId = u.Id AND k.RevokedAt IS NULL) AS PasskeyCount,
                   u.LastLoginAt,
                   (SELECT COUNT(*) FROM sec.UserSession s WHERE s.UserId = u.Id AND s.RevokedAt IS NULL AND s.ExpiresAt > sysutcdatetime()) AS ActiveSessions
            FROM core.AppUser u LEFT JOIN sec.UserMfa m ON m.UserId = u.Id
            WHERE u.TenantId = @tenantId AND u.IsDeleted = 0 AND u.UserType <> N'SYSTEM'
              AND (@search IS NULL OR u.UserName LIKE @like OR u.FullName LIKE @like)
            ORDER BY u.UserName
            """, new { tenantId, search, like = Like(search), limit })).ToList();

    public Task ResetPasswordAsync(long userId, string hash) =>
        ExecAsync("""
            UPDATE core.AppUser SET PasswordHash = @hash, MustChangePassword = 0, SecurityStamp = NEWID(), FailedLoginCount = 0, LockoutEndAt = NULL,
                UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @userId
            """, new { userId, hash });

    // ================================================================ devices

    public Task<DeviceRow?> FindDeviceAsync(long userId, string keyHash) =>
        FirstAsync<DeviceRow>("SELECT Id, UserId, DeviceName, TrustedUntil, RevokedAt FROM sec.UserDevice WHERE UserId = @userId AND DeviceKeyHash = @keyHash",
            new { userId, keyHash });

    public Task<int> CountDevicesAsync(long userId) => ScalarAsync<int>("SELECT COUNT(*) FROM sec.UserDevice WHERE UserId = @userId", new { userId });

    public Task<long> InsertDeviceAsync(long tenantId, long userId, string keyHash, string name, string? os, string? browser, string? ip) =>
        ScalarAsync<long>("""
            INSERT sec.UserDevice(TenantId, UserId, DeviceKeyHash, DeviceName, Os, Browser, FirstIp, LastIp)
            OUTPUT inserted.Id VALUES (@tenantId, @userId, @keyHash, LEFT(@name, 200), @os, @browser, LEFT(@ip, 64), LEFT(@ip, 64))
            """, new { tenantId, userId, keyHash, name, os, browser, ip });

    public Task TouchDeviceAsync(long id, string? ip, DateTime? trustedUntil) =>
        ExecAsync("""
            UPDATE sec.UserDevice SET LastSeenAt = sysutcdatetime(), LastIp = LEFT(@ip, 64), UpdatedAt = sysutcdatetime(),
                TrustedUntil = COALESCE(@trustedUntil, TrustedUntil)
            WHERE Id = @id
            """, new { id, ip, trustedUntil });

    public async Task<IReadOnlyList<DeviceView>> ListDevicesAsync(long userId, long? currentDeviceId) =>
        (await QueryAsync<DeviceView>("""
            SELECT d.Id, d.DeviceName, d.Os, d.Browser, d.LastIp, d.FirstSeenAt, d.LastSeenAt,
                   CASE WHEN d.TrustedUntil > sysutcdatetime() THEN d.TrustedUntil END AS TrustedUntil,
                   (SELECT COUNT(*) FROM sec.UserSession s WHERE s.DeviceId = d.Id AND s.RevokedAt IS NULL AND s.ExpiresAt > sysutcdatetime()) AS ActiveSessions,
                   CAST(CASE WHEN d.Id = @currentDeviceId THEN 1 ELSE 0 END AS bit) AS IsCurrent
            FROM sec.UserDevice d WHERE d.UserId = @userId AND d.RevokedAt IS NULL ORDER BY d.LastSeenAt DESC
            """, new { userId, currentDeviceId })).ToList();

    public async Task<bool> SetDeviceRevokedAsync(long userId, long deviceId) =>
        await ExecAsync("""
            UPDATE sec.UserDevice SET RevokedAt = sysutcdatetime(), TrustedUntil = NULL, UpdatedAt = sysutcdatetime()
            WHERE Id = @deviceId AND UserId = @userId AND RevokedAt IS NULL
            """, new { userId, deviceId }) == 1;

    public async Task<bool> UntrustDeviceAsync(long userId, long deviceId) =>
        await ExecAsync("UPDATE sec.UserDevice SET TrustedUntil = NULL, UpdatedAt = sysutcdatetime() WHERE Id = @deviceId AND UserId = @userId AND RevokedAt IS NULL",
            new { userId, deviceId }) == 1;

    // ================================================================ sessions

    public Task InsertSessionAsync(Guid sessionId, long tenantId, long userId, long? deviceId, string authMethod, string? mfaMethod, string? ip, string? userAgent,
        DateTime expiresAt, DateTime? stepUpUntil, bool enrollRequired) =>
        ExecAsync("""
            INSERT sec.UserSession(SessionId, TenantId, UserId, DeviceId, AuthMethod, MfaMethod, IpAddress, UserAgent, ExpiresAt, StepUpUntil, MfaEnrollRequired)
            VALUES (@sessionId, @tenantId, @userId, @deviceId, @authMethod, @mfaMethod, LEFT(@ip, 64), LEFT(@userAgent, 500), @expiresAt, @stepUpUntil, @enrollRequired)
            """, new { sessionId, tenantId, userId, deviceId, authMethod, mfaMethod, ip, userAgent, expiresAt, stepUpUntil, enrollRequired });

    public Task<SessionRow?> FindSessionAsync(Guid sessionId) =>
        FirstAsync<SessionRow>("""
            SELECT Id, SessionId, TenantId, UserId, DeviceId, AuthMethod, MfaMethod, CreatedAt, LastSeenAt, ExpiresAt, RevokedAt, StepUpUntil, MfaEnrollRequired
            FROM sec.UserSession WHERE SessionId = @sessionId
            """, new { sessionId });

    public Task TouchSessionAsync(Guid sessionId, string? ip) =>
        ExecAsync("UPDATE sec.UserSession SET LastSeenAt = sysutcdatetime(), IpAddress = LEFT(@ip, 64), UpdatedAt = sysutcdatetime() WHERE SessionId = @sessionId",
            new { sessionId, ip });

    public async Task<IReadOnlyList<Guid>> RevokeSessionsAsync(long userId, string reason, Guid? only = null, Guid? except = null, long? deviceId = null) =>
        (await QueryAsync<Guid>("""
            DECLARE @revoked TABLE (SessionId uniqueidentifier);
            UPDATE sec.UserSession SET RevokedAt = sysutcdatetime(), RevokedReason = @reason, UpdatedAt = sysutcdatetime()
            OUTPUT inserted.SessionId INTO @revoked
            WHERE UserId = @userId AND RevokedAt IS NULL
              AND (@only IS NULL OR SessionId = @only) AND (@except IS NULL OR SessionId <> @except) AND (@deviceId IS NULL OR DeviceId = @deviceId);
            UPDATE core.RefreshToken SET RevokedAt = sysutcdatetime(), RevokedReason = @reason
            WHERE UserId = @userId AND RevokedAt IS NULL AND FamilyId IN (SELECT SessionId FROM @revoked);
            SELECT SessionId FROM @revoked;
            """, new { userId, reason, only, except, deviceId })).ToList();

    public async Task<IReadOnlyList<Guid>> ActiveSessionsOldestFirstAsync(long userId) =>
        (await QueryAsync<Guid>("""
            SELECT SessionId FROM sec.UserSession WHERE UserId = @userId AND RevokedAt IS NULL AND ExpiresAt > sysutcdatetime() ORDER BY LastSeenAt, Id
            """, new { userId })).ToList();

    public async Task<IReadOnlyList<SessionView>> ListSessionsAsync(long userId, Guid? current) =>
        (await QueryAsync<SessionView>("""
            SELECT s.SessionId, d.DeviceName, s.IpAddress, s.UserAgent, s.AuthMethod, s.MfaMethod, s.CreatedAt, s.LastSeenAt, s.ExpiresAt,
                   CAST(CASE WHEN s.SessionId = @current THEN 1 ELSE 0 END AS bit) AS IsCurrent
            FROM sec.UserSession s LEFT JOIN sec.UserDevice d ON d.Id = s.DeviceId
            WHERE s.UserId = @userId AND s.RevokedAt IS NULL AND s.ExpiresAt > sysutcdatetime()
            ORDER BY CASE WHEN s.SessionId = @current THEN 0 ELSE 1 END, s.LastSeenAt DESC
            """, new { userId, current })).ToList();

    public Task SetStepUpAsync(Guid sessionId, DateTime until, string? method = null) =>
        ExecAsync("UPDATE sec.UserSession SET StepUpUntil = @until, StepUpMethod = @method, UpdatedAt = sysutcdatetime() WHERE SessionId = @sessionId AND RevokedAt IS NULL",
            new { sessionId, until, method });

    public async Task<IReadOnlyList<Guid>> ClearEnrollRequiredAsync(long userId) =>
        (await QueryAsync<Guid>("""
            UPDATE sec.UserSession SET MfaEnrollRequired = 0, UpdatedAt = sysutcdatetime()
            OUTPUT inserted.SessionId
            WHERE UserId = @userId AND MfaEnrollRequired = 1 AND RevokedAt IS NULL
            """, new { userId })).ToList();

    // ================================================================ MFA

    public Task<MfaRow?> GetMfaAsync(long userId) =>
        FirstAsync<MfaRow>("SELECT UserId, TotpSecretEnc, TotpEnabledAt, TotpPendingEnc, TotpPendingAt, TotpLastStep, EmailOtpEnabled FROM sec.UserMfa WHERE UserId = @userId",
            new { userId });

    public Task SetTotpPendingAsync(long tenantId, long userId, string enc) =>
        ExecAsync("""
            MERGE sec.UserMfa WITH (HOLDLOCK) AS t USING (SELECT @userId AS UserId) AS s ON t.UserId = s.UserId
            WHEN MATCHED THEN UPDATE SET TotpPendingEnc = @enc, TotpPendingAt = sysutcdatetime(), UpdatedAt = sysutcdatetime()
            WHEN NOT MATCHED THEN INSERT (UserId, TenantId, TotpPendingEnc, TotpPendingAt) VALUES (@userId, @tenantId, @enc, sysutcdatetime());
            """, new { tenantId, userId, enc });

    public async Task<bool> EnableTotpAsync(long userId, string pendingEnc, long step) =>
        await ExecAsync("""
            UPDATE sec.UserMfa SET TotpSecretEnc = TotpPendingEnc, TotpEnabledAt = sysutcdatetime(), TotpPendingEnc = NULL, TotpPendingAt = NULL,
                TotpLastStep = @step, UpdatedAt = sysutcdatetime()
            WHERE UserId = @userId AND TotpPendingEnc = @pendingEnc
            """, new { userId, pendingEnc, step }) == 1;

    public async Task<bool> AcceptTotpStepAsync(long userId, long step) =>
        await ExecAsync("""
            UPDATE sec.UserMfa SET TotpLastStep = @step, UpdatedAt = sysutcdatetime()
            WHERE UserId = @userId AND TotpEnabledAt IS NOT NULL AND (TotpLastStep IS NULL OR TotpLastStep < @step)
            """, new { userId, step }) == 1;

    public Task DisableTotpAsync(long userId) =>
        ExecAsync("""
            UPDATE sec.UserMfa SET TotpSecretEnc = NULL, TotpEnabledAt = NULL, TotpPendingEnc = NULL, TotpPendingAt = NULL, TotpLastStep = NULL,
                UpdatedAt = sysutcdatetime()
            WHERE UserId = @userId
            """, new { userId });

    public Task SetEmailOtpAsync(long tenantId, long userId, bool enabled) =>
        ExecAsync("""
            MERGE sec.UserMfa WITH (HOLDLOCK) AS t USING (SELECT @userId AS UserId) AS s ON t.UserId = s.UserId
            WHEN MATCHED THEN UPDATE SET EmailOtpEnabled = @enabled, UpdatedAt = sysutcdatetime()
            WHEN NOT MATCHED THEN INSERT (UserId, TenantId, EmailOtpEnabled) VALUES (@userId, @tenantId, @enabled);
            """, new { tenantId, userId, enabled });

    public Task ResetMfaAsync(long userId) =>
        ExecAsync("""
            UPDATE sec.UserMfa SET TotpSecretEnc = NULL, TotpEnabledAt = NULL, TotpPendingEnc = NULL, TotpPendingAt = NULL, TotpLastStep = NULL,
                EmailOtpEnabled = 0, UpdatedAt = sysutcdatetime()
            WHERE UserId = @userId;
            UPDATE sec.Passkey SET RevokedAt = sysutcdatetime() WHERE UserId = @userId AND RevokedAt IS NULL;
            UPDATE sec.RecoveryCode SET RevokedAt = sysutcdatetime() WHERE UserId = @userId AND RevokedAt IS NULL AND UsedAt IS NULL;
            UPDATE sec.UserDevice SET TrustedUntil = NULL, UpdatedAt = sysutcdatetime() WHERE UserId = @userId AND TrustedUntil IS NOT NULL;
            """, new { userId });

    public Task ReplaceRecoveryCodesAsync(long tenantId, long userId, IReadOnlyList<string> hashes) =>
        Db.InTransactionAsync(async () =>
        {
            var batch = Guid.NewGuid();
            await ExecAsync("UPDATE sec.RecoveryCode SET RevokedAt = sysutcdatetime() WHERE UserId = @userId AND RevokedAt IS NULL AND UsedAt IS NULL", new { userId });
            await ExecAsync("INSERT sec.RecoveryCode(TenantId, UserId, BatchId, CodeHash) VALUES (@tenantId, @userId, @batch, @hash)",
                hashes.Select(hash => new { tenantId, userId, batch, hash }));
        });

    public Task<int> RecoveryRemainingAsync(long userId) =>
        ScalarAsync<int>("SELECT COUNT(*) FROM sec.RecoveryCode WHERE UserId = @userId AND UsedAt IS NULL AND RevokedAt IS NULL", new { userId });

    public async Task<bool> UseRecoveryCodeAsync(long userId, string hash) =>
        await ExecAsync("""
            UPDATE TOP (1) sec.RecoveryCode SET UsedAt = sysutcdatetime()
            WHERE UserId = @userId AND CodeHash = @hash AND UsedAt IS NULL AND RevokedAt IS NULL
            """, new { userId, hash }) == 1;

    // ================================================================ passkeys

    private const string PasskeySelect = """
        SELECT Id, TenantId, UserId, CredentialId, PublicKey, Algorithm, SignCount, Aaguid, Name, Transports, UserVerified, CreatedAt, LastUsedAt FROM sec.Passkey
        """;

    public async Task<IReadOnlyList<PasskeyRow>> ActivePasskeysAsync(long userId) =>
        (await QueryAsync<PasskeyRow>($"{PasskeySelect} WHERE UserId = @userId AND RevokedAt IS NULL ORDER BY CreatedAt", new { userId })).ToList();

    public Task<PasskeyRow?> FindPasskeyAsync(byte[] credentialId) =>
        FirstAsync<PasskeyRow>($"{PasskeySelect} WHERE CredentialId = @credentialId AND RevokedAt IS NULL", new { credentialId });

    public Task<long> InsertPasskeyAsync(long tenantId, long userId, RegisteredCredential c, string name, string? transports) =>
        ScalarAsync<long>("""
            INSERT sec.Passkey(TenantId, UserId, CredentialId, PublicKey, Algorithm, SignCount, Aaguid, Name, Transports, UserVerified)
            OUTPUT inserted.Id VALUES (@tenantId, @userId, @CredentialId, @CoseKey, @Algorithm, @SignCount, @Aaguid, @name, @transports, @UserVerified)
            """, new { tenantId, userId, c.CredentialId, c.CoseKey, c.Algorithm, SignCount = (long)c.SignCount, c.Aaguid, name, transports, c.UserVerified });

    public async Task<bool> UpdatePasskeyUseAsync(long id, long oldCount, long newCount) =>
        await ExecAsync("""
            UPDATE sec.Passkey SET SignCount = @newCount, LastUsedAt = sysutcdatetime()
            WHERE Id = @id AND RevokedAt IS NULL AND SignCount = @oldCount
            """, new { id, oldCount, newCount }) == 1;

    public async Task<bool> RevokePasskeyAsync(long userId, long id) =>
        await ExecAsync("UPDATE sec.Passkey SET RevokedAt = sysutcdatetime() WHERE Id = @id AND UserId = @userId AND RevokedAt IS NULL", new { userId, id }) == 1;

    // ================================================================ challenges

    private const string ChallengeColumns =
        "Id, TenantId, UserId, Purpose, SessionId, OtpHash, OtpExpiresAt, OtpSends, Attempts, Payload, IpAddress, ExpiresAt, CreatedAt";

    public Task InsertChallengeAsync(long? tenantId, long? userId, string purpose, string tokenHash, Guid? sessionId, string? payload, string? ip, DateTime expiresAt) =>
        ExecAsync("""
            INSERT sec.AuthChallenge(TenantId, UserId, Purpose, TokenHash, SessionId, Payload, IpAddress, ExpiresAt)
            VALUES (@tenantId, @userId, @purpose, @tokenHash, @sessionId, @payload, LEFT(@ip, 64), @expiresAt)
            """, new { tenantId, userId, purpose, tokenHash, sessionId, payload, ip, expiresAt });

    public Task<ChallengeRow?> AttemptChallengeAsync(string tokenHash, string purpose, int maxAttempts) =>
        FirstAsync<ChallengeRow>($"""
            UPDATE sec.AuthChallenge SET Attempts = Attempts + 1
            OUTPUT {string.Join(", ", ChallengeColumns.Split(", ").Select(c => "inserted." + c))}
            WHERE TokenHash = @tokenHash AND Purpose = @purpose AND ConsumedAt IS NULL AND ExpiresAt > sysutcdatetime() AND Attempts < @maxAttempts
            """, new { tokenHash, purpose, maxAttempts });

    public Task<ChallengeRow?> FindChallengeAsync(string tokenHash, string purpose) =>
        FirstAsync<ChallengeRow>($"""
            SELECT {ChallengeColumns} FROM sec.AuthChallenge
            WHERE TokenHash = @tokenHash AND Purpose = @purpose AND ConsumedAt IS NULL AND ExpiresAt > sysutcdatetime()
            """, new { tokenHash, purpose });

    public async Task<bool> ConsumeChallengeAsync(long id) =>
        await ExecAsync("UPDATE sec.AuthChallenge SET ConsumedAt = sysutcdatetime() WHERE Id = @id AND ConsumedAt IS NULL", new { id }) == 1;

    public async Task<bool> SetChallengeOtpAsync(long id, string otpHash, DateTime otpExpiresAt, int maxSends, DateTime notSentAfter) =>
        await ExecAsync("""
            UPDATE sec.AuthChallenge SET OtpHash = @otpHash, OtpExpiresAt = @otpExpiresAt, OtpSends = OtpSends + 1
            WHERE Id = @id AND ConsumedAt IS NULL AND ExpiresAt > sysutcdatetime() AND OtpSends < @maxSends
              AND (OtpExpiresAt IS NULL OR OtpExpiresAt <= @notSentAfter)
            """, new { id, otpHash, otpExpiresAt, maxSends, notSentAfter }) == 1;

    public Task<int> CountRecentChallengesAsync(long userId, string purpose, DateTime since) =>
        ScalarAsync<int>("SELECT COUNT(*) FROM sec.AuthChallenge WHERE UserId = @userId AND Purpose = @purpose AND CreatedAt >= @since",
            new { userId, purpose, since });

    public Task ConsumeOpenChallengesAsync(long userId, string purpose) =>
        ExecAsync("UPDATE sec.AuthChallenge SET ConsumedAt = sysutcdatetime() WHERE UserId = @userId AND Purpose = @purpose AND ConsumedAt IS NULL",
            new { userId, purpose });

    // ================================================================ QR login

    private const string QrSelect = """
        SELECT Id, MatchNumber, Status, TenantCode, RequestIp, RequestUserAgent, ScanCount, ScannedByUserId, ApprovedByUserId, ApprovedTenantId,
               ApproverSessionId, ExpiresAt, CreatedAt
        FROM sec.QrLoginSession
        """;

    public Task InsertQrAsync(string codeHash, string pollHash, int matchNumber, string? tenantCode, string? ip, string? userAgent, DateTime expiresAt) =>
        ExecAsync("""
            INSERT sec.QrLoginSession(CodeHash, PollHash, MatchNumber, TenantCode, RequestIp, RequestUserAgent, ExpiresAt)
            VALUES (@codeHash, @pollHash, @matchNumber, @tenantCode, LEFT(@ip, 64), LEFT(@userAgent, 500), @expiresAt)
            """, new { codeHash, pollHash, matchNumber = (byte)matchNumber, tenantCode, ip, userAgent, expiresAt });

    public Task<int> CountRecentQrAsync(string? ip, DateTime since) =>
        ScalarAsync<int>("SELECT COUNT(*) FROM sec.QrLoginSession WHERE (RequestIp = @ip OR (@ip IS NULL AND RequestIp IS NULL)) AND CreatedAt >= @since",
            new { ip, since });

    public Task<QrRow?> FindQrByPollAsync(string pollHash) => FirstAsync<QrRow>($"{QrSelect} WHERE PollHash = @pollHash", new { pollHash });
    public Task<QrRow?> FindQrByCodeAsync(string codeHash) => FirstAsync<QrRow>($"{QrSelect} WHERE CodeHash = @codeHash", new { codeHash });

    public Task ExpireQrAsync(long id) =>
        ExecAsync("""
            UPDATE sec.QrLoginSession SET Status = N'EXPIRED', UpdatedAt = sysutcdatetime()
            WHERE Id = @id AND Status IN (N'PENDING', N'SCANNED', N'APPROVED') AND ExpiresAt <= sysutcdatetime()
            """, new { id });

    public async Task<bool> ScanQrAsync(long id, long userId, int maxScans) =>
        await ExecAsync("""
            UPDATE sec.QrLoginSession SET Status = N'SCANNED', ScannedByUserId = @userId, ScannedAt = COALESCE(ScannedAt, sysutcdatetime()),
                ScanCount = ScanCount + 1, UpdatedAt = sysutcdatetime()
            WHERE Id = @id AND Status IN (N'PENDING', N'SCANNED') AND ExpiresAt > sysutcdatetime() AND ScanCount < @maxScans
              AND (ScannedByUserId IS NULL OR ScannedByUserId = @userId)
            """, new { id, userId, maxScans }) == 1;

    public async Task<bool> ApproveQrAsync(long id, long userId, long tenantId, Guid? approverSession, int matchNumber, DateTime consumeBefore) =>
        await ExecAsync("""
            UPDATE sec.QrLoginSession SET Status = N'APPROVED', ApprovedByUserId = @userId, ApprovedTenantId = @tenantId, ApproverSessionId = @approverSession,
                ApprovedAt = sysutcdatetime(), ExpiresAt = @consumeBefore, UpdatedAt = sysutcdatetime()
            WHERE Id = @id AND Status = N'SCANNED' AND ScannedByUserId = @userId AND MatchNumber = @matchNumber AND ExpiresAt > sysutcdatetime()
            """, new { id, userId, tenantId, approverSession, matchNumber, consumeBefore }) == 1;

    public async Task<bool> RejectQrAsync(long id, long userId) =>
        await ExecAsync("""
            UPDATE sec.QrLoginSession SET Status = N'REJECTED', RejectedAt = sysutcdatetime(), UpdatedAt = sysutcdatetime()
            WHERE Id = @id AND (
                (Status = N'SCANNED' AND ScannedByUserId = @userId) OR (Status = N'APPROVED' AND ApprovedByUserId = @userId))
            """, new { id, userId }) == 1;

    public async Task<bool> CancelQrAsync(long id) =>
        await ExecAsync("UPDATE sec.QrLoginSession SET Status = N'CANCELLED', UpdatedAt = sysutcdatetime() WHERE Id = @id AND Status IN (N'PENDING', N'SCANNED')",
            new { id }) == 1;

    public async Task<bool> ConsumeQrAsync(long id, Guid issuedSession) =>
        await ExecAsync("""
            UPDATE sec.QrLoginSession SET Status = N'CONSUMED', ConsumedAt = sysutcdatetime(), IssuedSessionId = @issuedSession, UpdatedAt = sysutcdatetime()
            WHERE Id = @id AND Status = N'APPROVED' AND ExpiresAt > sysutcdatetime()
            """, new { id, issuedSession }) == 1;

    // ================================================================ events & alerts

    public Task<long> InsertEventAsync(SecurityEventEntry e) =>
        ScalarAsync<long>("""
            INSERT sec.SecurityEvent(TenantId, UserId, EventType, Result, RiskLevel, IpAddress, UserAgent, DeviceId, SessionId, Resource, Detail, CorrelationId)
            OUTPUT inserted.Id
            VALUES (@TenantId, @UserId, @EventType, @Result, @RiskLevel, LEFT(@Ip, 64), LEFT(@UserAgent, 500), @DeviceId, @SessionId, LEFT(@Resource, 300),
                    LEFT(@Detail, 1000), LEFT(@CorrelationId, 64))
            """, e);

    public async Task<bool> RaiseAlertAsync(long tenantId, long? userId, string type, string severity, string title, string? detail, long? eventId, string dedupKey)
    {
        var args = new { tenantId, userId, type, severity, title, detail, eventId, dedupKey };
        const string bump = """
            UPDATE sec.SecurityAlert SET Occurrences = Occurrences + 1, LastSeenAt = sysutcdatetime(), UpdatedAt = sysutcdatetime()
            WHERE TenantId = @tenantId AND DedupKey = LEFT(@dedupKey, 200) AND Status = N'OPEN'
            """;
        if (await ExecAsync(bump, args) > 0) return false;
        try
        {
            await ExecAsync("""
                INSERT sec.SecurityAlert(TenantId, UserId, AlertType, Severity, Title, Detail, EventId, DedupKey, LastSeenAt)
                VALUES (@tenantId, @userId, @type, @severity, LEFT(@title, 300), LEFT(@detail, 1000), @eventId, LEFT(@dedupKey, 200), sysutcdatetime())
                """, args);
            return true;
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            // a parallel request raised the same open alert: count it there
            await ExecAsync(bump, args);
            return false;
        }
    }

    public async Task<IReadOnlyList<AlertView>> AlertsForUserAsync(long userId, int limit) =>
        (await QueryAsync<AlertView>("""
            SELECT TOP (@limit) a.Id, a.AlertType, a.Severity, a.Title, a.Detail, a.Status, a.CreatedAt, u.UserName
            FROM sec.SecurityAlert a LEFT JOIN core.AppUser u ON u.Id = a.UserId
            WHERE a.UserId = @userId ORDER BY a.CreatedAt DESC
            """, new { userId, limit })).ToList();

    public Task<int> OpenAlertsForUserAsync(long userId) =>
        ScalarAsync<int>("SELECT COUNT(*) FROM sec.SecurityAlert WHERE UserId = @userId AND Status = N'OPEN'", new { userId });

    public async Task<IReadOnlyList<LoginHistoryItem>> LoginHistoryAsync(long userId, int limit) =>
        (await QueryAsync<LoginHistoryItem>("""
            SELECT TOP (@limit) CreatedAt, IsSuccess, FailureReason, IpAddress, UserAgent FROM core.LoginLog WHERE UserId = @userId ORDER BY Id DESC
            """, new { userId, limit })).ToList();

    public async Task<IReadOnlyList<SecurityEventView>> EventsForUserAsync(long userId, int limit) =>
        (await QueryAsync<SecurityEventView>("""
            SELECT TOP (@limit) CreatedAt, EventType, Result, RiskLevel, IpAddress, Detail FROM sec.SecurityEvent WHERE UserId = @userId ORDER BY Id DESC
            """, new { userId, limit })).ToList();
}

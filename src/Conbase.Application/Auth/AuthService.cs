using Conbase.Application.Abstractions;
using Conbase.Application.Identity;
using Conbase.Shared;

namespace Conbase.Application.Auth;

public sealed class AuthOptions
{
    public int MaxFailedAttempts { get; set; } = 5;
    public int LockoutMinutes { get; set; } = 15;
    public int RefreshTokenDays { get; set; } = 14;
}

public sealed class AuthService(
    IAuthRepository repo, IPasswordHasher hasher, ITokenService tokens, IClock clock, IDbSession db, AuthOptions options, IAuditService audit,
    ISecurityRepository security, SecurityPolicyService policies, MfaService mfa, SessionIssuer issuer, SecurityEvents events, LoginFailures failures,
    ISessionStateCache cache, SecurityDetector detector)
{
    private static string? dummyHash;

    public async Task<AuthOutcome> LoginAsync(LoginRequest req, ClientInfo client)
    {
        if (string.IsNullOrWhiteSpace(req.TenantCode)) throw new ValidationException(TenantSiteResolver.NoEnterprise);
        if (string.IsNullOrWhiteSpace(req.UserName) || string.IsNullOrEmpty(req.Password))
            throw new ValidationException("Vui lòng nhập tên đăng nhập và mật khẩu.");

        var user = await repo.FindForLoginAsync(req.TenantCode.Trim(), req.UserName.Trim());
        // Always run one PBKDF2 verification so response time does not reveal whether the account exists (anti-enumeration).
        var passwordOk = hasher.Verify(req.Password, user?.PasswordHash ?? (dummyHash ??= hasher.Hash(Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24)))));
        if (user is null)
        {
            var tenantId = await repo.FindTenantIdAsync(req.TenantCode.Trim());
            if (tenantId is not null)
                await repo.WriteLoginLogAsync(tenantId.Value, null, req.UserName, false, "UNKNOWN_USER", client.Ip, client.UserAgent);
            await events.WriteAsync(new SecurityEventEntry("LOGIN_FAILED", "FAILURE", "LOW", tenantId, null, client.Ip, client.UserAgent, Detail: "UNKNOWN_USER"));
            if (tenantId is not null) await detector.AfterSignInFailureAsync(tenantId.Value, client.Ip);
            throw new UnauthorizedException(LoginFailures.GenericError);
        }

        var now = clock.UtcNow;
        // Account state is only disclosed to someone who proved the password; everyone else gets the same generic answer.
        if (user.TenantStatus != "ACTIVE" || user.Status != "ACTIVE" || user.IsLocked)
        {
            await repo.WriteLoginLogAsync(user.TenantId, user.Id, user.UserName, false, "ACCOUNT_DISABLED", client.Ip, client.UserAgent);
            await detector.AfterSignInFailureAsync(user.TenantId, client.Ip);
            failures.EnsureCanSignIn(user, passwordOk);
        }
        if (user.LockoutEndAt is { } end && end > now)
        {
            await repo.WriteLoginLogAsync(user.TenantId, user.Id, user.UserName, false, "LOCKED_OUT", client.Ip, client.UserAgent);
            await detector.AfterSignInFailureAsync(user.TenantId, client.Ip);
            failures.EnsureCanSignIn(user, passwordOk);
        }
        if (!passwordOk)
        {
            await failures.RecordAsync(user, "BAD_PASSWORD", client);
            throw new UnauthorizedException(LoginFailures.GenericError);
        }

        var policy = await policies.GetAsync(user.TenantId);
        if (!IpRules.Allowed(policy.IpAllowlist, client.Ip))
        {
            await repo.WriteLoginLogAsync(user.TenantId, user.Id, user.UserName, false, "IP_NOT_ALLOWED", client.Ip, client.UserAgent);
            await events.WriteAsync(new SecurityEventEntry("LOGIN_IP_BLOCKED", "BLOCKED", "MEDIUM", user.TenantId, user.Id, client.Ip, client.UserAgent));
            throw new UnauthorizedException("Địa chỉ IP hiện tại không được phép đăng nhập theo chính sách doanh nghiệp.");
        }
        await repo.RecordSuccessfulLoginAsync(user.Id, now);
        return await mfa.ContinueAsync(user, AuthMethods.Password, client);
    }

    /// <summary>Refresh-token rotation with reuse detection: presenting a revoked token revokes the whole family (= the session).</summary>
    public async Task<TokenResponse> RefreshAsync(string refreshToken, ClientInfo client)
    {
        if (string.IsNullOrWhiteSpace(refreshToken)) throw new UnauthorizedException();
        var hash = tokens.HashRefreshToken(refreshToken);
        var stored = await repo.FindRefreshTokenAsync(hash) ?? throw new UnauthorizedException();
        var now = clock.UtcNow;

        if (stored.RevokedAt is not null)
        {
            // strict reuse detection (no grace window: the web client serialises refreshes across tabs with a lock)
            if (stored.RevokedReason != "ROTATED") throw new UnauthorizedException("Phiên đăng nhập đã kết thúc. Vui lòng đăng nhập lại.");
            await repo.RevokeFamilyAsync(stored.FamilyId, "REUSE_DETECTED");
            await issuer.RevokeAsync(stored.UserId, "REFRESH_REUSE", only: stored.FamilyId);
            {
                var id = await events.WriteAsync(new SecurityEventEntry("REFRESH_TOKEN_REUSE", "BLOCKED", "HIGH", stored.TenantId, stored.UserId, client.Ip,
                    client.UserAgent, SessionId: stored.FamilyId));
                await events.AlertAsync(stored.TenantId, stored.UserId, "TOKEN_REUSE", "HIGH", "Phát hiện phiên đăng nhập bị dùng lại",
                    "Một refresh token đã dùng được gửi lại – dấu hiệu token bị đánh cắp. Phiên này đã bị thu hồi; hãy đổi mật khẩu nếu nghi ngờ.",
                    id, $"REUSE:{stored.FamilyId:N}");
            }
            throw new UnauthorizedException("Phát hiện refresh token bị tái sử dụng. Vui lòng đăng nhập lại.");
        }
        if (stored.ExpiresAt <= now) throw new UnauthorizedException("Phiên đăng nhập đã hết hạn.");

        var user = await repo.FindByIdAsync(stored.UserId);
        if (user is null || user.Status != "ACTIVE" || user.IsLocked || user.TenantStatus != "ACTIVE")
        {
            await repo.RevokeFamilyAsync(stored.FamilyId, "USER_DISABLED");
            throw new UnauthorizedException();
        }

        var policy = await policies.GetAsync(user.TenantId);
        var session = await security.FindSessionAsync(stored.FamilyId);
        if (session is not null)
        {
            string? reason = session.RevokedAt is not null ? "SESSION_REVOKED"
                : session.ExpiresAt <= now ? "SESSION_EXPIRED"
                : policy.IdleTimeoutMinutes > 0 && session.LastSeenAt.AddMinutes(policy.IdleTimeoutMinutes) <= now ? "IDLE_TIMEOUT"
                : null;
            if (reason is not null)
            {
                await repo.RevokeFamilyAsync(stored.FamilyId, reason);
                await issuer.RevokeAsync(user.Id, reason, only: stored.FamilyId);
                throw new UnauthorizedException(reason == "IDLE_TIMEOUT" ? "Phiên đăng nhập đã hết hạn do không hoạt động." : "Phiên đăng nhập đã kết thúc.");
            }
        }
        if (!IpRules.Allowed(policy.IpAllowlist, client.Ip))
        {
            await events.WriteAsync(new SecurityEventEntry("REFRESH_IP_BLOCKED", "BLOCKED", "MEDIUM", user.TenantId, user.Id, client.Ip, client.UserAgent,
                SessionId: stored.FamilyId));
            throw new UnauthorizedException("Địa chỉ IP hiện tại không được phép theo chính sách doanh nghiệp.");
        }

        var refreshExpires = now.AddDays(options.RefreshTokenDays);
        var sessionExpires = session?.ExpiresAt ?? now.AddHours(policy.SessionMaxHours);
        if (refreshExpires > sessionExpires) refreshExpires = sessionExpires;
        return await db.InTransactionAsync(async () =>
        {
            // sessions created before sec.UserSession existed get their row on first refresh
            if (session is null)
                await security.InsertSessionAsync(stored.FamilyId, user.TenantId, user.Id, null, AuthMethods.Password, null, client.Ip, client.UserAgent,
                    sessionExpires, null, false);
            else await security.TouchSessionAsync(stored.FamilyId, client.Ip);
            var (plain, newHash) = tokens.CreateRefreshToken();
            var newId = await repo.InsertRefreshTokenAsync(user.TenantId, user.Id, newHash, stored.FamilyId, refreshExpires, client.Ip);
            if (!await repo.TryRevokeRefreshTokenAsync(stored.Id, "ROTATED", newId))
                throw new UnauthorizedException("Refresh token đã được sử dụng.");
            var access = tokens.CreateAccessToken(user.Id, user.TenantId, user.UserName, user.IsTenantAdmin, user.SecurityStamp, stored.FamilyId);
            return new TokenResponse(access.Token, access.ExpiresAt, plain, refreshExpires);
        });
    }

    public async Task LogoutAsync(string? refreshToken, Guid? sessionId, long? userId)
    {
        if (!string.IsNullOrWhiteSpace(refreshToken))
        {
            var stored = await repo.FindRefreshTokenAsync(tokens.HashRefreshToken(refreshToken));
            if (stored is not null)
            {
                await repo.RevokeFamilyAsync(stored.FamilyId, "LOGOUT");
                await issuer.RevokeAsync(stored.UserId, "LOGOUT", only: stored.FamilyId);
                return;
            }
        }
        if (sessionId is not null && userId is not null) await issuer.RevokeAsync(userId.Value, "LOGOUT", only: sessionId);
    }

    public async Task<MeResponse> MeAsync(long userId, Guid? sessionId)
    {
        var me = await repo.GetMeAsync(userId) ?? throw new UnauthorizedException();
        var session = sessionId is null ? null : await security.FindSessionAsync(sessionId.Value);
        return me with { MfaEnrollRequired = session?.MfaEnrollRequired == true };
    }

    public async Task ChangePasswordAsync(long userId, ChangePasswordRequest req, ClientInfo client)
    {
        var user = await repo.FindByIdAsync(userId) ?? throw new UnauthorizedException();
        if (!hasher.Verify(req.CurrentPassword, user.PasswordHash))
        {
            await failures.RecordAsync(user, "CHANGE_PASSWORD_BAD_CURRENT", client, "CHANGE_PASSWORD_FAILED");
            throw ValidationException.For("currentPassword", "Mật khẩu hiện tại không đúng.");
        }
        var policy = await policies.GetAsync(user.TenantId);
        PasswordPolicy.Validate(req.NewPassword, "newPassword", policy.PasswordMinLength);
        await db.InTransactionAsync(async () =>
        {
            await repo.UpdatePasswordAsync(userId, hasher.Hash(req.NewPassword));
            await repo.RevokeAllForUserAsync(userId, "PASSWORD_CHANGED");
            await audit.WriteAsync("CHANGE_PASSWORD", "core.AppUser", userId, null, null);
        });
        await issuer.RevokeAsync(userId, "PASSWORD_CHANGED");
        cache.InvalidateUser(userId);
        await events.WriteAsync(new SecurityEventEntry("PASSWORD_CHANGED", "SUCCESS", "LOW", user.TenantId, userId, client.Ip, client.UserAgent));
    }
}

public static class PasswordPolicy
{
    public static void Validate(string? password, string field = "password", int minLength = 10)
    {
        minLength = Math.Max(10, minLength);
        if (string.IsNullOrEmpty(password) || password.Length < minLength || !password.Any(char.IsUpper) || !password.Any(char.IsLower)
            || !password.Any(char.IsDigit) || password.All(char.IsLetterOrDigit))
            throw ValidationException.For(field, $"Mật khẩu tối thiểu {minLength} ký tự, gồm chữ hoa, chữ thường, chữ số và ký tự đặc biệt.");
    }
}

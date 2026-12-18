using Conbase.Application.Abstractions;
using Conbase.Application.Auth;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Identity;

/// <summary>Forgot / reset password. The answer never reveals whether an account exists; the link carries a one-time token in the URL fragment
/// (not sent to servers or logged by proxies), stored only as a hash.</summary>
public sealed class PasswordResetService(
    ISecurityRepository repo, IAuthRepository auth, IPasswordHasher hasher, IClock clock, IdentityOptions options, SecurityPolicyService policies,
    SecurityEvents events, ISecurityMailer mailer, SessionIssuer issuer, ISessionStateCache cache, IDbSession db)
{
    public async Task ForgotAsync(ForgotPasswordRequest req, ClientInfo client)
    {
        if (string.IsNullOrWhiteSpace(req.TenantCode)) throw new ValidationException(Conbase.Application.Auth.TenantSiteResolver.NoEnterprise);
        if (string.IsNullOrWhiteSpace(req.UserNameOrEmail)) throw new ValidationException("Vui lòng nhập tên đăng nhập hoặc e-mail.");
        var user = await auth.FindForLoginAsync(req.TenantCode.Trim(), req.UserNameOrEmail.Trim());
        if (user is null || user.Status != "ACTIVE" || user.IsLocked || user.TenantStatus != "ACTIVE") return;
        var contact = await repo.ContactAsync(user.Id);
        string? reason = null;
        if (string.IsNullOrWhiteSpace(contact?.Email)) reason = "no e-mail on account";
        else if (!mailer.Configured || string.IsNullOrWhiteSpace(options.AppUrl)) reason = "mailer or Security:Identity:AppUrl not configured";
        else if (await repo.CountRecentChallengesAsync(user.Id, ChallengePurpose.PasswordReset, clock.UtcNow.AddHours(-1)) >= options.PasswordResetPerHour)
            reason = "rate limited";
        if (reason is not null)
        {
            await events.WriteAsync(new SecurityEventEntry("PASSWORD_RESET_SKIPPED", "BLOCKED", "LOW", user.TenantId, user.Id, client.Ip, client.UserAgent, Detail: reason));
            return;
        }
        var token = Secrets.NewToken(32);
        await repo.InsertChallengeAsync(user.TenantId, user.Id, ChallengePurpose.PasswordReset, Secrets.Hash(token), null, null, client.Ip,
            clock.UtcNow.AddMinutes(options.PasswordResetMinutes));
        await mailer.SendAsync(contact!.Email!, "Đặt lại mật khẩu CONBASE",
            $"Xin chào {contact.FullName},\n\nCó yêu cầu đặt lại mật khẩu cho tài khoản {contact.UserName} ({contact.TenantCode}). " +
            $"Mở liên kết sau trong {options.PasswordResetMinutes} phút (chỉ dùng được một lần):\n\n{options.AppUrl!.TrimEnd('/')}/reset-password#t={token}\n\n" +
            "Nếu bạn không yêu cầu, hãy bỏ qua e-mail này; mật khẩu hiện tại vẫn giữ nguyên.");
        await events.WriteAsync(new SecurityEventEntry("PASSWORD_RESET_REQUESTED", "SUCCESS", "LOW", user.TenantId, user.Id, client.Ip, client.UserAgent));
    }

    public async Task ResetAsync(ResetPasswordRequest req, ClientInfo client)
    {
        const string invalid = "Liên kết đặt lại mật khẩu không hợp lệ hoặc đã hết hạn.";
        if (string.IsNullOrWhiteSpace(req.Token) || req.Token.Length > 100) throw ValidationException.For("token", invalid);
        var ch = await repo.AttemptChallengeAsync(Secrets.Hash(req.Token), ChallengePurpose.PasswordReset, 5) ?? throw ValidationException.For("token", invalid);
        var user = await auth.FindByIdAsync(ch.UserId!.Value);
        if (user is null || user.Status != "ACTIVE" || user.IsLocked || user.TenantStatus != "ACTIVE") throw ValidationException.For("token", invalid);
        var policy = await policies.GetAsync(user.TenantId);
        PasswordPolicy.Validate(req.NewPassword, "newPassword", policy.PasswordMinLength);
        if (!await repo.ConsumeChallengeAsync(ch.Id)) throw ValidationException.For("token", invalid);
        await db.InTransactionAsync(async () =>
        {
            await repo.ResetPasswordAsync(user.Id, hasher.Hash(req.NewPassword));
            await auth.RevokeAllForUserAsync(user.Id, "PASSWORD_RESET");
            await repo.ConsumeOpenChallengesAsync(user.Id, ChallengePurpose.PasswordReset);
        });
        await issuer.RevokeAsync(user.Id, "PASSWORD_RESET");
        cache.InvalidateUser(user.Id);
        var id = await events.WriteAsync(new SecurityEventEntry("PASSWORD_RESET", "SUCCESS", "MEDIUM", user.TenantId, user.Id, client.Ip, client.UserAgent));
        await events.AlertAsync(user.TenantId, user.Id, "PASSWORD_RESET", "LOW", "Mật khẩu đã được đặt lại",
            "Tất cả phiên đăng nhập cũ đã bị thu hồi. Nếu không phải bạn, hãy liên hệ quản trị viên ngay.", id, $"PWD_RESET:{user.Id}:{clock.UtcNow:yyyyMMddHHmmss}");
    }
}

/// <summary>Security Center (Cài đặt → Bảo mật) and the tenant security policy screen (Quản trị doanh nghiệp → Chính sách bảo mật).</summary>
public sealed class SecurityCenterService(
    ISecurityRepository repo, ICurrentUser me, IClock clock, SecurityPolicyService policies, SessionIssuer issuer, StepUpGuard stepUp,
    SecurityEvents events, IAuthorizationService authz, IAuditService audit, ISessionStateCache cache, ISecurityMailer mailer)
{
    public async Task<SecurityOverview> OverviewAsync()
    {
        var session = me.SessionId is { } sid ? await repo.FindSessionAsync(sid) : null;
        var policy = await policies.GetAsync(me.TenantId);
        var mfa = await repo.GetMfaAsync(me.UserId);
        var contact = await repo.ContactAsync(me.UserId);
        var passkeys = await repo.ActivePasskeysAsync(me.UserId);
        var sessions = await repo.ListSessionsAsync(me.UserId, me.SessionId);
        var devices = await repo.ListDevicesAsync(me.UserId, session?.DeviceId);
        return new SecurityOverview(
            mfa?.TotpEnabledAt is not null, mfa?.EmailOtpEnabled == true, policy.EmailOtpEnabled && mailer.Configured && !string.IsNullOrWhiteSpace(contact?.Email),
            passkeys.Count, await repo.RecoveryRemainingAsync(me.UserId), await policies.MfaRequiredAsync(policy, me.UserId, me.IsTenantAdmin),
            session?.MfaEnrollRequired == true, sessions.Count, devices.Count, await repo.OpenAlertsForUserAsync(me.UserId), policy.QrLoginEnabled,
            policy.PasskeyEnabled, MfaService.MaskEmail(contact?.Email), session?.StepUpUntil > clock.UtcNow ? session.StepUpUntil : null);
    }

    public Task<IReadOnlyList<SessionView>> SessionsAsync() => repo.ListSessionsAsync(me.UserId, me.SessionId);

    public async Task RevokeSessionAsync(Guid sessionId)
    {
        // scoped to the caller's own sessions: another user's session id simply matches nothing
        if (await issuer.RevokeAsync(me.UserId, "USER_REVOKED", only: sessionId) == 0) throw new NotFoundException("Phiên đăng nhập", sessionId);
        await Event("SESSION_REVOKED", "LOW", $"session:{sessionId:N}");
    }

    public async Task<int> RevokeOtherSessionsAsync()
    {
        var n = await issuer.RevokeAsync(me.UserId, "USER_REVOKED_OTHERS", except: me.SessionId ?? Guid.Empty);
        await Event("SESSIONS_REVOKED_OTHERS", "LOW", $"count:{n}");
        return n;
    }

    public async Task<IReadOnlyList<DeviceView>> DevicesAsync()
    {
        var session = me.SessionId is { } sid ? await repo.FindSessionAsync(sid) : null;
        return await repo.ListDevicesAsync(me.UserId, session?.DeviceId);
    }

    public async Task RevokeDeviceAsync(long deviceId)
    {
        if (!await repo.SetDeviceRevokedAsync(me.UserId, deviceId)) throw new NotFoundException("Thiết bị", deviceId);
        await issuer.RevokeAsync(me.UserId, "DEVICE_REVOKED", deviceId: deviceId);
        await Event("DEVICE_REVOKED", "LOW", $"device:{deviceId}");
    }

    public async Task UntrustDeviceAsync(long deviceId)
    {
        if (!await repo.UntrustDeviceAsync(me.UserId, deviceId)) throw new NotFoundException("Thiết bị", deviceId);
        await Event("DEVICE_UNTRUSTED", "INFO", $"device:{deviceId}");
    }

    public Task<IReadOnlyList<LoginHistoryItem>> LoginHistoryAsync() => repo.LoginHistoryAsync(me.UserId, 100);
    public Task<IReadOnlyList<SecurityEventView>> EventsAsync() => repo.EventsForUserAsync(me.UserId, 100);
    public Task<IReadOnlyList<AlertView>> AlertsAsync() => repo.AlertsForUserAsync(me.UserId, 50);

    // ---------------------------------------------------------------- tenant administration

    public async Task<TenantSecurityPolicy> GetPolicyAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Security.PolicyManage);
        return await policies.GetAsync(me.TenantId);
    }

    public async Task<TenantSecurityPolicy> SavePolicyAsync(TenantSecurityPolicy input)
    {
        await authz.EnsurePermissionAsync(Permissions.Security.PolicyManage);
        await stepUp.EnsureAsync();
        input.TenantId = me.TenantId; // the tenant comes from the signed-in identity, never from the request body
        input.MfaMode = (input.MfaMode ?? "").Trim().ToUpperInvariant();
        input.IpAllowlist = string.IsNullOrWhiteSpace(input.IpAllowlist) ? null : input.IpAllowlist.Trim();
        SecurityPolicyService.Validate(input);
        if (!IpRules.Allowed(input.IpAllowlist, me.IpAddress))
            throw ValidationException.For("ipAllowlist", $"Danh sách phải bao gồm địa chỉ IP hiện tại của bạn ({me.IpAddress ?? "không xác định"}) để tránh tự khóa quyền truy cập.");
        var before = await policies.GetAsync(me.TenantId);
        await repo.SavePolicyAsync(input, me.UserId);
        await audit.WriteAsync("SECURITY_POLICY_UPDATE", "sec.TenantPolicy", me.TenantId, before, input);
        await Event("SECURITY_POLICY_CHANGED", "MEDIUM", "sec.TenantPolicy");
        return await policies.GetAsync(me.TenantId);
    }

    public async Task<IReadOnlyList<UserMfaStatus>> UsersMfaAsync(string? search)
    {
        if (!await authz.HasPermissionAsync(Permissions.Security.IncidentManage)) await authz.EnsurePermissionAsync(Permissions.Security.PolicyManage);
        return await repo.UsersMfaAsync(me.TenantId, string.IsNullOrWhiteSpace(search) ? null : search.Trim(), 500);
    }

    /// <summary>Help-desk reset for a user who lost every second factor: clears TOTP, e-mail OTP, passkeys and recovery codes and ends their sessions.
    /// The user must enrol again at the next sign-in if the policy requires it.</summary>
    public async Task AdminResetMfaAsync(long userId)
    {
        var target = await AdminTargetAsync(userId);
        await stepUp.EnsureAsync();
        await repo.ResetMfaAsync(target.Id);
        await issuer.RevokeAsync(target.Id, "ADMIN_MFA_RESET");
        await audit.WriteAsync("ADMIN_MFA_RESET", "core.AppUser", target.Id, null, null);
        var id = await events.WriteAsync(new SecurityEventEntry("ADMIN_MFA_RESET", "SUCCESS", "HIGH", me.TenantId, target.Id, me.IpAddress,
            SessionId: me.SessionId, Resource: $"user:{target.Id}", Detail: $"by user {me.UserId}"));
        await events.AlertAsync(me.TenantId, target.Id, "ADMIN_MFA_RESET", "MEDIUM", "Quản trị viên đã đặt lại xác thực hai lớp của bạn",
            "Mọi phiên đăng nhập đã bị thu hồi. Hãy đăng nhập và thiết lập lại xác thực hai lớp.", id, $"MFA_RESET:{target.Id}:{clock.UtcNow:yyyyMMddHHmmss}");
    }

    public async Task<int> AdminRevokeSessionsAsync(long userId)
    {
        var target = await AdminTargetAsync(userId);
        var n = await issuer.RevokeAsync(target.Id, "ADMIN_REVOKED");
        cache.InvalidateUser(target.Id);
        await audit.WriteAsync("ADMIN_REVOKE_SESSIONS", "core.AppUser", target.Id, null, new { count = n });
        await events.WriteAsync(new SecurityEventEntry("ADMIN_SESSIONS_REVOKED", "SUCCESS", "MEDIUM", me.TenantId, target.Id, me.IpAddress,
            SessionId: me.SessionId, Resource: $"user:{target.Id}", Detail: $"count:{n}; by user {me.UserId}"));
        return n;
    }

    private async Task<UserContact> AdminTargetAsync(long userId)
    {
        await authz.EnsurePermissionAsync(Permissions.Security.IncidentManage);
        var target = await repo.FindUserInTenantAsync(me.TenantId, userId) ?? throw new NotFoundException("Người dùng", userId);
        if (target.Id == me.UserId) throw new BusinessRuleException("SELF_NOT_ALLOWED", "Không thể dùng chức năng quản trị cho chính tài khoản của bạn. Hãy dùng Cài đặt → Bảo mật.");
        if (target.IsTenantAdmin && !me.IsTenantAdmin) throw new ForbiddenException("Chỉ quản trị viên doanh nghiệp mới được thao tác trên tài khoản quản trị.");
        return target;
    }

    private Task<long> Event(string type, string risk, string? resource) =>
        events.WriteAsync(new SecurityEventEntry(type, "SUCCESS", risk, me.TenantId, me.UserId, me.IpAddress, SessionId: me.SessionId, Resource: resource));
}

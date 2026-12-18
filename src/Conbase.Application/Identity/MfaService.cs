using System.Text.Json;
using Conbase.Application.Abstractions;
using Conbase.Application.Ai;
using Conbase.Application.Auth;
using Conbase.Shared;

namespace Conbase.Application.Identity;

/// <summary>Failed sign-in bookkeeping shared by password, second factor, passkey and step-up: temporary lockout only (never permanent).</summary>
public sealed class LoginFailures(IAuthRepository auth, IClock clock, AuthOptions options, SecurityEvents events, SecurityDetector detector)
{
    public const string GenericError = "Thông tin đăng nhập không chính xác.";

    public async Task RecordAsync(LoginUser user, string reason, ClientInfo client, string eventType = "LOGIN_FAILED")
    {
        var now = clock.UtcNow;
        var failed = user.FailedLoginCount + 1;
        DateTime? lockout = failed >= options.MaxFailedAttempts ? now.AddMinutes(options.LockoutMinutes) : null;
        await auth.RecordFailedLoginAsync(user.Id, lockout is null ? failed : 0, lockout);
        await auth.WriteLoginLogAsync(user.TenantId, user.Id, user.UserName, false, reason, client.Ip, client.UserAgent);
        var id = await events.WriteAsync(new SecurityEventEntry(eventType, "FAILURE", lockout is null ? "LOW" : "MEDIUM", user.TenantId, user.Id,
            client.Ip, client.UserAgent, Detail: reason));
        if (lockout is not null)
            await events.AlertAsync(user.TenantId, user.Id, "ACCOUNT_LOCKED", "MEDIUM", "Tài khoản bị tạm khóa do xác thực sai nhiều lần",
                $"Tạm khóa {options.LockoutMinutes} phút từ {now:dd/MM/yyyy HH:mm} UTC (IP {client.Ip ?? "không rõ"}).", id, $"LOCKED:{user.Id}:{now:yyyyMMddHHmm}");
        await detector.AfterSignInFailureAsync(user.TenantId, client.Ip);
    }

    /// <summary>Account must be active and not inside a lockout window. Callers that have not verified a secret get the generic message.</summary>
    public void EnsureCanSignIn(LoginUser? user, bool secretVerified = false)
    {
        if (user is null) throw new UnauthorizedException(GenericError);
        if (user.TenantStatus != "ACTIVE" || user.Status != "ACTIVE" || user.IsLocked)
            throw new UnauthorizedException(secretVerified ? "Tài khoản đã bị khóa hoặc ngừng hoạt động." : GenericError);
        if (user.LockoutEndAt is { } end && end > clock.UtcNow)
            throw new UnauthorizedException(secretVerified
                ? $"Tài khoản tạm khóa do xác thực sai nhiều lần. Thử lại sau {Math.Ceiling((end - clock.UtcNow).TotalMinutes)} phút."
                : GenericError);
    }
}

internal sealed record LoginChallengePayload(string Auth, string[] Methods, string? WebAuthn)
{
    public static LoginChallengePayload Parse(string? json) =>
        (json is null ? null : JsonSerializer.Deserialize<LoginChallengePayload>(json)) ?? new LoginChallengePayload(AuthMethods.Password, [], null);
}

/// <summary>Second factor at sign-in, self-service enrolment (TOTP, e-mail OTP, recovery codes) and step-up re-authentication.</summary>
public sealed class MfaService(
    ISecurityRepository repo, IAuthRepository auth, IPasswordHasher hasher, ISecretProtector protector, IClock clock, IdentityOptions options,
    SecurityPolicyService policies, SessionIssuer issuer, SecurityEvents events, LoginFailures failures, ISecurityMailer mailer, ICurrentUser me,
    StepUpGuard stepUp, PasskeyService passkeys, ISessionStateCache cache, INotificationService notifications, WebAuthnOptions webAuthn)
{
    private const string BadCode = "Mã xác minh không đúng hoặc đã hết hạn.";

    // ================================================================ sign-in

    /// <summary>After the first factor succeeded: decide between issuing the session, asking for a second factor, or issuing a session that must
    /// enrol a second factor before it can do anything else.</summary>
    public async Task<AuthOutcome> ContinueAsync(LoginUser user, string authMethod, ClientInfo client)
    {
        var policy = await policies.GetAsync(user.TenantId);
        if (!SessionIssuer.ValidDeviceKey(client.DeviceKey)) client = client with { DeviceKey = Secrets.NewToken(32) };
        var mfa = await repo.GetMfaAsync(user.Id);
        var contact = await repo.ContactAsync(user.Id);
        var hasPasskey = policy.PasskeyEnabled && webAuthn.Configured && (await repo.ActivePasskeysAsync(user.Id)).Count > 0;
        var emailUsable = policy.EmailOtpEnabled && mailer.Configured && !string.IsNullOrWhiteSpace(contact?.Email);
        var enrolled = mfa?.TotpEnabledAt is not null || hasPasskey || (mfa?.EmailOtpEnabled == true && policy.EmailOtpEnabled);

        var methods = new List<string>();
        if (mfa?.TotpEnabledAt is not null) methods.Add(MfaMethods.Totp);
        if (hasPasskey) methods.Add(MfaMethods.Passkey);
        if (mfa?.EmailOtpEnabled == true && emailUsable) methods.Add(MfaMethods.Email);

        var device = await issuer.FindDeviceAsync(user.Id, client.DeviceKey);
        if (enrolled)
        {
            if (device is { RevokedAt: null, TrustedUntil: { } t } && t > clock.UtcNow && policy.TrustedDeviceDays > 0)
                return await issuer.IssueAsync(user, authMethod, MfaMethods.TrustedDevice, client, false, false);
            if (await repo.RecoveryRemainingAsync(user.Id) > 0) methods.Add(MfaMethods.Recovery);
            if (methods.Count == 0)
                throw new BusinessRuleException("MFA_UNAVAILABLE", "Không có phương thức xác thực hai lớp khả dụng. Vui lòng liên hệ quản trị viên để đặt lại.");
            return await ChallengeAsync(user, authMethod, methods, client, contact, sendEmailNow: false);
        }
        if (await policies.MfaRequiredAsync(policy, user.Id, user.IsTenantAdmin))
            return await issuer.IssueAsync(user, authMethod, null, client, enrollRequired: true, rememberDevice: false);
        if (policy.MfaOnNewDevice && device is null or { RevokedAt: not null } && emailUsable && await repo.CountDevicesAsync(user.Id) > 0)
            return await ChallengeAsync(user, authMethod, [MfaMethods.Email], client, contact, sendEmailNow: true);
        return await issuer.IssueAsync(user, authMethod, null, client, false, false);
    }

    private async Task<AuthOutcome> ChallengeAsync(LoginUser user, string authMethod, List<string> methods, ClientInfo client, UserContact? contact, bool sendEmailNow)
    {
        var token = Secrets.NewToken(32);
        var webAuthn = methods.Contains(MfaMethods.Passkey) ? Base64Url.Encode(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)) : null;
        var payload = JsonSerializer.Serialize(new LoginChallengePayload(authMethod, [.. methods], webAuthn));
        await repo.InsertChallengeAsync(user.TenantId, user.Id, ChallengePurpose.MfaLogin, Secrets.Hash(token), null, payload, client.Ip,
            clock.UtcNow.AddMinutes(options.MfaChallengeMinutes));
        await events.WriteAsync(new SecurityEventEntry("MFA_CHALLENGE", "SUCCESS", "INFO", user.TenantId, user.Id, client.Ip, client.UserAgent,
            Resource: authMethod, Detail: string.Join(",", methods)));
        if (sendEmailNow) await SendLoginEmailAsync(new MfaTokenRequest(token), client);
        var hint = methods.Contains(MfaMethods.Email) ? MaskEmail(contact?.Email) : null;
        return new AuthOutcome(new LoginResponse(null, null, null, null, MfaRequired: true, MfaToken: token, MfaMethods: methods, EmailHint: hint), client.DeviceKey);
    }

    public async Task SendLoginEmailAsync(MfaTokenRequest req, ClientInfo client)
    {
        if (string.IsNullOrWhiteSpace(req.MfaToken)) throw new UnauthorizedException();
        var ch = await repo.FindChallengeAsync(Secrets.Hash(req.MfaToken), ChallengePurpose.MfaLogin) ?? throw Expired();
        if (!LoginChallengePayload.Parse(ch.Payload).Methods.Contains(MfaMethods.Email))
            throw ValidationException.For("method", "Phương thức e-mail không khả dụng cho lần đăng nhập này.");
        var contact = await repo.ContactAsync(ch.UserId!.Value);
        await SendOtpAsync(ch, req.MfaToken, contact?.Email, "Mã xác minh đăng nhập CONBASE", client);
    }

    private async Task SendOtpAsync(ChallengeRow ch, string boundTo, string? email, string subject, ClientInfo client)
    {
        if (!mailer.Configured || string.IsNullOrWhiteSpace(email))
            throw new BusinessRuleException("EMAIL_UNAVAILABLE", "Hệ thống chưa cấu hình gửi e-mail hoặc tài khoản chưa có e-mail.");
        var code = Secrets.NumericCode(6);
        var now = clock.UtcNow;
        // at most N sends per challenge and one per resend interval (atomic, so parallel requests cannot bypass it)
        if (!await repo.SetChallengeOtpAsync(ch.Id, Secrets.BoundHash(boundTo, code), now.AddMinutes(options.EmailOtpMinutes), options.EmailOtpMaxSends,
                now.AddMinutes(options.EmailOtpMinutes).AddSeconds(-options.EmailOtpResendSeconds)))
            throw new BusinessRuleException("OTP_RATE_LIMITED", $"Đã gửi mã gần đây hoặc vượt số lần gửi. Vui lòng chờ {options.EmailOtpResendSeconds} giây hoặc đăng nhập lại.");
        await mailer.SendAsync(email!, subject,
            $"Mã xác minh của bạn là: {code}\n\nMã có hiệu lực {options.EmailOtpMinutes} phút và chỉ dùng được một lần. " +
            "Không chia sẻ mã này với bất kỳ ai, kể cả nhân viên hỗ trợ.\nNếu bạn không thực hiện yêu cầu này, hãy đổi mật khẩu ngay.");
        await events.WriteAsync(new SecurityEventEntry("OTP_EMAIL_SENT", "SUCCESS", "INFO", ch.TenantId, ch.UserId, client.Ip, client.UserAgent, Resource: ch.Purpose));
    }

    public async Task<WebAuthnOptionsResponse> LoginPasskeyOptionsAsync(MfaTokenRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.MfaToken)) throw new UnauthorizedException();
        var ch = await repo.FindChallengeAsync(Secrets.Hash(req.MfaToken), ChallengePurpose.MfaLogin) ?? throw Expired();
        var payload = LoginChallengePayload.Parse(ch.Payload);
        if (payload.WebAuthn is null) throw ValidationException.For("method", "Passkey không khả dụng cho lần đăng nhập này.");
        return new WebAuthnOptionsResponse(req.MfaToken, await passkeys.AssertionOptionsAsync(payload.WebAuthn, ch.UserId!.Value, requireUv: false));
    }

    public async Task<AuthOutcome> VerifyLoginAsync(MfaVerifyRequest req, ClientInfo client)
    {
        if (string.IsNullOrWhiteSpace(req.MfaToken)) throw new UnauthorizedException();
        var ch = await repo.AttemptChallengeAsync(Secrets.Hash(req.MfaToken), ChallengePurpose.MfaLogin, options.MfaMaxAttempts) ?? throw Expired();
        var payload = LoginChallengePayload.Parse(ch.Payload);
        var user = await auth.FindByIdAsync(ch.UserId!.Value);
        failures.EnsureCanSignIn(user);
        var method = (req.Method ?? "").ToUpperInvariant();
        if (!payload.Methods.Contains(method)) throw ValidationException.For("method", "Phương thức xác thực không hợp lệ cho lần đăng nhập này.");

        var ok = method switch
        {
            MfaMethods.Totp => await VerifyTotpAsync(user!.Id, req.Code),
            MfaMethods.Email => ch.OtpHash is not null && ch.OtpExpiresAt > clock.UtcNow && !string.IsNullOrWhiteSpace(req.Code)
                                && Secrets.FixedEquals(ch.OtpHash, Secrets.BoundHash(req.MfaToken, req.Code.Trim())),
            MfaMethods.Recovery => !string.IsNullOrWhiteSpace(req.Code) && await repo.UseRecoveryCodeAsync(user!.Id, RecoveryCodes.Hash(user.Id, req.Code)),
            MfaMethods.Passkey => req.Passkey is not null && payload.WebAuthn is not null
                                  && await passkeys.VerifyForUserAsync(user!.Id, req.Passkey, payload.WebAuthn, requireUv: false, client),
            _ => false,
        };
        if (!ok)
        {
            await failures.RecordAsync(user!, "MFA_FAILED", client, "MFA_FAILED");
            if (ch.Attempts >= options.MfaMaxAttempts)
                await events.AlertAsync(user!.TenantId, user.Id, "MFA_BRUTE_FORCE", "HIGH", "Nhiều lần nhập sai mã xác thực hai lớp",
                    $"Mật khẩu đúng nhưng mã xác thực sai {ch.Attempts} lần (IP {client.Ip ?? "không rõ"}). Mật khẩu có thể đã bị lộ.", null, $"MFA_BF:{user.Id}:{ch.Id}");
            throw ValidationException.For("code", BadCode);
        }
        if (!await repo.ConsumeChallengeAsync(ch.Id)) throw Expired(); // the same challenge was completed in parallel
        if (method == MfaMethods.Recovery)
        {
            var left = await repo.RecoveryRemainingAsync(user!.Id);
            await events.AlertAsync(user.TenantId, user.Id, "RECOVERY_CODE_USED", "MEDIUM", "Mã khôi phục đã được sử dụng để đăng nhập",
                $"Còn {left} mã. Nếu không phải bạn, hãy đổi mật khẩu và tạo lại mã khôi phục ngay.", null, $"RC_USED:{user.Id}:{clock.UtcNow:yyyyMMddHHmmss}");
        }
        return await issuer.IssueAsync(user!, payload.Auth, method, client, false, req.RememberDevice);
    }

    private async Task<bool> VerifyTotpAsync(long userId, string? code)
    {
        var mfa = await repo.GetMfaAsync(userId);
        if (mfa?.TotpEnabledAt is null || mfa.TotpSecretEnc is null) return false;
        var step = Totp.Verify(Base32.Decode(protector.Unprotect(mfa.TotpSecretEnc)), code, clock.UtcNow);
        // a code is accepted once: the last used time step only moves forward (replay protection, atomic)
        return step is not null && await repo.AcceptTotpStepAsync(userId, step.Value);
    }

    // ================================================================ step-up

    public async Task<DateTime> StepUpAsync(StepUpRequest req, ClientInfo client)
    {
        var session = await stepUp.CurrentSessionAsync();
        var user = await auth.FindByIdAsync(me.UserId);
        failures.EnsureCanSignIn(user, secretVerified: true);
        bool ok;
        string how;
        if (!string.IsNullOrEmpty(req.Code)) { ok = await VerifyTotpAsync(user!.Id, req.Code); how = MfaMethods.Totp; }
        else if (!string.IsNullOrEmpty(req.Password)) { ok = hasher.Verify(req.Password, user!.PasswordHash); how = "PASSWORD"; }
        else throw ValidationException.For("password", "Nhập mật khẩu hoặc mã xác thực.");
        if (!ok)
        {
            await failures.RecordAsync(user!, "STEP_UP_FAILED", client, "STEP_UP_FAILED");
            throw ValidationException.For(how == "PASSWORD" ? "password" : "code", how == "PASSWORD" ? "Mật khẩu không đúng." : BadCode);
        }
        var until = clock.UtcNow.AddMinutes(options.StepUpMinutes);
        await repo.SetStepUpAsync(session.SessionId, until, how);
        await events.WriteAsync(new SecurityEventEntry("STEP_UP", "SUCCESS", "INFO", me.TenantId, me.UserId, client.Ip, client.UserAgent, SessionId: session.SessionId, Detail: how));
        return until;
    }

    // ================================================================ self-service: TOTP

    public async Task<TotpSetupResponse> StartTotpAsync()
    {
        await stepUp.EnsureAsync();
        var contact = await repo.ContactAsync(me.UserId) ?? throw new UnauthorizedException();
        var secret = Base32.Encode(System.Security.Cryptography.RandomNumberGenerator.GetBytes(20));
        await repo.SetTotpPendingAsync(me.TenantId, me.UserId, protector.Protect(secret));
        await Event("TOTP_SETUP_STARTED", "INFO");
        // shown once; the enabled secret is never returned by any API
        return new TotpSetupResponse(secret, Totp.Uri(options.TotpIssuer, $"{contact.TenantCode}:{contact.UserName}", secret), clock.UtcNow.AddMinutes(10));
    }

    public async Task<EnrollResult> ConfirmTotpAsync(CodeRequest req)
    {
        var mfa = await repo.GetMfaAsync(me.UserId);
        if (mfa?.TotpPendingEnc is null || mfa.TotpPendingAt is null || mfa.TotpPendingAt < clock.UtcNow.AddMinutes(-10))
            throw new BusinessRuleException("TOTP_SETUP_EXPIRED", "Phiên thiết lập đã hết hạn. Vui lòng bắt đầu lại.");
        var step = Totp.Verify(Base32.Decode(protector.Unprotect(mfa.TotpPendingEnc)), req.Code, clock.UtcNow);
        if (step is null || !await repo.EnableTotpAsync(me.UserId, mfa.TotpPendingEnc, step.Value))
            throw ValidationException.For("code", BadCode);
        var codes = await EnsureRecoveryCodesAsync();
        await EnrolledAsync(MfaMethods.Totp, "Đã bật xác thực hai lớp bằng ứng dụng (TOTP)");
        return new EnrollResult(true, codes);
    }

    public async Task DisableTotpAsync()
    {
        await stepUp.EnsureAsync();
        await EnsureNotLastFactorAsync(MfaMethods.Totp);
        await repo.DisableTotpAsync(me.UserId);
        await ChangedAsync("TOTP_DISABLED", "Đã tắt xác thực hai lớp bằng ứng dụng (TOTP)");
    }

    // ================================================================ self-service: e-mail OTP

    public async Task<string> StartEmailOtpAsync(ClientInfo client)
    {
        var session = await stepUp.CurrentSessionAsync();
        var policy = await policies.GetAsync(me.TenantId);
        if (!policy.EmailOtpEnabled) throw new BusinessRuleException("EMAIL_OTP_DISABLED", "Doanh nghiệp không cho phép xác thực qua e-mail.");
        var contact = await repo.ContactAsync(me.UserId);
        var requestId = Secrets.NewToken(32);
        var hash = Secrets.Hash(requestId);
        await repo.InsertChallengeAsync(me.TenantId, me.UserId, ChallengePurpose.EmailVerify, hash, session.SessionId, null, client.Ip, clock.UtcNow.AddMinutes(options.EmailOtpMinutes));
        var ch = await repo.FindChallengeAsync(hash, ChallengePurpose.EmailVerify) ?? throw Expired();
        await SendOtpAsync(ch, requestId, contact?.Email, "Xác nhận bật mã xác minh qua e-mail – CONBASE", client);
        return requestId;
    }

    public async Task<EnrollResult> ConfirmEmailOtpAsync(string requestId, CodeRequest req)
    {
        var session = await stepUp.CurrentSessionAsync();
        var ch = await repo.AttemptChallengeAsync(Secrets.Hash(requestId ?? ""), ChallengePurpose.EmailVerify, options.MfaMaxAttempts) ?? throw Expired();
        if (ch.UserId != me.UserId || ch.SessionId != session.SessionId) throw Expired();
        if (ch.OtpHash is null || ch.OtpExpiresAt <= clock.UtcNow || string.IsNullOrWhiteSpace(req.Code)
            || !Secrets.FixedEquals(ch.OtpHash, Secrets.BoundHash(requestId!, req.Code.Trim())))
            throw ValidationException.For("code", BadCode);
        if (!await repo.ConsumeChallengeAsync(ch.Id)) throw Expired();
        await repo.SetEmailOtpAsync(me.TenantId, me.UserId, true);
        var codes = await EnsureRecoveryCodesAsync();
        await EnrolledAsync(MfaMethods.Email, "Đã bật mã xác minh qua e-mail");
        return new EnrollResult(true, codes);
    }

    public async Task DisableEmailOtpAsync()
    {
        await stepUp.EnsureAsync();
        await EnsureNotLastFactorAsync(MfaMethods.Email);
        await repo.SetEmailOtpAsync(me.TenantId, me.UserId, false);
        await ChangedAsync("EMAIL_OTP_DISABLED", "Đã tắt mã xác minh qua e-mail");
    }

    // ================================================================ recovery codes

    public async Task<RecoveryCodesResponse> RegenerateRecoveryCodesAsync()
    {
        await stepUp.EnsureAsync();
        if (await FactorCountAsync(null) == 0)
            throw new BusinessRuleException("MFA_NOT_ENABLED", "Hãy bật ít nhất một phương thức xác thực hai lớp trước khi tạo mã khôi phục.");
        var codes = await NewRecoveryCodesAsync();
        await ChangedAsync("RECOVERY_CODES_REGENERATED", "Đã tạo lại mã khôi phục (các mã cũ không còn hiệu lực)");
        return new RecoveryCodesResponse(codes);
    }

    /// <summary>Generates the first batch when a user enrols a first factor; returns null if a usable batch already exists.</summary>
    internal async Task<IReadOnlyList<string>?> EnsureRecoveryCodesAsync() =>
        await repo.RecoveryRemainingAsync(me.UserId) > 0 ? null : await NewRecoveryCodesAsync();

    private async Task<IReadOnlyList<string>> NewRecoveryCodesAsync()
    {
        var codes = Enumerable.Range(0, RecoveryCodes.Count).Select(_ => RecoveryCodes.New()).Distinct().ToList();
        await repo.ReplaceRecoveryCodesAsync(me.TenantId, me.UserId, codes.Select(c => RecoveryCodes.Hash(me.UserId, c)).ToList());
        return codes;
    }

    // ================================================================ helpers

    internal async Task<int> FactorCountAsync(string? excluding, long? excludingPasskeyId = null)
    {
        var mfa = await repo.GetMfaAsync(me.UserId);
        var policy = await policies.GetAsync(me.TenantId);
        var n = 0;
        if (mfa?.TotpEnabledAt is not null && excluding != MfaMethods.Totp) n++;
        if (mfa?.EmailOtpEnabled == true && policy.EmailOtpEnabled && excluding != MfaMethods.Email) n++;
        if (policy.PasskeyEnabled) n += (await repo.ActivePasskeysAsync(me.UserId)).Count(p => p.Id != excludingPasskeyId);
        return n;
    }

    /// <summary>A user cannot remove the last second factor while the tenant policy requires one.</summary>
    internal async Task EnsureNotLastFactorAsync(string method, long? passkeyId = null)
    {
        var policy = await policies.GetAsync(me.TenantId);
        if (await policies.MfaRequiredAsync(policy, me.UserId, me.IsTenantAdmin) && await FactorCountAsync(method, passkeyId) == 0)
            throw new BusinessRuleException("MFA_REQUIRED_BY_POLICY",
                "Chính sách doanh nghiệp bắt buộc xác thực hai lớp: hãy thêm phương thức khác trước khi tắt phương thức cuối cùng.");
    }

    internal async Task EnrolledAsync(string method, string title)
    {
        foreach (var sid in await repo.ClearEnrollRequiredAsync(me.UserId)) cache.InvalidateSession(sid);
        await ChangedAsync($"MFA_ENROLLED_{method}", title);
    }

    internal async Task ChangedAsync(string eventType, string title)
    {
        await Event(eventType, "LOW");
        await notifications.NotifyAsync(me.TenantId, [me.UserId], "SECURITY", title,
            "Nếu không phải bạn thực hiện, hãy đổi mật khẩu và thu hồi các phiên đăng nhập trong Cài đặt → Bảo mật.", null, null);
    }

    private Task<long> Event(string type, string risk) =>
        events.WriteAsync(new SecurityEventEntry(type, "SUCCESS", risk, me.TenantId, me.UserId, me.IpAddress, SessionId: me.SessionId));

    private static UnauthorizedException Expired() => new("Phiên xác minh đã hết hạn hoặc không hợp lệ. Vui lòng thực hiện lại.");

    public static string? MaskEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email) || email.IndexOf('@') is var at && at < 1) return null;
        return email[0] + new string('•', Math.Max(1, at - 1)) + email[at..];
    }
}

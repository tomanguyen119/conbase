using System.Net;
using System.Net.Http.Json;
using Conbase.Application.Admin;
using Conbase.Application.Identity;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;
using static Conbase.Tests.Integration.IdentityKit;

namespace Conbase.Tests.Integration;

/// <summary>Phase 2 identity: MFA (TOTP, e-mail OTP, recovery codes), step-up, sessions, devices, policy, password reset, tenant isolation.</summary>
[Collection("api")]
public class IdentityTests(ConbaseFactory f)
{
    private async Task<(UserDetail User, ApiClient Api)> NewUserAsync(ApiClient? admin = null)
    {
        admin ??= await f.LoginAsync();
        var user = await TestData.CreateUserAsync(f, admin, "mfa", []);
        return (user, await SignInAsync(f, "T1", user.UserName));
    }

    // ================================================================ TOTP

    [Fact]
    public async Task Totp_enrolment_shows_secret_once_and_sign_in_then_needs_a_single_use_code()
    {
        var (user, api) = await NewUserAsync();
        var (secret, recovery) = await EnableTotpAsync(api);
        Assert.Equal(RecoveryCodes.Count, recovery.Count);

        // the secret is stored encrypted and never returned again
        var stored = await ScalarAsync<string>(f, "SELECT TotpSecretEnc FROM sec.UserMfa WHERE UserId = @Id", new { user.Id });
        Assert.DoesNotContain(secret, stored);
        var overview = await api.GetAsync<OverviewDto>("/api/security/me/overview");
        Assert.True(overview.Data!.TotpEnabled);
        Assert.DoesNotContain(secret, overview.Body);

        // password alone is no longer enough: a challenge, no tokens
        var desktop = new ApiClient(f.CreateClient());
        var first = await desktop.OkAsync(PasswordLoginAsync(desktop, "T1", user.UserName));
        Assert.True(first.MfaRequired);
        Assert.Null(first.AccessToken);
        Assert.Null(first.RefreshToken);
        Assert.Contains(MfaMethods.Totp, first.MfaMethods!);
        Assert.Contains(MfaMethods.Recovery, first.MfaMethods!);

        // the code accepted at enrolment cannot be replayed
        var lastStep = (await LastTotpStepAsync(f, user.Id))!.Value;
        var replay = await desktop.PostAsync<LoginResponse>("/api/auth/mfa/verify",
            new { mfaToken = first.MfaToken, method = "TOTP", code = Totp.Code(Base32.Decode(secret), lastStep) });
        Assert.Equal(HttpStatusCode.BadRequest, replay.Status);

        var code = await FreshTotpAsync(f, user.Id, secret);
        var ok = await desktop.OkAsync(desktop.PostAsync<LoginResponse>("/api/auth/mfa/verify", new { mfaToken = first.MfaToken, method = "TOTP", code }));
        Use(desktop, ok);
        Assert.Equal(HttpStatusCode.OK, (await desktop.GetAsync<object>("/api/auth/me")).Status);

        // the challenge is single use, and so is the code
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await desktop.PostAsync<LoginResponse>("/api/auth/mfa/verify", new { mfaToken = first.MfaToken, method = "TOTP", code })).Status);
        var second = await desktop.OkAsync(PasswordLoginAsync(desktop, "T1", user.UserName));
        Assert.Equal(HttpStatusCode.BadRequest,
            (await desktop.PostAsync<LoginResponse>("/api/auth/mfa/verify", new { mfaToken = second.MfaToken, method = "TOTP", code })).Status);
        Assert.Equal("MFA", await ScalarAsync<string>(f,
            "SELECT TOP 1 'MFA' FROM sec.UserSession WHERE UserId = @Id AND MfaMethod = N'TOTP'", new { user.Id }));
    }

    [Fact]
    public async Task Second_factor_attempts_are_limited_and_count_towards_temporary_lockout()
    {
        var (user, api) = await NewUserAsync();
        var (secret, _) = await EnableTotpAsync(api);
        var desktop = new ApiClient(f.CreateClient());
        var ch = await desktop.OkAsync(PasswordLoginAsync(desktop, "T1", user.UserName));
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.BadRequest,
                (await desktop.PostAsync<LoginResponse>("/api/auth/mfa/verify", new { mfaToken = ch.MfaToken, method = "TOTP", code = "000000" })).Status);
        // challenge exhausted: even the right code is refused now
        var late = await desktop.PostAsync<LoginResponse>("/api/auth/mfa/verify",
            new { mfaToken = ch.MfaToken, method = "TOTP", code = await FreshTotpAsync(f, user.Id, secret) });
        Assert.Equal(HttpStatusCode.Unauthorized, late.Status);
        // five failures = temporary lockout (never permanent), and an alert for the account owner
        var lockout = await ScalarAsync<DateTime?>(f, "SELECT LockoutEndAt FROM core.AppUser WHERE Id = @Id", new { user.Id });
        Assert.NotNull(lockout);
        Assert.True(lockout > DateTime.UtcNow && lockout < DateTime.UtcNow.AddMinutes(16));
        Assert.False(await ScalarAsync<bool>(f, "SELECT IsLocked FROM core.AppUser WHERE Id = @Id", new { user.Id }));
        Assert.True(await ScalarAsync<int>(f, "SELECT COUNT(*) FROM sec.SecurityAlert WHERE UserId = @Id AND AlertType IN (N'MFA_BRUTE_FORCE', N'ACCOUNT_LOCKED')",
            new { user.Id }) >= 1);
    }

    [Fact]
    public async Task Recovery_codes_are_hashed_single_use_and_regeneration_revokes_the_old_batch()
    {
        var (user, api) = await NewUserAsync();
        var (_, codes) = await EnableTotpAsync(api);
        Assert.Equal(0, await ScalarAsync<int>(f, "SELECT COUNT(*) FROM sec.RecoveryCode WHERE CodeHash = @c", new { c = codes[0] }));

        var desktop = new ApiClient(f.CreateClient());
        var ch = await desktop.OkAsync(PasswordLoginAsync(desktop, "T1", user.UserName));
        Use(desktop, await desktop.OkAsync(desktop.PostAsync<LoginResponse>("/api/auth/mfa/verify",
            new { mfaToken = ch.MfaToken, method = "RECOVERY", code = codes[0].ToLowerInvariant() })));
        Assert.Equal(1, await ScalarAsync<int>(f, "SELECT COUNT(*) FROM sec.SecurityAlert WHERE UserId = @Id AND AlertType = N'RECOVERY_CODE_USED'", new { user.Id }));

        var again = await desktop.OkAsync(PasswordLoginAsync(desktop, "T1", user.UserName));
        Assert.Equal(HttpStatusCode.BadRequest, (await desktop.PostAsync<LoginResponse>("/api/auth/mfa/verify",
            new { mfaToken = again.MfaToken, method = "RECOVERY", code = codes[0] })).Status);

        var fresh = await api.OkAsync(api.PostAsync<RecoveryCodesResponse>("/api/security/me/recovery-codes", null));
        Assert.Equal(RecoveryCodes.Count, fresh.Codes.Count);
        var third = await desktop.OkAsync(PasswordLoginAsync(desktop, "T1", user.UserName));
        Assert.Equal(HttpStatusCode.BadRequest, (await desktop.PostAsync<LoginResponse>("/api/auth/mfa/verify",
            new { mfaToken = third.MfaToken, method = "RECOVERY", code = codes[1] })).Status); // old batch revoked
        Assert.Equal(HttpStatusCode.OK, (await desktop.PostAsync<LoginResponse>("/api/auth/mfa/verify",
            new { mfaToken = third.MfaToken, method = "RECOVERY", code = fresh.Codes[0] })).Status);
    }

    [Fact]
    public async Task Sensitive_changes_need_a_recent_step_up()
    {
        var (user, api) = await NewUserAsync();
        await ExpireStepUpAsync(f, user.Id);
        var r = await api.PostAsync<TotpSetupResponse>("/api/security/me/totp/setup", null);
        Assert.Equal(HttpStatusCode.Forbidden, r.Status);
        Assert.Equal("STEP_UP_REQUIRED", r.Error!.Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PostAsync<object>("/api/security/step-up", new { password = "Wrong#Pass12345" })).Status);
        await api.OkAsync(api.PostAsync<object>("/api/security/step-up", new { password = TestData.Password }));
        await api.OkAsync(api.PostAsync<TotpSetupResponse>("/api/security/me/totp/setup", null));
        // recovery codes need an enrolled factor first
        Assert.Equal("MFA_NOT_ENABLED", (await api.PostAsync<object>("/api/security/me/recovery-codes", null)).Error!.Code);
    }

    [Fact]
    public async Task Email_otp_is_hashed_rate_limited_and_never_logged()
    {
        var (user, api) = await NewUserAsync();
        var start = await api.OkAsync(api.PostAsync<Conbase.Api.Controllers.EmailOtpStartResponse>("/api/security/me/email-otp/start", null));
        var enrolCode = OtpFrom(f.Mail.Last(user.Email)!.Value.Body);
        await api.OkAsync(api.PostAsync<EnrollResult>("/api/security/me/email-otp/confirm", new { requestId = start.RequestId, code = enrolCode }));

        var desktop = new ApiClient(f.CreateClient());
        var ch = await desktop.OkAsync(PasswordLoginAsync(desktop, "T1", user.UserName));
        Assert.Equal([MfaMethods.Email, MfaMethods.Recovery], ch.MfaMethods);
        Assert.NotNull(ch.EmailHint);
        Assert.DoesNotContain(user.Email, ch.EmailHint);
        await desktop.OkAsync(desktop.PostAsync<bool>("/api/auth/mfa/email", new { mfaToken = ch.MfaToken }));
        var code = OtpFrom(f.Mail.Last(user.Email)!.Value.Body);
        // resend is throttled
        Assert.Equal("OTP_RATE_LIMITED", (await desktop.PostAsync<bool>("/api/auth/mfa/email", new { mfaToken = ch.MfaToken })).Error!.Code);
        // only a hash is stored and no event carries the code
        Assert.Equal(0, await ScalarAsync<int>(f, "SELECT COUNT(*) FROM sec.AuthChallenge WHERE OtpHash = @code OR Payload LIKE '%' + @code + '%'", new { code }));
        Assert.Equal(0, await ScalarAsync<int>(f, "SELECT COUNT(*) FROM sec.SecurityEvent WHERE Detail LIKE '%' + @code + '%' OR Resource LIKE '%' + @code + '%'", new { code }));
        Assert.Equal(HttpStatusCode.BadRequest, (await desktop.PostAsync<LoginResponse>("/api/auth/mfa/verify",
            new { mfaToken = ch.MfaToken, method = "EMAIL", code = code == "000000" ? "111111" : "000000" })).Status);
        Use(desktop, await desktop.OkAsync(desktop.PostAsync<LoginResponse>("/api/auth/mfa/verify", new { mfaToken = ch.MfaToken, method = "EMAIL", code })));
    }

    private static string OtpFrom(string body) => System.Text.RegularExpressions.Regex.Match(body, @"\b(\d{6})\b").Groups[1].Value;

    [Fact]
    public async Task Remembered_device_skips_the_second_factor_only_on_that_browser()
    {
        var (user, api) = await NewUserAsync();
        var (secret, _) = await EnableTotpAsync(api);
        var laptop = new ApiClient(f.CreateClient()); // keeps its own cookie jar (device key)
        var ch = await laptop.OkAsync(PasswordLoginAsync(laptop, "T1", user.UserName));
        await laptop.OkAsync(laptop.PostAsync<LoginResponse>("/api/auth/mfa/verify",
            new { mfaToken = ch.MfaToken, method = "TOTP", code = await FreshTotpAsync(f, user.Id, secret), rememberDevice = true }));
        var again = await laptop.OkAsync(PasswordLoginAsync(laptop, "T1", user.UserName));
        Assert.False(again.MfaRequired);
        Assert.NotNull(again.AccessToken);
        var other = new ApiClient(f.CreateClient());
        Assert.True((await other.OkAsync(PasswordLoginAsync(other, "T1", user.UserName))).MfaRequired);
        // untrusting the device brings the second factor back
        Use(laptop, again);
        var devices = await laptop.OkAsync(laptop.GetAsync<List<DeviceView>>("/api/security/me/devices"));
        var current = devices.Single(d => d.IsCurrent);
        Assert.NotNull(current.TrustedUntil);
        await laptop.OkAsync(laptop.PostAsync<bool>($"/api/security/me/devices/{current.Id}/untrust", null));
        Assert.True((await laptop.OkAsync(PasswordLoginAsync(laptop, "T1", user.UserName))).MfaRequired);
    }

    // ================================================================ sessions & devices

    [Fact]
    public async Task Sessions_are_listed_and_revoking_one_stops_its_tokens_at_once()
    {
        var (user, phone) = await NewUserAsync();
        var laptop = await SignInAsync(f, "T1", user.UserName);
        var sessions = await phone.OkAsync(phone.GetAsync<List<SessionView>>("/api/security/me/sessions"));
        Assert.True(sessions.Count >= 2);
        Assert.Single(sessions, s => s.IsCurrent);
        Assert.Equal(2, await ScalarAsync<int>(f, "SELECT COUNT(*) FROM sec.UserDevice WHERE UserId = @Id", new { user.Id }));
        // a new device triggers an alert + notification for the account owner
        Assert.True(await ScalarAsync<int>(f, "SELECT COUNT(*) FROM sec.SecurityAlert WHERE UserId = @Id AND AlertType = N'NEW_DEVICE'", new { user.Id }) >= 1);

        var other = await phone.OkAsync(phone.PostAsync<int>("/api/security/me/sessions/revoke-others", null));
        Assert.True(other >= 1);
        Assert.Equal(HttpStatusCode.Unauthorized, (await laptop.GetAsync<object>("/api/auth/me")).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await laptop.PostAsync<Tokens>("/api/auth/refresh", new { refreshToken = laptop.Tokens!.RefreshToken })).Status);
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync<object>("/api/auth/me")).Status);

        // a session id of another user matches nothing
        var stranger = (await NewUserAsync()).Api;
        var mine = (await phone.OkAsync(phone.GetAsync<List<SessionView>>("/api/security/me/sessions"))).Single(s => s.IsCurrent);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.DeleteAsync<bool>($"/api/security/me/sessions/{mine.SessionId}")).Status);
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync<object>("/api/auth/me")).Status);

        // logout ends the session immediately, not only the refresh token
        await phone.OkAsync(phone.PostAsync<bool>("/api/auth/logout", new { refreshToken = phone.Tokens!.RefreshToken }));
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.GetAsync<object>("/api/auth/me")).Status);
    }

    [Fact]
    public async Task Web_client_keeps_the_refresh_token_in_an_http_only_cookie()
    {
        var (user, _) = await NewUserAsync();
        var http = f.CreateClient();
        http.DefaultRequestHeaders.Add("X-Conbase-Client", "web");
        var web = new ApiClient(http);
        using var res = await http.PostAsJsonAsync("/api/auth/login", new { tenantCode = "T1", userName = user.UserName, password = TestData.Password });
        var cookies = res.Headers.GetValues("Set-Cookie").ToList();
        Assert.Contains(cookies, c => c.StartsWith("cb_rt=") && c.Contains("httponly", StringComparison.OrdinalIgnoreCase)
                                      && c.Contains("samesite=strict", StringComparison.OrdinalIgnoreCase) && c.Contains("path=/api/auth"));
        Assert.Contains(cookies, c => c.StartsWith("cb_dev=") && c.Contains("httponly", StringComparison.OrdinalIgnoreCase));
        var body = await res.Content.ReadAsStringAsync();
        Assert.Contains("\"refreshToken\":null", body);
        // refresh with the cookie only
        var refreshed = await web.OkAsync(web.PostAsync<Tokens>("/api/auth/refresh", new { }));
        Assert.Equal("", refreshed.RefreshToken);
        Assert.False(string.IsNullOrEmpty(refreshed.AccessToken));
        // without the client header the cookie is ignored (a cross-site form cannot add it)
        http.DefaultRequestHeaders.Remove("X-Conbase-Client");
        Assert.Equal(HttpStatusCode.Unauthorized, (await web.PostAsync<Tokens>("/api/auth/refresh", new { })).Status);
    }

    [Fact]
    public async Task Refresh_token_reuse_raises_a_high_alert()
    {
        var (user, api) = await NewUserAsync();
        var old = api.Tokens!.RefreshToken;
        await api.OkAsync(api.PostAsync<Tokens>("/api/auth/refresh", new { refreshToken = old }));
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.PostAsync<Tokens>("/api/auth/refresh", new { refreshToken = old })).Status);
        Assert.Equal("HIGH", await ScalarAsync<string>(f, "SELECT TOP 1 Severity FROM sec.SecurityAlert WHERE UserId = @Id AND AlertType = N'TOKEN_REUSE'", new { user.Id }));
    }

    // ================================================================ export step-up (tenant policy)

    [Fact]
    public async Task Export_step_up_policy_guards_bulk_exports_only_in_its_own_tenant()
    {
        var (adminB, codeB, _) = await NewTenantAsync(f);
        var director = await TestData.CreateUserAsync(f, adminB, "exp", [("DIRECTOR", "COMPANY", null)]);
        var api = await SignInAsync(f, codeB, director.UserName);

        // off by default: exports work exactly as before, even without a recent step-up
        await ExpireStepUpAsync(f, director.Id);
        using (var ok = await api.Http.GetAsync("/api/partners/export")) Assert.Equal(HttpStatusCode.OK, ok.StatusCode);

        var p = await adminB.OkAsync(adminB.GetAsync<TenantSecurityPolicy>("/api/security/policy"));
        p.ExportRequiresStepUp = true;
        await adminB.OkAsync(adminB.PutAsync<TenantSecurityPolicy>("/api/security/policy", p));

        foreach (var url in new[] { "/api/partners/export", "/api/projects/export", "/api/reports/1/export?format=csv", "/api/studio/exports/1/download" })
        {
            using var res = await api.Http.GetAsync(url);
            Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
            Assert.Contains("STEP_UP_REQUIRED", await res.Content.ReadAsStringAsync());
        }
        var job = await api.PostAsync<object>("/api/studio/reports/1/exports", new { format = "xlsx" });
        Assert.Equal(HttpStatusCode.Forbidden, job.Status);
        Assert.Equal("STEP_UP_REQUIRED", job.Error?.Code);

        // a re-authentication (password) opens the 5-minute window again
        await api.OkAsync(api.PostAsync<object>("/api/security/step-up", new { password = TestData.Password }));
        using (var again = await api.Http.GetAsync("/api/partners/export")) Assert.Equal(HttpStatusCode.OK, again.StatusCode);

        // tenant A keeps its own policy: an A user without a recent step-up still exports
        var t1Admin = await f.LoginAsync();
        var userA = await TestData.CreateUserAsync(f, t1Admin, "expa", [("DIRECTOR", "COMPANY", null)]);
        var apiA = await SignInAsync(f, "T1", userA.UserName);
        await ExpireStepUpAsync(f, userA.Id);
        using (var a = await apiA.Http.GetAsync("/api/partners/export")) Assert.Equal(HttpStatusCode.OK, a.StatusCode);
    }

    // ================================================================ tenant policy

    [Fact]
    public async Task Required_mfa_policy_confines_the_session_until_a_factor_is_enrolled()
    {
        var (adminB, codeB, _) = await NewTenantAsync(f);
        var policy = await adminB.OkAsync(adminB.GetAsync<TenantSecurityPolicy>("/api/security/policy"));
        Assert.Equal("OPTIONAL", policy.MfaMode);
        policy.MfaMode = "REQUIRED";
        await adminB.OkAsync(adminB.PutAsync<TenantSecurityPolicy>("/api/security/policy", policy));

        var userB = await TestData.CreateUserAsync(f, adminB, "req", []);
        var api = new ApiClient(f.CreateClient());
        var login = await api.OkAsync(PasswordLoginAsync(api, codeB, userB.UserName));
        Assert.True(login.MfaEnrollRequired);
        Use(api, login);
        var blocked = await api.GetAsync<object>("/api/projects");
        Assert.Equal(HttpStatusCode.Forbidden, blocked.Status);
        Assert.Equal("MFA_ENROLLMENT_REQUIRED", blocked.Error!.Code);
        Assert.True((await api.OkAsync(api.GetAsync<Conbase.Application.Auth.MeResponse>("/api/auth/me"))).MfaEnrollRequired);
        Assert.True((await api.OkAsync(api.GetAsync<OverviewDto>("/api/security/me/overview"))).MfaRequiredByPolicy);

        await EnableTotpAsync(api);
        var after = await api.GetAsync<object>("/api/projects"); // same token: the enrolment gate is lifted (the user has no project role → plain 403)
        Assert.NotEqual("MFA_ENROLLMENT_REQUIRED", after.Error?.Code);
        Assert.Equal(HttpStatusCode.OK, (await api.GetAsync<object>("/api/notifications")).Status);
        // the last factor cannot be removed while the policy requires one
        var off = await api.DeleteAsync<bool>("/api/security/me/totp");
        Assert.Equal("MFA_REQUIRED_BY_POLICY", off.Error!.Code);
    }

    [Fact]
    public async Task Policy_is_per_tenant_and_the_tenant_comes_from_the_identity_not_the_body()
    {
        var t1Admin = await f.LoginAsync();
        var before = await t1Admin.OkAsync(t1Admin.GetAsync<TenantSecurityPolicy>("/api/security/policy"));
        var (adminB, _, tenantB) = await NewTenantAsync(f);
        var p = await adminB.OkAsync(adminB.GetAsync<TenantSecurityPolicy>("/api/security/policy"));
        Assert.Equal(tenantB, p.TenantId);
        p.TenantId = before.TenantId; // forged: tenant A
        p.SessionMaxHours = 9;
        var saved = await adminB.OkAsync(adminB.PutAsync<TenantSecurityPolicy>("/api/security/policy", p));
        Assert.Equal(tenantB, saved.TenantId);
        Assert.Equal(9, saved.SessionMaxHours);
        Assert.Equal(before.SessionMaxHours, (await t1Admin.OkAsync(t1Admin.GetAsync<TenantSecurityPolicy>("/api/security/policy"))).SessionMaxHours);

        // validation, and no permission = no access
        p.TrustedDeviceDays = 365;
        Assert.Equal(HttpStatusCode.BadRequest, (await adminB.PutAsync<TenantSecurityPolicy>("/api/security/policy", p)).Status);
        var (_, plain) = await NewUserAsync(t1Admin);
        Assert.Equal(HttpStatusCode.Forbidden, (await plain.GetAsync<TenantSecurityPolicy>("/api/security/policy")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await plain.GetAsync<object>("/api/security/users")).Status);
    }

    [Fact]
    public async Task Ip_allowlist_must_include_the_admins_address_and_blocks_other_addresses()
    {
        var (adminB, codeB, tenantB) = await NewTenantAsync(f);
        var p = await adminB.OkAsync(adminB.GetAsync<TenantSecurityPolicy>("/api/security/policy"));
        p.IpAllowlist = "203.0.113.0/24";
        var r = await adminB.PutAsync<TenantSecurityPolicy>("/api/security/policy", p);
        Assert.Equal(HttpStatusCode.BadRequest, r.Status); // would lock the admin out
        p.IpAllowlist = "not-an-ip";
        Assert.Equal(HttpStatusCode.BadRequest, (await adminB.PutAsync<TenantSecurityPolicy>("/api/security/policy", p)).Status);

        await using (var db = f.OpenDb())
            await db.ExecuteAsync("INSERT sec.TenantPolicy(TenantId, IpAllowlist) VALUES (@tenantB, N'203.0.113.0/24')", new { tenantB });
        var api = new ApiClient(f.CreateClient());
        var blocked = await PasswordLoginAsync(api, codeB, "admin", ConbaseFactory.AdminPassword);
        Assert.Equal(HttpStatusCode.Unauthorized, blocked.Status);
        Assert.Equal(1, await ScalarAsync<int>(f, "SELECT COUNT(*) FROM sec.SecurityEvent WHERE TenantId = @tenantB AND EventType = N'LOGIN_IP_BLOCKED'", new { tenantB }));
        // the existing session's refresh is refused too
        Assert.Equal(HttpStatusCode.Unauthorized, (await adminB.PostAsync<Tokens>("/api/auth/refresh", new { refreshToken = adminB.Tokens!.RefreshToken })).Status);
    }

    [Fact]
    public async Task Max_sessions_per_user_revokes_the_oldest()
    {
        var (adminB, codeB, tenantB) = await NewTenantAsync(f);
        var userB = await TestData.CreateUserAsync(f, adminB, "max", []);
        await using (var db = f.OpenDb())
            await db.ExecuteAsync("INSERT sec.TenantPolicy(TenantId, MaxSessionsPerUser) VALUES (@tenantB, 2)", new { tenantB });
        var a = await SignInAsync(f, codeB, userB.UserName);
        var b = await SignInAsync(f, codeB, userB.UserName);
        var c = await SignInAsync(f, codeB, userB.UserName);
        Assert.Equal(HttpStatusCode.Unauthorized, (await a.GetAsync<object>("/api/auth/me")).Status);
        Assert.Equal(HttpStatusCode.OK, (await b.GetAsync<object>("/api/auth/me")).Status);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync<object>("/api/auth/me")).Status);
    }

    // ================================================================ admin help-desk actions

    [Fact]
    public async Task Admin_can_reset_a_users_mfa_but_not_across_tenants_or_without_permission()
    {
        var admin = await f.LoginAsync();
        var (user, api) = await NewUserAsync(admin);
        await EnableTotpAsync(api);
        var (adminB, _, _) = await NewTenantAsync(f);
        Assert.Equal(HttpStatusCode.NotFound, (await adminB.PostAsync<bool>($"/api/security/users/{user.Id}/reset-mfa", null)).Status);
        var (_, plain) = await NewUserAsync(admin);
        Assert.Equal(HttpStatusCode.Forbidden, (await plain.PostAsync<bool>($"/api/security/users/{user.Id}/reset-mfa", null)).Status);

        await admin.OkAsync(admin.PostAsync<bool>($"/api/security/users/{user.Id}/reset-mfa", null));
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.GetAsync<object>("/api/auth/me")).Status); // sessions ended
        var again = await SignInAsync(f, "T1", user.UserName); // no second factor any more
        Assert.False((await again.OkAsync(again.GetAsync<OverviewDto>("/api/security/me/overview"))).TotpEnabled);
        Assert.Equal(1, await ScalarAsync<int>(f, "SELECT COUNT(*) FROM core.AuditLog WHERE Action = N'ADMIN_MFA_RESET' AND EntityId = CAST(@Id AS nvarchar(50))", new { user.Id }));

        // admins cannot use the help-desk path on themselves
        var me = await admin.OkAsync(admin.GetAsync<Conbase.Application.Auth.MeResponse>("/api/auth/me"));
        Assert.Equal("SELF_NOT_ALLOWED", (await admin.PostAsync<bool>($"/api/security/users/{me.UserId}/reset-mfa", null)).Error!.Code);
    }

    // ================================================================ password reset

    [Fact]
    public async Task Password_reset_is_generic_single_use_and_ends_every_session()
    {
        var (user, api) = await NewUserAsync();
        var anon = new ApiClient(f.CreateClient());
        // unknown account: same answer, nothing sent
        var before = f.Mail.Count("nobody@t1.test");
        await anon.OkAsync(anon.PostAsync<bool>("/api/auth/password/forgot", new { tenantCode = "T1", userNameOrEmail = "nobody-" + Guid.NewGuid().ToString("N") }));
        Assert.Equal(before, f.Mail.Count("nobody@t1.test"));

        await anon.OkAsync(anon.PostAsync<bool>("/api/auth/password/forgot", new { tenantCode = "T1", userNameOrEmail = user.UserName }));
        var mail = f.Mail.Last(user.Email)!.Value.Body;
        var token = System.Text.RegularExpressions.Regex.Match(mail, @"/reset-password#t=([A-Za-z0-9_\-]+)").Groups[1].Value;
        Assert.False(string.IsNullOrEmpty(token));
        Assert.StartsWith("https://conbase.test/", mail[mail.IndexOf("https://", StringComparison.Ordinal)..]);
        Assert.Equal(0, await ScalarAsync<int>(f, "SELECT COUNT(*) FROM sec.AuthChallenge WHERE TokenHash = @token", new { token }));

        Assert.Equal(HttpStatusCode.BadRequest, (await anon.PostAsync<bool>("/api/auth/password/reset", new { token, newPassword = "weak" })).Status);
        await anon.OkAsync(anon.PostAsync<bool>("/api/auth/password/reset", new { token, newPassword = "Brand#New12345" }));
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.GetAsync<object>("/api/auth/me")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await anon.PostAsync<bool>("/api/auth/password/reset", new { token, newPassword = "Other#New12345" })).Status);
        await SignInAsync(f, "T1", user.UserName, "Brand#New12345");
    }

    [Fact]
    public async Task Security_events_carry_correlation_ids_and_never_secrets()
    {
        var (user, api) = await NewUserAsync();
        var (secret, codes) = await EnableTotpAsync(api);
        await using var db = f.OpenDb();
        var rows = (await db.QueryAsync<(string? Detail, string? Resource, string? CorrelationId)>(
            "SELECT Detail, Resource, CorrelationId FROM sec.SecurityEvent WHERE UserId = @Id", new { user.Id })).ToList();
        Assert.NotEmpty(rows);
        Assert.All(rows, r => Assert.False(string.IsNullOrEmpty(r.CorrelationId)));
        foreach (var s in new[] { secret, TestData.Password, codes[0], api.Tokens!.RefreshToken })
            Assert.DoesNotContain(rows, r => (r.Detail ?? "").Contains(s) || (r.Resource ?? "").Contains(s));
    }
}

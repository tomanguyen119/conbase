using System.Net;
using Conbase.Application.Identity;
using Conbase.Tests.Infrastructure;
using Xunit;
using static Conbase.Tests.Integration.IdentityKit;

namespace Conbase.Tests.Integration;

/// <summary>Passkeys (WebAuthn) with a software authenticator: registration, passwordless sign-in, second factor and the checks that guard them.</summary>
[Collection("api")]
public class PasskeyTests(ConbaseFactory f)
{
    private async Task<(long UserId, string UserName, ApiClient Api, SoftAuthenticator Key)> RegisteredAsync(ApiClient? admin = null, string tenant = "T1")
    {
        admin ??= await f.LoginAsync();
        var user = await TestData.CreateUserAsync(f, admin, "pk", []);
        var api = await SignInAsync(f, tenant, user.UserName);
        var key = new SoftAuthenticator();
        var options = await api.OkAsync(api.PostAsync<WebAuthnOptionsDto>("/api/security/me/passkeys/options", null));
        Assert.Equal(RpId, options.PublicKey.GetProperty("rp").GetProperty("id").GetString());
        var done = await api.OkAsync(api.PostAsync<EnrollResult>("/api/security/me/passkeys", key.Register(options)));
        Assert.Equal(RecoveryCodes.Count, done.RecoveryCodes!.Count);
        return (user.Id, user.UserName, api, key);
    }

    private async Task<(ApiClient Client, WebAuthnOptionsDto Options)> LoginOptionsAsync()
    {
        var c = new ApiClient(f.CreateClient());
        return (c, await c.OkAsync(c.PostAsync<WebAuthnOptionsDto>("/api/auth/passkey/options", new { })));
    }

    [Fact]
    public async Task Passwordless_sign_in_works_once_per_challenge()
    {
        var (userId, _, api, key) = await RegisteredAsync();
        Assert.Single(await api.OkAsync(api.GetAsync<List<PasskeyView>>("/api/security/me/passkeys")));
        var (client, options) = await LoginOptionsAsync();
        Assert.Equal("required", options.PublicKey.GetProperty("userVerification").GetString());
        var assertion = key.Assert(options.RequestId, options.Challenge);
        var r = await client.OkAsync(client.PostAsync<LoginResponse>("/api/auth/passkey/login", new { assertion }));
        Use(client, r);
        Assert.Equal(userId, (await client.OkAsync(client.GetAsync<Conbase.Application.Auth.MeResponse>("/api/auth/me"))).UserId);
        Assert.Equal(1, await ScalarAsync<int>(f, "SELECT COUNT(*) FROM sec.UserSession WHERE UserId = @userId AND AuthMethod = N'PASSKEY' AND MfaMethod = N'PASSKEY'", new { userId }));
        // the same signed assertion cannot be replayed
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync<LoginResponse>("/api/auth/passkey/login", new { assertion })).Status);
        // only the COSE public key is stored (77 bytes for P-256), never key material that could sign
        Assert.Equal(77, await ScalarAsync<int>(f, "SELECT DATALENGTH(PublicKey) FROM sec.Passkey WHERE UserId = @userId", new { userId }));
    }

    [Fact]
    public async Task Assertions_without_user_verification_wrong_origin_or_cloned_counter_are_refused()
    {
        var (userId, _, _, key) = await RegisteredAsync();
        var (c1, o1) = await LoginOptionsAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await c1.PostAsync<LoginResponse>("/api/auth/passkey/login", new { assertion = key.Assert(o1.RequestId, o1.Challenge, userVerified: false) })).Status);

        var (c2, o2) = await LoginOptionsAsync();
        key.Origin = "https://evil.example";
        Assert.Equal(HttpStatusCode.Unauthorized, (await c2.PostAsync<LoginResponse>("/api/auth/passkey/login", new { assertion = key.Assert(o2.RequestId, o2.Challenge) })).Status);
        key.Origin = Origin;

        var (c3, o3) = await LoginOptionsAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await c3.PostAsync<LoginResponse>("/api/auth/passkey/login", new { assertion = key.Assert(o3.RequestId, "AAAA" + o3.Challenge[4..]) })).Status);

        // a valid sign-in, then a copy of the key replays an old counter value
        var (c4, o4) = await LoginOptionsAsync();
        await c4.OkAsync(c4.PostAsync<LoginResponse>("/api/auth/passkey/login", new { assertion = key.Assert(o4.RequestId, o4.Challenge) }));
        key.Counter -= 2;
        var (c5, o5) = await LoginOptionsAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await c5.PostAsync<LoginResponse>("/api/auth/passkey/login", new { assertion = key.Assert(o5.RequestId, o5.Challenge) })).Status);
        Assert.Equal(1, await ScalarAsync<int>(f, "SELECT COUNT(*) FROM sec.SecurityAlert WHERE UserId = @userId AND AlertType = N'PASSKEY_CLONED'", new { userId }));
    }

    [Fact]
    public async Task A_passkey_cannot_sign_in_to_another_tenant()
    {
        var (_, _, _, key) = await RegisteredAsync();
        var (_, codeB, _) = await NewTenantAsync(f);
        var (c, o) = await LoginOptionsAsync();
        var r = await c.PostAsync<LoginResponse>("/api/auth/passkey/login", new { tenantCode = codeB, assertion = key.Assert(o.RequestId, o.Challenge) });
        Assert.Equal(HttpStatusCode.Unauthorized, r.Status);
    }

    [Fact]
    public async Task Passkey_works_as_second_factor_and_removal_needs_step_up()
    {
        var (userId, userName, api, key) = await RegisteredAsync();
        var desktop = new ApiClient(f.CreateClient());
        var ch = await desktop.OkAsync(PasswordLoginAsync(desktop, "T1", userName));
        Assert.True(ch.MfaRequired);
        Assert.Contains(MfaMethods.Passkey, ch.MfaMethods!);
        var o = await desktop.OkAsync(desktop.PostAsync<WebAuthnOptionsDto>("/api/auth/mfa/passkey-options", new { mfaToken = ch.MfaToken }));
        Assert.Single(o.PublicKey.GetProperty("allowCredentials").EnumerateArray());
        Use(desktop, await desktop.OkAsync(desktop.PostAsync<LoginResponse>("/api/auth/mfa/verify",
            new { mfaToken = ch.MfaToken, method = "PASSKEY", passkey = key.Assert(o.RequestId, o.Challenge, userVerified: false) })));

        var id = (await api.OkAsync(api.GetAsync<List<PasskeyView>>("/api/security/me/passkeys"))).Single().Id;
        await ExpireStepUpAsync(f, userId);
        Assert.Equal("STEP_UP_REQUIRED", (await api.DeleteAsync<bool>($"/api/security/me/passkeys/{id}")).Error!.Code);
        await api.OkAsync(api.PostAsync<object>("/api/security/step-up", new { password = TestData.Password }));
        await api.OkAsync(api.DeleteAsync<bool>($"/api/security/me/passkeys/{id}"));
        var (c, lo) = await LoginOptionsAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.PostAsync<LoginResponse>("/api/auth/passkey/login", new { assertion = key.Assert(lo.RequestId, lo.Challenge) })).Status);
    }

    [Fact]
    public async Task Registration_challenge_is_bound_to_the_session_and_single_use()
    {
        var admin = await f.LoginAsync();
        var user = await TestData.CreateUserAsync(f, admin, "pkr", []);
        var api = await SignInAsync(f, "T1", user.UserName);
        var other = await SignInAsync(f, "T1", user.UserName); // same user, another session
        var key = new SoftAuthenticator();
        var options = await api.OkAsync(api.PostAsync<WebAuthnOptionsDto>("/api/security/me/passkeys/options", null));
        var body = key.Register(options);
        Assert.Equal(HttpStatusCode.Unauthorized, (await other.PostAsync<EnrollResult>("/api/security/me/passkeys", body)).Status);
        var (stranger, _) = (await SignInAsync(f, "T1", (await TestData.CreateUserAsync(f, admin, "pks", [])).UserName), 0);
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.PostAsync<EnrollResult>("/api/security/me/passkeys", body)).Status);
    }
}

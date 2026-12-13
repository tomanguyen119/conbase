using System.Net;
using Conbase.Application.Admin;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;

namespace Conbase.Tests.Integration;

[Collection("api")]
public class AuthTests(ConbaseFactory f)
{
    [Fact]
    public async Task Login_success_returns_tokens_and_me_has_permissions()
    {
        var api = await f.LoginAsync();
        var me = await api.OkAsync(api.GetAsync<Conbase.Application.Auth.MeResponse>("/api/auth/me"));
        Assert.True(me.IsTenantAdmin);
        Assert.Contains("prj.project.view", me.Permissions);
        Assert.Single(me.Companies);
    }

    [Fact]
    public async Task Wrong_password_is_401_and_logged()
    {
        var api = new ApiClient(f.CreateClient());
        var r = await api.PostAsync<Tokens>("/api/auth/login", new { tenantCode = "T1", userName = "admin", password = "nope" });
        Assert.Equal(HttpStatusCode.Unauthorized, r.Status);
        Assert.Equal("UNAUTHORIZED", r.Error!.Code);
        await using var db = f.OpenDb();
        Assert.True(await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.LoginLog WHERE IsSuccess = 0 AND FailureReason = 'BAD_PASSWORD'") > 0);
    }

    [Fact]
    public async Task Account_locks_after_five_failures()
    {
        var admin = await f.LoginAsync();
        var user = await TestData.CreateUserAsync(f, admin, "lockme", []);
        var anon = new ApiClient(f.CreateClient());
        for (var i = 0; i < 5; i++)
            await anon.PostAsync<Tokens>("/api/auth/login", new { tenantCode = "T1", userName = user.UserName, password = "Wrong#Pass123" });
        var r = await anon.PostAsync<Tokens>("/api/auth/login", new { tenantCode = "T1", userName = user.UserName, password = TestData.Password });
        Assert.Equal(HttpStatusCode.Unauthorized, r.Status);
        Assert.Contains("tạm khóa", r.Error!.Message);
    }

    [Fact]
    public async Task Refresh_rotates_and_reuse_revokes_the_whole_family()
    {
        var api = await f.LoginAsync();
        var first = api.Tokens!;
        var rotated = await api.OkAsync(api.PostAsync<Tokens>("/api/auth/refresh", new { refreshToken = first.RefreshToken }));
        Assert.NotEqual(first.RefreshToken, rotated.RefreshToken);

        // replaying the old token = theft signal → family revoked, the new token dies too
        var replay = await api.PostAsync<Tokens>("/api/auth/refresh", new { refreshToken = first.RefreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, replay.Status);
        var afterReuse = await api.PostAsync<Tokens>("/api/auth/refresh", new { refreshToken = rotated.RefreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, afterReuse.Status);
    }

    [Fact]
    public async Task Logout_revokes_refresh_token()
    {
        var api = await f.LoginAsync();
        await api.OkAsync(api.PostAsync<bool>("/api/auth/logout", new { refreshToken = api.Tokens!.RefreshToken }));
        var r = await api.PostAsync<Tokens>("/api/auth/refresh", new { refreshToken = api.Tokens!.RefreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, r.Status);
    }

    [Fact]
    public async Task Locking_a_user_kills_existing_access_tokens_immediately()
    {
        var admin = await f.LoginAsync();
        var user = await TestData.CreateUserAsync(f, admin, "victim", []);
        var session = await f.LoginAsync(user.UserName, TestData.Password);
        await session.OkAsync(session.GetAsync<object>("/api/auth/me"));
        await admin.OkAsync(admin.PostAsync<bool>($"/api/admin/users/{user.Id}/lock", null));
        await Task.Delay(TimeSpan.FromSeconds(16)); // security-stamp cache TTL
        var r = await session.GetAsync<object>("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, r.Status);
    }

    [Fact]
    public async Task Unauthenticated_requests_get_401_envelope()
    {
        var anon = new ApiClient(f.CreateClient());
        var r = await anon.GetAsync<object>("/api/projects");
        Assert.Equal(HttpStatusCode.Unauthorized, r.Status);
        Assert.Equal("UNAUTHORIZED", r.Error!.Code);
    }

    [Fact]
    public async Task Change_password_enforces_policy_and_revokes_sessions()
    {
        var admin = await f.LoginAsync();
        var user = await TestData.CreateUserAsync(f, admin, "pwchange", []);
        var s = await f.LoginAsync(user.UserName, TestData.Password);
        var weak = await s.PostAsync<bool>("/api/auth/change-password", new { currentPassword = TestData.Password, newPassword = "weak" });
        Assert.Equal(HttpStatusCode.BadRequest, weak.Status);
        await s.OkAsync(s.PostAsync<bool>("/api/auth/change-password", new { currentPassword = TestData.Password, newPassword = "Brand#New12345" }));
        var refresh = await s.PostAsync<Tokens>("/api/auth/refresh", new { refreshToken = s.Tokens!.RefreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.Status);
        await f.LoginAsync(user.UserName, "Brand#New12345");
    }

    [Fact]
    public async Task New_session_right_after_password_change_is_accepted_while_old_token_is_rejected()
    {
        var admin = await f.LoginAsync();
        var user = await TestData.CreateUserAsync(f, admin, "pwfresh", []);
        var old = await f.LoginAsync(user.UserName, TestData.Password);
        await old.OkAsync(old.GetAsync<Conbase.Application.Auth.MeResponse>("/api/auth/me")); // warms the security-stamp cache
        await old.OkAsync(old.PostAsync<bool>("/api/auth/change-password", new { currentPassword = TestData.Password, newPassword = "Fresh#Pass12345" }));

        var fresh = await f.LoginAsync(user.UserName, "Fresh#Pass12345");
        await fresh.OkAsync(fresh.GetAsync<Conbase.Application.Auth.MeResponse>("/api/auth/me"));
        var stale = await old.GetAsync<Conbase.Application.Auth.MeResponse>("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, stale.Status);
    }
}

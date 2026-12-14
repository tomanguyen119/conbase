using System.Net;
using Conbase.Application.Identity;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;
using static Conbase.Tests.Integration.IdentityKit;

namespace Conbase.Tests.Integration;

/// <summary>QR sign-in (desktop ↔ phone): every state and the attacks listed in the security brief.</summary>
[Collection("api")]
public class QrLoginTests(ConbaseFactory f)
{
    private async Task<(ApiClient Phone, string UserName, long UserId)> PhoneAsync(ApiClient? admin = null, string tenant = "T1")
    {
        admin ??= await f.LoginAsync();
        var user = await TestData.CreateUserAsync(f, admin, "qr", []);
        return (await SignInAsync(f, tenant, user.UserName), user.UserName, user.Id);
    }

    private async Task<(ApiClient Desktop, QrStartResponse Qr)> StartAsync(string? tenantCode = null)
    {
        var desktop = new ApiClient(f.CreateClient());
        return (desktop, await desktop.OkAsync(desktop.PostAsync<QrStartResponse>("/api/auth/qr/start", new { tenantCode })));
    }

    private static Task<ApiClient.Result<QrPollResponse>> Poll(ApiClient desktop, QrStartResponse qr) =>
        desktop.PostAsync<QrPollResponse>("/api/auth/qr/poll", new { pollSecret = qr.PollSecret });

    [Fact]
    public async Task Happy_path_issues_a_fresh_session_exactly_once()
    {
        var (phone, _, userId) = await PhoneAsync();
        var (desktop, qr) = await StartAsync("T1");
        Assert.InRange(qr.ExpiresInSeconds, 60, 120);
        Assert.InRange(qr.MatchNumber, 10, 99);
        Assert.True(qr.Code.Length >= 40 && qr.PollSecret.Length >= 40 && qr.Code != qr.PollSecret);
        // nothing secret is stored in clear
        Assert.Equal(0, await ScalarAsync<int>(f, "SELECT COUNT(*) FROM sec.QrLoginSession WHERE CodeHash = @c OR PollHash = @p", new { c = qr.Code, p = qr.PollSecret }));
        Assert.Equal("PENDING", (await desktop.OkAsync(Poll(desktop, qr))).Status);

        var scan = await phone.OkAsync(phone.PostAsync<QrScanResponse>("/api/security/qr/scan", new { code = qr.Code }));
        Assert.Equal(3, scan.NumberChoices.Count);
        Assert.Contains(qr.MatchNumber, scan.NumberChoices);
        Assert.Equal("SCANNED", (await desktop.OkAsync(Poll(desktop, qr))).Status);
        await phone.OkAsync(phone.PostAsync<bool>("/api/security/qr/approve", new { code = qr.Code, matchNumber = qr.MatchNumber }));

        var done = await desktop.OkAsync(Poll(desktop, qr));
        Assert.Equal("CONSUMED", done.Status);
        Use(desktop, done.Login!);
        var me = await desktop.OkAsync(desktop.GetAsync<Conbase.Application.Auth.MeResponse>("/api/auth/me"));
        Assert.Equal(userId, me.UserId);
        Assert.Equal(1, await ScalarAsync<int>(f, "SELECT COUNT(*) FROM sec.UserSession WHERE UserId = @userId AND AuthMethod = N'QR'", new { userId }));
        // replay: a second poll gets no tokens
        var replay = await desktop.OkAsync(Poll(desktop, qr));
        Assert.Equal("CONSUMED", replay.Status);
        Assert.Null(replay.Login);
        Assert.Equal(1, await ScalarAsync<int>(f, "SELECT COUNT(*) FROM sec.UserSession WHERE UserId = @userId AND AuthMethod = N'QR'", new { userId }));
    }

    [Fact]
    public async Task Parallel_polls_after_approval_sign_in_only_once()
    {
        var (phone, _, userId) = await PhoneAsync();
        var (desktop, qr) = await StartAsync();
        await phone.OkAsync(phone.PostAsync<QrScanResponse>("/api/security/qr/scan", new { code = qr.Code }));
        await phone.OkAsync(phone.PostAsync<bool>("/api/security/qr/approve", new { code = qr.Code, matchNumber = qr.MatchNumber }));
        var polls = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => new ApiClient(f.CreateClient())).Select(c => Poll(c, qr)));
        Assert.Equal(1, polls.Count(p => p.Data?.Login is not null));
        Assert.Equal(1, await ScalarAsync<int>(f, "SELECT COUNT(*) FROM sec.UserSession WHERE UserId = @userId AND AuthMethod = N'QR'", new { userId }));
        _ = desktop;
    }

    [Fact]
    public async Task Wrong_number_rejects_the_request_and_alerts_the_owner()
    {
        var (phone, _, userId) = await PhoneAsync();
        var (desktop, qr) = await StartAsync();
        await phone.OkAsync(phone.PostAsync<QrScanResponse>("/api/security/qr/scan", new { code = qr.Code }));
        var wrong = qr.MatchNumber == 99 ? 10 : qr.MatchNumber + 1;
        Assert.Equal("QR_MATCH_FAILED", (await phone.PostAsync<bool>("/api/security/qr/approve", new { code = qr.Code, matchNumber = wrong })).Error!.Code);
        Assert.Equal("QR_INVALID", (await phone.PostAsync<bool>("/api/security/qr/approve", new { code = qr.Code, matchNumber = qr.MatchNumber })).Error!.Code);
        Assert.Equal("REJECTED", (await desktop.OkAsync(Poll(desktop, qr))).Status);
        Assert.Equal(1, await ScalarAsync<int>(f, "SELECT COUNT(*) FROM sec.SecurityAlert WHERE UserId = @userId AND AlertType = N'QR_MATCH_FAILED'", new { userId }));
    }

    [Fact]
    public async Task Rejecting_on_the_phone_and_cancelling_on_the_desktop_end_the_request()
    {
        var (phone, _, _) = await PhoneAsync();
        var (desktop, qr) = await StartAsync();
        await phone.OkAsync(phone.PostAsync<QrScanResponse>("/api/security/qr/scan", new { code = qr.Code }));
        await phone.OkAsync(phone.PostAsync<bool>("/api/security/qr/reject", new { code = qr.Code }));
        Assert.Equal("REJECTED", (await desktop.OkAsync(Poll(desktop, qr))).Status);

        var (desktop2, qr2) = await StartAsync();
        Assert.Equal("CANCELLED", await desktop2.OkAsync(desktop2.PostAsync<string>("/api/auth/qr/cancel", new { pollSecret = qr2.PollSecret })));
        Assert.Equal("QR_INVALID", (await phone.PostAsync<QrScanResponse>("/api/security/qr/scan", new { code = qr2.Code })).Error!.Code);
    }

    [Fact]
    public async Task First_scanner_binds_the_request_and_scans_are_limited()
    {
        var (phone, _, _) = await PhoneAsync();
        var (intruder, _, _) = await PhoneAsync();
        var (_, qr) = await StartAsync();
        await phone.OkAsync(phone.PostAsync<QrScanResponse>("/api/security/qr/scan", new { code = qr.Code }));
        var other = await intruder.PostAsync<QrScanResponse>("/api/security/qr/scan", new { code = qr.Code });
        Assert.Equal(HttpStatusCode.Conflict, other.Status);
        Assert.Equal("QR_NOT_SCANNED", (await intruder.PostAsync<bool>("/api/security/qr/approve", new { code = qr.Code, matchNumber = qr.MatchNumber })).Error!.Code);
        for (var i = 1; i < 5; i++) await phone.OkAsync(phone.PostAsync<QrScanResponse>("/api/security/qr/scan", new { code = qr.Code }));
        Assert.Equal("QR_INVALID", (await phone.PostAsync<QrScanResponse>("/api/security/qr/scan", new { code = qr.Code })).Error!.Code);
    }

    [Fact]
    public async Task Approval_from_another_tenant_is_refused()
    {
        var (adminB, codeB, _) = await NewTenantAsync(f);
        var (phoneB, _, _) = await PhoneAsync(adminB, codeB);
        var (desktop, qr) = await StartAsync("T1"); // the desktop asked for tenant T1
        var r = await phoneB.PostAsync<QrScanResponse>("/api/security/qr/scan", new { code = qr.Code });
        Assert.Equal("QR_WRONG_TENANT", r.Error!.Code);
        Assert.Equal("PENDING", (await desktop.OkAsync(Poll(desktop, qr))).Status);
        // without a hint the approver's own tenant decides: a B user signs the desktop into B, never into T1
        var (desktop2, qr2) = await StartAsync();
        await phoneB.OkAsync(phoneB.PostAsync<QrScanResponse>("/api/security/qr/scan", new { code = qr2.Code }));
        await phoneB.OkAsync(phoneB.PostAsync<bool>("/api/security/qr/approve", new { code = qr2.Code, matchNumber = qr2.MatchNumber }));
        Use(desktop2, (await desktop2.OkAsync(Poll(desktop2, qr2))).Login!);
        var me = await desktop2.OkAsync(desktop2.GetAsync<Conbase.Application.Auth.MeResponse>("/api/auth/me"));
        Assert.Equal(codeB, me.TenantCode);
    }

    [Fact]
    public async Task Expired_codes_are_dead_and_unknown_inputs_reveal_nothing()
    {
        var (phone, _, _) = await PhoneAsync();
        var (desktop, qr) = await StartAsync();
        await using (var db = f.OpenDb())
            await db.ExecuteAsync("UPDATE sec.QrLoginSession SET ExpiresAt = DATEADD(SECOND, -1, sysutcdatetime()) WHERE ExpiresAt > sysutcdatetime() AND Status = N'PENDING' AND CreatedAt > DATEADD(MINUTE, -1, sysutcdatetime())");
        Assert.Equal("QR_INVALID", (await phone.PostAsync<QrScanResponse>("/api/security/qr/scan", new { code = qr.Code })).Error!.Code);
        Assert.Equal("EXPIRED", (await desktop.OkAsync(Poll(desktop, qr))).Status);

        Assert.Equal("QR_INVALID", (await phone.PostAsync<QrScanResponse>("/api/security/qr/scan", new { code = Secrets.NewToken(32) })).Error!.Code);
        Assert.Equal(HttpStatusCode.Unauthorized, (await desktop.PostAsync<QrPollResponse>("/api/auth/qr/poll", new { pollSecret = Secrets.NewToken(32) })).Status);
        // the phone side needs a signed-in account; the QR code alone signs nobody in
        var anonymous = new ApiClient(f.CreateClient());
        var (_, qr2) = await StartAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync<QrScanResponse>("/api/security/qr/scan", new { code = qr2.Code })).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync<bool>("/api/security/qr/approve", new { code = qr2.Code, matchNumber = qr2.MatchNumber })).Status);
        // the code is not a poll secret (session fixation / login CSRF: only the desktop that started can collect the session)
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync<QrPollResponse>("/api/auth/qr/poll", new { pollSecret = qr2.Code })).Status);
    }

    [Fact]
    public async Task Qr_sign_in_can_be_disabled_by_tenant_policy()
    {
        var (adminB, codeB, tenantB) = await NewTenantAsync(f);
        var (phoneB, _, _) = await PhoneAsync(adminB, codeB);
        await using (var db = f.OpenDb())
            await db.ExecuteAsync("INSERT sec.TenantPolicy(TenantId, QrLoginEnabled) VALUES (@tenantB, 0)", new { tenantB });
        var (_, qr) = await StartAsync();
        Assert.Equal("QR_DISABLED", (await phoneB.PostAsync<QrScanResponse>("/api/security/qr/scan", new { code = qr.Code })).Error!.Code);
    }
}

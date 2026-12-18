using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Conbase.Application.Auth;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// V083: each enterprise signs in on its own link – the API takes the tenant from the request's host (core.TenantHost); the user never types an
/// enterprise code. A code sent by an older client may only confirm the link's enterprise; unmapped links keep the legacy behaviour.
/// </summary>
[Collection("api")]
public class TenantLinkTests(ConbaseFactory f)
{
    private async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(HttpMethod method, string host, string path, object? body = null)
    {
        using var http = f.CreateClient();
        using var req = new HttpRequestMessage(method, path);
        req.Headers.Host = host;
        req.Headers.TryAddWithoutValidation("X-Client", "mobile"); // tokens in the body, no cookies
        if (body is not null) req.Content = JsonContent.Create(body);
        var res = await http.SendAsync(req);
        var text = await res.Content.ReadAsStringAsync();
        return (res.StatusCode, string.IsNullOrEmpty(text) ? default : JsonDocument.Parse(text).RootElement.Clone());
    }

    [Fact]
    public async Task Sign_in_takes_the_enterprise_from_the_link()
    {
        var (_, codeB, tenantB) = await IdentityKit.NewTenantAsync(f);
        var hostA = $"{TestData.Unique("a").ToLowerInvariant()}.conbase.test";
        var hostB = $"{TestData.Unique("b").ToLowerInvariant()}.conbase.test";
        await using (var db = f.OpenDb())
        {
            var tenantA = await db.ExecuteScalarAsync<long>("SELECT Id FROM core.Tenant WHERE TenantCode = N'T1'");
            await db.ExecuteAsync("INSERT core.TenantHost(TenantId, HostName) VALUES (@tenantA, @hostA), (@tenantB, @hostB)", new { tenantA, hostA, tenantB, hostB });
            // host names are stored normalised: upper case / trailing dot / bad characters are refused by the database
            await Assert.ThrowsAnyAsync<Microsoft.Data.SqlClient.SqlException>(() =>
                db.ExecuteAsync("INSERT core.TenantHost(TenantId, HostName) VALUES (@tenantA, N'UPPER.test')", new { tenantA }));
            await Assert.ThrowsAnyAsync<Microsoft.Data.SqlClient.SqlException>(() =>
                db.ExecuteAsync("INSERT core.TenantHost(TenantId, HostName) VALUES (@tenantB, @hostA)", new { tenantB, hostA })); // one link → one enterprise
        }

        // the sign-in screen learns the enterprise of its link (name only); an unknown link has none
        var site = await SendAsync(HttpMethod.Get, hostA, "/api/auth/site");
        Assert.Equal(HttpStatusCode.OK, site.Status);
        Assert.True(site.Body.GetProperty("data").GetProperty("resolved").GetBoolean());
        Assert.False((await SendAsync(HttpMethod.Get, "unknown.conbase.test", "/api/auth/site")).Body.GetProperty("data").GetProperty("resolved").GetBoolean());
        Assert.False((await SendAsync(HttpMethod.Get, "[::1]", "/api/auth/site")).Body.GetProperty("data").GetProperty("resolved").GetBoolean());

        // no enterprise code: the link decides (port and case do not matter)
        var ok = await SendAsync(HttpMethod.Post, hostA.ToUpperInvariant() + ":8443", "/api/auth/login", new { userName = "admin", password = ConbaseFactory.AdminPassword });
        Assert.Equal(HttpStatusCode.OK, ok.Status);
        Assert.False(string.IsNullOrEmpty(ok.Body.GetProperty("data").GetProperty("accessToken").GetString()));
        var okB = await SendAsync(HttpMethod.Post, hostB, "/api/auth/login", new { userName = "admin", password = ConbaseFactory.AdminPassword });
        Assert.Equal(HttpStatusCode.OK, okB.Status);

        // the same user name on another enterprise's link is that enterprise's account: a T1-only user cannot sign in on B's link
        var userA = await TestData.CreateUserAsync(f, await f.LoginAsync(), "lnk", [("VIEWER", "COMPANY", null)]);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(HttpMethod.Post, hostB, "/api/auth/login", new { userName = userA.UserName, password = TestData.Password })).Status);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Post, hostA, "/api/auth/login", new { userName = userA.UserName, password = TestData.Password })).Status);

        // a code sent by an older client may only confirm the link's enterprise
        var wrong = await SendAsync(HttpMethod.Post, hostA, "/api/auth/login", new { tenantCode = codeB, userName = "admin", password = ConbaseFactory.AdminPassword });
        Assert.Equal(HttpStatusCode.BadRequest, wrong.Status);
        Assert.Contains("thuộc doanh nghiệp khác", wrong.Body.GetRawText());
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Post, hostA, "/api/auth/login", new { tenantCode = "t1", userName = "admin", password = ConbaseFactory.AdminPassword })).Status);

        // an unmapped link: no enterprise → explained; legacy clients sending a code keep working
        var none = await SendAsync(HttpMethod.Post, "unknown.conbase.test", "/api/auth/login", new { userName = "admin", password = ConbaseFactory.AdminPassword });
        Assert.Equal(HttpStatusCode.BadRequest, none.Status);
        Assert.Contains("chưa được gán", none.Body.GetRawText());
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Post, "unknown.conbase.test", "/api/auth/login", new { tenantCode = "T1", userName = "admin", password = ConbaseFactory.AdminPassword })).Status);

        // forgotten password, passkey and QR sign-in also follow the link
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Post, hostA, "/api/auth/password/forgot", new { userNameOrEmail = "admin" })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(HttpMethod.Post, hostA, "/api/auth/password/forgot", new { tenantCode = codeB, userNameOrEmail = "admin" })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(HttpMethod.Post, "unknown.conbase.test", "/api/auth/password/forgot", new { userNameOrEmail = "admin" })).Status);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Post, hostA, "/api/auth/qr/start", new { })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(HttpMethod.Post, hostA, "/api/auth/qr/start", new { tenantCode = codeB })).Status);
        await using (var db = f.OpenDb())
            Assert.Equal("T1", await db.ExecuteScalarAsync<string>("SELECT TOP 1 TenantCode FROM sec.QrLoginSession ORDER BY Id DESC"));

        // a disabled mapping no longer resolves
        await using (var db = f.OpenDb()) await db.ExecuteAsync("UPDATE core.TenantHost SET IsActive = 0 WHERE HostName = @hostB", new { hostB });
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(HttpMethod.Post, hostB, "/api/auth/login", new { userName = "admin", password = ConbaseFactory.AdminPassword })).Status);
    }

    [Theory]
    [InlineData("ABC.Conbase.vn", "abc.conbase.vn")]
    [InlineData("abc.conbase.vn:443", "abc.conbase.vn")]
    [InlineData("abc.conbase.vn.", "abc.conbase.vn")]
    [InlineData("localhost", "localhost")]
    [InlineData("[::1]:5080", null)]
    [InlineData("abc_def.vn", null)]
    [InlineData(" ", null)]
    [InlineData(null, null)]
    public void Host_names_are_normalised(string? host, string? expected) => Assert.Equal(expected, TenantSiteResolver.NormalizeHost(host));
}

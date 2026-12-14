using System.Net;
using System.Net.Http.Headers;
using Conbase.Application.Admin;
using Conbase.Application.Ai;
using Conbase.Application.Auth;
using Conbase.Application.Documents;
using Conbase.Application.Integrations;
using Conbase.Application.Workflow;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Security Phase 1 – regression tests for the audit findings (docs/12-security.md §3): privilege escalation inside a tenant (AZ-1, AZ-2),
/// SSRF through tenant-configured URLs (NET-1..3), login enumeration (AU-1), upload content checks (FILE-1), approval delegation (AZ-4)
/// and the HTTP security headers (CFG-3). Every check is made through the public API, as an attacker would.
/// </summary>
[Collection("api")]
public class SecurityHardeningTests(ConbaseFactory f)
{
    private static async Task<long> CustomRoleAsync(ApiClient admin, params string[] permissions) =>
        (await admin.OkAsync(admin.PostAsync<RoleDetail>("/api/admin/roles", new
        {
            roleCode = TestData.Unique("SEC"), roleName = "Vai trò kiểm thử", description = (string?)null, permissions,
        }))).Id;

    /// <summary>An internal user holding exactly these permissions at the given scope.</summary>
    private async Task<(UserDetail User, ApiClient Api)> UserWithAsync(ApiClient admin, string scope, params string[] permissions)
    {
        var roleId = await CustomRoleAsync(admin, permissions);
        var user = await TestData.CreateUserAsync(f, admin, "sec", []);
        var companyId = await TestData.CompanyIdAsync(admin);
        await admin.OkAsync(admin.PostAsync<RoleAssignmentDto>($"/api/admin/users/{user.Id}/roles", new
        {
            roleId, scopeType = scope, companyId = scope == "COMPANY" ? companyId : (long?)null,
        }));
        return (user, await f.LoginAsync(user.UserName, TestData.Password));
    }

    private static object UpdateBody(UserDetail u, IReadOnlyList<long> companies) =>
        new { fullName = u.FullName, email = u.Email, phone = u.Phone, departmentId = u.DepartmentId, hrOnlineEmployeeRef = u.HrOnlineEmployeeRef, status = "ACTIVE", companyIds = companies };

    // ---------------------------------------------------------------- AZ-1
    [Fact]
    public async Task A_user_manager_cannot_take_over_the_tenant_admin_or_widen_their_own_companies()
    {
        var admin = await f.LoginAsync();
        var adminId = (await admin.OkAsync(admin.GetAsync<MeResponse>("/api/auth/me"))).UserId;
        var (mgr, api) = await UserWithAsync(admin, "TENANT", "core.user.view", "core.user.manage");
        var adminUser = await admin.OkAsync(admin.GetAsync<UserDetail>($"/api/admin/users/{adminId}"));

        Assert.Equal(HttpStatusCode.Forbidden, (await api.PostAsync<bool>($"/api/admin/users/{adminId}/reset-password", new { newPassword = "Takeover#Pass123" })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.PostAsync<bool>($"/api/admin/users/{adminId}/lock", null)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.PutAsync<UserDetail>($"/api/admin/users/{adminId}",
            UpdateBody(adminUser, adminUser.CompanyIds))).Status);
        // the admin can still sign in with the original password
        await f.LoginAsync();

        // ordinary accounts are still managed as before
        var plain = await TestData.CreateUserAsync(f, admin, "plain", []);
        await api.OkAsync(api.PostAsync<bool>($"/api/admin/users/{plain.Id}/reset-password", new { newPassword = "Reset#Pass12345" }));
        await api.OkAsync(api.PostAsync<bool>($"/api/admin/users/{plain.Id}/lock", null));

        // a manager cannot add a company to their own account
        var other = await admin.OkAsync(admin.PostAsync<CompanyDto>("/api/admin/companies", new { companyCode = TestData.Unique("SC"), companyName = "Công ty khác", baseCurrencyCode = "VND" }));
        var self = await admin.OkAsync(admin.GetAsync<UserDetail>($"/api/admin/users/{mgr.Id}"));
        Assert.Equal(HttpStatusCode.Forbidden, (await api.PutAsync<UserDetail>($"/api/admin/users/{mgr.Id}", UpdateBody(self, [.. self.CompanyIds, other.Id]))).Status);
        await api.OkAsync(api.PutAsync<UserDetail>($"/api/admin/users/{mgr.Id}", UpdateBody(self, self.CompanyIds))); // unchanged list is fine
        // …but the tenant admin can
        await admin.OkAsync(admin.PutAsync<UserDetail>($"/api/admin/users/{mgr.Id}", UpdateBody(self, [.. self.CompanyIds, other.Id])));

        // a department id is checked against the tenant and the user's companies
        var bad = await admin.PutAsync<UserDetail>($"/api/admin/users/{plain.Id}", new
        {
            fullName = plain.FullName, email = plain.Email, phone = plain.Phone, departmentId = 987654321L, hrOnlineEmployeeRef = (string?)null, status = "ACTIVE",
            companyIds = plain.CompanyIds,
        });
        Assert.Equal(HttpStatusCode.BadRequest, bad.Status);
        Assert.Contains("departmentId", bad.Body);
    }

    // ---------------------------------------------------------------- AZ-2
    [Fact]
    public async Task A_role_manager_cannot_grant_permissions_they_do_not_hold_nor_assign_roles_to_themselves()
    {
        var admin = await f.LoginAsync();
        var (mgr, api) = await UserWithAsync(admin, "TENANT", "core.role.view", "core.role.manage", "core.user.view", "prj.project.view");

        // self-assignment of any role, even a harmless one
        var viewer = await TestData.RoleIdAsync(admin, "VIEWER");
        Assert.Equal(HttpStatusCode.Forbidden, (await api.PostAsync<RoleAssignmentDto>($"/api/admin/users/{mgr.Id}/roles", new { roleId = viewer, scopeType = "TENANT" })).Status);

        // a new role with a permission the manager lacks
        Assert.Equal(HttpStatusCode.Forbidden, (await api.PostAsync<RoleDetail>("/api/admin/roles", new
        {
            roleCode = TestData.Unique("ESC"), roleName = "Leo thang", permissions = new[] { "prj.project.view", "core.user.manage" },
        })).Status);
        // adding such a permission to their own role
        var mine = (await admin.OkAsync(admin.GetAsync<UserDetail>($"/api/admin/users/{mgr.Id}"))).Roles.Single();
        var role = await admin.OkAsync(admin.GetAsync<RoleDetail>($"/api/admin/roles/{mine.RoleId}"));
        Assert.Equal(HttpStatusCode.Forbidden, (await api.PutAsync<RoleDetail>($"/api/admin/roles/{role.Id}", new
        {
            role.RoleCode, role.RoleName, role.Description, permissions = role.Permissions.Append("core.user.manage").ToArray(),
        })).Status);
        // handing a powerful system role to an accomplice
        var accomplice = await TestData.CreateUserAsync(f, admin, "acc", []);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.PostAsync<RoleAssignmentDto>($"/api/admin/users/{accomplice.Id}/roles", new
        {
            roleId = await TestData.RoleIdAsync(admin, "DIRECTOR"), scopeType = "TENANT",
        })).Status);

        // within their own permissions the manager works normally
        var sub = await api.OkAsync(api.PostAsync<RoleDetail>("/api/admin/roles", new
        {
            roleCode = TestData.Unique("SUB"), roleName = "Chỉ xem dự án", permissions = new[] { "prj.project.view" },
        }));
        await api.OkAsync(api.PostAsync<RoleAssignmentDto>($"/api/admin/users/{accomplice.Id}/roles", new { roleId = sub.Id, scopeType = "TENANT" }));

        // a role manager limited to one company cannot mint tenant-wide roles
        var (_, narrow) = await UserWithAsync(admin, "COMPANY", "core.role.view", "core.role.manage", "prj.project.view");
        Assert.Equal(HttpStatusCode.Forbidden, (await narrow.PostAsync<RoleDetail>("/api/admin/roles", new
        {
            roleCode = TestData.Unique("NAR"), roleName = "x", permissions = new[] { "prj.project.view" },
        })).Status);
    }

    [Fact]
    public async Task Permissions_of_a_deleted_role_are_not_granted()
    {
        var admin = await f.LoginAsync();
        var (user, api) = await UserWithAsync(admin, "TENANT", "core.audit.view");
        Assert.Equal(HttpStatusCode.OK, (await api.GetAsync<object>("/api/admin/audit-logs")).Status);
        await using (var db = f.OpenDb())
            await db.ExecuteAsync("""
                UPDATE r SET IsDeleted = 1 FROM core.Role r
                WHERE r.Id IN (SELECT a.RoleId FROM core.RoleAssignment a WHERE a.UserId = @Id AND a.IsDeleted = 0) AND r.IsSystem = 0
                """, new { user.Id });
        await CustomRoleAsync(admin, "prj.project.view"); // any role change invalidates the tenant's permission cache
        Assert.Equal(HttpStatusCode.Forbidden, (await api.GetAsync<object>("/api/admin/audit-logs")).Status);
    }

    // ---------------------------------------------------------------- NET-1..3
    [Theory]
    [InlineData("https://169.254.169.254/latest")]
    [InlineData("https://localhost:5080/v1")]
    [InlineData("http://localhost:11434/v1")]
    [InlineData("https://127.0.0.1/v1")]
    [InlineData("https://10.1.2.3/v1")]
    [InlineData("https://192.168.1.10/v1")]
    [InlineData("https://[::1]/v1")]
    [InlineData("https://[fd00::1]/v1")]
    [InlineData("https://intranet/v1")]
    [InlineData("https://db.internal/v1")]
    [InlineData("https://user:pw@llm.test/v1")]
    [InlineData("http://llm.test/v1")]
    public async Task Internal_or_unsafe_provider_addresses_are_refused(string url)
    {
        var admin = await f.LoginAsync();
        var r = await admin.PostAsync<ProviderDto>("/api/ai/admin/providers", new
        {
            providerCode = "COMPATIBLE", displayName = "SSRF", baseUrl = url, apiKey = "sk-ssrf-0000", defaultModel = "m", isActive = false,
        });
        Assert.Equal(HttpStatusCode.BadRequest, r.Status);
        var hr = await admin.PutAsync<HrOnlineConfigDto>("/api/integrations/hronline/config", new
        {
            baseUrl = url, apiKey = "hr-ssrf", companyId = await TestData.CompanyIdAsync(admin), autoLockLeavers = false, syncIntervalMinutes = (int?)null, isActive = false,
            rowVersion = (await admin.OkAsync(admin.GetAsync<HrOnlineConfigDto>("/api/integrations/hronline/config"))).RowVersion,
        });
        Assert.Equal(HttpStatusCode.BadRequest, hr.Status);
    }

    [Fact]
    public async Task A_stored_key_is_never_sent_to_a_new_host_without_being_entered_again()
    {
        var admin = await f.LoginAsync();
        var p = await admin.OkAsync(admin.PostAsync<ProviderDto>("/api/ai/admin/providers", new
        {
            providerCode = "COMPATIBLE", displayName = "Bound key", baseUrl = "https://llm.test/v1", apiKey = "sk-bound-key-0001", defaultModel = "m", isActive = false,
        }));
        var moved = await admin.PutAsync<ProviderDto>($"/api/ai/admin/providers/{p.Id}", new
        {
            providerCode = "COMPATIBLE", displayName = "Bound key", baseUrl = "https://attacker.example.com/v1", apiKey = (string?)null, defaultModel = "m",
            isActive = false, rowVersion = p.RowVersion,
        });
        Assert.Equal(HttpStatusCode.BadRequest, moved.Status);
        Assert.Contains("apiKey", moved.Body);
        // same host, other path: key kept
        p = await admin.OkAsync(admin.PutAsync<ProviderDto>($"/api/ai/admin/providers/{p.Id}", new
        {
            providerCode = "COMPATIBLE", displayName = "Bound key", baseUrl = "https://llm.test/v2", apiKey = (string?)null, defaultModel = "m",
            isActive = false, rowVersion = p.RowVersion,
        }));
        Assert.Equal("••••0001", p.ApiKeyHint);
        // new host with a new key: fine
        await admin.OkAsync(admin.PutAsync<ProviderDto>($"/api/ai/admin/providers/{p.Id}", new
        {
            providerCode = "COMPATIBLE", displayName = "Bound key", baseUrl = "https://llm2.test/v1", apiKey = "sk-bound-key-0002", defaultModel = "m",
            isActive = false, rowVersion = p.RowVersion,
        }));
        await admin.OkAsync(admin.DeleteAsync<bool>($"/api/ai/admin/providers/{p.Id}"));
    }

    // ---------------------------------------------------------------- AU-1
    [Fact]
    public async Task Login_answers_do_not_reveal_whether_an_account_exists_or_is_locked()
    {
        var admin = await f.LoginAsync();
        var user = await TestData.CreateUserAsync(f, admin, "enum", []);
        var anon = new ApiClient(f.CreateClient());
        async Task<string> Message(string userName, string password) =>
            (await anon.PostAsync<Tokens>("/api/auth/login", new { tenantCode = "T1", userName, password })).Error!.Message;

        var unknown = await Message("no-such-user-" + Guid.NewGuid().ToString("N")[..6], "Wrong#Pass123");
        var wrong = await Message(user.UserName, "Wrong#Pass123");
        Assert.Equal(unknown, wrong);

        await admin.OkAsync(admin.PostAsync<bool>($"/api/admin/users/{user.Id}/lock", null));
        Assert.Equal(unknown, await Message(user.UserName, "Wrong#Pass123"));     // locked + wrong password: nothing disclosed
        Assert.Contains("khóa", await Message(user.UserName, TestData.Password)); // the owner (right password) is told why
    }

    // ---------------------------------------------------------------- FILE-1
    [Fact]
    public async Task A_riff_file_that_is_not_webp_is_refused()
    {
        var admin = await f.LoginAsync();
        MultipartFormDataContent Form(byte[] bytes)
        {
            var form = new MultipartFormDataContent();
            var file = new ByteArrayContent(bytes);
            file.Headers.ContentType = new MediaTypeHeaderValue("image/webp");
            form.Add(file, "file", "anh.webp");
            form.Add(new StringContent("Ảnh"), "title");
            form.Add(new StringContent("OTHER"), "category");
            form.Add(new StringContent("INTERNAL"), "confidentiality");
            return form;
        }
        byte[] Riff(string kind) => [.. "RIFF"u8.ToArray(), 0x24, 0, 0, 0, .. System.Text.Encoding.ASCII.GetBytes(kind), .. new byte[32]];
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.SendFormAsync<DocumentDetail>("/api/documents", Form(Riff("WAVE")))).Status);
        await admin.OkAsync(admin.SendFormAsync<DocumentDetail>("/api/documents", Form(Riff("WEBP"))));
    }

    // ---------------------------------------------------------------- AZ-4
    [Fact]
    public async Task Approval_delegation_stays_inside_the_company()
    {
        var admin = await f.LoginAsync();
        var director = await TestData.CreateUserAsync(f, admin, "dlx", [("DIRECTOR", "COMPANY", null)]);
        var outsider = await TestData.CreateUserAsync(f, admin, "out", []);
        var other = await admin.OkAsync(admin.PostAsync<CompanyDto>("/api/admin/companies", new { companyCode = TestData.Unique("OC"), companyName = "Công ty ngoài", baseCurrencyCode = "VND" }));
        var o = await admin.OkAsync(admin.GetAsync<UserDetail>($"/api/admin/users/{outsider.Id}"));
        await admin.OkAsync(admin.PutAsync<UserDetail>($"/api/admin/users/{outsider.Id}", UpdateBody(o, [other.Id])));
        var dir = await f.LoginAsync(director.UserName, TestData.Password);
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
        var r = await dir.PostAsync<DelegationDto>("/api/workflow/delegations", new { toUserId = outsider.Id, startDate = today, endDate = today.AddDays(2) });
        Assert.Equal(HttpStatusCode.BadRequest, r.Status);
        Assert.Contains("toUserId", r.Body);
    }

    // ---------------------------------------------------------------- CFG-3
    [Fact]
    public async Task Responses_carry_the_security_headers()
    {
        var http = f.CreateClient();
        var health = await http.GetAsync("/health");
        Assert.Contains("frame-ancestors 'none'", health.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Contains("object-src 'none'", health.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("nosniff", health.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", health.Headers.GetValues("X-Frame-Options").Single());
        Assert.Contains("microphone=()", health.Headers.GetValues("Permissions-Policy").Single());
        var api = await http.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, api.StatusCode);
        Assert.True(api.Headers.CacheControl?.NoStore);
    }
}

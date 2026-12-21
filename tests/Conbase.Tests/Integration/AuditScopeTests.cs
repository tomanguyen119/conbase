using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Domain;
using Conbase.Infrastructure.Bootstrap;
using Conbase.Infrastructure.Services;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace Conbase.Tests.Integration;

/// <summary>
/// H-05 (A B-03): nhật ký kiểm toán phải theo phạm vi dữ liệu của người xem. Trước đây danh sách chỉ lọc theo tenant, nên người có
/// core.audit.view ở phạm vi một công ty (vai trò mẫu DIRECTOR tự có quyền này) đọc được dữ liệu trước/sau của công ty khác.
/// </summary>
[Collection("api")]
public class AuditScopeTests(ConbaseFactory f)
{
    private sealed record Setup(ApiClient Admin, string Tenant, long CompanyA, long CompanyB, long ProjectA1, long ProjectA2, long ProjectB, long RoleId);

    private async Task<Setup> SetupAsync()
    {
        var (admin, tenant, _) = await IdentityKit.NewTenantAsync(f);
        var companyA = await TestData.CompanyIdAsync(admin);
        var b = await admin.OkAsync(admin.PostAsync<CompanyDto>("/api/admin/companies", new { companyCode = TestData.Unique("AB"), companyName = "Công ty B", baseCurrencyCode = "VND" }));
        var investor = await TestData.CreateInvestorAsync(admin);
        var a1 = await TestData.CreateProjectAsync(admin, investor.Id);
        var a2 = await TestData.CreateProjectAsync(admin, investor.Id);
        admin.UseCompany(b.Id);
        var pb = await TestData.CreateProjectAsync(admin, investor.Id);
        admin.UseCompany(companyA);
        var role = await admin.OkAsync(admin.PostAsync<RoleDetail>("/api/admin/roles", new
        {
            roleCode = TestData.Unique("AUD"), roleName = "Kiểm toán nội bộ", description = (string?)null, permissions = new[] { Permissions.Core.AuditView },
        }));
        return new Setup(admin, tenant, companyA, b.Id, a1.Id, a2.Id, pb.Id, role.Id);
    }

    private async Task<ApiClient> AuditorAsync(Setup s, string scope, long? projectId = null)
    {
        var user = await TestData.CreateUserAsync(f, s.Admin, "aud", [], s.CompanyA);
        await s.Admin.OkAsync(s.Admin.PostAsync<RoleAssignmentDto>($"/api/admin/users/{user.Id}/roles", new
        {
            roleId = s.RoleId, scopeType = scope, companyId = scope == "COMPANY" ? s.CompanyA : (long?)null, projectId,
        }));
        return await f.LoginAsync(user.UserName, TestData.Password, s.Tenant);
    }

    private static async Task<List<AuditLogDto>> AuditAsync(ApiClient api, string query = "") =>
        (await api.OkAsync(api.GetAsync<PagedResult<AuditLogDto>>("/api/admin/audit-logs?pageSize=200" + query))).Items.ToList();

    [Fact]
    public async Task Audit_rows_of_a_project_carry_the_project_id()
    {
        var s = await SetupAsync();
        await using var db = f.OpenDb();
        var rows = (await db.QueryAsync<(long? CompanyId, long? ProjectId)>(
            "SELECT CompanyId, ProjectId FROM core.AuditLog WHERE EntityName = N'prj.Project' AND EntityId IN @ids ORDER BY EntityId",
            new { ids = new[] { s.ProjectA1, s.ProjectB } })).ToList();
        Assert.Contains((s.CompanyA, s.ProjectA1), rows.Select(r => (r.CompanyId ?? 0, r.ProjectId ?? 0)));
        Assert.Contains((s.CompanyB, s.ProjectB), rows.Select(r => (r.CompanyId ?? 0, r.ProjectId ?? 0)));

        // any other entity whose data names its project (ProjectId) is stamped with it at write time
        var tenantId = await db.ExecuteScalarAsync<long>("SELECT TenantId FROM core.Company WHERE Id = @CompanyA", new { s.CompanyA });
        using var scope = f.Services.CreateScope();
        var audit = ActivatorUtilities.CreateInstance<AuditService>(scope.ServiceProvider, new FakeMe(tenantId, s.CompanyA));
        await audit.WriteAsync("UPDATE", "test.Child", 77, new { ProjectId = s.ProjectA2, Value = 1 }, new { ProjectId = s.ProjectA1, Value = 2 });
        await audit.WriteAsync("UPDATE", "test.NoProject", 78, null, new { Value = 3 });
        Assert.Equal(s.ProjectA1, await db.ExecuteScalarAsync<long?>(
            "SELECT TOP 1 ProjectId FROM core.AuditLog WHERE TenantId = @tenantId AND EntityName = N'test.Child' ORDER BY Id DESC", new { tenantId }));
        Assert.Null(await db.ExecuteScalarAsync<long?>(
            "SELECT TOP 1 ProjectId FROM core.AuditLog WHERE TenantId = @tenantId AND EntityName = N'test.NoProject' ORDER BY Id DESC", new { tenantId }));
    }

    [Fact]
    public async Task A_company_scoped_auditor_sees_only_their_company_and_never_tenant_level_rows()
    {
        var s = await SetupAsync();
        var auditor = await AuditorAsync(s, "COMPANY");
        var rows = await AuditAsync(auditor);
        Assert.Contains(rows, r => r.EntityName == "prj.Project" && r.EntityId == s.ProjectA1);
        Assert.Contains(rows, r => r.EntityName == "prj.Project" && r.EntityId == s.ProjectA2);
        Assert.DoesNotContain(rows, r => r.EntityName == "prj.Project" && r.EntityId == s.ProjectB);
        Assert.DoesNotContain(rows, r => r.CompanyId != s.CompanyA);
        // users, roles, grants, companies and security settings are tenant-level
        Assert.DoesNotContain(rows, r => r.EntityName is "core.Role" or "core.RoleAssignment" or "core.AppUser" or "core.Company");
        // filtering by entity cannot reach another company's record either (entity history)
        Assert.Empty(await AuditAsync(auditor, $"&entityName=prj.Project&entityId={s.ProjectB}"));
    }

    [Fact]
    public async Task A_project_scoped_auditor_sees_only_rows_of_their_project()
    {
        var s = await SetupAsync();
        var auditor = await AuditorAsync(s, "PROJECT", s.ProjectA1);
        var rows = await AuditAsync(auditor);
        Assert.Contains(rows, r => r.EntityName == "prj.Project" && r.EntityId == s.ProjectA1);
        Assert.All(rows, r => Assert.Equal(s.ProjectA1, r.ProjectId));
    }

    [Fact]
    public async Task A_tenant_scoped_auditor_and_the_tenant_admin_see_every_row_of_the_tenant()
    {
        var s = await SetupAsync();
        foreach (var api in new[] { await AuditorAsync(s, "TENANT"), s.Admin })
        {
            var rows = await AuditAsync(api);
            Assert.Contains(rows, r => r.EntityName == "prj.Project" && r.EntityId == s.ProjectB);
            Assert.Contains(rows, r => r.EntityName == "core.Role");
        }
    }

    [Fact]
    public void The_director_template_no_longer_grants_the_audit_log()
    {
        var director = RoleTemplates.All.Single(t => t.Code == "DIRECTOR").Includes;
        Assert.False(director(Permissions.Core.AuditView));
        Assert.True(director(Permissions.Project.View)); // still every other ".view"
    }

    [Fact]
    public async Task A_new_tenant_director_role_has_no_audit_permission()
    {
        var (_, _, tenantId) = await IdentityKit.NewTenantAsync(f);
        await using var db = f.OpenDb();
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("""
            SELECT COUNT(*) FROM core.RolePermission rp JOIN core.Role r ON r.Id = rp.RoleId JOIN core.Permission p ON p.Id = rp.PermissionId
            WHERE r.TenantId = @tenantId AND r.RoleCode = N'DIRECTOR' AND p.PermissionCode = @perm
            """, new { tenantId, perm = Permissions.Core.AuditView }));
    }

    private sealed class FakeMe(long tenantId, long companyId) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public long UserId => 0;
        public long TenantId => tenantId;
        public long CompanyId => companyId;
        public bool IsTenantAdmin => false;
        public string? IpAddress => null;
        public string? CorrelationId => "test-audit";
    }
}

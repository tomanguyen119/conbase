using Conbase.Domain;
using Conbase.Infrastructure.Bootstrap;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Vai trò mẫu (18/12/2026, theo mô phỏng toàn luồng): quyền bổ sung chỉ đi vào vai trò của tenant MỚI; nâng cấp (đồng bộ quyền khi khởi động)
/// không tự thêm các quyền đã có sẵn vào vai trò của tenant đang chạy – quản trị tenant tự gán.
/// </summary>
[Collection("api")]
public class RoleTemplateTests(ConbaseFactory f)
{
    /// <summary>Quyền mẫu được bổ sung đợt 18/12/2026 (vai trò → quyền).</summary>
    public static readonly (string Role, string Permission)[] Added =
    [
        ("ACCOUNTANT", Permissions.Contract.Manage),
        ("ACCOUNTANT", Permissions.Core.PeriodManage),
        ("PROJECT_MANAGER", Permissions.Contract.Manage),
        ("PROJECT_MANAGER", Permissions.Subcontract.PackageManage),
        ("PROJECT_MANAGER", Permissions.Project.Create),
        ("SITE_ENGINEER", Permissions.Estimate.BoqView),
        ("SITE_ENGINEER", Permissions.Contract.View),
        ("WAREHOUSE", Permissions.Estimate.BoqView),
    ];

    private static Dictionary<string, Func<string, bool>> Templates() => RoleTemplates.All.ToDictionary(t => t.Code, t => t.Includes);

    [Fact]
    public void Templates_keep_least_privilege_for_the_added_permissions()
    {
        var t = Templates();
        foreach (var (role, perm) in Added) Assert.True(t[role](perm), $"{role} thiếu {perm}");
        // procurement and sales already drafted contracts; procurement reads the BOQ
        Assert.True(t["PROCUREMENT"](Permissions.Contract.Manage));
        Assert.True(t["SALES"](Permissions.Contract.Manage));
        Assert.True(t["PROCUREMENT"](Permissions.Estimate.BoqView));
        // read only: no BOQ / contract writing for the site, the warehouse or procurement
        foreach (var role in new[] { "SITE_ENGINEER", "WAREHOUSE", "PROCUREMENT" })
            Assert.False(t[role](Permissions.Estimate.BoqManage), role);
        Assert.False(t["SITE_ENGINEER"](Permissions.Contract.Manage));
        Assert.False(t["WAREHOUSE"](Permissions.Contract.View));
        // approvals and reopening stay where they were
        foreach (var role in new[] { "ACCOUNTANT", "PROJECT_MANAGER" })
        {
            Assert.False(t[role](Permissions.Contract.Approve), role);
            Assert.False(t[role](Permissions.Contract.VariationApprove), role);
        }
        Assert.False(t["ACCOUNTANT"](Permissions.Project.Approve));
        Assert.All(t, x => Assert.False(x.Value(Permissions.Core.PeriodReopen), x.Key));
        Assert.False(t["PROJECT_MANAGER"](Permissions.Tender.Manage));
        // VIEWER: only ".view", never the sensitive report fields nor the security monitor
        Assert.All(Permissions.All().Where(t["VIEWER"]), p => Assert.EndsWith(".view", p));
        Assert.False(t["VIEWER"](Permissions.Report.SensitiveView));
        Assert.False(t["VIEWER"](Permissions.Security.MonitorView));
        Assert.False(t["VIEWER"](Permissions.Tender.PricingView));
        Assert.True(t["VIEWER"](Permissions.Contract.View));
    }

    private static async Task<HashSet<string>> RolePermissionsAsync(ConbaseFactory f, long tenantId, string role)
    {
        await using var db = f.OpenDb();
        return (await db.QueryAsync<string>("""
            SELECT p.PermissionCode FROM core.RolePermission rp
            JOIN core.Role r ON r.Id = rp.RoleId JOIN core.Permission p ON p.Id = rp.PermissionId
            WHERE r.TenantId = @tenantId AND r.RoleCode = @role AND r.IsDeleted = 0
            """, new { tenantId, role })).ToHashSet();
    }

    [Fact]
    public async Task A_new_tenant_gets_the_added_permissions_and_the_upgrade_of_a_running_tenant_does_not_add_them()
    {
        // new tenant: roles are created from the templates
        var (_, _, fresh) = await IdentityKit.NewTenantAsync(f);
        foreach (var (role, perm) in Added) Assert.Contains(perm, await RolePermissionsAsync(f, fresh, role));
        var viewer = await RolePermissionsAsync(f, fresh, "VIEWER");
        Assert.DoesNotContain(Permissions.Report.SensitiveView, viewer);
        Assert.DoesNotContain(Permissions.Security.MonitorView, viewer);

        // "running" tenant created with the earlier templates: its roles lack these permissions (and VIEWER still has what it had)
        var (_, _, running) = await IdentityKit.NewTenantAsync(f);
        await using (var db = f.OpenDb())
        {
            foreach (var (role, perm) in Added)
                await db.ExecuteAsync("""
                    DELETE rp FROM core.RolePermission rp
                    JOIN core.Role r ON r.Id = rp.RoleId JOIN core.Permission p ON p.Id = rp.PermissionId
                    WHERE r.TenantId = @running AND r.RoleCode = @role AND p.PermissionCode = @perm
                    """, new { running, role, perm });
            await db.ExecuteAsync("""
                INSERT core.RolePermission(TenantId, RoleId, PermissionId, CreatedBy)
                SELECT r.TenantId, r.Id, p.Id, r.CreatedBy FROM core.Role r JOIN core.Permission p ON p.PermissionCode = @perm
                WHERE r.TenantId = @running AND r.RoleCode = N'VIEWER' AND r.IsDeleted = 0
                """, new { running, perm = Permissions.Report.SensitiveView });
        }

        // the upgrade (start-up permission sync) leaves the roles of the running tenant as its administrator left them
        await f.Services.GetRequiredService<Bootstrapper>().SyncPermissionsAsync();
        foreach (var (role, perm) in Added) Assert.DoesNotContain(perm, await RolePermissionsAsync(f, running, role));
        Assert.Contains(Permissions.Report.SensitiveView, await RolePermissionsAsync(f, running, "VIEWER"));
        // and the new tenant keeps its template permissions
        foreach (var (role, perm) in Added) Assert.Contains(perm, await RolePermissionsAsync(f, fresh, role));
    }
}

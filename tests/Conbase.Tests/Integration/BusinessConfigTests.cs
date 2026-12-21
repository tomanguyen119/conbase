using System.Net;
using Conbase.Application.Admin;
using Conbase.Application.BusinessConfig;
using Conbase.Application.Inventory;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Đợt 5 – cấu hình doanh nghiệp (docs/conbase-audit/05_ENTERPRISE_BUSINESS_CONFIGURATION.md). Each test works in its own tenant so switching a
/// module off never touches the shared tenant T1 that other tests use.
/// </summary>
[Collection("api")]
public class BusinessConfigTests(ConbaseFactory f)
{
    private static HashSet<string> Adds(PackPlan p) => p.Changes.Where(c => c.Action == PackActions.Add).Select(c => $"{c.Kind}:{c.Key}").ToHashSet();

    private static async Task<T> One<T>(ConbaseFactory f, string sql, object p)
    {
        await using var db = f.OpenDb();
        return await db.QuerySingleAsync<T>(sql, p);
    }

    [Fact]
    public async Task Pack_preview_equals_apply_and_a_second_apply_changes_nothing_the_tenant_edited()
    {
        var (admin, _, tenantId) = await IdentityKit.NewTenantAsync(f);
        var input = new { models = new[] { "INVESTOR", "EPC" } };

        var preview = await admin.OkAsync(admin.PostAsync<PackPlan>("/api/business-config/preview", input));
        Assert.True(preview.AddCount > 10);
        Assert.Contains("SETTING:business.models", Adds(preview));
        Assert.Contains("ROLE:OWNER_REP", Adds(preview));
        Assert.Contains("ROLE:SITE_COMMANDER", Adds(preview));
        Assert.Contains("LOOKUP:PROJECT_TYPE/HOUSING", Adds(preview));
        Assert.Contains("NUMBER_SEQUENCE:CONTRACT", Adds(preview));
        Assert.Contains("MODULE:procurement", Adds(preview));
        // a module the chosen models do not need is only reported, never switched off
        Assert.Contains(preview.Changes, c => c is { Kind: PackChangeKinds.Module, Key: "esg", Action: PackActions.Info });
        // preview writes nothing
        Assert.Equal(0, await One<int>(f, "SELECT COUNT(*) FROM core.Role WHERE TenantId = @tenantId AND RoleCode = N'OWNER_REP'", new { tenantId }));

        var applied = await admin.OkAsync(admin.PostAsync<PackPlan>("/api/business-config/apply", input));
        Assert.Equal(Adds(preview), Adds(applied));

        // what was written: roles from templates (not system, assigned to nobody), lookup values of the tenant, counters, the models setting
        var owner = await One<(long Id, bool IsSystem)>(f, "SELECT Id, IsSystem FROM core.Role WHERE TenantId = @tenantId AND RoleCode = N'OWNER_REP' AND IsDeleted = 0", new { tenantId });
        Assert.False(owner.IsSystem);
        Assert.Equal(0, await One<int>(f, """
            SELECT COUNT(*) FROM core.RoleAssignment a JOIN core.Role r ON r.Id = a.RoleId
            WHERE r.TenantId = @tenantId AND r.RoleCode IN (N'OWNER_REP', N'PMU', N'SITE_COMMANDER', N'QAQC', N'HSE', N'HR')
            """, new { tenantId }));
        var perms = (await admin.OkAsync(admin.GetAsync<RoleDetail>($"/api/admin/roles/{owner.Id}"))).Permissions;
        Assert.Equal(BusinessModelCatalog.FindRole("OWNER_REP")!.Permissions.Order(), perms.Order());
        Assert.Equal("EPC,INVESTOR", await One<string>(f,
            "SELECT SettingValue FROM core.Setting WHERE TenantId = @tenantId AND CompanyId IS NOT NULL AND SettingKey = N'business.models' AND IsDeleted = 0", new { tenantId }));
        Assert.Contains((await admin.OkAsync(admin.GetAsync<List<LookupItem>>("/api/lookups/PROJECT_TYPE"))), l => l.Code == "HOUSING");
        Assert.Equal("HD", await One<string>(f, "SELECT Prefix FROM core.NumberSequence WHERE TenantId = @tenantId AND SequenceCode = N'CONTRACT'", new { tenantId }));
        Assert.True(await One<int>(f, "SELECT COUNT(*) FROM core.AuditLog WHERE TenantId = @tenantId AND Action = N'APPLY_BUSINESS_PACK'", new { tenantId }) == 1);

        // the tenant then edits what the pack created and switches a recommended module off
        var edited = await admin.OkAsync(admin.PutAsync<RoleDetail>($"/api/admin/roles/{owner.Id}", new
        {
            roleCode = "OWNER_REP", roleName = "Đại diện CĐT (đã sửa)", description = "sửa", permissions = new[] { Conbase.Domain.Permissions.Project.View },
        }));
        await using (var db = f.OpenDb())
        {
            await db.ExecuteAsync("UPDATE core.LookupValue SET ValueName = N'Nhà ở (sửa)' WHERE TenantId = @tenantId AND ValueCode = N'HOUSING'", new { tenantId });
            await db.ExecuteAsync("UPDATE core.NumberSequence SET Prefix = N'HDX', CurrentValue = 7 WHERE TenantId = @tenantId AND SequenceCode = N'CONTRACT'", new { tenantId });
        }
        await admin.OkAsync(admin.PutAsync<ModuleStateDto>("/api/business-config/modules/finance", new { enabled = false }));

        var again = await admin.OkAsync(admin.PostAsync<PackPlan>("/api/business-config/preview", input));
        Assert.Equal(0, again.AddCount);
        var second = await admin.OkAsync(admin.PostAsync<PackPlan>("/api/business-config/apply", input));
        Assert.Equal(0, second.AddCount);
        Assert.Contains(second.Changes, c => c is { Kind: PackChangeKinds.Module, Key: "finance", Action: PackActions.Keep });

        var role = await admin.OkAsync(admin.GetAsync<RoleDetail>($"/api/admin/roles/{owner.Id}"));
        Assert.Equal(edited.RoleName, role.RoleName);
        Assert.Equal([Conbase.Domain.Permissions.Project.View], role.Permissions);
        Assert.Equal("Nhà ở (sửa)", await One<string>(f, "SELECT ValueName FROM core.LookupValue WHERE TenantId = @tenantId AND ValueCode = N'HOUSING'", new { tenantId }));
        Assert.Equal(("HDX", 7L), await One<(string, long)>(f,
            "SELECT Prefix, CurrentValue FROM core.NumberSequence WHERE TenantId = @tenantId AND SequenceCode = N'CONTRACT'", new { tenantId }));
        Assert.Equal("false", await One<string>(f,
            "SELECT SettingValue FROM core.Setting WHERE TenantId = @tenantId AND CompanyId IS NULL AND SettingKey = N'module.finance.enabled' AND IsDeleted = 0", new { tenantId }));
        Assert.Equal(1, await One<int>(f, "SELECT COUNT(*) FROM core.Role WHERE TenantId = @tenantId AND RoleCode = N'OWNER_REP' AND IsDeleted = 0", new { tenantId }));

        // a further model only adds its own missing parts
        var more = await admin.OkAsync(admin.PostAsync<PackPlan>("/api/business-config/apply", new { models = new[] { "SUPERVISION_CONSULTANT" } }));
        Assert.Equal(["SETTING:business.models"], Adds(more).Where(a => !a.StartsWith("NUMBER_SEQUENCE")).Order());
        var overview = await admin.OkAsync(admin.GetAsync<BusinessConfigOverview>("/api/business-config"));
        Assert.Equal(["EPC", "INVESTOR", "SUPERVISION_CONSULTANT"], overview.Models);

        // invalid input
        var bad = await admin.PostAsync<PackPlan>("/api/business-config/preview", new { models = new[] { "BANK" } });
        Assert.Equal(HttpStatusCode.BadRequest, bad.Status);
    }

    [Fact]
    public async Task A_disabled_module_answers_403_on_read_and_write_keeps_its_data_and_works_again_when_enabled()
    {
        var (admin, code, tenantId) = await IdentityKit.NewTenantAsync(f);
        var wh = await admin.OkAsync(admin.PostAsync<WarehouseDetail>("/api/warehouses", new { warehouseName = "Kho tổng " + TestData.Unique("W"), warehouseType = "CENTRAL" }));

        var off = await admin.OkAsync(admin.PutAsync<ModuleStateDto>("/api/business-config/modules/inventory", new { enabled = false }));
        Assert.False(off.Enabled);
        Assert.False(off.TenantValue);

        foreach (var call in new[]
                 {
                     admin.GetAsync<object>("/api/warehouses"), admin.GetAsync<object>($"/api/warehouses/{wh.Id}"), admin.GetAsync<object>("/api/stock-documents"),
                     admin.GetAsync<object>("/api/stock-counts"),
                     admin.PostAsync<object>("/api/warehouses", new { warehouseName = "Không được tạo", warehouseType = "CENTRAL" }),
                     admin.PutAsync<object>($"/api/warehouses/{wh.Id}", new { warehouseName = "Đổi tên", warehouseType = "CENTRAL", rowVersion = wh.RowVersion }),
                 })
        {
            var r = await call;
            Assert.Equal(HttpStatusCode.Forbidden, r.Status);
            Assert.Equal("MODULE_DISABLED", r.Error!.Code);
        }
        // nothing was written, the data is still there
        Assert.Equal(1, await One<int>(f, "SELECT COUNT(*) FROM inv.Warehouse WHERE TenantId = @tenantId", new { tenantId }));
        Assert.Equal(wh.WarehouseName, await One<string>(f, "SELECT WarehouseName FROM inv.Warehouse WHERE Id = @Id", new { wh.Id }));
        // core modules and other modules keep working; the configuration screen too
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync<object>("/api/projects")).Status);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync<object>("/api/purchase-requests")).Status);
        var menu = await admin.OkAsync(admin.GetAsync<ModuleMenuState>("/api/business-config/menu-state"));
        Assert.Contains(menu.Disabled, d => d.Key == "inventory" && d.WebPaths.Contains("/warehouses"));
        // the disabling is audited
        Assert.Equal(1, await One<int>(f, "SELECT COUNT(*) FROM core.AuditLog WHERE TenantId = @tenantId AND Action = N'MODULE_DISABLE'", new { tenantId }));

        // other tenants are not affected
        var t1 = await f.LoginAsync();
        Assert.Equal(HttpStatusCode.OK, (await t1.GetAsync<object>("/api/warehouses")).Status);
        Assert.DoesNotContain((await t1.OkAsync(t1.GetAsync<ModuleMenuState>("/api/business-config/menu-state"))).Disabled, d => d.Key == "inventory");

        // company override: the company may keep the module the tenant switched off, and follow the tenant again afterwards
        var on = await admin.OkAsync(admin.PutAsync<ModuleStateDto>("/api/business-config/modules/inventory", new { enabled = true, scope = "COMPANY" }));
        Assert.True(on.Enabled);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync<object>($"/api/warehouses/{wh.Id}")).Status);
        var cleared = await admin.OkAsync(admin.DeleteAsync<ModuleStateDto>("/api/business-config/modules/inventory/company-override"));
        Assert.False(cleared.Enabled);
        Assert.Null(cleared.CompanyValue);
        Assert.Equal("MODULE_DISABLED", (await admin.GetAsync<object>($"/api/warehouses/{wh.Id}")).Error!.Code);

        // enabling again restores access to all the data
        await admin.OkAsync(admin.PutAsync<ModuleStateDto>("/api/business-config/modules/inventory", new { enabled = true }));
        var back = await admin.OkAsync(admin.GetAsync<WarehouseDetail>($"/api/warehouses/{wh.Id}"));
        Assert.Equal(wh.WarehouseName, back.WarehouseName);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync<object>("/api/stock-documents")).Status);
        Assert.Empty((await admin.OkAsync(admin.GetAsync<ModuleMenuState>("/api/business-config/menu-state"))).Disabled);
        _ = code;
    }

    [Fact]
    public async Task Core_modules_cannot_be_switched_off()
    {
        var (admin, _, _) = await IdentityKit.NewTenantAsync(f);
        foreach (var key in new[] { "admin", "projects", "partners", "workflow" })
        {
            var r = await admin.PutAsync<ModuleStateDto>($"/api/business-config/modules/{key}", new { enabled = false });
            Assert.Equal(HttpStatusCode.UnprocessableEntity, r.Status);
            Assert.Equal("MODULE_CORE", r.Error!.Code);
        }
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsync<ModuleStateDto>("/api/business-config/modules/nope", new { enabled = false })).Status);
        var modules = await admin.OkAsync(admin.GetAsync<List<ModuleStateDto>>("/api/business-config/modules"));
        Assert.All(modules.Where(m => m.IsCore), m => Assert.True(m.Enabled));
        Assert.All(modules, m => Assert.True(m.Enabled)); // nothing configured = everything on (behaviour unchanged)
    }

    [Fact]
    public async Task Users_without_config_permission_get_403_but_still_read_the_menu_state()
    {
        var (admin, code, _) = await IdentityKit.NewTenantAsync(f);
        await admin.OkAsync(admin.PutAsync<ModuleStateDto>("/api/business-config/modules/bim", new { enabled = false }));
        var user = await TestData.CreateUserAsync(f, admin, "viewer", [("VIEWER", "TENANT", null)]);
        var viewer = await IdentityKit.SignInAsync(f, code, user.UserName);

        foreach (var r in new[]
                 {
                     await viewer.GetAsync<object>("/api/business-config"), await viewer.GetAsync<object>("/api/business-config/catalog"),
                     await viewer.GetAsync<object>("/api/business-config/modules"), await viewer.GetAsync<object>("/api/business-config/role-templates"),
                     await viewer.PostAsync<object>("/api/business-config/preview", new { models = new[] { "EPC" } }),
                     await viewer.PostAsync<object>("/api/business-config/apply", new { models = new[] { "EPC" } }),
                     await viewer.PutAsync<object>("/api/business-config/modules/bim", new { enabled = true }),
                     await viewer.PutAsync<object>("/api/business-config/models", new { models = new[] { "EPC" } }),
                     await viewer.PostAsync<object>("/api/business-config/role-templates/HSE/create-role", null),
                 })
        {
            Assert.Equal(HttpStatusCode.Forbidden, r.Status);
            Assert.Equal("FORBIDDEN", r.Error!.Code);
        }
        var menu = await viewer.OkAsync(viewer.GetAsync<ModuleMenuState>("/api/business-config/menu-state"));
        Assert.Equal(["bim"], menu.Disabled.Select(d => d.Key));
    }

    [Fact]
    public async Task Tenants_are_isolated_and_role_templates_are_created_only_on_request()
    {
        var (a, _, tenantA) = await IdentityKit.NewTenantAsync(f);
        var (b, _, tenantB) = await IdentityKit.NewTenantAsync(f);

        await a.OkAsync(a.PostAsync<PackPlan>("/api/business-config/apply", new { models = new[] { "INVESTOR" } }));
        await a.OkAsync(a.PutAsync<ModuleStateDto>("/api/business-config/modules/ai", new { enabled = false }));

        // B sees none of A's configuration and is not affected by it
        var bView = await b.OkAsync(b.GetAsync<BusinessConfigOverview>("/api/business-config"));
        Assert.Empty(bView.Models);
        Assert.All(bView.Modules, m => Assert.True(m.Enabled));
        Assert.DoesNotContain(await b.OkAsync(b.GetAsync<List<LookupItem>>("/api/lookups/PROJECT_TYPE")), l => l.Code == "HOUSING");
        Assert.All(await b.OkAsync(b.GetAsync<List<RoleTemplateDto>>("/api/business-config/role-templates")), t => Assert.Null(t.ExistingRoleId));
        // B cannot address A's company (the company context is checked against B's own companies)
        var companyA = await One<long>(f, "SELECT TOP 1 Id FROM core.Company WHERE TenantId = @tenantA", new { tenantA });
        b.UseCompany(companyA);
        var cross = await b.PutAsync<ModuleStateDto>("/api/business-config/modules/ai", new { enabled = true, scope = "COMPANY" });
        Assert.Equal(HttpStatusCode.Forbidden, cross.Status);
        Assert.Equal("COMPANY_FORBIDDEN", cross.Error!.Code);
        Assert.Equal(0, await One<int>(f, "SELECT COUNT(*) FROM core.Setting WHERE TenantId = @tenantB AND SettingKey LIKE N'module.%'", new { tenantB }));
        Assert.Equal("MODULE_DISABLED", (await a.GetAsync<object>("/api/ai/conversations")).Error!.Code);
        b.UseCompany(await One<long>(f, "SELECT TOP 1 Id FROM core.Company WHERE TenantId = @tenantB", new { tenantB }));
        Assert.NotEqual("MODULE_DISABLED", (await b.GetAsync<object>("/api/ai/conversations")).Error?.Code);

        // a role from a template, on request only; an existing role is never edited
        var b2 = (await IdentityKit.NewTenantAsync(f)).Admin;
        var created = await b2.PostAsync<RoleTemplateDto>("/api/business-config/role-templates/QAQC/create-role", null);
        Assert.Equal(HttpStatusCode.Created, created.Status);
        Assert.NotNull(created.Data!.ExistingRoleId);
        var dup = await b2.PostAsync<RoleTemplateDto>("/api/business-config/role-templates/QAQC/create-role", null);
        Assert.Equal(HttpStatusCode.Conflict, dup.Status);
        Assert.Equal("ROLE_EXISTS", dup.Error!.Code);
        Assert.Equal(HttpStatusCode.NotFound, (await b2.PostAsync<RoleTemplateDto>("/api/business-config/role-templates/NOPE/create-role", null)).Status);
    }
}

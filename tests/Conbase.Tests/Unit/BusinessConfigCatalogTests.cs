using System.Text.RegularExpressions;
using Conbase.Api.Controllers;
using Conbase.Application.BusinessConfig;
using Conbase.Domain;
using Conbase.Infrastructure.Bootstrap;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>Đợt 5 – static catalogues of business configuration (design 05 §2–§4).</summary>
public class BusinessConfigCatalogTests
{
    private static List<string> ControllerNames() =>
        typeof(ApiControllerBase).Assembly.GetTypes().Where(t => !t.IsAbstract && typeof(ControllerBase).IsAssignableFrom(t)).Select(t => t.Name).ToList();

    [Fact]
    public void Every_api_controller_belongs_to_exactly_one_module_so_no_route_escapes_the_gate()
    {
        var controllers = ControllerNames();
        var listed = ModuleCatalog.All.SelectMany(m => m.Controllers).ToList();
        Assert.Equal(listed.Count, listed.Distinct().Count()); // one module per controller
        Assert.Empty(controllers.Except(listed));               // every controller is catalogued
        Assert.Empty(listed.Except(controllers));               // no stale name in the catalogue
    }

    [Fact]
    public void Core_modules_are_admin_projects_partners_and_approvals()
    {
        Assert.Equal(["admin", "partners", "projects", "workflow"], ModuleCatalog.All.Where(m => m.IsCore).Select(m => m.Key).Order());
        Assert.Equal("admin", ModuleCatalog.OfController(nameof(BusinessConfigController))!.Key); // configuration can always be reached
        Assert.All(ModuleCatalog.All, m => Assert.All(m.DependsOn, d => Assert.NotNull(ModuleCatalog.Find(d))));
        Assert.Equal(ModuleCatalog.All.Count, ModuleCatalog.All.Select(m => m.Key).Distinct().Count());
    }

    [Fact]
    public void Role_templates_use_existing_permission_codes_only_and_do_not_clash_with_system_roles()
    {
        var all = Permissions.All().ToHashSet();
        Assert.Equal(["DESIGN_CONSULTANT", "HR", "HSE", "OWNER_REP", "PMU", "QAQC", "SITE_COMMANDER", "SUPERVISION_CONSULTANT"],
            BusinessModelCatalog.RoleTemplates.Select(r => r.Code).Order());
        foreach (var r in BusinessModelCatalog.RoleTemplates)
        {
            Assert.NotEmpty(r.Permissions);
            Assert.All(r.Permissions, p => Assert.Contains(p, all));
            Assert.Equal(r.Permissions.Count, r.Permissions.Distinct().Count());
            // no template grants administration, approvals of money or period reopening
            Assert.DoesNotContain(Permissions.Core.RoleManage, r.Permissions);
            Assert.DoesNotContain(Permissions.Core.UserManage, r.Permissions);
            Assert.DoesNotContain(Permissions.Core.ConfigManage, r.Permissions);
            Assert.DoesNotContain(Permissions.Core.PeriodReopen, r.Permissions);
            Assert.DoesNotContain(r.Permissions, p => p.EndsWith(".approve"));
        }
        // created only on request: never among the templates every tenant receives automatically
        Assert.Empty(BusinessModelCatalog.RoleTemplates.Select(r => r.Code).Intersect(RoleTemplates.All.Select(t => t.Code)));
        // external parties see only the projects they are assigned to
        foreach (var code in new[] { "OWNER_REP", "SUPERVISION_CONSULTANT", "DESIGN_CONSULTANT" })
            Assert.Equal(DataScopeTypes.AssignedProjects, BusinessModelCatalog.FindRole(code)!.SuggestedScope);
    }

    [Fact]
    public void Packs_reference_known_modules_and_templates_and_carry_no_figures()
    {
        Assert.Equal(9, BusinessModelCatalog.Models.Count);
        foreach (var m in BusinessModelCatalog.Models)
        {
            Assert.All(m.Modules, k => Assert.False(ModuleCatalog.Find(k)?.IsCore ?? true, $"{m.Code}: {k}"));
            Assert.All(m.RoleTemplates, r => Assert.NotNull(BusinessModelCatalog.FindRole(r)));
            Assert.All(m.Lookups, l => Assert.Contains(l.TypeCode, new[] { "PROJECT_TYPE", "TRADE", "LEAD_SOURCE", "EQUIPMENT_CATEGORY" }));
            Assert.All(m.Lookups, l => Assert.DoesNotMatch(@"\d", l.ValueName)); // names only: no rate, price or norm
        }
    }

    [Fact]
    public void Pack_number_counters_use_the_prefix_the_application_numbers_with()
    {
        var root = ExportArchitectureTests.RepoRoot();
        var source = string.Join("\n", Directory.GetFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories).Select(File.ReadAllText));
        var used = Regex.Matches(source, @"NextAsync\(""([A-Z_]+)"", ""([A-Z-]+)""").Select(m => (m.Groups[1].Value, m.Groups[2].Value)).ToHashSet();
        foreach (var s in BusinessModelCatalog.Models.SelectMany(m => m.Sequences).DistinctBy(s => s.SequenceCode))
            Assert.Contains((s.SequenceCode, s.Prefix), used);
    }

    [Fact]
    public void Module_menu_paths_exist_in_the_web_menu()
    {
        var nav = File.ReadAllText(Path.Combine(ExportArchitectureTests.RepoRoot(), "web", "src", "layouts", "navigation.ts"));
        var items = Regex.Matches(nav, @"to: '([^']+)'").Select(m => m.Groups[1].Value).ToList();
        foreach (var m in ModuleCatalog.All)
            Assert.All(m.WebPaths, p => Assert.Contains(items, i => i == p || i.StartsWith(p + "/", StringComparison.Ordinal)));
        Assert.All(ModuleCatalog.All.Where(m => m.IsCore), m => Assert.Empty(m.WebPaths));
    }

    [Fact]
    public void Model_setting_is_parsed_in_code()
    {
        Assert.Equal(["EPC", "INVESTOR"], BusinessModelCatalog.ParseModels(" epc, INVESTOR ,,EPC"));
        Assert.Equal("EPC,INVESTOR", BusinessModelCatalog.FormatModels(["investor", "EPC", "epc"]));
        Assert.Empty(BusinessModelCatalog.ParseModels(null));
        Assert.Null(ModuleCatalog.ParseEnabled("maybe"));
        Assert.False(ModuleCatalog.ParseEnabled(" FALSE "));
        var snap = new ModuleSettingSnapshot(new Dictionary<string, bool> { ["work"] = false }, new Dictionary<string, bool> { ["work"] = true, ["admin"] = false });
        Assert.True(snap.IsEnabled(ModuleCatalog.Find("work")!));   // company override wins
        Assert.True(snap.IsEnabled(ModuleCatalog.Find("admin")!));  // core is always on
        Assert.True(snap.IsEnabled(ModuleCatalog.Find("bim")!));    // no row = enabled
    }
}

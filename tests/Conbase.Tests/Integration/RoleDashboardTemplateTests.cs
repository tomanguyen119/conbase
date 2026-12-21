using System.Net;
using Conbase.Application.Analytics.Semantic;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// D6-05 (06_PROJECT_RESOURCES.md §4): role dashboards for QS, materials (warehouse), purchasing and engineering are Report Studio templates on the
/// existing semantic model (no new table), created and assigned to the template's audience role (rpt.DashboardRole) in one step.
/// </summary>
[Collection("api")]
public class RoleDashboardTemplateTests(ConbaseFactory f)
{
    private const string Url = "/api/studio/dashboards";

    [Theory]
    [InlineData("QS", "QS", false)]
    [InlineData("MATERIALS", "WAREHOUSE", false)]
    [InlineData("PROCUREMENT", "PROCUREMENT", true)]
    [InlineData("ENGINEERING", "SITE_ENGINEER", false)]
    public async Task A_role_template_uses_only_existing_measures_and_is_assigned_to_its_role(string template, string role, bool roleCanViewReports)
    {
        var admin = await f.LoginAsync();
        var t = (await admin.OkAsync(admin.GetAsync<List<DashboardTemplateDto>>($"{Url}/templates"))).Single(x => x.Code == template);
        Assert.Equal(role, t.AudienceRoleCode);
        Assert.All(t.Widgets, w => Assert.True(w.Available, $"{w.Title}: {w.Reason}"));

        var name = TestData.Unique("Bảng " + template);
        var created = await admin.OkAsync(admin.PostAsync<DashboardFromTemplateResult>($"{Url}/from-template",
            new { templateCode = template, dashboardName = name, assignToAudienceRole = true }));
        // every widget kept; a built-in role without the report view right is named (its rights are not changed here)
        Assert.Empty(created.Omitted);
        if (roleCanViewReports) Assert.Empty(created.RoleNotes!);
        else Assert.Contains("rpt.report.view", Assert.Single(created.RoleNotes!));
        Assert.Equal(t.Widgets.Count, created.Dashboard.Definition.Widgets.Count);
        Assert.Equal(role, created.AssignedRoleCode);
        var assigned = Assert.Single(created.Dashboard.Roles);
        await using (var db = f.OpenDb())
            Assert.Equal(role, await db.ExecuteScalarAsync<string>(
                "SELECT r.RoleCode FROM rpt.DashboardRole dr JOIN core.Role r ON r.Id = dr.RoleId WHERE dr.DashboardId = @Id", new { created.Dashboard.Id }));
        Assert.Equal(assigned.RoleId, created.Dashboard.Roles[0].RoleId);
        await admin.OkAsync(admin.PostAsync<StudioDashboardRun>($"{Url}/{created.Dashboard.Id}/run", new { }));

        // a user holding the role finds it among the dashboards for their roles
        var user = await TestData.CreateUserAsync(f, admin, template.ToLowerInvariant()[..2], [(role, "COMPANY", null)]);
        var api = await f.LoginAsync(user.UserName, TestData.Password);
        var mine = await api.GetAsync<PagedResult<StudioDashboardListItem>>($"{Url}?forMyRoles=true&search={Uri.EscapeDataString(name)}");
        if (roleCanViewReports) Assert.Contains((await api.OkAsync(Task.FromResult(mine))).Items, d => d.Id == created.Dashboard.Id && d.ForMyRoles);
        else Assert.Equal(HttpStatusCode.Forbidden, mine.Status);

        await admin.OkAsync(admin.DeleteAsync<bool>($"{Url}/{created.Dashboard.Id}"));
    }

    [Fact]
    public async Task Without_the_flag_nothing_is_assigned()
    {
        var admin = await f.LoginAsync();
        var created = await admin.OkAsync(admin.PostAsync<DashboardFromTemplateResult>($"{Url}/from-template", new { templateCode = "QS" }));
        Assert.Empty(created.Dashboard.Roles);
        Assert.Null(created.AssignedRoleCode);
        await admin.OkAsync(admin.DeleteAsync<bool>($"{Url}/{created.Dashboard.Id}"));
    }
}

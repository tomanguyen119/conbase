using System.Net;
using System.Text.Json;
using Conbase.Application.Analytics;
using Conbase.Application.Analytics.Semantic;
using Conbase.Tests.Infrastructure;
using Dapper;

namespace Conbase.Tests.Integration;

/// <summary>Report Studio phase 3: dashboards on the semantic layer – global filters, cross-filter, drill-down / through, roles and templates.</summary>
[Collection("api")]
public class StudioDashboardTests(ConbaseFactory f)
{
    private const string Url = "/api/studio/dashboards";

    private static object Definition(string[] projects, bool withPayables = false, long? drillReportId = null)
    {
        var widgets = new List<object>
        {
            new { id = "kpi", type = "KPI", title = "Tổng quan", measures = new[] { "COST_COMMITTED", "BUDGET_APPROVED" }, span = 12 },
            new { id = "proj", type = "BAR", title = "Theo dự án", measures = new[] { "COST_COMMITTED" }, dimensions = new[] { new { dimension = "PROJECT" } },
                sort = new[] { new { key = "COST_COMMITTED", desc = true } }, drillPath = new[] { new { dimension = "COST_CODE" } },
                drillReportId, drillReportParameter = drillReportId is null ? null : "DU_AN" },
            new { id = "time", type = "LINE", title = "Theo thời gian", measures = new[] { "COST_COMMITTED" }, dimensions = new[] { new { dimension = "TIME", bucket = "YEAR" } },
                drillPath = new[] { new { dimension = "TIME", bucket = "MONTH" } } },
            new { id = "tbl", type = "TABLE", title = "Bảng", measures = new[] { "COST_COMMITTED", "BUDGET_APPROVED" }, dimensions = new[] { new { dimension = "PROJECT" }, new { dimension = "COST_CODE" } } },
        };
        if (withPayables) widgets.Add(new { id = "pay", type = "KPI", title = "Công nợ", measures = new[] { "PAYABLE_OPEN" }, span = 4 });
        return new
        {
            filters = new[] { new { code = "DU_AN", label = "Dự án", dimension = "PROJECT", op = "IN", defaultValues = projects } },
            widgets,
        };
    }

    private static Task<ApiClient.Result<StudioDashboardRun>> Run(ApiClient api, long id, object state) => api.PostAsync<StudioDashboardRun>($"{Url}/{id}/run", state);
    private static WidgetRun W(StudioDashboardRun r, string id) => r.Widgets.Single(x => x.Id == id);
    private static decimal? Kpi(StudioDashboardRun r, string code, string widget = "kpi")
    {
        var s = W(r, widget).Result!;
        return SemanticLayerTests.Cell(s, s.Rows.Single(), code) as decimal?;
    }
    private static decimal? Sum(SemanticResult r, string key) => r.Rows.Sum(x => SemanticLayerTests.Cell(r, x, key) as decimal? ?? 0);

    [Fact]
    public async Task Global_filters_cross_filter_and_drill_narrow_the_widgets_from_the_documents()
    {
        var w = await SemanticLayerTests.WorldAsync(f);
        var both = new[] { w.A.ProjectCode, w.B.ProjectCode };
        var board = await w.Admin.OkAsync(w.Admin.PostAsync<StudioDashboardDetail>(Url,
            new { dashboardName = "Điều hành " + TestData.Unique("D"), definition = Definition(both, withPayables: true) }));
        Assert.Equal(1, board.Version);

        var run = await w.Admin.OkAsync(Run(w.Admin, board.Id, new { }));
        Assert.All(run.Widgets, x => Assert.Null(x.Error));
        Assert.Equal(76_000_000m, Kpi(run, "COST_COMMITTED"));
        Assert.Equal(80_000_000m, Kpi(run, "BUDGET_APPROVED"));
        Assert.Equal(2, W(run, "proj").Result!.Rows.Count);
        Assert.Equal(new SemanticDimensionRef("COST_CODE"), W(run, "proj").Next);
        Assert.True(W(run, "proj").CrossFilter);
        Assert.False(W(run, "tbl").CrossFilter);                          // two dimensions: neither drills nor cross-filters
        Assert.Equal(76_000_000m, Sum(W(run, "time").Result!, "COST_COMMITTED"));

        // cross-filter: picking project A narrows the other widgets; the source widget keeps all its bars
        var picked = await w.Admin.OkAsync(Run(w.Admin, board.Id, new { selections = new[] { new { widgetId = "proj", key = w.A.ProjectCode, label = "A" } } }));
        Assert.Equal(66_000_000m, Kpi(picked, "COST_COMMITTED"));
        Assert.Equal(2, W(picked, "proj").Result!.Rows.Count);
        Assert.Equal(66_000_000m, Sum(W(picked, "time").Result!, "COST_COMMITTED"));
        Assert.Equal(("PROJECT", w.A.ProjectCode), (picked.Selections.Single().Dimension, picked.Selections.Single().Key));

        // drill-down: project A → its cost codes (60M on the code, 6M without one – an empty key, not dropped)
        var drilled = await w.Admin.OkAsync(Run(w.Admin, board.Id, new { drill = new Dictionary<string, object> { ["proj"] = new[] { new { key = w.A.ProjectCode, label = "A" } } } }));
        var proj = W(drilled, "proj");
        Assert.Equal((new SemanticDimensionRef("COST_CODE"), 1, (SemanticDimensionRef?)null), (proj.Dimension, proj.DrillLevel, proj.Next));
        Assert.Equal(w.A.ProjectCode, proj.Trail.Single().Key);
        Assert.Equal(60_000_000m, SemanticLayerTests.Cell(proj.Result!, proj.Result!.Rows.Single(r => SemanticLayerTests.Cell(proj.Result!, r, "COST_CODE") as string == w.CostCode), "COST_COMMITTED"));
        Assert.Equal(6_000_000m, SemanticLayerTests.Cell(proj.Result!, proj.Result!.Rows.Single(r => SemanticLayerTests.Cell(proj.Result!, r, "COST_CODE") is null), "COST_COMMITTED"));
        Assert.Equal(76_000_000m, Kpi(drilled, "COST_COMMITTED"));         // drilling one widget does not filter the others

        // cross-filter on the drilled level: "no cost code" becomes IS NULL for the others; payables cannot be cut by cost code → said on the widget
        var noCode = await w.Admin.OkAsync(Run(w.Admin, board.Id, new
        {
            drill = new Dictionary<string, object> { ["proj"] = new[] { new { key = w.A.ProjectCode } } },
            selections = new[] { new { widgetId = "proj", key = (string?)null, label = "(trống)" } },
        }));
        Assert.Equal(6_000_000m + 10_000_000m, Kpi(noCode, "COST_COMMITTED"));  // A's uncoded PO + B's PO (B has no cost code either)
        Assert.Equal(0m, Kpi(noCode, "BUDGET_APPROVED"));
        Assert.Contains(W(noCode, "pay").Notes, n => n.Contains("Mã chi phí"));

        // time drill: the year's months add up to the year
        var year = SemanticLayerTests.Cell(W(run, "time").Result!, W(run, "time").Result!.Rows[0], "TIME")!.ToString()!;
        var months = await w.Admin.OkAsync(Run(w.Admin, board.Id, new { drill = new Dictionary<string, object> { ["time"] = new[] { new { key = year } } } }));
        Assert.Equal(new SemanticDimensionRef("TIME", "MONTH"), W(months, "time").Dimension);
        Assert.Equal(SemanticLayerTests.Cell(W(run, "time").Result!, W(run, "time").Result!.Rows[0], "COST_COMMITTED"), Sum(W(months, "time").Result!, "COST_COMMITTED"));

        // global filter: the viewer's value over the default
        var onlyB = await w.Admin.OkAsync(Run(w.Admin, board.Id, new { filters = new Dictionary<string, object> { ["DU_AN"] = new { values = new[] { w.B.ProjectCode } } } }));
        Assert.Equal(10_000_000m, Kpi(onlyB, "COST_COMMITTED"));
        Assert.Equal([w.B.ProjectCode], onlyB.Filters.Single().Values!);

        // malformed state is refused, never half-applied
        async Task Bad(object state, string fragment)
        {
            var r = await Run(w.Admin, board.Id, state);
            Assert.Equal(HttpStatusCode.BadRequest, r.Status);
            Assert.Contains(fragment, r.Error!.Message);
        }
        await Bad(new { drill = new Dictionary<string, object> { ["proj"] = new[] { new { key = "x" }, new { key = "y" } } } }, "đi sâu được 1");
        await Bad(new { drill = new Dictionary<string, object> { ["kpi"] = new[] { new { key = "x" } } } }, "không đi sâu");
        await Bad(new { selections = new[] { new { widgetId = "tbl", key = "x" } } }, "lọc chéo");
        await Bad(new { selections = new[] { new { widgetId = "time", key = "'; DROP TABLE x --" } } }, "thời gian");
        await Bad(new { filters = new Dictionary<string, object> { ["KHAC"] = new { value = "x" } } }, "KHAC");

        // the same engine as an ad-hoc query, logged as WIDGET runs
        var direct = await w.Admin.OkAsync(w.Admin.PostAsync<SemanticResult>("/api/studio/query", new
        {
            measures = new[] { "COST_COMMITTED" }, filters = new[] { new { dimension = "PROJECT", op = "EQ", value = w.A.ProjectCode } },
        }));
        Assert.Equal(Kpi(picked, "COST_COMMITTED"), SemanticLayerTests.Cell(direct, direct.Rows.Single(), "COST_COMMITTED"));
        using var db = f.OpenDb();
        Assert.True(await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM rpt.QueryLog WHERE Origin = N'WIDGET'") >= 5);

        // studio dashboards stay out of the phase-6 dashboard endpoints
        var legacy = await w.Admin.OkAsync(w.Admin.GetAsync<Conbase.Shared.PagedResult<DashboardListItem>>($"/api/dashboards?search={Uri.EscapeDataString(board.DashboardName)}"));
        Assert.Empty(legacy.Items);
        Assert.Equal(HttpStatusCode.NotFound, (await w.Admin.GetAsync<BoardDetail>($"/api/dashboards/{board.Id}")).Status);
    }

    [Fact]
    public async Task Definitions_are_validated_versioned_and_roles_templates_and_drill_through_respect_each_viewer()
    {
        var w = await SemanticLayerTests.WorldAsync(f);
        var both = new[] { w.A.ProjectCode, w.B.ProjectCode };

        async Task Refused(object def, string fragment)
        {
            var r = await w.Admin.PostAsync<StudioDashboardDetail>(Url, new { dashboardName = "Lỗi", definition = def });
            Assert.Equal(HttpStatusCode.BadRequest, r.Status);
            Assert.Contains(fragment, r.Error!.Message);
        }
        var bar = new { dimension = "PROJECT" };
        await Refused(new { widgets = Array.Empty<object>() }, "ít nhất một widget");
        await Refused(new { widgets = new[] { new { id = "c", type = "BAR", measures = new[] { "COST_COMMITTED", "COMMITTED_VS_BUDGET_PCT" }, dimensions = new[] { bar } } } }, "cùng đơn vị");
        await Refused(new { widgets = new[] { new { id = "c", type = "BAR", measures = new[] { "COST_COMMITTED" }, dimensions = new[] { bar }, drillPath = new[] { bar } } } }, "đã có");
        await Refused(new { widgets = new[] { new { id = "c", type = "LINE", measures = new[] { "COST_COMMITTED" }, dimensions = new[] { new { dimension = "TIME", bucket = "MONTH" } },
            drillPath = new[] { new { dimension = "TIME", bucket = "YEAR" } } } } }, "chi tiết hơn");
        await Refused(new { widgets = new[] { new { id = "k", type = "KPI", measures = new[] { "COST_COMMITTED" }, drillPath = new[] { bar } } } }, "một chiều");
        await Refused(new { widgets = new[] { new { id = "k", type = "KPI", measures = new[] { "COST_COMMITTED; DROP TABLE x" } } } }, "không có trong mô hình");
        await Refused(new { filters = new[] { new { code = "VT", label = "Vật tư", dimension = "MATERIAL", op = "EQ" } },
            widgets = new[] { new { id = "k", type = "KPI", measures = new[] { "BUDGET_APPROVED" } } } }, "không áp dụng");
        await Refused(new { widgets = new[] { new { id = "c", type = "BAR", measures = new[] { "COST_COMMITTED" }, dimensions = new[] { bar }, drillReportId = 987654321L,
            drillReportParameter = "DU_AN" } } }, "báo cáo chi tiết");

        // drill-through target: a studio report taking the project as parameter
        var report = await w.Admin.OkAsync(w.Admin.PostAsync<StudioReportDetail>("/api/studio/reports", new
        {
            reportName = "Chi tiết dự án " + TestData.Unique("R"),
            definition = new
            {
                parameters = new[] { new { code = "DU_AN", label = "Dự án", dimension = "PROJECT", op = "IN", required = true } },
                sections = new[] { new { id = "kpi", type = "KPI", measures = new[] { "COST_COMMITTED" } } },
            },
        }));

        // versions
        var d1 = await w.Admin.OkAsync(w.Admin.PostAsync<StudioDashboardDetail>(Url, new
        {
            dashboardName = "Ban điều hành " + TestData.Unique("V"), definition = Definition(both, withPayables: true, drillReportId: report.Id),
        }));
        var def2 = new { widgets = new[] { new { id = "kpi", type = "KPI", measures = new[] { "COST_COMMITTED" } } } };
        var d2 = await w.Admin.OkAsync(w.Admin.PutAsync<StudioDashboardDetail>($"{Url}/{d1.Id}", new { dashboardName = d1.DashboardName, definition = def2, changeNote = "Rút gọn", rowVersion = d1.RowVersion }));
        Assert.Equal(2, d2.Version);
        Assert.Equal(HttpStatusCode.Conflict, (await w.Admin.PutAsync<StudioDashboardDetail>($"{Url}/{d1.Id}", new { dashboardName = "x", definition = def2, rowVersion = d1.RowVersion })).Status);
        Assert.Equal([2, 1], (await w.Admin.OkAsync(w.Admin.GetAsync<List<DashboardVersionRow>>($"{Url}/{d1.Id}/versions"))).Select(v => v.Version));
        var d3 = await w.Admin.OkAsync(w.Admin.PostAsync<StudioDashboardDetail>($"{Url}/{d1.Id}/versions/1/restore", new { rowVersion = d2.RowVersion }));
        Assert.Equal((3, 5), (d3.Version, d3.Definition.Widgets.Count));

        var adminRun = await w.Admin.OkAsync(Run(w.Admin, d1.Id, new { }));
        Assert.Equal(report.Id, W(adminRun, "proj").DrillThrough!.ReportId);
        Assert.Equal("DU_AN", W(adminRun, "proj").DrillThrough!.Parameter);
        var drilledAdmin = await w.Admin.OkAsync(Run(w.Admin, d1.Id, new { drill = new Dictionary<string, object> { ["proj"] = new[] { new { key = w.A.ProjectCode } } } }));
        Assert.Null(W(drilledAdmin, "proj").DrillThrough);                // the report's parameter is on PROJECT, the widget now shows cost codes

        // roles: proposed as the PM role's home dashboard → visible to project managers, each with their own rights
        var pmMe = await w.Pm.OkAsync(w.Pm.GetAsync<JsonElement>("/api/auth/me"));
        var pmId = pmMe.GetProperty("userId").GetInt64();
        using var db = f.OpenDb();
        var pmRole = await db.ExecuteScalarAsync<long>("""
            SELECT r.Id FROM core.Role r JOIN core.AppUser u ON u.TenantId = r.TenantId WHERE u.Id = @pmId AND r.RoleCode = N'PROJECT_MANAGER'
            """, new { pmId });
        Assert.Equal(HttpStatusCode.NotFound, (await w.Pm.GetAsync<StudioDashboardDetail>($"{Url}/{d1.Id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await w.Pm.PutAsync<StudioDashboardDetail>($"{Url}/{d1.Id}/roles", new { roleIds = new[] { pmRole } })).Status);
        var withRole = await w.Admin.OkAsync(w.Admin.PutAsync<StudioDashboardDetail>($"{Url}/{d1.Id}/roles", new { roleIds = new[] { pmRole } }));
        Assert.Equal(pmRole, withRole.Roles.Single().RoleId);
        Assert.Contains(withRole.Shares, s => s.RoleId == pmRole && !s.CanEdit);
        var mine = await w.Pm.OkAsync(w.Pm.GetAsync<Conbase.Shared.PagedResult<StudioDashboardListItem>>($"{Url}?forMyRoles=true&search={Uri.EscapeDataString(d1.DashboardName)}"));
        Assert.True(mine.Items.Single().ForMyRoles);
        var pmRun = await w.Pm.OkAsync(Run(w.Pm, d1.Id, new { }));
        Assert.Equal(66_000_000m, Kpi(pmRun, "COST_COMMITTED"));              // their project only, although B is in the default filter
        Assert.True(W(pmRun, "pay").Denied);
        Assert.Null(W(pmRun, "pay").Result);
        Assert.Null(W(pmRun, "proj").DrillThrough);                         // the drill-through report is not shared with them
        Assert.Equal(HttpStatusCode.Forbidden, (await w.Pm.PutAsync<StudioDashboardDetail>($"{Url}/{d1.Id}", new { dashboardName = "Sửa", definition = def2, rowVersion = d3.RowVersion })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await w.Pm.DeleteAsync<bool>($"{Url}/{d1.Id}")).Status);
        // the role share cannot be withdrawn while the dashboard is that role's home
        var unshare = await w.Admin.PutAsync<StudioDashboardDetail>($"{Url}/{d1.Id}/shares", Array.Empty<object>());
        Assert.Equal(HttpStatusCode.BadRequest, unshare.Status);
        await w.Admin.OkAsync(w.Admin.PutAsync<StudioDashboardDetail>($"{Url}/{d1.Id}/roles", new { roleIds = Array.Empty<long>() }));
        await w.Admin.OkAsync(w.Admin.PutAsync<StudioDashboardDetail>($"{Url}/{d1.Id}/shares", Array.Empty<object>()));
        Assert.Equal(HttpStatusCode.NotFound, (await Run(w.Pm, d1.Id, new { })).Status);

        // the PM cannot save or preview widgets on data they cannot see
        Assert.Equal(HttpStatusCode.Forbidden, (await w.Pm.PostAsync<StudioDashboardDetail>(Url, new { dashboardName = "PM", definition = Definition([w.A.ProjectCode], withPayables: true) })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await w.Pm.PostAsync<StudioDashboardRun>($"{Url}/preview", new { definition = Definition([w.A.ProjectCode], withPayables: true) })).Status);

        // role templates: only codes; widgets the PM may not see are left out and named
        var templates = await w.Pm.OkAsync(w.Pm.GetAsync<List<DashboardTemplateDto>>($"{Url}/templates"));
        var exec = templates.Single(t => t.Code == "EXECUTIVE");
        Assert.False(exec.Widgets.Single(x => x.Title == "Công nợ").Available);
        var fromTpl = await w.Pm.OkAsync(w.Pm.PostAsync<DashboardFromTemplateResult>($"{Url}/from-template", new { templateCode = "EXECUTIVE", dashboardName = "Của PM " + TestData.Unique("T") }));
        Assert.Contains(fromTpl.Omitted, o => o.StartsWith("Công nợ"));
        Assert.DoesNotContain(fromTpl.Dashboard.Definition.Widgets, x => x.Id == "debts");
        Assert.NotEmpty(fromTpl.Dashboard.Definition.Widgets);
        Assert.Equal(HttpStatusCode.NotFound, (await w.Pm.PostAsync<DashboardFromTemplateResult>($"{Url}/from-template", new { templateCode = "KHONG_CO" })).Status);
        var adminTpl = await w.Admin.OkAsync(w.Admin.PostAsync<DashboardFromTemplateResult>($"{Url}/from-template", new { templateCode = "PROCUREMENT" }));
        Assert.Empty(adminTpl.Omitted);
        await w.Admin.OkAsync(Run(w.Admin, adminTpl.Dashboard.Id, new { }));

        // audit + versions persisted; owners delete
        Assert.True(await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AuditLog WHERE EntityName = N'rpt.Dashboard' AND EntityId = @id", new { id = d1.Id }) >= 6);
        Assert.Equal(3, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM rpt.DashboardVersion WHERE DashboardId = @id", new { id = d1.Id }));
        await w.Pm.OkAsync(w.Pm.DeleteAsync<bool>($"{Url}/{fromTpl.Dashboard.Id}"));
        await w.Admin.OkAsync(w.Admin.DeleteAsync<bool>($"{Url}/{adminTpl.Dashboard.Id}"));
        await w.Admin.OkAsync(w.Admin.DeleteAsync<bool>($"{Url}/{d1.Id}"));
        Assert.Equal(HttpStatusCode.NotFound, (await w.Admin.GetAsync<StudioDashboardDetail>($"{Url}/{d1.Id}")).Status);
    }
}

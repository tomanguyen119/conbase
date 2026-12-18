using System.Net;
using System.Text.Json;
using Conbase.Application.Analytics;
using Conbase.Application.Projects;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;

namespace Conbase.Tests.Integration;

[Collection("api")]
public class AnalyticsTests(ConbaseFactory f)
{
    private static object Spec(object[] columns, object[]? filters = null, object[]? sort = null, int? limit = null) =>
        new { columns, filters = filters ?? [], sort = sort ?? [], limit };

    private static Task<ApiClient.Result<QueryResult>> Query(ApiClient api, string source, object spec) =>
        api.PostAsync<QueryResult>("/api/analytics/query", new { sourceCode = source, query = spec });

    private static string Str(object? cell) => ((JsonElement)cell!).ToString();
    private static decimal Num(object? cell) => ((JsonElement)cell!).GetDecimal();

    private async Task<(ProjectDetail A, ProjectDetail B, ApiClient Pm)> TwoProjectsAsync(ApiClient admin)
    {
        var investor = await TestData.CreateInvestorAsync(admin);
        var a = await TestData.CreateProjectAsync(admin, investor.Id);
        var b = await TestData.CreateProjectAsync(admin, investor.Id);
        var pmUser = await TestData.CreateUserAsync(f, admin, "rpm", [("PROJECT_MANAGER", "PROJECT", a.Id)]);
        return (a, b, await f.LoginAsync(pmUser.UserName, TestData.Password));
    }

    [Fact]
    public async Task Catalogue_lists_whitelisted_views_only_and_needs_a_report_permission()
    {
        var admin = await f.LoginAsync();
        var sources = await admin.OkAsync(admin.GetAsync<List<DataSourceDto>>("/api/analytics/sources"));
        Assert.True(sources.Count >= 10);
        Assert.All(sources, s => Assert.StartsWith("rpt.vw_", s.ViewName));
        Assert.Contains(sources, s => s.SourceCode == "PROJECT" && s.Fields.Any(x => x.FieldCode == "contractValue" && x.Aggregates.Contains("SUM")));

        var eng = await TestData.CreateUserAsync(f, admin, "reng", [("SITE_ENGINEER", "TENANT", null)]);
        var engApi = await f.LoginAsync(eng.UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await engApi.GetAsync<List<DataSourceDto>>("/api/analytics/sources")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await Query(engApi, "PROJECT", Spec([new { field = "projectCode" }]))).Status);

        // the PM sees the catalogue (with access flags) but not the technical view names
        var (_, _, pm) = await TwoProjectsAsync(admin);
        var pmSources = await pm.OkAsync(pm.GetAsync<List<DataSourceDto>>("/api/analytics/sources"));
        Assert.All(pmSources, s => Assert.Null(s.ViewName));
        Assert.False(pmSources.Single(s => s.SourceCode == "PAYABLE").Accessible);
        Assert.True(pmSources.Single(s => s.SourceCode == "PROJECT").Accessible);
    }

    [Fact]
    public async Task Query_is_limited_to_the_callers_project_scope_and_source_permission()
    {
        var admin = await f.LoginAsync();
        var (a, b, pm) = await TwoProjectsAsync(admin);
        var codes = new[] { a.ProjectCode, b.ProjectCode };
        var spec = Spec([new { field = "projectCode" }, new { field = "contractValue", aggregate = "SUM" }],
            [new { field = "projectCode", op = "IN", values = codes }], [new { column = 0 }]);

        var all = await admin.OkAsync(Query(admin, "PROJECT", spec));
        Assert.Equal(codes.Order(), all.Rows.Select(r => Str(r[0])).Order());
        Assert.Equal(12_500_000_000m, Num(all.Rows[0][1]));

        var mine = await pm.OkAsync(Query(pm, "PROJECT", spec));
        Assert.Equal([a.ProjectCode], mine.Rows.Select(r => Str(r[0])));

        // counting rows and grouping by month
        var count = await admin.OkAsync(Query(admin, "PROJECT", Spec([new { field = "startDate", bucket = "MONTH" }, new { field = "*", aggregate = "COUNT" }],
            [new { field = "projectCode", op = "IN", values = codes }])));
        Assert.Equal("2026-01-01", Str(count.Rows.Single()[0]));
        Assert.Equal(2m, Num(count.Rows.Single()[1]));

        // no permission on the source → 403, whatever the query
        Assert.Equal(HttpStatusCode.Forbidden, (await Query(pm, "PAYABLE", Spec([new { field = "payableNo" }]))).Status);

        // truncation flag
        var one = await admin.OkAsync(Query(admin, "PROJECT", Spec([new { field = "projectCode" }], [new { field = "projectCode", op = "IN", values = codes }], limit: 1)));
        Assert.True(one.Truncated);
        Assert.Single(one.Rows);
    }

    [Fact]
    public async Task No_arbitrary_SQL_identifiers_are_rejected_and_values_are_parameters()
    {
        var admin = await f.LoginAsync();
        async Task Bad(string source, object spec)
        {
            var r = await Query(admin, source, spec);
            Assert.True(r.Status == HttpStatusCode.BadRequest, $"expected 400 for {JsonSerializer.Serialize(spec)}, got {(int)r.Status}: {r.Body}");
        }
        await Bad("PROJECT", Spec([new { field = "ProjectCode] FROM core.AppUser --" }]));
        await Bad("PROJECT", Spec([new { field = "projectCode" }, new { field = "contractValue", aggregate = "SUM(1);DROP TABLE core.Tenant;--" }]));
        await Bad("PROJECT", Spec([new { field = "projectCode", aggregate = "SUM" }]));                          // aggregate not allowed for the field
        await Bad("PROJECT", Spec([new { field = "projectCode" }], [new { field = "projectCode", op = "LIKE '%' OR 1=1 --", value = "x" }]));
        await Bad("PROJECT", Spec([new { field = "projectCode" }], [new { field = "Description", op = "EQ", value = "x" }]));
        await Bad("PROJECT", Spec([new { field = "*" }]));                                                         // * only with COUNT
        await Bad("PROJECT", Spec([new { field = "projectCode" }], sort: [new { column = 5 }]));
        await Bad("PROJECT", Spec([new { field = "contractValue" }], [new { field = "contractValue", op = "GT", value = "1; SELECT 1" }]));
        await Bad("PROJECT", Spec([new { field = "projectCode" }, new { field = "contractValue", aggregate = "SUM" }, new { field = "progressPercent" }])); // not groupable
        await Bad("NO_SUCH_SOURCE", Spec([new { field = "projectCode" }]));
        await Bad("PROJECT", Spec([]));

        // a hostile string value is just a value
        var r = await admin.OkAsync(Query(admin, "PROJECT", Spec([new { field = "projectCode" }], [new { field = "projectName", op = "EQ", value = "x' OR 1=1; DROP TABLE core.Tenant; --" }])));
        Assert.Empty(r.Rows);
        var like = await admin.OkAsync(Query(admin, "PROJECT", Spec([new { field = "projectCode" }], [new { field = "projectName", op = "CONTAINS", value = "%" }])));
        Assert.Empty(like.Rows); // % is escaped: matches a literal percent sign only
        using var db = f.OpenDb();
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name = 'Tenant' AND SCHEMA_NAME(schema_id) = 'core'"));
    }

    [Fact]
    public async Task Report_principal_can_read_reporting_views_only()
    {
        using var db = f.OpenDb();
        Assert.True(await db.ExecuteScalarAsync<int>("EXECUTE AS USER = N'conbase_report_reader'; SELECT COUNT(*) FROM rpt.vw_Project; REVERT;") >= 0);
        var denied = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() =>
            db.ExecuteScalarAsync<int>("EXECUTE AS USER = N'conbase_report_reader'; BEGIN TRY SELECT COUNT(*) FROM core.AppUser; END TRY BEGIN CATCH REVERT; THROW; END CATCH; REVERT;"));
        Assert.Contains("permission was denied", denied.Message);
        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() =>
            db.ExecuteAsync("EXECUTE AS USER = N'conbase_report_reader'; BEGIN TRY UPDATE rpt.Report SET ReportName = ReportName; END TRY BEGIN CATCH REVERT; THROW; END CATCH; REVERT;"));
        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() =>
            db.ExecuteAsync("EXECUTE AS USER = N'conbase_report_reader'; BEGIN TRY SELECT TOP 1 * FROM rpt.Report; END TRY BEGIN CATCH REVERT; THROW; END CATCH; REVERT;"));
    }

    [Fact]
    public async Task Reports_are_private_until_shared_and_exports_are_safe()
    {
        var admin = await f.LoginAsync();
        var (a, b, pm) = await TwoProjectsAsync(admin);
        var input = new
        {
            reportName = "Giá trị dự án theo trạng thái", sourceCode = "PROJECT", isShared = false,
            query = Spec([new { field = "projectCode" }, new { field = "contractValue", aggregate = "SUM" }], [new { field = "projectCode", op = "IN", values = new[] { a.ProjectCode, b.ProjectCode } }]),
            visual = new { type = "BAR", labelColumn = 0, valueColumns = new[] { 1 } },
        };
        var report = await pm.OkAsync(pm.PostAsync<ReportDetail>("/api/reports", input));
        Assert.True(report.IsOwner && report.CanEdit && report.Accessible);
        Assert.Equal("BAR", report.Visual!.Type);
        Assert.Equal(HttpStatusCode.BadRequest, (await pm.PostAsync<ReportDetail>("/api/reports", new { input.reportName, input.sourceCode, input.query, input.isShared, visual = new { type = "GAUGE" } })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await pm.PostAsync<ReportDetail>("/api/reports", new { input.reportName, sourceCode = "PAYABLE", query = Spec([new { field = "payableNo" }]), input.isShared })).Status);

        var acc = await TestData.CreateUserAsync(f, admin, "racc", [("ACCOUNTANT", "COMPANY", null)]);
        var accApi = await f.LoginAsync(acc.UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.NotFound, (await accApi.GetAsync<ReportDetail>($"/api/reports/{report.Id}")).Status);
        Assert.DoesNotContain((await accApi.OkAsync(accApi.GetAsync<PagedResult<ReportListItem>>("/api/reports"))).Items, x => x.Id == report.Id);

        // only the owner shares; the accountant gets read-only access and sees its OWN scope (company) when running
        Assert.Equal(HttpStatusCode.NotFound, (await accApi.PutAsync<ReportDetail>($"/api/reports/{report.Id}/shares", new[] { new { userId = acc.Id, canEdit = true } })).Status);
        report = await pm.OkAsync(pm.PutAsync<ReportDetail>($"/api/reports/{report.Id}/shares", new[] { new { userId = acc.Id, roleId = (long?)null, canEdit = false } }));
        Assert.Single(report.Shares);
        var seen = await accApi.OkAsync(accApi.GetAsync<ReportDetail>($"/api/reports/{report.Id}"));
        Assert.False(seen.CanEdit);
        Assert.Equal(2, (await accApi.OkAsync(accApi.PostAsync<QueryResult>($"/api/reports/{report.Id}/run", null))).Rows.Count);
        Assert.Single((await pm.OkAsync(pm.PostAsync<QueryResult>($"/api/reports/{report.Id}/run", null))).Rows);
        Assert.Equal(HttpStatusCode.Forbidden, (await accApi.PutAsync<ReportDetail>($"/api/reports/{report.Id}", new { reportName = "x", input.sourceCode, input.query, isShared = false, rowVersion = seen.RowVersion })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await accApi.DeleteAsync<bool>($"/api/reports/{report.Id}")).Status);

        // optimistic concurrency
        var updated = await pm.OkAsync(pm.PutAsync<ReportDetail>($"/api/reports/{report.Id}", new { reportName = "Đổi tên", input.sourceCode, input.query, input.visual, isShared = false, rowVersion = report.RowVersion }));
        Assert.Equal(HttpStatusCode.Conflict, (await pm.PutAsync<ReportDetail>($"/api/reports/{report.Id}", new { reportName = "Lần 2", input.sourceCode, input.query, isShared = false, rowVersion = report.RowVersion })).Status);
        Assert.Equal("Đổi tên", updated.ReportName);

        // CSV export neutralises formula-like cells
        var evil = await TestData.CreateProjectAsync(admin, (await TestData.CreateInvestorAsync(admin)).Id);
        using (var db = f.OpenDb()) await db.ExecuteAsync("UPDATE prj.Project SET ProjectName = N'=HYPERLINK(\"http://x\")' WHERE Id = @Id", new { evil.Id });
        var csvReport = await admin.OkAsync(admin.PostAsync<ReportDetail>("/api/reports", new
        {
            reportName = "Xuất CSV", sourceCode = "PROJECT", isShared = false,
            query = Spec([new { field = "projectCode" }, new { field = "projectName" }], [new { field = "projectCode", op = "EQ", value = evil.ProjectCode }]),
        }));
        var csv = await admin.Http.GetAsync($"/api/reports/{csvReport.Id}/export?format=csv");
        var text = await csv.Content.ReadAsStringAsync();
        Assert.Contains("'=HYPERLINK", text);
        var xlsx = await admin.Http.GetAsync($"/api/reports/{csvReport.Id}/export");
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", xlsx.Content.Headers.ContentType!.MediaType);
        using (var db = f.OpenDb())
            Assert.Equal(2, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AuditLog WHERE EntityName = N'rpt.Report' AND EntityId = @id AND Action = N'EXPORT'", new { id = csvReport.Id }));
        // docs/27: both files went through the Export Security Pipeline with the row count known
        Assert.Equal(["CSV", "XLSX"], f.Exports.For("REPORT", csvReport.Id).Select(x => x.Request.Format).Order().ToArray());

        await pm.OkAsync(pm.DeleteAsync<bool>($"/api/reports/{report.Id}"));
        Assert.Equal(HttpStatusCode.NotFound, (await accApi.GetAsync<ReportDetail>($"/api/reports/{report.Id}")).Status);
    }

    [Fact]
    public async Task Dashboard_widgets_validate_their_shape_and_deny_per_widget()
    {
        var admin = await f.LoginAsync();
        var (a, b, _) = await TwoProjectsAsync(admin);
        var board = await admin.OkAsync(admin.PostAsync<BoardDetail>("/api/dashboards", new { dashboardName = "Điều hành", isShared = true }));
        var codes = new[] { a.ProjectCode, b.ProjectCode };
        var filter = new[] { new { field = "projectCode", op = "IN", values = codes } };
        board = await admin.OkAsync(admin.PostAsync<BoardDetail>($"/api/dashboards/{board.Id}/widgets", new
        {
            title = "Số dự án", widgetType = "KPI", sourceCode = "PROJECT", width = 3, height = 2, query = Spec([new { field = "*", aggregate = "COUNT" }], filter),
        }));
        board = await admin.OkAsync(admin.PostAsync<BoardDetail>($"/api/dashboards/{board.Id}/widgets", new
        {
            title = "Công nợ theo trạng thái", widgetType = "BAR", sourceCode = "PAYABLE", width = 6, height = 3,
            query = Spec([new { field = "status" }, new { field = "openAmount", aggregate = "SUM" }]),
        }));
        Assert.Equal(2, board.Widgets.Count);
        Assert.True(board.Widgets[1].PosY >= board.Widgets[0].PosY + board.Widgets[0].Height);

        async Task BadWidget(object w) => Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<BoardDetail>($"/api/dashboards/{board.Id}/widgets", w)).Status);
        await BadWidget(new { title = "x", widgetType = "GAUGE", sourceCode = "PROJECT", query = Spec([new { field = "*", aggregate = "COUNT" }]) });
        await BadWidget(new { title = "x", widgetType = "KPI", sourceCode = "PROJECT", query = Spec([new { field = "status" }, new { field = "*", aggregate = "COUNT" }]) });
        await BadWidget(new { title = "x", widgetType = "PIE", sourceCode = "PROJECT", query = Spec([new { field = "status" }]) });
        await BadWidget(new { title = "x", widgetType = "TABLE", sourceCode = "PROJECT", width = 20, query = Spec([new { field = "status" }]) });

        var kpi = await admin.OkAsync(admin.GetAsync<WidgetData>($"/api/dashboards/{board.Id}/widgets/{board.Widgets[0].Id}/data"));
        Assert.Equal(2m, Num(kpi.Result!.Rows.Single()[0]));

        // a shared dashboard: the procurement user sees it, but not the payable widget (no fin.payable.view) — denied per widget, not a failure
        var proc = await TestData.CreateUserAsync(f, admin, "rproc", [("PROCUREMENT", "COMPANY", null)]);
        var procApi = await f.LoginAsync(proc.UserName, TestData.Password);
        var seen = await procApi.OkAsync(procApi.GetAsync<BoardDetail>($"/api/dashboards/{board.Id}"));
        Assert.False(seen.CanEdit);
        Assert.False(seen.Widgets.Single(w => w.SourceCode == "PAYABLE").Accessible);
        var denied = await procApi.OkAsync(procApi.GetAsync<WidgetData>($"/api/dashboards/{board.Id}/widgets/{board.Widgets[1].Id}/data"));
        Assert.True(denied.Denied);
        Assert.Null(denied.Result);
        Assert.Equal(HttpStatusCode.Forbidden, (await procApi.PostAsync<BoardDetail>($"/api/dashboards/{board.Id}/widgets", new
        {
            title = "x", widgetType = "TABLE", sourceCode = "PROJECT", query = Spec([new { field = "status" }]),
        })).Status);

        board = await admin.OkAsync(admin.PutAsync<BoardDetail>($"/api/dashboards/{board.Id}/layout", new[] { new { widgetId = board.Widgets[1].Id, posX = 0, posY = 0, width = 12, height = 4 } }));
        Assert.Equal(12, board.Widgets.Single(w => w.SourceCode == "PAYABLE").Width);
        board = await admin.OkAsync(admin.DeleteAsync<BoardDetail>($"/api/dashboards/{board.Id}/widgets/{board.Widgets[0].Id}"));
        Assert.Single(board.Widgets);
        Assert.Equal(HttpStatusCode.Forbidden, (await procApi.DeleteAsync<bool>($"/api/dashboards/{board.Id}")).Status);
        await admin.OkAsync(admin.DeleteAsync<bool>($"/api/dashboards/{board.Id}"));
    }
}

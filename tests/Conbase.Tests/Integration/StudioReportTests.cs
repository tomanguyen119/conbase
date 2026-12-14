using System.Net;
using System.Text.Json;
using Conbase.Application.Analytics;
using Conbase.Application.Analytics.Semantic;
using Conbase.Tests.Infrastructure;
using Dapper;

namespace Conbase.Tests.Integration;

/// <summary>Report Studio phase 2: multi-section reports on the semantic layer – numbers, parameters, versions, sharing and run-time rights.</summary>
[Collection("api")]
public class StudioReportTests(ConbaseFactory f)
{
    private static decimal? D(object? v) => v switch
    {
        null => null,
        JsonElement { ValueKind: JsonValueKind.Null } => null,
        JsonElement e => e.GetDecimal(),
        _ => Convert.ToDecimal(v),
    };

    private static object Definition(string[] projects, bool withPayables = false)
    {
        var sections = new List<object>
        {
            new { id = "intro", type = "TEXT", title = "Ghi chú", text = "<b>Không phải HTML</b> – chỉ là văn bản." },
            new { id = "kpi", type = "KPI", title = "Tổng quan", measures = new[] { "COST_COMMITTED", "BUDGET_APPROVED", "CHENH_LECH", "COMMITTED_VS_BUDGET_PCT" } },
            new { id = "tbl", type = "TABLE", title = "Theo dự án", measures = new[] { "COST_COMMITTED", "CHENH_LECH" }, dimensions = new[] { new { dimension = "PROJECT" } },
                sort = new[] { new { key = "COST_COMMITTED", desc = true } } },
            new { id = "mx", type = "MATRIX", title = "Dự án × mã chi phí", measures = new[] { "COST_COMMITTED" }, dimensions = new[] { new { dimension = "PROJECT" } },
                columnDimension = new { dimension = "COST_CODE" } },
            new { id = "ch", type = "CHART", title = "Biểu đồ", chart = "BAR", width = "HALF", measures = new[] { "COST_COMMITTED", "BUDGET_APPROVED" },
                dimensions = new[] { new { dimension = "PROJECT" } } },
        };
        if (withPayables) sections.Add(new { id = "pay", type = "KPI", title = "Công nợ", measures = new[] { "PAYABLE_OPEN" } });
        return new
        {
            parameters = new[] { new { code = "DU_AN", label = "Dự án", dimension = "PROJECT", op = "IN", required = true, defaultValues = projects } },
            calculations = new[] { new { code = "CHENH_LECH", label = "Ngân sách còn lại", expression = "[BUDGET_APPROVED] - [COST_COMMITTED]", unit = "MONEY", decimals = 0, nullRule = "NULL" } },
            sections,
        };
    }

    private static SectionRun Section(StudioReportRun r, string id) => r.Sections.Single(s => s.Id == id);
    private static decimal? Kpi(StudioReportRun r, string code)
    {
        var s = Section(r, "kpi").Result!;
        return D(s.Rows.Single()[s.Columns.ToList().FindIndex(c => c.Code == code)]);
    }

    [Fact]
    public async Task Sections_compute_from_the_documents_and_parameters_filter_every_section()
    {
        var w = await SemanticLayerTests.WorldAsync(f);
        var both = new[] { w.A.ProjectCode, w.B.ProjectCode };
        var report = await w.Admin.OkAsync(w.Admin.PostAsync<StudioReportDetail>("/api/studio/reports",
            new { reportName = "Chi phí cam kết " + TestData.Unique("R"), description = "Giao ban tuần", definition = Definition(both) }));
        Assert.Equal(1, report.Version);

        var run = await w.Admin.OkAsync(w.Admin.PostAsync<StudioReportRun>($"/api/studio/reports/{report.Id}/run", new { }));
        Assert.Equal(["intro", "kpi", "tbl", "mx", "ch"], run.Sections.Select(s => s.Id));
        Assert.All(run.Sections, s => Assert.Null(s.Error));
        Assert.Equal("<b>Không phải HTML</b> – chỉ là văn bản.", Section(run, "intro").Text);
        Assert.Equal(76_000_000m, Kpi(run, "COST_COMMITTED"));
        Assert.Equal(80_000_000m, Kpi(run, "BUDGET_APPROVED"));
        Assert.Equal(4_000_000m, Kpi(run, "CHENH_LECH"));                 // report calculation, after aggregation
        Assert.Equal(95m, Kpi(run, "COMMITTED_VS_BUDGET_PCT"));

        var table = Section(run, "tbl").Result!;
        Assert.Equal(2, table.Rows.Count);
        Assert.Equal(w.A.ProjectCode, SemanticLayerTests.Cell(table, table.Rows[0], "PROJECT"));    // sorted by commitment, descending
        Assert.Equal(14_000_000m, SemanticLayerTests.Cell(table, table.Rows[0], "CHENH_LECH"));
        Assert.Equal(-10_000_000m, SemanticLayerTests.Cell(table, table.Rows[1], "CHENH_LECH"));   // B: no budget (0) − 10M
        Assert.Equal(4_000_000m, SemanticLayerTests.Cell(table, table.Totals!, "CHENH_LECH"));

        // matrix: every total is computed, not summed from cells; the PO without cost code stays visible as an empty column key
        var mx = Section(run, "mx").Matrix!;
        var ccCol = mx.ColumnKeys.ToList().FindIndex(k => (k.Key is JsonElement e ? e.ToString() : k.Key?.ToString()) == w.CostCode);
        var noCode = mx.ColumnKeys.ToList().FindIndex(k => k.Key is null || k.Key is JsonElement { ValueKind: JsonValueKind.Null });
        Assert.True(ccCol >= 0 && noCode >= 0);
        var rowA = mx.Rows.Single(r => (r.Headers[0] is JsonElement e ? e.ToString() : r.Headers[0]?.ToString()) == w.A.ProjectCode);
        var rowB = mx.Rows.Single(r => (r.Headers[0] is JsonElement e ? e.ToString() : r.Headers[0]?.ToString()) == w.B.ProjectCode);
        Assert.Equal(60_000_000m, D(rowA.Cells[ccCol]![0]));
        Assert.Equal(6_000_000m, D(rowA.Cells[noCode]![0]));
        Assert.Equal(66_000_000m, D(rowA.Total[0]));
        Assert.Null(rowB.Cells[ccCol]);                                    // B has nothing on this cost code: empty, not 0
        Assert.Equal(60_000_000m, D(mx.ColumnTotals[ccCol]![0]));
        Assert.Equal(76_000_000m, D(mx.GrandTotal![0]));

        var chart = Section(run, "ch");
        Assert.Equal(("BAR", "HALF"), (chart.Chart, chart.Width));
        Assert.Null(chart.Result!.Totals);

        // the reader's parameter value narrows every section; the author's default is only a default
        var onlyA = await w.Admin.OkAsync(w.Admin.PostAsync<StudioReportRun>($"/api/studio/reports/{report.Id}/run",
            new { parameters = new Dictionary<string, object> { ["DU_AN"] = new { values = new[] { w.A.ProjectCode } } } }));
        Assert.Equal(66_000_000m, Kpi(onlyA, "COST_COMMITTED"));
        Assert.Single(Section(onlyA, "tbl").Result!.Rows);
        Assert.Single(Section(onlyA, "mx").Matrix!.Rows);
        Assert.Equal([w.A.ProjectCode], onlyA.Parameters.Single().Values!);
        // a required parameter left empty is refused – a report never silently runs unfiltered
        var missing = await w.Admin.PostAsync<StudioReportRun>($"/api/studio/reports/{report.Id}/run",
            new { parameters = new Dictionary<string, object> { ["DU_AN"] = new { values = Array.Empty<string>() } } });
        Assert.Equal(HttpStatusCode.BadRequest, missing.Status);
        Assert.Contains("Dự án", missing.Error!.Message);
        var unknown = await w.Admin.PostAsync<StudioReportRun>($"/api/studio/reports/{report.Id}/run",
            new { parameters = new Dictionary<string, object> { ["KHAC"] = new { value = "x" } } });
        Assert.Equal(HttpStatusCode.BadRequest, unknown.Status);

        // the same numbers as an ad-hoc semantic query (one engine)
        var direct = await w.Admin.OkAsync(w.Admin.PostAsync<SemanticResult>("/api/studio/query", new
        {
            measures = new[] { "COST_COMMITTED" }, filters = new[] { new { dimension = "PROJECT", op = "IN", values = both } },
        }));
        Assert.Equal(Kpi(run, "COST_COMMITTED"), SemanticLayerTests.Cell(direct, direct.Rows.Single(), "COST_COMMITTED"));

        // studio reports do not leak into the phase-6 report list / endpoints (existing reports keep working unchanged)
        var legacy = await w.Admin.OkAsync(w.Admin.GetAsync<Conbase.Shared.PagedResult<ReportListItem>>($"/api/reports?search={Uri.EscapeDataString(report.ReportName)}"));
        Assert.Empty(legacy.Items);
        Assert.Equal(HttpStatusCode.NotFound, (await w.Admin.GetAsync<ReportDetail>($"/api/reports/{report.Id}")).Status);
    }

    [Fact]
    public async Task Definitions_are_validated_versioned_shared_and_rechecked_for_each_reader()
    {
        var w = await SemanticLayerTests.WorldAsync(f);
        var both = new[] { w.A.ProjectCode, w.B.ProjectCode };
        const string url = "/api/studio/reports";

        // validation: structure, one-axis charts, matrix shape, injection-shaped codes, calculations – all refused before saving
        async Task Refused(object def, string fragment)
        {
            var r = await w.Admin.PostAsync<StudioReportDetail>(url, new { reportName = "Lỗi", definition = def });
            Assert.Equal(HttpStatusCode.BadRequest, r.Status);
            Assert.Contains(fragment, r.Error!.Message);
        }
        await Refused(new { sections = Array.Empty<object>() }, "ít nhất một phần");
        await Refused(new { sections = new[] { new { id = "c", type = "CHART", chart = "BAR", measures = new[] { "COST_COMMITTED", "COMMITTED_VS_BUDGET_PCT" },
            dimensions = new[] { new { dimension = "PROJECT" } } } } }, "cùng đơn vị");
        await Refused(new { sections = new[] { new { id = "m", type = "MATRIX", measures = new[] { "COST_COMMITTED" }, dimensions = new[] { new { dimension = "PROJECT" } },
            columnDimension = new { dimension = "PROJECT" } } } }, "trùng chiều dòng");
        await Refused(new { sections = new[] { new { id = "k", type = "KPI", measures = new[] { "COST_COMMITTED; DROP TABLE x" } } } }, "không có trong mô hình");
        await Refused(new { calculations = new[] { new { code = "XX", label = "X", expression = "[NOPE] * 2" } },
            sections = new[] { new { id = "k", type = "KPI", measures = new[] { "XX" } } } }, "[NOPE]");
        await Refused(new { calculations = new[] { new { code = "XX", label = "X", expression = "EXEC(1)" } },
            sections = new[] { new { id = "k", type = "KPI", measures = new[] { "XX" } } } }, "EXEC");
        await Refused(new { calculations = new[] { new { code = "COST_COMMITTED", label = "X", expression = "1" } },
            sections = new[] { new { id = "k", type = "KPI", measures = new[] { "COST_COMMITTED" } } } }, "trùng");
        await Refused(new { parameters = new[] { new { code = "KY", label = "Kỳ", dimension = "PROJECT", op = "THIS_YEAR" } },
            sections = new[] { new { id = "k", type = "KPI", measures = new[] { "COST_COMMITTED" } } } }, "thời gian");

        // versions: every save is a snapshot; stale writes are refused; restoring creates a new version
        var r1 = await w.Admin.OkAsync(w.Admin.PostAsync<StudioReportDetail>(url, new { reportName = "Báo cáo tuần " + TestData.Unique("V"), definition = Definition(both, withPayables: true) }));
        var def2 = new
        {
            parameters = new[] { new { code = "DU_AN", label = "Dự án", dimension = "PROJECT", op = "IN", required = true, defaultValues = both } },
            sections = new[] { new { id = "kpi", type = "KPI", title = "Chỉ KPI", measures = new[] { "COST_COMMITTED" } } },
        };
        var r2 = await w.Admin.OkAsync(w.Admin.PutAsync<StudioReportDetail>($"{url}/{r1.Id}", new { reportName = r1.ReportName, definition = def2, changeNote = "Rút gọn", rowVersion = r1.RowVersion }));
        Assert.Equal(2, r2.Version);
        Assert.Single(r2.Definition.Sections);
        var stale = await w.Admin.PutAsync<StudioReportDetail>($"{url}/{r1.Id}", new { reportName = "x", definition = def2, rowVersion = r1.RowVersion });
        Assert.Equal(HttpStatusCode.Conflict, stale.Status);
        var versions = await w.Admin.OkAsync(w.Admin.GetAsync<List<ReportVersionRow>>($"{url}/{r1.Id}/versions"));
        Assert.Equal([2, 1], versions.Select(v => v.Version));
        Assert.Equal("Rút gọn", versions[0].ChangeNote);
        Assert.Equal(6, (await w.Admin.OkAsync(w.Admin.GetAsync<StudioReportDefinition>($"{url}/{r1.Id}/versions/1"))).Sections.Count);
        var r3 = await w.Admin.OkAsync(w.Admin.PostAsync<StudioReportDetail>($"{url}/{r1.Id}/versions/1/restore", new { rowVersion = r2.RowVersion }));
        Assert.Equal(3, r3.Version);
        Assert.Equal(6, r3.Definition.Sections.Count);
        Assert.Equal("Khôi phục từ phiên bản 1", (await w.Admin.OkAsync(w.Admin.GetAsync<List<ReportVersionRow>>($"{url}/{r1.Id}/versions")))[0].ChangeNote);

        // not shared → the project manager cannot even see it
        var pmMe = await w.Pm.OkAsync(w.Pm.GetAsync<JsonElement>("/api/auth/me"));
        var pmId = pmMe.GetProperty("userId").GetInt64();
        Assert.Equal(HttpStatusCode.NotFound, (await w.Pm.GetAsync<StudioReportDetail>($"{url}/{r1.Id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await w.Pm.PostAsync<StudioReportRun>($"{url}/{r1.Id}/run", new { })).Status);

        // shared read-only: the PM runs it with his own rights – his project only, payables section withheld, other sections intact
        await w.Admin.OkAsync(w.Admin.PutAsync<StudioReportDetail>($"{url}/{r1.Id}/shares", new[] { new { userId = pmId, canEdit = false } }));
        var pmRun = await w.Pm.OkAsync(w.Pm.PostAsync<StudioReportRun>($"{url}/{r1.Id}/run", new { }));
        Assert.Equal(66_000_000m, Kpi(pmRun, "COST_COMMITTED"));              // B is outside his scope although it is in the default parameter
        Assert.Single(Section(pmRun, "tbl").Result!.Rows);
        var pay = Section(pmRun, "pay");
        Assert.True(pay.Denied);
        Assert.Null(pay.Result);
        var adminRun = await w.Admin.OkAsync(w.Admin.PostAsync<StudioReportRun>($"{url}/{r1.Id}/run", new { }));
        Assert.False(Section(adminRun, "pay").Denied);
        Assert.NotNull(Section(adminRun, "pay").Result);
        var pmEdit = await w.Pm.PutAsync<StudioReportDetail>($"{url}/{r1.Id}", new { reportName = "Sửa", definition = def2, rowVersion = r3.RowVersion });
        Assert.Equal(HttpStatusCode.Forbidden, pmEdit.Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await w.Pm.DeleteAsync<bool>($"{url}/{r1.Id}")).Status);
        // a PM may build reports, but never on data he cannot see (payables), even in an unsaved preview
        var pmOwn = await w.Pm.PostAsync<StudioReportDetail>(url, new { reportName = "Của PM", definition = Definition([w.A.ProjectCode], withPayables: true) });
        Assert.Equal(HttpStatusCode.Forbidden, pmOwn.Status);
        var pmOk = await w.Pm.OkAsync(w.Pm.PostAsync<StudioReportDetail>(url, new { reportName = "Của PM " + TestData.Unique("P"), definition = Definition([w.A.ProjectCode]) }));
        var preview = await w.Pm.PostAsync<StudioReportRun>($"{url}/preview", new { definition = Definition([w.A.ProjectCode, w.B.ProjectCode], withPayables: true) });
        Assert.Equal(HttpStatusCode.Forbidden, preview.Status);
        var pmPreview = await w.Pm.OkAsync(w.Pm.PostAsync<StudioReportRun>($"{url}/preview", new { definition = Definition([w.A.ProjectCode, w.B.ProjectCode]) }));
        Assert.Equal(66_000_000m, Kpi(pmPreview, "COST_COMMITTED"));

        // runs are logged per section, changes audited; owner deletes
        using var db = f.OpenDb();
        Assert.True(await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM rpt.QueryLog WHERE Origin = N'REPORT' AND Outcome = N'DENIED'") >= 1);
        Assert.True(await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AuditLog WHERE EntityName = N'rpt.Report' AND EntityId = @id", new { id = r1.Id }) >= 4);
        Assert.Equal(3, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM rpt.ReportVersion WHERE ReportId = @id", new { id = r1.Id }));
        await w.Pm.OkAsync(w.Pm.DeleteAsync<bool>($"{url}/{pmOk.Id}"));
        await w.Admin.OkAsync(w.Admin.DeleteAsync<bool>($"{url}/{r1.Id}"));
        Assert.Equal(HttpStatusCode.NotFound, (await w.Admin.GetAsync<StudioReportDetail>($"{url}/{r1.Id}")).Status);
    }
}

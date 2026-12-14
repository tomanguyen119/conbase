using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Conbase.Application.Ai;
using Conbase.Application.Analytics.Semantic;
using Conbase.Tests.Infrastructure;
using Dapper;

namespace Conbase.Tests.Integration;

/// <summary>
/// Report Studio phase 4: the AI generator. The provider is scripted; everything else (model context, validation, repair, preview, query log,
/// history, budget) runs for real. The AI only proposes codes; the server checks them with the requester's rights and never saves.
/// </summary>
[Collection("api")]
public class StudioAiTests(ConbaseFactory f)
{
    private const string Url = "/api/studio/ai";
    private static string Period => DateTime.UtcNow.AddHours(7).ToString("yyyy-MM");

    private async Task ConfigureAsync(ApiClient admin, long tokenLimit = 10_000_000)
    {
        f.Llm.Reset();
        await admin.OkAsync(admin.PostAsync<ProviderDto>("/api/ai/admin/providers", new
        {
            providerCode = "COMPATIBLE", displayName = "LLM nội bộ", baseUrl = "https://llm.test/v1", apiKey = "sk-test-key-0123456789-STUD",
            defaultModel = "test-model", isActive = true, inputCostPerMTok = 2m, outputCostPerMTok = 10m,
        }));
        using (var db = f.OpenDb()) await db.ExecuteAsync("UPDATE ai.UsageBudget SET UsedTokens = 0, UsedCost = 0 WHERE PeriodMonth = @Period", new { Period });
        await admin.OkAsync(admin.PutAsync<BudgetDto>($"/api/ai/admin/budgets/{Period}", new { tokenLimit, costLimit = 1_000m }));
    }

    private static decimal? D(object? v) => v switch
    {
        null => null,
        JsonElement { ValueKind: JsonValueKind.Null } => null,
        JsonElement e => e.GetDecimal(),
        _ => Convert.ToDecimal(v),
    };
    private static decimal? Value(SemanticResult r, string code) => D(r.Rows.Single()[r.Columns.ToList().FindIndex(c => c.Code == code)]);

    private static string SystemOf(ScriptedLlm.Call c) => (string)(c.Body["messages"] as JsonArray)!.First(m => (string?)m!["role"] == "system")!["content"]!;
    private static IEnumerable<JsonNode> Messages(ScriptedLlm.Call c) => (c.Body["messages"] as JsonArray)!.Select(m => m!);

    private static object ReportDefinition(string project, bool withTable = false)
    {
        var sections = new List<object>
        {
            new { id = "kpi", type = "KPI", title = "Tổng quan", measures = new[] { "COST_COMMITTED", "BUDGET_APPROVED" } },
            new { id = "chart", type = "CHART", title = "Theo mã chi phí", chart = "BAR", measures = new[] { "COST_COMMITTED" }, dimensions = new[] { new { dimension = "COST_CODE" } } },
        };
        if (withTable) sections.Add(new { id = "tbl", type = "TABLE", title = "Theo dự án", measures = new[] { "COST_COMMITTED" }, dimensions = new[] { new { dimension = "PROJECT" } } });
        return new
        {
            parameters = new[] { new { code = "DU_AN", label = "Dự án", dimension = "PROJECT", op = "IN", defaultValues = new[] { project } } },
            sections,
        };
    }

    [Fact]
    public async Task A_request_becomes_a_validated_report_draft_previewed_as_the_user_and_nothing_is_saved()
    {
        var w = await SemanticLayerTests.WorldAsync(f);
        await ConfigureAsync(w.Admin);
        using var db = f.OpenDb();
        var reportsBefore = await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM rpt.Report");
        var logBefore = await db.ExecuteScalarAsync<long>("SELECT ISNULL(MAX(Id), 0) FROM rpt.QueryLog");

        // 1st answer uses a code that is not in the model → refused with the reason; the 2nd answer is valid
        f.Llm.ChatTool(StudioAiService.ToolName, new { title = "Lợi nhuận", definition = new { sections = new[] { new { id = "k", type = "KPI", measures = new[] { "LOI_NHUAN" } } } },
            mappings = Array.Empty<object>(), unmapped = Array.Empty<string>() }, "g1");
        f.Llm.ChatTool(StudioAiService.ToolName, new
        {
            title = "Chi phí cam kết dự án A",
            definition = ReportDefinition(w.A.ProjectCode),
            mappings = new object[]
            {
                new { term = "chi phí cam kết", code = "COST_COMMITTED", kind = "MEASURE", confidence = "HIGH" },
                new { term = "ngân sách", code = "BUDGET_APPROVED", kind = "MEASURE", confidence = "MEDIUM" },
                new { term = w.A.ProjectCode, code = "PROJECT", kind = "FILTER", confidence = "HIGH" },
                new { term = "theo hạng mục", code = "HANG_MUC", kind = "DIMENSION", confidence = "HIGH" },
            },
            unmapped = new[] { "lợi nhuận gộp" },
            assumptions = new[] { "Hiểu “hạng mục” là mã chi phí." },
            explanation = "Báo cáo gồm thẻ KPI và biểu đồ cột theo mã chi phí. Chi phí cam kết hiện là 66.000.000 đồng.",
        }, "g2");
        var r = await w.Admin.OkAsync(w.Admin.PostAsync<StudioAiResult>($"{Url}/generate", new
        {
            kind = "REPORT", prompt = $"Báo cáo chi phí cam kết so với ngân sách của dự án {w.A.ProjectCode} theo hạng mục, kèm lợi nhuận gộp",
        }));
        Assert.Equal("OK", r.Status);
        Assert.Equal("CREATE", r.Mode);
        Assert.Equal(2, r.Attempts);
        var calls = f.Llm.Calls.ToList();
        Assert.Equal(2, calls.Count);

        // the model saw only codes and descriptions of what this user may read – no data, no SQL
        var system = SystemOf(calls[0]);
        Assert.Contains("COST_COMMITTED", system);
        Assert.Contains("PAYABLE_OPEN", system);                          // the admin may read payables
        Assert.DoesNotContain("SELECT", system);
        Assert.DoesNotContain("66000000", system);
        Assert.DoesNotContain("vw_", system);
        var repair = Messages(calls[1]).Single(m => (string?)m["role"] == "tool");
        Assert.Contains("LOI_NHUAN", (string)repair["content"]!);
        Assert.Equal("g1", (string)repair["tool_call_id"]!);

        // server-side checks of the AI's own claims
        Assert.Contains(r.Mappings, m => m.Code == "HANG_MUC" && !m.Known);
        Assert.Contains(r.Warnings, x => x.Contains("HANG_MUC") && x.Contains("không có trong mô hình"));
        Assert.Contains(r.Warnings, x => x.Contains("ngân sách") && x.Contains("trung bình"));
        Assert.Contains(r.Warnings, x => x.Contains("lợi nhuận gộp"));
        Assert.Contains(r.Warnings, x => x.Contains("số liệu không kiểm chứng"));
        Assert.Equal("Báo cáo gồm thẻ KPI và biểu đồ cột theo mã chi phí.", r.Explanation);   // the invented number is gone
        Assert.Equal(["Hiểu “hạng mục” là mã chi phí."], r.Assumptions);
        Assert.Equal(["COST_COMMITTED", "BUDGET_APPROVED"], r.Lineage.Select(l => l.Code));
        Assert.All(r.Lineage, l => Assert.False(string.IsNullOrEmpty(l.Source ?? l.Expression)));
        Assert.Equal(2, r.Changes.Count);

        // numbers come from the preview, computed as the user from the documents
        Assert.Null(r.PreviewError);
        var kpi = r.ReportPreview!.Sections.Single(s => s.Id == "kpi").Result!;
        Assert.Equal(66_000_000m, Value(kpi, "COST_COMMITTED"));
        Assert.Equal(80_000_000m, Value(kpi, "BUDGET_APPROVED"));
        Assert.Equal(w.A.ProjectCode, r.Report!.Parameters!.Single().DefaultValues!.Single());

        // nothing saved; the preview is logged with origin AI; the request is in the history; usage is accounted
        Assert.Equal(reportsBefore, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM rpt.Report"));
        Assert.True(await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM rpt.QueryLog WHERE Id > @logBefore AND Origin = N'AI'", new { logBefore }) >= 2);
        var gen = await db.QuerySingleAsync<(string Status, int Attempts, string Mode, string? Result)>(
            "SELECT Status, Attempts, Mode, ResultDefinitionJson FROM rpt.AiGeneration WHERE Id = @Id", new { Id = r.GenerationId });
        Assert.Equal(("OK", 2, "CREATE"), (gen.Status, gen.Attempts, gen.Mode));
        Assert.Contains("COST_COMMITTED", gen.Result);
        Assert.True(await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM ai.UsageLog WHERE Feature = N'STUDIO_GENERATOR'") >= 1);

        // REFINE: the current draft goes along; the change summary is computed by the server
        f.Llm.Reset();
        f.Llm.ChatTool(StudioAiService.ToolName, new
        {
            title = "Chi phí cam kết dự án A", definition = ReportDefinition(w.A.ProjectCode, withTable: true),
            mappings = new[] { new { term = "bảng theo dự án", code = "PROJECT", kind = "DIMENSION", confidence = "HIGH" } }, unmapped = Array.Empty<string>(),
            explanation = "Thêm một bảng theo dự án.",
        });
        var refined = await w.Admin.OkAsync(w.Admin.PostAsync<StudioAiResult>($"{Url}/generate", new { kind = "REPORT", prompt = "Thêm bảng theo dự án", currentReport = r.Report }));
        Assert.Equal("REFINE", refined.Mode);
        Assert.Equal(["Thêm “Theo dự án” (TABLE)."], refined.Changes);
        var sent = (string)Messages(f.Llm.Calls.Single()).Single(m => (string?)m["role"] == "user")["content"]!;
        Assert.Contains("\"id\":\"chart\"", sent);
        Assert.Contains("Thêm bảng theo dự án", sent);

        // two invalid answers → INVALID, no draft
        f.Llm.Reset();
        for (var i = 0; i < 2; i++)
            f.Llm.ChatTool(StudioAiService.ToolName, new { definition = new { sections = new[] { new { id = "x", type = "CHART", chart = "BAR", measures = new[] { "COST_COMMITTED" } } } },
                mappings = Array.Empty<object>(), unmapped = Array.Empty<string>() }, $"b{i}");
        var bad = await w.Admin.OkAsync(w.Admin.PostAsync<StudioAiResult>($"{Url}/generate", new { kind = "REPORT", prompt = "Biểu đồ chi phí" }));
        Assert.Equal("INVALID", bad.Status);
        Assert.Null(bad.Report);
        Assert.Equal(2, f.Llm.Calls.Count);
        Assert.Equal("INVALID", await db.ExecuteScalarAsync<string>("SELECT Status FROM rpt.AiGeneration WHERE Id = @Id", new { Id = bad.GenerationId }));

        // input checks; a base definition the user could not save is refused before any model call
        f.Llm.Reset();
        Assert.Equal(HttpStatusCode.BadRequest, (await w.Admin.PostAsync<StudioAiResult>($"{Url}/generate", new { kind = "SQL", prompt = "x" })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await w.Admin.PostAsync<StudioAiResult>($"{Url}/generate", new { kind = "REPORT", prompt = "  " })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await w.Admin.PostAsync<StudioAiResult>($"{Url}/generate", new { kind = "REPORT", prompt = new string('a', 2001) })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await w.Admin.PostAsync<StudioAiResult>($"{Url}/generate",
            new { kind = "REPORT", prompt = "sửa", currentReport = new { sections = new[] { new { id = "k", type = "KPI", measures = new[] { "NOPE" } } } } })).Status);
        Assert.Empty(f.Llm.Calls);
    }

    [Fact]
    public async Task The_project_manager_gets_only_their_part_of_the_model_their_scope_in_the_preview_and_a_budget_stop()
    {
        var w = await SemanticLayerTests.WorldAsync(f);
        await ConfigureAsync(w.Admin);

        // payables are not in the PM's model; when the AI uses them anyway the server refuses with the PM's rights (twice → INVALID)
        for (var i = 0; i < 2; i++)
            f.Llm.ChatTool(StudioAiService.ToolName, new { definition = new { widgets = new[] { new { id = "p", type = "KPI", measures = new[] { "PAYABLE_OPEN" } } } },
                mappings = new[] { new { term = "công nợ", code = "PAYABLE_OPEN", kind = "MEASURE", confidence = "HIGH" } }, unmapped = Array.Empty<string>() }, $"p{i}");
        var denied = await w.Pm.OkAsync(w.Pm.PostAsync<StudioAiResult>($"{Url}/generate", new { kind = "DASHBOARD", prompt = "Dashboard công nợ nhà cung cấp" }));
        Assert.Equal("INVALID", denied.Status);
        Assert.Null(denied.Dashboard);
        var system = SystemOf(f.Llm.Calls.First());
        Assert.Contains("COST_COMMITTED", system);
        Assert.DoesNotContain("PAYABLE_OPEN", system);

        // a valid dashboard over both projects: the preview shows only the PM's project; drill-through set by the AI is removed
        f.Llm.Reset();
        f.Llm.ChatTool(StudioAiService.ToolName, new
        {
            title = "Chi phí các dự án",
            definition = new
            {
                filters = new[] { new { code = "DU_AN", label = "Dự án", dimension = "PROJECT", op = "IN", defaultValues = new[] { w.A.ProjectCode, w.B.ProjectCode } } },
                widgets = new object[]
                {
                    new { id = "kpi", type = "KPI", title = "Cam kết", measures = new[] { "COST_COMMITTED" }, span = 12 },
                    new { id = "bar", type = "BAR", title = "Theo dự án", measures = new[] { "COST_COMMITTED" }, dimensions = new[] { new { dimension = "PROJECT" } },
                        drillPath = new[] { new { dimension = "COST_CODE" } }, drillReportId = 999999, drillReportParameter = "DU_AN" },
                },
            },
            mappings = new[] { new { term = "chi phí", code = "COST_COMMITTED", kind = "MEASURE", confidence = "HIGH" } },
            unmapped = Array.Empty<string>(),
        });
        var ok = await w.Pm.OkAsync(w.Pm.PostAsync<StudioAiResult>($"{Url}/generate", new { kind = "DASHBOARD", prompt = "Dashboard chi phí cam kết các dự án, đi sâu theo mã chi phí" }));
        Assert.Equal("OK", ok.Status);
        Assert.Null(ok.Dashboard!.Widgets.Single(x => x.Id == "bar").DrillReportId);
        var kpi = ok.DashboardPreview!.Widgets.Single(x => x.Id == "kpi").Result!;
        Assert.Equal(66_000_000m, Value(kpi, "COST_COMMITTED"));         // project B (10M) is outside the PM's scope
        var bar = ok.DashboardPreview.Widgets.Single(x => x.Id == "bar").Result!;
        Assert.Single(bar.Rows);

        // no rights to build dashboards → refused before any model call; history is per user
        var eng = await TestData.CreateUserAsync(f, w.Admin, "aistudioeng", [("SITE_ENGINEER", "PROJECT", w.A.Id)]);
        var engApi = await f.LoginAsync(eng.UserName, TestData.Password);
        f.Llm.Reset();
        Assert.Equal(HttpStatusCode.Forbidden, (await engApi.PostAsync<StudioAiResult>($"{Url}/generate", new { kind = "DASHBOARD", prompt = "x" })).Status);
        Assert.Empty(f.Llm.Calls);
        var history = await w.Pm.OkAsync(w.Pm.GetAsync<List<AiGenerationRow>>($"{Url}/history"));
        Assert.Contains(history, h => h.Id == ok.GenerationId && h.Status == "OK" && h.TargetKind == "DASHBOARD");
        Assert.Contains(history, h => h.Id == denied.GenerationId && h.Status == "INVALID");
        var adminHistory = await w.Admin.OkAsync(w.Admin.GetAsync<List<AiGenerationRow>>($"{Url}/history"));
        Assert.DoesNotContain(adminHistory, h => h.Id == ok.GenerationId);

        // budget used up → stopped before calling the model
        await ConfigureAsync(w.Admin, tokenLimit: 10);
        using (var db = f.OpenDb()) await db.ExecuteAsync("UPDATE ai.UsageBudget SET UsedTokens = 50 WHERE PeriodMonth = @Period", new { Period });
        var stopped = await w.Pm.OkAsync(w.Pm.PostAsync<StudioAiResult>($"{Url}/generate", new { kind = "DASHBOARD", prompt = "Dashboard chi phí" }));
        Assert.Equal("BUDGET", stopped.Status);
        Assert.Empty(f.Llm.Calls);
        await ConfigureAsync(w.Admin);
    }
}

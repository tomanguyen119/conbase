using System.Net;
using System.Text.Json.Nodes;
using Conbase.Application.Ai;
using Conbase.Application.Analytics.Semantic;
using Conbase.Application.Purchasing;
using Conbase.Tests.Infrastructure;
using Dapper;

namespace Conbase.Tests.Integration;

/// <summary>
/// Report Studio phase 7: advanced analytics on real documents. Purchase orders are created and approved through the business APIs with order
/// dates in past months (no inserted numbers); forecasts, anomalies, variance and cross-module recommendations are checked against those
/// documents and the requesting user's rights. The AI provider is scripted: it only receives the computed facts.
/// </summary>
[Collection("api")]
public class StudioInsightTests(ConbaseFactory f)
{
    private const string Url = "/api/studio/insights";
    private static DateOnly ThisMonth { get { var d = DateTime.UtcNow.AddHours(7); return new DateOnly(d.Year, d.Month, 1); } }
    private static string Ym(DateOnly d) => d.ToString("yyyy-MM");

    private static async Task PoAsync(ApiClient admin, ApiClient director, long projectId, long supplierId, long materialId, decimal qty, decimal price, DateOnly orderDate)
    {
        var po = await admin.OkAsync(admin.PostAsync<PoDetail>("/api/purchase-orders", new
        {
            projectId, supplierPartnerId = supplierId, currencyCode = "VND", orderDate,
            lines = new[] { new { materialId, quantity = qty, unitPrice = price, vatRate = 10m } },
        }));
        po = await admin.OkAsync(admin.PostAsync<PoDetail>($"/api/purchase-orders/{po.Id}/submit", null));
        await Commercial.ApproveAsync(director, po.WorkflowInstanceId!.Value);
    }

    private static Task<ApiClient.Result<InsightResult>> Analyze(ApiClient api, object body) => api.PostAsync<InsightResult>($"{Url}/analyze", body);
    private static object[] Only(params string[] projects) => [new { dimension = "PROJECT", op = "IN", values = projects }];

    [Fact]
    public async Task Forecast_anomaly_and_variance_come_from_the_documents_and_say_what_is_a_forecast()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var investor = await TestData.CreateInvestorAsync(admin);
        var a = await TestData.CreateProjectAsync(admin, investor.Id);
        var b = await TestData.CreateProjectAsync(admin, investor.Id);
        var c = await TestData.CreateProjectAsync(admin, investor.Id);
        var steel = await Commercial.ActiveMaterialAsync(admin, "Thép dự báo " + TestData.Unique("I"));
        var (supplier, _) = await Commercial.SupplierAsync(f, admin, "NCC dự báo " + TestData.Unique("S"));
        var m0 = ThisMonth;
        // A: 8 complete months growing by 10M (10M … 80M) → a clear trend
        for (var i = 8; i >= 1; i--)
            await PoAsync(admin, director, a.Id, supplier.PartnerId, steel.Id, 10m * (9 - i), 1_000_000m, m0.AddMonths(-i).AddDays(4));
        // B: 7 months around 10M with one spike of 60M three months ago
        decimal[] bValues = [10, 11, 9, 60, 10, 12, 10];
        for (var i = 0; i < bValues.Length; i++)
            await PoAsync(admin, director, b.Id, supplier.PartnerId, steel.Id, bValues[i], 1_000_000m, m0.AddMonths(-(7 - i)).AddDays(9));
        // C: only 2 months of data
        await PoAsync(admin, director, c.Id, supplier.PartnerId, steel.Id, 5m, 1_000_000m, m0.AddMonths(-2));
        await PoAsync(admin, director, c.Id, supplier.PartnerId, steel.Id, 6m, 1_000_000m, m0.AddMonths(-1));
        using var db = f.OpenDb();
        var logBefore = await db.ExecuteScalarAsync<long>("SELECT ISNULL(MAX(Id), 0) FROM rpt.QueryLog");

        // ---- forecast: history from the documents, forecast labelled and separate from actuals
        var fc = await admin.OkAsync(Analyze(admin, new { kind = "FORECAST", measure = "PO_VALUE", months = 12, horizon = 3, filters = Only(a.ProjectCode) }));
        Assert.Equal(("OK", "UP", true), (fc.Status, fc.Forecast!.Trend, fc.Forecast.Reliable));
        Assert.Equal(8, fc.Forecast.UsedMonths);                       // the 4 empty months before the first order are not “zero activity”
        Assert.Contains(fc.Warnings, x => x.Contains("Dữ liệu bắt đầu từ"));
        Assert.Equal(10_000_000m, fc.Forecast.SlopePerMonth);
        var actual = fc.Forecast.Points.Where(p => p.Kind == "ACTUAL").ToList();
        Assert.Equal(Enumerable.Range(1, 8).Select(i => (decimal?)(i * 10_000_000m)), actual.Select(p => p.Actual));
        var future = fc.Forecast.Points.Where(p => p.Kind != "ACTUAL").ToList();
        Assert.Equal(["PARTIAL", "FORECAST", "FORECAST"], future.Select(p => p.Kind));
        Assert.Equal([Ym(m0), Ym(m0.AddMonths(1)), Ym(m0.AddMonths(2))], future.Select(p => p.Period));
        Assert.Equal([90_000_000m, 100_000_000m, 110_000_000m], future.Select(p => p.Forecast!.Value));
        Assert.Null(future[1].Actual);                                   // a forecast is never an actual
        Assert.Equal(300_000_000m, fc.Forecast.ForecastTotal);
        Assert.Contains(fc.Findings, x => x.Text.StartsWith("DỰ BÁO (không phải số thực tế)") && x.Text.Contains("300.000.000"));
        Assert.Contains(fc.Lineage, l => l.MeasureCode == "PO_VALUE" && l.SourceCode == "PURCHASE_ORDER");

        var few = await admin.OkAsync(Analyze(admin, new { kind = "FORECAST", measure = "PO_VALUE", filters = Only(c.ProjectCode) }));
        Assert.Equal("INSUFFICIENT", few.Status);
        Assert.All(few.Forecast!.Points, p => Assert.Null(p.Forecast));  // no forecast numbers are made up
        Assert.Contains("chưa đủ để dự báo", few.Summary);

        // ---- anomaly over time: the spike month, against the median
        var an = await admin.OkAsync(Analyze(admin, new { kind = "ANOMALY", measure = "PO_VALUE", dimension = "TIME", months = 12, filters = Only(b.ProjectCode) }));
        var spike = Assert.Single(an.Anomalies!.Items);
        Assert.Equal((60_000_000m, 10_000_000m, "HIGH"), (spike.Value, spike.Expected, spike.Direction));
        Assert.Equal(m0.AddMonths(-4).ToString("MM/yyyy"), spike.Label);
        Assert.Equal(7, an.Anomalies.Evaluated);
        Assert.Single(an.Recommendations);
        Assert.Contains("Đối chiếu chứng từ", an.Recommendations[0].Action);

        // ---- variance: last month vs the month before, by project, contributions add up
        var va = await admin.OkAsync(Analyze(admin, new
        {
            kind = "VARIANCE", measure = "PO_VALUE", dimension = "PROJECT", periodA = Ym(m0.AddMonths(-2)), periodB = Ym(m0.AddMonths(-1)),
            filters = Only(a.ProjectCode, b.ProjectCode, c.ProjectCode),
        }));
        // A 70 → 80, B 12 → 10, C 5 → 6
        Assert.Equal((87_000_000m, 96_000_000m, 9_000_000m), (va.Variance!.TotalA, va.Variance.TotalB, va.Variance.TotalDelta));
        var top = va.Variance.Items[0];
        Assert.Equal((a.ProjectCode, 10_000_000m), (top.Key, top.Delta));
        Assert.Equal(111.1m, top.SharePct);
        Assert.Equal(100m, va.Variance.Items.Sum(i => i.SharePct));
        Assert.Contains(va.Findings, x => x.Text.StartsWith("Đóng góp chính") && x.Text.Contains("10.000.000"));
        Assert.Contains(va.Findings, x => x.Text.StartsWith("Ngược chiều lớn nhất") && x.Text.Contains("-2.000.000"));

        // ---- every analysis ran through the read-only engine and is logged; the user's history holds the runs
        Assert.True(await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM rpt.QueryLog WHERE Id > @logBefore AND Origin = N'INSIGHT'", new { logBefore }) >= 5);
        var history = await admin.OkAsync(admin.GetAsync<List<InsightRunRow>>($"{Url}/history"));
        Assert.Contains(history, h => h.Kind == "VARIANCE" && h.Status == "OK");
        Assert.Contains(history, h => h.Kind == "FORECAST" && h.Status == "INSUFFICIENT");

        // ---- validation
        Assert.Equal(HttpStatusCode.BadRequest, (await Analyze(admin, new { kind = "GUESS", measure = "PO_VALUE" })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await Analyze(admin, new { kind = "FORECAST", measure = "PO_VALUE", months = 3 })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await Analyze(admin, new { kind = "FORECAST", measure = "PO_VALUE", horizon = 24 })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await Analyze(admin, new { kind = "FORECAST", measure = "PO_VALUE", filters = new[] { new { dimension = "TIME", op = "GTE", value = "2020-01-01" } } })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await Analyze(admin, new { kind = "FORECAST", measure = "KHONG_CO" })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await Analyze(admin, new { kind = "VARIANCE", measure = "PO_VALUE", periodA = "2026-13" })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await Analyze(admin, new { kind = "ANOMALY", measure = "PO_VALUE", dimension = "PROJECT", groupBy = "PROJECT" })).Status);
        var eng = await TestData.CreateUserAsync(f, admin, "inseng", [("SITE_ENGINEER", "PROJECT", a.Id)]);
        var engApi = await f.LoginAsync(eng.UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await Analyze(engApi, new { kind = "FORECAST", measure = "PO_VALUE" })).Status);
    }

    [Fact]
    public async Task Supplier_prices_are_compared_within_the_same_material()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var investor = await TestData.CreateInvestorAsync(admin);
        var p = await TestData.CreateProjectAsync(admin, investor.Id);
        var cement = await Commercial.ActiveMaterialAsync(admin, "Xi măng giá " + TestData.Unique("I"));
        var sand = await Commercial.ActiveMaterialAsync(admin, "Cát giá " + TestData.Unique("I"));
        var suppliers = new List<long>();
        for (var i = 0; i < 4; i++) suppliers.Add((await Commercial.SupplierAsync(f, admin, $"NCC giá {i} " + TestData.Unique("S"))).Approved.PartnerId);
        decimal[] prices = [100_000, 102_000, 98_000, 150_000];
        for (var i = 0; i < 4; i++) await PoAsync(admin, director, p.Id, suppliers[i], cement.Id, 10m, prices[i], ThisMonth);
        // sand: only two suppliers → not enough peers, said so
        await PoAsync(admin, director, p.Id, suppliers[0], sand.Id, 10m, 300_000m, ThisMonth);
        await PoAsync(admin, director, p.Id, suppliers[1], sand.Id, 10m, 900_000m, ThisMonth);

        var r = await admin.OkAsync(Analyze(admin, new { kind = "ANOMALY", measure = "AVG_PURCHASE_PRICE", dimension = "PARTNER", groupBy = "MATERIAL", filters = Only(p.ProjectCode) }));
        var x = Assert.Single(r.Anomalies!.Items);
        Assert.Equal(("PEERS", 2, 1), (r.Anomalies.Mode, r.Anomalies.Groups, r.Anomalies.SkippedGroups));
        Assert.Equal((150_000m, 101_000m, 48.5m, "HIGH"), (x.Value, x.Expected, x.DeviationPct, x.Direction));
        Assert.Contains(cement.MaterialName, x.GroupLabel);
        Assert.Contains("NCC giá 3", x.Label);
        Assert.Contains(r.Warnings, w => w.Contains("1 nhóm có dưới 3 giá trị"));
        Assert.Contains("quy trình mua hàng", r.Recommendations.Single().Action);   // advice; the system changes nothing
    }

    [Fact]
    public async Task Cross_module_recommendations_use_only_what_the_user_may_see_and_the_ai_only_rewrites_the_facts()
    {
        var w = await SemanticLayerTests.WorldAsync(f);
        var (supplier, _) = await Commercial.SupplierAsync(f, w.Admin, "NCC vượt ngân sách " + TestData.Unique("S"));
        await Ops.ApprovedPoAsync(w.Admin, w.Director, w.A.Id, supplier.PartnerId, w.MaterialId, 200m, 100_000m);   // A: 66M + 20M = 86M > 80M
        var body = new { kind = "CROSS_MODULE", dimension = "PROJECT", filters = Only(w.A.ProjectCode, w.B.ProjectCode) };

        var admin = await w.Admin.OkAsync(Analyze(w.Admin, body));
        Assert.Equal(2, admin.Cross!.Rows.Count);
        var over = admin.Recommendations.Single(r => r.Code == "COMMITTED_OVER_BUDGET");
        Assert.Equal((w.A.ProjectCode, "CRITICAL"), (over.MemberKey, over.Severity));
        Assert.Equal([86_000_000m, 80_000_000m], over.Evidence.Select(e => e.Value!.Value));
        Assert.Contains("86.000.000", over.Detail);
        Assert.Equal(w.B.ProjectCode, admin.Recommendations.Single(r => r.Code == "NO_BUDGET").MemberKey);
        Assert.Equal("CRITICAL", admin.Cross.Rows[0].Worst);
        Assert.Contains(admin.Warnings, x => x.Contains("không tự thực hiện"));
        Assert.Empty(admin.Denied);

        // the PM: only their project; measures they may not read are named, never used
        var pm = await w.Pm.OkAsync(Analyze(w.Pm, body));
        Assert.Equal(w.A.ProjectCode, Assert.Single(pm.Cross!.Rows).Key);
        Assert.DoesNotContain(pm.Recommendations, r => r.MemberKey == w.B.ProjectCode);
        Assert.Contains(pm.Recommendations, r => r.Code == "COMMITTED_OVER_BUDGET");
        Assert.NotEmpty(pm.Denied);
        Assert.DoesNotContain(pm.Cross.Measures, m => m.Code == "PAYABLE_OVERDUE");
        Assert.Contains(pm.Warnings, x => x.StartsWith("Không có quyền xem"));

        // ---- AI narrative: facts only; invented numbers / uncited points dropped; usage and history recorded
        f.Llm.Reset();
        await w.Admin.OkAsync(w.Admin.PostAsync<ProviderDto>("/api/ai/admin/providers", new
        {
            providerCode = "COMPATIBLE", displayName = "LLM nội bộ", baseUrl = "https://llm.test/v1", apiKey = "sk-test-key-0123456789-INSI",
            defaultModel = "test-model", isActive = true, inputCostPerMTok = 2m, outputCostPerMTok = 10m,
        }));
        var period = DateTime.UtcNow.AddHours(7).ToString("yyyy-MM");
        using (var db0 = f.OpenDb()) await db0.ExecuteAsync("UPDATE ai.UsageBudget SET UsedTokens = 0, UsedCost = 0 WHERE PeriodMonth = @period", new { period });
        await w.Admin.OkAsync(w.Admin.PutAsync<BudgetDto>($"/api/ai/admin/budgets/{period}", new { tokenLimit = 10_000_000, costLimit = 1_000m }));
        var pmFacts = await w.Pm.OkAsync(Analyze(w.Pm, body));
        var rOver = pmFacts.Recommendations.Single(r => r.Code == "COMMITTED_OVER_BUDGET").Id;
        f.Llm.ChatTool(StudioInsightService.ToolName, new
        {
            summary = "Dự án đang có cam kết vượt ngân sách. Lợi nhuận dự kiến giảm 15.000.000.",
            points = new object[]
            {
                new { text = "Cam kết 86.000.000 đã vượt ngân sách 80.000.000, cần rà soát.", facts = new[] { rOver } },
                new { text = "Nên cắt giảm 7.500.000 chi phí.", facts = new[] { rOver } },
                new { text = "Cần trình duyệt điều chỉnh ngân sách.", facts = Array.Empty<string>() },
            },
        }, "ins1");
        var narrated = await w.Pm.OkAsync(Analyze(w.Pm, new { kind = "CROSS_MODULE", dimension = "PROJECT", filters = Only(w.A.ProjectCode, w.B.ProjectCode), explain = true }));
        var n = narrated.Narrative!;
        Assert.Equal("OK", n.Status);
        Assert.Equal("Dự án đang có cam kết vượt ngân sách.", n.Summary);
        Assert.Equal([rOver], Assert.Single(n.Points).Facts);
        Assert.Contains("Đã bỏ 3 ý", n.Message);
        var call = Assert.Single(f.Llm.Calls);
        var sent = call.Body.ToJsonString();
        Assert.Contains("86.000.000", sent);
        Assert.DoesNotContain(w.B.ProjectCode, sent);                      // nothing outside the PM's rights reaches the model
        Assert.DoesNotContain("SELECT", sent, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("vw_", sent);
        using var db = f.OpenDb();
        Assert.True(await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM ai.UsageLog WHERE Feature = N'STUDIO_INSIGHT' AND CreatedAt > DATEADD(MINUTE, -5, SYSUTCDATETIME())") >= 1);
        var run = await db.QuerySingleAsync<(string NarrativeStatus, string Narrative, int RecommendationCount)>(
            "SELECT NarrativeStatus, Narrative, RecommendationCount FROM rpt.InsightRun WHERE Id = @id", new { id = narrated.RunId });
        Assert.Equal("OK", run.NarrativeStatus);
        Assert.DoesNotContain("7.500.000", run.Narrative); Assert.DoesNotContain("15.000.000", run.Narrative);
        Assert.Equal(pmFacts.Recommendations.Count, run.RecommendationCount);
        // the PM's history does not show the admin's runs
        var pmHistory = await w.Pm.OkAsync(w.Pm.GetAsync<List<InsightRunRow>>($"{Url}/history"));
        Assert.Equal(3, pmHistory.Count);
    }

    [Fact]
    public async Task Ceo_dashboard_runs_analysis_widgets_as_the_viewer()
    {
        var w = await SemanticLayerTests.WorldAsync(f);
        var (supplier, _) = await Commercial.SupplierAsync(f, w.Admin, "NCC CEO " + TestData.Unique("S"));
        await Ops.ApprovedPoAsync(w.Admin, w.Director, w.A.Id, supplier.PartnerId, w.MaterialId, 200m, 100_000m);
        const string Dash = "/api/studio/dashboards";
        var templates = await w.Admin.OkAsync(w.Admin.GetAsync<List<DashboardTemplateDto>>($"{Dash}/templates"));
        Assert.Contains(templates, t => t.Code == "CFO" && t.Widgets.Any(x => x.Type == "INSIGHT"));
        var made = await w.Admin.OkAsync(w.Admin.PostAsync<DashboardFromTemplateResult>($"{Dash}/from-template", new { templateCode = "CEO", dashboardName = "CEO " + TestData.Unique("D") }));
        Assert.Empty(made.Omitted);
        var pmId = (await w.Pm.OkAsync(w.Pm.GetAsync<System.Text.Json.JsonElement>("/api/auth/me"))).GetProperty("userId").GetInt64();
        await w.Admin.OkAsync(w.Admin.PutAsync<StudioDashboardDetail>($"{Dash}/{made.Dashboard.Id}/shares", new[] { new { userId = pmId, roleId = (long?)null, canEdit = false } }));
        var state = new { filters = new Dictionary<string, object> { ["PROJECT"] = new { values = new[] { w.A.ProjectCode, w.B.ProjectCode } } } };

        var run = await w.Admin.OkAsync(w.Admin.PostAsync<StudioDashboardRun>($"{Dash}/{made.Dashboard.Id}/run", state));
        var health = run.Widgets.Single(x => x.Id == "health");
        Assert.Equal("INSIGHT", health.Type);
        Assert.Contains(health.Insight!.Recommendations, r => r.Code == "COMMITTED_OVER_BUDGET" && r.MemberKey == w.A.ProjectCode);
        Assert.Contains(health.Insight.Recommendations, r => r.MemberKey == w.B.ProjectCode);
        Assert.NotNull(run.Widgets.Single(x => x.Id == "cost-forecast").Insight!.Forecast);

        var pmRun = await w.Pm.OkAsync(w.Pm.PostAsync<StudioDashboardRun>($"{Dash}/{made.Dashboard.Id}/run", state));
        var pmHealth = pmRun.Widgets.Single(x => x.Id == "health").Insight!;
        Assert.DoesNotContain(pmHealth.Recommendations, r => r.MemberKey == w.B.ProjectCode);
        Assert.Contains(pmHealth.Recommendations, r => r.Code == "COMMITTED_OVER_BUDGET");

        // an analysis widget is validated like the others
        var bad = await w.Admin.PostAsync<StudioDashboardDetail>(Dash, new
        {
            dashboardName = "Sai " + TestData.Unique("D"),
            definition = new { widgets = new[] { new { id = "f", type = "INSIGHT", measures = new[] { "PO_VALUE" }, dimensions = new[] { new { dimension = "PROJECT" } }, insight = new { kind = "FORECAST" } } } },
        });
        Assert.Equal(HttpStatusCode.BadRequest, bad.Status);
        var noKind = await w.Admin.PostAsync<StudioDashboardDetail>(Dash, new
        {
            dashboardName = "Sai " + TestData.Unique("D"),
            definition = new { widgets = new[] { new { id = "f", type = "INSIGHT", measures = new[] { "PO_VALUE" } } } },
        });
        Assert.Equal(HttpStatusCode.BadRequest, noKind.Status);
        await w.Admin.OkAsync(w.Admin.DeleteAsync<bool>($"{Dash}/{made.Dashboard.Id}"));
    }
}

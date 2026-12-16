using System.Net;
using Conbase.Application.AiOs;
using Conbase.Application.Construction;
using Conbase.Application.Estimates;
using Conbase.Application.Finance;
using Conbase.Application.Purchasing;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// V067 – cost settlement of a WBS item (with what is under it) or of the project, approved by workflow; the cost gate then refuses new cost on the settled
/// scope (WBS_SETTLED), allocations cannot move cost into / out of it, and a reopen request (reason + approval) opens it again. Report Studio sources and
/// the read-only AI tools of project cost management.
/// </summary>
[Collection("api")]
public class CostSettlementTests(ConbaseFactory f)
{
    private static readonly string Today = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd");

    private static async Task<WbsItemDto> WbsAsync(ApiClient api, long projectId, string code, string name, long? parentId = null) =>
        (await api.OkAsync(api.PostAsync<ProjectProgress>($"/api/projects/{projectId}/wbs", new { parentId, wbsCode = code, wbsName = name, weight = 1m })))
        .Items.Single(i => i.WbsCode == code);

    [Fact]
    public async Task Settled_wbs_refuses_new_cost_until_an_approved_reopen()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var accountant = await Fin.AccountantAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var engUser = await TestData.CreateUserAsync(f, admin, "ks", [("SITE_ENGINEER", "PROJECT", project.Id)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);
        var w1 = await WbsAsync(admin, project.Id, "01", "Phần ngầm");
        var w11 = await WbsAsync(admin, project.Id, "01.01", "Móng", w1.Id);
        var w2 = await WbsAsync(admin, project.Id, "02", "Phần thân");
        var code = await admin.OkAsync(admin.PostAsync<CostCodeDto>("/api/boqs/cost-codes", new { costCode = TestData.Unique("QT"), costName = "Vật liệu", costElement = "MATERIAL" }));
        var listUrl = $"/api/projects/{project.Id}/cost-settlements";

        var budget = await admin.OkAsync(admin.PostAsync<BudgetDetail>($"/api/projects/{project.Id}/budgets", null));
        budget = await admin.OkAsync(admin.PutAsync<BudgetDetail>($"/api/budgets/{budget.Id}", new
        {
            lines = new object[]
            {
                new { costCodeId = code.Id, wbsItemId = w11.Id, description = "Móng", amount = 100_000_000m },
                new { costCodeId = code.Id, wbsItemId = w2.Id, description = "Thân", amount = 200_000_000m },
            },
            rowVersion = budget.RowVersion,
        }));
        budget = await admin.OkAsync(admin.PostAsync<BudgetDetail>($"/api/budgets/{budget.Id}/submit", null));
        await Commercial.ApproveAsync(director, budget.WorkflowInstanceId!.Value);

        var cement = await Commercial.ActiveMaterialAsync(admin, "Xi măng " + TestData.Unique("X"));
        var (supplier, _) = await Commercial.SupplierAsync(f, admin, "NCC " + TestData.Unique("S"));
        async Task<PoDetail> PoAsync(long wbsItemId, decimal qty)
        {
            var po = await admin.OkAsync(admin.PostAsync<PoDetail>("/api/purchase-orders", new
            {
                projectId = project.Id, supplierPartnerId = supplier.PartnerId, currencyCode = "VND",
                lines = new[] { new { materialId = cement.Id, quantity = qty, unitPrice = 60_000m, vatRate = 10m, costCodeId = (long?)code.Id } },
            }));
            await admin.OkAsync(admin.PostAsync<CostSourceDetail>($"/api/projects/{project.Id}/cost-allocation", new
            {
                sourceType = "PO", sourceId = po.Id, method = "RATIO", reason = (string?)null, expectedVersionNo = (int?)null,
                lines = new[] { new { wbsItemId = (long?)wbsItemId, costCodeId = (long?)null, basisValue = 100m, note = (string?)null } },
            }));
            return await admin.OkAsync(admin.PostAsync<PoDetail>($"/api/purchase-orders/{po.Id}/submit", null));
        }
        async Task<ApiClient.Result<Conbase.Application.Workflow.InstanceDetail>> ActAsync(long instanceId, string action)
        {
            var tasks = await director.OkAsync(director.GetAsync<PagedResult<Conbase.Application.Workflow.TaskListItem>>("/api/workflow/tasks?pageSize=200"));
            var task = tasks.Items.Single(t => t.InstanceId == instanceId);
            return await director.PostAsync<Conbase.Application.Workflow.InstanceDetail>($"/api/workflow/tasks/{task.TaskId}/act", new { action, comment = "Ý kiến" });
        }
        var po1 = await PoAsync(w11.Id, 1_000m);                       // 60 000 000 committed on 01.01
        await Commercial.ApproveAsync(director, po1.WorkflowInstanceId!.Value);
        var po2 = await PoAsync(w11.Id, 100m);                         // allocated to 01.01, waiting for approval when 01 gets settled

        // ---- rights: the site engineer (no fin.report.view / fin.budget.manage) can neither read nor prepare; dates in the future refused
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.GetAsync<CostSettlementOverview>(listUrl)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<CostSettlementDetail>(listUrl, new { wbsItemId = w1.Id, asOfDate = Today })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CostSettlementDetail>(listUrl,
            new { wbsItemId = w1.Id, asOfDate = DateOnly.FromDateTime(DateTime.Today).AddDays(5).ToString("yyyy-MM-dd") })).Status);
        var other = await Fin.ActiveProjectAsync(f, admin, director);
        var foreign = await WbsAsync(admin, other.Id, "01", "WBS dự án khác");
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CostSettlementDetail>(listUrl, new { wbsItemId = foreign.Id, asOfDate = Today })).Status);

        // ---- draft on 01 covers 01.01: live lines from cost control, warnings for the open commitment
        var s = await accountant.OkAsync(accountant.PostAsync<CostSettlementDetail>(listUrl, new { wbsItemId = w1.Id, asOfDate = Today, note = "Xong phần ngầm" }));
        Assert.Equal(("DRAFT", true, "01"), (s.Head.Status, s.Live, s.Head.WbsCode));
        Assert.StartsWith("QTCP-", s.Head.SettlementNo);
        var line = Assert.Single(s.Lines);
        Assert.Equal((w11.Id, 100_000_000m, 60_000_000m), (line.WbsItemId, line.Budget, line.Committed));
        Assert.Contains(s.Warnings, w => w.Code == "OPEN_COMMITMENT");
        // overlapping scopes are refused: the child, and the whole project
        Assert.Equal("SETTLEMENT_OVERLAP", (await accountant.PostAsync<CostSettlementDetail>(listUrl, new { wbsItemId = w11.Id, asOfDate = Today })).Error!.Code);
        Assert.Equal("SETTLEMENT_OVERLAP", (await accountant.PostAsync<CostSettlementDetail>(listUrl, new { wbsItemId = (long?)null, asOfDate = Today })).Error!.Code);
        // stale row version refused; edit the note
        Assert.Equal(HttpStatusCode.Conflict, (await accountant.PutAsync<CostSettlementDetail>($"/api/cost-settlements/{s.Head.Id}",
            new { asOfDate = Today, note = "x", rowVersion = "AAAAAAAAAAA=" })).Status);
        s = await accountant.OkAsync(accountant.PutAsync<CostSettlementDetail>($"/api/cost-settlements/{s.Head.Id}",
            new { asOfDate = Today, note = "Quyết toán phần ngầm", rowVersion = s.Head.RowVersion }));

        // ---- submit freezes the lines; returned by the approver → draft; submit again and approve
        s = await accountant.OkAsync(accountant.PostAsync<CostSettlementDetail>($"/api/cost-settlements/{s.Head.Id}/submit", new { rowVersion = s.Head.RowVersion }));
        Assert.Equal(("PENDING_APPROVAL", false, 60_000_000m), (s.Head.Status, s.Live, s.Head.Committed));
        (await ActAsync(s.Head.WorkflowInstanceId!.Value, "RETURN")).Error.ShouldBeNull();
        s = await accountant.OkAsync(accountant.GetAsync<CostSettlementDetail>($"/api/cost-settlements/{s.Head.Id}"));
        Assert.Equal("DRAFT", s.Head.Status);
        s = await accountant.OkAsync(accountant.PostAsync<CostSettlementDetail>($"/api/cost-settlements/{s.Head.Id}/submit", new { rowVersion = s.Head.RowVersion }));
        await Commercial.ApproveAsync(director, s.Head.WorkflowInstanceId!.Value);
        s = await accountant.OkAsync(accountant.GetAsync<CostSettlementDetail>($"/api/cost-settlements/{s.Head.Id}"));
        Assert.Equal("APPROVED", s.Head.Status);
        Assert.NotNull(s.Head.ApprovedAt);
        var overview = await accountant.OkAsync(accountant.GetAsync<CostSettlementOverview>(listUrl));
        Assert.Equal([w1.Id, w11.Id], overview.ClosedWbsItemIds.Order().ToArray());
        Assert.False(overview.ProjectClosed);

        // ---- the gate: the PO on 01.01 is refused at approval; on 02 it passes
        var refused = await ActAsync(po2.WorkflowInstanceId!.Value, "APPROVE");
        Assert.Equal("WBS_SETTLED", refused.Error!.Code);
        Assert.Contains(s.Head.SettlementNo, refused.Error.Message);
        Assert.NotEqual("APPROVED", (await admin.OkAsync(admin.GetAsync<PoDetail>($"/api/purchase-orders/{po2.Id}"))).Status);
        var po3 = await PoAsync(w2.Id, 100m);
        await Commercial.ApproveAsync(director, po3.WorkflowInstanceId!.Value);
        // allocations cannot move cost out of (or into) the settled scope
        var moveOut = await admin.PostAsync<CostSourceDetail>($"/api/projects/{project.Id}/cost-allocation", new
        {
            sourceType = "PO", sourceId = po1.Id, method = "RATIO", reason = "Chuyển sang thân", expectedVersionNo = (int?)1,
            lines = new[] { new { wbsItemId = (long?)w2.Id, costCodeId = (long?)null, basisValue = 100m, note = (string?)null } },
        });
        Assert.Equal("WBS_SETTLED", moveOut.Error!.Code);
        var moveIn = await admin.PostAsync<CostSourceDetail>($"/api/projects/{project.Id}/cost-allocation", new
        {
            sourceType = "PO", sourceId = po3.Id, method = "RATIO", reason = "Chuyển sang móng", expectedVersionNo = (int?)1,
            lines = new[] { new { wbsItemId = (long?)w11.Id, costCodeId = (long?)null, basisValue = 100m, note = (string?)null } },
        });
        Assert.Equal("WBS_SETTLED", moveIn.Error!.Code);
        // the cost control figures are unchanged by the settlement (nothing rewritten)
        var cc = await accountant.OkAsync(accountant.GetAsync<CostControl>($"/api/projects/{project.Id}/cost-control"));
        Assert.Equal(60_000_000m, cc.Rows.Single(r => r.WbsItemId == w11.Id).Committed);

        // ---- reopen: reason required; a refused request leaves it approved; an approved one opens the scope again
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CostSettlementDetail>($"/api/cost-settlements/{s.Head.Id}/reopen",
            new { reason = " ", rowVersion = s.Head.RowVersion })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<CostSettlementDetail>($"/api/cost-settlements/{s.Head.Id}/reopen",
            new { reason = "Thiếu chi phí", rowVersion = s.Head.RowVersion })).Status);
        s = await accountant.OkAsync(accountant.PostAsync<CostSettlementDetail>($"/api/cost-settlements/{s.Head.Id}/reopen",
            new { reason = "Bổ sung vật tư móng", rowVersion = s.Head.RowVersion }));
        Assert.Equal(("REOPEN_PENDING", "Bổ sung vật tư móng"), (s.Head.Status, s.Head.ReopenReason));
        (await ActAsync(s.Head.WorkflowInstanceId!.Value, "REJECT")).Error.ShouldBeNull();
        s = await accountant.OkAsync(accountant.GetAsync<CostSettlementDetail>($"/api/cost-settlements/{s.Head.Id}"));
        Assert.Equal(("APPROVED", (string?)null), (s.Head.Status, s.Head.ReopenReason));
        s = await accountant.OkAsync(accountant.PostAsync<CostSettlementDetail>($"/api/cost-settlements/{s.Head.Id}/reopen",
            new { reason = "Bổ sung vật tư móng", rowVersion = s.Head.RowVersion }));
        await Commercial.ApproveAsync(director, s.Head.WorkflowInstanceId!.Value);
        s = await accountant.OkAsync(accountant.GetAsync<CostSettlementDetail>($"/api/cost-settlements/{s.Head.Id}"));
        Assert.Equal("REOPENED", s.Head.Status);
        Assert.Equal(60_000_000m, Assert.Single(s.Lines).Committed);         // the snapshot stays as history
        (await ActAsync(po2.WorkflowInstanceId!.Value, "APPROVE")).Error.ShouldBeNull();
        Assert.Equal("APPROVED", (await admin.OkAsync(admin.GetAsync<PoDetail>($"/api/purchase-orders/{po2.Id}"))).Status);

        // ---- project scope: now possible (01 is reopened); a draft can be cancelled
        var whole = await accountant.OkAsync(accountant.PostAsync<CostSettlementDetail>(listUrl, new { wbsItemId = (long?)null, asOfDate = Today }));
        Assert.Equal(2, whole.Lines.Count);
        whole = await accountant.OkAsync(accountant.PostAsync<CostSettlementDetail>($"/api/cost-settlements/{whole.Head.Id}/cancel", new { rowVersion = whole.Head.RowVersion }));
        Assert.Equal("CANCELLED", whole.Head.Status);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await accountant.PostAsync<CostSettlementDetail>($"/api/cost-settlements/{whole.Head.Id}/submit",
            new { rowVersion = whole.Head.RowVersion })).Status);
        // another tenant's user / another project's scope cannot read it
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.GetAsync<CostSettlementDetail>($"/api/cost-settlements/{s.Head.Id}")).Status);

        // ---- Report Studio: settlement and cost control sources reproduce the figures
        var rs = await accountant.OkAsync(accountant.PostAsync<Conbase.Application.Analytics.QueryResult>("/api/analytics/query", new
        {
            sourceCode = "COST_SETTLEMENT",
            query = new
            {
                columns = new object[] { new { field = "settlementNo" }, new { field = "status" }, new { field = "committed", aggregate = "SUM" } },
                filters = new object[] { new { field = "projectCode", op = "EQ", value = project.ProjectCode } },
            },
        }));
        var row = Assert.Single(rs.Rows);
        Assert.Equal(s.Head.SettlementNo, row[0]?.ToString());
        Assert.Equal("REOPENED", row[1]?.ToString());
        var rc = await accountant.OkAsync(accountant.PostAsync<Conbase.Application.Analytics.QueryResult>("/api/analytics/query", new
        {
            sourceCode = "COST_CONTROL",
            query = new
            {
                columns = new object[] { new { field = "wbsCode" }, new { field = "budget", aggregate = "SUM" }, new { field = "committed", aggregate = "SUM" } },
                filters = new object[] { new { field = "projectCode", op = "EQ", value = project.ProjectCode } },
            },
        }));
        Assert.Equal(2, rc.Rows.Count);
        using (var db = f.OpenDb())
        {
            var viewTotal = await db.ExecuteScalarAsync<decimal>("SELECT SUM(Committed) FROM rpt.vw_ProjectCostControl WHERE ProjectId = @id", new { id = project.Id });
            cc = await accountant.OkAsync(accountant.GetAsync<CostControl>($"/api/projects/{project.Id}/cost-control"));
            Assert.Equal(cc.Committed, viewTotal);
            var profitView = await db.ExecuteScalarAsync<decimal>("SELECT CostCommitted FROM rpt.vw_ProjectProfitability WHERE ProjectId = @id", new { id = project.Id });
            Assert.Equal(cc.Committed, profitView);
        }
        // the profit source needs fin.profit.view (the site engineer has no finance source at all)
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<Conbase.Application.Analytics.QueryResult>("/api/analytics/query", new
        {
            sourceCode = "PROJECT_PROFIT", query = new { columns = new object[] { new { field = "projectCode" } } },
        })).Status);

        // ---- delay scenario (what-if) and the read-only AI tools
        var delay = await accountant.OkAsync(accountant.GetAsync<DelayScenario>($"/api/projects/{project.Id}/cost-control/delay-scenario?months=3"));
        Assert.Equal((3, cc.EstimateAtCompletion), (delay.Months, delay.EstimateAtCompletion));
        Assert.Equal(delay.EstimateAtCompletion + delay.ExtraCost, delay.NewEstimateAtCompletion);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.GetAsync<DelayScenario>($"/api/projects/{project.Id}/cost-control/delay-scenario?months=0")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.GetAsync<DelayScenario>($"/api/projects/{project.Id}/cost-control/delay-scenario?months=3")).Status);
        var tools = await admin.OkAsync(admin.GetAsync<List<ToolDto>>("/api/ai/os/tools"));
        foreach (var t in new[] { "fin.cost_control_wbs", "fin.eac_delay_scenario", "fin.profit_by_wbs", "fin.cost_settlements" })
            Assert.Equal(RiskLevels.Read, Assert.Single(tools, x => x.ToolCode == t).RiskLevel);

        // ---- V068: dashboard template "cost by WBS" built from the semantic measures, filtered to this project, reproduces cost control
        const string Dash = "/api/studio/dashboards";
        var templates = await admin.OkAsync(admin.GetAsync<List<Conbase.Application.Analytics.Semantic.DashboardTemplateDto>>($"{Dash}/templates"));
        Assert.All(Assert.Single(templates, t => t.Code == "COST_WBS").Widgets, x => Assert.True(x.Available, x.Reason));
        var made = await admin.OkAsync(admin.PostAsync<Conbase.Application.Analytics.Semantic.DashboardFromTemplateResult>($"{Dash}/from-template",
            new { templateCode = "COST_WBS", dashboardName = "Chi phí WBS " + TestData.Unique("D") }));
        Assert.Empty(made.Omitted);
        var run = await admin.OkAsync(admin.PostAsync<Conbase.Application.Analytics.Semantic.StudioDashboardRun>($"{Dash}/{made.Dashboard.Id}/run",
            new { filters = new Dictionary<string, object> { ["PROJECT"] = new { values = new[] { project.ProjectCode } } } }));
        Assert.All(run.Widgets, x => Assert.True(x.Error is null, x.Id + ": " + x.Error));
        var kpi = run.Widgets.Single(x => x.Id == "kpi").Result!;
        object? Kpi(Conbase.Application.Analytics.Semantic.SemanticResult r, string key) => SemanticLayerTests.Cell(r, r.Rows.Single(), key);
        Assert.Equal(300_000_000m, Kpi(kpi, "WBS_BUDGET"));
        Assert.Equal(cc.Committed, Kpi(kpi, "WBS_COMMITTED"));
        Assert.Equal(cc.Incurred, Kpi(kpi, "WBS_INCURRED") as decimal? ?? 0m);
        var byWbs = run.Widgets.Single(x => x.Id == "by-wbs").Result!;
        Assert.Equal(["01.01", "02"], byWbs.Rows.Select(r => SemanticLayerTests.Cell(byWbs, r, "WBS") as string).Order().ToArray());
        // the only settlement left is REOPENED (and one cancelled draft): nothing counts as settled
        var settled = run.Widgets.Single(x => x.Id == "settled").Result!;
        Assert.Equal(0m, Convert.ToDecimal(Kpi(settled, "WBS_SETTLEMENT_COUNT") ?? 0));
        var over = run.Widgets.Single(x => x.Id == "over").Result!;
        var foundation = over.Rows.Single(r => SemanticLayerTests.Cell(over, r, "WBS") as string == "01.01");
        Assert.Equal(cc.Rows.Single(r => r.WbsItemId == w11.Id).Committed - 100_000_000m, SemanticLayerTests.Cell(over, foundation, "WBS_OVER_BUDGET"));
        await admin.OkAsync(admin.DeleteAsync<bool>($"{Dash}/{made.Dashboard.Id}"));
    }
}

internal static class ResultAssertions
{
    public static void ShouldBeNull(this ErrorBody? e) => Assert.True(e is null, e?.Code + " " + e?.Message);
}

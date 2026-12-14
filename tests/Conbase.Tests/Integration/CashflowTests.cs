using System.Net;
using Conbase.Application.Admin;
using Conbase.Application.AiOs;
using Conbase.Application.Finance;
using Conbase.Infrastructure.Jobs;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// S3 – Cashflow &amp; Financing Intelligence through the real API and database. A fresh company gives exact numbers (the shared test company holds
/// other tests' data); the main company checks that contract projections turn into recorded debts without being counted twice.
/// </summary>
[Collection("api")]
public class CashflowTests(ConbaseFactory f)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");

    private static async Task<(ApiClient Admin, long CompanyId)> FreshCompanyAsync(ConbaseFactory f)
    {
        var admin = await f.LoginAsync();
        var c = await admin.OkAsync(admin.PostAsync<CompanyDto>("/api/admin/companies", new { companyCode = TestData.Unique("CF"), companyName = "Công ty dòng tiền", baseCurrencyCode = "VND" }));
        admin.UseCompany(c.Id);
        return (admin, c.Id);
    }

    [Fact]
    public async Task Forecast_with_missing_data_says_so_and_with_a_bank_account_finds_the_shortfall_scenarios_and_alerts_once()
    {
        var (admin, companyId) = await FreshCompanyAsync(f);

        // 1. no bank account, nothing recorded: no invented balance, no funding gap, the reason is stated
        var empty = await admin.OkAsync(admin.GetAsync<CashflowForecastDto>("/api/cashflow"));
        Assert.Null(empty.OpeningBalance);
        Assert.Null(empty.FundingGap);
        Assert.Null(empty.ClosingBalance);
        Assert.Equal("CRITICAL", Assert.Single(empty.DataGaps, g => g.Code == "NO_BANK_ACCOUNT").Severity);
        Assert.Contains(empty.DataGaps, g => g.Code == "NO_CASH_MOVEMENT");
        Assert.All(empty.Periods, p => Assert.Null(p.FundingGap));
        var wc0 = await admin.OkAsync(admin.GetAsync<WorkingCapitalDto>("/api/cashflow/working-capital"));
        Assert.Null(wc0.Cash);
        Assert.Null(wc0.WorkingCapital);
        Assert.Null(wc0.Dso.Value);
        Assert.False(string.IsNullOrEmpty(wc0.Dso.Reason));
        var dash0 = await admin.OkAsync(admin.GetAsync<CfoDashboardDto>("/api/cashflow/dashboard"));
        Assert.Null(dash0.CashOnHand);
        Assert.Contains(dash0.Alerts, a => a.Code == "NO_BANK_ACCOUNT");

        // 2. a bank account (100 m, minimum 20 m) and expected items entered by people
        await Fin.BankAsync(admin, 100_000_000m, 20_000_000m);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<CashflowItemDto>("/api/cashflow/items", new
        {
            direction = "IN", category = "TAX", description = "Sai nhóm", amount = 1m, startDate = D(Today.AddDays(1)),
        })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<CashflowItemDto>("/api/cashflow/items", new
        {
            direction = "OUT", category = "TAX", description = "Đã qua", amount = 1m, startDate = D(Today.AddDays(-1)),
        })).Status);
        var tax = await admin.OkAsync(admin.PostAsync<CashflowItemDto>("/api/cashflow/items", new
        {
            direction = "OUT", category = "TAX", description = "Thuế GTGT quý", amount = 150_000_000m, startDate = D(Today.AddDays(10)),
        }));
        var income = await admin.OkAsync(admin.PostAsync<CashflowItemDto>("/api/cashflow/items", new
        {
            direction = "IN", category = "OTHER_INCOME", description = "Thu thanh lý thiết bị", amount = 30_000_000m, startDate = D(Today.AddDays(40)),
        }));
        var f1 = await admin.OkAsync(admin.GetAsync<CashflowForecastDto>("/api/cashflow?horizonDays=90&grain=WEEK"));
        Assert.Equal((100_000_000m, 20_000_000m), (f1.OpeningBalance!.Value, f1.MinimumCash));
        Assert.Equal((-50_000_000m, Today.AddDays(10)), (f1.LowestBalance!.Value, f1.LowestDate!.Value));
        Assert.Equal(70_000_000m, f1.FundingGap);
        Assert.Equal(Today.AddDays(10), f1.FirstShortfallDate);
        Assert.Equal(-20_000_000m, f1.ClosingBalance);
        Assert.All(f1.Lines, l => Assert.Equal((CashflowTypes.UserConfirmed, "fin.CashflowItem"), (l.DataType, l.SourceType)));
        Assert.DoesNotContain(f1.DataGaps, g => g.Code == "NO_BANK_ACCOUNT");
        Assert.Equal(f1.Periods[0].Opening, f1.OpeningBalance);
        for (var i = 1; i < f1.Periods.Count; i++) Assert.Equal(f1.Periods[i - 1].Closing, f1.Periods[i].Opening);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync<CashflowForecastDto>("/api/cashflow?horizonDays=200&grain=DAY")).Status);

        // 3. a scenario is a what-if on a copy: the base forecast does not change
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<CashflowScenarioDto>("/api/cashflow/scenarios", new
        {
            scenarioName = "Sai", adjustments = new[] { new { adjustmentType = "MATERIAL_PRICE", percent = 0m } },
        })).Status);
        var sc = await admin.OkAsync(admin.PostAsync<CashflowScenarioDto>("/api/cashflow/scenarios", new
        {
            scenarioName = "Phát sinh + thu chậm",
            adjustments = new object[]
            {
                new { adjustmentType = "EXTRA_COST", amount = 10_000_000m, effectiveDate = D(Today.AddDays(5)), note = "Xử lý nền" },
                new { adjustmentType = "CUSTOMER_DELAY", days = 30 },
            },
        }));
        Assert.Equal("DUPLICATE_NAME", (await admin.PostAsync<CashflowScenarioDto>("/api/cashflow/scenarios", new
        {
            scenarioName = "Phát sinh + thu chậm", adjustments = new[] { new { adjustmentType = "CUSTOMER_DELAY", days = 15 } },
        })).Error!.Code);
        var cmp = await admin.OkAsync(admin.GetAsync<ScenarioComparisonDto>($"/api/cashflow/compare?scenarioId={sc.Id}&horizonDays=90&grain=MONTH"));
        Assert.Equal((70_000_000m, 80_000_000m), (cmp.BaseFundingGap!.Value, cmp.ScenarioFundingGap!.Value));
        Assert.Contains(cmp.Findings, x => x.Contains("10.000.000") || x.Contains("10,000,000"));
        var withScenario = await admin.OkAsync(admin.GetAsync<CashflowForecastDto>($"/api/cashflow?horizonDays=90&scenarioId={sc.Id}"));
        Assert.Equal(sc.ScenarioName, withScenario.ScenarioName);
        Assert.Contains(withScenario.Lines, l => l.DataType == CashflowTypes.Scenario && l.Amount == 10_000_000m);
        Assert.Equal(70_000_000m, (await admin.OkAsync(admin.GetAsync<CashflowForecastDto>("/api/cashflow?horizonDays=90"))).FundingGap);

        // 4. dashboard: needs over 30/60/90 days and the shortfall alert
        var dash = await admin.OkAsync(admin.GetAsync<CfoDashboardDto>("/api/cashflow/dashboard"));
        Assert.Equal(100_000_000m, dash.CashOnHand);
        Assert.Equal([30, 60, 90], dash.Needs.Select(n => n.Days).ToArray());
        Assert.Equal(70_000_000m, dash.Needs[0].FundingGap);
        Assert.Equal((150_000_000m, 0m), (dash.Needs[0].CashOut, dash.Needs[0].CashIn));
        Assert.Equal(30_000_000m, dash.Needs[1].CashIn);
        Assert.Contains(dash.Alerts, a => a.Code == "SHORTFALL" && a.Severity == "CRITICAL");

        // 5. the watch runs only as the system, publishes once per (company, first shortfall date) and notifies the cash managers
        using (var scope = f.Services.CreateScope())
            await Assert.ThrowsAsync<ForbiddenException>(() => scope.ServiceProvider.GetRequiredService<CashflowService>().RunWatchAsync());
        var watch = new CashflowWatchScheduler(f.Services.GetRequiredService<IServiceScopeFactory>(), new JobOptions(), NullLogger<CashflowWatchScheduler>.Instance);
        await watch.RunOnceAsync(CancellationToken.None);
        await watch.RunOnceAsync(CancellationToken.None);
        await using (var db = f.OpenDb())
        {
            var key = $"Cashflow.Shortfall:{companyId}:{Today.AddDays(10):yyyyMMdd}";
            Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM ai.BusinessEvent WHERE IdempotencyKey = @key", new { key }));
            Assert.Equal(BusinessEventTypes.CashflowShortfallForecast,
                await db.ExecuteScalarAsync<string>("SELECT EventType FROM ai.BusinessEvent WHERE IdempotencyKey = @key", new { key }));
            Assert.True(await db.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM core.Notification WHERE EntityName = N'core.Company' AND EntityId = @companyId AND Category = N'FINANCE'", new { companyId }) >= 1);
            // nothing was written to any ledger, payable, plan, order or bank transaction for this company
            Assert.Equal(0, await db.ExecuteScalarAsync<int>("""
                SELECT (SELECT COUNT(*) FROM fin.Payable WHERE CompanyId = @companyId) + (SELECT COUNT(*) FROM pay.PaymentPlan WHERE CompanyId = @companyId)
                     + (SELECT COUNT(*) FROM pay.PaymentOrder WHERE CompanyId = @companyId) + (SELECT COUNT(*) FROM pay.BankTransaction WHERE CompanyId = @companyId)
                     + (SELECT COUNT(*) FROM fin.ProjectLedger WHERE CompanyId = @companyId)
                """, new { companyId }));
            Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AuditLog WHERE EntityName = N'fin.CashflowItem' AND EntityId = @Id AND Action = N'CREATE'", new { tax.Id }));
        }

        // 6. cancelling needs a reason and a current version; the shortfall disappears from the forecast
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<CashflowItemDto>($"/api/cashflow/items/{tax.Id}/cancel", new { reason = "", rowVersion = tax.RowVersion })).Status);
        var cancelled = await admin.OkAsync(admin.PostAsync<CashflowItemDto>($"/api/cashflow/items/{tax.Id}/cancel", new { reason = "Đã nộp sớm", rowVersion = tax.RowVersion }));
        Assert.Equal("CANCELLED", cancelled.Status);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsync<CashflowItemDto>($"/api/cashflow/items/{income.Id}", new
        {
            direction = "IN", category = "OTHER_INCOME", description = "Sửa", amount = 1m, startDate = D(Today.AddDays(2)), rowVersion = tax.RowVersion,
        })).Status);
        var f2 = await admin.OkAsync(admin.GetAsync<CashflowForecastDto>("/api/cashflow?horizonDays=90"));
        Assert.Equal((0m, (DateOnly?)null), (f2.FundingGap!.Value, f2.FirstShortfallDate));
    }

    [Fact]
    public async Task Contract_projection_links_schedule_and_turns_into_recorded_debts_without_double_counting()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var a2 = boq.Items.Single(i => i.ItemNo == "A.2");
        // investor contract: 20 × 1,500,000 = 30,000,000 + 10 % VAT; advance 10 %, retention 5 %, progress payments 15 days after month end
        var contract = await Fin.ContractAsync(admin, director, "INVESTOR", project.Id, project.InvestorPartnerId, [(a2.Id, 20m, 1_500_000m)], 10m, 10m, 5m, 12);
        const decimal gross = 33_000_000m;
        var url = $"/api/projects/{project.Id}/cashflow?horizonDays=730&grain=MONTH";

        var before = await admin.OkAsync(admin.GetAsync<CashflowForecastDto>(url));
        Assert.Equal(("PROJECT", 0m), (before.Scope, before.OpeningBalance!.Value));
        var mine = before.Lines.Concat(before.Unscheduled).Where(l => l.SourceType == "ctr.Contract" && l.SourceId == contract.Id).ToList();
        Assert.Equal(gross, mine.Sum(l => l.Amount));
        Assert.All(mine, l => Assert.Equal(CashflowTypes.Forecast, l.DataType));
        Assert.Equal(3_000_000m, Assert.Single(mine, l => l.Category == "CUSTOMER_ADVANCE").Amount);
        Assert.Equal(1_500_000m, Assert.Single(mine, l => l.Category == "CUSTOMER_RETENTION").Amount);
        // the project ran 2026-01-01 → 2026-12-31: the unfinished work is billed now and paid 15 days after this month's end
        var progress = mine.Where(l => l.Category == "CUSTOMER_PROGRESS").ToList();
        Assert.NotEmpty(progress);
        Assert.All(progress, l => Assert.Equal(CashflowEngine.EndOfMonth(Today).AddDays(15), l.Date));
        Assert.All(progress, l => Assert.Contains("thời gian dự án", l.Description));

        // the advance becomes a receivable: it is now ACTUAL and the contract projection shrinks by the same amount
        var r = await admin.OkAsync(admin.PostAsync<object>($"/api/contracts/{contract.Id}/advance", new { dueDate = D(Today.AddDays(7)) }));
        Assert.NotNull(r);
        var after = await admin.OkAsync(admin.GetAsync<CashflowForecastDto>(url));
        var projected = after.Lines.Concat(after.Unscheduled).Where(l => l.SourceType == "ctr.Contract" && l.SourceId == contract.Id).ToList();
        var recorded = after.Lines.Where(l => l.SourceType == "fin.Receivable" && l.ProjectId == project.Id).ToList();
        Assert.DoesNotContain(projected, l => l.Category == "CUSTOMER_ADVANCE");
        var adv = Assert.Single(recorded);
        Assert.Equal((CashflowTypes.Actual, "CUSTOMER_ADVANCE", 3_000_000m, Today.AddDays(7)), (adv.DataType, adv.Category, adv.Amount, adv.Date!.Value));
        Assert.Equal(gross, projected.Sum(l => l.Amount) + recorded.Sum(l => l.Amount));

        // working capital of the project: the advance is receivable, nothing overdue, DSO gated (no 90-day history in a new project)
        var wc = await admin.OkAsync(admin.GetAsync<WorkingCapitalDto>($"/api/cashflow/working-capital?projectId={project.Id}"));
        Assert.Equal((3_000_000m, 0m, 0m), (wc.ReceivablesOpen, wc.ReceivablesOverdue, wc.Cash!.Value));
        Assert.Null(wc.Dso.Value);
    }

    [Fact]
    public async Task Permissions_data_scope_and_tenant_isolation_hold_through_the_api()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var other = await Fin.ActiveProjectAsync(f, admin, director);
        async Task<ApiClient> As(string prefix, (string, string, long?)[] roles)
        {
            var u = await TestData.CreateUserAsync(f, admin, prefix, roles);
            return await f.LoginAsync(u.UserName, TestData.Password);
        }
        var eng = await As("eng", [("SITE_ENGINEER", "PROJECT", project.Id)]);
        var pm = await As("pm", [("PROJECT_MANAGER", "PROJECT", project.Id)]);
        var viewer = await As("vw", [("VIEWER", "COMPANY", null)]);
        var accountant = await Fin.AccountantAsync(f, admin);

        // no cashflow permission: refused even though a screen could have shown the link
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.GetAsync<CashflowForecastDto>("/api/cashflow")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.GetAsync<CashflowForecastDto>($"/api/projects/{project.Id}/cashflow")).Status);
        // project manager: own project yes, another project is not found, the company-wide view needs company scope
        await pm.OkAsync(pm.GetAsync<CashflowForecastDto>($"/api/projects/{project.Id}/cashflow"));
        Assert.Equal(HttpStatusCode.NotFound, (await pm.GetAsync<CashflowForecastDto>($"/api/projects/{other.Id}/cashflow")).Status);
        foreach (var path in new[] { "/api/cashflow", "/api/cashflow/dashboard", "/api/cashflow/working-capital", "/api/cashflow/payment-priority", "/api/cashflow/scenarios" })
            Assert.Equal(HttpStatusCode.Forbidden, (await pm.GetAsync<object>(path)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await pm.PostAsync<CashflowItemDto>("/api/cashflow/items", new
        {
            projectId = project.Id, direction = "OUT", category = "SITE", description = "Lán trại", amount = 1_000_000m, startDate = D(Today.AddDays(3)),
        })).Status);
        // company viewer reads but cannot write
        await viewer.OkAsync(viewer.GetAsync<CfoDashboardDto>("/api/cashflow/dashboard"));
        await viewer.OkAsync(viewer.GetAsync<PaymentPriorityDto>("/api/cashflow/payment-priority"));
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync<CashflowScenarioDto>("/api/cashflow/scenarios", new
        {
            scenarioName = TestData.Unique("KB"), adjustments = new[] { new { adjustmentType = "CUSTOMER_DELAY", days = 15 } },
        })).Status);
        // the accountant manages items and scenarios; a project item shows in that project's forecast
        var item = await accountant.OkAsync(accountant.PostAsync<CashflowItemDto>("/api/cashflow/items", new
        {
            projectId = project.Id, direction = "OUT", category = "LABOR", description = "Lương công nhật", amount = 2_000_000m, startDate = D(Today.AddDays(3)),
            recurrence = "MONTHLY", endDate = D(Today.AddDays(70)),
        }));
        var pf = await pm.OkAsync(pm.GetAsync<CashflowForecastDto>($"/api/projects/{project.Id}/cashflow?horizonDays=90"));
        Assert.Equal(3, pf.Lines.Count(l => l.SourceType == "fin.CashflowItem" && l.SourceId == item.Id));
        Assert.DoesNotContain((await admin.OkAsync(admin.GetAsync<CashflowForecastDto>($"/api/projects/{other.Id}/cashflow?horizonDays=90"))).Lines,
            l => l.SourceId == item.Id && l.SourceType == "fin.CashflowItem");
        var sc = await accountant.OkAsync(accountant.PostAsync<CashflowScenarioDto>("/api/cashflow/scenarios", new
        {
            scenarioName = TestData.Unique("KB"), adjustments = new[] { new { adjustmentType = "PROGRESS_DELAY", projectId = project.Id, days = 30 } },
        }));
        var archived = await accountant.OkAsync(accountant.PostAsync<CashflowScenarioDto>($"/api/cashflow/scenarios/{sc.Id}/archive", new { rowVersion = sc.RowVersion }));
        Assert.Equal("ARCHIVED", archived.Status);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await accountant.PutAsync<CashflowScenarioDto>($"/api/cashflow/scenarios/{sc.Id}", new
        {
            scenarioName = "x", adjustments = new[] { new { adjustmentType = "CUSTOMER_DELAY", days = 1 } }, rowVersion = archived.RowVersion,
        })).Status);

        // tenant isolation: the same ids moved to another tenant are not found, whoever asks
        await using var db = f.OpenDb();
        var tenantId = await db.ExecuteScalarAsync<long>("INSERT core.Tenant(TenantCode, TenantName) OUTPUT INSERTED.Id VALUES (@c, N'Doanh nghiệp B')", new { c = TestData.Unique("TB") });
        await db.ExecuteAsync("UPDATE fin.CashflowScenario SET TenantId = @tenantId WHERE Id = @id", new { tenantId, id = sc.Id });
        await db.ExecuteAsync("UPDATE fin.CashflowItem SET TenantId = @tenantId WHERE Id = @id", new { tenantId, id = item.Id });
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync<CashflowScenarioDto>($"/api/cashflow/scenarios/{sc.Id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync<ScenarioComparisonDto>($"/api/cashflow/compare?scenarioId={sc.Id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync<CashflowItemDto>($"/api/cashflow/items/{item.Id}/cancel", new { reason = "x", rowVersion = item.RowVersion })).Status);
        var pf2 = await admin.OkAsync(admin.GetAsync<CashflowForecastDto>($"/api/projects/{project.Id}/cashflow?horizonDays=90"));
        Assert.DoesNotContain(pf2.Lines, l => l.SourceType == "fin.CashflowItem" && l.SourceId == item.Id);
        await db.ExecuteAsync("UPDATE prj.Project SET TenantId = @tenantId WHERE Id = @id", new { tenantId, id = other.Id });
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync<CashflowForecastDto>($"/api/projects/{other.Id}/cashflow")).Status);
    }

    [Fact]
    public async Task S3_template_installs_one_observe_only_financing_agent_with_read_only_tools()
    {
        var admin = await f.LoginAsync();
        var r = await admin.OkAsync(admin.PostAsync<IntelligenceInstallResult>("/api/ai/os/templates/s3-finance", null));
        Assert.Equal([FinancingPilotService.FinancingAgent], r.Agents);
        Assert.Equal([BusinessEventTypes.CashflowShortfallForecast], r.Subscriptions);
        Assert.Equal("PILOT_INSTALLED", (await admin.PostAsync<IntelligenceInstallResult>("/api/ai/os/templates/s3-finance", null)).Error!.Code);
        var agents = await admin.OkAsync(admin.GetAsync<PagedResult<AgentListItem>>("/api/ai/os/agents?pageSize=200"));
        var agent = Assert.Single(agents.Items, x => x.AgentCode == FinancingPilotService.FinancingAgent);
        Assert.Equal((AgentStatus.Draft, ExecutionLevels.Observe), (agent.Status, agent.ExecutionLevel));
        var tools = await admin.OkAsync(admin.GetAsync<List<ToolDto>>("/api/ai/os/tools"));
        foreach (var code in new[] { "fin.cashflow_summary", "fin.working_capital", "fin.payment_priority" })
            Assert.Equal((RiskLevels.Read, ToolCategories.Query), (Assert.Single(tools, t => t.ToolCode == code).RiskLevel, tools.Single(t => t.ToolCode == code).ActionCategory));
        // no tool can borrow, transfer money, or create payment plans / orders
        Assert.DoesNotContain(tools, t => t.ToolCode.Contains("transfer") || t.ToolCode.Contains("loan") || t.ToolCode.Contains("payment_order") || t.ToolCode.Contains("payment_plan"));
    }
}

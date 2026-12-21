using System.Net;
using Conbase.Application.Accounting;
using Conbase.Application.Admin;
using Conbase.Application.Estimates;
using Conbase.Application.Finance;
using Conbase.Application.Purchasing;
using Conbase.Application.Tenders;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Đợt 2 – W2-07: tài chính / kế toán và dự toán phía máy chủ.
/// D2-4: phiếu chi trả lãi vay (LOAN_INTEREST) hạch toán vào chi phí lãi vay (vai trò INTEREST_EXPENSE theo hệ thống tài khoản của công ty), không vào 811.
/// FX: phân bổ dự án của phiếu chi ngoại tệ – sổ chi phí dự án ghi VND theo tỷ giá, giữ số nguyên tệ; dòng phân bổ theo số lẻ của loại tiền.
/// Q5: lập / xem trước dự toán bắt buộc mẫu tổng hợp kinh phí của doanh nghiệp (ESTIMATE_CALC_TEMPLATE_REQUIRED); dự toán cũ vẫn đọc được.
/// VAT bắt buộc ở kịch bản giá dự thầu.
/// Ngân sách nháp lập từ dự toán đã bị thay thế không trình / duyệt được (BUDGET_SOURCE_ESTIMATE_SUPERSEDED).
/// </summary>
[Collection("api")]
public class Dot2FinanceEstimateTests(ConbaseFactory f)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");

    private static object Voucher(string category, long bankId, decimal amount) => new
    {
        direction = "OUT", category, bankAccountId = bankId, targetAccountId = (long?)null, voucherDate = D(Today), amount, partnerId = (long?)null,
        personName = (string?)null, reference = (string?)null, description = "Chi " + category, originalDocs = (string?)null,
    };

    private static Task<BankAccountDto> AccountAsync(ApiClient api, string currency, decimal opening) =>
        api.OkAsync(api.PostAsync<BankAccountDto>("/api/bank-accounts", new
        {
            accountCode = TestData.Unique(currency), bankName = "Vietcombank", bankBranch = "CN Sài Gòn", accountNo = TestData.Unique("0071"),
            accountName = "Công ty – " + currency, currencyCode = currency, openingBalance = opening, openingDate = "2026-01-01", minimumBalance = 0m,
        }));

    private static async Task<GlEntryDetail> EntryAsync(ApiClient api, string sourceType, long sourceId)
    {
        var list = await api.OkAsync(api.GetAsync<PagedResult<GlEntryListItem>>($"/api/gl/entries?sourceType={sourceType}&pageSize=200"));
        var item = Assert.Single(list.Items, e => e.SourceId == sourceId && e.Kind == "AUTO");
        return await api.OkAsync(api.GetAsync<GlEntryDetail>($"/api/gl/entries/{item.Id}"));
    }

    private async Task<(ApiClient Admin, ApiClient Director, CompanyDto Company)> CompanyAsync(string prefix)
    {
        var admin = await f.LoginAsync();
        var c = await admin.OkAsync(admin.PostAsync<CompanyDto>("/api/admin/companies", new { companyCode = TestData.Unique(prefix), companyName = "Công ty " + prefix, baseCurrencyCode = "VND" }));
        admin.UseCompany(c.Id);
        var dirUser = await TestData.CreateUserAsync(f, admin, "dir" + prefix.ToLowerInvariant(), [("DIRECTOR", "TENANT", null)], c.Id);
        var director = await f.LoginAsync(dirUser.UserName, TestData.Password);
        director.UseCompany(c.Id);
        return (admin, director, c);
    }

    // ------------------------------------------------------------------------------------------------ D2-4
    [Fact]
    public async Task D24_loan_interest_voucher_posts_to_the_interest_expense_account_of_the_company_chart_not_811()
    {
        var (admin, director, _) = await CompanyAsync("LV");
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var bank = await AccountAsync(admin, "VND", 500_000_000m);
        var interest = await admin.OkAsync(admin.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Voucher("LOAN_INTEREST", bank.Id, 3_000_000m)));
        var other = await admin.OkAsync(admin.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Voucher("OTHER_OUT", bank.Id, 1_000_000m)));
        var fee = await admin.OkAsync(admin.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Voucher("BANK_FEE", bank.Id, 22_000m)));
        // a second interest voucher charged to a project: the project ledger posting moves it from the interest account to 1548
        var charged = await admin.OkAsync(admin.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Voucher("LOAN_INTEREST", bank.Id, 2_000_000m)));
        await admin.OkAsync(admin.PutAsync<CashVoucherDetail>($"/api/cash-vouchers/{charged.Id}/allocations",
            new { lines = new[] { new { projectId = project.Id, costCodeId = (long?)null, amount = 2_000_000m, note = (string?)null } } }));

        await admin.OkAsync(admin.PostAsync<int>("/api/gl/accounts/seed", new { }));
        // the chart of the company decides the account: the role is mapped to its interest expense account (6351 in the default chart)
        var roles = await admin.OkAsync(admin.GetAsync<List<GlRoleDto>>("/api/gl/roles"));
        Assert.Equal("6351", roles.Single(r => r.RoleCode == GlRoles.InterestExpense).AccountCode);
        await admin.OkAsync(admin.PostAsync<GlRunDto>("/api/gl/enable", new { startDate = D(Today), confirm = true }));
        var issues = await admin.OkAsync(admin.GetAsync<PagedResult<GlIssueDto>>("/api/gl/issues?pageSize=100"));
        Assert.DoesNotContain(issues.Items, i => i.SourceType == "CASH_VOUCHER");

        var e = await EntryAsync(admin, "CASH_VOUCHER", interest.Id);
        Assert.Equal(3_000_000m, e.Lines.Single(l => l.AccountCode == "6351").Debit);
        Assert.DoesNotContain(e.Lines, l => l.AccountCode == "811");
        Assert.Equal(3_000_000m, e.Lines.Single(l => l.AccountCode == "1121").Credit);
        // the other categories are unchanged
        Assert.Equal(1_000_000m, (await EntryAsync(admin, "CASH_VOUCHER", other.Id)).Lines.Single(l => l.AccountCode == "811").Debit);
        Assert.Equal(22_000m, (await EntryAsync(admin, "CASH_VOUCHER", fee.Id)).Lines.Single(l => l.AccountCode == "6427").Debit);
        // project share: Nợ 1548 / Có 6351 (the interest account), never 811
        var ledger = await admin.OkAsync(admin.GetAsync<PagedResult<LedgerEntryDto>>($"/api/projects/{project.Id}/ledger?sourceType=CASH_VOUCHER&stage=INCURRED"));
        var pl = await EntryAsync(admin, "PROJECT_LEDGER", Assert.Single(ledger.Items).Id);
        Assert.Equal((2_000_000m, 2_000_000m), (pl.Lines.Single(l => l.AccountCode == "1548").Debit, pl.Lines.Single(l => l.AccountCode == "6351").Credit));
    }

    [Fact]
    public async Task D24_loan_interest_without_a_mapped_interest_account_is_reported_not_posted_to_811()
    {
        var (admin, _, company) = await CompanyAsync("LV2");
        var bank = await AccountAsync(admin, "VND", 100_000_000m);
        var interest = await admin.OkAsync(admin.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Voucher("LOAN_INTEREST", bank.Id, 1_500_000m)));
        await admin.OkAsync(admin.PostAsync<int>("/api/gl/accounts/seed", new { }));
        await using (var db = new SqlConnection(f.ConnectionString))
            await db.ExecuteAsync("DELETE FROM gl.AccountRole WHERE CompanyId = @c AND RoleCode = N'INTEREST_EXPENSE'", new { c = company.Id });
        await admin.OkAsync(admin.PostAsync<GlRunDto>("/api/gl/enable", new { startDate = D(Today), confirm = true }));
        var issues = await admin.OkAsync(admin.GetAsync<PagedResult<GlIssueDto>>("/api/gl/issues?pageSize=100"));
        var issue = Assert.Single(issues.Items, i => i.SourceType == "CASH_VOUCHER" && i.SourceId == interest.Id);
        Assert.Equal(GlIssueCode.RoleMissing, issue.Code);
        var list = await admin.OkAsync(admin.GetAsync<PagedResult<GlEntryListItem>>("/api/gl/entries?sourceType=CASH_VOUCHER&pageSize=200"));
        Assert.DoesNotContain(list.Items, x => x.SourceId == interest.Id);
    }

    // ------------------------------------------------------------------------------------------------ FX allocation
    [Fact]
    public async Task Fx_voucher_allocated_to_a_project_is_costed_in_vnd_at_the_rate_and_takes_the_currency_minor_units()
    {
        var (admin, director, _) = await CompanyAsync("FXA");
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var usd = await AccountAsync(admin, "USD", 10_000m);
        await admin.OkAsync(admin.PutAsync<GlRateDto>("/api/gl/fx/rates", new { currencyCode = "USD", rateDate = D(Today), rate = 25_000m }));

        // whole dollars: the project ledger gets the VND value at the company's rate and keeps the USD amount (V059 – already right)
        var whole = await admin.OkAsync(admin.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Voucher("OTHER_OUT", usd.Id, 1_000m)));
        await admin.OkAsync(admin.PutAsync<CashVoucherDetail>($"/api/cash-vouchers/{whole.Id}/allocations",
            new { lines = new[] { new { projectId = project.Id, costCodeId = (long?)null, amount = 1_000m, note = (string?)null } } }));
        var rows = (await admin.OkAsync(admin.GetAsync<PagedResult<LedgerEntryDto>>($"/api/projects/{project.Id}/ledger?sourceType=CASH_VOUCHER&stage=INCURRED"))).Items;
        var e = Assert.Single(rows, r => r.SourceId == whole.Id);
        Assert.Equal((25_000_000m, "USD", 1_000m, 25_000m), (e.Amount, e.FxCurrencyCode, e.FxAmount!.Value, e.FxRate!.Value));

        // cents: a 1 250.50 USD voucher can be allocated in full (before: "số nguyên đồng" – the USD amount was checked as VND)
        var cents = await admin.OkAsync(admin.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Voucher("OTHER_OUT", usd.Id, 1_250.5m)));
        var res = await admin.PutAsync<CashVoucherDetail>($"/api/cash-vouchers/{cents.Id}/allocations",
            new { lines = new[] { new { projectId = project.Id, costCodeId = (long?)null, amount = 1_250.5m, note = (string?)null } } });
        Assert.True(res.Status == HttpStatusCode.OK, res.Body);
        rows = (await admin.OkAsync(admin.GetAsync<PagedResult<LedgerEntryDto>>($"/api/projects/{project.Id}/ledger?sourceType=CASH_VOUCHER&stage=INCURRED"))).Items;
        e = Assert.Single(rows, r => r.SourceId == cents.Id);
        Assert.Equal((31_262_500m, 1_250.5m), (e.Amount, e.FxAmount!.Value));
        // more decimals than USD has, or more than the voucher: refused
        var bad = await admin.PutAsync<CashVoucherDetail>($"/api/cash-vouchers/{cents.Id}/allocations",
            new { lines = new[] { new { projectId = project.Id, costCodeId = (long?)null, amount = 1_250.505m, note = (string?)null } } });
        Assert.Equal(HttpStatusCode.BadRequest, bad.Status);
        // the proposal splits in cents and adds up to the voucher
        var p = await admin.OkAsync(admin.PostAsync<AllocationProposal>($"/api/cash-vouchers/{cents.Id}/allocation-proposal", new
        {
            basis = "PERCENT", projects = new[] { new { projectId = project.Id, percent = (decimal?)100m } },
        }));
        Assert.Equal(1_250.5m, p.Lines.Sum(l => l.Amount));
        // a VND voucher stays whole đồng
        var vnd = await AccountAsync(admin, "VND", 10_000_000m);
        var v = await admin.OkAsync(admin.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Voucher("OTHER_OUT", vnd.Id, 1_000_000m)));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync<CashVoucherDetail>($"/api/cash-vouchers/{v.Id}/allocations",
            new { lines = new[] { new { projectId = project.Id, costCodeId = (long?)null, amount = 500_000.5m, note = (string?)null } } })).Status);
    }

    // ------------------------------------------------------------------------------------------------ Q5 (server)
    [Fact]
    public async Task Q5_estimate_needs_a_company_cost_summary_template_and_old_estimates_stay_readable()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var legacyBody = new { boqId = boq.Id, estimateType = "BUDGET", overheadPct = 6.5m, profitPct = 5.5m, vatPct = 8m };

        // no template (the former fixed formula with the client's %): refused on create and on the calculation preview
        var r = await admin.PostAsync<EstimateDto>("/api/estimates", legacyBody);
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "ESTIMATE_CALC_TEMPLATE_REQUIRED"), (r.Status, r.Error?.Code));
        var pr = await admin.PostAsync<EstimateCalcPreview>($"/api/boqs/{boq.Id}/calculate/preview", legacyBody);
        Assert.Equal("ESTIMATE_CALC_TEMPLATE_REQUIRED", pr.Error?.Code);
        // the system "compatible" template (former fixed formula) is not a company template either
        await using (var db = new SqlConnection(f.ConnectionString))
        {
            var compatId = await db.ExecuteScalarAsync<long?>(
                "SELECT TOP 1 t.Id FROM est.CalcTemplate t JOIN est.Boq b ON b.TenantId = t.TenantId WHERE b.Id = @b AND t.IsCompat = 1", new { b = boq.Id });
            if (compatId is { } cid)
            {
                var rc = await admin.PostAsync<EstimateDto>("/api/estimates", new { boqId = boq.Id, estimateType = "BUDGET", overheadPct = 6.5m, profitPct = 5.5m, vatPct = 8m, calcTemplateId = cid });
                Assert.Equal("ESTIMATE_CALC_TEMPLATE_REQUIRED", rc.Error?.Code);
            }
            Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM est.Estimate WHERE BoqId = @b", new { b = boq.Id }));
        }

        // with a company template: calculated as before (T = 224 000 000; C 6.5 %, TL 5.5 %, GTGT 8 %)
        var body = await EstimateCalcKit.BodyAsync(admin, boq.Id, "BUDGET", 6.5m, 5.5m, 8m);
        await admin.OkAsync(admin.PostAsync<EstimateCalcPreview>($"/api/boqs/{boq.Id}/calculate/preview", body));
        var est = await admin.OkAsync(admin.PostAsync<EstimateDto>("/api/estimates", body));
        var expected = Math.Round(224_000_000m * 1.065m * 1.055m * 1.08m, 4);
        Assert.Equal(expected, est.TotalAmount);
        Assert.False(est.CalcTemplateIsCompat);
        est = await EstimateReview.ApproveEstimateAsync(admin, director, est.Id);

        // an approved estimate made the old way (no template, no cost lines) is still read and exported
        await using (var db = new SqlConnection(f.ConnectionString))
            await db.ExecuteAsync("""
                DELETE FROM est.EstimateCostLine WHERE EstimateId = @id;
                UPDATE est.Estimate SET CalcTemplateId = NULL, CalcInputs = NULL, InputHash = NULL, OverheadPct = 6.5, ProfitPct = 5.5, VatPct = 8 WHERE Id = @id;
                """, new { id = est.Id });
        var old = await admin.OkAsync(admin.GetAsync<EstimateDto>($"/api/estimates/{est.Id}"));
        Assert.Equal(("APPROVED", expected), (old.Status, old.TotalAmount));
        var lines = await admin.OkAsync(admin.GetAsync<EstimateCostSummary>($"/api/estimates/{est.Id}/cost-lines"));
        Assert.True(lines.IsLegacy);
        Assert.Equal(expected, lines.Lines[^1].Amount);
        await admin.OkAsync(admin.GetAsync<EstimateReport>($"/api/estimates/{est.Id}/report"));
    }

    // ------------------------------------------------------------------------------------------------ VAT of a pricing scenario
    [Fact]
    public async Task Pricing_scenario_requires_the_vat_rate()
    {
        var admin = await f.LoginAsync();
        var investor = await TestData.CreateInvestorAsync(admin);
        var tender = await admin.OkAsync(admin.PostAsync<Conbase.Application.Sales.TenderDetail>("/api/tenders", new
        {
            packageName = "Gói thầu VAT", investorPartnerId = investor.Id, estimatedValue = 5_000_000_000m, plannedBudget = 0m,
            bidSecurityAmount = 100_000_000m, submissionDeadline = DateTime.UtcNow.AddDays(20), contractType = "LUMP_SUM",
        }));
        var url = $"/api/tenders/{tender.Id}/pricing-scenarios";
        var lines = new[] { new { component = "MATERIAL", amount = 1_000_000_000m, note = (string?)null } };
        var noVat = await admin.PostAsync<PricingScenarioDto>(url, new
        {
            scenarioName = "Thiếu VAT", scenarioType = "TARGET", estimateId = (long?)null, lines,
            companyOverheadPct = 5m, contingencyPct = 0m, insurancePct = 0m, profitPct = 6m,
        });
        Assert.Equal(HttpStatusCode.BadRequest, noVat.Status);
        Assert.True(noVat.Error!.Details!.ContainsKey("vatPct"), noVat.Body);
        var nullVat = await admin.PostAsync<PricingScenarioDto>(url, new
        {
            scenarioName = "VAT rỗng", scenarioType = "TARGET", estimateId = (long?)null, lines,
            companyOverheadPct = 5m, contingencyPct = 0m, insurancePct = 0m, profitPct = 6m, vatPct = (decimal?)null,
        });
        Assert.Equal(HttpStatusCode.BadRequest, nullVat.Status);
        // VAT 0 % stated explicitly is a rate (e.g. a package not subject to VAT); 8 % as entered
        var zero = await admin.OkAsync(admin.PostAsync<PricingScenarioDto>(url, new
        {
            scenarioName = "VAT 0", scenarioType = "TARGET", estimateId = (long?)null, lines,
            companyOverheadPct = 5m, contingencyPct = 0m, insurancePct = 0m, profitPct = 6m, vatPct = 0m,
        }));
        Assert.Equal(0m, zero.VatPct);
        var eight = await admin.OkAsync(admin.PostAsync<PricingScenarioDto>(url, new
        {
            scenarioName = "VAT 8", scenarioType = "TARGET", estimateId = (long?)null, lines,
            companyOverheadPct = 5m, contingencyPct = 0m, insurancePct = 0m, profitPct = 6m, vatPct = 8m,
        }));
        Assert.Equal(8m, eight.VatPct);
        // updating without VAT is refused as well
        var upd = await admin.PutAsync<PricingScenarioDto>($"/api/pricing-scenarios/{eight.Id}", new
        {
            scenarioName = "VAT 8", scenarioType = "TARGET", estimateId = (long?)null, lines,
            companyOverheadPct = 5m, contingencyPct = 0m, insurancePct = 0m, profitPct = 6m, rowVersion = eight.RowVersion,
        });
        Assert.Equal(HttpStatusCode.BadRequest, upd.Status);
    }

    // ------------------------------------------------------------------------------------------------ budget from a superseded estimate
    [Fact]
    public async Task Draft_budget_from_a_superseded_estimate_cannot_be_submitted_or_approved_and_an_approved_budget_stays()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var accountant = await Fin.AccountantAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var code = await admin.OkAsync(admin.PostAsync<CostCodeDto>("/api/boqs/cost-codes", new { costCode = TestData.Unique("NS"), costName = "Xây lắp", costElement = "OTHER" }));
        var template = await EstimateCalcKit.TemplateAsync(admin);
        async Task<EstimateDto> ApprovedEstimateAsync()
        {
            var e = await admin.OkAsync(admin.PostAsync<EstimateDto>("/api/estimates", EstimateCalcKit.Body(template, boq.Id, "BUDGET", 5m, 5m, 8m)));
            return await EstimateReview.ApproveEstimateAsync(admin, director, e.Id);
        }
        async Task<BudgetDetail> DraftFromAsync(EstimateDto e)
        {
            var b = await accountant.OkAsync(accountant.PostAsync<BudgetDetail>($"/api/projects/{project.Id}/budgets", null));
            return await accountant.OkAsync(accountant.PostAsync<BudgetDetail>($"/api/budgets/{b.Id}/from-estimate",
                new { estimateId = e.Id, defaultCostCodeId = code.Id, rowVersion = b.RowVersion }));
        }

        // budget 1 from estimate v1 approved; v2 approved later supersedes v1 – the approved budget is kept as it is
        var e1 = await ApprovedEstimateAsync();
        var b1 = await DraftFromAsync(e1);
        b1 = await accountant.OkAsync(accountant.PostAsync<BudgetDetail>($"/api/budgets/{b1.Id}/submit", null));
        await Commercial.ApproveAsync(director, b1.WorkflowInstanceId!.Value);
        var e2 = await ApprovedEstimateAsync();
        Assert.Equal("SUPERSEDED", (await admin.OkAsync(admin.GetAsync<EstimateDto>($"/api/estimates/{e1.Id}"))).Status);
        b1 = await accountant.OkAsync(accountant.GetAsync<BudgetDetail>($"/api/budgets/{b1.Id}"));
        Assert.Equal(("APPROVED", true, e1.Id), (b1.Status, b1.IsCurrent, b1.EstimateId!.Value));

        // budget 2 drafted from v2, then v3 approved: v2 is superseded – the draft cannot be submitted
        var b2 = await DraftFromAsync(e2);
        var e3 = await ApprovedEstimateAsync();
        var refused = await accountant.PostAsync<BudgetDetail>($"/api/budgets/{b2.Id}/submit", null);
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "BUDGET_SOURCE_ESTIMATE_SUPERSEDED"), (refused.Status, refused.Error?.Code));
        Assert.Contains(e2.EstimateNo, refused.Error!.Message);
        Assert.Equal("DRAFT", (await accountant.OkAsync(accountant.GetAsync<BudgetDetail>($"/api/budgets/{b2.Id}"))).Status);
        // filled again from the current estimate it goes through
        b2 = await accountant.OkAsync(accountant.GetAsync<BudgetDetail>($"/api/budgets/{b2.Id}"));
        b2 = await accountant.OkAsync(accountant.PostAsync<BudgetDetail>($"/api/budgets/{b2.Id}/from-estimate",
            new { estimateId = e3.Id, defaultCostCodeId = code.Id, rowVersion = b2.RowVersion }));
        b2 = await accountant.OkAsync(accountant.PostAsync<BudgetDetail>($"/api/budgets/{b2.Id}/submit", null));

        // submitted from v3, then v4 approved before the budget is: the approval is refused, the budget stays pending
        await ApprovedEstimateAsync();
        var tasks = await director.OkAsync(director.GetAsync<PagedResult<Conbase.Application.Workflow.TaskListItem>>("/api/workflow/tasks?pageSize=200"));
        var task = Assert.Single(tasks.Items, t => t.InstanceId == b2.WorkflowInstanceId);
        var act = await director.PostAsync<Conbase.Application.Workflow.InstanceDetail>($"/api/workflow/tasks/{task.TaskId}/act", new { action = "APPROVE", comment = "Đồng ý" });
        Assert.Equal("BUDGET_SOURCE_ESTIMATE_SUPERSEDED", act.Error?.Code);
        b2 = await accountant.OkAsync(accountant.GetAsync<BudgetDetail>($"/api/budgets/{b2.Id}"));
        Assert.Equal("PENDING_APPROVAL", b2.Status);
        Assert.Equal(("APPROVED", true), ((await accountant.OkAsync(accountant.GetAsync<BudgetDetail>($"/api/budgets/{b1.Id}"))).Status,
            (await accountant.OkAsync(accountant.GetAsync<BudgetDetail>($"/api/budgets/{b1.Id}"))).IsCurrent));
    }
}

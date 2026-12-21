using System.Net;
using System.Net.Http.Json;
using Conbase.Application.Finance;
using Conbase.Application.Partners;
using Conbase.Application.Purchasing;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Đợt 1 – D1-09: integrity of other receipt / payment vouchers and of the documents that move money.
/// M-17: a voucher on a foreign-currency account takes the currency's minor units (core.Currency.DecimalPlaces); VND stays whole đồng.
/// M-18: the same Idempotency-Key never creates a second voucher / payment order / expense request (sequential retry and concurrent double submit).
/// M-05 (Q4): loan principal (LOAN_REPAY) and tax (TAX) payments are never project cost; loan interest (LOAN_INTEREST) may be allocated.
/// M-04 (labour): a salary voucher charged to a project and the HrOnline labour cost of the same project and period are not both posted unless the
/// user confirms it explicitly.
/// </summary>
[Collection("api")]
public class CashVoucherIntegrityTests(ConbaseFactory f)
{
    private static readonly string Today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7)).ToString("yyyy-MM-dd");

    private static object Voucher(string direction, string category, long bankId, decimal amount, string date, string description = "Nội dung") => new
    {
        direction, category, bankAccountId = bankId, targetAccountId = (long?)null, voucherDate = date, amount, partnerId = (long?)null,
        personName = (string?)null, reference = (string?)null, description, originalDocs = (string?)null,
    };

    private static Task<BankAccountDto> AccountAsync(ApiClient api, string currency, decimal opening, string openingDate = "2026-01-01") =>
        api.OkAsync(api.PostAsync<BankAccountDto>("/api/bank-accounts", new
        {
            accountCode = TestData.Unique(currency), bankName = "Vietcombank", bankBranch = "CN Sài Gòn", accountNo = TestData.Unique("0071"),
            accountName = "Công ty – " + currency, currencyCode = currency, openingBalance = opening, openingDate, minimumBalance = 0m,
        }));

    private static Task<ApiClient.Result<T>> PostWithKeyAsync<T>(ApiClient api, string url, object body, string key)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        req.Headers.Add("Idempotency-Key", key);
        return api.SendAsync<T>(req);
    }

    private static async Task<decimal> ProjectCostAsync(ApiClient api, long projectId, string sourceType) =>
        (await api.OkAsync(api.GetAsync<PagedResult<LedgerEntryDto>>($"/api/projects/{projectId}/ledger?sourceType={sourceType}&stage=INCURRED&pageSize=100")))
            .Items.Sum(e => e.Amount);

    // ------------------------------------------------------------------------------------------------ M-17
    [Fact]
    public async Task M17_foreign_currency_voucher_takes_the_currency_minor_units_and_vnd_stays_whole()
    {
        var admin = await f.LoginAsync();
        var accountant = await Fin.AccountantAsync(f, admin);
        var usd = await AccountAsync(accountant, "USD", 5_000m);
        var jpy = await AccountAsync(accountant, "JPY", 100_000m);
        var vnd = await AccountAsync(accountant, "VND", 10_000_000m);

        // 40.25 USD bank fee and 1 250.50 USD payment are what the bank statement says
        var fee = await accountant.OkAsync(accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Voucher("OUT", "BANK_FEE", usd.Id, 40.25m, Today)));
        Assert.Equal(40.25m, fee.Amount);
        Assert.Equal(40.25m, fee.Transactions.Single().Amount);
        await accountant.OkAsync(accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Voucher("OUT", "OTHER_OUT", usd.Id, 1_250.5m, Today)));
        await accountant.OkAsync(accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Voucher("IN", "INTEREST", usd.Id, 0.07m, Today)));
        Assert.Equal(5_000m - 40.25m - 1_250.5m + 0.07m, (await accountant.OkAsync(accountant.GetAsync<BankAccountDto>($"/api/bank-accounts/{usd.Id}"))).Balance);

        // more decimals than the currency has: refused (USD 2, JPY 0 – from core.Currency), VND stays whole đồng
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Voucher("OUT", "BANK_FEE", usd.Id, 40.255m, Today))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Voucher("OUT", "BANK_FEE", jpy.Id, 100.5m, Today))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Voucher("OUT", "BANK_FEE", vnd.Id, 1_000.5m, Today))).Status);
        await accountant.OkAsync(accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Voucher("OUT", "BANK_FEE", jpy.Id, 330m, Today)));
        await accountant.OkAsync(accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Voucher("OUT", "BANK_FEE", vnd.Id, 11_000m, Today)));
    }

    // ------------------------------------------------------------------------------------------------ M-18
    [Fact]
    public async Task M18_same_idempotency_key_returns_the_first_voucher_and_moves_the_money_once()
    {
        var admin = await f.LoginAsync();
        var accountant = await Fin.AccountantAsync(f, admin);
        var bank = await Fin.BankAsync(accountant, 50_000_000m);
        var body = Voucher("OUT", "OTHER_OUT", bank.Id, 1_500_000m, Today, "Chi tiếp khách");

        // retry after a lost response: same key → same voucher, one bank transaction
        var key = Guid.NewGuid().ToString();
        var first = await accountant.OkAsync(PostWithKeyAsync<CashVoucherDetail>(accountant, "/api/cash-vouchers", body, key));
        var again = await accountant.OkAsync(PostWithKeyAsync<CashVoucherDetail>(accountant, "/api/cash-vouchers", body, key));
        Assert.Equal((first.Id, first.VoucherNo), (again.Id, again.VoucherNo));

        // double click: several requests with one key at the same time → one voucher
        var key2 = Guid.NewGuid().ToString();
        var burst = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => PostWithKeyAsync<CashVoucherDetail>(accountant, "/api/cash-vouchers", body, key2)));
        Assert.All(burst, r => Assert.True(r.Status is HttpStatusCode.OK or HttpStatusCode.Created, r.Body));
        Assert.Single(burst.Select(r => r.Data!.Id).Distinct());
        Assert.NotEqual(first.Id, burst[0].Data!.Id);

        var list = await accountant.OkAsync(accountant.GetAsync<PagedResult<CashVoucherListItem>>($"/api/cash-vouchers?bankAccountId={bank.Id}&pageSize=50"));
        Assert.Equal(2, list.Items.Count);
        Assert.Equal(50_000_000m - 3_000_000m, (await accountant.OkAsync(accountant.GetAsync<BankAccountDto>($"/api/bank-accounts/{bank.Id}"))).Balance);

        // the key belongs to that request: another body, or another user, is refused; no key = old behaviour (a new voucher each time)
        var other = await PostWithKeyAsync<CashVoucherDetail>(accountant, "/api/cash-vouchers", Voucher("OUT", "OTHER_OUT", bank.Id, 2_000_000m, Today), key);
        Assert.Equal((HttpStatusCode.Conflict, "IDEMPOTENCY_KEY_REUSED"), (other.Status, other.Error!.Code));
        var accountant2 = await Fin.AccountantAsync(f, admin);
        Assert.Equal("IDEMPOTENCY_KEY_REUSED", (await PostWithKeyAsync<CashVoucherDetail>(accountant2, "/api/cash-vouchers", body, key)).Error!.Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostWithKeyAsync<CashVoucherDetail>(accountant, "/api/cash-vouchers", body, new string('x', 101))).Status);
        var n1 = await accountant.OkAsync(accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", body));
        var n2 = await accountant.OkAsync(accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", body));
        Assert.NotEqual(n1.Id, n2.Id);
    }

    [Fact]
    public async Task M18_same_idempotency_key_returns_the_first_expense_request_and_payment_order()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var power = await admin.OkAsync(admin.PostAsync<PartnerDetail>("/api/partners", new
        {
            partnerName = "Điện lực " + TestData.Unique("EVN"), partnerType = "ORGANIZATION", isSupplier = true, status = "ACTIVE",
        }));
        var body = new
        {
            projectId = (long?)project.Id, partnerId = power.Id, category = "ELECTRICITY", expenseDate = Today, periodFrom = (string?)null, periodTo = (string?)null,
            invoiceSeries = (string?)"1K26TEV", invoiceNo = TestData.Unique("HD"), invoiceDate = Today, description = "Tiền điện công trường",
            subtotalAmount = 2_000_000m, vatAmount = 200_000m, rowVersion = (string?)null,
        };
        var key = Guid.NewGuid().ToString();
        var r1 = await admin.OkAsync(PostWithKeyAsync<ExpenseRequestDetail>(admin, "/api/expense-requests", body, key));
        var r2 = await admin.OkAsync(PostWithKeyAsync<ExpenseRequestDetail>(admin, "/api/expense-requests", body, key));
        Assert.Equal(r1.Id, r2.Id);

        // approved → payable → plan → payment order: a retried "create order" returns the order instead of ORDER_EXISTS
        var r = await admin.OkAsync(admin.PostAsync<ExpenseRequestDetail>($"/api/expense-requests/{r1.Id}/submit", null));
        await Commercial.ApproveAsync(director, r.WorkflowInstanceId!.Value);
        r = await admin.OkAsync(admin.GetAsync<ExpenseRequestDetail>($"/api/expense-requests/{r1.Id}"));
        var bank = await Fin.BankAsync(admin, 50_000_000m);
        var plan = await Fin.ApprovedPlanAsync(admin, director, r.PayableId!.Value, 2_200_000m, bank.Id);
        var url = $"/api/payment-plans/{plan.Id}/lines/{plan.Lines.Single().Id}/order";
        var orderKey = Guid.NewGuid().ToString();
        var o1 = await admin.OkAsync(PostWithKeyAsync<PaymentOrderDto>(admin, url, new { }, orderKey));
        var o2 = await admin.OkAsync(PostWithKeyAsync<PaymentOrderDto>(admin, url, new { }, orderKey));
        Assert.Equal(o1.Id, o2.Id);
        Assert.Equal("ORDER_EXISTS", (await admin.PostAsync<PaymentOrderDto>(url, new { })).Error!.Code); // without the key: still refused as before
    }

    // ------------------------------------------------------------------------------------------------ M-05 / Q4
    [Fact]
    public async Task M05_loan_principal_and_tax_are_never_project_cost_but_loan_interest_is()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var accountant = await Fin.AccountantAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var bank = await Fin.BankAsync(accountant, 100_000_000m);
        object Lines(decimal amount) => new { lines = new[] { new { projectId = project.Id, costCodeId = (long?)null, amount, note = (string?)null } } };

        foreach (var category in new[] { "LOAN_REPAY", "TAX" })
        {
            var v = await accountant.OkAsync(accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Voucher("OUT", category, bank.Id, 10_000_000m, Today)));
            Assert.False(v.CanAllocate);
            var res = await accountant.PutAsync<CashVoucherDetail>($"/api/cash-vouchers/{v.Id}/allocations", Lines(5_000_000m));
            Assert.Equal((HttpStatusCode.UnprocessableEntity, "NOT_ALLOCATABLE"), (res.Status, res.Error!.Code));
            Assert.Equal("NOT_ALLOCATABLE", (await accountant.PostAsync<AllocationProposal>($"/api/cash-vouchers/{v.Id}/allocation-proposal",
                new { basis = "CONTRACT_VALUE" })).Error!.Code);
        }
        Assert.Equal(0m, await ProjectCostAsync(admin, project.Id, "CASH_VOUCHER"));

        // loan interest has its own category and is charged to the project
        var interest = await accountant.OkAsync(accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Voucher("OUT", "LOAN_INTEREST", bank.Id, 3_000_000m, Today)));
        Assert.True(interest.CanAllocate);
        await accountant.OkAsync(accountant.PutAsync<CashVoucherDetail>($"/api/cash-vouchers/{interest.Id}/allocations", Lines(3_000_000m)));
        Assert.Equal(3_000_000m, await ProjectCostAsync(admin, project.Id, "CASH_VOUCHER"));
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Voucher("IN", "LOAN_INTEREST", bank.Id, 1_000m, Today))).Status);
    }

    // ------------------------------------------------------------------------------------------------ M-04 (labour)
    [Fact]
    public async Task M04_salary_voucher_and_hronline_labour_of_one_project_and_period_need_an_explicit_choice()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var accountant = await Fin.AccountantAsync(f, admin);
        var p1 = await Fin.ActiveProjectAsync(f, admin, director);
        var p2 = await Fin.ActiveProjectAsync(f, admin, director);
        int year;
        await using (var db = f.OpenDb())
        {
            var used = (await db.QueryAsync<int>("SELECT DISTINCT YEAR(StartDate) FROM core.FiscalPeriod")).ToHashSet();
            year = Enumerable.Range(1700, 150).Where(y => !used.Contains(y)).OrderBy(_ => Random.Shared.Next()).First();
        }
        var june = await admin.OkAsync(admin.PostAsync<Conbase.Application.Admin.FiscalPeriodDto>("/api/admin/fiscal-periods", new
        {
            periodCode = $"{year}-06", startDate = $"{year}-06-01", endDate = $"{year}-06-30",
        }));
        var bank = await AccountAsync(accountant, "VND", 2_000_000_000m, $"{year}-01-01");

        // HrOnline brings June labour of p1; a June salary voucher charged to p1 would count the same labour twice
        await admin.OkAsync(admin.PostAsync<List<LaborImportDto>>($"/api/projects/{p1.Id}/labor-costs", new
        {
            fiscalPeriodId = june.Id, hrOnlineBatchRef = TestData.Unique("HRO"), employeeCount = 20, amount = 300_000_000m,
        }));
        var salary = await accountant.OkAsync(accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Voucher("OUT", "SALARY", bank.Id, 280_000_000m, $"{year}-06-28")));
        object Lines(long projectId, bool confirm) => new
        {
            lines = new[] { new { projectId, costCodeId = (long?)null, amount = 280_000_000m, note = (string?)"Lương tháng 6" } }, confirmLaborOverlap = confirm,
        };
        var blocked = await accountant.PutAsync<CashVoucherDetail>($"/api/cash-vouchers/{salary.Id}/allocations", Lines(p1.Id, false));
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "LABOR_COST_OVERLAP"), (blocked.Status, blocked.Error?.Code));
        Assert.Equal(300_000_000m, await ProjectCostAsync(admin, p1.Id, "LABOR") + await ProjectCostAsync(admin, p1.Id, "CASH_VOUCHER"));
        // the user states it is another cost (e.g. office staff, not in HrOnline): allowed and audited
        await accountant.OkAsync(accountant.PutAsync<CashVoucherDetail>($"/api/cash-vouchers/{salary.Id}/allocations", Lines(p1.Id, true)));

        // other way round: July salary of p2 (June payroll paid in July) charged first, then HrOnline June labour of p2 arrives
        var july = await accountant.OkAsync(accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Voucher("OUT", "SALARY", bank.Id, 280_000_000m, $"{year}-07-05")));
        await accountant.OkAsync(accountant.PutAsync<CashVoucherDetail>($"/api/cash-vouchers/{july.Id}/allocations", Lines(p2.Id, false)));
        var import = new { fiscalPeriodId = june.Id, hrOnlineBatchRef = TestData.Unique("HRO"), employeeCount = 20, amount = 300_000_000m, confirmSalaryOverlap = false };
        var refused = await admin.PostAsync<List<LaborImportDto>>($"/api/projects/{p2.Id}/labor-costs", import);
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "LABOR_COST_OVERLAP"), (refused.Status, refused.Error?.Code));
        Assert.Equal(0m, await ProjectCostAsync(admin, p2.Id, "LABOR"));
        await admin.OkAsync(admin.PostAsync<List<LaborImportDto>>($"/api/projects/{p2.Id}/labor-costs", import with { confirmSalaryOverlap = true }));
        Assert.Equal(300_000_000m, await ProjectCostAsync(admin, p2.Id, "LABOR"));
    }
}

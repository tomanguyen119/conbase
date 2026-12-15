using System.Net;
using Conbase.Application.Finance;
using Conbase.Application.Purchasing;
using Conbase.Infrastructure.Jobs;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// V050: (1) a payment is split over projects by percent / cost / revenue / contract value – proposed in whole đồng, saved with its basis and ratios;
/// (2) a foreign-currency cash fund is counted on form 08b-TT with the VND equivalent at the count's exchange rate; (3) each cash fund may have a
/// periodic count schedule whose responsible person is reminded once when the count is due and once when it is overdue.
/// </summary>
[Collection("api")]
public class CashRatioScheduleTests(ConbaseFactory f)
{
    private static readonly DateOnly TodayDate = DateOnly.FromDateTime(DateTime.Today);
    private static readonly string Today = TodayDate.ToString("yyyy-MM-dd");

    private static object Voucher(string category, long bankId, decimal amount) => new
    {
        direction = "OUT", category, bankAccountId = bankId, targetAccountId = (long?)null, voucherDate = Today, amount, partnerId = (long?)null,
        personName = (string?)null, reference = (string?)null, description = "Phí ngân hàng", originalDocs = (string?)null,
    };

    private static Task<BankAccountDto> CashFundAsync(ApiClient api, string currency, decimal opening, DateOnly openingDate) =>
        api.OkAsync(api.PostAsync<BankAccountDto>("/api/bank-accounts", new
        {
            accountType = "CASH", accountCode = TestData.Unique("QTM"), accountName = $"Quỹ tiền mặt {currency}", currencyCode = currency,
            openingBalance = opening, openingDate = openingDate.ToString("yyyy-MM-dd"), minimumBalance = 0m,
        }));

    [Fact]
    public async Task A_payment_is_split_by_percent_cost_revenue_or_contract_value_and_saved_with_its_basis()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var accountant = await Fin.AccountantAsync(f, admin);
        var p1 = await Fin.ActiveProjectAsync(f, admin, director);
        var p2 = await Fin.ActiveProjectAsync(f, admin, director);
        var bank = await Fin.BankAsync(accountant, 50_000_000m);
        var fee = await accountant.OkAsync(accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Voucher("BANK_FEE", bank.Id, 1_000_001m)));
        var url = $"/api/cash-vouchers/{fee.Id}/allocation-proposal";

        // weights: cost / revenue INCURRED in March 2019 (a cash voucher allocation is never a weight), contract values
        await using (var db = f.OpenDb())
        {
            const string ins = """
                INSERT fin.ProjectLedger(TenantId, CompanyId, ProjectId, Category, Stage, EntryDate, Amount, SourceType, SourceId)
                SELECT TenantId, CompanyId, Id, @category, N'INCURRED', @date, @amount, @source, @sid FROM prj.Project WHERE Id = @id
                """;
            var n = 0;
            foreach (var (id, category, amount, source, date) in new[]
            {
                (p1.Id, "COST", 600m, "STOCK", "2019-03-10"), (p2.Id, "COST", 400m, "STOCK", "2019-03-31"), (p2.Id, "COST", 9_000m, "CASH_VOUCHER", "2019-03-15"),
                (p1.Id, "COST", 5_000m, "STOCK", "2019-04-01"), (p1.Id, "REVENUE", 100m, "ACCEPTANCE", "2019-03-05"), (p2.Id, "REVENUE", 300m, "ACCEPTANCE", "2019-03-06"),
            })
                await db.ExecuteAsync(ins, new { id, category, amount, source, date, sid = -(id * 10 + ++n) });   // negative ids: never a real document
            await db.ExecuteAsync("UPDATE prj.Project SET ContractValue = CASE WHEN Id = @a THEN 3000000 ELSE 1000000 END WHERE Id IN (@a, @b)", new { a = p1.Id, b = p2.Id });
        }
        object Req(string basis, object[]? projects, string? from = null, string? to = null, decimal? amount = null) =>
            new { basis, projects, amount, from, to, costCodeId = (long?)null };
        object[] Both = [new { projectId = p1.Id, percent = (decimal?)null }, new { projectId = p2.Id, percent = (decimal?)null }];

        // ---- percent: 60 / 40 of 1.000.001 → the spare đồng goes to the larger remainder
        var pr = await accountant.OkAsync(accountant.PostAsync<AllocationProposal>(url, Req("PERCENT",
            [new { projectId = p1.Id, percent = (decimal?)60m }, new { projectId = p2.Id, percent = (decimal?)40m }])));
        Assert.Equal([(p1.Id, 600_001m, 0.6m), (p2.Id, 400_000m, 0.4m)], pr.Lines.Select(l => (l.ProjectId, l.Amount, l.Ratio)));
        Assert.Equal(1_000_001m, pr.Amount);

        // ---- cost of the period (the cash voucher row and April are left out), revenue, contract value
        pr = await accountant.OkAsync(accountant.PostAsync<AllocationProposal>(url, Req("COST", Both, "2019-03-01", "2019-03-31")));
        Assert.Equal([(600m, 600_001m), (400m, 400_000m)], pr.Lines.Select(l => (l.Weight, l.Amount)));
        Assert.Equal((1_000m, new DateOnly(2019, 3, 1)), (pr.TotalWeight, pr.From!.Value));
        pr = await accountant.OkAsync(accountant.PostAsync<AllocationProposal>(url, Req("REVENUE", Both, "2019-03-01", "2019-03-31")));
        Assert.Equal([(p1.Id, 250_000m), (p2.Id, 750_001m)], pr.Lines.Select(l => (l.ProjectId, l.Amount)));
        pr = await accountant.OkAsync(accountant.PostAsync<AllocationProposal>(url, Req("CONTRACT_VALUE", Both, amount: 400_000m)));
        Assert.Equal([300_000m, 100_000m], pr.Lines.Select(l => l.Amount));
        // without a project list: every open project in scope with cost in the period
        pr = await accountant.OkAsync(accountant.PostAsync<AllocationProposal>(url, Req("COST", null, "2019-03-01", "2019-03-31")));
        Assert.Contains(pr.Lines, l => l.ProjectId == p1.Id);
        Assert.Contains(pr.Lines, l => l.ProjectId == p2.Id);
        Assert.Equal(1_000_001m, pr.Lines.Sum(l => l.Amount));

        // ---- validation
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<AllocationProposal>(url, Req("PERCENT",
            [new { projectId = p1.Id, percent = (decimal?)60m }, new { projectId = p2.Id, percent = (decimal?)30m }]))).Status);   // ≠ 100%
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<AllocationProposal>(url, Req("COST", Both))).Status);   // no period
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<AllocationProposal>(url, Req("COST",
            [new { projectId = p1.Id, percent = (decimal?)50m }], "2019-03-01", "2019-03-31"))).Status);                            // % only for PERCENT
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<AllocationProposal>(url, Req("MANUAL", Both))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<AllocationProposal>(url, Req("CONTRACT_VALUE", Both, amount: 1.5m))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<AllocationProposal>(url, Req("CONTRACT_VALUE", Both, amount: 1_000_002m))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<AllocationProposal>(url, Req("CONTRACT_VALUE",
            [new { projectId = 999_999_999L, percent = (decimal?)null }]))).Status);
        Assert.Equal("NO_ALLOCATION_BASIS", (await accountant.PostAsync<AllocationProposal>(url, Req("COST", Both, "1990-01-01", "1990-01-31"))).Error!.Code);

        // ---- save the cost split: the basis, the period and each line's ratio are kept; the ledger gets the amounts
        pr = await accountant.OkAsync(accountant.PostAsync<AllocationProposal>(url, Req("COST", Both, "2019-03-01", "2019-03-31")));
        var save = $"/api/cash-vouchers/{fee.Id}/allocations";
        var lines = pr.Lines.Select(l => new { projectId = l.ProjectId, costCodeId = l.CostCodeId, amount = l.Amount, note = (string?)null, ratio = (decimal?)l.Ratio }).ToArray();
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PutAsync<CashVoucherDetail>(save, new { basis = "COST", lines })).Status);          // no period
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PutAsync<CashVoucherDetail>(save, new { basis = "PERCENT", from = "2019-03-01", to = "2019-03-31", lines })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PutAsync<CashVoucherDetail>(save, new { basis = "SIZE", lines })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PutAsync<CashVoucherDetail>(save, new { basis = "COST", from = "2019-03-01", to = "2019-03-31",
            lines = new[] { new { projectId = p1.Id, costCodeId = (long?)null, amount = 1_000m, note = (string?)null, ratio = (decimal?)1.5m } } })).Status);
        var d = await accountant.OkAsync(accountant.PutAsync<CashVoucherDetail>(save, new { basis = "COST", from = "2019-03-01", to = "2019-03-31", lines }));
        Assert.Equal(("COST", new DateOnly(2019, 3, 1), new DateOnly(2019, 3, 31)), (d.AllocationBasis, d.AllocationFrom!.Value, d.AllocationTo!.Value));
        Assert.Equal([0.6m, 0.4m], d.Allocations.Select(a => a.Ratio!.Value));
        var ledger = await admin.OkAsync(admin.GetAsync<PagedResult<LedgerEntryDto>>($"/api/projects/{p1.Id}/ledger?sourceType=CASH_VOUCHER&stage=INCURRED&pageSize=100"));
        Assert.Equal(600_001m, ledger.Items.Sum(e => e.Amount));

        // ---- re-saved by hand: basis MANUAL, no ratios; emptied: no basis
        d = await accountant.OkAsync(accountant.PutAsync<CashVoucherDetail>(save, new { lines = new[] {
            new { projectId = p2.Id, costCodeId = (long?)null, amount = 500_000m, note = (string?)null } } }));
        Assert.Equal(("MANUAL", (DateOnly?)null, (decimal?)null), (d.AllocationBasis, d.AllocationFrom, d.Allocations.Single().Ratio));
        d = await accountant.OkAsync(accountant.PutAsync<CashVoucherDetail>(save, new { lines = Array.Empty<object>() }));
        Assert.Null(d.AllocationBasis);

        // ---- rights and status
        var engineer = await f.LoginAsync((await TestData.CreateUserAsync(f, admin, "eng", [("SITE_ENGINEER", "COMPANY", null)])).UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.PostAsync<AllocationProposal>(url, Req("CONTRACT_VALUE", Both))).Status);
        var income = await accountant.OkAsync(accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", new
        {
            direction = "IN", category = "INTEREST", bankAccountId = bank.Id, targetAccountId = (long?)null, voucherDate = Today, amount = 10_000m,
            partnerId = (long?)null, personName = (string?)null, reference = (string?)null, description = "Lãi", originalDocs = (string?)null,
        }));
        Assert.Equal("NOT_ALLOCATABLE", (await accountant.PostAsync<AllocationProposal>($"/api/cash-vouchers/{income.Id}/allocation-proposal",
            Req("CONTRACT_VALUE", Both))).Error!.Code);
    }

    [Fact]
    public async Task A_foreign_currency_fund_is_counted_on_08b_with_the_vnd_equivalent()
    {
        var admin = await f.LoginAsync();
        var accountant = await Fin.AccountantAsync(f, admin);
        var usd = await CashFundAsync(accountant, "USD", 1_000m, TodayDate.AddDays(-30));
        var vnd = await CashFundAsync(accountant, "VND", 0m, TodayDate.AddDays(-30));
        object Count(long account, decimal actual, decimal? exchangeRate, string? reason = "Thiếu") => new
        {
            bankAccountId = account, countDate = Today, actualAmount = actual, lines = (object[]?)null, members = "Ông A", cashierName = "Bà B", reason,
            conclusion = (string?)null, exchangeRate,
        };

        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CashCountDetail>("/api/cash-counts", Count(usd.Id, 990m, null))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CashCountDetail>("/api/cash-counts", Count(usd.Id, 990m, -1m))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CashCountDetail>("/api/cash-counts", Count(usd.Id, 990m, 25_000.1234567m))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CashCountDetail>("/api/cash-counts", Count(vnd.Id, 0m, 1m, null))).Status);

        var c = await accountant.OkAsync(accountant.PostAsync<CashCountDetail>("/api/cash-counts", Count(usd.Id, 990m, 25_450.5m)));
        Assert.Equal(("USD", "08b-TT", 25_450.5m), (c.CurrencyCode, c.FormCode, c.ExchangeRate!.Value));
        Assert.Equal((1_000m, 990m, -10m), (c.BookBalance, c.ActualAmount, c.Difference));
        Assert.Equal((25_450_500m, 25_195_995m, -254_505m), (c.BookBalanceVnd!.Value, c.ActualAmountVnd!.Value, c.DifferenceVnd!.Value));
        var item = (await accountant.OkAsync(accountant.GetAsync<PagedResult<CashCountListItem>>($"/api/cash-counts?bankAccountId={usd.Id}"))).Items.Single();
        Assert.Equal(("USD", (decimal?)25_450.5m), (item.CurrencyCode, item.ExchangeRate));

        var v = await accountant.OkAsync(accountant.PostAsync<CashCountDetail>("/api/cash-counts", Count(vnd.Id, 0m, null, null)));
        Assert.Equal(("VND", "08a-TT", (decimal?)null, (decimal?)null), (v.CurrencyCode, v.FormCode, v.ExchangeRate, v.BookBalanceVnd));
    }

    [Fact]
    public async Task A_scheduled_fund_reminds_its_responsible_person_once_per_stage_until_counted()
    {
        var admin = await f.LoginAsync();
        var accountant = await Fin.AccountantAsync(f, admin);
        var bank = await Fin.BankAsync(accountant, 1_000_000m);
        var opening = TodayDate.AddDays(-400);
        var fund = await CashFundAsync(accountant, "VND", 0m, opening);
        var cashier = await TestData.CreateUserAsync(f, admin, "tq", [("ACCOUNTANT", "COMPANY", null)]);
        const string url = "/api/cash-counts/schedules";
        CashCountScheduleDto Of(IEnumerable<CashCountScheduleDto> list) => list.Single(s => s.BankAccountId == fund.Id);

        var row = Of(await accountant.OkAsync(accountant.GetAsync<List<CashCountScheduleDto>>(url)));
        Assert.Equal(("NONE", (long?)null), (row.DueStatus, row.ScheduleId));
        Assert.DoesNotContain((await accountant.OkAsync(accountant.GetAsync<List<CashCountScheduleDto>>(url))), s => s.BankAccountId == bank.Id);

        object Input(string? frequency, long? responsible, bool active = true, string? rowVersion = null) => new
        {
            frequency, responsibleUserId = responsible, isActive = active, effectiveFrom = opening.ToString("yyyy-MM-dd"), rowVersion,
        };
        Assert.Equal("NOT_CASH_FUND", (await accountant.PutAsync<CashCountScheduleDto>($"{url}/{bank.Id}", Input("MONTHLY", null))).Error!.Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PutAsync<CashCountScheduleDto>($"{url}/{fund.Id}", Input("WEEKLY", null))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PutAsync<CashCountScheduleDto>($"{url}/{fund.Id}", Input("MONTHLY", 999_999_999L))).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await accountant.PutAsync<CashCountScheduleDto>($"{url}/999999999", Input("MONTHLY", null))).Status);

        // the responsible person is picked among the company's active internal staff
        var staff = await accountant.OkAsync(accountant.GetAsync<List<Conbase.Application.Workflow.UserPick>>($"{url}/staff?search={cashier.UserName}"));
        Assert.Equal(cashier.Id, staff.Single().Id);
        row = await accountant.OkAsync(accountant.PutAsync<CashCountScheduleDto>($"{url}/{fund.Id}", Input("MONTHLY", cashier.Id)));
        var (status, periodEnd) = CashCountCalendar.Evaluate("MONTHLY", opening, null, TodayDate);
        Assert.Equal(("MONTHLY", cashier.FullName, status, (DateOnly?)periodEnd), (row.Frequency, row.ResponsibleName, row.DueStatus, row.PeriodEnd));
        Assert.Contains(status, new[] { "DUE", "OVERDUE" });
        // a change needs the current row version
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PutAsync<CashCountScheduleDto>($"{url}/{fund.Id}", Input("MONTHLY", cashier.Id))).Status);
        var stale = row.RowVersion;
        row = await accountant.OkAsync(accountant.PutAsync<CashCountScheduleDto>($"{url}/{fund.Id}", Input("MONTHLY", cashier.Id, rowVersion: row.RowVersion)));
        Assert.Equal(HttpStatusCode.Conflict, (await accountant.PutAsync<CashCountScheduleDto>($"{url}/{fund.Id}", Input("MONTHLY", cashier.Id, rowVersion: stale))).Status);

        // only the system job sends reminders: once for the stage, not again on the next run
        using (var scope = f.Services.CreateScope())
            await Assert.ThrowsAsync<ForbiddenException>(() => scope.ServiceProvider.GetRequiredService<CashCountScheduleService>().RunRemindersAsync());
        var scheduler = new CashCountReminderScheduler(f.Services.GetRequiredService<IServiceScopeFactory>(), new JobOptions(), NullLogger<CashCountReminderScheduler>.Instance);
        await scheduler.RunOnceAsync(CancellationToken.None);
        await scheduler.RunOnceAsync(CancellationToken.None);
        await using var db = f.OpenDb();
        Task<int> Notes() => db.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM core.Notification WHERE EntityName = N'pay.CashCountSchedule' AND EntityId = @id AND UserId = @user",
            new { id = row.ScheduleId, user = cashier.Id });
        Assert.Equal(1, await Notes());
        var mark = await db.QuerySingleAsync<(string Stage, DateTime End)>(
            "SELECT LastReminderStage, CAST(LastReminderPeriodEnd AS datetime2) FROM pay.CashCountSchedule WHERE Id = @id", new { id = row.ScheduleId });
        Assert.Equal((status, periodEnd), (mark.Stage, DateOnly.FromDateTime(mark.End)));

        // counted: done, the next period end is shown and nothing more is sent
        await accountant.OkAsync(accountant.PostAsync<CashCountDetail>("/api/cash-counts", new
        {
            bankAccountId = fund.Id, countDate = Today, actualAmount = 0m, lines = (object[]?)null, members = "Ông A", cashierName = "Bà B",
            reason = (string?)null, conclusion = (string?)null,
        }));
        row = Of(await accountant.OkAsync(accountant.GetAsync<List<CashCountScheduleDto>>(url)));
        Assert.Equal(("DONE", (DateOnly?)CashCountCalendar.Next("MONTHLY", CashCountCalendar.Target("MONTHLY", TodayDate))), (row.DueStatus, row.PeriodEnd));
        await scheduler.RunOnceAsync(CancellationToken.None);
        Assert.Equal(1, await Notes());

        // switched off: no status
        row = await accountant.OkAsync(accountant.PutAsync<CashCountScheduleDto>($"{url}/{fund.Id}", Input("MONTHLY", cashier.Id, false, row.RowVersion)));
        Assert.Equal("NONE", row.DueStatus);

        var engineer = await f.LoginAsync((await TestData.CreateUserAsync(f, admin, "eng", [("SITE_ENGINEER", "COMPANY", null)])).UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.PutAsync<CashCountScheduleDto>($"{url}/{fund.Id}", Input("YEARLY", null))).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.GetAsync<List<Conbase.Application.Workflow.UserPick>>($"{url}/staff")).Status);
    }
}

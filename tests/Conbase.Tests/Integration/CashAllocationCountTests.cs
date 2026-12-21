using System.Net;
using Conbase.Application.Estimates;
using Conbase.Application.Finance;
using Conbase.Application.Purchasing;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// V044: (1) an other payment (bank fee, loan interest…) charged to projects posts COST INCURRED + SETTLED once per allocation; re-allocating and
/// cancelling reverse the earlier postings, so the project cost always equals the current allocation. (2) A cash count takes the book balance at the
/// end of the count date, records the difference and is settled by exactly one other receipt / payment voucher of that difference.
/// </summary>
[Collection("api")]
public class CashAllocationCountTests(ConbaseFactory f)
{
    private static readonly DateOnly TodayDate = DateOnly.FromDateTime(DateTime.Today);
    private static readonly string Today = TodayDate.ToString("yyyy-MM-dd");

    private static object Voucher(string direction, string category, long bankId, decimal amount, long? cashCountId = null) => new
    {
        direction, category, bankAccountId = bankId, targetAccountId = (long?)null, voucherDate = Today, amount, partnerId = (long?)null,
        personName = (string?)null, reference = (string?)null, description = "Nội dung", originalDocs = (string?)null, cashCountId,
    };

    private static async Task<decimal> ProjectCashVoucherCostAsync(ApiClient api, long projectId, string stage) =>
        (await api.OkAsync(api.GetAsync<PagedResult<LedgerEntryDto>>($"/api/projects/{projectId}/ledger?sourceType=CASH_VOUCHER&stage={stage}&pageSize=100")))
            .Items.Sum(e => e.Amount);

    [Fact]
    public async Task Bank_fees_and_interest_are_charged_to_projects_and_reversed_on_reallocation_or_cancel()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var accountant = await Fin.AccountantAsync(f, admin);
        var p1 = await Fin.ActiveProjectAsync(f, admin, director);
        var p2 = await Fin.ActiveProjectAsync(f, admin, director);
        var bank = await Fin.BankAsync(accountant, 50_000_000m);
        var costCode = await admin.OkAsync(admin.PostAsync<CostCodeDto>("/api/boqs/cost-codes", new { costCode = TestData.Unique("LV"), costName = "Lãi vay", costElement = "OVERHEAD" }));

        var interest = await accountant.OkAsync(accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Voucher("OUT", "LOAN_INTEREST", bank.Id, 12_000_000m)));
        Assert.True(interest.CanAllocate);
        Assert.Empty(interest.Allocations);
        var url = $"/api/cash-vouchers/{interest.Id}/allocations";

        // ---- validation: more than the voucher, a closed category, duplicates, unknown project, cents
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PutAsync<CashVoucherDetail>(url, new { lines = new[] {
            new { projectId = p1.Id, costCodeId = (long?)null, amount = 8_000_000m, note = (string?)null },
            new { projectId = p2.Id, costCodeId = (long?)null, amount = 5_000_000m, note = (string?)null } } })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PutAsync<CashVoucherDetail>(url, new { lines = new[] {
            new { projectId = p1.Id, costCodeId = (long?)null, amount = 1_000m, note = (string?)null },
            new { projectId = p1.Id, costCodeId = (long?)null, amount = 2_000m, note = (string?)null } } })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PutAsync<CashVoucherDetail>(url, new { lines = new[] {
            new { projectId = 999_999_999L, costCodeId = (long?)null, amount = 1_000m, note = (string?)null } } })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PutAsync<CashVoucherDetail>(url, new { lines = new[] {
            new { projectId = p1.Id, costCodeId = (long?)null, amount = 1_000.5m, note = (string?)null } } })).Status);
        var interestIn = await accountant.OkAsync(accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Voucher("IN", "INTEREST", bank.Id, 100_000m)));
        Assert.False(interestIn.CanAllocate);
        Assert.Equal("NOT_ALLOCATABLE", (await accountant.PutAsync<CashVoucherDetail>($"/api/cash-vouchers/{interestIn.Id}/allocations", new { lines = new[] {
            new { projectId = p1.Id, costCodeId = (long?)null, amount = 1_000m, note = (string?)null } } })).Error!.Code);

        // ---- interest of the loan split between two projects (part stays at company level)
        var d = await accountant.OkAsync(accountant.PutAsync<CashVoucherDetail>(url, new { lines = new[] {
            new { projectId = p1.Id, costCodeId = (long?)costCode.Id, amount = 7_000_000m, note = (string?)"Lãi vay tháng 12" },
            new { projectId = p2.Id, costCodeId = (long?)null, amount = 3_000_000m, note = (string?)null } } }));
        Assert.Equal((2, 10_000_000m), (d.Allocations.Count, d.Allocations.Sum(a => a.Amount)));
        Assert.Equal((p1.ProjectCode, costCode.CostCode), (d.Allocations[0].ProjectCode, d.Allocations[0].CostCode));
        Assert.Equal(7_000_000m, await ProjectCashVoucherCostAsync(admin, p1.Id, "INCURRED"));
        Assert.Equal(7_000_000m, await ProjectCashVoucherCostAsync(admin, p1.Id, "SETTLED"));
        Assert.Equal(3_000_000m, await ProjectCashVoucherCostAsync(admin, p2.Id, "INCURRED"));
        var entry = (await admin.OkAsync(admin.GetAsync<PagedResult<LedgerEntryDto>>($"/api/projects/{p1.Id}/ledger?sourceType=CASH_VOUCHER"))).Items.First();
        Assert.Equal(interest.VoucherNo, entry.SourceNo);
        Assert.Equal(50_000_000m - 12_000_000m + 100_000m,                                       // allocating moves no money
            (await accountant.OkAsync(accountant.GetAsync<BankAccountDto>($"/api/bank-accounts/{bank.Id}"))).Balance);

        // ---- re-allocation: everything to project 2; project 1 goes back to zero, the ledger keeps the history (postings + reversals)
        d = await accountant.OkAsync(accountant.PutAsync<CashVoucherDetail>(url, new { lines = new[] {
            new { projectId = p2.Id, costCodeId = (long?)null, amount = 12_000_000m, note = (string?)null } } }));
        Assert.Single(d.Allocations);
        Assert.Equal(0m, await ProjectCashVoucherCostAsync(admin, p1.Id, "INCURRED"));
        Assert.Equal(12_000_000m, await ProjectCashVoucherCostAsync(admin, p2.Id, "INCURRED"));
        Assert.Equal(12_000_000m, await ProjectCashVoucherCostAsync(admin, p2.Id, "SETTLED"));
        Assert.Equal(4, (await admin.OkAsync(admin.GetAsync<PagedResult<LedgerEntryDto>>($"/api/projects/{p1.Id}/ledger?sourceType=CASH_VOUCHER"))).Items.Count);

        // ---- cancelling the voucher takes the cost out of the projects; a cancelled voucher cannot be allocated
        await accountant.OkAsync(accountant.PostAsync<CashVoucherDetail>($"/api/cash-vouchers/{interest.Id}/cancel", new { reason = "Ghi nhầm khoản vay" }));
        Assert.Equal(0m, await ProjectCashVoucherCostAsync(admin, p2.Id, "INCURRED"));
        Assert.Equal(0m, await ProjectCashVoucherCostAsync(admin, p2.Id, "SETTLED"));
        Assert.Equal("INVALID_STATUS", (await accountant.PutAsync<CashVoucherDetail>(url, new { lines = Array.Empty<object>() })).Error!.Code);

        // ---- rights: viewing the bank is not enough to allocate
        var engineer = await f.LoginAsync((await TestData.CreateUserAsync(f, admin, "eng", [("SITE_ENGINEER", "COMPANY", null)])).UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.PutAsync<CashVoucherDetail>(url, new { lines = Array.Empty<object>() })).Status);
    }

    [Fact]
    public async Task A_cash_count_records_the_difference_and_one_voucher_settles_it()
    {
        var admin = await f.LoginAsync();
        var accountant = await Fin.AccountantAsync(f, admin);
        var bank = await Fin.BankAsync(accountant, 10_000_000m);
        var cash = await accountant.OkAsync(accountant.PostAsync<BankAccountDto>("/api/bank-accounts", new
        {
            accountType = "CASH", accountCode = TestData.Unique("QTM"), accountName = "Quỹ tiền mặt", currencyCode = "VND", openingBalance = 0m,
            openingDate = "2026-01-01", minimumBalance = 0m,
        }));
        await accountant.OkAsync(accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", new
        {
            direction = "OUT", category = "TRANSFER", bankAccountId = bank.Id, targetAccountId = (long?)cash.Id, voucherDate = Today, amount = 5_000_000m,
            partnerId = (long?)null, personName = (string?)null, reference = (string?)null, description = "Rút tiền về quỹ", originalDocs = (string?)null,
        }));
        const string url = "/api/cash-counts";
        object Count(long account, decimal? actual, object[]? lines, string? reason = null, string? date = null) => new
        {
            bankAccountId = account, countDate = date ?? Today, actualAmount = actual, lines, members = "Ông A – Kế toán trưởng\nBà B – Thủ quỹ",
            cashierName = "Bà B", reason, conclusion = (string?)null,
        };

        // ---- validation
        Assert.Equal("NOT_CASH_FUND", (await accountant.PostAsync<CashCountDetail>(url, Count(bank.Id, 0m, null))).Error!.Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CashCountDetail>(url, Count(cash.Id, null, null))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CashCountDetail>(url, Count(cash.Id, 4_950_000m, null))).Status);   // no reason
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CashCountDetail>(url, Count(cash.Id, 1m,
            [new { denomination = 500_000m, quantity = 2 }], "x"))).Status);                                                                    // ≠ lines
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CashCountDetail>(url, Count(cash.Id, null,
            [new { denomination = 500_000m, quantity = 2 }, new { denomination = 500_000m, quantity = 1 }], "x"))).Status);                     // duplicate
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CashCountDetail>(url, Count(cash.Id, 0m, null,
            date: TodayDate.AddDays(1).ToString("yyyy-MM-dd")))).Status);

        // ---- counted by denomination: 4.950.000 against 5.000.000 in the book → short 50.000
        var count = await accountant.OkAsync(accountant.PostAsync<CashCountDetail>(url, Count(cash.Id, null,
            [new { denomination = 500_000m, quantity = 9 }, new { denomination = 200_000m, quantity = 2 }, new { denomination = 50_000m, quantity = 1 },
             new { denomination = 10_000m, quantity = 0 }], "Chi tạm ứng chưa có chứng từ")));
        Assert.StartsWith("KKQ-", count.CountNo);
        Assert.Equal((5_000_000m, 4_950_000m, -50_000m, 3), (count.BookBalance, count.ActualAmount, count.Difference, count.Lines.Count));
        Assert.Equal(500_000m, count.Lines[0].Denomination);
        Assert.Equal(5_000_000m, (await accountant.OkAsync(accountant.GetAsync<BankAccountDto>($"/api/bank-accounts/{cash.Id}"))).Balance);   // no money moved

        // ---- settlement: only an other payment of exactly 50.000 from this fund
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Voucher("OUT", "OTHER_OUT", cash.Id, 40_000m, count.Id))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Voucher("IN", "OTHER_IN", cash.Id, 50_000m, count.Id))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Voucher("OUT", "OTHER_OUT", bank.Id, 50_000m, count.Id))).Status);
        var settle = await accountant.OkAsync(accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Voucher("OUT", "OTHER_OUT", cash.Id, 50_000m, count.Id)));
        Assert.Equal((count.Id, count.CountNo), (settle.CashCountId, settle.CashCountNo));
        count = await accountant.OkAsync(accountant.GetAsync<CashCountDetail>($"{url}/{count.Id}"));
        Assert.Equal(settle.VoucherNo, count.SettlementVoucherNo);
        Assert.Equal(4_950_000m, (await accountant.OkAsync(accountant.GetAsync<BankAccountDto>($"/api/bank-accounts/{cash.Id}"))).Balance);
        Assert.Equal("CASH_COUNT_SETTLED", (await accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Voucher("OUT", "OTHER_OUT", cash.Id, 50_000m, count.Id))).Error!.Code);
        Assert.Equal("CASH_COUNT_SETTLED", (await accountant.PostAsync<CashCountDetail>($"{url}/{count.Id}/cancel", new { reason = "Nhầm" })).Error!.Code);

        // ---- the settlement voucher is cancelled: the count is open again and can be cancelled
        await accountant.OkAsync(accountant.PostAsync<CashVoucherDetail>($"/api/cash-vouchers/{settle.Id}/cancel", new { reason = "Đã tìm thấy chứng từ" }));
        count = await accountant.OkAsync(accountant.GetAsync<CashCountDetail>($"{url}/{count.Id}"));
        Assert.Null(count.SettlementVoucherId);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<CashCountDetail>($"{url}/{count.Id}/cancel", new { reason = " " })).Status);
        Assert.Equal("CANCELLED", (await accountant.OkAsync(accountant.PostAsync<CashCountDetail>($"{url}/{count.Id}/cancel", new { reason = "Kiểm kê lại" }))).Status);
        Assert.Equal("CASH_COUNT_SETTLED", (await accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Voucher("OUT", "OTHER_OUT", cash.Id, 50_000m, count.Id))).Error!.Code);

        // ---- a count that matches needs no reason and no settlement
        var ok = await accountant.OkAsync(accountant.PostAsync<CashCountDetail>(url, Count(cash.Id, 5_000_000m, null)));
        Assert.Equal(0m, ok.Difference);
        Assert.Equal("CASH_COUNT_NO_DIFFERENCE", (await accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Voucher("IN", "OTHER_IN", cash.Id, 1m, ok.Id))).Error!.Code);

        var list = await accountant.OkAsync(accountant.GetAsync<PagedResult<CashCountListItem>>($"{url}?bankAccountId={cash.Id}"));
        Assert.Equal(2, list.Total);

        // ---- rights
        var engineer = await f.LoginAsync((await TestData.CreateUserAsync(f, admin, "eng", [("SITE_ENGINEER", "COMPANY", null)])).UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.GetAsync<CashCountDetail>($"{url}/{ok.Id}")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.PostAsync<CashCountDetail>(url, Count(cash.Id, 0m, null, "x"))).Status);
    }
}

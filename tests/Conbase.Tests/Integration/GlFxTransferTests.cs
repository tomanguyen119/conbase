using System.Net;
using Conbase.Application.Accounting;
using Conbase.Application.Admin;
using Conbase.Application.Finance;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// V058: a transfer between a VND and a USD account (buying / selling foreign currency) records the amount received on the target account; the
/// ledger values it by its VND side and keeps the USD amount on the USD account, so the closing revaluation settles the difference; cancelling it
/// reverses both transactions and the entry.
/// </summary>
[Collection("api")]
public class GlFxTransferTests(ConbaseFactory f)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");

    private static object Transfer(long from, long to, decimal amount, decimal? targetAmount) => new
    {
        direction = "OUT", category = "TRANSFER", bankAccountId = from, targetAccountId = to, voucherDate = D(Today), amount, targetAmount,
        partnerId = (long?)null, personName = (string?)null, reference = (string?)null, description = "Mua / bán ngoại tệ", originalDocs = (string?)null,
    };

    [Fact]
    public async Task Buying_and_selling_usd_posts_at_the_vnd_side_and_keeps_the_usd_amount()
    {
        var api = await f.LoginAsync();
        var c = await api.OkAsync(api.PostAsync<CompanyDto>("/api/admin/companies", new { companyCode = TestData.Unique("FXT"), companyName = "Công ty mua bán ngoại tệ", baseCurrencyCode = "VND" }));
        api.UseCompany(c.Id);
        BankAccountDto Account(string cur, decimal opening) => api.OkAsync(api.PostAsync<BankAccountDto>("/api/bank-accounts", new
        {
            accountCode = TestData.Unique(cur), bankName = "Vietcombank", bankBranch = "CN Sài Gòn", accountNo = TestData.Unique("01"),
            accountName = "Công ty – " + cur, currencyCode = cur, openingBalance = opening, openingDate = "2026-01-01", minimumBalance = 0m,
        })).GetAwaiter().GetResult();
        var vnd = Account("VND", 100_000_000m);
        var usd = Account("USD", 0m);
        var vnd2 = Account("VND", 0m);

        // ---- validation
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Transfer(vnd.Id, usd.Id, 2_540_000m, null))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Transfer(vnd.Id, usd.Id, 2_540_000m, 100.123m))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Transfer(vnd.Id, vnd2.Id, 1_000m, 1_000m))).Status);

        // ---- buy 100.50 USD for 2 540 000 VND: OUT on the VND account, IN 100.50 on the USD account
        var buy = await api.OkAsync(api.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Transfer(vnd.Id, usd.Id, 2_540_000m, 100.5m)));
        Assert.Equal((100.5m, "USD"), (buy.TargetAmount!.Value, buy.TargetCurrencyCode));
        Assert.Equal(2_540_000m, buy.Transactions.Single(t => t.BankAccountId == vnd.Id && t.Direction == "OUT").Amount);
        Assert.Equal(100.5m, buy.Transactions.Single(t => t.BankAccountId == usd.Id && t.Direction == "IN").Amount);
        var list = await api.OkAsync(api.GetAsync<PagedResult<CashVoucherListItem>>($"/api/cash-vouchers?bankAccountId={usd.Id}"));
        Assert.Equal(100.5m, Assert.Single(list.Items).TargetAmount);

        // ---- sell 40 USD for 1 000 000 VND
        var sell = await api.OkAsync(api.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Transfer(usd.Id, vnd.Id, 40m, 1_000_000m)));
        Assert.Equal(1_000_000m, sell.Transactions.Single(t => t.BankAccountId == vnd.Id).Amount);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PostAsync<CashVoucherDetail>("/api/cash-vouchers", Transfer(usd.Id, vnd.Id, 40m, 1_000_000.5m))).Status);

        // ---- ledger: both post without a rate, valued by the VND side
        await api.OkAsync(api.PostAsync<int>("/api/gl/accounts/seed", new { }));
        await api.OkAsync(api.PostAsync<GlRunDto>("/api/gl/enable", new { startDate = "2026-01-02", confirm = true }));
        var issues = await api.OkAsync(api.GetAsync<PagedResult<GlIssueDto>>("/api/gl/issues?pageSize=100"));
        Assert.DoesNotContain(issues.Items, i => i.SourceType == "CASH_VOUCHER");

        var buyEntry = await EntryAsync(api, buy.Id);
        var usdIn = buyEntry.Lines.Single(l => l.AccountCode == "1122");
        Assert.Equal((2_540_000m, "USD", 100.5m, usd.Id), (usdIn.Debit, usdIn.CurrencyCode, usdIn.FxAmount!.Value, usdIn.BankAccountId!.Value));
        var vndOut = buyEntry.Lines.Single(l => l.AccountCode == "1121");
        Assert.Equal((2_540_000m, (string?)null, (decimal?)null), (vndOut.Credit, vndOut.CurrencyCode, vndOut.FxAmount));

        var sellEntry = await EntryAsync(api, sell.Id);
        var usdOut = sellEntry.Lines.Single(l => l.AccountCode == "1122");
        Assert.Equal((1_000_000m, "USD", 40m), (usdOut.Credit, usdOut.CurrencyCode, Math.Abs(usdOut.FxAmount!.Value)));
        Assert.Equal(1_000_000m, sellEntry.Lines.Single(l => l.AccountCode == "1121").Debit);

        // ---- USD account: 60.50 USD carried at 1 540 000; at 25 000 it is worth 1 512 500 → revaluation -27 500
        await api.OkAsync(api.PutAsync<GlRateDto>("/api/gl/fx/rates", new { currencyCode = "USD", rateDate = D(Today), rate = 25_000m }));
        var fx = await api.OkAsync(api.GetAsync<GlFxView>($"/api/gl/fx?asOf={D(Today)}"));
        var bal = fx.Balances.Single(b => b.AccountCode == "1122");
        Assert.Equal((60.5m, 1_540_000m, -27_500m), (bal.FxBalance, bal.VndBalance, bal.Difference!.Value));

        // ---- cancelling the sale voids both transactions and the next run reverses its entry
        var cancelled = await api.OkAsync(api.PostAsync<CashVoucherDetail>($"/api/cash-vouchers/{sell.Id}/cancel", new { reason = "Nhập nhầm" }));
        Assert.All(cancelled.Transactions, t => Assert.Equal("VOID", t.Status));
        await api.OkAsync(api.PostAsync<GlRunDto>("/api/gl/run", new { }));
        fx = await api.OkAsync(api.GetAsync<GlFxView>($"/api/gl/fx?asOf={D(Today)}"));
        bal = fx.Balances.Single(b => b.AccountCode == "1122");
        Assert.Equal((100.5m, 2_540_000m), (bal.FxBalance, bal.VndBalance));
    }

    private static async Task<GlEntryDetail> EntryAsync(ApiClient api, long sourceId)
    {
        var list = await api.OkAsync(api.GetAsync<PagedResult<GlEntryListItem>>("/api/gl/entries?sourceType=CASH_VOUCHER&pageSize=200"));
        var item = Assert.Single(list.Items, e => e.SourceId == sourceId && e.Kind == "AUTO");
        return await api.OkAsync(api.GetAsync<GlEntryDetail>($"/api/gl/entries/{item.Id}"));
    }
}

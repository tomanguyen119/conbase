using System.Net;
using Conbase.Application.Accounting;
using Conbase.Application.Admin;
using Conbase.Application.Finance;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Foreign-currency accounting (V057) in a fresh VND company with a USD bank account: a USD document waits for a rate (FX_RATE_MISSING), then posts
/// converted with its original amount kept; the opening balance of the USD account is suggested at the rate of that day; the bank reconciles in USD;
/// the closing revalues at the closing-date rate (blocked without one), B03 shows the effect as line 61, and cancelling the closing restores the balance.
/// </summary>
[Collection("api")]
public class GlFxIntegrationTests(ConbaseFactory f)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");

    private static Task<GlFxView> FxAsync(ApiClient api) => api.OkAsync(api.GetAsync<GlFxView>($"/api/gl/fx?asOf={D(Today)}"));

    [Fact]
    public async Task Usd_documents_post_converted_and_the_closing_revalues_the_balance()
    {
        var admin = await f.LoginAsync();
        var c = await admin.OkAsync(admin.PostAsync<CompanyDto>("/api/admin/companies", new { companyCode = TestData.Unique("FX"), companyName = "Công ty ngoại tệ", baseCurrencyCode = "VND" }));
        var api = admin;
        api.UseCompany(c.Id);
        await api.OkAsync(api.PostAsync<int>("/api/gl/accounts/seed", new { }));
        var roles = (await api.OkAsync(api.GetAsync<IReadOnlyList<GlRoleDto>>("/api/gl/roles"))).ToDictionary(r => r.RoleCode);
        Assert.Equal(("515", "6352"), (roles["FX_GAIN"].AccountCode, roles["FX_LOSS"].AccountCode));
        Assert.Equal("CLOSING", roles["FX_LOSS"].Group);

        var usd = await api.OkAsync(api.PostAsync<BankAccountDto>("/api/bank-accounts", new
        {
            accountCode = TestData.Unique("USD"), bankName = "Vietcombank", bankBranch = "CN Sài Gòn", accountNo = TestData.Unique("0072"),
            accountName = "Công ty – USD", currencyCode = "USD", openingBalance = 1_000m, openingDate = "2026-01-01", minimumBalance = 0m,
        }));
        await api.OkAsync(api.PostAsync<GlRunDto>("/api/gl/enable", new { startDate = "2026-01-02", confirm = true }));

        // ---- a USD receipt without a rate: an issue, nothing posted
        var interest = await api.OkAsync(api.PostAsync<CashVoucherDetail>("/api/cash-vouchers", new
        {
            direction = "IN", category = "INTEREST", bankAccountId = usd.Id, targetAccountId = (long?)null, voucherDate = D(Today), amount = 100m,
            partnerId = (long?)null, personName = (string?)null, reference = (string?)null, description = "Lãi tiền gửi USD", originalDocs = (string?)null,
        }));
        Assert.Equal(0, (await api.OkAsync(api.PostAsync<GlRunDto>("/api/gl/run", new { }))).EntryCount);
        var issues = await api.OkAsync(api.GetAsync<PagedResult<GlIssueDto>>("/api/gl/issues?pageSize=50"));
        Assert.Equal("FX_RATE_MISSING", Assert.Single(issues.Items, i => i.SourceId == interest.Id).Code);

        // ---- rates: validation, then the day's rate
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PutAsync<GlRateDto>("/api/gl/fx/rates", new { currencyCode = "VND", rateDate = D(Today), rate = 1m })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PutAsync<GlRateDto>("/api/gl/fx/rates", new { currencyCode = "USD", rateDate = D(Today.AddDays(1)), rate = 25_000m })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PutAsync<GlRateDto>("/api/gl/fx/rates", new { currencyCode = "USD", rateDate = D(Today), rate = 0m })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PutAsync<GlRateDto>("/api/gl/fx/rates", new { currencyCode = "XYZ", rateDate = D(Today), rate = 1m })).Status);
        await api.OkAsync(api.PutAsync<GlRateDto>("/api/gl/fx/rates", new { currencyCode = "USD", rateDate = D(Today), rate = 24_900m }));
        var today = await api.OkAsync(api.PutAsync<GlRateDto>("/api/gl/fx/rates", new { currencyCode = "usd", rateDate = D(Today), rate = 25_000m, note = "Tỷ giá mua CK" }));
        Assert.Equal(("USD", 25_000m), (today.CurrencyCode, today.Rate)); // same day: replaced, not duplicated
        await api.OkAsync(api.PutAsync<GlRateDto>("/api/gl/fx/rates", new { currencyCode = "USD", rateDate = "2026-01-01", rate = 24_000m }));
        Assert.Equal(2, (await FxAsync(api)).Rates.Count);

        // ---- now it posts: 100 USD × 25 000, the bank line keeps 100 USD
        Assert.Equal(1, (await api.OkAsync(api.PostAsync<GlRunDto>("/api/gl/run", new { }))).EntryCount);
        var list = await api.OkAsync(api.GetAsync<PagedResult<GlEntryListItem>>("/api/gl/entries?sourceType=CASH_VOUCHER&pageSize=50"));
        var entry = await api.OkAsync(api.GetAsync<GlEntryDetail>($"/api/gl/entries/{Assert.Single(list.Items).Id}"));
        var bankLine = entry.Lines.Single(l => l.AccountCode == "1122");
        Assert.Equal((2_500_000m, "USD", 100m, usd.Id), (bankLine.Debit, bankLine.CurrencyCode, bankLine.FxAmount!.Value, bankLine.BankAccountId!.Value));
        var income = entry.Lines.Single(l => l.AccountCode == "515");
        Assert.Equal((2_500_000m, (string?)null), (income.Credit, income.CurrencyCode));

        // ---- opening balance of the USD account at the 01/01 rate, keeping 1 000 USD; manual FX lines are validated
        var sug = await api.OkAsync(api.GetAsync<GlOpeningSuggestion>("/api/gl/opening-suggestion"));
        var usdLine = sug.Lines.Single(l => l.BankAccountId == usd.Id);
        Assert.Equal((24_000_000m, "USD", 1_000m), (usdLine.Debit, usdLine.CurrencyCode, usdLine.FxAmount!.Value));
        var badFx = new[]
        {
            new { accountId = roles["BANK_FX"].AccountId!.Value, debit = 1_000m, credit = 0m, fxAmount = (decimal?)1m, currencyCode = (string?)null },
            new { accountId = roles["OPENING_OFFSET"].AccountId!.Value, debit = 0m, credit = 1_000m, fxAmount = (decimal?)null, currencyCode = (string?)null },
        };
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PostAsync<GlEntryDetail>("/api/gl/entries", new { kind = "OPENING", description = "x", lines = badFx })).Status);
        await api.OkAsync(api.PostAsync<GlEntryDetail>("/api/gl/entries", new { kind = "OPENING", description = "Số dư đầu kỳ", lines = sug.Lines }));

        // ---- the USD account reconciles in USD: 1 000 opening + 100 received
        var recon = await api.OkAsync(api.GetAsync<IReadOnlyList<GlReconItem>>("/api/gl/reconciliation"));
        var r = recon.Single(x => x.Code == "BANK:" + usd.Id);
        Assert.Equal((1_100m, 1_100m, 0m, 0m), (r.Subledger, r.Ledger, r.Difference, r.Unexplained));

        // ---- the ledger's USD balance and what the revaluation would do: 1 100 USD carried at 26 500 000, worth 27 500 000 today
        var fx = await FxAsync(api);
        var bal = Assert.Single(fx.Balances);
        Assert.Equal((1_100m, 26_500_000m, 27_500_000m, 1_000_000m), (bal.FxBalance, bal.VndBalance, bal.Revalued!.Value, bal.Difference!.Value));
        Assert.Equal(("VND", 31), (fx.BaseCurrency, fx.MaxRateAgeDays));

        // ---- the closing needs today's rate; without the revaluation it does not
        await api.OkAsync(api.DeleteAsync<bool>($"/api/gl/fx/rates/{today.Id}"));
        var blocked = await api.OkAsync(api.PostAsync<GlClosingPreview>("/api/gl/closings/preview", new { to = D(Today), citAmount = 0 }));
        Assert.Contains(blocked.Blockers, b => b.Contains("USD"));
        var noFx = await api.OkAsync(api.PostAsync<GlClosingPreview>("/api/gl/closings/preview", new { to = D(Today), citAmount = 0, revalue = false }));
        Assert.DoesNotContain(noFx.Entries, e => e.Step == "FX");
        Assert.DoesNotContain(noFx.Blockers, b => b.Contains("USD"));
        await api.OkAsync(api.PutAsync<GlRateDto>("/api/gl/fx/rates", new { currencyCode = "USD", rateDate = D(Today), rate = 25_000m }));

        var preview = await api.OkAsync(api.PostAsync<GlClosingPreview>("/api/gl/closings/preview", new { to = D(Today), citAmount = 0 }));
        Assert.Empty(preview.Blockers);
        Assert.Equal("FX", preview.Entries[0].Step);
        Assert.Equal(1_000_000m, preview.FxDifference);
        var closing = await api.OkAsync(api.PostAsync<GlClosingDto>("/api/gl/closings", new { to = D(Today), citAmount = 0, confirm = true }));
        Assert.Equal(1_000_000m, closing.FxDiffAmount);
        Assert.Equal(0m, Assert.Single((await FxAsync(api)).Balances).Difference!.Value);

        // ---- B03: interest received is line 27, the revaluation line 61, and 70 is the ledger cash
        var b03 = (await api.OkAsync(api.GetAsync<GlStatement>($"/api/gl/statements/b03?from=2026-01-01&to={D(Today)}"))).Lines.ToDictionary(l => l.Code);
        Assert.Equal((24_000_000m, 2_500_000m, 1_000_000m, 27_500_000m), (b03["60"].Current, b03["27"].Current, b03["61"].Current, b03["70"].Current));

        // ---- B02: the exchange gain is financial income (line 21)
        var b02 = (await api.OkAsync(api.GetAsync<GlStatement>($"/api/gl/statements/b02?from=2026-01-01&to={D(Today)}"))).Lines.ToDictionary(l => l.Code);
        Assert.Equal(3_500_000m, b02["21"].Current);

        // ---- cancelling the closing restores the carrying amount
        await api.OkAsync(api.PostAsync<GlClosingDto>($"/api/gl/closings/{closing.Id}/cancel", new { reason = "Sai tỷ giá" }));
        Assert.Equal(1_000_000m, Assert.Single((await FxAsync(api)).Balances).Difference!.Value);

        // ---- a viewer reads rates and balances but cannot change them
        var home = await f.LoginAsync(); // the viewer works in the default company
        var viewer = await f.LoginAsync((await TestData.CreateUserAsync(f, home, "fxv", [("VIEWER", "COMPANY", null)])).UserName, TestData.Password);
        Assert.False((await viewer.OkAsync(viewer.GetAsync<GlFxView>("/api/gl/fx"))).CanManage);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PutAsync<GlRateDto>("/api/gl/fx/rates", new { currencyCode = "USD", rateDate = D(Today), rate = 1m })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.DeleteAsync<bool>($"/api/gl/fx/rates/{today.Id}")).Status);
    }
}

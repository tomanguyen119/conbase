using Conbase.Application.Accounting;
using Conbase.Application.Admin;
using Conbase.Application.Finance;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// E16: a transfer between two foreign-currency accounts (USD → EUR) posts automatically at the rate of the currency sent, each account keeping its
/// own original amount; a receipt into a USD account for a VND receivable is reported instead of being posted with mixed currencies.
/// </summary>
[Collection("api")]
public class GlFxCrossTests(ConbaseFactory f)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");

    [Fact]
    public async Task Usd_to_eur_transfer_posts_at_the_usd_rate_and_a_mixed_currency_receipt_is_reported()
    {
        var api = await f.LoginAsync();
        var c = await api.OkAsync(api.PostAsync<CompanyDto>("/api/admin/companies", new { companyCode = TestData.Unique("FXC"), companyName = "Công ty hai ngoại tệ", baseCurrencyCode = "VND" }));
        api.UseCompany(c.Id);
        BankAccountDto Account(string cur, decimal opening) => api.OkAsync(api.PostAsync<BankAccountDto>("/api/bank-accounts", new
        {
            accountCode = TestData.Unique(cur), bankName = "Vietcombank", bankBranch = "CN Sài Gòn", accountNo = TestData.Unique("02"),
            accountName = "Công ty – " + cur, currencyCode = cur, openingBalance = opening, openingDate = "2026-01-01", minimumBalance = 0m,
        })).GetAwaiter().GetResult();
        var usd = Account("USD", 1_000m);
        var eur = Account("EUR", 0m);

        var transfer = await api.OkAsync(api.PostAsync<CashVoucherDetail>("/api/cash-vouchers", new
        {
            direction = "OUT", category = "TRANSFER", bankAccountId = usd.Id, targetAccountId = eur.Id, voucherDate = D(Today), amount = 400m,
            targetAmount = 370m, partnerId = (long?)null, personName = (string?)null, reference = (string?)null, description = "Đổi USD sang EUR",
            originalDocs = (string?)null,
        }));

        // ---- a VND receivable received into the USD account
        var customer = await TestData.CreateInvestorAsync(api);
        var project = await TestData.CreateProjectAsync(api, customer.Id);
        var inv = await api.OkAsync(api.PostAsync<ArInvoiceDetail>("/api/ar-invoices", new
        {
            projectId = project.Id, partnerId = customer.Id, contractId = (long?)null, paymentClaimId = (long?)null, invoiceSeries = "1C26TFX",
            invoiceNo = TestData.Unique("FX"), invoiceDate = D(Today), subtotalAmount = 2_000_000m, vatAmount = 0m, description = "Bán vật tư thừa",
        }));
        inv = await api.OkAsync(api.PostAsync<ArInvoiceDetail>($"/api/ar-invoices/{inv.Id}/post", null));
        await api.OkAsync(api.PostAsync<int>("/api/gl/accounts/seed", new { }));
        // E17: a new company's chart splits 154 by cost item and the work-in-progress roles use the sub-accounts
        var roles = (await api.OkAsync(api.GetAsync<IReadOnlyList<GlRoleDto>>("/api/gl/roles"))).ToDictionary(r => r.RoleCode);
        Assert.Equal(("1541", "1544", "1548"), (roles["WIP_MATERIAL"].AccountCode, roles["WIP_SUBCONTRACT"].AccountCode, roles["WIP_OTHER"].AccountCode));
        await api.OkAsync(api.PostAsync<GlRunDto>("/api/gl/enable", new { startDate = "2026-01-02", confirm = true }));

        // ---- without a USD rate the transfer waits for it (no "not supported" any more)
        var issues = (await api.OkAsync(api.GetAsync<PagedResult<GlIssueDto>>("/api/gl/issues?pageSize=100"))).Items;
        Assert.Equal("FX_RATE_MISSING", Assert.Single(issues, i => i.SourceType == "CASH_VOUCHER" && i.SourceId == transfer.Id).Code);
        // ---- with the rate: Dr 1122 (EUR 370) / Cr 1122 (USD 400), both 400 × 25 500
        await api.OkAsync(api.PutAsync<GlRateDto>("/api/gl/fx/rates", new { currencyCode = "USD", rateDate = D(Today), rate = 25_500m }));
        var rv = await api.OkAsync(api.PostAsync<ReceiptVoucherDetail>("/api/receipt-vouchers", new
        {
            partnerId = customer.Id, bankAccountId = usd.Id, receiptDate = D(Today), bankReference = TestData.Unique("FT"),
            allocations = new[] { new { receivableId = inv.ReceivableId!.Value, amount = 80m } },
        }));

        await api.OkAsync(api.PostAsync<GlRunDto>("/api/gl/run", new { }));
        issues = (await api.OkAsync(api.GetAsync<PagedResult<GlIssueDto>>("/api/gl/issues?pageSize=100"))).Items;
        Assert.DoesNotContain(issues, i => i.SourceType == "CASH_VOUCHER");
        var issue = Assert.Single(issues, i => i.SourceType == "RECEIPT_VOUCHER" && i.SourceId == rv.Id);
        Assert.Equal("FX_NOT_SUPPORTED", issue.Code);
        Assert.Contains("loại tiền của công nợ", issue.Message);

        var list = await api.OkAsync(api.GetAsync<PagedResult<GlEntryListItem>>("/api/gl/entries?sourceType=CASH_VOUCHER&pageSize=50"));
        var entry = await api.OkAsync(api.GetAsync<GlEntryDetail>($"/api/gl/entries/{Assert.Single(list.Items, e => e.SourceId == transfer.Id).Id}"));
        var eurIn = entry.Lines.Single(l => l.CurrencyCode == "EUR");
        var usdOut = entry.Lines.Single(l => l.CurrencyCode == "USD");
        Assert.Equal(("1122", 10_200_000m, 370m, eur.Id), (eurIn.AccountCode, eurIn.Debit, eurIn.FxAmount!.Value, eurIn.BankAccountId!.Value));
        Assert.Equal(("1122", 10_200_000m, 400m, usd.Id), (usdOut.AccountCode, usdOut.Credit, Math.Abs(usdOut.FxAmount!.Value), usdOut.BankAccountId!.Value));

        // ---- the ledger's foreign balances: EUR 370 carried at 10 200 000
        var fx = await api.OkAsync(api.GetAsync<GlFxView>($"/api/gl/fx?asOf={D(Today)}"));
        var eurBal = fx.Balances.Single(b => b.CurrencyCode == "EUR");
        Assert.Equal((370m, 10_200_000m), (eurBal.FxBalance, eurBal.VndBalance));
    }
}

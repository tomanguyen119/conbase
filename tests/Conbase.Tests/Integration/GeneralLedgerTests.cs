using System.Net;
using Conbase.Application.Accounting;
using Conbase.Application.Admin;
using Conbase.Application.Finance;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// General ledger (V053): chart + role mapping, preview → enable posts the whole history once, later runs post only what is new, a cancelled document
/// gets a reversal, manual / opening entries must balance and are cancelled by reversal, trial balance balances, and the control accounts reconcile.
/// Each test works in its own company so enabling the ledger never touches other tests' data.
/// </summary>
[Collection("api")]
public class GeneralLedgerTests(ConbaseFactory f)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");
    private const string Start = "2026-01-02";

    private static async Task<ApiClient> FreshCompanyAsync(ConbaseFactory f)
    {
        var admin = await f.LoginAsync();
        var c = await admin.OkAsync(admin.PostAsync<CompanyDto>("/api/admin/companies", new { companyCode = TestData.Unique("GL"), companyName = "Công ty sổ cái", baseCurrencyCode = "VND" }));
        admin.UseCompany(c.Id);
        return admin;
    }

    private static Task<CashVoucherDetail> VoucherAsync(ApiClient api, string direction, string category, long bankId, decimal amount, long? targetId = null) =>
        api.OkAsync(api.PostAsync<CashVoucherDetail>("/api/cash-vouchers", new
        {
            direction, category, bankAccountId = bankId, targetAccountId = targetId, voucherDate = D(Today), amount, partnerId = (long?)null,
            personName = (string?)null, reference = (string?)null, description = "Nội dung " + category, originalDocs = (string?)null,
        }));

    private static async Task<GlEntryDetail> EntryOfAsync(ApiClient api, string sourceType, long sourceId, string kind = "AUTO")
    {
        var list = await api.OkAsync(api.GetAsync<PagedResult<GlEntryListItem>>($"/api/gl/entries?sourceType={sourceType}&pageSize=200"));
        var item = Assert.Single(list.Items, e => e.SourceId == sourceId && e.Kind == kind);
        return await api.OkAsync(api.GetAsync<GlEntryDetail>($"/api/gl/entries/{item.Id}"));
    }

    private static string Sides(GlEntryDetail e) =>
        string.Join(" ", e.Lines.OrderBy(l => l.Credit > 0).ThenBy(l => l.AccountCode).Select(l => (l.Debit > 0 ? "N" : "C") + l.AccountCode + ":" + (l.Debit + l.Credit)));

    [Fact]
    public async Task Enabling_posts_history_once_new_and_cancelled_documents_follow_and_the_books_balance()
    {
        var api = await FreshCompanyAsync(f);

        // ---- nothing set up: no posting possible, nothing written
        var s0 = await api.OkAsync(api.GetAsync<GlSettingDto>("/api/gl/setting"));
        Assert.Equal((false, 0, 0), (s0.Enabled, s0.AccountCount, s0.EntryCount));
        Assert.True(s0.CanSetup && s0.CanManage);
        Assert.Equal("ROLES_INCOMPLETE", (await api.PostAsync<GlPreview>("/api/gl/preview", new { startDate = Start })).Error!.Code);

        // ---- default TT99 chart, idempotent; every role mapped to a postable account
        Assert.Equal(GlChart.Default.Count, await api.OkAsync(api.PostAsync<int>("/api/gl/accounts/seed", new { })));
        Assert.Equal(0, await api.OkAsync(api.PostAsync<int>("/api/gl/accounts/seed", new { })));
        var accounts = await api.OkAsync(api.GetAsync<IReadOnlyList<GlAccountDto>>("/api/gl/accounts"));
        Assert.False(accounts.Single(a => a.Code == "112").IsPostable);
        Assert.True(accounts.Single(a => a.Code == "1121").IsPostable);
        Assert.Equal("112", accounts.Single(a => a.Code == "1121").ParentCode);
        var roles = await api.OkAsync(api.GetAsync<IReadOnlyList<GlRoleDto>>("/api/gl/roles"));
        Assert.All(roles, r => Assert.True(r.Valid, r.RoleCode));
        Assert.Equal("515", roles.Single(r => r.RoleCode == "FIN_INCOME").AccountCode);

        // ---- documents before enabling: bank 100 m opened 01/01, interest, fee, a transfer to a cash fund, one voucher cancelled
        var bank = await Fin.BankAsync(api, 100_000_000m);
        var cash = await api.OkAsync(api.PostAsync<BankAccountDto>("/api/bank-accounts", new
        {
            accountType = "CASH", accountCode = TestData.Unique("QTM"), accountName = "Quỹ tiền mặt", currencyCode = "VND", openingBalance = 0m,
            openingDate = "2026-01-01", minimumBalance = 0m,
        }));
        var interest = await VoucherAsync(api, "IN", "INTEREST", bank.Id, 150_000m);
        var fee = await VoucherAsync(api, "OUT", "BANK_FEE", bank.Id, 11_000m);
        var transfer = await VoucherAsync(api, "OUT", "TRANSFER", bank.Id, 2_000_000m, cash.Id);
        var wrong = await VoucherAsync(api, "OUT", "OTHER_OUT", bank.Id, 70_000m);
        await api.OkAsync(api.PostAsync<CashVoucherDetail>($"/api/cash-vouchers/{wrong.Id}/cancel", new { reason = "Chi nhầm" }));
        var manualTxn = await api.OkAsync(api.PostAsync<BankTxnDto>($"/api/bank-accounts/{bank.Id}/transactions", new
            { txnDate = D(Today), direction = "IN", amount = 500_000m, description = "Tiền vào chưa rõ", counterpartyName = (string?)null, reference = (string?)null }));

        // ---- the preview writes nothing and shows what enabling will post, with the bank's opening balance still to enter
        var preview = await api.OkAsync(api.PostAsync<GlPreview>("/api/gl/preview", new { startDate = Start }));
        Assert.Equal((5, 1, 0), (preview.EntryCount, preview.ReversalCount, preview.IssueCount));
        Assert.Equal(preview.Accounts.Sum(a => a.Debit), preview.Accounts.Sum(a => a.Credit));
        Assert.Equal(2, preview.Sources.Count);
        var bankRecon = preview.Reconciliation.Single(r => r.Code == "BANK:" + bank.Id);
        Assert.Equal((100_000_000m + 150_000m - 11_000m - 2_000_000m + 500_000m, -100_000_000m), (bankRecon.Subledger, bankRecon.Difference));
        Assert.Equal(0m, bankRecon.Unexplained);
        Assert.Contains(bankRecon.Explained, e => e.Amount == -100_000_000m);
        Assert.Equal(0m, preview.Reconciliation.Single(r => r.Code == "BANK:" + cash.Id).Difference);
        Assert.Equal(0, (await api.OkAsync(api.GetAsync<GlSettingDto>("/api/gl/setting"))).EntryCount);

        // ---- enabling needs the explicit confirmation; then the history is posted once
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PostAsync<GlRunDto>("/api/gl/enable", new { startDate = Start, confirm = false })).Status);
        var run = await api.OkAsync(api.PostAsync<GlRunDto>("/api/gl/enable", new { startDate = Start, confirm = true }));
        Assert.Equal(("HISTORY", "DONE", 6, 0), (run.Mode, run.Status, run.EntryCount, run.IssueCount));
        Assert.Equal("GL_ALREADY_ENABLED", (await api.PostAsync<GlRunDto>("/api/gl/enable", new { startDate = Start, confirm = true })).Error!.Code);
        Assert.Equal("N1121:150000.0000 C515:150000.0000", Sides(await EntryOfAsync(api, "CASH_VOUCHER", interest.Id)));
        Assert.Equal("N6427:11000.0000 C1121:11000.0000", Sides(await EntryOfAsync(api, "CASH_VOUCHER", fee.Id)));
        var tr = await EntryOfAsync(api, "CASH_VOUCHER", transfer.Id);
        Assert.Equal("N1111:2000000.0000 C1121:2000000.0000", Sides(tr));
        Assert.Equal((cash.Id, bank.Id), (tr.Lines.Single(l => l.Debit > 0).BankAccountId, tr.Lines.Single(l => l.Credit > 0).BankAccountId));
        Assert.Equal("N1121:500000.0000 C3388:500000.0000", Sides(await EntryOfAsync(api, "BANK_TXN", manualTxn.Id)));
        var wrongPost = await EntryOfAsync(api, "CASH_VOUCHER", wrong.Id);
        var wrongRev = await EntryOfAsync(api, "CASH_VOUCHER", wrong.Id, "REVERSAL");
        Assert.Equal((wrongPost.Id, wrongRev.Id), (wrongRev.ReversesId!.Value, wrongPost.ReversedById!.Value));
        Assert.Equal("N1121:70000.0000 C811:70000.0000", Sides(wrongRev));
        Assert.False(wrongPost.CanReverse);
        Assert.Equal("ENTRY_AUTO", (await api.PostAsync<GlEntryDetail>($"/api/gl/entries/{wrongPost.Id}/reverse", new { reason = "x" })).Error!.Code);

        // ---- running again posts nothing; a new voucher and its later cancellation follow
        Assert.Equal(0, (await api.OkAsync(api.PostAsync<GlRunDto>("/api/gl/run", new { }))).EntryCount);
        var late = await VoucherAsync(api, "OUT", "SALARY", bank.Id, 3_000_000m);
        Assert.Equal(1, (await api.OkAsync(api.PostAsync<GlRunDto>("/api/gl/run", new { }))).EntryCount);
        Assert.Equal("N334:3000000.0000 C1121:3000000.0000", Sides(await EntryOfAsync(api, "CASH_VOUCHER", late.Id)));
        await api.OkAsync(api.PostAsync<CashVoucherDetail>($"/api/cash-vouchers/{late.Id}/cancel", new { reason = "Chi trùng" }));
        Assert.Equal(1, (await api.OkAsync(api.PostAsync<GlRunDto>("/api/gl/run", new { }))).EntryCount);
        Assert.Equal(0, (await api.OkAsync(api.PostAsync<GlRunDto>("/api/gl/run", new { }))).EntryCount);
        await EntryOfAsync(api, "CASH_VOUCHER", late.Id, "REVERSAL");

        // ---- opening balance from the suggestion closes the bank difference
        var sug = await api.OkAsync(api.GetAsync<GlOpeningSuggestion>("/api/gl/opening-suggestion"));
        Assert.Equal(new DateOnly(2026, 1, 1), sug.AsOf);
        Assert.Equal(100_000_000m, sug.Lines.Single(l => l.BankAccountId == bank.Id).Debit);
        var roleId = roles.ToDictionary(r => r.RoleCode, r => r.AccountId!.Value);
        Assert.Equal(roleId["OPENING_OFFSET"], sug.Lines.Single(l => l.Credit > 0).AccountId);
        var opening = await api.OkAsync(api.PostAsync<GlEntryDetail>("/api/gl/entries", new { kind = "OPENING", description = "Số dư đầu kỳ", lines = sug.Lines }));
        Assert.Equal(("OPENING", new DateOnly(2026, 1, 1)), (opening.Kind, opening.EntryDate));
        var recon = await api.OkAsync(api.GetAsync<IReadOnlyList<GlReconItem>>("/api/gl/reconciliation"));
        Assert.Equal((0m, 0m), (recon.Single(r => r.Code == "BANK:" + bank.Id).Difference, recon.Single(r => r.Code == "BANK:" + bank.Id).Unexplained));
        Assert.All(recon.Where(r => r.Code is "AR" or "AP"), r => Assert.Equal(0m, r.Unexplained));

        // ---- manual entries must balance, use detail accounts and are cancelled by a reversal only
        var a112 = accounts.Single(a => a.Code == "112").Id;
        var bad = new[] { new { accountId = roleId["ADMIN_EXPENSE"], debit = 100_000m, credit = 0m }, new { accountId = roleId["BANK"], debit = 0m, credit = 90_000m } };
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PostAsync<GlEntryDetail>("/api/gl/entries", new { entryDate = D(Today), description = "Lệch", lines = bad })).Status);
        var parent = new[] { new { accountId = roleId["ADMIN_EXPENSE"], debit = 100_000m, credit = 0m }, new { accountId = a112, debit = 0m, credit = 100_000m } };
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PostAsync<GlEntryDetail>("/api/gl/entries", new { entryDate = D(Today), description = "TK tổng hợp", lines = parent })).Status);
        var both = new[] { new { accountId = roleId["ADMIN_EXPENSE"], debit = 100_000m, credit = 100_000m }, new { accountId = roleId["BANK"], debit = 0m, credit = 0m } };
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PostAsync<GlEntryDetail>("/api/gl/entries", new { entryDate = D(Today), description = "Hai bên", lines = both })).Status);
        var manual = await api.OkAsync(api.PostAsync<GlEntryDetail>("/api/gl/entries", new
        {
            entryDate = D(Today), description = "Phân loại tiền vào chưa rõ: lãi tiền gửi", lines = new object[]
            {
                new { accountId = roleId["BANK_SUSPENSE_IN"], debit = 500_000m, credit = 0m },
                new { accountId = roleId["FIN_INCOME"], debit = 0m, credit = 500_000m },
            },
        }));
        Assert.True(manual.CanReverse);
        Assert.StartsWith($"BT-{Today.Year}-", manual.EntryNo);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PostAsync<GlEntryDetail>($"/api/gl/entries/{manual.Id}/reverse", new { reason = " " })).Status);
        var rev = await api.OkAsync(api.PostAsync<GlEntryDetail>($"/api/gl/entries/{manual.Id}/reverse", new { reason = "Nhầm tài khoản" }));
        Assert.Equal(("REVERSAL", manual.Id), (rev.Kind, rev.ReversesId!.Value));
        Assert.Equal("ENTRY_REVERSED", (await api.PostAsync<GlEntryDetail>($"/api/gl/entries/{manual.Id}/reverse", new { reason = "x" })).Error!.Code);

        // ---- trial balance: balanced; the bank's closing debit is its balance; summary rows add up their sub-accounts
        var tb = await api.OkAsync(api.GetAsync<GlTrialBalance>($"/api/gl/reports/trial-balance?from={Start}&to={D(Today)}"));
        Assert.True(tb.Balanced);
        var bankBalance = 100_000_000m + 150_000m - 11_000m - 2_000_000m + 500_000m;
        Assert.Equal(bankBalance, tb.Rows.Single(r => r.Code == "1121").ClosingDebit);
        Assert.Equal(bankBalance + 2_000_000m, tb.Rows.Single(r => r.Code == "112").ClosingDebit + tb.Rows.Single(r => r.Code == "111").ClosingDebit);
        Assert.Equal(100_000_000m, tb.Rows.Single(r => r.Code == "1121").OpeningDebit);
        var r515 = tb.Rows.Single(r => r.Code == "515");
        Assert.Equal((650_000m, 500_000m, 150_000m), (r515.PeriodCredit, r515.PeriodDebit, r515.ClosingCredit));

        // ---- account ledger of a summary account includes its sub-accounts, with a running balance
        var ledger = await api.OkAsync(api.GetAsync<GlAccountLedger>($"/api/gl/reports/account-ledger?accountId={a112}&from={Start}&to={D(Today)}"));
        Assert.Equal((100_000_000m, bankBalance), (ledger.OpeningBalance, ledger.ClosingBalance));
        Assert.Equal(bankBalance, ledger.Rows[^1].Balance);
        Assert.Contains(ledger.Rows, r => r.ContraAccounts == "515");

        // ---- an account in use cannot be switched off; a sub-account under an account with postings is refused
        var acc515 = accounts.Single(a => a.Code == "515");
        Assert.Equal("ACCOUNT_MAPPED", (await api.PutAsync<GlAccountDto>($"/api/gl/accounts/{acc515.Id}", new
            { name = acc515.Name, nature = acc515.Nature, isActive = false, rowVersion = acc515.RowVersion })).Error!.Code);
        Assert.Equal("PARENT_IN_USE", (await api.PostAsync<GlAccountDto>("/api/gl/accounts", new { code = "5151", name = "Lãi tiền gửi", nature = "CREDIT" })).Error!.Code);
        Assert.Equal("PARENT_IN_USE", (await api.PostAsync<GlAccountDto>("/api/gl/accounts", new { code = "11211", name = "Tiền gửi VCB", nature = "DEBIT" })).Error!.Code);
        var sub = await api.OkAsync(api.PostAsync<GlAccountDto>("/api/gl/accounts", new { code = "6271", name = "Chi phí nhân viên đội", nature = "DEBIT", trackProject = true }));
        Assert.Equal(("627", true), (sub.ParentCode, sub.IsPostable));
        Assert.False((await api.OkAsync(api.GetAsync<IReadOnlyList<GlAccountDto>>("/api/gl/accounts"))).Single(a => a.Code == "627").IsPostable);
        Assert.Equal("ACCOUNT_EXISTS", (await api.PostAsync<GlAccountDto>("/api/gl/accounts", new { code = "6271", name = "Trùng", nature = "DEBIT" })).Error!.Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PostAsync<GlAccountDto>("/api/gl/accounts", new { code = "9991", name = "Không có cha", nature = "DEBIT" })).Status);

        // ---- disabling keeps the entries; the scheduler skips the company
        var s1 = await api.OkAsync(api.PostAsync<GlSettingDto>("/api/gl/disable", new { }));
        Assert.False(s1.Enabled);
        Assert.Equal(new DateOnly(2026, 1, 2), s1.StartDate);
        Assert.Equal("GL_DISABLED", (await api.PostAsync<GlRunDto>("/api/gl/run", new { })).Error!.Code);
    }

    [Fact]
    public async Task Ledger_needs_company_wide_rights_and_setup_rights_for_setup()
    {
        var admin = await f.LoginAsync();
        var viewer = await f.LoginAsync((await TestData.CreateUserAsync(f, admin, "glv", [("VIEWER", "COMPANY", null)])).UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync<GlSettingDto>("/api/gl/setting")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync<int>("/api/gl/accounts/seed", new { })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync<GlEntryDetail>("/api/gl/entries", new { description = "x" })).Status);
        var engineer = await f.LoginAsync((await TestData.CreateUserAsync(f, admin, "gle", [("SITE_ENGINEER", "COMPANY", null)])).UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.GetAsync<GlSettingDto>("/api/gl/setting")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.GetAsync<PagedResult<GlEntryListItem>>("/api/gl/entries")).Status);
    }

    /// <summary>Every document type posts balanced entries with mapped accounts on whatever data the other tests left in the shared company.</summary>
    [Fact]
    public async Task Preview_on_the_shared_company_has_no_unbalanced_or_unmapped_documents()
    {
        var admin = await f.LoginAsync();
        await admin.OkAsync(admin.PostAsync<int>("/api/gl/accounts/seed", new { }));
        var p = await admin.OkAsync(admin.PostAsync<GlPreview>("/api/gl/preview", new { startDate = "2000-01-01" }));
        Assert.DoesNotContain(p.Issues, i => i.Code is GlIssueCode.Unbalanced or GlIssueCode.RoleMissing);
        Assert.Equal(p.Accounts.Sum(a => a.Debit), p.Accounts.Sum(a => a.Credit));
        Assert.Equal(p.TotalDebit, p.Accounts.Sum(a => a.Debit));
    }
}

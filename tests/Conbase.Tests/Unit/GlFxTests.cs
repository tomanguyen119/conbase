using Conbase.Application.Accounting;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>V057 foreign-currency accounting: rate lookup, conversion of documents, period-end revaluation, B03 line 61.</summary>
public class GlFxTests
{
    private const long Usd = 2, Eur = 3;
    private static readonly DateOnly Day = new(2026, 3, 10);

    private static readonly Dictionary<string, GlAccountRef> Roles = new()
    {
        [GlRoles.BankFx] = new(1, "1122", "TGNH ngoại tệ", true, true, false, false),
        [GlRoles.Ar] = new(2, "131", "Phải thu", true, true, true, false),
        [GlRoles.Revenue] = new(3, "5112", "Doanh thu", true, true, false, true),
        [GlRoles.VatOut] = new(4, "33311", "VAT ra", true, true, false, false),
        [GlRoles.Ap] = new(5, "331", "Phải trả", true, true, true, false),
        [GlRoles.Grni] = new(6, "3388", "Hàng chưa có HĐ", true, true, false, false),
    };

    private static GlFxRates Rates(params GlRate[] r) => new(r, new Dictionary<long, string> { [Usd] = "USD", [Eur] = "EUR" });

    private static GlSourceLine L(long id, string role, decimal amount, long? currency = Usd, DateOnly? date = null, string type = "AR_INVOICE") =>
        new(type, id, "POST", date ?? Day, "HD" + id, "Chứng từ " + id, role, amount, 7, null, null, false, currency);

    [Fact]
    public void Rate_is_the_latest_on_or_before_the_date_and_never_older_than_the_limit()
    {
        var fx = Rates(new(Usd, new(2026, 1, 31), 25_000m), new(Usd, new(2026, 3, 1), 25_400m), new(Usd, new(2026, 3, 20), 25_500m));
        Assert.Equal(25_400m, fx.Rate(Usd, Day));
        Assert.Equal(25_500m, fx.Rate(Usd, new(2026, 3, 20)));
        Assert.Equal(25_000m, fx.Rate(Usd, new(2026, 2, 28)));        // 28 days old: still used
        Assert.Null(fx.Rate(Usd, new(2026, 1, 30)));                    // nothing on or before
        Assert.Null(fx.Rate(Usd, new(2026, 4, 21)));                    // 32 days after the last one: too old
        Assert.Null(fx.Rate(Eur, Day));
        Assert.Equal("EUR", fx.Code(Eur));
    }

    [Fact]
    public void Conversion_rounds_each_line_and_puts_the_residual_on_the_largest_non_monetary_line()
    {
        // 100.01 + 10.00 = 110.01 USD at 25 432.5: 2 543 504 + 254 325 = 2 797 829 vs AR 2 797 829.3 → 2 797 829 – balanced after rounding
        var v = GlFxRates.Convert([110.01m, -100.01m, -10.00m], 25_432.5m, [true, false, false]);
        Assert.Equal(0, v.Sum());
        Assert.Equal(GlFxRates.Vnd(110.01m, 25_432.5m), v[0]); // the monetary line keeps its own conversion
        var allMoney = GlFxRates.Convert([0.03m, -0.01m, -0.01m, -0.01m], 33_333.3m, [true, true, true, true]);
        Assert.Equal(0, allMoney.Sum());
    }

    [Fact]
    public void Foreign_document_is_converted_at_its_date_rate_and_monetary_lines_keep_the_original_amount()
    {
        var fx = Rates(new GlRate(Usd, new(2026, 3, 1), 25_000m));
        var (drafts, issues) = GlPostingRules.Build([L(1, GlRoles.Ar, 1_100m), L(1, GlRoles.Revenue, -1_000m), L(1, GlRoles.VatOut, -100m)], Roles, fx);
        Assert.Empty(issues);
        var d = Assert.Single(drafts);
        var ar = d.Lines.Single(l => l.AccountCode == "131");
        Assert.Equal((27_500_000m, Usd, 1_100m), (ar.Debit, ar.CurrencyId!.Value, ar.FxAmount!.Value));
        var rev = d.Lines.Single(l => l.AccountCode == "5112");
        Assert.Equal((25_000_000m, (long?)null, (decimal?)null), (rev.Credit, rev.CurrencyId, rev.FxAmount));
        Assert.Equal(d.Lines.Sum(l => l.Debit), d.Lines.Sum(l => l.Credit));

        // the reversal swaps the original amount too
        var r = GlPostingRules.Reverse(new GlReversible(9, "AR_INVOICE", 1, "POST", Day, "HD1", "x", Day.AddDays(3)), d.Lines);
        var rar = r.Lines.Single(l => l.AccountCode == "131");
        Assert.Equal((27_500_000m, -1_100m), (rar.Credit, rar.FxAmount!.Value));
    }

    [Fact]
    public void Missing_rate_mixed_currencies_and_unconvertible_documents_are_issues()
    {
        var fx = Rates(new GlRate(Usd, new(2026, 1, 1), 25_000m)); // more than 31 days before the document
        var (drafts, issues) = GlPostingRules.Build(
        [
            L(1, GlRoles.Ar, 100m), L(1, GlRoles.Revenue, -100m),
            L(2, GlRoles.Ar, 100m, Eur), L(2, GlRoles.Revenue, -100m, Usd),
            new("STOCK_DOC", 3, "POST", Day, "PK3", "Phiếu kho", GlRoles.Grni, 50m, null, null, null, true),
            new("STOCK_DOC", 3, "POST", Day, "PK3", "Phiếu kho", GlRoles.Ap, -50m, null, null, null, true),
            L(4, GlRoles.Ar, 10m, currency: null), L(4, GlRoles.Revenue, -10m, currency: null),
        ], Roles, fx);
        Assert.Equal(4, Assert.Single(drafts).SourceId); // the VND document still posts
        Assert.Equal([GlIssueCode.RateMissing, GlIssueCode.Foreign, GlIssueCode.Foreign], issues.Select(i => i.Code));
        Assert.Contains("USD", issues[0].Message);
        // no rate table at all (e.g. preview before any rate is entered)
        Assert.Equal(GlIssueCode.RateMissing, Assert.Single(GlPostingRules.Build([L(1, GlRoles.Ar, 1m), L(1, GlRoles.Revenue, -1m)], Roles).Issues).Code);
    }

    [Fact]
    public void Stock_already_valued_in_vnd_keeps_the_given_original_amount_and_is_not_converted_again()
    {
        var roles = new Dictionary<string, GlAccountRef>(Roles) { [GlRoles.Material] = new(8, "152", "Nguyên vật liệu", true, true, false, false) };
        var (drafts, issues) = GlPostingRules.Build(
        [
            new("STOCK_DOC", 5, "POST", Day, "PN5", "Phiếu nhập", GlRoles.Material, 25_000_000m, null, null, null, false),
            new("STOCK_DOC", 5, "POST", Day, "PN5", "Phiếu nhập", GlRoles.Grni, -25_000_000m, 7, null, null, false, Usd, -1_000m),
        ], roles); // no rate table needed: the source already converted it
        Assert.Empty(issues);
        var d = Assert.Single(drafts);
        Assert.Equal((25_000_000m, (long?)null, (decimal?)null), (d.Lines[0].Debit, d.Lines[0].CurrencyId, d.Lines[0].FxAmount));
        Assert.Equal((25_000_000m, (long?)Usd, (decimal?)-1_000m), (d.Lines[1].Credit, d.Lines[1].CurrencyId, d.Lines[1].FxAmount));
        Assert.True(GlFxRates.IsMonetary(GlRoles.Grni)); // the USD invoice keeps its amount on the same account, the closing settles the rest
    }

    private static readonly DateOnly YearEnd = new(2026, 12, 31);
    private static readonly GlAccountRef Gain = new(20, "515", "DT tài chính", true, true, false, false);
    private static readonly GlAccountRef Loss = new(21, "6352", "Lỗ tỷ giá", true, true, false, false);

    private static readonly Dictionary<string, GlAccountRef> ClosingRoles = new()
    {
        [GlRoles.PlResult] = new(15, "911", "XĐKQ", true, true, false, false),
        [GlRoles.RetainedCurrent] = new(16, "4212", "LN năm nay", true, true, false, false),
        [GlRoles.CitExpense] = new(13, "8211", "Thuế TNDN", true, true, false, false),
        [GlRoles.CitPayable] = new(14, "3334", "Thuế TNDN phải nộp", true, true, false, false),
    };

    [Fact]
    public void Revaluation_moves_each_balance_to_original_times_rate_and_books_the_net_difference_before_the_result()
    {
        // USD bank 1 000 carried at 25 000 000; customer owes 2 000 USD carried at 50 400 000; supplier is owed 500 USD carried at 12 450 000 (credit);
        // a settled receivable (0 USD) still carries 30 000 VND. Year-end rate 25 300.
        var fxUnits = new List<GlFxUnit>
        {
            new(1, "1122", null, 77, Usd, 1_000m, 25_000_000m),
            new(2, "131", 8, null, Usd, 2_000m, 50_400_000m),
            new(5, "331", 9, null, Usd, -500m, -12_450_000m),
            new(2, "131", 10, null, Usd, 0m, 30_000m),
        };
        var units = new List<GlUnit>
        {
            new(1, "1122", null, null, 25_000_000m), new(2, "131", 8, null, 50_400_000m), new(5, "331", 9, null, -12_450_000m), new(2, "131", 10, null, 30_000m),
            new(30, "4111", null, null, -62_980_000m),
        };
        var plan = GlClosingRules.Build(YearEnd, "KC", units, ClosingRoles, new HashSet<long>(), [], false, 0, false, null,
            new GlFxRevaluation(fxUnits, new Dictionary<long, decimal> { [Usd] = 25_300m }, Gain, Loss));
        var fx = plan.Drafts.First();
        Assert.Equal(GlClosingRules.StepFx, fx.SourceKey);
        Assert.Equal(fx.Lines.Sum(l => l.Debit), fx.Lines.Sum(l => l.Credit));
        decimal Net(long acc, long? partner = null) => fx.Lines.Where(l => l.AccountId == acc && (partner is null || l.PartnerId == partner)).Sum(l => l.Debit - l.Credit);
        Assert.Equal(300_000m, Net(1));             // 25 300 000 − 25 000 000
        Assert.Equal(200_000m, Net(2, 8));          // 50 600 000 − 50 400 000
        Assert.Equal(-200_000m, Net(5));            // payable grows: −12 650 000 − (−12 450 000)
        Assert.Equal(-30_000m, Net(2, 10));         // realised difference of a settled balance cleared
        Assert.Equal(270_000m, plan.FxDifference);  // net gain
        Assert.Equal(-270_000m, Net(Gain.Id));
        Assert.All(fx.Lines.Where(l => l.AccountId != Gain.Id), l => Assert.Equal((Usd, 0m), (l.CurrencyId!.Value, l.FxAmount!.Value)));
        Assert.Equal(77, fx.Lines.Single(l => l.AccountId == 1).BankAccountId);
        // the gain is then closed to 911 with the rest of the result
        Assert.Contains(plan.Drafts, d => d.SourceKey == GlClosingRules.StepPl && d.Lines.Any(l => l.AccountId == Gain.Id && l.Debit == 270_000m));
        Assert.Equal(270_000m, plan.NetProfit);
    }

    [Fact]
    public void Net_loss_goes_to_the_loss_account_and_nothing_is_posted_without_a_difference()
    {
        var units = new List<GlFxUnit> { new(1, "1122", null, 77, Usd, 1_000m, 25_000_000m) };
        var plan = GlClosingRules.Build(YearEnd, "KC", [new(1, "1122", null, null, 25_000_000m), new(30, "4111", null, null, -25_000_000m)], ClosingRoles,
            new HashSet<long>(), [], false, 0, false, null, new GlFxRevaluation(units, new Dictionary<long, decimal> { [Usd] = 24_900m }, Gain, Loss));
        Assert.Equal(-100_000m, plan.FxDifference);
        Assert.Equal(100_000m, plan.Drafts[0].Lines.Single(l => l.AccountId == Loss.Id).Debit);

        var none = GlClosingRules.Build(YearEnd, "KC", [new(1, "1122", null, null, 25_000_000m), new(30, "4111", null, null, -25_000_000m)], ClosingRoles,
            new HashSet<long>(), [], false, 0, false, null, new GlFxRevaluation(units, new Dictionary<long, decimal> { [Usd] = 25_000m }, Gain, Loss));
        Assert.Empty(none.Drafts);
        Assert.Equal(0m, none.FxDifference);
    }

    [Fact]
    public void Revaluation_of_cash_is_line_61_of_the_cash_flow_statement()
    {
        var lines = new List<GlEntryLine>
        {
            new(1, "1122", 300_000m, 0, Fx: true), new(1, "515", 0, 300_000m, Fx: true),
            new(2, "1121", 1_000_000m, 0), new(2, "131", 0, 1_000_000m),
        };
        var v = GlStatements.B03Values(lines);
        Assert.Equal(300_000m, v["61"]);
        Assert.Equal(1_000_000m, v["01"]);
        Assert.False(v.ContainsKey("27")); // the gain is not a receipt of interest
        var s = GlStatements.B03(new(2026, 1, 1), YearEnd, new(2025, 1, 1), new(2025, 12, 31), lines, [], 5_000_000m, 6_300_000m, 0, 0);
        Assert.Equal(6_300_000m, s.Lines.Single(l => l.Code == "70").Current);
        Assert.All(s.Checks.Take(1), c => Assert.True(c.Ok));
    }
    [Fact]
    public void Document_valued_in_one_currency_converts_every_line_and_keeps_each_accounts_own_amount()
    {
        // 400 USD sent, 370 EUR received: both sides at the USD rate, the EUR line keeps 370 EUR, the USD line −400 USD
        var fx = Rates(new GlRate(Usd, new(2026, 3, 1), 25_500.5m));
        GlSourceLine T(string role, decimal amount, long cur, decimal own) =>
            new("CASH_VOUCHER", 9, "POST", Day, "PC9", "Đổi USD sang EUR", role, amount, null, null, 1, false, cur, own, Usd);
        var (drafts, issues) = GlPostingRules.Build([T(GlRoles.BankFx, 400.01m, Eur, 370m), T(GlRoles.BankFx, -400.01m, Usd, -400.01m)], Roles, fx);
        Assert.Empty(issues);
        var d = Assert.Single(drafts);
        Assert.Equal(d.Lines.Sum(l => l.Debit), d.Lines.Sum(l => l.Credit));
        var eur = d.Lines.Single(l => l.CurrencyId == Eur);
        Assert.Equal((GlFxRates.Vnd(400.01m, 25_500.5m), 370m), (eur.Debit, eur.FxAmount!.Value));
        Assert.Equal(-400.01m, d.Lines.Single(l => l.CurrencyId == Usd).FxAmount!.Value);

        // no USD rate → waits for it
        var (none, missing) = GlPostingRules.Build([T(GlRoles.BankFx, 400m, Eur, 370m), T(GlRoles.BankFx, -400m, Usd, -400m)], Roles, Rates());
        Assert.Empty(none);
        Assert.Equal(GlIssueCode.RateMissing, Assert.Single(missing).Code);
    }
}

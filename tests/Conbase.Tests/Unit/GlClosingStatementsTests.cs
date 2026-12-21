using Conbase.Application.Accounting;
using Xunit;

namespace Conbase.Tests.Unit;

public class GlClosingStatementsTests
{
    private static readonly DateOnly YearEnd = new(2026, 12, 31);

    private static readonly Dictionary<string, GlAccountRef> Roles = new()
    {
        [GlRoles.VatIn] = new(10, "1331", "VAT vào", true, true, false, false),
        [GlRoles.VatOut] = new(11, "33311", "VAT ra", true, true, false, false),
        [GlRoles.Cogs] = new(12, "632", "Giá vốn", true, true, false, true),
        [GlRoles.CitExpense] = new(13, "8211", "Thuế TNDN", true, true, false, false),
        [GlRoles.CitPayable] = new(14, "3334", "Thuế TNDN phải nộp", true, true, false, false),
        [GlRoles.PlResult] = new(15, "911", "XĐKQ", true, true, false, false),
        [GlRoles.RetainedCurrent] = new(16, "4212", "LN năm nay", true, true, false, false),
        [GlRoles.RetainedPrior] = new(17, "4211", "LN lũy kế", true, true, false, false),
    };

    private static GlUnit U(long acc, string code, decimal net, long? partner = null, long? project = null) => new(acc, code, partner, project, net);

    /// <summary>Revenue 1 000 (project 7), 154 WIP 700 on project 7 split over two partners, VAT in 50 / out 100, admin expense 100, cash balancing.</summary>
    private static List<GlUnit> Sample() =>
    [
        U(1, "1121", 1000 + 100 - 700 - 50 - 100),
        U(2, "154", 400, partner: 1, project: 7), U(2, "154", 300, partner: 2, project: 7),
        U(10, "1331", 50), U(11, "33311", -100),
        U(3, "5112", -1000, project: 7),
        U(4, "6428", 100),
    ];

    private static void AllBalanced(GlClosingPlan plan) =>
        Assert.All(plan.Drafts, d => Assert.Equal(d.Lines.Sum(l => l.Debit), d.Lines.Sum(l => l.Credit)));

    private static List<GlUnit> Apply(IEnumerable<GlUnit> units, GlClosingPlan plan) =>
        units.Concat(plan.Drafts.SelectMany(d => d.Lines).Select(l => U(l.AccountId, l.AccountCode, l.Debit - l.Credit, l.PartnerId, l.ProjectId)))
            .GroupBy(u => (u.AccountId, u.Code, u.PartnerId, u.ProjectId)).Select(g => U(g.Key.AccountId, g.Key.Code, g.Sum(u => u.Net), g.Key.PartnerId, g.Key.ProjectId))
            .Where(u => u.Net != 0).ToList();

    [Fact]
    public void Closing_moves_cost_offsets_vat_books_tax_and_leaves_only_balance_sheet_accounts()
    {
        var plan = GlClosingRules.Build(YearEnd, "KC", Sample(), Roles, new HashSet<long> { 2 }, [new GlCogsInput(7, 700)], true, null, false);
        AllBalanced(plan);
        Assert.Equal([GlClosingRules.StepCogs, GlClosingRules.StepVat, GlClosingRules.StepCit, GlClosingRules.StepPl, GlClosingRules.StepResult],
            plan.Drafts.Select(d => d.SourceKey));
        Assert.All(plan.Drafts, d => Assert.Equal((GlSource.Closing, GlKind.Closing), (d.SourceType, d.Kind)));
        Assert.Equal((700m, 50m, 50m), (plan.Cogs, plan.VatOffset, plan.ProfitBeforeTax - 150m));
        Assert.Equal(200m, plan.ProfitBeforeTax); // 1000 − 700 − 100
        Assert.Equal((40m, 40m, 160m), (plan.SuggestedCit, plan.Cit, plan.NetProfit));

        var after = Apply(Sample(), plan);
        Assert.DoesNotContain(after, u => u.Code[0] is '5' or '6' or '7' or '8' or '9');
        Assert.DoesNotContain(after, u => u.Code == "154");
        Assert.Equal(-160m, after.Single(u => u.Code == "4212").Net);
        Assert.Equal(-40m, after.Single(u => u.Code == "3334").Net);
        Assert.Equal(-50m, after.Single(u => u.Code == "33311").Net);
        Assert.DoesNotContain(after, u => u.Code == "1331");
        // COGS keeps the project, the WIP credits keep the partner
        var cogs = plan.Drafts[0].Lines;
        Assert.Equal(7, cogs.Single(l => l.AccountCode == "632").ProjectId);
        Assert.Equal([1L, 2L], cogs.Where(l => l.AccountCode == "154").Select(l => l.PartnerId!.Value).Order());
    }

    [Fact]
    public void Closing_again_only_closes_what_was_posted_after_and_explicit_zero_tax_posts_no_tax()
    {
        var first = GlClosingRules.Build(YearEnd, "KC", Sample(), Roles, new HashSet<long> { 2 }, [new GlCogsInput(7, 700)], true, null, false);
        var after = Apply(Sample(), first);
        Assert.Empty(GlClosingRules.Build(YearEnd, "KC", after, Roles, new HashSet<long> { 2 }, [], true, 0, false).Drafts);

        after.Add(U(4, "6428", 30));
        after.Add(U(1, "1121", -30));
        var second = GlClosingRules.Build(YearEnd, "KC", after, Roles, new HashSet<long> { 2 }, [], true, 0, false);
        AllBalanced(second);
        Assert.Equal([GlClosingRules.StepPl, GlClosingRules.StepResult], second.Drafts.Select(d => d.SourceKey));
        Assert.Equal((-30m, 0m, -30m), (second.ProfitBeforeTax, second.Cit, second.NetProfit));
        Assert.Equal(30m, second.Drafts[1].Lines.Single(l => l.AccountCode == "4212").Debit); // a loss reduces this year's profit
    }

    [Fact]
    public void A_loss_suggests_no_tax_and_year_end_carry_moves_the_profit_on_the_next_day()
    {
        List<GlUnit> loss = [U(1, "1121", -50), U(4, "6428", 100), U(3, "5112", -50)];
        var plan = GlClosingRules.Build(YearEnd, "KC", loss, Roles, new HashSet<long>(), [], false, null, true);
        AllBalanced(plan);
        Assert.Equal((0m, 0m, -50m), (plan.SuggestedCit, plan.Cit, plan.NetProfit));
        var carry = plan.Drafts.Single(d => d.SourceKey == GlClosingRules.StepCarry);
        Assert.Equal(new DateOnly(2027, 1, 1), carry.EntryDate);
        var after = Apply(loss, plan);
        Assert.DoesNotContain(after, u => u.Code == "4212");
        Assert.Equal(50m, after.Single(u => u.Code == "4211").Net);
    }

    [Fact]
    public void Vat_offset_can_be_skipped_and_never_exceeds_the_smaller_side()
    {
        var skip = GlClosingRules.Build(YearEnd, "KC", Sample(), Roles, new HashSet<long> { 2 }, [], false, 0, false);
        Assert.DoesNotContain(skip.Drafts, d => d.SourceKey == GlClosingRules.StepVat);
        List<GlUnit> big = [U(10, "1331", 500), U(11, "33311", -100), U(1, "1121", -400)];
        var plan = GlClosingRules.Build(YearEnd, "KC", big, Roles, new HashSet<long>(), [], true, 0, false);
        Assert.Equal(100m, plan.VatOffset);
    }

    [Fact]
    public void Cost_of_sales_above_the_project_work_in_progress_is_refused()
    {
        var ex = Assert.Throws<ClosingAmountException>(() =>
            GlClosingRules.Build(YearEnd, "KC", Sample(), Roles, new HashSet<long> { 2 }, [new GlCogsInput(7, 701)], true, null, false));
        Assert.Equal((7L, 700m), (ex.ProjectId, ex.Available));
    }

    [Theory]
    [InlineData(100, new[] { 50.0, 50.0, 50.0 }, new[] { 34.0, 33.0, 33.0 })]
    [InlineData(10, new[] { 1.0, 1.0 }, new[] { 1.0, 1.0 })] // never more than a weight
    [InlineData(5, new[] { 3.0, 2.0 }, new[] { 3.0, 2.0 })]
    [InlineData(0, new[] { 3.0 }, new[] { 0.0 })]
    [InlineData(6, new[] { 2.5, 3.5 }, new[] { 2.5, 3.5 })] // balances with fractions of a dong still add up to the amount
    [InlineData(5, new[] { 2.5, 3.5 }, new[] { 2.0, 3.0 })]
    public void Spread_splits_whole_amounts_by_largest_remainder(int amount, double[] weights, double[] expected) =>
        Assert.Equal(expected.Select(e => (decimal)e), GlClosingRules.Spread(amount, weights.Select(w => (decimal)w).ToList()));

    [Fact]
    public void Production_accounts_621_to_627_move_to_154_first_and_feed_cost_of_sales()
    {
        var wip154 = new GlAccountRef(2, "154", "Dở dang", true, true, false, true);
        List<GlUnit> units =
        [
            U(1, "1121", 1000 - 500 - 200 - 100),
            U(20, "6211", 500, partner: 1, project: 7), U(21, "6221", 200, project: 7), U(22, "6271", 100),
            U(3, "5112", -1000, project: 7),
        ];
        var plan = GlClosingRules.Build(YearEnd, "KC", units, Roles, new HashSet<long> { 2 }, [new GlCogsInput(7, 700)], true, 0, false, wip154);
        AllBalanced(plan);
        Assert.Equal(GlClosingRules.StepProduction, plan.Drafts[0].SourceKey);
        Assert.Equal(GlClosingRules.StepCogs, plan.Drafts[1].SourceKey);
        var after = Apply(units, plan);
        Assert.DoesNotContain(after, u => u.Code.StartsWith("62", StringComparison.Ordinal));
        Assert.Equal(100m, after.Single(u => u.Code == "154").Net); // the overhead without a project stays in 154
        Assert.Null(after.Single(u => u.Code == "154").ProjectId);
        Assert.Equal(-300m, after.Single(u => u.Code == "4212").Net); // 1000 − 700: the overhead is still work in progress
    }

    [Fact]
    public void Production_accounts_go_to_the_154_sub_account_of_their_cost_item_when_154_is_split()
    {
        var split = new Dictionary<string, GlAccountRef>(Roles)
        {
            [GlRoles.WipMaterial] = new(41, "1541", "NVL", true, true, false, true),
            [GlRoles.WipLabor] = new(42, "1542", "NC", true, true, false, true),
            [GlRoles.WipMachine] = new(43, "1543", "MTC", true, true, false, true),
            [GlRoles.WipOther] = new(48, "1548", "SXC", true, true, false, true),
        };
        List<GlUnit> units =
        [
            U(1, "1121", -800),
            U(20, "6211", 500, project: 7), U(21, "6221", 200, project: 7), U(23, "6231", 60, project: 7), U(22, "6271", 40, project: 7),
        ];
        var wip = new HashSet<long> { 41, 42, 43, 48 };
        var plan = GlClosingRules.Build(YearEnd, "KC", units, split, wip, [], true, 0, false, split[GlRoles.WipMaterial]);
        AllBalanced(plan);
        var after = Apply(units, plan);
        Assert.Equal((500m, 200m, 60m, 40m), (after.Single(u => u.Code == "1541").Net, after.Single(u => u.Code == "1542").Net,
            after.Single(u => u.Code == "1543").Net, after.Single(u => u.Code == "1548").Net));
        Assert.DoesNotContain(after, u => u.Code.StartsWith("62", StringComparison.Ordinal));

        // a role mapped outside 154 (e.g. to 621 itself) is ignored: that cost item goes to the single target
        var odd = new Dictionary<string, GlAccountRef>(split) { [GlRoles.WipLabor] = new(21, "6221", "NC", true, true, false, true) };
        Assert.Equal("1541", GlClosingRules.ProductionTarget("6221", odd, split[GlRoles.WipMaterial]).Code);
        Assert.Equal("1543", GlClosingRules.ProductionTarget("6231", odd, split[GlRoles.WipMaterial]).Code);
    }

    [Fact]
    public void Default_chart_splits_154_by_cost_item_and_maps_the_work_in_progress_roles_to_it()
    {
        var codes = GlChart.Default.Select(a => a.Code).ToHashSet();
        Assert.Superset(new HashSet<string> { "154", "1541", "1542", "1543", "1544", "1548" }, codes);
        var roles = GlRoles.All.ToDictionary(r => r.Code, r => r.DefaultAccount);
        Assert.Equal(("1541", "1542", "1543", "1544", "1548"), (roles[GlRoles.WipMaterial], roles[GlRoles.WipLabor], roles[GlRoles.WipMachine],
            roles[GlRoles.WipSubcontract], roles[GlRoles.WipOther]));
        Assert.All(GlChart.Default.Where(a => a.Code.StartsWith("154", StringComparison.Ordinal)), a => Assert.True(a.TrackProject));
    }

    [Fact]
    public void Account_631_is_never_moved_automatically()
    {
        Assert.True(GlClosingRules.IsAutoProduction("6271"));
        Assert.False(GlClosingRules.IsAutoProduction("631"));
        var plan = GlClosingRules.Build(YearEnd, "KC", [U(1, "1121", -50), U(30, "631", 50)], Roles, new HashSet<long> { 2 }, [], false, 0, false,
            new GlAccountRef(2, "154", "Dở dang", true, true, false, true));
        Assert.DoesNotContain(plan.Drafts, d => d.SourceKey == GlClosingRules.StepProduction);
    }

    [Fact]
    public void Production_accounts_are_not_results_and_result_classes_are()
    {
        Assert.True(GlClosingRules.IsProduction("6211"));
        Assert.False(GlClosingRules.IsResult("6211"));
        Assert.True(GlClosingRules.IsResult("6428"));
        Assert.True(GlClosingRules.IsResult("8211"));
        Assert.False(GlClosingRules.IsResult("911"));
        Assert.False(GlClosingRules.IsResult("4212"));
    }

    [Fact]
    public void Balance_sheet_balances_before_and_after_closing_and_splits_two_sided_accounts_by_partner()
    {
        var units = Sample();
        units.Add(U(20, "131", 300, partner: 5));
        units.Add(U(20, "131", -80, partner: 6)); // customer 6 paid in advance
        units.Add(U(30, "411", -220));
        var before = GlStatements.B01(YearEnd, new DateOnly(2025, 12, 31), units, []);
        Assert.All(before.Checks, c => Assert.True(c.Ok, c.Detail));
        var line = before.Lines.ToDictionary(l => l.Code);
        Assert.Equal((300m, 80m), (line["131"].Current, line["312"].Current));
        Assert.Equal(line["270"].Current, line["440"].Current);
        Assert.Contains(before.Warnings, w => w.Contains("kết chuyển", StringComparison.OrdinalIgnoreCase));

        var plan = GlClosingRules.Build(YearEnd, "KC", units, Roles, new HashSet<long> { 2 }, [new GlCogsInput(7, 700)], true, null, false);
        var after = GlStatements.B01(YearEnd, new DateOnly(2025, 12, 31), Apply(units, plan), []);
        Assert.All(after.Checks, c => Assert.True(c.Ok, c.Detail));
        var a = after.Lines.ToDictionary(l => l.Code);
        Assert.Equal((160m, 40m), (a["421b"].Current, a["313"].Current - 50m));
        Assert.Equal(a["270"].Current, a["440"].Current);
    }

    [Fact]
    public void Unmapped_balance_sheet_accounts_are_reported()
    {
        var (_, unmapped) = GlStatements.B01Values([U(99, "0001", 5), U(1, "1121", -5)]);
        Assert.Equal(["0001"], unmapped);
    }

    [Fact]
    public void Income_statement_takes_turnover_by_nature_and_computes_the_totals()
    {
        List<GlTurnover> t =
        [
            new(3, "5112", 50, 1050), new(12, "632", 700, 0), new(4, "6428", 100, 0), new(5, "515", 0, 10), new(6, "635", 5, 0),
            new(7, "711", 0, 20), new(8, "811", 15, 0), new(13, "8211", 40, 0),
        ];
        var s = GlStatements.B02(new DateOnly(2026, 1, 1), YearEnd, new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31), t, []);
        var l = s.Lines.ToDictionary(x => x.Code);
        Assert.Equal(1000m, l["01"].Current);
        Assert.Equal(1000m, l["10"].Current);
        Assert.Equal(300m, l["20"].Current);
        Assert.Equal(205m, l["30"].Current); // 300 + 10 − 5 − 100
        Assert.Equal(5m, l["40"].Current);
        Assert.Equal(210m, l["50"].Current);
        Assert.Equal(170m, l["60"].Current);
        Assert.Equal(0m, l["01"].Previous);
    }

    [Fact]
    public void Cash_flow_splits_cash_over_contra_lines_and_ends_at_the_ledger_cash()
    {
        List<GlEntryLine> lines =
        [
            new(1, "1121", 1100, 0), new(1, "131", 0, 1100),                      // customer receipt
            new(2, "331", 600, 0), new(2, "1331", 60, 0), new(2, "1121", 0, 660), // supplier payment with VAT
            new(3, "1111", 100, 0), new(3, "1121", 0, 100),                       // bank → cash: no flow
            new(4, "211", 200, 0), new(4, "1121", 0, 200),                        // fixed asset
            new(5, "1121", 300, 0), new(5, "341", 0, 300),                        // loan
            new(6, "334", 90, 0), new(6, "1111", 0, 90),                          // wages
        ];
        var s = GlStatements.B03(new DateOnly(2026, 1, 1), YearEnd, new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31), lines, [],
            1000, 1000 + 1100 - 660 - 200 + 300 - 90, 0, 0);
        var l = s.Lines.ToDictionary(x => x.Code);
        Assert.Equal((1100m, -660m, -90m), (l["01"].Current, l["02"].Current, l["03"].Current));
        Assert.Equal((-200m, 300m), (l["21"].Current, l["33"].Current));
        Assert.Equal(450m, l["50"].Current);
        Assert.Equal(1450m, l["70"].Current);
        Assert.All(s.Checks, c => Assert.True(c.Ok, c.Detail));
    }
}

using Conbase.Application.Accounting;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>Group E: periodic inventory method (E18), non-calendar fiscal year (E20), cost of sales by accepted work (E21), CIT loss carry-forward (E22).</summary>
public class GlAccountingOptionsTests
{
    private static readonly DateOnly YearEnd = new(2026, 12, 31);
    private static readonly GlAccountRef Wip = new(2, "154", "Dở dang", true, true, false, true);
    private static readonly GlAccountRef Periodic = new(30, "631", "Giá thành", true, true, false, true);

    private static readonly Dictionary<string, GlAccountRef> Roles = new()
    {
        [GlRoles.Cogs] = new(12, "632", "Giá vốn", true, true, false, true),
        [GlRoles.CitExpense] = new(13, "8211", "Thuế TNDN", true, true, false, false),
        [GlRoles.CitPayable] = new(14, "3334", "Thuế TNDN phải nộp", true, true, false, false),
        [GlRoles.PlResult] = new(15, "911", "XĐKQ", true, true, false, false),
        [GlRoles.RetainedCurrent] = new(16, "4212", "LN năm nay", true, true, false, false),
        [GlRoles.PeriodicCost] = Periodic,
    };

    private static GlUnit U(long acc, string code, decimal net, long? project = null) => new(acc, code, null, project, net);

    [Fact]
    public void Periodic_method_moves_opening_wip_and_production_costs_to_631_takes_cost_of_sales_from_it_and_returns_the_rest_to_154()
    {
        // Opening WIP 200 on 154; this period 621 = 500, 622 = 300 (project 7); revenue 1 200.
        var units = new List<GlUnit>
        {
            U(2, "154", 200, 7), U(21, "621", 500, 7), U(22, "622", 300, 7), U(3, "5112", -1200, 7), U(1, "1121", 200),
        };
        var plan = GlClosingRules.Build(YearEnd, "KC", units, Roles, new HashSet<long> { 2, 30 }, [new GlCogsInput(7, 600)], false, 0, false, Wip,
            periodic: Periodic);
        Assert.All(plan.Drafts, d => Assert.Equal(d.Lines.Sum(l => l.Debit), d.Lines.Sum(l => l.Credit)));
        Assert.Equal([GlClosingRules.StepProduction, GlClosingRules.StepCogs, GlClosingRules.StepWipEnd, GlClosingRules.StepPl, GlClosingRules.StepResult],
            plan.Drafts.Select(d => d.SourceKey));
        var prod = plan.Drafts[0].Lines;
        Assert.Equal(1000m, prod.Where(l => l.AccountCode == "631").Sum(l => l.Debit));
        Assert.Equal(200m, prod.Single(l => l.AccountCode == "154").Credit);
        var cogs = plan.Drafts[1].Lines;
        Assert.Equal(600m, cogs.Single(l => l.AccountCode == "631").Credit);
        var end = plan.Drafts[2].Lines;
        Assert.Equal((400m, 400m), (end.Single(l => l.AccountCode == "154").Debit, end.Single(l => l.AccountCode == "631").Credit));
        Assert.All(end, l => Assert.Equal(7, l.ProjectId));
        Assert.Equal(600m, plan.ProfitBeforeTax);
    }

    [Fact]
    public void Perpetual_method_is_unchanged_when_no_periodic_account_is_given()
    {
        var units = new List<GlUnit> { U(21, "621", 500, 7), U(1, "1121", -500) };
        var plan = GlClosingRules.Build(YearEnd, "KC", units, Roles, new HashSet<long> { 2 }, [], false, 0, false, Wip);
        Assert.Equal([GlClosingRules.StepProduction], plan.Drafts.Select(d => d.SourceKey));
        Assert.Equal(500m, plan.Drafts[0].Lines.Single(l => l.AccountCode == "154").Debit);
    }

    [Theory]
    [InlineData(1, "2026-05-10", "2026-01-01", "2026-12-31")]
    [InlineData(4, "2026-05-10", "2026-04-01", "2027-03-31")]
    [InlineData(4, "2026-02-10", "2025-04-01", "2026-03-31")]
    [InlineData(7, "2026-06-30", "2025-07-01", "2026-06-30")]
    public void Fiscal_year_contains_the_date(int startMonth, string date, string from, string to)
    {
        var d = DateOnly.Parse(date);
        Assert.Equal((DateOnly.Parse(from), DateOnly.Parse(to)), (GlFiscalYear.Start(d, startMonth), GlFiscalYear.End(d, startMonth)));
        Assert.Equal(d == DateOnly.Parse(to), GlFiscalYear.IsYearEnd(d, startMonth));
    }

    [Fact]
    public void Cit_periods_follow_the_fiscal_year_and_vat_months_stay_calendar()
    {
        Assert.Equal((new DateOnly(2026, 4, 1), new DateOnly(2027, 3, 31)), TaxForm.Period("Y", 2026, 1, 4));
        Assert.Equal((new DateOnly(2026, 10, 1), new DateOnly(2026, 12, 31)), TaxForm.Period("Q", 2026, 3, 4));
        Assert.Equal((new DateOnly(2027, 1, 1), new DateOnly(2027, 3, 31)), TaxForm.Period("Q", 2026, 4, 4));
        Assert.Equal(TaxForm.Period("Q", 2026, 2), TaxForm.Period("Q", 2026, 2, 1));
        Assert.Equal(TaxForm.Period("M", 2026, 5), TaxForm.Period("M", 2026, 5, 4));
        Assert.Equal("Năm 2026 (01/04/2026–31/03/2027)", TaxForm.PeriodLabel("Y", 2026, 1, new DateOnly(2026, 4, 1), new DateOnly(2027, 3, 31)));
        Assert.Equal("Quý 1/2026", TaxForm.PeriodLabel("Q", 2026, 1, new DateOnly(2026, 1, 1), new DateOnly(2026, 3, 31)));
    }

    [Theory]
    [InlineData(1000, 900, 800, 1000, 800)]   // revenue × 80 % planned cost ratio
    [InlineData(1000, 500, 800, 1000, 500)]   // never more than the work in progress
    [InlineData(0, 500, 800, 1000, 0)]        // no revenue → no cost of sales
    public void Cost_of_sales_by_accepted_work_uses_the_planned_cost_ratio(decimal revenue, decimal wip, decimal budget, decimal contract, decimal expected) =>
        Assert.Equal(expected, GlCogsBasis.Suggest(revenue, wip, budget, contract));

    [Fact]
    public void Cost_of_sales_ratio_is_unknown_without_budget_or_contract_value()
    {
        Assert.Null(GlCogsBasis.Suggest(1000, 900, 0, 1000));
        Assert.Null(GlCogsBasis.Suggest(1000, 900, 800, 0));
    }

    [Fact]
    public void Losses_carry_forward_oldest_first_for_at_most_five_years()
    {
        var prior = new[]
        {
            new CitYearResult(2019, -100, 0, 0),  // lapses after 2024
            new CitYearResult(2021, -300, 0, 0),
            new CitYearResult(2022, -50, 20, 0),  // C1 − C2 = −70
            new CitYearResult(2023, 120, 0, 120), // uses the 2019 loss first (100), then 20 of the 2021 loss
        };
        var left = CitLossCarry.Available(2025, prior);
        Assert.Equal([new CitLossLeft(2021, 280), new CitLossLeft(2022, 70)], left);
        Assert.Equal([new CitLossLeft(2022, 70)], CitLossCarry.Available(2027, prior));
        Assert.Empty(CitLossCarry.Available(2028, prior));
        Assert.Empty(CitLossCarry.Available(2019, prior));
    }
}

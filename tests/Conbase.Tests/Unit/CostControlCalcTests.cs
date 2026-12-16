using Conbase.Application.Finance;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>EAC of a WBS × cost code row and the by-code report as the sum of the rows (V065).</summary>
public class CostControlCalcTests
{
    private static CostControlRawRow Raw(long? wbs, long? code, decimal budget, decimal committed, decimal incurred, decimal? progress = null,
        decimal? etc = null) =>
        new(wbs, wbs?.ToString(), "W", progress, code, code?.ToString(), "C", budget, committed, incurred, 0, etc, etc is null ? null : new DateOnly(2026, 3, 1),
            etc is null ? null : "MANUAL");

    private static CostControlData Data(string method, string rule, params CostControlRawRow[] rows) =>
        new("VND", 0, 1, "NS-1", method, rule, 0, 0, 0, rows, []);

    [Fact]
    public void Committed_method_keeps_the_report_before_v065_when_the_forecast_is_by_cost_code()
    {
        // budget lines by WBS, costs and a forecast on the code (no WBS) – as data entered before V063 / V065
        var d = Data(EacMethods.Committed, BudgetOverrunRules.None,
            Raw(1, 7, 100, 0, 0), Raw(2, 7, 50, 0, 0), Raw(null, 7, 0, 90, 40, etc: 70), Raw(null, 8, 20, 10, 15));
        var r = CostControlCalc.Report(1, d);
        var code7 = r.Lines.Single(l => l.CostCodeId == 7);
        Assert.Equal((150m, 90m, 40m, 70m, 110m, 40m), (code7.Budget, code7.Committed, code7.Incurred, code7.EstimateToComplete!.Value, code7.EstimateAtCompletion, code7.Variance));
        var code8 = r.Lines.Single(l => l.CostCodeId == 8);
        Assert.Equal((15m, 5m, (decimal?)null), (code8.EstimateAtCompletion, code8.Variance, code8.EstimateToComplete));
        Assert.Equal(125m, r.EstimateAtCompletion);
    }

    [Theory]
    [InlineData(EacMethods.Committed, 60, "COMMITTED")]
    [InlineData(EacMethods.BudgetRemaining, 100, "BUDGET_REMAINING")]
    [InlineData(EacMethods.Cpi, 150, "CPI")]
    public void Row_eac_follows_the_project_method(string method, decimal eac, string basis)
    {
        var row = CostControlCalc.Row(Raw(1, 7, 100, 60, 30, progress: 20), method, BudgetOverrunRules.Warn, true, 0);
        Assert.Equal((eac, basis, eac - 30, 100 - eac), (row.EstimateAtCompletion, row.EacBasis, row.EstimateToComplete, row.Variance));
        Assert.Equal((20m, 0.6667m), (row.EarnedValue!.Value, row.Cpi!.Value));
        Assert.Equal(eac > 100, row.OverBudget);
    }

    [Fact]
    public void Cpi_without_progress_or_cost_falls_back_to_the_remaining_budget_and_never_goes_below_the_commitment()
    {
        Assert.Equal((100m, "BUDGET_REMAINING"), Pick(CostControlCalc.Row(Raw(1, 7, 100, 60, 30), EacMethods.Cpi, BudgetOverrunRules.None, true, 0)));
        Assert.Equal((100m, "BUDGET_REMAINING"), Pick(CostControlCalc.Row(Raw(null, 7, 100, 60, 30, progress: 50), EacMethods.Cpi, BudgetOverrunRules.None, true, 0)));
        // 90 % done for 10 spent → BAC/CPI = 11.11, but 80 is already committed
        Assert.Equal((80m, "CPI"), Pick(CostControlCalc.Row(Raw(1, 7, 100, 80, 10, progress: 90), EacMethods.Cpi, BudgetOverrunRules.None, true, 0)));
        static (decimal, string) Pick(CostControlRow r) => (r.EstimateAtCompletion, r.EacBasis);
    }

    [Fact]
    public void Over_budget_is_flagged_only_when_the_project_watches_a_current_budget()
    {
        var raw = Raw(1, 7, 100, 120, 0);
        Assert.False(CostControlCalc.Row(raw, EacMethods.Committed, BudgetOverrunRules.None, true, 0).OverBudget);
        Assert.False(CostControlCalc.Row(raw, EacMethods.Committed, BudgetOverrunRules.Warn, false, 0).OverBudget);
        Assert.True(CostControlCalc.Row(raw, EacMethods.Committed, BudgetOverrunRules.Block, true, 0).OverBudget);
    }

    [Fact]
    public void Months_are_cumulated_in_order_and_the_rest_of_the_budget_is_not_phased()
    {
        var d = new CostControlData("VND", 0, 1, "NS", EacMethods.Committed, BudgetOverrunRules.None, 0, 0, 0, [Raw(1, 7, 100, 0, 0)],
            [new(new DateOnly(2026, 2, 1), 30, 5), new(new DateOnly(2026, 1, 1), 40, 10)]);
        var c = CostControlCalc.Build(1, d);
        Assert.Equal([("2026-01", 40m, 10m), ("2026-02", 70m, 15m)], c.Months.Select(m => (m.Month, m.CumulativePlanned, m.CumulativeIncurred)).ToArray());
        Assert.Equal(30m, c.UnphasedBudget);
    }

    [Theory]
    [InlineData("2026-01", true)]
    [InlineData("2026-1", false)]
    [InlineData("2026-13", false)]
    [InlineData("1999-12", false)]
    [InlineData("abc", false)]
    public void Budget_months_are_yyyy_mm(string text, bool ok) => Assert.Equal(ok, BudgetService.ParseMonth(text) is not null);

    [Fact]
    public void Phasing_above_the_line_or_a_month_twice_is_refused_and_zero_months_are_dropped()
    {
        Assert.NotNull(BudgetService.TryPeriods([new("2026-01", 60), new("2026-02", 50)], 100, "L").Error);
        Assert.NotNull(BudgetService.TryPeriods([new("2026-01", 1), new("2026-01", 1)], 100, "L").Error);
        var (periods, error) = BudgetService.TryPeriods([new("2026-02", 30), new("2026-01", 0), new("2026-01 ", 20)], 100, "L");
        Assert.Null(error);
        Assert.Equal(["2026-01", "2026-02"], periods.Select(p => p.Month).ToArray());
    }
}

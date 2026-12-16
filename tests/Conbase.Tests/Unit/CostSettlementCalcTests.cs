using Conbase.Application.Finance;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>V067 – settlement scope (WBS subtree, overlap), snapshot lines and warnings, and the delay what-if.</summary>
public class CostSettlementCalcTests
{
    private static readonly IReadOnlyList<CostSettlementWbs> Tree =
    [
        new(1, null, "01", "Phần ngầm", "ACTIVE"), new(2, 1, "01.01", "Móng", "ACTIVE"), new(3, 2, "01.01.01", "Cọc", "ACTIVE"),
        new(4, null, "02", "Phần thân", "ACTIVE"),
    ];

    private static CostControlRow Row(long? wbs, decimal budget, decimal committed, decimal incurred, decimal settled = 0, decimal etc = 0) =>
        new(wbs, wbs?.ToString(), null, null, 9, "VL", "Vật liệu", budget, committed, incurred, settled, etc, incurred + etc, budget - incurred - etc, null, null,
            "FORECAST", null, null, false);

    [Fact]
    public void Subtree_and_overlap_follow_the_wbs_tree()
    {
        Assert.Equal([1L, 2, 3], CostSettlementCalc.Subtree(1, Tree).Order());
        Assert.Equal([4L], CostSettlementCalc.Subtree(4, Tree));
        Assert.True(CostSettlementCalc.Overlaps(1, 3, Tree));
        Assert.True(CostSettlementCalc.Overlaps(3, 1, Tree));
        Assert.False(CostSettlementCalc.Overlaps(2, 4, Tree));
        Assert.True(CostSettlementCalc.Overlaps(null, 4, Tree));
        Assert.True(CostSettlementCalc.Overlaps(4, null, Tree));
    }

    [Fact]
    public void Lines_take_the_scope_and_warnings_flag_what_is_still_open()
    {
        IReadOnlyList<CostControlRow> rows = [Row(3, 100, 80, 50, 20, 10), Row(4, 200, 0, 0), Row(null, 0, 5, 5), Row(2, 0, 0, 0)];
        var scope = CostSettlementCalc.Lines(rows, 1, Tree);
        Assert.Equal([3L], scope.Select(l => l.WbsItemId!.Value));          // empty row of 01.01 dropped, 02 and "no WBS" outside
        var w = CostSettlementCalc.Warnings(scope, false, 0).Select(x => x.Code).ToList();
        Assert.Equal(["OPEN_COMMITMENT", "COST_TO_COME", "UNPAID"], w);
        var project = CostSettlementCalc.Lines(rows, null, Tree);
        Assert.Equal(3, project.Count);
        Assert.Contains(CostSettlementCalc.Warnings(project, true, -1), x => x.Code == "NO_WBS");
        Assert.Contains(CostSettlementCalc.Warnings(project, true, -1), x => x.Code == "POSTED_AFTER");
    }

    [Fact]
    public void Delay_scenario_uses_recent_monthly_cost_or_the_budget_spread()
    {
        var data = new CostControlData("VND", 0, 1, "NS-1", "COMMITTED", "NONE", 1_000m, 0, 0, [], []);
        var cc = new CostControl(1, "VND", 1, "NS-1", "COMMITTED", "NONE", 600m, 0, 0, 0, 0, 500m, 100m, 0, 0, [], []);
        var x = new DelayScenarioData(new DateOnly(2026, 1, 10), new DateOnly(2026, 12, 20),
        [
            new(1, "QL", "Quản lý", 120m, 90m, 30m),      // 30 in the last 3 months → 10 / month
            new(2, "AT", "An toàn", 240m, 0m, 0m),        // nothing recent → 240 / 12 months = 20 / month
            new(3, "DN", "Điện nước", 0m, 0m, 0m),        // nothing to go on → left out
        ]);
        var r = CostControlCalc.Delay(1, cc, data, x, 2, 0);
        Assert.Equal([(2L, 20m, "BUDGET_SPREAD", 40m), (1L, 10m, "RECENT_3M", 20m)],
            r.Lines.Select(l => (l.CostCodeId, l.MonthlyCost, l.Basis, l.ExtraCost)));
        Assert.Equal((60m, 560m, 100m, 40m), (r.ExtraCost, r.NewEstimateAtCompletion, r.Variance, r.NewVariance));
        Assert.Equal((500m, 440m), (r.Profit!.Value, r.NewProfit!.Value));
        Assert.Equal(new DateOnly(2027, 2, 20), r.NewEndDate);
        Assert.Contains(r.Notes, n => n.Contains("không tính được"));
        // no revenue under contract → no profit figures
        var noRevenue = CostControlCalc.Delay(1, cc, data with { RevenueCommitted = 0 }, x, 1, 0);
        Assert.Null(noRevenue.Profit);
    }
}

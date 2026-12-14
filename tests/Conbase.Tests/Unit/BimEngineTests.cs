using Conbase.Application.Bim;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>S5 pure rules: 4D status from verified progress, critical path, 5D allocation without double counting, model-vs-BOQ quantity flags.</summary>
public class BimEngineTests
{
    private static readonly DateOnly D0 = new(2026, 3, 1);
    private static WbsScheduleRow W(long id, int start, int end, long? parent = null, decimal weight = 0) =>
        new(id, parent, "W" + id, "Hạng mục " + id, D0.AddDays(start), D0.AddDays(end), null, null, 0, weight);
    private static ElementFact E(string g, decimal? vol, decimal? area = null, decimal? len = null) => new(g, "IFCWALL", g, 1, "Tầng 1", len, area, vol, null);

    [Fact]
    public void Status_comes_from_verified_progress_against_the_plan_with_a_tolerance()
    {
        Assert.Equal(BimValues.NotStarted, FourDEngine.Status(D0, D0.AddDays(9), 0, 0, D0.AddDays(-1)));
        Assert.Equal(BimValues.PlannedActive, FourDEngine.Status(D0, D0.AddDays(99), 1, 0, D0));
        Assert.Equal(BimValues.Delayed, FourDEngine.Status(D0, D0.AddDays(9), 50, 0, D0.AddDays(4)));       // due but nothing verified
        Assert.Equal(BimValues.InProgress, FourDEngine.Status(D0, D0.AddDays(9), 50, 46, D0.AddDays(4)));   // within 5 points
        Assert.Equal(BimValues.Delayed, FourDEngine.Status(D0, D0.AddDays(9), 50, 44, D0.AddDays(4)));
        Assert.Equal(BimValues.Delayed, FourDEngine.Status(D0, D0.AddDays(9), 100, 99, D0.AddDays(10)));    // past the planned end
        Assert.Equal(BimValues.Completed, FourDEngine.Status(D0, D0.AddDays(9), 100, 100, D0.AddDays(30)));
        Assert.Equal(BimValues.NoSchedule, FourDEngine.Status(null, null, 0, 0, D0));
        Assert.Equal(50m, FourDEngine.PlannedPct(D0, D0.AddDays(9), D0.AddDays(4)));
    }

    [Fact]
    public void States_use_only_verified_entries_up_to_the_date_and_parents_aggregate_children()
    {
        var wbs = new[] { W(1, 0, 19), W(2, 0, 9, 1, 1), W(3, 10, 19, 1, 3) };
        var verified = new[] { new VerifiedProgressRow(2, D0.AddDays(3), 40), new VerifiedProgressRow(2, D0.AddDays(8), 100), new VerifiedProgressRow(3, D0.AddDays(12), 20) };
        var s = FourDEngine.States(wbs, verified, D0.AddDays(5), wbs.ToDictionary(w => w.Id, w => w.Weight));
        Assert.Equal(40m, s[2].ActualPct);   // the later entry is not yet known on that date
        Assert.Equal(0m, s[3].ActualPct);
        Assert.Equal(10m, s[1].ActualPct);   // (40×1 + 0×3) / 4
        var later = FourDEngine.States(wbs, verified, D0.AddDays(15), wbs.ToDictionary(w => w.Id, w => w.Weight));
        Assert.Equal(BimValues.Completed, later[2].Status);
        Assert.Equal(40m, later[1].ActualPct); // (100 + 20×3) / 4
    }

    [Fact]
    public void Element_status_is_the_worst_of_its_linked_items_and_unmapped_without_links()
    {
        Assert.Equal(BimValues.Unmapped, FourDEngine.ElementStatus([]));
        Assert.Equal(BimValues.Delayed, FourDEngine.ElementStatus([BimValues.Completed, BimValues.Delayed]));
        Assert.Equal(BimValues.InProgress, FourDEngine.ElementStatus([BimValues.Completed, BimValues.NotStarted]));
        Assert.Equal(BimValues.Completed, FourDEngine.ElementStatus([BimValues.Completed]));
    }

    [Fact]
    public void Critical_path_follows_dependencies_and_reports_cycles()
    {
        var items = new[] { W(1, 0, 9), W(2, 10, 19), W(3, 10, 14) };
        var deps = new[] { new DependencyRow(1, 1, 2, "FS", 0), new DependencyRow(2, 1, 3, "FS", 0) };
        var r = FourDEngine.CriticalPath(items, deps);
        Assert.Null(r.Message);
        Assert.Equal([1L, 2L], r.CriticalPath);
        Assert.False(r.Tasks[3].Critical);
        Assert.Equal(5, r.Tasks[3].TotalFloat);
        Assert.Equal(D0.AddDays(19), r.Finish);
        var cyc = FourDEngine.CriticalPath(items, [.. deps, new DependencyRow(3, 2, 1, "FS", 0)]);
        Assert.NotNull(cyc.Message);
        Assert.Empty(cyc.CriticalPath);
    }

    [Fact]
    public void Five_d_allocates_each_amount_once_by_volume_and_keeps_the_rest_unallocated()
    {
        var facts = new[] { E("A", 3), E("B", 1), E("C", null, 10) };
        var links = new[] { new MappingLink("A", "BOQ_ITEM", 10), new MappingLink("B", "BOQ_ITEM", 10), new MappingLink("C", "COST_CODE", 7) };
        var boq = new[]
        {
            new BoqLineRow(10, 1, "BOQ1", "1", "Tường", "M3", 4, 400, null, null),
            new BoqLineRow(11, 1, "BOQ1", "2", "Không có cấu kiện", "M3", 1, 50, null, null),
        };
        var budget = new[] { new BudgetLineRow(1, 7, null, 90), new BudgetLineRow(2, 8, null, 10) };
        var ledger = new[] { new LedgerSumRow(null, 7, "COMMITTED", 60), new LedgerSumRow(null, 7, "INCURRED", 70), new LedgerSumRow(null, null, "COMMITTED", 5) };
        var r = FiveDEngine.Allocate(new FiveDEngine.Inputs(facts, links, boq, 1, budget, ledger));
        var byEl = r.Shares.Where(s => s.GlobalId is not null).GroupBy(s => s.GlobalId!).ToDictionary(g => g.Key, g => FiveDEngine.Sum(g));
        Assert.Equal(300m, byEl["A"].Boq);   // 3/4 of 400 by volume
        Assert.Equal(100m, byEl["B"].Boq);
        Assert.Equal((90m, 60m, 70m, 70m), (byEl["C"].Budget, byEl["C"].Committed, byEl["C"].Actual, byEl["C"].Forecast));
        var un = FiveDEngine.Sum(r.Shares.Where(s => s.GlobalId is null));
        Assert.Equal((50m, 10m, 5m), (un.Boq, un.Budget, un.Committed));
        var all = FiveDEngine.Sum(r.Shares);
        Assert.Equal((450m, 100m, 65m, 70m), (all.Boq, all.Budget, all.Committed, all.Actual)); // = the ERP totals, nothing twice
    }

    [Fact]
    public void Weights_fall_back_from_volume_to_area_to_length_to_equal()
    {
        var facts = new[] { E("A", null, 2), E("B", null, 6) }.ToDictionary(f => f.GlobalId);
        var w = FiveDEngine.Weights(["A", "B"], facts, out var basis);
        Assert.Equal(("AREA", 0.25m, 0.75m), (basis, w["A"], w["B"]));
        var none = new[] { E("A", null), E("B", null) }.ToDictionary(f => f.GlobalId);
        Assert.Equal(0.5m, FiveDEngine.Weights(["A", "B"], none, out basis)["A"]);
    }

    [Fact]
    public void Quantity_flags_differences_units_and_missing_data_without_certifying_anything()
    {
        var els = new[] { E("A", 20), E("B", 21) };
        var (qty, basis, missing) = QuantityRules.ModelQuantity("m3", els);
        Assert.Equal((41m, "VOLUME", 0), (qty!.Value, basis, missing));
        Assert.Equal("OK", QuantityRules.Compare(40, qty, basis, missing).Flag);           // +2.5 %
        Assert.Equal("MODEL_LESS", QuantityRules.Compare(100, qty, basis, missing).Flag);
        Assert.Equal("MODEL_MORE", QuantityRules.Compare(30, qty, basis, missing).Flag);
        Assert.Equal("UNKNOWN_UNIT", QuantityRules.Compare(1, null, QuantityRules.BasisOf("lô").Basis, 0).Flag);
        var partial = QuantityRules.ModelQuantity("M3", [E("A", 20), E("B", null)]);
        Assert.Equal("PARTIAL", QuantityRules.Compare(20, partial.ModelQty, partial.Basis, partial.Missing).Flag);
        Assert.Equal(("WEIGHT", 0.001m), QuantityRules.BasisOf("tấn"));
    }
}

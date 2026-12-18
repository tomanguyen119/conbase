using Conbase.Application.Estimates;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>V066 – allocation of a commercial line, validation of a mapping, and the variation share following the allocation.</summary>
public class BoqMappingCalcTests
{
    private static CommercialItemRow C(long id, decimal qty, decimal price) =>
        new(id, 1, "BOQ-1", 1, "APPROVED", null, null, "C" + id, "Dòng " + id, "M3", qty, price, qty * price);

    private static ConstructionItemRow K(long id, long? wbs, string status = "APPROVED") =>
        new(id, 2, "BOQ-2", 1, status, "K" + id, "Thi công " + id, "M3", 1, 1, wbs, wbs is null ? null : "0" + wbs, null, null, null);

    private static BoqMappingLineInput L(long c, long? k, long? w, string m, decimal? rate = null, decimal? value = null, decimal? qty = null) =>
        new(c, k, w, m, rate, value, qty, null);

    [Fact]
    public void Allocate_by_ratio_value_and_quantity_rounded_to_the_currency()
    {
        Assert.Equal(333_333m, BoqMappingCalc.Allocate("RATIO", 33.3333m, null, null, 1_000_000m, 0, 0));
        Assert.Equal(1_234.57m, BoqMappingCalc.Allocate("VALUE", null, 1_234.5678m, null, 0, 0, 2));
        Assert.Equal(25_000_000m, BoqMappingCalc.Allocate("QUANTITY", null, null, 2.5m, 0, 10_000_000m, 0));
    }

    [Fact]
    public void Validate_refuses_over_allocation_two_targets_duplicates_and_bad_fields()
    {
        var commercial = new Dictionary<long, CommercialItemRow> { [1] = C(1, 100, 10_000_000), [2] = C(2, 10, 50_000_000) };
        var construction = new Dictionary<long, ConstructionItemRow> { [10] = K(10, 7), [11] = K(11, 8) };
        var wbs = new HashSet<long> { 7, 8, 9 };
        Assert.Empty(BoqMappingCalc.Validate([L(1, 10, null, "RATIO", rate: 60), L(1, 11, null, "VALUE", value: 300_000_000), L(1, null, 9, "QUANTITY", qty: 10),
            L(2, 10, null, "RATIO", rate: 100)], commercial, construction, wbs, 0));
        Assert.Contains("vượt", Assert.Single(BoqMappingCalc.Validate([L(1, 10, null, "RATIO", rate: 60), L(1, 11, null, "VALUE", value: 500_000_000)],
            commercial, construction, wbs, 0)));
        Assert.Single(BoqMappingCalc.Validate([L(1, 10, 7, "RATIO", rate: 10)], commercial, construction, wbs, 0));
        Assert.Single(BoqMappingCalc.Validate([L(1, null, null, "RATIO", rate: 10)], commercial, construction, wbs, 0));
        Assert.Single(BoqMappingCalc.Validate([L(1, 10, null, "RATIO", rate: 10), L(1, 10, null, "VALUE", value: 1)], commercial, construction, wbs, 0));
        Assert.Single(BoqMappingCalc.Validate([L(1, 10, null, "RATIO", rate: 101)], commercial, construction, wbs, 0));
        Assert.Single(BoqMappingCalc.Validate([L(1, 10, null, "VALUE", value: 0)], commercial, construction, wbs, 0));
        Assert.Single(BoqMappingCalc.Validate([L(1, 10, null, "OTHER", value: 1)], commercial, construction, wbs, 0));
        Assert.Single(BoqMappingCalc.Validate([L(1, null, 99, "RATIO", rate: 10)], commercial, construction, wbs, 0));
        Assert.Single(BoqMappingCalc.Validate([L(3, 10, null, "RATIO", rate: 10)], commercial, construction, wbs, 0));
        Assert.Single(BoqMappingCalc.Validate([L(1, 12, null, "RATIO", rate: 10)], commercial, construction, wbs, 0));
    }

    [Fact]
    public void Mapping_all_of_an_unrounded_line_is_not_an_excess_but_a_real_excess_is_refused()
    {
        // 3 × 411,5226 = 1.234,5678 đ – the line amount keeps 4 decimals, allocations are rounded to whole đồng
        var commercial = new Dictionary<long, CommercialItemRow> { [1] = C(1, 3, 411.5226m) };
        var construction = new Dictionary<long, ConstructionItemRow> { [10] = K(10, 7), [11] = K(11, 8), [12] = K(12, 9) };
        var wbs = new HashSet<long> { 7, 8, 9 };
        Assert.Empty(BoqMappingCalc.Validate([L(1, 10, null, "RATIO", rate: 100)], commercial, construction, wbs, 0));                     // 1.235
        Assert.Empty(BoqMappingCalc.Validate([L(1, 10, null, "RATIO", rate: 50), L(1, 11, null, "RATIO", rate: 50)], commercial, construction, wbs, 0));
        Assert.Empty(BoqMappingCalc.Validate([L(1, 10, null, "RATIO", rate: 33.3334m), L(1, 11, null, "RATIO", rate: 33.3333m),
            L(1, 12, null, "RATIO", rate: 33.3333m)], commercial, construction, wbs, 0));
        var excess = Assert.Single(BoqMappingCalc.Validate([L(1, 10, null, "VALUE", value: 1_236m)], commercial, construction, wbs, 0));
        Assert.Contains("1.236 vượt giá trị dòng 1.235", excess);                                                                      // vi-VN digits
    }

    [Fact]
    public void Variation_follows_the_allocated_share_and_the_last_target_takes_the_rounding_rest()
    {
        var items = new[] { C(1, 1, 900), C(2, 1, 100) };
        // line 1: 3 targets of 300 each (all of it); variation 100 → 33 + 33 + 34; line 2 not mapped; 7 without a line
        var (by, unmapped) = BoqMappingCalc.Distribute(items, new Dictionary<long, decimal> { [1] = 100 }, 7,
            [(1, 7, 300m), (1, 8, 300m), (1, null, 300m)], 0);
        Assert.Equal((300m, 33m), by[(1, 7)]);
        Assert.Equal((300m, 34m), by[(1, null)]);
        Assert.Equal(107m, unmapped);
        // half of the line mapped → half of its variation follows, the rest is unmapped
        (by, unmapped) = BoqMappingCalc.Distribute([C(1, 1, 1000)], new Dictionary<long, decimal> { [1] = 200 }, 0, [(1, 7, 500m)], 0);
        Assert.Equal((500m, 100m), by[(1, 7)]);
        Assert.Equal(600m, unmapped);
    }
}

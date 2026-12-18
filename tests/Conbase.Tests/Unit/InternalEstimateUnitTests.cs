using Conbase.Application.Estimates;
using Conbase.Application.Tenders;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>Phase 6 pure rules: margin of the internal estimate against the contract estimate, commercial discount, bid floor (docs/19 §5.8).</summary>
public class InternalEstimateUnitTests
{
    private static MarginItem Item(long id, long boq, long? parent, string no, string type, string desc, decimal qty, decimal price, int sort,
        long? contractItemId = null) =>
        new(id, boq, parent, no, type, desc, "m3", qty, price, qty * price, sort, contractItemId);

    private static readonly InternalHead Head = new(2, "BOQ-NB", 1, "DRAFT", false, "CONSTRUCTION", 1, 1, null, 0m, "VND", "BOQ-HD", 1, "APPROVED");

    private static readonly MarginItem[] Contract =
    [
        Item(10, 1, null, "1", "SECTION", "Phần móng", 0, 0, 1),
        Item(11, 1, 10, "1.1", "WORK", "Bê tông", 100, 1_000_000, 2),
        Item(12, 1, 10, "1.2", "WORK", "Cốt thép", 50, 400_000, 3),
        Item(13, 1, null, "2", "SECTION", "Phần thân", 0, 0, 4),
        Item(14, 1, 13, "2.1", "WORK", "Xây tường", 20, 500_000, 5),
    ];

    [Fact]
    public void Margin_matches_lines_by_contract_line_and_lists_added_and_missing_lines()
    {
        MarginItem[] own =
        [
            Item(20, 2, null, "1", "SECTION", "Phần móng", 0, 0, 1, 10),
            Item(21, 2, 20, "1.1", "WORK", "Bê tông", 100, 900_000, 2, 11),
            Item(22, 2, 20, "1.2", "WORK", "Cốt thép", 55, 400_000, 3, 12),
            Item(23, 2, 20, "1.3", "WORK", "Bơm nước", 1, 3_000_000, 4),
        ];
        var m = InternalEstimateService.Build(Head with { TargetCost = 100_000_000m }, own, Contract);
        Assert.Equal(130_000_000m, m.ContractAmount);
        Assert.Equal(90_000_000m + 22_000_000m + 3_000_000m, m.Amount);
        Assert.Equal(15_000_000m, m.Margin);
        Assert.Equal((2, 1, 1), (m.Matched, m.Added, m.Missing));
        var rows = m.Sections.SelectMany(s => s.Rows).ToList();
        Assert.True(rows.Single(r => r.ItemNo == "1.2").QuantityDiffers);
        Assert.False(rows.Single(r => r.ItemNo == "1.1").QuantityDiffers);
        Assert.Equal(-2_000_000m, rows.Single(r => r.ItemNo == "1.2").Margin);
        Assert.Equal(("MISSING", 10_000_000m), (rows.Single(r => r.ItemNo == "2.1").Kind, rows.Single(r => r.ItemNo == "2.1").Margin));
        Assert.Equal(15_000_000m, m.TargetGap);
        Assert.Equal(30_000_000m, m.MarginAtTarget);
        // every line is counted once: section totals add up to the totals
        Assert.Equal(m.Margin, m.Sections.Sum(s => s.Margin));
        Assert.Equal(m.Amount, m.Sections.Sum(s => s.Amount));
    }

    [Fact]
    public void Two_internal_lines_from_one_contract_line_are_compared_together()
    {
        MarginItem[] own =
        [
            Item(21, 2, null, "1.1a", "WORK", "Bê tông đợt 1", 60, 950_000, 1, 11),
            Item(22, 2, null, "1.1b", "WORK", "Bê tông đợt 2", 40, 950_000, 2, 11),
        ];
        var m = InternalEstimateService.Build(Head, own, Contract);
        var matched = m.Sections.SelectMany(s => s.Rows).Where(r => r.Kind == "MATCHED").ToList();
        Assert.Equal(5_000_000m, matched.Sum(r => r.Margin));
        Assert.Equal(1, m.Matched);
        Assert.Equal(2, m.Missing);
    }

    [Fact]
    public void Commercial_discount_lowers_the_price_and_the_profit_not_the_cost()
    {
        var c = new Dictionary<string, decimal> { ["MATERIAL"] = 1_000_000_000m };
        var none = Pricing.Compute(c, 5m, 2m, 1m, 10m, 8m);
        var with = Pricing.Compute(c, 5m, 2m, 1m, 10m, 8m, 5m);
        Assert.Equal(none.TotalCost, with.TotalCost);
        Assert.Equal(none.PriceExclVat, with.ListPriceExclVat);
        Assert.Equal(Math.Round(none.PriceExclVat * 0.05m, 0, MidpointRounding.AwayFromZero), with.Discount);
        Assert.Equal(with.ListPriceExclVat - with.Discount, with.PriceExclVat);
        Assert.Equal(with.PriceExclVat - with.TotalCost, with.Profit);
        Assert.Equal(0m, none.Discount);
    }

    [Theory]
    [InlineData(null, null, 1, false, false)]
    [InlineData(100.0, null, 100, false, false)]
    [InlineData(100.0, null, 99, true, false)]
    [InlineData(100.0, 90.0, 95, true, true)]
    [InlineData(100.0, 90.0, 90, true, true)]
    [InlineData(100.0, 90.0, 89, true, false)]
    public void Bid_floor_rule(double? floor, double? exception, double price, bool below, bool covered)
    {
        var check = new BidFloorCheck((decimal?)floor, (decimal?)exception);
        Assert.Equal((below, covered), BidFloorRules.Evaluate((decimal)price, check));
    }
}

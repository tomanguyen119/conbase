using Conbase.Application.Equipment;
using Xunit;

namespace Conbase.Tests.Unit;

public class AssetDepreciationTests
{
    private static readonly DateOnly Bought = new(2025, 3, 20);

    [Theory]
    [InlineData("2025-03-20", 0)]          // same day
    [InlineData("2025-04-19", 0)]          // not a full month yet
    [InlineData("2025-04-20", 10_000_000)] // 1 of 108 months of (1,200 m − 120 m)
    [InlineData("2026-03-20", 120_000_000)]
    [InlineData("2034-03-20", 1_080_000_000)] // end of life
    [InlineData("2040-01-01", 1_080_000_000)] // capped at cost − residual
    [InlineData("2024-01-01", 0)]          // before purchase
    public void Straight_line_by_full_months(string asOf, decimal expected) =>
        Assert.Equal(expected, EquipmentValues.Depreciation(1_200_000_000m, 120_000_000m, 108, Bought, DateOnly.Parse(asOf)));

    [Fact]
    public void Nothing_without_purchase_date_life_or_depreciable_amount()
    {
        var at = new DateOnly(2026, 12, 1);
        Assert.Equal(0m, EquipmentValues.Depreciation(1_000m, 0m, 12, null, at));
        Assert.Equal(0m, EquipmentValues.Depreciation(1_000m, 0m, null, Bought, at));
        Assert.Equal(0m, EquipmentValues.Depreciation(1_000m, 1_000m, 12, Bought, at));
    }
}

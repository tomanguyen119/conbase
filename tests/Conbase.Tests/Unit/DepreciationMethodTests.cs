using Conbase.Application.Equipment;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>E19: declining-balance (số dư giảm dần có điều chỉnh, TT45/2013) and units-of-production depreciation.</summary>
public class DepreciationMethodTests
{
    private static readonly DateOnly Bought = new(2024, 1, 1);

    private static decimal Declining(int months, decimal cost = 120_000_000m, decimal residual = 0, int life = 60) =>
        EquipmentValues.Depreciation("DECLINING", cost, residual, life, Bought, Bought.AddMonths(months), null, 0);

    [Fact]
    public void Declining_balance_follows_the_tt45_schedule_and_switches_to_straight_line()
    {
        // 5 years → coefficient 2.0, rate 40 %: 48.0 / 28.8 / 17.28 / then NBV ÷ remaining years 12.96 / 12.96 (million)
        Assert.Equal(2.0m, EquipmentValues.DecliningCoefficient(60));
        Assert.Equal(1.5m, EquipmentValues.DecliningCoefficient(48));
        Assert.Equal(2.5m, EquipmentValues.DecliningCoefficient(84));
        Assert.Equal(0m, Declining(0));
        Assert.Equal(24_000_000m, Declining(6));
        Assert.Equal(48_000_000m, Declining(12));
        Assert.Equal(76_800_000m, Declining(24));
        Assert.Equal(94_080_000m, Declining(36));
        Assert.Equal(100_560_000m, Declining(42));        // year 4 switched to 12.96 a year
        Assert.Equal(107_040_000m, Declining(48));
        Assert.Equal(120_000_000m, Declining(60));
        Assert.Equal(120_000_000m, Declining(80));
        // never below the residual value; nothing before the purchase date
        Assert.Equal(110_000_000m, Declining(60, residual: 10_000_000m));
        Assert.True(Declining(48, residual: 15_000_000m) <= 105_000_000m);
        Assert.Equal(0m, EquipmentValues.Depreciation("DECLINING", 120_000_000m, 0, 60, Bought, Bought.AddDays(-1), null, 0));
    }

    [Fact]
    public void Units_of_production_uses_the_hours_worked_against_the_total()
    {
        decimal U(decimal used, decimal? total = 1_000m) => EquipmentValues.Depreciation("UNITS", 100_000_000m, 10_000_000m, 60, Bought, Bought.AddMonths(3), total, used);
        Assert.Equal(22_500_000m, U(250));
        Assert.Equal(90_000_000m, U(1_200));
        Assert.Equal(0m, U(0));
        Assert.Equal(0m, U(250, null));
        // straight-line stays the default for any other / missing method
        Assert.Equal(EquipmentValues.Depreciation(100_000_000m, 10_000_000m, 60, Bought, Bought.AddMonths(3)),
            EquipmentValues.Depreciation(null, 100_000_000m, 10_000_000m, 60, Bought, Bought.AddMonths(3), null, 0));
    }

    [Fact]
    public void A_period_run_charges_the_method_amount_less_what_was_posted()
    {
        var a = new DepreciationAsset(1, "TB01", "Máy đào", Bought, 120_000_000m, 0, 60, null, 48_000_000m, "DECLINING");
        var line = DepreciationCalc.Compute(a, new DateOnly(2025, 2, 1), new DateOnly(2025, 2, 28), [], false)!; // 13 full months
        Assert.Equal(2_400_000m, line.Amount); // 28.8 M a year → 2.4 M in the first month of year 2
        var u = new DepreciationAsset(2, "TB02", "Cẩu", Bought, 100_000_000m, 10_000_000m, 60, null, 9_000_000m, "UNITS", 1_000m, 150m);
        Assert.Equal(4_500_000m, DepreciationCalc.Compute(u, new DateOnly(2025, 1, 1), new DateOnly(2025, 1, 31), [], false)!.Amount);
    }
}

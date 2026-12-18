using Conbase.Application.Estimates;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>
/// The phase 4 engine (V077): unit cost from components and coefficients, cost summary over a template (rates, rounding, tax), the compatible template
/// against the former fixed formula, template validation. Rates in these tests are test values, not legal rates.
/// </summary>
public class EstimateCalculatorTests
{
    private static ComponentCost Vl(decimal c, decimal p) => new("MATERIAL", c, p);
    private static ComponentCost Nc(decimal c, decimal p) => new("LABOR", c, p);
    private static ComponentCost M(decimal c, decimal p) => new("EQUIPMENT", c, p);

    [Fact]
    public void Unit_cost_sums_consumption_times_price_by_element_then_applies_coefficients()
    {
        var cost = EstimateCalculator.UnitCost([Vl(1.025m, 100_000m), Vl(0.5m, 20_000m), Nc(1.2m, 300_000m), M(0.05m, 2_000_000m)]);
        Assert.Equal(112_500m, cost.Material);
        Assert.Equal(360_000m, cost.Labor);
        Assert.Equal(100_000m, cost.Equipment);
        Assert.Equal(572_500m, cost.UnitPrice);

        var adjusted = EstimateCalculator.UnitCost([Vl(1.025m, 100_000m), Nc(1.2m, 300_000m), M(0.05m, 2_000_000m)], 1m, 1.1m, 0.9m);
        Assert.Equal(102_500m, adjusted.Material);
        Assert.Equal(396_000m, adjusted.Labor);
        Assert.Equal(90_000m, adjusted.Equipment);
    }

    [Fact]
    public void Unit_cost_rounds_each_element_to_four_decimals_half_away_from_zero()
    {
        // 0.333333 × 1.5 = 0.4999995 → 0.5000 ; 0.00005 exactly → 0.0001 (half away from zero, not to even)
        Assert.Equal(0.5m, EstimateCalculator.UnitCost([Vl(0.333333m, 1.5m)]).Material);
        Assert.Equal(0.0001m, EstimateCalculator.UnitCost([Nc(0.00005m, 1m)]).Labor);
        Assert.Equal(0m, EstimateCalculator.UnitCost([]).UnitPrice);
    }

    [Fact]
    public void Unit_cost_refuses_negative_values_and_unknown_elements()
    {
        Assert.Equal("COEF_INVALID", Assert.Throws<CalcException>(() => EstimateCalculator.UnitCost([Vl(1, 1)], -1)).Code);
        Assert.Equal("COMPONENT_INVALID", Assert.Throws<CalcException>(() => EstimateCalculator.UnitCost([Vl(-1, 1)])).Code);
        Assert.Equal("COMPONENT_INVALID", Assert.Throws<CalcException>(() => EstimateCalculator.UnitCost([new ComponentCost("FUEL", 1, 1)])).Code);
    }

    [Fact]
    public void A_change_of_price_book_changes_only_the_priced_element()
    {
        ComponentCost[] withBookA = [Vl(1.1m, 50_000m), Nc(2m, 250_000m)];
        ComponentCost[] withBookB = [Vl(1.1m, 55_000m), Nc(2m, 250_000m)];
        var a = EstimateCalculator.UnitCost(withBookA);
        var b = EstimateCalculator.UnitCost(withBookB);
        Assert.Equal(a.Labor, b.Labor);
        Assert.Equal(5_500m, b.Material - a.Material);
        Assert.Equal(5_500m, b.UnitPrice - a.UnitPrice);
    }

    [Fact]
    public void Inputs_put_what_is_not_analysed_in_K()
    {
        var i = EstimateCalculator.Inputs(1_000m, 300m, 200m, 100m);
        Assert.Equal(1_000m, i["T"]);
        Assert.Equal(400m, i["K"]);
    }

    private static readonly CalcLineDef[] Sample =
    [
        new("TT", "Chi phí trực tiếp", "VL + NC + M + K", null, null),
        new("C", "Chi phí chung", "TT * RATE / 100", 6.5m, null),
        new("TL", "Thu nhập chịu thuế tính trước", "(TT + C) * RATE / 100", 5.5m, null),
        new("G", "Trước thuế", "TT + C + TL", null, 0),
        new("GTGT", "Thuế GTGT", "G * RATE / 100", 8m, 0),
        new("GXD", "Sau thuế", "G + GTGT", null, null),
    ];

    [Fact]
    public void Summary_evaluates_lines_in_order_with_rates_rounding_and_tax()
    {
        var lines = EstimateCalculator.Summarize(Sample, EstimateCalculator.Inputs(1_000_000m, 400_000m, 300_000m, 200_000m));
        decimal A(string code) => lines.Single(l => l.LineCode == code).Amount;
        Assert.Equal(1_000_000m, A("TT"));
        Assert.Equal(65_000m, A("C"));
        Assert.Equal(58_575m, A("TL"));
        Assert.Equal(1_123_575m, A("G"));
        Assert.Equal(89_886m, A("GTGT"));     // 89 886.0 (rounded to 0 decimals)
        Assert.Equal(1_213_461m, A("GXD"));
        Assert.Equal(new[] { 10, 20, 30, 40, 50, 60 }, lines.Select(l => l.SortOrder));
        Assert.Equal(8m, lines.Single(l => l.LineCode == "GTGT").RatePct);
    }

    [Fact]
    public void Rates_given_for_a_calculation_override_the_template_and_a_missing_rate_is_an_error()
    {
        var inputs = EstimateCalculator.Inputs(1_000_000m, 0, 0, 0);
        var withVat10 = EstimateCalculator.Summarize(Sample, inputs, new Dictionary<string, decimal> { ["GTGT"] = 10m });
        Assert.Equal(112_358m, withVat10.Single(l => l.LineCode == "GTGT").Amount);   // 1 123 575 × 10% = 112 357.5 → 112 358
        Assert.Equal(10m, withVat10.Single(l => l.LineCode == "GTGT").RatePct);

        var blank = EstimateCalculator.SkeletonLines();
        var ex = Assert.Throws<CalcException>(() => EstimateCalculator.Summarize(blank, inputs));
        Assert.Equal("RATE_MISSING", ex.Code);
        Assert.Equal("C", ex.LineCode);
        Assert.Equal("RATE_UNKNOWN_LINE", Assert.Throws<CalcException>(() =>
            EstimateCalculator.Summarize(Sample, inputs, new Dictionary<string, decimal> { ["NOPE"] = 1m })).Code);
        Assert.Equal("RATE_INVALID", Assert.Throws<CalcException>(() =>
            EstimateCalculator.Summarize(Sample, inputs, new Dictionary<string, decimal> { ["C"] = -1m })).Code);
    }

    [Fact]
    public void The_skeleton_template_has_no_rate_of_its_own()
    {
        Assert.All(EstimateCalculator.SkeletonLines(), l => Assert.Null(l.RatePct));
        var rates = new Dictionary<string, decimal> { ["C"] = 1m, ["TL"] = 1m, ["GTGT"] = 1m };
        var lines = EstimateCalculator.Summarize(EstimateCalculator.SkeletonLines(), EstimateCalculator.Inputs(100m, 10m, 20m, 30m), rates);
        Assert.Equal(100m, lines[0].Amount);
    }

    [Fact]
    public void Template_validation_reports_codes_names_and_formulas()
    {
        static string First(params CalcLineDef[] lines) => EstimateCalculator.Validate(lines)[0].Code;
        Assert.Equal("TEMPLATE_EMPTY", EstimateCalculator.Validate([])[0].Code);
        Assert.Equal("LINE_CODE_INVALID", First(new CalcLineDef("1A", "x", "T", null, null)));
        Assert.Equal("LINE_CODE_INVALID", First(new CalcLineDef("XA", "x", "T", null, null)));       // X is the multiplication sign
        Assert.Equal("LINE_CODE_RESERVED", First(new CalcLineDef("VL", "x", "T", null, null)));
        Assert.Equal("LINE_CODE_RESERVED", First(new CalcLineDef("RATE", "x", "T", null, null)));
        Assert.Equal("LINE_CODE_DUPLICATE", First(new CalcLineDef("A", "x", "T", null, null), new CalcLineDef("A", "y", "T", null, null)));
        Assert.Equal("FORMULA_UNKNOWN_NAME", First(new CalcLineDef("A", "x", "B + T", null, null), new CalcLineDef("B", "y", "T", null, null)));
        Assert.Equal("FORMULA_INVALID", First(new CalcLineDef("A", "x", "T +", null, null)));
        Assert.Equal("RATE_INVALID", First(new CalcLineDef("A", "x", "T", 1001m, null)));
        Assert.Equal("ROUND_INVALID", First(new CalcLineDef("A", "x", "T", null, 7)));
        Assert.Empty(EstimateCalculator.Validate(Sample));
        Assert.Empty(EstimateCalculator.Validate(EstimateCalculator.CompatLines()));
    }

    // ------------------------------------------------------------------ the compatible template = the former fixed formula

    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(1_000_000, 0, 0, 0)]
    [InlineData(1_000_000, 6.5, 5.5, 8)]
    [InlineData(123_456_789.1234, 7.3, 6, 10)]
    [InlineData(0.0001, 100, 100, 100)]
    [InlineData(999_999_999_999.9999, 12.75, 9.25, 8)]
    [InlineData(1.00005, 0, 0, 0)]
    public void The_compatible_template_gives_exactly_the_former_total(double direct, double oh, double profit, double vat)
    {
        var d = (decimal)direct;
        var lines = EstimateCalculator.Summarize(EstimateCalculator.CompatLines(), EstimateCalculator.Inputs(d, 0, 0, 0),
            EstimateCalculator.CompatRates((decimal)oh, (decimal)profit, (decimal)vat), null, MidpointRounding.ToEven);
        Assert.Equal(EstimateService.EstimateTotal(d, (decimal)oh, (decimal)profit, (decimal)vat), lines[^1].Amount);
    }

    [Fact]
    public void The_compatible_template_matches_the_former_formula_on_many_random_estimates()
    {
        var rnd = new Random(20260601);
        for (var n = 0; n < 20_000; n++)
        {
            var direct = Math.Round((decimal)rnd.NextDouble() * 10_000_000_000m, rnd.Next(0, 5));
            decimal Pct() => Math.Round((decimal)rnd.NextDouble() * 100m, rnd.Next(0, 5));
            var (oh, profit, vat) = (Pct(), Pct(), Pct());
            var lines = EstimateCalculator.Summarize(EstimateCalculator.CompatLines(), EstimateCalculator.Inputs(direct, 0, 0, 0),
                EstimateCalculator.CompatRates(oh, profit, vat), null, MidpointRounding.ToEven);
            Assert.Equal(EstimateService.EstimateTotal(direct, oh, profit, vat), lines[^1].Amount);
        }
    }

    [Fact]
    public void Line_element_amounts_are_quantity_times_unit_cost_rounded_to_four_decimals()
    {
        Assert.Equal(1234.5679m, EstimateCalculator.LineElement(1.23456789m, 1000m));
        Assert.Equal(0m, EstimateCalculator.LineElement(5m, null));
    }
}

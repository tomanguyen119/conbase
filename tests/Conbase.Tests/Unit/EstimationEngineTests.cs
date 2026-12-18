using Conbase.Application.Estimates;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>Phase 2 of estimation (docs/19): takeoff formula evaluator, takeoff → quantity, version comparison. Pure engines, no database.</summary>
public class EstimationEngineTests
{
    private static decimal Eval(string f, decimal? d1 = null, decimal? d2 = null, decimal? d3 = null, decimal? n = null) =>
        FormulaEvaluator.Evaluate(f, new Dictionary<string, decimal?> { ["D1"] = d1, ["D2"] = d2, ["D3"] = d3, ["N"] = n });

    [Theory]
    [InlineData("1+2*3", "7")]
    [InlineData("(1+2)*3", "9")]
    [InlineData("10/4", "2.5")]
    [InlineData("0.1+0.2", "0.3")]
    [InlineData("2^3^2", "512")]
    [InlineData("-2^2", "-4")]
    [InlineData("2^-2", "0.25")]
    [InlineData("--3", "3")]
    [InlineData("2x3", "6")]
    [InlineData("2 x 3 X 4", "24")]
    [InlineData("2×3", "6")]
    [InlineData("9:3", "3")]
    [InlineData("(1+1)x3", "6")]
    [InlineData("ROUND(2.345, 2)", "2.35")]
    [InlineData("ROUND(-2.5)", "-3")]
    [InlineData("ROUND(1234567, -3)", "1235000")]
    [InlineData("ROUND(2.345; 1)", "2.3")]
    [InlineData("MIN(3, 1, 2) + MAX(4, 9)", "10")]
    [InlineData("ABS(-4.5)", "4.5")]
    [InlineData("SQRT(16)", "4")]
    [InlineData("IF(2 > 1, 10, 20)", "10")]
    [InlineData("IF(2 <= 1, 10, 20)", "20")]
    [InlineData("(3 <> 3) + (3 = 3)", "1")]
    [InlineData(".5 * 4", "2")]
    public void Arithmetic_is_exact_decimal_with_precedence_and_functions(string formula, string expected) =>
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), Eval(formula));

    [Fact]
    public void Variables_are_case_insensitive_and_pi_is_decimal()
    {
        Assert.Equal(24m, Eval("d1*D2*d3", 2, 3, 4));
        Assert.Equal(60m, Eval("(D1 + D2) * 2 * N", 2.5m, 3.5m, n: 5));
        Assert.Equal(3.1415926535897932384626433833m, Eval("PI"));
        Assert.Equal(3.1415926535897932384626433833m, Eval("pi()"));
        // circle area: π r² with r = 0.5 → 0.785398…
        Assert.Equal(0.785398m, Math.Round(Eval("PI*(D1/2)^2", 1m), 6));
        Assert.Equal(["D1", "D2", "N"], FormulaEvaluator.Variables("(d1 + D2) * n + ROUND(D1, 2)"));
    }

    [Theory]
    [InlineData("", "trống")]
    [InlineData("1/0", "Chia cho 0")]
    [InlineData("1/(D1-D1)", "Chia cho 0")]
    [InlineData("D2*2", "Chưa nhập giá trị D2")]
    [InlineData("D9*2", "Không có biến 'D9'")]
    [InlineData("(1+2", "Thiếu dấu ')'")]
    [InlineData("1+2)", "Thừa dấu ')'")]
    [InlineData("1+", "chưa kết thúc")]
    [InlineData("2,5*3", "Không hiểu")]
    [InlineData("1.2.3", "Số thập phân không hợp lệ")]
    [InlineData("SQRT(-1)", "căn bậc hai của số âm")]
    [InlineData("2^0.5", "Số mũ phải là số nguyên")]
    [InlineData("2^21", "Số mũ phải là số nguyên")]
    [InlineData("ROUND(1, 0.5)", "Số chữ số làm tròn")]
    [InlineData("EXEC(1)", "Không có hàm EXEC")]
    [InlineData("System.IO.File(1)", "Ký tự không hợp lệ")]
    [InlineData("1 $ 2", "Ký tự không hợp lệ")]
    [InlineData("IF(1, 2)", "Hàm IF cần 3 đối số")]
    [InlineData("1 < 2 < 3", "Không so sánh nối tiếp")]
    [InlineData("99999999999999999999^5", "giới hạn")]
    public void Bad_formulas_are_rejected_with_a_vietnamese_reason(string formula, string reason)
    {
        var ex = Assert.Throws<TakeoffFormulaException>(() => Eval(formula, d1: 1));
        Assert.Contains(reason, ex.Message);
    }

    [Fact]
    public void Limits_protect_the_server()
    {
        Assert.Throws<TakeoffFormulaException>(() => Eval(new string('1', 501)));
        Assert.Throws<TakeoffFormulaException>(() => Eval(string.Join("+", Enumerable.Repeat("1", 130))));
        var deep = new string('(', 40) + "1" + new string(')', 40);
        Assert.Contains("lồng quá sâu", Assert.Throws<TakeoffFormulaException>(() => Eval(deep)).Message);
        Assert.Equal(1m, Eval(new string('(', 20) + "1" + new string(')', 20)));
    }

    [Fact]
    public void Takeoff_lines_give_the_item_quantity_with_deductions_and_rounding()
    {
        var lines = new List<TakeoffLineInput>
        {
            new("Tường trục A", null, 12.5m, 0.22m, 3.3m, 2m, false),             // 12.5 × 0.22 × 3.3 × 2 = 18.15
            new("Tường trục B", "(D1+D2)*D3", 4m, 6m, 0.22m, null, false),         // 2.2
            new("Trừ cửa đi", "D1*D2*D3*N", 0.9m, 2.1m, 0.22m, 3m, true),          // 1.2474 deducted
            new("Lanh tô", null, null, null, null, 4m, false),                       // N only = 4
        };
        var (results, qty) = TakeoffCalculator.Calculate(lines, 3);
        Assert.Equal([18.15m, 2.2m, 1.2474m, 4m], results);
        Assert.Equal(Math.Round(18.15m + 2.2m - 1.2474m + 4m, 3, MidpointRounding.AwayFromZero), qty);
        Assert.Equal(23.103m, qty);
        Assert.Equal(23m, TakeoffCalculator.Calculate(lines, 0).Quantity);
        Assert.Equal(0m, TakeoffCalculator.Calculate([], 3).Quantity);
    }

    [Fact]
    public void Takeoff_rejects_negative_or_empty_lines_and_names_the_line()
    {
        var neg = Assert.Throws<TakeoffException>(() => TakeoffCalculator.Calculate([new("x", null, 1m, null, null, null, false), new("y", "D1-5", 1m, null, null, null, false)], 3));
        Assert.Equal(1, neg.Line);
        Assert.Contains("dòng trừ", neg.Message);
        var empty = Assert.Throws<TakeoffException>(() => TakeoffCalculator.Calculate([new("trống", null, null, null, null, null, false)], 3));
        Assert.Equal("d1", empty.Field);
        var over = Assert.Throws<TakeoffException>(() => TakeoffCalculator.Calculate(
            [new("a", null, 1m, null, null, null, false), new("trừ quá", null, 2m, null, null, null, true)], 3));
        Assert.Contains("âm", over.Message);
        Assert.Throws<TakeoffException>(() => TakeoffCalculator.Calculate([new("N âm", null, 1m, null, null, -1m, false)], 3));
        var formula = Assert.Throws<TakeoffException>(() => TakeoffCalculator.Calculate([new("f", "D1*D2", 1m, null, null, null, false)], 3));
        Assert.Equal("formula", formula.Field);
        Assert.Contains("D2", formula.Message);
    }

    private static BoqCompareItem Item(long id, string no, decimal qty, decimal price, long? source = null, string type = "WORK", int sort = 0) =>
        new(id, source, no, type, null, "Công tác " + no, "M3", qty, price, qty * price, sort);

    [Fact]
    public void Compare_matches_copied_lines_first_then_item_numbers()
    {
        var a = new[] { Item(1, "1", 10, 100, sort: 1), Item(2, "2", 5, 200, sort: 2), Item(3, "3", 1, 50, sort: 3) };
        // B is a new version: line 11 copied from 1 (renumbered "1a", quantity changed), 12 copied from 2 unchanged, 13 new, line 3 dropped
        var b = new[] { Item(11, "1a", 12, 100, source: 1, sort: 1), Item(12, "2", 5, 200, source: 2, sort: 2), Item(13, "4", 2, 10, sort: 3) };
        var rows = BoqSheetService.Compare(a, b);
        Assert.Equal(["CHANGED", "SAME", "ADDED", "REMOVED"], rows.Select(r => r.Status));
        var changed = rows[0];
        Assert.Equal((1L, 11L), (changed.ItemIdA, changed.ItemIdB));
        Assert.Equal(2m, changed.DeltaQuantity);
        Assert.Equal(200m, changed.DeltaAmount);
        Assert.Equal(-50m, rows[3].DeltaAmount);
        Assert.Equal(b.Sum(x => x.Amount) - a.Sum(x => x.Amount), rows.Sum(r => r.DeltaAmount));

        // variants (no lineage): matched by item number
        var c = new[] { Item(21, "1", 10, 110), Item(22, "3", 1, 50) };
        var byNo = BoqSheetService.Compare(a, c);
        Assert.Equal(1, byNo.Count(r => r.Status == "CHANGED"));
        Assert.Equal(1, byNo.Count(r => r.Status == "SAME"));
        Assert.Equal(1, byNo.Count(r => r.Status == "REMOVED"));
    }
}

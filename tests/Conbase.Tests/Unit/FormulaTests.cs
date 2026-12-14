using Conbase.Application.Analytics.Semantic;

namespace Conbase.Tests.Unit;

public class FormulaTests
{
    private static decimal? Eval(string expr, params (string Code, decimal? Value)[] values)
    {
        var map = values.ToDictionary(v => v.Code, v => v.Value);
        return Formula.Evaluate(Formula.Parse(expr), c => map.GetValueOrDefault(c));
    }

    [Theory]
    [InlineData("1 + 2 * 3", 7)]
    [InlineData("(1 + 2) * 3", 9)]
    [InlineData("-2 * -3", 6)]
    [InlineData("10 / 4", 2.5)]
    [InlineData("ROUND(2.345, 2)", 2.35)]
    [InlineData("ROUND(2.5)", 3)]
    [InlineData("ABS(-4)", 4)]
    [InlineData("MIN(3, 1, 2)", 1)]
    [InlineData("MAX(3, 1, 2)", 3)]
    [InlineData("IF(2 > 1, 10, 20)", 10)]
    [InlineData("IF(1 >= 2 OR 1 = 1, 1, 0)", 1)]
    [InlineData("IF(1 < 2 AND NOT 1 <> 1, 5, 6)", 5)]
    [InlineData("PCT(1, 4)", 25)]
    [InlineData("DIVIDE(9, 3)", 3)]
    public void Arithmetic_follows_precedence_and_functions(string expr, double expected) =>
        Assert.Equal((decimal)expected, Eval(expr));

    [Fact]
    public void Decimal_arithmetic_is_exact_for_money()
    {
        Assert.Equal(0.3m, Eval("0.1 + 0.2"));
        Assert.Equal(1_234_567_890.12m, Eval("[AA] - [BB]", ("AA", 1_234_567_890.12m + 0.5m), ("BB", 0.5m)));
    }

    [Fact]
    public void Division_by_zero_and_missing_values_give_null_never_zero_or_an_exception()
    {
        Assert.Null(Eval("[AA] / [BB]", ("AA", 10m), ("BB", 0m)));
        Assert.Null(Eval("DIVIDE([AA], [BB])", ("AA", 10m), ("BB", 0m)));
        Assert.Null(Eval("PCT([AA], [BB])", ("AA", 10m), ("BB", null)));
        Assert.Null(Eval("[AA] + 1", ("AA", null)));
        Assert.Equal(5m, Eval("COALESCE([AA], [BB], 9)", ("AA", null), ("BB", 5m)));
        Assert.Equal(2m, Eval("IF([AA] > 0, 1, 2)", ("AA", null))); // unknown condition → else branch
        Assert.Null(Eval("79228162514264337593543950335 * 10")); // overflow → no value
    }

    [Fact]
    public void References_are_collected_sorted_and_distinct()
    {
        var ast = Formula.Parse("PCT([GROSS_PROFIT], [REVENUE]) + [GROSS_PROFIT]");
        Assert.Equal(["GROSS_PROFIT", "REVENUE"], ast.References);
        Assert.Equal("(PCT([GROSS_PROFIT], [REVENUE]) + [GROSS_PROFIT])", ast.Canonical);
    }

    [Theory]
    [InlineData("", "trống")]
    [InlineData("[AB] +", "kết thúc")]
    [InlineData("(1 + 2", ")")]
    [InlineData("SQRT(4)", "không được hỗ trợ")]
    [InlineData("EXEC(1)", "không được hỗ trợ")]
    [InlineData("1; DROP TABLE t", "không được phép")]
    [InlineData("'abc'", "không được phép")]
    [InlineData("[a_lower]", "không hợp lệ")]
    [InlineData("[AB", "]")]
    [InlineData("IF(1, 2)", "3 tham số")]
    [InlineData("1 2", "Không hiểu")]
    [InlineData("1.2.3", "không hợp lệ")]
    public void Invalid_text_is_rejected_with_a_readable_message(string expr, string expected)
    {
        var e = Assert.Throws<FormulaException>(() => Formula.Parse(expr));
        Assert.Contains(expected, e.Message);
    }

    [Fact]
    public void Size_and_depth_are_limited()
    {
        Assert.Throws<FormulaException>(() => Formula.Parse(new string('1', Formula.MaxLength + 1)));
        var deep = string.Concat(Enumerable.Repeat("ABS(", 40)) + "1" + new string(')', 40);
        Assert.Contains("lồng quá sâu", Assert.Throws<FormulaException>(() => Formula.Parse(deep)).Message);
        var wide = string.Join(" + ", Enumerable.Repeat("[AA]", 110));
        Assert.Contains("quá phức tạp", Assert.Throws<FormulaException>(() => Formula.Parse(wide)).Message);
    }
}

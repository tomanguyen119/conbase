namespace Conbase.Application.Estimates;

/// <summary>One line of a quantity takeoff (diễn giải khối lượng) as entered: dimensions, count, optional formula over them.</summary>
public sealed record TakeoffLineInput(string? Description, string? Formula, decimal? D1, decimal? D2, decimal? D3, decimal? Count, bool IsDeduction,
    string? Floor = null, string? Zone = null, string? SubZone = null, string? ComponentType = null, string? DrawingRef = null, string? Note = null);

/// <summary>A takeoff line error, with the 0-based line index so the screen can point at it.</summary>
public sealed class TakeoffException(int line, string field, string message) : Exception(message)
{
    public int Line { get; } = line;
    public string Field { get; } = field;
}

/// <summary>
/// Quantity takeoff → item quantity (docs/19 §5.2). Pure: no database. The server is the source of truth; web/src/utils/formula.ts gives the same preview.
/// A line's result is its formula over D1, D2, D3, N, or – without formula – the product of the entered values among D1, D2, D3 and N.
/// The result of a line is never negative: a deduction (trừ cửa, trừ lỗ mở…) is a line marked <c>IsDeduction</c>.
/// Item quantity = round(Σ results of normal lines − Σ results of deduction lines, quantity decimals), and must not be negative.
/// </summary>
public static class TakeoffCalculator
{
    public const int MaxLines = 2000;
    private const decimal MaxValue = 9_999_999_999_999m; // decimal(19,6) holds 13 integer digits

    public static decimal LineResult(TakeoffLineInput line, int index = 0)
    {
        foreach (var (name, v) in new[] { ("d1", line.D1), ("d2", line.D2), ("d3", line.D3), ("count", line.Count) })
            if (v is { } x && Math.Abs(x) > MaxValue) throw new TakeoffException(index, name, "Giá trị quá lớn.");
        if (line.Count is < 0) throw new TakeoffException(index, "count", "Số lượng (N) không được âm.");
        decimal result;
        if (!string.IsNullOrWhiteSpace(line.Formula))
        {
            try
            {
                result = FormulaEvaluator.Evaluate(line.Formula, new Dictionary<string, decimal?>
                {
                    ["D1"] = line.D1, ["D2"] = line.D2, ["D3"] = line.D3, ["N"] = line.Count,
                });
            }
            catch (TakeoffFormulaException ex) { throw new TakeoffException(index, "formula", ex.Message); }
        }
        else
        {
            var factors = new[] { line.D1, line.D2, line.D3, line.Count }.Where(v => v is not null).Select(v => v!.Value).ToList();
            if (factors.Count == 0) throw new TakeoffException(index, "d1", "Nhập kích thước (D1, D2, D3), số lượng N hoặc công thức.");
            try { result = factors.Aggregate(1m, (a, b) => a * b); }
            catch (OverflowException) { throw new TakeoffException(index, "d1", "Kết quả quá lớn."); }
        }
        result = Math.Round(result, 6, MidpointRounding.AwayFromZero);
        if (result < 0) throw new TakeoffException(index, "formula", "Kết quả âm – dùng dòng trừ (đánh dấu “Trừ”) thay cho số âm.");
        if (result > MaxValue) throw new TakeoffException(index, "formula", "Kết quả quá lớn.");
        return result;
    }

    /// <summary>Line results and the item quantity rounded to <paramref name="decimals"/> (0–6).</summary>
    public static (IReadOnlyList<decimal> Results, decimal Quantity) Calculate(IReadOnlyList<TakeoffLineInput> lines, int decimals)
    {
        if (decimals is < 0 or > 6) throw new ArgumentOutOfRangeException(nameof(decimals));
        if (lines.Count > MaxLines) throw new TakeoffException(MaxLines, "lines", $"Tối đa {MaxLines:N0} dòng diễn giải cho một công tác.");
        var results = new List<decimal>(lines.Count);
        decimal plus = 0, minus = 0;
        for (var i = 0; i < lines.Count; i++)
        {
            var r = LineResult(lines[i], i);
            results.Add(r);
            if (lines[i].IsDeduction) minus += r; else plus += r;
        }
        var qty = Math.Round(plus - minus, decimals, MidpointRounding.AwayFromZero);
        if (qty < 0) throw new TakeoffException(lines.Count - 1, "isDeduction", "Tổng khối lượng trừ lớn hơn khối lượng cộng – khối lượng công tác bị âm.");
        return (results, qty);
    }
}

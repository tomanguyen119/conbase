using System.Text.RegularExpressions;

namespace Conbase.Application.Estimates;

/// <summary>A component of a unit price analysis as the engine needs it: element, consumption per unit of work and unit price.</summary>
public sealed record ComponentCost(string ComponentType, decimal Consumption, decimal UnitPrice);

/// <summary>Unit cost of a work line by cost element (each rounded to 4 decimals) and its unit price (their sum).</summary>
public sealed record UnitCost(decimal Material, decimal Labor, decimal Equipment)
{
    public decimal UnitPrice => Material + Labor + Equipment;
}

/// <summary>A line of a cost summary template (khoản chi phí): formula over the inputs and earlier lines, optional rate and rounding.</summary>
public sealed record CalcLineDef(string LineCode, string LineName, string Formula, decimal? RatePct, int? RoundDecimals, bool IsVisible = true);

/// <summary>
/// An input variable declared by the company on a template (D4-01), beyond T, VL, NC, M, K: an amount (chi phí thiết bị, quản lý dự án, tư vấn, khác…),
/// a price index (chỉ số giá, for the price-escalation contingency), a percentage or a plain number. Its value is entered when the estimate is
/// calculated; the system holds none. An optional input left empty is 0; a price index is always required (an empty index has no neutral value).
/// </summary>
public sealed record CalcVariableDef(string Code, string Name, string Kind, bool IsRequired);

/// <summary>A calculated cost summary line. <c>RatePct</c> is the rate actually used (template rate or the rate given for this calculation).</summary>
public sealed record CalcLineResult(int SortOrder, string LineCode, string LineName, string Formula, decimal? RatePct, decimal Amount, bool IsVisible);

/// <summary>A template or calculation error. <c>LineCode</c> names the line (null for the template as a whole).</summary>
public sealed class CalcException(string code, string? lineCode, string message) : Exception(message)
{
    public string Code { get; } = code;
    public string? LineCode { get; } = lineCode;
}

/// <summary>
/// The estimating engine of phase 4 (docs/19 §5.6, §5.7). Pure: no database, no rate of its own – every rate comes from the template (filled by the
/// estimator from a verified legal document) or from the calculation input.
/// <para><b>Unit price analysis.</b> For each element E (vật liệu, nhân công, máy): cost E = round4(Σ consumption × unit price × coefficient E) over the
/// components of that element; unit price = VL + NC + M.</para>
/// <para><b>Cost summary.</b> Inputs: T (direct cost = the BOQ total), VL, NC, M (Σ over analysed lines of round4(quantity × unit cost of the element)) and
/// K = T − VL − NC − M (lines priced by hand, not analysed). The template lines are evaluated in order; each line's code becomes a variable for the lines
/// after it, and <c>RATE</c> is the line's rate (in %). A line with <c>RoundDecimals</c> (else the template default) is rounded half away from zero;
/// the compatible template rounds half to even to reproduce the former fixed formula exactly. The last line is the total.</para>
/// </summary>
public static partial class EstimateCalculator
{
    public const int MaxLines = 60;
    public static readonly string[] InputVariables = ["T", "VL", "NC", "M", "K"];
    /// <summary>Kinds of a declared input: AMOUNT (money, ≥ 0, 4 decimals), INDEX (price index, &gt; 0, 6 decimals), PERCENT (0–1000, 4 decimals),
    /// NUMBER (coefficient, ≥ 0, 6 decimals).</summary>
    public static readonly string[] VariableKinds = ["AMOUNT", "INDEX", "PERCENT", "NUMBER"];
    public const int MaxVariables = 30;
    private static readonly string[] Reserved = ["RATE", "PI", "ROUND", "MIN", "MAX", "ABS", "SQRT", "IF", "D1", "D2", "D3", "N"];
    private const decimal MaxAmount = 999_999_999_999_999m;

    [GeneratedRegex("^[A-Z][A-Z0-9_]{0,19}$")]
    private static partial Regex LineCodePattern();

    // ------------------------------------------------------------------ unit price analysis

    /// <summary>Unit cost by element: round4(Σ consumption × price) × coefficient, rounded to 4 decimals half away from zero.</summary>
    public static UnitCost UnitCost(IEnumerable<ComponentCost> components, decimal coefMaterial = 1, decimal coefLabor = 1, decimal coefEquipment = 1)
    {
        if (coefMaterial < 0 || coefLabor < 0 || coefEquipment < 0) throw new CalcException("COEF_INVALID", null, "Hệ số không được âm.");
        decimal vl = 0, nc = 0, m = 0;
        foreach (var c in components)
        {
            if (c.Consumption < 0 || c.UnitPrice < 0) throw new CalcException("COMPONENT_INVALID", null, "Hao phí và đơn giá không được âm.");
            var v = c.Consumption * c.UnitPrice;
            switch (c.ComponentType)
            {
                case "MATERIAL": vl += v; break;
                case "LABOR": nc += v; break;
                case "EQUIPMENT": m += v; break;
                default: throw new CalcException("COMPONENT_INVALID", null, $"Loại hao phí “{c.ComponentType}” không hợp lệ.");
            }
        }
        var cost = new UnitCost(R4(vl * coefMaterial), R4(nc * coefLabor), R4(m * coefEquipment));
        if (cost.UnitPrice > MaxAmount) throw new CalcException("AMOUNT_TOO_LARGE", null, "Đơn giá quá lớn.");
        return cost;
    }

    /// <summary>
    /// D4-01: the consumption including the material wastage declared by the company (consumption × (1 + wastage % / 100)). No wastage (null or 0) gives
    /// back the consumption unchanged – analyses without wastage compute exactly as before.
    /// </summary>
    public static decimal Gross(decimal consumption, decimal? wastagePct) =>
        wastagePct is { } w && w != 0 ? consumption * (1 + w / 100m) : consumption;

    /// <summary>Amount of an element on a line: round4(quantity × unit cost of the element).</summary>
    public static decimal LineElement(decimal quantity, decimal? unitCost) => unitCost is { } u ? R4(quantity * u) : 0m;

    // ------------------------------------------------------------------ cost summary

    /// <summary>Summary inputs from the direct cost and the analysed elements (K = what is not analysed).</summary>
    public static IReadOnlyDictionary<string, decimal> Inputs(decimal direct, decimal material, decimal labor, decimal equipment) =>
        new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase)
        {
            ["T"] = direct, ["VL"] = material, ["NC"] = labor, ["M"] = equipment, ["K"] = direct - material - labor - equipment,
        };

    /// <summary>
    /// Checks a template: 1–60 lines, codes valid and unique, not an input name or a reserved word, formulas readable and referring only to inputs,
    /// earlier lines and RATE. Returns the problems found (empty = valid); the first one is thrown by <see cref="Summarize"/>.
    /// </summary>
    public static IReadOnlyList<CalcException> Validate(IReadOnlyList<CalcLineDef> lines, int? defaultRound = null,
        IReadOnlyList<CalcVariableDef>? variables = null)
    {
        var errors = new List<CalcException>();
        if (lines.Count == 0) errors.Add(new CalcException("TEMPLATE_EMPTY", null, "Mẫu chưa có khoản chi phí nào."));
        if (lines.Count > MaxLines) errors.Add(new CalcException("TEMPLATE_TOO_LONG", null, $"Tối đa {MaxLines} khoản chi phí."));
        if (defaultRound is < 0 or > 6) errors.Add(new CalcException("ROUND_INVALID", null, "Số chữ số làm tròn từ 0 đến 6."));
        var known = new HashSet<string>(InputVariables, StringComparer.OrdinalIgnoreCase);
        var vars = variables ?? [];
        if (vars.Count > MaxVariables) errors.Add(new CalcException("VARIABLES_TOO_MANY", null, $"Tối đa {MaxVariables} biến đầu vào."));
        foreach (var v in vars)
        {
            var code = v.Code ?? "";
            if (!LineCodePattern().IsMatch(code) || code.StartsWith('X'))
                errors.Add(new CalcException("VARIABLE_CODE_INVALID", code,
                    $"Mã biến “{code}”: chữ in hoa, số hoặc “_”, bắt đầu bằng chữ cái (không bắt đầu bằng X), tối đa 20 ký tự."));
            else if (InputVariables.Contains(code, StringComparer.OrdinalIgnoreCase) || Reserved.Contains(code, StringComparer.OrdinalIgnoreCase))
                errors.Add(new CalcException("VARIABLE_CODE_RESERVED", code, $"Mã biến “{code}” trùng tên biến đầu vào chuẩn (T, VL, NC, M, K) hoặc từ dành riêng."));
            else if (known.Contains(code)) errors.Add(new CalcException("VARIABLE_CODE_DUPLICATE", code, $"Mã biến “{code}” bị trùng."));
            if (string.IsNullOrWhiteSpace(v.Name)) errors.Add(new CalcException("VARIABLE_NAME_REQUIRED", code, $"Biến “{code}”: thiếu tên."));
            if (!VariableKinds.Contains(v.Kind ?? ""))
                errors.Add(new CalcException("VARIABLE_KIND_INVALID", code, $"Biến “{code}”: loại giá trị là số tiền, chỉ số giá, tỷ lệ % hoặc hệ số."));
            else if (v.Kind == "INDEX" && !v.IsRequired)
                errors.Add(new CalcException("VARIABLE_INDEX_REQUIRED", code, $"Biến “{code}”: chỉ số giá phải là đầu vào bắt buộc (không có giá trị mặc định)."));
            known.Add(code);
        }
        foreach (var l in lines)
        {
            var code = l.LineCode ?? "";
            if (!LineCodePattern().IsMatch(code) || code.StartsWith('X'))
                errors.Add(new CalcException("LINE_CODE_INVALID", code,
                    $"Mã khoản “{code}”: chữ in hoa, số hoặc “_”, bắt đầu bằng chữ cái (không bắt đầu bằng X), tối đa 20 ký tự."));
            else if (InputVariables.Contains(code) || Reserved.Contains(code))
                errors.Add(new CalcException("LINE_CODE_RESERVED", code, $"Mã khoản “{code}” trùng tên biến đầu vào hoặc từ dành riêng."));
            else if (known.Contains(code))
                errors.Add(new CalcException("LINE_CODE_DUPLICATE", code, $"Mã khoản “{code}” bị trùng."));
            if (string.IsNullOrWhiteSpace(l.LineName)) errors.Add(new CalcException("LINE_NAME_REQUIRED", code, $"Khoản “{code}”: thiếu tên."));
            if (l.RatePct is < 0 or > 1000) errors.Add(new CalcException("RATE_INVALID", code, $"Khoản “{code}”: tỷ lệ từ 0 đến 1000%."));
            if (l.RoundDecimals is < 0 or > 6) errors.Add(new CalcException("ROUND_INVALID", code, $"Khoản “{code}”: làm tròn từ 0 đến 6 chữ số."));
            try
            {
                foreach (var v in FormulaEvaluator.Variables(l.Formula ?? ""))
                    if (v != "RATE" && !known.Contains(v))
                        errors.Add(new CalcException("FORMULA_UNKNOWN_NAME", code,
                            $"Khoản “{code}”: “{v}” chưa được tính trước khoản này (dùng T, VL, NC, M, K, RATE, biến đầu vào của mẫu hoặc mã các khoản phía trên)."));
                if (string.IsNullOrWhiteSpace(l.Formula)) errors.Add(new CalcException("FORMULA_REQUIRED", code, $"Khoản “{code}”: thiếu công thức."));
                else if (l.Formula.Length > FormulaEvaluator.MaxLength)
                    errors.Add(new CalcException("FORMULA_INVALID", code, $"Khoản “{code}”: công thức tối đa {FormulaEvaluator.MaxLength} ký tự."));
                else if (SyntaxError(l.Formula, known) is { } syntax)
                    errors.Add(new CalcException("FORMULA_INVALID", code, $"Khoản “{code}”: {syntax}"));
            }
            catch (TakeoffFormulaException ex) { errors.Add(new CalcException("FORMULA_INVALID", code, $"Khoản “{code}”: {ex.Message}")); }
            known.Add(code);
        }
        return errors;
    }

    /// <summary>
    /// Evaluates the template over <paramref name="inputs"/>. <paramref name="rates"/> (line code → %) overrides template rates for this calculation.
    /// A formula that uses RATE on a line without a rate is an error (RATE_MISSING) – the engine never assumes a rate.
    /// </summary>
    public static IReadOnlyList<CalcLineResult> Summarize(IReadOnlyList<CalcLineDef> lines, IReadOnlyDictionary<string, decimal> inputs,
        IReadOnlyDictionary<string, decimal>? rates = null, int? defaultRound = null, MidpointRounding rounding = MidpointRounding.AwayFromZero,
        IReadOnlyList<CalcVariableDef>? variables = null)
    {
        var problems = Validate(lines, defaultRound, variables);
        if (problems.Count > 0) throw problems[0];
        var rateOf = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        if (rates is not null)
            foreach (var (k, v) in rates)
            {
                if (v is < 0 or > 1000) throw new CalcException("RATE_INVALID", k, $"Khoản “{k}”: tỷ lệ từ 0 đến 1000%.");
                if (!lines.Any(l => string.Equals(l.LineCode, k, StringComparison.OrdinalIgnoreCase)))
                    throw new CalcException("RATE_UNKNOWN_LINE", k, $"Mẫu không có khoản “{k}”.");
                rateOf[k] = v;
            }
        var vars = new Dictionary<string, decimal?>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in InputVariables)
            vars[name] = inputs.TryGetValue(name, out var v) ? v : throw new CalcException("INPUT_MISSING", null, $"Thiếu giá trị đầu vào {name}.");
        foreach (var d in variables ?? [])
            vars[d.Code] = inputs.TryGetValue(d.Code, out var v) ? v
                : d.IsRequired ? throw new CalcException("INPUT_MISSING", d.Code, $"Nhập “{d.Name}” ({d.Code}) – đầu vào bắt buộc của mẫu.") : 0m;
        var result = new List<CalcLineResult>(lines.Count);
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            decimal? rate = rateOf.TryGetValue(l.LineCode, out var given) ? given : l.RatePct;
            var usesRate = FormulaEvaluator.Variables(l.Formula).Contains("RATE");
            if (usesRate && rate is null)
                throw new CalcException("RATE_MISSING", l.LineCode,
                    $"Khoản “{l.LineCode} – {l.LineName}” chưa có tỷ lệ. Nhập tỷ lệ theo văn bản áp dụng cho mẫu hoặc cho lần tính này.");
            vars["RATE"] = rate;
            decimal amount;
            try { amount = FormulaEvaluator.Evaluate(l.Formula, vars); }
            catch (TakeoffFormulaException ex) { throw new CalcException("FORMULA_ERROR", l.LineCode, $"Khoản “{l.LineCode}”: {ex.Message}"); }
            if ((l.RoundDecimals ?? defaultRound) is { } d) amount = Math.Round(amount, d, rounding);
            if (Math.Abs(amount) > MaxAmount) throw new CalcException("AMOUNT_TOO_LARGE", l.LineCode, $"Khoản “{l.LineCode}”: giá trị quá lớn.");
            vars[l.LineCode] = amount;
            result.Add(new CalcLineResult((i + 1) * 10, l.LineCode, l.LineName, l.Formula, usesRate ? rate : l.RatePct, amount, l.IsVisible));
        }
        vars.Remove("RATE");
        return result;
    }

    /// <summary>
    /// Checks the values entered for the declared inputs (D4-01) and returns them by code. Problems are thrown as <see cref="CalcException"/> with the
    /// input's code: unknown code, a required input missing, a value outside its kind's range or with too many decimals. Nothing is assumed.
    /// </summary>
    public static IReadOnlyDictionary<string, decimal> VariableValues(IReadOnlyList<CalcVariableDef> variables, IReadOnlyDictionary<string, decimal>? values)
    {
        var given = values ?? new Dictionary<string, decimal>();
        var byCode = variables.ToDictionary(v => v.Code, StringComparer.OrdinalIgnoreCase);
        foreach (var k in given.Keys)
            if (!byCode.ContainsKey(k)) throw new CalcException("VARIABLE_UNKNOWN", k, $"Mẫu không có biến đầu vào “{k}”.");
        var result = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in variables)
        {
            var hit = given.FirstOrDefault(p => string.Equals(p.Key, d.Code, StringComparison.OrdinalIgnoreCase));
            if (hit.Key is null)
            {
                if (d.IsRequired) throw new CalcException("INPUT_MISSING", d.Code, $"Nhập “{d.Name}” ({d.Code}) – đầu vào bắt buộc của mẫu.");
                continue;
            }
            var v = hit.Value;
            var (ok, message) = d.Kind switch
            {
                "AMOUNT" => (v >= 0 && v <= MaxAmount && v == Math.Round(v, 4), "số tiền ≥ 0, tối đa 4 chữ số thập phân"),
                "INDEX" => (v > 0 && v <= 1000 && v == Math.Round(v, 6), "chỉ số giá > 0, tối đa 6 chữ số thập phân"),
                "PERCENT" => (v >= 0 && v <= 1000 && v == Math.Round(v, 4), "tỷ lệ từ 0 đến 1000%, tối đa 4 chữ số thập phân"),
                _ => (v >= 0 && v <= 1_000_000 && v == Math.Round(v, 6), "hệ số ≥ 0, tối đa 6 chữ số thập phân"),
            };
            if (!ok) throw new CalcException("VARIABLE_VALUE_INVALID", d.Code, $"“{d.Name}” ({d.Code}): {message}.");
            result[d.Code] = v;
        }
        return result;
    }

    // ------------------------------------------------------------------ templates the system offers (no rate)

    /// <summary>Line codes of the compatible template whose rates come from the estimate input (overhead, profit, VAT %).</summary>
    public const string CompatOverhead = "C", CompatProfit = "TL", CompatVat = "GTGT", CompatTotal = "GXD";

    /// <summary>
    /// "Mặc định (tương thích)": reproduces the former fixed formula of an estimate exactly – overhead on T, profit on T + overhead, VAT on the pre-tax
    /// value, total = G × (1 + VAT %) rounded to 4 decimals half to even (the same operations in the same order as <c>EstimateService.EstimateTotal</c>).
    /// It has no rate: the rates are the ones typed on the estimate (the VAT % is used by GTGT and GXD).
    /// </summary>
    public static IReadOnlyList<CalcLineDef> CompatLines() =>
    [
        new("TT", "Chi phí trực tiếp", "T", null, null),
        new(CompatOverhead, "Chi phí chung", "TT * RATE / 100", null, null),
        new(CompatProfit, "Lợi nhuận", "(TT + C) * RATE / 100", null, null),
        new("G", "Giá trị trước thuế", "TT + C + TL", null, null),
        new(CompatVat, "Thuế GTGT", "G * RATE / 100", null, null),
        new(CompatTotal, "Tổng giá trị sau thuế", "G * (1 + RATE / 100)", null, 4),
    ];

    /// <summary>Rates of the compatible template for an estimate's overhead, profit and VAT %.</summary>
    public static IReadOnlyDictionary<string, decimal> CompatRates(decimal overheadPct, decimal profitPct, decimal vatPct) =>
        new Dictionary<string, decimal> { [CompatOverhead] = overheadPct, [CompatProfit] = profitPct, [CompatVat] = vatPct, [CompatTotal] = vatPct };

    /// <summary>
    /// A skeleton for a new template (the usual structure of a construction cost summary). Every rate is empty: the estimator fills them from the legal
    /// document the template follows.
    /// </summary>
    public static IReadOnlyList<CalcLineDef> SkeletonLines() =>
    [
        new("TT", "Chi phí trực tiếp", "VL + NC + M + K", null, null),
        new("C", "Chi phí chung", "TT * RATE / 100", null, null),
        new("TL", "Thu nhập chịu thuế tính trước", "(TT + C) * RATE / 100", null, null),
        new("G", "Chi phí xây dựng trước thuế", "TT + C + TL", null, null),
        new("GTGT", "Thuế giá trị gia tăng", "G * RATE / 100", null, null),
        new("GXD", "Chi phí xây dựng sau thuế", "G + GTGT", null, 0),
    ];

    /// <summary>
    /// Reads the formula once with every name set to a sample value: a syntax error is reported, an error that depends on the values (division by zero,
    /// square root of a negative number, overflow) is not – it can only be judged on real inputs.
    /// </summary>
    private static string? SyntaxError(string formula, IEnumerable<string> names)
    {
        var sample = names.ToDictionary(n => n, _ => (decimal?)1.37m, StringComparer.OrdinalIgnoreCase);
        sample["RATE"] = 1.37m;
        try { FormulaEvaluator.Evaluate(formula, sample); return null; }
        catch (TakeoffFormulaException ex) when (ex.Message.StartsWith("Chia cho 0", StringComparison.Ordinal)
            || ex.Message.StartsWith("Không lấy căn", StringComparison.Ordinal) || ex.Message.StartsWith("Kết quả vượt quá", StringComparison.Ordinal)
            || ex.Message.StartsWith("Không có biến", StringComparison.Ordinal)) { return null; }
        catch (TakeoffFormulaException ex) { return ex.Message; }
    }

    private static decimal R4(decimal v) => Math.Round(v, 4, MidpointRounding.AwayFromZero);
}

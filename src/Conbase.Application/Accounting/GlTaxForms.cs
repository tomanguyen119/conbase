namespace Conbase.Application.Accounting;

public static class TaxForm
{
    public const string Vat = "01/GTGT", CitQuarter = "TNDN_Q", CitYear = "03/TNDN";
    public static readonly string[] All = [Vat, CitQuarter, CitYear];

    public static string Title(string form) => form switch
    {
        Vat => "Tờ khai thuế giá trị gia tăng (mẫu 01/GTGT)",
        CitQuarter => "Bảng tính thuế TNDN tạm nộp quý",
        CitYear => "Bảng tính quyết toán thuế TNDN (theo mẫu 03/TNDN)",
        _ => form,
    };

    /// <summary>Period kinds a form may use: VAT monthly or quarterly, provisional CIT quarterly, CIT finalisation yearly.</summary>
    public static bool KindAllowed(string form, string kind) => form switch
    {
        Vat => kind is "M" or "Q",
        CitQuarter => kind == "Q",
        CitYear => kind == "Y",
        _ => false,
    };

    public static (DateOnly From, DateOnly To) Period(string kind, int year, int no) => kind switch
    {
        "M" => (new DateOnly(year, no, 1), new DateOnly(year, no, 1).AddMonths(1).AddDays(-1)),
        "Q" => (new DateOnly(year, no * 3 - 2, 1), new DateOnly(year, no * 3 - 2, 1).AddMonths(3).AddDays(-1)),
        _ => (new DateOnly(year, 1, 1), new DateOnly(year, 12, 31)),
    };

    /// <summary>
    /// E20: CIT periods follow the company's fiscal year (năm tài chính bắt đầu tháng <paramref name="startMonth"/>): year <paramref name="year"/> is the
    /// fiscal year starting in that calendar year and quarters count from its first month. VAT periods stay calendar months / quarters.
    /// </summary>
    public static (DateOnly From, DateOnly To) Period(string kind, int year, int no, int startMonth)
    {
        if (kind == "M" || startMonth is < 2 or > 12) return Period(kind, year, no);
        var start = new DateOnly(year, startMonth, 1);
        return kind == "Q" ? (start.AddMonths((no - 1) * 3), start.AddMonths(no * 3).AddDays(-1)) : (start, start.AddYears(1).AddDays(-1));
    }

    /// <summary>The label, with the dates when a quarter / year does not follow the calendar (fiscal year not starting in January).</summary>
    public static string PeriodLabel(string kind, int year, int no, DateOnly from, DateOnly to) =>
        kind != "M" && (from, to) != Period(kind, year, no) ? $"{PeriodLabel(kind, year, no)} ({from:dd/MM/yyyy}–{to:dd/MM/yyyy})" : PeriodLabel(kind, year, no);

    public static bool PeriodNoOk(string kind, int no) => kind switch { "M" => no is >= 1 and <= 12, "Q" => no is >= 1 and <= 4, _ => no == 1 };

    public static string PeriodLabel(string kind, int year, int no) => kind switch
    {
        "M" => $"Tháng {no:00}/{year}",
        "Q" => $"Quý {no}/{year}",
        _ => $"Năm {year}",
    };
}

/// <summary>An indicator (chỉ tiêu) of a form: how it is labelled and whether the accountant types it (Manual) or may replace the computed figure (Override).</summary>
public sealed record TaxLineDef(string Code, string Label, int Level, bool Bold = false, bool Manual = false, bool Override = false, string? Formula = null,
    bool IsRate = false, bool Memo = false);

public sealed record TaxLine(string Code, string Label, int Level, bool Bold, bool Editable, bool IsManual, decimal Amount, string? Formula, bool IsRate, bool Memo)
{
    /// <summary>Where the computed figure comes from (shown so the accountant can check it).</summary>
    public string? Source { get; init; }
}

public sealed record TaxComputation(IReadOnlyList<TaxLine> Lines, decimal Payable, decimal CarryForward, IReadOnlyList<(string Code, string Message)> Errors);

/// <summary>Output VAT of the period by rate (from the output VAT register) and input VAT (from the ledger, with the purchase value of each document).</summary>
public sealed record VatSource(decimal Kct, decimal Zero, decimal Value5, decimal Vat5, decimal Value8, decimal Vat8, decimal Value10, decimal Vat10, decimal Kkknt,
    decimal OtherValue, decimal OtherVat, decimal PurchaseValue, decimal InputVat, decimal? CarriedIn);

/// <summary>
/// The figures of the returns, from the source amounts and what the accountant typed. Pure – unit tested.
/// 01/GTGT follows the indicators of the form in TT80/2021 ([21]–[43]); the CIT sheets are calculation aids: since TT80 there is no quarterly CIT
/// return (only the provisional payment), and the 03/TNDN sheet fills the indicators A1–C6 and computes the tax, which the accountant types
/// into HTKK together with the appendices. Line codes are kept as the form's numbers so the figures can be keyed in one by one.
/// </summary>
public static class TaxForms
{
    /// <summary>VAT reduced on a sale at the 8 % rate instead of 10 %: 2 % of the value before VAT (whole đồng).</summary>
    public static decimal Reduction(decimal value) => decimal.Round(value * 0.02m, 0, MidpointRounding.AwayFromZero);

    public const decimal MaxAmount = 999_999_999_999_999m;

    public static readonly TaxLineDef[] VatDefs =
    [
        new("22", "Thuế GTGT còn được khấu trừ kỳ trước chuyển sang", 0, Override: true),
        new("23", "Giá trị của hàng hóa, dịch vụ mua vào", 1, Override: true),
        new("23a", "Trong đó: hàng hóa, dịch vụ nhập khẩu", 2, Manual: true),
        new("24", "Thuế GTGT của hàng hóa, dịch vụ mua vào", 1),
        new("24a", "Trong đó: thuế GTGT hàng hóa, dịch vụ nhập khẩu", 2, Manual: true),
        new("25", "Tổng số thuế GTGT được khấu trừ kỳ này", 1, true, Override: true),
        new("26", "Hàng hóa, dịch vụ bán ra không chịu thuế GTGT", 1),
        new("27", "Hàng hóa, dịch vụ bán ra chịu thuế GTGT – giá trị", 1, true, Formula: "[29]+[30]+[32]+[32a]"),
        new("28", "Hàng hóa, dịch vụ bán ra chịu thuế GTGT – thuế", 1, true, Formula: "[31]+[33]"),
        new("29", "Hàng hóa, dịch vụ bán ra chịu thuế suất 0%", 2),
        new("30", "Hàng hóa, dịch vụ bán ra chịu thuế suất 5% – giá trị", 2),
        new("31", "Hàng hóa, dịch vụ bán ra chịu thuế suất 5% – thuế", 2),
        new("32", "Hàng hóa, dịch vụ bán ra chịu thuế suất 10% – giá trị", 2),
        new("33", "Hàng hóa, dịch vụ bán ra chịu thuế suất 10% – thuế", 2),
        new("32a", "Hàng hóa, dịch vụ bán ra không phải kê khai, tính nộp thuế GTGT", 2),
        new("34", "Tổng doanh thu hàng hóa, dịch vụ bán ra", 1, true, Formula: "[26]+[27]"),
        new("35", "Tổng số thuế GTGT của hàng hóa, dịch vụ bán ra", 1, true, Formula: "[28]"),
        new("36", "Thuế GTGT phát sinh trong kỳ", 0, true, Formula: "[35]-[25]"),
        new("37", "Điều chỉnh giảm thuế GTGT còn được khấu trừ của các kỳ trước", 1, Manual: true),
        new("38", "Điều chỉnh tăng thuế GTGT còn được khấu trừ của các kỳ trước", 1, Manual: true),
        new("39a", "Thuế GTGT đã nộp ở địa phương khác (xây dựng, lắp đặt ngoại tỉnh…) được trừ", 1, Manual: true),
        new("40a", "Thuế GTGT phải nộp của hoạt động sản xuất kinh doanh trong kỳ", 0, true, Formula: "[36]-[22]+[37]-[38]-[39a] nếu ≥ 0"),
        new("40b", "Thuế GTGT mua vào của dự án đầu tư được bù trừ với thuế GTGT phải nộp", 1, Manual: true),
        new("40", "Thuế GTGT còn phải nộp trong kỳ", 0, true, Formula: "[40a]-[40b]"),
        new("41", "Thuế GTGT chưa khấu trừ hết kỳ này", 0, true, Formula: "[36]-[22]+[37]-[38]-[39a] nếu < 0"),
        new("42", "Thuế GTGT đề nghị hoàn", 1, Manual: true),
        new("43", "Thuế GTGT còn được khấu trừ chuyển kỳ sau", 0, true, Formula: "[41]-[42]"),
        new("PL8", "Ghi nhớ: giá trị hàng hóa, dịch vụ bán ra áp dụng thuế suất 8% (đã gồm trong [32])", 1, Memo: true),
        new("PL8G", "Ghi nhớ: số thuế GTGT được giảm (2% giá trị) – kê Phụ lục giảm thuế GTGT", 1, Memo: true),
    ];

    public static readonly TaxLineDef[] CitQuarterDefs =
    [
        new("T1", "Lợi nhuận kế toán trước thuế lũy kế từ đầu năm (B02-DN mã 50)", 0),
        new("T2", "Các khoản điều chỉnh tăng lợi nhuận tính thuế (chi phí không được trừ…)", 1, Manual: true),
        new("T3", "Các khoản điều chỉnh giảm lợi nhuận tính thuế", 1, Manual: true),
        new("T4", "Thu nhập miễn thuế", 1, Manual: true),
        new("T5", "Lỗ các năm trước được chuyển", 1, Manual: true),
        new("T6", "Thu nhập tính thuế lũy kế", 0, true, Formula: "T1+T2-T3-T4-T5 (không âm)"),
        new("T7", "Thuế suất (%)", 1, IsRate: true),
        new("T8", "Thuế TNDN tạm tính lũy kế từ đầu năm", 0, true, Formula: "T6 × T7"),
        new("T9", "Đã tạm nộp các quý trước trong năm", 1, Override: true),
        new("T10", "Số thuế TNDN tạm nộp quý này", 0, true, Formula: "T8-T9 (không âm)"),
    ];

    public static readonly TaxLineDef[] CitYearDefs =
    [
        new("A1", "Tổng lợi nhuận kế toán trước thuế thu nhập doanh nghiệp", 0, true),
        new("B1", "Điều chỉnh tăng tổng lợi nhuận trước thuế TNDN", 0, true, Formula: "B2+B3+B4+B5+B6+B7"),
        new("B2", "Các khoản điều chỉnh tăng doanh thu", 1, Manual: true),
        new("B3", "Chi phí của phần doanh thu điều chỉnh giảm", 1, Manual: true),
        new("B4", "Chi phí không được trừ khi xác định thu nhập chịu thuế", 1, Manual: true),
        new("B5", "Thuế TNDN đã nộp cho phần thu nhập nhận được ở nước ngoài", 1, Manual: true),
        new("B6", "Điều chỉnh tăng lợi nhuận do xác định giá thị trường đối với giao dịch liên kết", 1, Manual: true),
        new("B7", "Các khoản điều chỉnh làm tăng lợi nhuận trước thuế khác", 1, Manual: true),
        new("B8", "Điều chỉnh giảm tổng lợi nhuận trước thuế TNDN", 0, true, Formula: "B9+B10+B11"),
        new("B9", "Giảm trừ các khoản doanh thu đã tính thuế năm trước", 1, Manual: true),
        new("B10", "Chi phí của phần doanh thu điều chỉnh tăng", 1, Manual: true),
        new("B11", "Các khoản điều chỉnh làm giảm lợi nhuận trước thuế khác", 1, Manual: true),
        new("B12", "Tổng thu nhập chịu thuế", 0, true, Formula: "A1+B1-B8"),
        new("B13", "Thu nhập chịu thuế từ hoạt động sản xuất kinh doanh", 1, Formula: "B12-B14"),
        new("B14", "Thu nhập chịu thuế từ hoạt động chuyển nhượng bất động sản", 1, Manual: true),
        new("C1", "Thu nhập chịu thuế", 0, true, Formula: "B13"),
        new("C2", "Thu nhập miễn thuế", 1, Manual: true),
        new("C3", "Chuyển lỗ và bù trừ lãi, lỗ", 1, Formula: "C3a+C3b"),
        new("C3a", "Lỗ từ hoạt động sản xuất kinh doanh được chuyển trong kỳ", 2, Manual: true),
        new("C3b", "Lỗ từ chuyển nhượng bất động sản được bù trừ với lãi của hoạt động sản xuất kinh doanh", 2, Manual: true),
        new("C4", "Thu nhập tính thuế", 0, true, Formula: "C1-C2-C3 (không âm)"),
        new("C5", "Trích lập quỹ khoa học và công nghệ (nếu có)", 1, Manual: true),
        new("C6", "Thu nhập tính thuế sau khi đã trích lập quỹ khoa học và công nghệ", 0, true, Formula: "C4-C5 (không âm)"),
        new("X1", "Thuế suất áp dụng (%)", 1, IsRate: true),
        new("X2", "Thuế TNDN tính theo thuế suất", 0, true, Formula: "C6 × X1"),
        new("X3", "Thuế TNDN được miễn, giảm", 1, Manual: true),
        new("X4", "Thuế TNDN phải nộp của năm", 0, true, Formula: "X2-X3"),
        new("X5", "Thuế TNDN đã tạm nộp trong năm", 1, Override: true),
        new("X6", "Thuế TNDN còn phải nộp", 0, true, Formula: "X4-X5 nếu > 0"),
        new("X7", "Thuế TNDN nộp thừa", 0, Formula: "X5-X4 nếu > 0"),
        new("X8", "Số tạm nộp còn thiếu so với 80% số thuế phải nộp của năm (bị tính tiền chậm nộp)", 1, Formula: "80% × X4 - X5 nếu > 0", Memo: true),
    ];

    public static TaxLineDef[] Defs(string form) => form switch
    {
        TaxForm.Vat => VatDefs,
        TaxForm.CitQuarter => CitQuarterDefs,
        TaxForm.CitYear => CitYearDefs,
        _ => throw new ArgumentOutOfRangeException(nameof(form)),
    };

    /// <summary>Codes the accountant may type for a form (manual indicators and overridable computed ones).</summary>
    public static HashSet<string> Editable(string form) => Defs(form).Where(d => d.Manual || d.Override).Select(d => d.Code).ToHashSet(StringComparer.Ordinal);

    private static decimal Pos(decimal v) => v > 0 ? v : 0;

    private static TaxComputation Build(TaxLineDef[] defs, Dictionary<string, decimal> v, IReadOnlyDictionary<string, decimal> manual,
        IReadOnlyDictionary<string, string> sources, decimal payable, decimal carry, List<(string, string)> errors) =>
        new(defs.Select(d => new TaxLine(d.Code, d.Label, d.Level, d.Bold, d.Manual || d.Override, manual.ContainsKey(d.Code) && (d.Manual || d.Override),
                v.GetValueOrDefault(d.Code), d.Formula, d.IsRate, d.Memo) { Source = sources.GetValueOrDefault(d.Code) }).ToList(),
            payable, carry, errors);

    private static decimal M(IReadOnlyDictionary<string, decimal> manual, string code, decimal computed = 0) =>
        manual.TryGetValue(code, out var x) ? x : computed;

    public static TaxComputation Vat(VatSource s, IReadOnlyDictionary<string, decimal> manual)
    {
        var errors = new List<(string, string)>();
        var v = new Dictionary<string, decimal>(StringComparer.Ordinal)
        {
            ["22"] = M(manual, "22", s.CarriedIn ?? 0),
            ["23"] = M(manual, "23", s.PurchaseValue),
            ["23a"] = M(manual, "23a"),
            ["24"] = s.InputVat,
            ["24a"] = M(manual, "24a"),
        };
        v["25"] = M(manual, "25", v["24"]);
        v["26"] = s.Kct;
        v["29"] = s.Zero;
        v["30"] = s.Value5;
        v["31"] = s.Vat5;
        v["32"] = s.Value10 + s.Value8;
        v["33"] = s.Vat10 + s.Vat8;
        v["32a"] = s.Kkknt;
        v["27"] = v["29"] + v["30"] + v["32"] + v["32a"];
        v["28"] = v["31"] + v["33"];
        v["34"] = v["26"] + v["27"];
        v["35"] = v["28"];
        v["36"] = v["35"] - v["25"];
        v["37"] = M(manual, "37");
        v["38"] = M(manual, "38");
        v["39a"] = M(manual, "39a");
        var x = v["36"] - v["22"] + v["37"] - v["38"] - v["39a"];
        v["40a"] = Pos(x);
        v["40b"] = M(manual, "40b");
        v["40"] = v["40a"] - v["40b"];
        v["41"] = Pos(-x);
        v["42"] = M(manual, "42");
        v["43"] = v["41"] - v["42"];
        v["PL8"] = s.Value8;
        v["PL8G"] = Reduction(s.Value8);

        if (v["23a"] > v["23"]) errors.Add(("23a", "[23a] không lớn hơn [23]."));
        if (v["24a"] > v["24"]) errors.Add(("24a", "[24a] không lớn hơn [24]."));
        if (v["25"] > v["24"]) errors.Add(("25", "Thuế được khấu trừ [25] không lớn hơn thuế mua vào [24]."));
        if (v["40b"] > v["40a"]) errors.Add(("40b", "[40b] không lớn hơn [40a]."));
        if (v["42"] > v["41"]) errors.Add(("42", "Số đề nghị hoàn [42] không lớn hơn số chưa khấu trừ hết [41]."));
        var sources = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["22"] = s.CarriedIn is null ? "Chưa có tờ khai kỳ trước đã chốt – nhập theo [43] tờ khai kỳ trước" : "[43] của tờ khai kỳ trước đã chốt",
            ["23"] = "Giá trị chưa thuế của chứng từ có thuế đầu vào trong sổ cái (bảng kê bên dưới)",
            ["24"] = "Phát sinh Nợ – Có TK thuế GTGT đầu vào trong kỳ (không gồm bút toán kết chuyển)",
            ["26"] = "Bảng kê hóa đơn bán ra – không chịu thuế (KCT)",
            ["29"] = "Bảng kê hóa đơn bán ra – thuế suất 0%",
            ["30"] = "Bảng kê hóa đơn bán ra – 5%", ["31"] = "Bảng kê hóa đơn bán ra – 5%",
            ["32"] = "Bảng kê hóa đơn bán ra – 10% và 8%", ["33"] = "Bảng kê hóa đơn bán ra – 10% và 8%",
            ["32a"] = "Bảng kê hóa đơn bán ra – không kê khai, tính nộp (KKKNT)",
        };
        return Build(VatDefs, v, manual, sources, v["40"], v["43"], errors);
    }

    public static TaxComputation CitQuarter(decimal profitYtd, decimal rate, decimal paidBefore, IReadOnlyDictionary<string, decimal> manual)
    {
        var v = new Dictionary<string, decimal>(StringComparer.Ordinal)
        {
            ["T1"] = profitYtd, ["T2"] = M(manual, "T2"), ["T3"] = M(manual, "T3"), ["T4"] = M(manual, "T4"), ["T5"] = M(manual, "T5"), ["T7"] = rate,
        };
        v["T6"] = Pos(v["T1"] + v["T2"] - v["T3"] - v["T4"] - v["T5"]);
        v["T8"] = decimal.Round(v["T6"] * rate / 100m, 0, MidpointRounding.AwayFromZero);
        v["T9"] = M(manual, "T9", paidBefore);
        v["T10"] = Pos(v["T8"] - v["T9"]);
        var sources = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["T1"] = "Sổ cái: B02-DN mã 50 từ 01/01 đến hết quý",
            ["T9"] = "Tổng T10 của các bảng tính quý trước đã chốt trong năm",
        };
        return Build(CitQuarterDefs, v, manual, sources, v["T10"], 0, []);
    }

    public static TaxComputation CitYear(decimal profit, decimal rate, decimal provisional, IReadOnlyDictionary<string, decimal> manual)
    {
        var errors = new List<(string, string)>();
        var v = new Dictionary<string, decimal>(StringComparer.Ordinal) { ["A1"] = profit, ["X1"] = rate };
        foreach (var c in new[] { "B2", "B3", "B4", "B5", "B6", "B7", "B9", "B10", "B11", "B14", "C2", "C3a", "C3b", "C5", "X3" }) v[c] = M(manual, c);
        v["B1"] = v["B2"] + v["B3"] + v["B4"] + v["B5"] + v["B6"] + v["B7"];
        v["B8"] = v["B9"] + v["B10"] + v["B11"];
        v["B12"] = v["A1"] + v["B1"] - v["B8"];
        v["B13"] = v["B12"] - v["B14"];
        v["C1"] = v["B13"];
        v["C3"] = v["C3a"] + v["C3b"];
        v["C4"] = Pos(v["C1"] - v["C2"] - v["C3"]);
        v["C6"] = Pos(v["C4"] - v["C5"]);
        v["X2"] = decimal.Round(v["C6"] * rate / 100m, 0, MidpointRounding.AwayFromZero);
        v["X4"] = Pos(v["X2"] - v["X3"]);
        v["X5"] = M(manual, "X5", provisional);
        v["X6"] = Pos(v["X4"] - v["X5"]);
        v["X7"] = Pos(v["X5"] - v["X4"]);
        v["X8"] = Pos(decimal.Round(v["X4"] * 0.8m, 0, MidpointRounding.AwayFromZero) - v["X5"]);
        if (v["X3"] > v["X2"]) errors.Add(("X3", "Số thuế miễn, giảm không lớn hơn số thuế tính theo thuế suất."));
        if (v["C3"] > 0 && v["C3"] > Pos(v["C1"] - v["C2"])) errors.Add(("C3a", "Lỗ chuyển chỉ được trừ tối đa bằng thu nhập chịu thuế còn lại (C1 − C2)."));
        if (v["C5"] > v["C4"]) errors.Add(("C5", "Trích quỹ khoa học và công nghệ không lớn hơn thu nhập tính thuế."));
        var sources = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["A1"] = "Sổ cái: B02-DN mã 50 của năm",
            ["X5"] = "Tổng T10 của các bảng tính tạm nộp quý đã chốt trong năm",
        };
        return Build(CitYearDefs, v, manual, sources, v["X6"], v["X7"], errors);
    }
}

/// <summary>One finalized 03/TNDN of an earlier year: taxable income (C1), exempt income (C2) and the loss carried into it (C3a).</summary>
public sealed record CitYearResult(int Year, decimal C1, decimal C2, decimal C3a);

/// <summary>A loss of an earlier year still available to carry forward.</summary>
public sealed record CitLossLeft(int LossYear, decimal Amount);

/// <summary>
/// E22: losses that can still be carried into <c>year</c> (chuyển lỗ – Luật Thuế TNDN: tối đa 5 năm liên tục kể từ năm sau năm phát sinh lỗ), from the
/// finalized annual returns: a year's loss is −(C1 − C2) when negative; the C3a of each later year uses the oldest loss first; a loss older than 5 years
/// lapses. A suggestion for the accountant only – flagged for confirmation by the chief accountant.
/// </summary>
public static class CitLossCarry
{
    public const int MaxYears = 5;

    public static IReadOnlyList<CitLossLeft> Available(int year, IEnumerable<CitYearResult> prior)
    {
        var queue = new List<(int Year, decimal Left)>();
        foreach (var r in prior.Where(r => r.Year < year).OrderBy(r => r.Year))
        {
            queue.RemoveAll(q => r.Year - q.Year > MaxYears);
            var used = r.C3a;
            for (var i = 0; i < queue.Count && used > 0; i++)
            {
                var take = Math.Min(queue[i].Left, used);
                queue[i] = (queue[i].Year, queue[i].Left - take);
                used -= take;
            }
            queue.RemoveAll(q => q.Left <= 0);
            var income = r.C1 - r.C2;
            if (income < 0) queue.Add((r.Year, -income));
        }
        return queue.Where(q => year - q.Year <= MaxYears && q.Left > 0).Select(q => new CitLossLeft(q.Year, q.Left)).ToList();
    }
}

/// <summary>An indicator whose figure changed between the return already filed and the supplementary one (bản giải trình khai bổ sung 01/KHBS).</summary>
public sealed record TaxAmendmentLine(string Code, string Label, decimal Declared, decimal Adjusted, decimal Difference);

/// <summary>
/// What a supplementary return changes against the last finalized one: the indicators that differ, the tax payable increase / decrease, the
/// carry-forward change and an estimate of the late-payment interest on the increase (0.03 % a day from the day after the filing deadline).
/// </summary>
public sealed record TaxAmendment(long PreviousId, int PreviousSupplementNo, IReadOnlyList<TaxAmendmentLine> Lines, decimal PayableIncrease, decimal PayableDecrease,
    decimal CarryForwardChange, DateOnly? Deadline, DateOnly InterestUntil, int LateDays, decimal LateInterestEstimate, string Note);

/// <summary>A sales invoice line at the reduced 8 % rate (Phụ lục giảm thuế GTGT): value before VAT and the VAT reduced (20 % of the 10 % rate).</summary>
public sealed record TaxReliefRow(long InvoiceId, string? InvoiceSeries, string? InvoiceNo, DateOnly InvoiceDate, string? PartnerName, string Description,
    decimal Amount, decimal VatAmount)
{
    public decimal Reduced => TaxForms.Reduction(Amount);
}

public static class TaxAmendments
{
    /// <summary>Late-payment interest rate per day (Luật Quản lý thuế 2019, Điều 59) – an estimate: the accountant checks the rule in force.</summary>
    public const decimal DailyRate = 0.0003m;

    /// <summary>Filing / payment deadline of a period (moved to the next Monday when it falls on a weekend; public holidays not handled).</summary>
    public static DateOnly? Deadline(string form, string kind, DateOnly periodTo)
    {
        var next = periodTo.AddDays(1);
        DateOnly? d = form switch
        {
            TaxForm.Vat when kind == "M" => new DateOnly(next.Year, next.Month, 20),
            TaxForm.Vat => new DateOnly(next.Year, next.Month, DateTime.DaysInMonth(next.Year, next.Month)),
            TaxForm.CitQuarter => new DateOnly(next.Year, next.Month, 30),
            TaxForm.CitYear => new DateOnly(next.AddMonths(2).Year, next.AddMonths(2).Month, DateTime.DaysInMonth(next.AddMonths(2).Year, next.AddMonths(2).Month)),
            _ => null,
        };
        if (d is not { } x) return null;
        while (x.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) x = x.AddDays(1);
        return x;
    }

    public static TaxAmendment Build(string form, string kind, DateOnly periodTo, long previousId, int previousNo, IReadOnlyList<TaxLine> declared,
        IReadOnlyList<TaxLine> adjusted, decimal prevPayable, decimal prevCarry, decimal payable, decimal carry, DateOnly until)
    {
        var before = declared.Where(l => !l.IsRate && !l.Memo).ToDictionary(l => l.Code, l => l.Amount, StringComparer.Ordinal);
        var lines = adjusted.Where(l => !l.IsRate && !l.Memo)
            .Select(l => new TaxAmendmentLine(l.Code, l.Label, before.GetValueOrDefault(l.Code), l.Amount, l.Amount - before.GetValueOrDefault(l.Code)))
            .Where(l => l.Difference != 0).ToList();
        var increase = Math.Max(0, payable - prevPayable);
        var decrease = Math.Max(0, prevPayable - payable);
        var deadline = Deadline(form, kind, periodTo);
        var days = deadline is { } d && until > d ? until.DayNumber - d.DayNumber : 0;
        // The quarterly CIT is a provisional payment: interest on it is settled with the annual 03/TNDN (80 % rule), not per quarter.
        var interest = form == TaxForm.CitQuarter ? 0 : decimal.Round(increase * DailyRate * days, 0, MidpointRounding.AwayFromZero);
        var note = form == TaxForm.CitQuarter
            ? "Thuế TNDN tạm nộp quý: tiền chậm nộp xác định khi quyết toán năm (số tạm nộp 4 quý thấp hơn 80% số phải nộp)."
            : $"Ước tính tiền chậm nộp = số thuế tăng × 0,03%/ngày × số ngày từ sau hạn nộp ({deadline:dd/MM/yyyy}) đến {until:dd/MM/yyyy}. "
              + "Kế toán kiểm tra lại theo quy định hiện hành (ngày nghỉ lễ, số đã nộp, thời điểm nộp thực tế) trước khi kê khai 01/KHBS.";
        return new TaxAmendment(previousId, previousNo, lines, increase, decrease, carry - prevCarry, deadline, until, days, interest, note);
    }
}

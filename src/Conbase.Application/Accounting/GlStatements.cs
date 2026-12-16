using System.Globalization;

namespace Conbase.Application.Accounting;

public sealed record GlStatementLine(string Code, string Name, int Level, bool Bold, decimal Current, decimal Previous)
{
    /// <summary>Ledger accounts that make up a detail line (how the figure is taken), for the accountant to check.</summary>
    public string? Source { get; init; }
}

public sealed record GlStatementCheck(string Label, bool Ok, string Detail);

public sealed record GlStatement(string Form, string Title, DateOnly? From, DateOnly To, DateOnly? PreviousFrom, DateOnly PreviousTo, string CurrentLabel,
    string PreviousLabel, IReadOnlyList<GlStatementLine> Lines, IReadOnlyList<GlStatementCheck> Checks, IReadOnlyList<string> Warnings, string Basis)
{
    public string CompanyName { get; init; } = "";
    public string? TaxCode { get; init; }
    public string? Address { get; init; }
}

/// <summary>Debit and credit of an account over a period (closing entries excluded for the income statement).</summary>
public sealed record GlTurnover(long AccountId, string Code, decimal Debit, decimal Credit);

/// <summary>A line of a journal entry that moves cash, with the other lines of the same entry (for the direct cash flow statement).</summary>
/// <summary>A line of an entry that moves cash. Fx: the entry is the period-end revaluation (its cash change is B03 line 61, not a flow).</summary>
public sealed record GlEntryLine(long EntryId, string Code, decimal Debit, decimal Credit, bool Fx = false);

/// <summary>
/// Financial statements from the ledger (B01-DN tình hình tài chính, B02-DN kết quả hoạt động kinh doanh, B03-DN lưu chuyển tiền tệ – phương pháp
/// trực tiếp). The line codes (mã số) follow the B0x-DN layout; which accounts feed each line is the table below – shown on every line
/// (<see cref="GlStatementLine.Source"/>) so the chief accountant can check it against the TT99/2025 form before filing.
/// Pure: no I/O, unit tested.
/// </summary>
public static class GlStatements
{
    public const string Basis =
        "Lập từ sổ cái Conbase theo bố cục mã số mẫu B01/B02/B03-DN; cách lấy số liệu từng chỉ tiêu ghi ở cột “Tài khoản”. Kế toán trưởng đối chiếu với mẫu "
        + "và hướng dẫn của Thông tư 99/2025/TT-BTC trước khi ký, nộp. Số dư xếp vào chỉ tiêu ngắn hạn; phần dài hạn do kế toán phân loại lại theo từng ngày lập (B01-DN).";

    /// <summary>Short-term line → its long-term line (phân loại dài hạn, gl.StatementReclass).</summary>
    public static readonly IReadOnlyDictionary<string, string> LongTermOf = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["131"] = "211", ["132"] = "212", ["135"] = "215", ["136"] = "216", ["141"] = "241", ["151"] = "261",
        ["311"] = "331", ["312"] = "332", ["315"] = "333", ["318"] = "336", ["319"] = "337", ["320"] = "338", ["321"] = "342",
    };

    private sealed record Def(string Code, string Name, int Level, string? Formula = null, bool Bold = false);

    /// <summary>Where a balance goes: the debit balance of a unit to <paramref name="Dr"/>, the credit balance to <paramref name="Cr"/>.</summary>
    private sealed record Rule(string Prefix, string Dr, string Cr, bool ByPartner = false, string[]? Except = null);

    private static int Num(string code) => int.Parse(new string(code.TakeWhile(char.IsDigit).ToArray()), CultureInfo.InvariantCulture);

    // ------------------------------------------------------------------ B01-DN

    private static readonly Def[] B01Lines =
    [
        new("100", "A. TÀI SẢN NGẮN HẠN", 0, "110+120+130+140+150", true),
        new("110", "I. Tiền và các khoản tương đương tiền", 1, "111+112", true),
        new("111", "1. Tiền", 2), new("112", "2. Các khoản tương đương tiền", 2),
        new("120", "II. Đầu tư tài chính ngắn hạn", 1, "121+122+123", true),
        new("121", "1. Chứng khoán kinh doanh", 2), new("122", "2. Dự phòng giảm giá chứng khoán kinh doanh (*)", 2),
        new("123", "3. Đầu tư nắm giữ đến ngày đáo hạn", 2),
        new("130", "III. Các khoản phải thu ngắn hạn", 1, "131+132+133+134+135+136+137+139", true),
        new("131", "1. Phải thu ngắn hạn của khách hàng", 2), new("132", "2. Trả trước cho người bán ngắn hạn", 2),
        new("133", "3. Phải thu nội bộ ngắn hạn", 2), new("134", "4. Phải thu theo tiến độ kế hoạch hợp đồng xây dựng", 2),
        new("135", "5. Phải thu về cho vay ngắn hạn", 2), new("136", "6. Phải thu ngắn hạn khác", 2),
        new("137", "7. Dự phòng phải thu ngắn hạn khó đòi (*)", 2), new("139", "8. Tài sản thiếu chờ xử lý", 2),
        new("140", "IV. Hàng tồn kho", 1, "141+149", true),
        new("141", "1. Hàng tồn kho", 2), new("149", "2. Dự phòng giảm giá hàng tồn kho (*)", 2),
        new("150", "V. Tài sản ngắn hạn khác", 1, "151+152+153+154+155", true),
        new("151", "1. Chi phí trả trước ngắn hạn", 2), new("152", "2. Thuế GTGT được khấu trừ", 2),
        new("153", "3. Thuế và các khoản khác phải thu Nhà nước", 2), new("154", "4. Giao dịch mua bán lại trái phiếu Chính phủ", 2),
        new("155", "5. Tài sản ngắn hạn khác", 2),
        new("200", "B. TÀI SẢN DÀI HẠN", 0, "210+220+230+240+250+260", true),
        new("210", "I. Các khoản phải thu dài hạn", 1, "211+212+215+216", true),
        new("211", "1. Phải thu dài hạn của khách hàng", 2), new("212", "2. Trả trước cho người bán dài hạn", 2),
        new("215", "3. Phải thu về cho vay dài hạn", 2), new("216", "4. Phải thu dài hạn khác", 2),
        new("220", "II. Tài sản cố định", 1, "221+224+227", true),
        new("221", "1. Tài sản cố định hữu hình", 2, "222+223", true),
        new("222", "- Nguyên giá", 3), new("223", "- Giá trị hao mòn lũy kế (*)", 3),
        new("224", "2. Tài sản cố định thuê tài chính", 2, "225+226", true),
        new("225", "- Nguyên giá", 3), new("226", "- Giá trị hao mòn lũy kế (*)", 3),
        new("227", "3. Tài sản cố định vô hình", 2, "228+229", true),
        new("228", "- Nguyên giá", 3), new("229", "- Giá trị hao mòn lũy kế (*)", 3),
        new("230", "III. Bất động sản đầu tư", 1, "231+232", true),
        new("231", "- Nguyên giá", 3), new("232", "- Giá trị hao mòn lũy kế (*)", 3),
        new("240", "IV. Tài sản dở dang dài hạn", 1, "241+242", true),
        new("241", "1. Chi phí sản xuất, kinh doanh dở dang dài hạn", 2), new("242", "2. Chi phí xây dựng cơ bản dở dang", 2),
        new("250", "V. Đầu tư tài chính dài hạn", 1, "251+252+253+254+255", true),
        new("251", "1. Đầu tư vào công ty con", 2), new("252", "2. Đầu tư vào công ty liên doanh, liên kết", 2),
        new("253", "3. Đầu tư góp vốn vào đơn vị khác", 2), new("254", "4. Dự phòng đầu tư tài chính dài hạn (*)", 2),
        new("255", "5. Đầu tư nắm giữ đến ngày đáo hạn", 2),
        new("260", "VI. Tài sản dài hạn khác", 1, "261+262+268", true),
        new("261", "1. Chi phí trả trước dài hạn", 2), new("262", "2. Tài sản thuế thu nhập hoãn lại", 2), new("268", "3. Tài sản dài hạn khác", 2),
        new("270", "TỔNG CỘNG TÀI SẢN", 0, "100+200", true),
        new("300", "C. NỢ PHẢI TRẢ", 0, "310+330", true),
        new("310", "I. Nợ ngắn hạn", 1, "311+312+313+314+315+316+317+318+319+320+321+322+323+324", true),
        new("311", "1. Phải trả người bán ngắn hạn", 2), new("312", "2. Người mua trả tiền trước ngắn hạn", 2),
        new("313", "3. Thuế và các khoản phải nộp Nhà nước", 2), new("314", "4. Phải trả người lao động", 2),
        new("315", "5. Chi phí phải trả ngắn hạn", 2), new("316", "6. Phải trả nội bộ ngắn hạn", 2),
        new("317", "7. Phải trả theo tiến độ kế hoạch hợp đồng xây dựng", 2), new("318", "8. Doanh thu chưa thực hiện ngắn hạn", 2),
        new("319", "9. Phải trả ngắn hạn khác", 2), new("320", "10. Vay và nợ thuê tài chính ngắn hạn", 2),
        new("321", "11. Dự phòng phải trả ngắn hạn", 2), new("322", "12. Quỹ khen thưởng, phúc lợi", 2),
        new("323", "13. Quỹ bình ổn giá", 2), new("324", "14. Giao dịch mua bán lại trái phiếu Chính phủ", 2),
        new("330", "II. Nợ dài hạn", 1, "331+332+333+336+337+338+341+342", true),
        new("331", "1. Phải trả người bán dài hạn", 2), new("332", "2. Người mua trả tiền trước dài hạn", 2),
        new("333", "3. Chi phí phải trả dài hạn", 2), new("336", "4. Doanh thu chưa thực hiện dài hạn", 2),
        new("337", "5. Phải trả dài hạn khác", 2), new("338", "6. Vay và nợ thuê tài chính dài hạn", 2),
        new("341", "7. Thuế thu nhập hoãn lại phải trả", 2), new("342", "8. Dự phòng phải trả dài hạn", 2),
        new("400", "D. VỐN CHỦ SỞ HỮU", 0, "410+430", true),
        new("410", "I. Vốn chủ sở hữu", 1, "411+412+413+414+415+416+417+418+419+420+421+422", true),
        new("411", "1. Vốn góp của chủ sở hữu", 2), new("412", "2. Thặng dư vốn cổ phần", 2),
        new("413", "3. Quyền chọn chuyển đổi trái phiếu", 2), new("414", "4. Vốn khác của chủ sở hữu", 2),
        new("415", "5. Cổ phiếu quỹ (*)", 2), new("416", "6. Chênh lệch đánh giá lại tài sản", 2),
        new("417", "7. Chênh lệch tỷ giá hối đoái", 2), new("418", "8. Quỹ đầu tư phát triển", 2),
        new("419", "9. Quỹ hỗ trợ sắp xếp doanh nghiệp", 2), new("420", "10. Quỹ khác thuộc vốn chủ sở hữu", 2),
        new("421", "11. Lợi nhuận sau thuế chưa phân phối", 2, "421a+421b", true),
        new("421a", "- LNST chưa phân phối lũy kế đến cuối kỳ trước", 3), new("421b", "- LNST chưa phân phối kỳ này", 3),
        new("422", "12. Nguồn vốn đầu tư XDCB", 2),
        new("430", "II. Nguồn kinh phí và quỹ khác", 1, "431+432", true),
        new("431", "1. Nguồn kinh phí", 2), new("432", "2. Nguồn kinh phí đã hình thành TSCĐ", 2),
        new("440", "TỔNG CỘNG NGUỒN VỐN", 0, "300+400", true),
    ];

    /// <summary>Longest matching prefix wins. Classes 5–9 (results not closed yet) go to 421b so the statement balances before closing.</summary>
    private static readonly Rule[] B01Rules =
    [
        new("111", "111", "111"), new("112", "111", "111"), new("113", "111", "111"),
        new("1281", "112", "112"), new("128", "123", "123"), new("1283", "135", "135"),
        new("121", "121", "121"), new("2291", "122", "122"),
        new("131", "131", "312", ByPartner: true), new("331", "132", "311", ByPartner: true),
        new("136", "133", "316"), new("336", "133", "316"),
        new("337", "134", "317"),
        new("138", "136", "319"), new("1381", "139", "319"), new("141", "136", "319"), new("244", "136", "319"),
        new("334", "136", "314"), new("338", "136", "319"), new("3387", "136", "318"),
        new("2293", "137", "137"),
        new("151", "141", "141"), new("152", "141", "141"), new("153", "141", "141"), new("154", "141", "141"), new("155", "141", "141"),
        new("156", "141", "141"), new("157", "141", "141"), new("158", "141", "141"), new("2294", "149", "149"),
        new("242", "151", "151"), new("133", "152", "152"), new("333", "153", "313"), new("171", "154", "324"), new("2288", "155", "155"),
        new("211", "222", "222"), new("2141", "223", "223"), new("212", "225", "225"), new("2142", "226", "226"),
        new("213", "228", "228"), new("2143", "229", "229"), new("217", "231", "231"), new("2147", "232", "232"),
        new("241", "242", "242"), new("221", "251", "251"), new("222", "252", "252"), new("2281", "253", "253"), new("2292", "254", "254"),
        new("243", "262", "262"), new("214", "223", "223"),
        new("335", "136", "315"), new("341", "136", "320"), new("343", "136", "338"), new("347", "341", "341"), new("352", "342", "321"),
        new("353", "322", "322"), new("356", "322", "322"), new("357", "323", "323"),
        new("411", "411", "411"), new("4112", "412", "412"), new("4113", "413", "413"), new("4118", "414", "414"), new("419", "415", "415"),
        new("412", "416", "416"), new("413", "417", "417"), new("414", "418", "418"), new("417", "419", "419"), new("418", "420", "420"),
        new("421", "421b", "421b"), new("4211", "421a", "421a"), new("4212", "421b", "421b"), new("441", "422", "422"),
        new("461", "431", "431"), new("161", "431", "431"), new("466", "432", "432"),
        new("5", "421b", "421b"), new("6", "421b", "421b"), new("7", "421b", "421b"), new("8", "421b", "421b"), new("9", "421b", "421b"),
    ];

    /// <summary>Line names of B01 (for the reclassification screen).</summary>
    public static string B01Name(string code) => B01Lines.FirstOrDefault(d => d.Code == code)?.Name ?? code;

    private static Rule? RuleFor(Rule[] rules, string code) =>
        rules.Where(r => code.StartsWith(r.Prefix, StringComparison.Ordinal)).OrderByDescending(r => r.Prefix.Length).FirstOrDefault();

    /// <summary>Line values of B01 from balances; also the accounts with a balance no rule takes (must be empty for 270 = 440).</summary>
    public static (Dictionary<string, decimal> Values, List<string> Unmapped) B01Values(IReadOnlyList<GlUnit> units)
    {
        var values = new Dictionary<string, decimal>(StringComparer.Ordinal);
        var unmapped = new List<string>();
        foreach (var g in units.GroupBy(u => u.Code))
        {
            var rule = RuleFor(B01Rules, g.Key);
            if (rule is null)
            {
                if (g.Sum(u => u.Net) != 0) unmapped.Add(g.Key);
                continue;
            }
            // Two-sided accounts are split by partner (chi tiết theo đối tượng); others by the account itself.
            var nets = rule.ByPartner ? g.GroupBy(u => u.PartnerId).Select(x => x.Sum(u => u.Net)) : [g.Sum(u => u.Net)];
            foreach (var n in nets.Where(n => n != 0))
            {
                var line = n > 0 ? rule.Dr : rule.Cr;
                values[line] = values.GetValueOrDefault(line) + (Num(line) < 300 ? n : -n);
            }
        }
        return (values, unmapped);
    }

    /// <summary>
    /// Moves the long-term part of short-term lines (amount per short-term line code) to the long-term line. Never more than the short-term figure:
    /// a larger amount (the balance went down after it was entered) is capped and reported.
    /// </summary>
    public static List<string> ApplyReclass(Dictionary<string, decimal> values, IReadOnlyDictionary<string, decimal>? reclass, string label)
    {
        var notes = new List<string>();
        if (reclass is null) return notes;
        foreach (var (line, amount) in reclass.OrderBy(r => r.Key, StringComparer.Ordinal))
        {
            if (!LongTermOf.TryGetValue(line, out var target) || amount <= 0) continue;
            var available = Math.Max(0, values.GetValueOrDefault(line));
            var moved = Math.Min(amount, available);
            if (moved < amount)
                notes.Add($"Phần dài hạn đã phân loại của chỉ tiêu {line} ({label}) lớn hơn số dư hiện có: chỉ chuyển {moved:N0} – kiểm tra lại phân loại dài hạn.");
            if (moved == 0) continue;
            values[line] = values.GetValueOrDefault(line) - moved;
            values[target] = values.GetValueOrDefault(target) + moved;
        }
        return notes;
    }

    public static GlStatement B01(DateOnly asOf, DateOnly previousAsOf, IReadOnlyList<GlUnit> current, IReadOnlyList<GlUnit> previous,
        IReadOnlyDictionary<string, decimal>? reclassCurrent = null, IReadOnlyDictionary<string, decimal>? reclassPrevious = null)
    {
        var (cur, unmappedCur) = B01Values(current);
        var (prev, unmappedPrev) = B01Values(previous);
        var warnings = ApplyReclass(cur, reclassCurrent, "số cuối kỳ");
        warnings.AddRange(ApplyReclass(prev, reclassPrevious, "số đầu năm"));
        var lines = Compose(B01Lines, cur, prev, code => LongTermOf.FirstOrDefault(kv => kv.Value == code).Key is { } shortLine
            ? (Sources(B01Rules, code) is { Length: > 0 } own ? own + ", " : "") + $"phần dài hạn của chỉ tiêu {shortLine} do kế toán phân loại"
            : Sources(B01Rules, code));
        var get = lines.ToDictionary(l => l.Code);
        foreach (var c in unmappedCur.Concat(unmappedPrev).Distinct().OrderBy(c => c, StringComparer.Ordinal))
            warnings.Add($"Tài khoản {c} có số dư nhưng chưa thuộc chỉ tiêu nào – bổ sung tài khoản vào bảng ánh xạ trước khi nộp.");
        if (current.Any(u => (u.Code[0] is '5' or '6' or '7' or '8' or '9') && u.Net != 0))
            warnings.Add("Còn số dư tài khoản doanh thu / chi phí chưa kết chuyển: đã tạm đưa vào chỉ tiêu 421b. Thực hiện kết chuyển cuối kỳ trước khi lập báo cáo chính thức.");
        var checks = new List<GlStatementCheck>
        {
            Check("Tổng tài sản (270) = Tổng nguồn vốn (440) – cuối kỳ", get["270"].Current, get["440"].Current),
            Check("Tổng tài sản (270) = Tổng nguồn vốn (440) – đầu năm", get["270"].Previous, get["440"].Previous),
        };
        return new GlStatement("B01-DN", "BÁO CÁO TÌNH HÌNH TÀI CHÍNH", null, asOf, null, previousAsOf, "Số cuối kỳ", "Số đầu năm", lines, checks, warnings, Basis);
    }

    private static string Sources(Rule[] rules, string line)
    {
        var parts = new List<string>();
        foreach (var r in rules.Where(r => r.Prefix.Length >= 3))
        {
            if (r.Dr == line && r.Cr == line) parts.Add(r.Prefix);
            else if (r.Dr == line) parts.Add($"Dư Nợ {r.Prefix}" + (r.ByPartner ? " (chi tiết)" : ""));
            else if (r.Cr == line) parts.Add($"Dư Có {r.Prefix}" + (r.ByPartner ? " (chi tiết)" : ""));
        }
        if (line == "421b") parts.Add("loại 5–9 chưa kết chuyển");
        return string.Join(", ", parts);
    }

    // ------------------------------------------------------------------ B02-DN

    private static readonly Def[] B02Lines =
    [
        new("01", "1. Doanh thu bán hàng và cung cấp dịch vụ", 0), new("02", "2. Các khoản giảm trừ doanh thu", 0),
        new("10", "3. Doanh thu thuần về bán hàng và cung cấp dịch vụ (10 = 01 - 02)", 0, "01-02", true),
        new("11", "4. Giá vốn hàng bán", 0),
        new("20", "5. Lợi nhuận gộp về bán hàng và cung cấp dịch vụ (20 = 10 - 11)", 0, "10-11", true),
        new("21", "6. Doanh thu hoạt động tài chính", 0), new("22", "7. Chi phí tài chính", 0),
        new("23", "- Trong đó: Chi phí lãi vay", 1), new("25", "8. Chi phí bán hàng", 0), new("26", "9. Chi phí quản lý doanh nghiệp", 0),
        new("30", "10. Lợi nhuận thuần từ hoạt động kinh doanh {30 = 20 + (21 - 22) - (25 + 26)}", 0, "20+21-22-25-26", true),
        new("31", "11. Thu nhập khác", 0), new("32", "12. Chi phí khác", 0),
        new("40", "13. Lợi nhuận khác (40 = 31 - 32)", 0, "31-32", true),
        new("50", "14. Tổng lợi nhuận kế toán trước thuế (50 = 30 + 40)", 0, "30+40", true),
        new("51", "15. Chi phí thuế TNDN hiện hành", 0), new("52", "16. Chi phí thuế TNDN hoãn lại", 0),
        new("60", "17. Lợi nhuận sau thuế thu nhập doanh nghiệp (60 = 50 - 51 - 52)", 0, "50-51-52", true),
    ];

    /// <summary>(line, prefix, credit-nature): credit-nature lines take credit − debit, the others debit − credit.</summary>
    private static readonly (string Line, string Prefix, bool Credit)[] B02Rules =
    [
        ("01", "511", true), ("02", "521", false), ("11", "632", false), ("21", "515", true), ("22", "635", false), ("25", "641", false),
        ("26", "642", false), ("31", "711", true), ("32", "811", false), ("51", "8211", false), ("52", "8212", false),
    ];

    public static (Dictionary<string, decimal> Values, List<string> Unmapped) B02Values(IReadOnlyList<GlTurnover> turnover)
    {
        var values = new Dictionary<string, decimal>(StringComparer.Ordinal);
        var unmapped = new List<string>();
        foreach (var g in turnover.GroupBy(t => t.Code))
        {
            var rule = B02Rules.Where(r => g.Key.StartsWith(r.Prefix, StringComparison.Ordinal)).OrderByDescending(r => r.Prefix.Length).FirstOrDefault();
            var dr = g.Sum(t => t.Debit);
            var cr = g.Sum(t => t.Credit);
            if (rule.Line is null)
            {
                if (GlClosingRules.IsResult(g.Key) && dr != cr) unmapped.Add(g.Key);
                continue;
            }
            values[rule.Line] = values.GetValueOrDefault(rule.Line) + (rule.Credit ? cr - dr : dr - cr);
        }
        return (values, unmapped);
    }

    /// <summary>Line 23 (of which: interest): debit − credit of the account mapped to <see cref="GlRoles.InterestExpense"/> (a detail account of 635).</summary>
    public static decimal Interest(IReadOnlyList<GlTurnover> turnover, string interestCode) =>
        turnover.Where(t => t.Code.StartsWith(interestCode, StringComparison.Ordinal)).Sum(t => t.Debit - t.Credit);

    public static GlStatement B02(DateOnly from, DateOnly to, DateOnly prevFrom, DateOnly prevTo, IReadOnlyList<GlTurnover> current, IReadOnlyList<GlTurnover> previous,
        string? interestCode = null)
    {
        var (cur, u1) = B02Values(current);
        var (prev, u2) = B02Values(previous);
        var interestOk = interestCode is not null && interestCode.StartsWith("635", StringComparison.Ordinal);
        if (interestOk)
        {
            cur["23"] = Interest(current, interestCode!);
            prev["23"] = Interest(previous, interestCode!);
        }
        var lines = Compose(B02Lines, cur, prev, code => code == "23"
            ? (interestOk ? $"PS Nợ − Có {interestCode} (tài khoản gán cho chi phí lãi vay)" : null)
            : string.Join(", ", B02Rules.Where(r => r.Line == code)
            .Select(r => (r.Credit ? "PS Có − Nợ " : "PS Nợ − Có ") + r.Prefix)) is { Length: > 0 } s ? s + " (không gồm bút toán kết chuyển sang 911)" : null);
        var warnings = u1.Concat(u2).Distinct().OrderBy(c => c, StringComparer.Ordinal)
            .Select(c => $"Tài khoản {c} có phát sinh nhưng chưa thuộc chỉ tiêu nào của B02-DN.").ToList();
        if (!interestOk)
            warnings.Add("Chỉ tiêu 23 (chi phí lãi vay) chưa tính: mở tài khoản chi tiết của 635 cho lãi vay (ví dụ 6351) và gán ở Thiết lập kế toán → Tài khoản định khoản → “Chi phí lãi vay”.");
        else if (interestCode == "635")
            warnings.Add("Chỉ tiêu 23 đang lấy toàn bộ phát sinh tài khoản 635: nếu 635 có cả lỗ tỷ giá, chiết khấu thanh toán… hãy mở tài khoản chi tiết cho lãi vay và gán lại.");
        return new GlStatement("B02-DN", "BÁO CÁO KẾT QUẢ HOẠT ĐỘNG KINH DOANH", from, to, prevFrom, prevTo, "Kỳ này", "Cùng kỳ năm trước", lines, [], warnings, Basis);
    }

    // ------------------------------------------------------------------ B03-DN (direct method)

    private static readonly Def[] B03Lines =
    [
        new("I", "I. Lưu chuyển tiền từ hoạt động kinh doanh", 0, Bold: true),
        new("01", "1. Tiền thu từ bán hàng, cung cấp dịch vụ và doanh thu khác", 1), new("02", "2. Tiền chi trả cho người cung cấp hàng hóa và dịch vụ", 1),
        new("03", "3. Tiền chi trả cho người lao động", 1), new("04", "4. Tiền lãi vay đã trả", 1), new("05", "5. Thuế thu nhập doanh nghiệp đã nộp", 1),
        new("06", "6. Tiền thu khác từ hoạt động kinh doanh", 1), new("07", "7. Tiền chi khác cho hoạt động kinh doanh", 1),
        new("20", "Lưu chuyển tiền thuần từ hoạt động kinh doanh", 1, "01+02+03+04+05+06+07", true),
        new("II", "II. Lưu chuyển tiền từ hoạt động đầu tư", 0, Bold: true),
        new("21", "1. Tiền chi để mua sắm, xây dựng TSCĐ và các tài sản dài hạn khác", 1),
        new("22", "2. Tiền thu từ thanh lý, nhượng bán TSCĐ và các tài sản dài hạn khác", 1),
        new("23", "3. Tiền chi cho vay, mua các công cụ nợ của đơn vị khác", 1), new("24", "4. Tiền thu hồi cho vay, bán lại các công cụ nợ của đơn vị khác", 1),
        new("25", "5. Tiền chi đầu tư góp vốn vào đơn vị khác", 1), new("26", "6. Tiền thu hồi đầu tư góp vốn vào đơn vị khác", 1),
        new("27", "7. Tiền thu lãi cho vay, cổ tức và lợi nhuận được chia", 1),
        new("30", "Lưu chuyển tiền thuần từ hoạt động đầu tư", 1, "21+22+23+24+25+26+27", true),
        new("III", "III. Lưu chuyển tiền từ hoạt động tài chính", 0, Bold: true),
        new("31", "1. Tiền thu từ phát hành cổ phiếu, nhận vốn góp của chủ sở hữu", 1),
        new("32", "2. Tiền trả lại vốn góp cho các chủ sở hữu, mua lại cổ phiếu của doanh nghiệp đã phát hành", 1),
        new("33", "3. Tiền thu từ đi vay", 1), new("34", "4. Tiền trả nợ gốc vay", 1), new("35", "5. Tiền trả nợ gốc thuê tài chính", 1),
        new("36", "6. Cổ tức, lợi nhuận đã trả cho chủ sở hữu", 1),
        new("40", "Lưu chuyển tiền thuần từ hoạt động tài chính", 1, "31+32+33+34+35+36", true),
        new("50", "Lưu chuyển tiền thuần trong kỳ (50 = 20 + 30 + 40)", 0, "20+30+40", true),
        new("60", "Tiền và tương đương tiền đầu kỳ", 0),
        new("61", "Ảnh hưởng của thay đổi tỷ giá hối đoái quy đổi ngoại tệ", 0),
        new("70", "Tiền và tương đương tiền cuối kỳ (70 = 50 + 60 + 61)", 0, "50+60+61", true),
    ];

    public static bool IsCash(string code) =>
        code.StartsWith("111", StringComparison.Ordinal) || code.StartsWith("112", StringComparison.Ordinal) || code.StartsWith("113", StringComparison.Ordinal)
        || code.StartsWith("1281", StringComparison.Ordinal);

    private static readonly (string Prefix, string Line)[] Inflow =
    [
        ("131", "01"), ("337", "01"), ("511", "01"), ("3387", "01"), ("3331", "01"), ("515", "27"), ("341", "33"), ("411", "31"),
        ("211", "22"), ("213", "22"), ("1283", "24"), ("128", "24"), ("221", "26"), ("222", "26"), ("228", "26"),
    ];

    private static readonly (string Prefix, string Line)[] Outflow =
    [
        ("331", "02"), ("335", "02"), ("133", "02"), ("15", "02"), ("62", "02"), ("641", "02"), ("642", "02"), ("334", "03"), ("635", "04"),
        ("3334", "05"), ("211", "21"), ("212", "21"), ("213", "21"), ("217", "21"), ("241", "21"), ("1283", "23"), ("128", "23"),
        ("221", "25"), ("222", "25"), ("228", "25"), ("341", "34"), ("3412", "35"), ("411", "32"), ("419", "32"), ("421", "36"),
    ];

    private static string LineFor((string Prefix, string Line)[] map, string code, string fallback) =>
        map.Where(m => code.StartsWith(m.Prefix, StringComparison.Ordinal)).OrderByDescending(m => m.Prefix.Length).Select(m => m.Line).FirstOrDefault()
        ?? fallback;

    /// <summary>
    /// Direct method: for each entry the net cash movement is split over the entry's other (non-cash) lines on the opposite side, in proportion,
    /// and each share goes to the line its account belongs to (cash received → 01/06/2x/3x, paid → 02–07/2x/3x, outflows negative).
    /// Transfers between cash accounts net to zero. Every cash movement lands on a line, so 50 is always the change in cash.
    /// </summary>
    public static Dictionary<string, decimal> B03Values(IReadOnlyList<GlEntryLine> lines)
    {
        var values = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var e in lines.GroupBy(l => l.EntryId))
        {
            var net = e.Where(l => IsCash(l.Code)).Sum(l => l.Debit - l.Credit);
            if (net == 0) continue;
            if (e.Any(l => l.Fx))
            {
                Add(values, "61", net); // exchange-rate effect on foreign-currency cash (V057)
                continue;
            }
            var inflow = net > 0;
            var contra = e.Where(l => !IsCash(l.Code)).Select(l => (l.Code, Weight: inflow ? l.Credit - l.Debit : l.Debit - l.Credit))
                .GroupBy(x => x.Code).Select(g => (Code: g.Key, Weight: g.Sum(x => x.Weight))).Where(x => x.Weight > 0).OrderBy(x => x.Code, StringComparer.Ordinal)
                .ToList();
            var amount = Math.Abs(net);
            if (contra.Count == 0)
            {
                Add(values, inflow ? "06" : "07", inflow ? amount : -amount);
                continue;
            }
            var shares = GlClosingRules.Spread(amount, contra.Select(c => c.Weight).ToList());
            var assigned = shares.Sum();
            if (assigned < amount) shares[0] += amount - assigned; // weights smaller than the cash amount (rounding): the first takes the rest
            for (var i = 0; i < contra.Count; i++)
            {
                var line = inflow ? LineFor(Inflow, contra[i].Code, "06") : LineFor(Outflow, contra[i].Code, "07");
                Add(values, line, inflow ? shares[i] : -shares[i]);
            }
        }
        return values;
    }

    private static void Add(Dictionary<string, decimal> d, string k, decimal v) => d[k] = d.GetValueOrDefault(k) + v;

    public static GlStatement B03(DateOnly from, DateOnly to, DateOnly prevFrom, DateOnly prevTo, IReadOnlyList<GlEntryLine> current, IReadOnlyList<GlEntryLine> previous,
        decimal cashOpening, decimal cashClosing, decimal prevCashOpening, decimal prevCashClosing)
    {
        var cur = B03Values(current);
        var prev = B03Values(previous);
        cur["60"] = cashOpening;
        prev["60"] = prevCashOpening;
        var lines = Compose(B03Lines, cur, prev, code =>
            code == "60" ? null : code == "61" ? "chênh lệch đánh giá lại tiền ngoại tệ cuối kỳ (bút toán kết chuyển FX)"
            : string.Join(", ", Inflow.Where(m => m.Line == code).Select(m => "thu đối ứng " + m.Prefix)
                .Concat(Outflow.Where(m => m.Line == code).Select(m => "chi đối ứng " + m.Prefix))) is { Length: > 0 } s ? s
            : code == "06" ? "tiền thu đối ứng tài khoản khác" : code == "07" ? "tiền chi đối ứng tài khoản khác" : null);
        var get = lines.ToDictionary(l => l.Code);
        var checks = new List<GlStatementCheck>
        {
            Check("Tiền cuối kỳ (70) = số dư tiền trên sổ cái – kỳ này", get["70"].Current, cashClosing),
            Check("Tiền cuối kỳ (70) = số dư tiền trên sổ cái – cùng kỳ năm trước", get["70"].Previous, prevCashClosing),
        };
        return new GlStatement("B03-DN", "BÁO CÁO LƯU CHUYỂN TIỀN TỆ (Theo phương pháp trực tiếp)", from, to, prevFrom, prevTo, "Kỳ này", "Cùng kỳ năm trước",
            lines, checks, [], Basis);
    }

    // ------------------------------------------------------------------ shared

    private static GlStatementCheck Check(string label, decimal a, decimal b) =>
        new(label, a == b, a == b ? $"Khớp: {Vnd(a)}" : $"Lệch {Vnd(a - b)} ({Vnd(a)} so với {Vnd(b)})");

    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");
    private static string Vnd(decimal v) => v.ToString("N0", Vi);

    /// <summary>Leaf values from the dictionaries, totals from their formulas (each total is computed from lines above it).</summary>
    private static List<GlStatementLine> Compose(Def[] defs, Dictionary<string, decimal> cur, Dictionary<string, decimal> prev, Func<string, string?> source)
    {
        var c = new Dictionary<string, decimal>(StringComparer.Ordinal);
        var p = new Dictionary<string, decimal>(StringComparer.Ordinal);
        decimal Eval(string formula, Dictionary<string, decimal> vals, Dictionary<string, decimal> leaves, Def[] all)
        {
            var total = 0m;
            var sign = 1;
            var token = "";
            void Flush()
            {
                if (token.Length == 0) return;
                total += sign * Value(token, vals, leaves, all);
                token = "";
            }
            foreach (var ch in formula)
            {
                if (ch is '+' or '-') { Flush(); sign = ch == '+' ? 1 : -1; }
                else token += ch;
            }
            Flush();
            return total;
        }
        decimal Value(string code, Dictionary<string, decimal> vals, Dictionary<string, decimal> leaves, Def[] all)
        {
            if (vals.TryGetValue(code, out var v)) return v;
            var def = all.First(d => d.Code == code);
            v = def.Formula is null ? leaves.GetValueOrDefault(code) : Eval(def.Formula, vals, leaves, all);
            vals[code] = v;
            return v;
        }
        return defs.Select(d => new GlStatementLine(d.Code, d.Name, d.Level, d.Bold,
                d.Formula is null && d.Code is "I" or "II" or "III" ? 0 : Value(d.Code, c, cur, defs),
                d.Formula is null && d.Code is "I" or "II" or "III" ? 0 : Value(d.Code, p, prev, defs))
            { Source = d.Formula is null ? source(d.Code) : null })
            .ToList();
    }
}

/// <summary>Long-term part of a short-term B01 line at a statement date (gl.StatementReclass).</summary>
public sealed record GlReclassRow(string LineCode, decimal Amount, string? Note, DateTime UpdatedAt, string? UpdatedByName);

public sealed record GlReclassInputLine(string LineCode, decimal Amount, string? Note);

public sealed record GlReclassInput(DateOnly AsOf, IReadOnlyList<GlReclassInputLine>? Lines);

/// <summary>The reclassification screen: each short-term line that can have a long-term part, its figure before reclassification and what is entered.</summary>
public sealed record GlReclassLine(string LineCode, string Name, string LongTermCode, string LongTermName, decimal ShortTermBalance, decimal Amount, string? Note);

public sealed record GlReclassView(DateOnly AsOf, IReadOnlyList<GlReclassLine> Lines, DateTime? UpdatedAt, string? UpdatedByName, bool CanManage);

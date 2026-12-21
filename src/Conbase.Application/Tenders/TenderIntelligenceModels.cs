using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Conbase.Application.Contracts;
using Conbase.Application.Estimates;

namespace Conbase.Application.Tenders;

// ====================================================================== S4 – Tender Intelligence: values, shapes and pure rules

public static class TenderIntelValues
{
    public const string Extracted = "AI_EXTRACTED", Confirmed = "USER_CONFIRMED", Rejected = "REJECTED";

    /// <summary>What the invitation to bid asks for (the prompt's list), in Vietnamese for the UI and the AI prompt.</summary>
    public static readonly IReadOnlyDictionary<string, string> Categories = new Dictionary<string, string>
    {
        ["PACKAGE_INFO"] = "Tên/thông tin gói thầu", ["INVESTOR"] = "Chủ đầu tư/bên mời thầu", ["LOCATION"] = "Địa điểm", ["SCOPE"] = "Phạm vi công việc",
        ["DURATION"] = "Thời gian thực hiện", ["QUALIFICATION"] = "Điều kiện năng lực, kinh nghiệm", ["TECHNICAL"] = "Yêu cầu kỹ thuật",
        ["PERSONNEL"] = "Yêu cầu nhân sự", ["EQUIPMENT"] = "Yêu cầu thiết bị", ["BID_SECURITY"] = "Bảo lãnh dự thầu",
        ["PERFORMANCE_BOND"] = "Bảo lãnh thực hiện hợp đồng", ["PAYMENT"] = "Điều kiện thanh toán", ["WARRANTY"] = "Điều kiện bảo hành",
        ["PENALTY"] = "Điều kiện phạt", ["ACCEPTANCE"] = "Điều kiện nghiệm thu", ["EVALUATION"] = "Tiêu chí chấm thầu",
        ["SUBMISSION"] = "Hồ sơ phải nộp, thời hạn nộp", ["OTHER"] = "Khác",
    };
    /// <summary>Categories every invitation to bid is expected to state: when none is confirmed the checklist reports a gap.</summary>
    public static readonly string[] Expected = ["SCOPE", "DURATION", "QUALIFICATION", "BID_SECURITY", "PAYMENT", "EVALUATION", "SUBMISSION"];
    public static readonly string[] Units = ["PERCENT", "DAYS", "MONTHS", "YEARS", "AMOUNT", "COUNT"];
    public static readonly string[] Compliance = ["UNASSESSED", "MET", "PARTIAL", "NOT_MET", "NOT_APPLICABLE"];
    public static readonly string[] Readable = [".pdf", ".docx", ".xlsx", ".txt"];

    public static readonly string[] ScenarioTypes = ["COMPETITIVE", "TARGET", "SAFE", "RISK"];
    public static readonly string[] Components = ["MATERIAL", "LABOR", "EQUIPMENT", "SUBCONTRACT", "TRANSPORT", "SITE_OVERHEAD", "OTHER"];
    public const string Bid = "BID", ConditionalBid = "CONDITIONAL_BID", NoBid = "NO_BID", Insufficient = "INSUFFICIENT_DATA";
}

// ---- requirements -------------------------------------------------------------------------------------------------------------------
public sealed record RequirementFinding(int Page, string? Category, string Title, string Quote, string? Summary, decimal? Value, string? Unit, bool Mandatory,
    decimal? Confidence);
public sealed record CheckedRequirement(RequirementFinding Finding, bool Kept, int PageNo, string Category, decimal? Value, string? Unit, decimal? Confidence,
    string? Note, string? DiscardReason);

/// <summary>
/// The same hard guard as the contract reader: a requirement read by AI is kept only when its quote appears VERBATIM in the extracted text of the tender
/// document, and a value only when that number is written in the quote. Pure – unit tested.
/// </summary>
public static class RequirementCheck
{
    public static CheckedRequirement Verify(RequirementFinding f, IReadOnlyList<string> normalizedPages)
    {
        var cat = f.Category is not null && TenderIntelValues.Categories.ContainsKey(f.Category) ? f.Category : "OTHER";
        var notes = new List<string>();
        if (cat != f.Category) notes.Add($"Nhóm “{f.Category}” không hợp lệ – đã xếp vào Khác.");
        var confidence = f.Confidence is null ? null : (decimal?)Math.Clamp(f.Confidence.Value, 0m, 1m);
        var q = ClauseCheck.Normalize(f.Quote);
        if (q.Length < ClauseCheck.MinQuoteChars) return new(f, false, f.Page, cat, null, null, confidence, null, "Trích dẫn quá ngắn để làm bằng chứng.");
        if (q.Length > ClauseCheck.MaxQuoteChars) return new(f, false, f.Page, cat, null, null, confidence, null, "Trích dẫn quá dài – không phải một yêu cầu.");
        var page = ClauseCheck.Locate(f.Quote, normalizedPages, f.Page);
        if (page is null) return new(f, false, f.Page, cat, null, null, confidence, null, "Trích dẫn không có nguyên văn trong hồ sơ mời thầu.");
        if (page != f.Page) notes.Add($"AI ghi trang {f.Page}; trích dẫn nằm ở trang {page}.");
        decimal? value = f.Value;
        var unit = f.Unit;
        if (value is not null && (unit is null || !TenderIntelValues.Units.Contains(unit)))
        {
            notes.Add($"Đơn vị “{unit}” không hợp lệ – đã bỏ giá trị {value}.");
            value = null; unit = null;
        }
        else if (value is { } v && (v < 0 || !ClauseCheck.ValueInQuote(v, f.Quote)))
        {
            notes.Add($"AI đưa giá trị {v.ToString(CultureInfo.InvariantCulture)} nhưng trích dẫn không chứa số này – đã bỏ, người xác nhận cần nhập.");
            value = null; unit = null;
        }
        else if (value is null) unit = null;
        return new(f, true, page.Value, cat, value, unit, confidence, notes.Count == 0 ? null : string.Join(" ", notes), null);
    }

    public static IReadOnlyList<RequirementFinding> Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        var start = json.IndexOf('{');
        var end = json.LastIndexOf('}');
        if (start < 0 || end <= start) return [];
        using var doc = JsonDocument.Parse(json[start..(end + 1)]);
        if (!doc.RootElement.TryGetProperty("requirements", out var arr) || arr.ValueKind != JsonValueKind.Array) return [];
        var list = new List<RequirementFinding>();
        foreach (var c in arr.EnumerateArray().Take(200))
        {
            if (c.ValueKind != JsonValueKind.Object) continue;
            string? S(string k) => c.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            decimal? D(string k) => c.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out var d) ? d : null;
            var quote = S("quote");
            if (string.IsNullOrWhiteSpace(quote)) continue;
            var page = c.TryGetProperty("page", out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var pn) ? pn : 0;
            var mandatory = c.TryGetProperty("mandatory", out var m) && m.ValueKind == JsonValueKind.True;
            var title = S("title");
            list.Add(new RequirementFinding(page, S("category"), string.IsNullOrWhiteSpace(title) ? quote.Trim()[..Math.Min(120, quote.Trim().Length)] : title.Trim(),
                quote, S("summary"), D("value"), S("unit"), mandatory, D("confidence")));
        }
        return list;
    }
}

// ---- checklist ----------------------------------------------------------------------------------------------------------------------
public sealed record ChecklistGap(string Code, string Severity, string Message, string? Category);

public static class TenderChecklist
{
    /// <summary>What is still missing before the package can be submitted: expected categories with no confirmed requirement, mandatory requirements
    /// not met / not assessed, requirements awaiting confirmation, the deadline.</summary>
    public static IReadOnlyList<ChecklistGap> Gaps(IReadOnlyList<(string Category, string Status, string Compliance, bool Mandatory, string Title)> reqs,
        int analyses, DateTime? deadlineUtc, DateTime nowUtc)
    {
        var gaps = new List<ChecklistGap>();
        if (analyses == 0) gaps.Add(new("NOT_READ", "WARNING", "Chưa đọc hồ sơ mời thầu nào – hãy tải hồ sơ ở tab “Yêu cầu hồ sơ” và bấm “Đọc yêu cầu”, hoặc nhập yêu cầu thủ công.", null));
        var confirmed = reqs.Where(r => r.Status == TenderIntelValues.Confirmed).ToList();
        foreach (var cat in TenderIntelValues.Expected)
            if (!confirmed.Any(r => r.Category == cat))
                gaps.Add(new("CATEGORY_MISSING", cat is "EVALUATION" or "QUALIFICATION" or "SUBMISSION" ? "WARNING" : "INFO",
                    $"Chưa có yêu cầu “{TenderIntelValues.Categories[cat]}” đã xác nhận – kiểm tra lại hồ sơ mời thầu.", cat));
        var pending = reqs.Count(r => r.Status == TenderIntelValues.Extracted);
        if (pending > 0) gaps.Add(new("PENDING_REVIEW", "INFO", $"{pending} yêu cầu AI đề xuất đang chờ người xác nhận.", null));
        foreach (var r in confirmed.Where(r => r.Mandatory && r.Compliance == "NOT_MET"))
            gaps.Add(new("MANDATORY_NOT_MET", "CRITICAL", $"Yêu cầu bắt buộc chưa đáp ứng: {r.Title}", r.Category));
        var unassessed = confirmed.Count(r => r.Compliance == "UNASSESSED");
        if (unassessed > 0) gaps.Add(new("UNASSESSED", "WARNING", $"{unassessed} yêu cầu đã xác nhận chưa được đánh giá đáp ứng.", null));
        if (deadlineUtc is { } d)
        {
            var hours = (d - nowUtc).TotalHours;
            if (hours < 0) gaps.Add(new("DEADLINE_PASSED", "CRITICAL", "Đã quá hạn nộp hồ sơ dự thầu.", null));
            else if (hours <= 72) gaps.Add(new("DEADLINE_NEAR", "WARNING", $"Còn {Math.Max(1, (int)Math.Ceiling(hours))} giờ đến hạn nộp hồ sơ.", null));
        }
        else gaps.Add(new("NO_DEADLINE", "WARNING", "Gói thầu chưa có hạn nộp hồ sơ – không nhắc hạn được.", null));
        return gaps;
    }
}

// ---- Bid / No-Bid -------------------------------------------------------------------------------------------------------------------
public sealed record DefaultCriterion(string Code, string Name, decimal Weight, bool Knockout, string Guidance);

public sealed record ScoreInputRow(string Code, string Name, decimal Weight, bool Knockout, int? Score);
public sealed record BidOutcome(decimal? Score, decimal AssessedWeightPct, string Recommendation, IReadOnlyList<string> Reasons, IReadOnlyList<string> Conditions);

/// <summary>
/// Weighted Bid/No-Bid. Scores 0–5 are given by people; the score is Σ(weight × score/5) / Σ(assessed weight) × 100. A conclusion is drawn only when
/// at least <see cref="MinAssessedPct"/> % of the weight was assessed. A knock-out criterion scored ≤ 1 means No-Bid; a mandatory requirement not
/// met means at best a conditional bid. Thresholds: ≥ <see cref="BidThreshold"/> Bid, ≥ <see cref="ConditionalThreshold"/> Conditional, else No-Bid.
/// </summary>
public static class BidScoring
{
    public const decimal MinAssessedPct = 70m, BidThreshold = 70m, ConditionalThreshold = 50m;

    public static readonly IReadOnlyList<DefaultCriterion> Defaults =
    [
        new("CAPABILITY", "Phù hợp năng lực", 12, true, "Điều kiện năng lực trong hồ sơ mời thầu so với hồ sơ năng lực của công ty."),
        new("EXPERIENCE", "Kinh nghiệm tương tự", 10, false, "Số công trình tương tự đã thực hiện, đã làm với chủ đầu tư này chưa."),
        new("PERSONNEL", "Nguồn nhân lực", 8, false, "Có đủ nhân sự chủ chốt theo yêu cầu không."),
        new("EQUIPMENT", "Thiết bị", 8, false, "Có đủ thiết bị theo yêu cầu (sở hữu/thuê) không."),
        new("FINANCE", "Năng lực tài chính", 10, true, "Bảo lãnh dự thầu/thực hiện, vốn lưu động cần thiết."),
        new("MOBILIZATION", "Khả năng huy động", 6, false, "Khối lượng công việc đang thực hiện, khả năng huy động lực lượng."),
        new("SCHEDULE", "Thời gian thực hiện", 8, false, "Thời gian thi công yêu cầu có khả thi không; còn đủ thời gian chuẩn bị hồ sơ không."),
        new("COMPETITION", "Mức độ cạnh tranh", 6, false, "Số đối thủ, đối thủ mạnh."),
        new("MARGIN", "Biên lợi nhuận dự kiến", 12, false, "Biên lợi nhuận của kịch bản giá đang xem xét."),
        new("CONTRACT_RISK", "Rủi ro hợp đồng", 8, false, "Phạt, bảo hành, điều kiện thanh toán bất lợi."),
        new("PAYMENT", "Khả năng thanh toán của chủ đầu tư", 8, true, "Lịch sử thanh toán của chủ đầu tư, nguồn vốn."),
        new("WIN_CHANCE", "Khả năng thắng thầu", 4, false, "Đánh giá khả năng thắng (xác suất trên cơ hội, quan hệ, giá)."),
    ];

    public static BidOutcome Evaluate(IReadOnlyList<ScoreInputRow> rows, IReadOnlyList<string> mandatoryNotMet)
    {
        var reasons = new List<string>();
        var conditions = new List<string>();
        var total = rows.Sum(r => r.Weight);
        var assessed = rows.Where(r => r.Score is not null).ToList();
        var assessedWeight = assessed.Sum(r => r.Weight);
        var assessedPct = total <= 0 ? 0 : Math.Round(assessedWeight / total * 100m, 2);
        decimal? score = assessedWeight <= 0 ? null : Math.Round(assessed.Sum(r => r.Weight * r.Score!.Value / 5m) / assessedWeight * 100m, 2);
        var missing = rows.Where(r => r.Score is null).Select(r => r.Name).ToList();

        if (assessedPct < MinAssessedPct)
        {
            reasons.Add($"Mới chấm {assessedPct:0.#}% trọng số (cần ít nhất {MinAssessedPct:0}%) – chưa đủ để kết luận.");
            if (missing.Count > 0) reasons.Add("Chưa chấm: " + string.Join(", ", missing) + ".");
            return new BidOutcome(score, assessedPct, TenderIntelValues.Insufficient, reasons, conditions);
        }
        reasons.Add($"Điểm có trọng số {score:0.#}/100 trên {assessedPct:0.#}% trọng số đã chấm.");
        foreach (var r in assessed.Where(r => r.Score >= 4).OrderByDescending(r => r.Weight).Take(3)) reasons.Add($"Điểm mạnh: {r.Name} ({r.Score}/5).");
        foreach (var r in assessed.Where(r => r.Score <= 2).OrderByDescending(r => r.Weight).Take(4)) reasons.Add($"Điểm yếu: {r.Name} ({r.Score}/5).");
        if (missing.Count > 0) reasons.Add("Chưa chấm (không tính vào điểm): " + string.Join(", ", missing) + ".");

        var knockouts = assessed.Where(r => r.Knockout && r.Score <= 1).ToList();
        if (knockouts.Count > 0)
        {
            reasons.Insert(0, "Tiêu chí loại trừ không đạt: " + string.Join(", ", knockouts.Select(k => $"{k.Name} ({k.Score}/5)")) + " → không nên dự thầu.");
            return new BidOutcome(score, assessedPct, TenderIntelValues.NoBid, reasons, conditions);
        }
        var rec = score >= BidThreshold ? TenderIntelValues.Bid : score >= ConditionalThreshold ? TenderIntelValues.ConditionalBid : TenderIntelValues.NoBid;
        if (rec == TenderIntelValues.ConditionalBid)
            conditions.AddRange(assessed.Where(r => r.Score <= 2).OrderByDescending(r => r.Weight).Select(r => $"Có phương án khắc phục cho “{r.Name}”."));
        if (mandatoryNotMet.Count > 0 && rec != TenderIntelValues.NoBid)
        {
            rec = TenderIntelValues.ConditionalBid;
            reasons.Add($"Có {mandatoryNotMet.Count} yêu cầu bắt buộc của hồ sơ mời thầu chưa đáp ứng.");
            conditions.AddRange(mandatoryNotMet.Select(t => $"Đáp ứng yêu cầu bắt buộc: {t}."));
        }
        return new BidOutcome(score, assessedPct, rec, reasons, conditions);
    }

    /// <summary>Score the data suggests for a few criteria (a hint shown next to the facts; people still give the score).</summary>
    public static int? SuggestFromCompliance(int total, int met, int partial, int notMet) =>
        total == 0 || met + partial + notMet == 0 ? null : notMet > 0 ? 1 : partial > 0 ? 3 : met == total ? 5 : 4;

    public static int? SuggestFromMargin(decimal? marginPct) => marginPct switch
    {
        null => null,
        < 0 => 0,
        < 3 => 1,
        < 5 => 2,
        < 7 => 3,
        < 10 => 4,
        _ => 5,
    };

    public static int? SuggestFromOverdue(int receivables, int overdue, int maxDaysOverdue) =>
        receivables == 0 ? null : overdue == 0 ? 5 : maxDaysOverdue > 90 ? 1 : maxDaysOverdue > 30 ? 2 : 3;
}

// ---- pricing ------------------------------------------------------------------------------------------------------------------------
public sealed record PricingFigures(decimal CostBase, decimal CompanyOverhead, decimal Contingency, decimal Insurance, decimal TotalCost, decimal Profit,
    decimal PriceExclVat, decimal Vat, decimal BidPrice, decimal? MarginPct, decimal BreakEvenPriceExclVat, decimal DiscountPct = 0, decimal Discount = 0,
    decimal ListPriceExclVat = 0);
public sealed record SensitivityPoint(string Driver, decimal ChangePct, decimal TotalCost, decimal Profit, decimal? MarginPct);

/// <summary>
/// Bid price build-up: cost base = Σ components (material … site overhead); company overhead, contingency and insurance are percentages of the cost
/// base; profit is a percentage of the total cost; VAT on the price. Break-even = total cost (profit 0). Sensitivity keeps the price fixed and moves
/// one input: material ±5/10/15 %, all direct costs ±5/10 %. Pure – unit tested.
/// </summary>
public static class Pricing
{
    /// <summary>
    /// V079: <paramref name="discountPct"/> is the commercial discount on the price before VAT (list price = total cost + target profit). Profit and margin
    /// are what remains after the discount; VAT is on the discounted price. Discount 0 gives the same figures as before V079.
    /// </summary>
    public static PricingFigures Compute(IReadOnlyDictionary<string, decimal> components, decimal overheadPct, decimal contingencyPct, decimal insurancePct,
        decimal profitPct, decimal vatPct, decimal discountPct = 0)
    {
        var cost = components.Values.Sum();
        var oh = R(cost * overheadPct / 100m);
        var cont = R(cost * contingencyPct / 100m);
        var ins = R(cost * insurancePct / 100m);
        var total = cost + oh + cont + ins;
        var list = total + R(total * profitPct / 100m);
        var discount = R(list * discountPct / 100m);
        var price = list - discount;
        var profit = price - total;
        var vat = R(price * vatPct / 100m);
        return new PricingFigures(cost, oh, cont, ins, total, profit, price, vat, price + vat, price == 0 ? null : Math.Round(profit / price * 100m, 2), total,
            discountPct, discount, list);
    }

    /// <summary>Profit and margin at the SAME price when one input moves.</summary>
    public static IReadOnlyList<SensitivityPoint> Sensitivity(IReadOnlyDictionary<string, decimal> components, decimal overheadPct, decimal contingencyPct,
        decimal insurancePct, decimal priceExclVat)
    {
        var points = new List<SensitivityPoint>();
        void Add(string driver, decimal pct, Func<string, decimal, decimal> shift)
        {
            var moved = components.ToDictionary(k => k.Key, k => shift(k.Key, k.Value));
            var cost = moved.Values.Sum();
            var total = cost + R(cost * overheadPct / 100m) + R(cost * contingencyPct / 100m) + R(cost * insurancePct / 100m);
            var profit = priceExclVat - total;
            points.Add(new SensitivityPoint(driver, pct, total, profit, priceExclVat == 0 ? null : Math.Round(profit / priceExclVat * 100m, 2)));
        }
        foreach (var pct in new[] { -10m, -5m, 5m, 10m, 15m })
            Add("MATERIAL", pct, (k, v) => k == "MATERIAL" ? R(v * (1 + pct / 100m)) : v);
        foreach (var pct in new[] { -5m, 5m, 10m })
            Add("ALL_DIRECT", pct, (k, v) => k == "SITE_OVERHEAD" ? v : R(v * (1 + pct / 100m)));
        return points;
    }

    private static decimal R(decimal v) => Math.Round(v, 0, MidpointRounding.AwayFromZero);
}

// ---- BOQ reading & checks -----------------------------------------------------------------------------------------------------------
public sealed record UomRef(long Id, string Code, string Name);
public sealed record BoqImportRow(int RowNo, string ItemNo, string ItemType, string Description, string? UnitText, long? UomId, string? UomCode,
    decimal? Quantity, decimal? UnitPrice, IReadOnlyList<string> Issues, string? SuggestedUomCode, IReadOnlyList<string>? Warnings = null);
public sealed record BoqColumnMap(int HeaderRow, int? ItemNo, int Description, int? Unit, int? Quantity, int? UnitPrice);

/// <summary>
/// Reads a BOQ sheet deterministically (no AI): finds the header row by its Vietnamese/English labels, then each row becomes a section (no unit, no
/// quantity) or a work item. Units are matched to the unit catalogue by code, name or common spelling (m³, md, tấn…); a unit that cannot be matched is
/// REPORTED, never guessed – a suggestion taken from the description is shown but must be chosen by a person.
/// </summary>
public static class BoqReading
{
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.Ordinal)
    {
        ["m"] = "M", ["md"] = "M", ["mdai"] = "M", ["m dai"] = "M", ["met"] = "M", ["mm"] = "MM", ["km"] = "KM",
        ["m2"] = "M2", ["m²"] = "M2", ["met vuong"] = "M2", ["m3"] = "M3", ["m³"] = "M3", ["met khoi"] = "M3", ["khoi"] = "M3",
        ["l"] = "L", ["lit"] = "L", ["kg"] = "KG", ["kilogam"] = "KG", ["tan"] = "TAN", ["t"] = "TAN", ["bao"] = "BAO",
        ["cai"] = "CAI", ["chiec"] = "CAI", ["cay"] = "CAY", ["vien"] = "VIEN", ["tam"] = "TAM", ["cuon"] = "CUON", ["bo"] = "BO",
        ["ht"] = "HT", ["he thong"] = "HT", ["tb"] = "TB", ["tron bo"] = "TB", ["cong"] = "CONG", ["ca"] = "CA", ["ca may"] = "CA",
        ["gio"] = "GIO", ["h"] = "GIO", ["ngay"] = "NGAY", ["thang"] = "THANG", ["ls"] = "LS", ["tron goi"] = "LS", ["tg"] = "LS", ["goi"] = "LS",
    };

    /// <summary>Lower case, no Vietnamese diacritics, single spaces, no dots.</summary>
    public static string Fold(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var d = s.Trim().ToLowerInvariant().Replace('đ', 'd').Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var c in d)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && c != '.') sb.Append(c);
        return Regex.Replace(sb.ToString().Normalize(NormalizationForm.FormC), @"\s+", " ");
    }

    public static UomRef? ResolveUnit(string? text, IReadOnlyList<UomRef> catalogue)
    {
        var f = Fold(text);
        if (f.Length == 0) return null;
        var byCode = catalogue.FirstOrDefault(u => Fold(u.Code) == f) ?? catalogue.FirstOrDefault(u => Fold(u.Name) == f);
        if (byCode is not null) return byCode;
        return Aliases.TryGetValue(f, out var code) ? catalogue.FirstOrDefault(u => u.Code == code) : null;
    }

    private static readonly Regex UnitInText = new(@"(?:\(|\b)(m3|m³|m2|m²|md|kg|tấn|tan|cái|bộ|công|ca máy|lít)(?:\)|\b)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>A unit written in the description (e.g. "Bê tông móng (m3)") – a suggestion only.</summary>
    public static string? UnitFromDescription(string description, IReadOnlyList<UomRef> catalogue)
    {
        var m = UnitInText.Match(description);
        return m.Success ? ResolveUnit(m.Groups[1].Value, catalogue)?.Code : null;
    }

    public static decimal? Number(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var t = s.Trim().Replace(" ", "").Replace(" ", "");
        if (t is "-" or "—") return null;
        if (!t.Contains(',') && t.Count(c => c == '.') > 1) t = t.Replace(".", "");
        if (decimal.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var inv) && !t.Contains(',')) return inv;
        // Vietnamese style 1.234.567,5 ; or 1,234,567.5
        var vn = t.Replace(".", "").Replace(',', '.');
        if (t.Contains(',') && t.LastIndexOf(',') > t.LastIndexOf('.') && decimal.TryParse(vn, NumberStyles.Float, CultureInfo.InvariantCulture, out var a)) return a;
        var en = t.Replace(",", "");
        return decimal.TryParse(en, NumberStyles.Float, CultureInfo.InvariantCulture, out var b) ? b : null;
    }

    private static readonly string[] ItemNoLabels = ["stt", "tt", "so tt", "ma hieu", "ma", "hang muc so", "item", "no"];
    private static readonly string[] DescLabels = ["noi dung cong viec", "ten cong viec", "noi dung", "hang muc cong viec", "dien giai", "mo ta", "description", "cong viec", "ten hang muc"];
    private static readonly string[] UnitLabels = ["don vi", "don vi tinh", "dvt", "dv", "unit", "uom"];
    private static readonly string[] QtyLabels = ["khoi luong", "kl", "so luong", "sl", "quantity", "qty"];
    private static readonly string[] PriceLabels = ["don gia", "dg", "unit price", "rate", "price"];

    public static BoqColumnMap? FindColumns(IReadOnlyList<IReadOnlyList<string>> rows)
    {
        for (var r = 0; r < Math.Min(rows.Count, 30); r++)
        {
            var cells = rows[r].Select(Fold).ToList();
            int? Find(string[] labels) { for (var i = 0; i < cells.Count; i++) if (labels.Contains(cells[i])) return i; return null; }
            int? FindStarts(string[] labels) { for (var i = 0; i < cells.Count; i++) if (labels.Any(l => cells[i].StartsWith(l, StringComparison.Ordinal))) return i; return null; }
            var desc = Find(DescLabels) ?? FindStarts(DescLabels);
            if (desc is null) continue;
            var unit = Find(UnitLabels) ?? FindStarts(UnitLabels);
            var qty = Find(QtyLabels) ?? FindStarts(QtyLabels);
            if (unit is null && qty is null) continue;
            return new BoqColumnMap(r, Find(ItemNoLabels) ?? FindStarts(ItemNoLabels), desc.Value, unit, qty, Find(PriceLabels) ?? FindStarts(PriceLabels));
        }
        return null;
    }

    public static IReadOnlyList<BoqImportRow> ReadRows(IReadOnlyList<IReadOnlyList<string>> rows, BoqColumnMap map, IReadOnlyList<UomRef> catalogue)
    {
        string Cell(IReadOnlyList<string> row, int? i) => i is { } x && x < row.Count ? row[x].Trim() : "";
        var result = new List<BoqImportRow>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var auto = 0;
        for (var r = map.HeaderRow + 1; r < rows.Count; r++)
        {
            var row = rows[r];
            var desc = Cell(row, map.Description);
            var unitText = Cell(row, map.Unit);
            var qtyText = Cell(row, map.Quantity);
            var priceText = Cell(row, map.UnitPrice);
            var itemNo = Cell(row, map.ItemNo);
            if (desc.Length == 0 && unitText.Length == 0 && qtyText.Length == 0) continue;
            // the "(1) (2) (3)" numbering row under a header
            if (Regex.IsMatch(desc, @"^\(?\d+\)?$") && Regex.IsMatch(unitText + qtyText, @"^[\(\)\d]*$")) continue;
            var issues = new List<string>();
            var qty = Number(qtyText);
            var price = Number(priceText);
            var section = unitText.Length == 0 && qty is null && price is null;
            if (itemNo.Length == 0) { itemNo = $"R{r + 1}"; auto++; }
            if (!seen.Add(itemNo)) { issues.Add($"Số hiệu “{itemNo}” bị trùng – đã đổi thành {itemNo}-{r + 1}."); itemNo = $"{itemNo}-{r + 1}"; seen.Add(itemNo); }
            if (itemNo.Length > 50) itemNo = itemNo[..50];
            if (desc.Length == 0) issues.Add("Thiếu nội dung công việc.");
            if (section)
            {
                result.Add(new BoqImportRow(r + 1, itemNo, "SECTION", desc, null, null, null, null, null, issues, null));
                continue;
            }
            var uom = ResolveUnit(unitText, catalogue);
            string? suggestion = null;
            if (unitText.Length == 0)
            {
                issues.Add("Thiếu đơn vị tính.");
                suggestion = UnitFromDescription(desc, catalogue);
            }
            else if (uom is null) issues.Add($"Đơn vị “{unitText}” không có trong danh mục đơn vị tính.");
            if (qtyText.Length == 0) issues.Add("Thiếu khối lượng.");
            else if (qty is null) issues.Add($"Khối lượng “{qtyText}” không phải số.");
            else if (qty < 0) issues.Add("Khối lượng âm.");
            if (priceText.Length > 0 && price is null) issues.Add($"Đơn giá “{priceText}” không phải số.");
            else if (price < 0) issues.Add("Đơn giá âm.");
            // H-07: a formula result (18.849539999999998) is rounded to the allowed precision with a warning; only a truly invalid value blocks the row
            var warnings = new List<string>();
            if (qty is { } q0 && EstimateService.RoundImported(q0, EstimateService.QuantityDecimals) is { Rounded: true } rq)
            {
                warnings.Add($"Khối lượng {q0.ToString(CultureInfo.InvariantCulture)} đã được làm tròn thành {rq.Value.ToString(CultureInfo.InvariantCulture)} ({EstimateService.QuantityDecimals} chữ số thập phân).");
                qty = rq.Value;
            }
            if (price is { } p0 && EstimateService.RoundImported(p0, EstimateService.UnitPriceDecimals) is { Rounded: true } rp)
            {
                warnings.Add($"Đơn giá {p0.ToString(CultureInfo.InvariantCulture)} đã được làm tròn thành {rp.Value.ToString(CultureInfo.InvariantCulture)} ({EstimateService.UnitPriceDecimals} chữ số thập phân).");
                price = rp.Value;
            }
            if (qty > EstimateService.MaxQuantity) issues.Add("Khối lượng quá lớn.");
            if (price > EstimateService.MaxUnitPrice) issues.Add("Đơn giá quá lớn.");
            else if (qty is >= 0 && price is >= 0 && qty <= EstimateService.MaxQuantity && qty * price > EstimateService.MaxAmount) issues.Add("Thành tiền quá lớn.");
            result.Add(new BoqImportRow(r + 1, itemNo, "WORK", desc, unitText.Length == 0 ? null : unitText, uom?.Id, uom?.Code, qty, price, issues, suggestion, warnings));
        }
        return result;
    }

    /// <summary>A row can be imported when it has a description, a unit from the catalogue (or a person chose one) and a valid quantity.
    /// H-07: a value beyond the limits of a BOQ line is refused here, row by row, so the preview and the import agree (never the whole file).</summary>
    public static bool Importable(BoqImportRow r) =>
        r.ItemType == "SECTION" ? r.Description.Length > 0 : r.Description.Length > 0 && r.UomId is not null && r.Quantity is >= 0 && r.UnitPrice is null or >= 0
            && r.Quantity <= EstimateService.MaxQuantity && (r.UnitPrice ?? 0) <= EstimateService.MaxUnitPrice
            && r.Quantity * (r.UnitPrice ?? 0) <= EstimateService.MaxAmount;
}

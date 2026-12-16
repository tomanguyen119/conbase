using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Conbase.Application.Analytics.Semantic;

// ------------------------------------------------------------------ raw workbook (read by Infrastructure without evaluating anything)
/// <param name="Column">Zero-based column index.</param>
/// <param name="Formula">The formula text as written (without '='); never evaluated.</param>
/// <param name="Numeric">The stored (cached) value is a number.</param>
public sealed record TemplateCell(int Column, string Text, string? Formula, bool Numeric);
/// <param name="Rows">Row index (zero-based) → cells of that row; rows beyond the read limit are not present.</param>
public sealed record TemplateSheet(string Name, IReadOnlyList<IReadOnlyList<TemplateCell>> Rows, IReadOnlyList<string> MergedRanges);
/// <param name="Type">BAR · LINE · AREA · PIE · DONUT</param>
/// <param name="CategoryColumn">Zero-based column of the category range (the chart's dimension), when it points at this sheet.</param>
public sealed record TemplateChart(string Sheet, string Type, string? Title, IReadOnlyList<string> Series, int? CategoryColumn);
public sealed record TemplateWorkbook(IReadOnlyList<TemplateSheet> Sheets, IReadOnlyList<TemplateChart> Charts, IReadOnlyList<string> Notes);

/// <summary>Reads an .xlsx package as data only: no macro, no external link, no recalculation. Refuses macro-enabled or oversized packages.</summary>
public interface ITemplateWorkbookReader
{
    TemplateWorkbook Read(byte[] content);
}

// ------------------------------------------------------------------ layout (common to Excel and image templates)
/// <param name="Kind">TEXT · NUMBER · FORMULA · EMPTY (a template column with no data row yet).</param>
/// <param name="FormulaRow">One-based worksheet row of <paramref name="Formula"/> (the row its references are relative to).</param>
public sealed record TemplateColumn(int Index, string Letter, string Header, string Kind, string? Formula = null, int? FormulaRow = null);
/// <param name="Kind">TABLE · KPI · CHART</param>
/// <param name="RowLabels">First-column labels of the data rows (TABLE) – shown to the user only, never sent to an AI.</param>
/// <param name="FirstDataRow">TABLE: one-based worksheet row under the header(s) where data starts (where an export writes its rows).</param>
/// <param name="LastDataRow">TABLE: one-based last sample data row (excluding the total row); null when the template has no data row.</param>
/// <param name="TotalRow">TABLE: one-based row of the total line, when there is one.</param>
public sealed record TemplateBlock(string Id, string Sheet, string Kind, string? Title, int? HeaderRow, IReadOnlyList<TemplateColumn> Columns,
    IReadOnlyList<string> RowLabels, bool HasTotalRow, string? ChartType = null, int? CategoryColumn = null, int? FirstDataRow = null,
    int? LastDataRow = null, int? TotalRow = null);
public sealed record TemplateLayout(IReadOnlyList<TemplateBlock> Blocks, IReadOnlyList<string> Notes);

/// <summary>
/// Finds the report blocks of a workbook: label/value pairs (KPI), header rows with the data rows under them (TABLE, two-level headers joined),
/// total rows, and charts. Only labels, cell kinds and formula text are kept – the template's numbers are never used.
/// </summary>
public static partial class TemplateLayoutBuilder
{
    public const int MaxBlocks = 12, MaxColumns = 40, MaxRowLabels = 30, MaxBlocksPerSheet = 5;
    /// <summary>KPI cells sit in one column on several rows: their column id is this base + the zero-based row (chart series use 1000+).</summary>
    public const int KpiIndexBase = 100_000;

    [GeneratedRegex(@"^\$?([A-Z]{1,3})\$?(\d+)$")] private static partial Regex CellRef();

    public static string Letter(int index)
    {
        var sb = new StringBuilder();
        for (var n = index + 1; n > 0; n = (n - 1) / 26) sb.Insert(0, (char)('A' + (n - 1) % 26));
        return sb.ToString();
    }

    public static int? ColumnIndex(string letters)
    {
        var n = 0;
        foreach (var ch in letters.ToUpperInvariant())
        {
            if (ch is < 'A' or > 'Z') return null;
            n = n * 26 + (ch - 'A' + 1);
        }
        return n == 0 ? null : n - 1;
    }

    private static bool IsText(TemplateCell c) => c.Formula is null && !c.Numeric && c.Text.Length > 0 && !LooksNumeric(c.Text);
    private static bool IsValue(TemplateCell c) => c.Formula is not null || c.Numeric || (c.Text.Length > 0 && LooksNumeric(c.Text));
    private static bool LooksNumeric(string s) =>
        decimal.TryParse(s.Replace(" ", ""), NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _)
        || decimal.TryParse(s.Replace(" ", ""), NumberStyles.Number, CultureInfo.GetCultureInfo("vi-VN"), out _);
    internal static bool IsTotalLabel(string s)
    {
        var n = TemplateMapper.Normalize(s);
        return n.StartsWith("tong") || n.StartsWith("cong") || n.StartsWith("total") || n == "luy ke";
    }

    public static TemplateLayout Build(TemplateWorkbook wb)
    {
        var blocks = new List<TemplateBlock>();
        var notes = new List<string>(wb.Notes);
        foreach (var sheet in wb.Sheets)
        {
            var found = 0;
            var rows = sheet.Rows;
            var merged = Merges(sheet.MergedRanges);
            var r = 0;
            string? pendingTitle = null;
            while (r < rows.Count && found < MaxBlocksPerSheet && blocks.Count < MaxBlocks)
            {
                var row = rows[r].Where(c => c.Text.Length > 0 || c.Formula is not null).ToList();
                if (row.Count == 0) { r++; continue; }
                // a lone text cell above a block is its title
                if (row.Count == 1 && IsText(row[0]))
                {
                    pendingTitle = row[0].Text.Trim();
                    r++;
                    continue;
                }
                // KPI: consecutive "label | value" rows
                if (IsKpiRow(rows[r]) && r + 1 < rows.Count && IsKpiRow(rows[r + 1]))
                {
                    var cols = new List<TemplateColumn>();
                    while (r < rows.Count && IsKpiRow(rows[r]) && cols.Count < MaxColumns)
                    {
                        var cells = rows[r].Where(c => c.Text.Length > 0 || c.Formula is not null).ToList();
                        var value = cells[1];
                        cols.Add(new TemplateColumn(KpiIndexBase + r, $"{Letter(value.Column)}{r + 1}", Clean(cells[0].Text), value.Formula is not null ? "FORMULA" : "NUMBER",
                            value.Formula, value.Formula is null ? null : r + 1));
                        r++;
                    }
                    blocks.Add(new TemplateBlock($"b{blocks.Count + 1}", sheet.Name, "KPI", pendingTitle, null, cols, [], false));
                    found++;
                    pendingTitle = null;
                    continue;
                }
                // TABLE: a header row (≥ 2 text cells)
                if (row.Count(IsText) >= 2)
                {
                    var header = HeaderTexts(rows, r, merged, out var headerRows);
                    var first = r + headerRows;
                    var end = first;
                    var labels = new List<string>();
                    var total = false;
                    int? lastData = null, totalRow = null;
                    var kinds = header.Keys.ToDictionary(k => k, _ => (Text: 0, Value: 0, Formula: (string?)null, FormulaRow: (int?)null));
                    while (end < rows.Count && rows[end].Any(c => c.Text.Length > 0 || c.Formula is not null))
                    {
                        var cells = rows[end];
                        var label = cells.FirstOrDefault(c => IsText(c))?.Text.Trim();
                        var isTotal = label is not null && IsTotalLabel(label);
                        if (isTotal) { total = true; totalRow ??= end + 1; }
                        else
                        {
                            lastData = end + 1;
                            if (label is not null && labels.Count < MaxRowLabels && !labels.Contains(label)) labels.Add(Clean(label));
                        }
                        foreach (var c in cells)
                        {
                            if (!kinds.TryGetValue(c.Column, out var k)) continue;
                            if (c.Formula is not null && !isTotal && k.Formula is null) k = k with { Formula = c.Formula, FormulaRow = end + 1 };
                            if (IsText(c)) k = k with { Text = k.Text + 1 };
                            else if (IsValue(c)) k = k with { Value = k.Value + 1 };
                            kinds[c.Column] = k;
                        }
                        end++;
                    }
                    var columns = header.OrderBy(h => h.Key).Take(MaxColumns).Select(h =>
                    {
                        var k = kinds[h.Key];
                        var kind = k.Formula is not null ? "FORMULA" : k.Value > k.Text ? "NUMBER" : k.Text > 0 ? "TEXT" : "EMPTY";
                        return new TemplateColumn(h.Key, Letter(h.Key), h.Value, kind, k.Formula, k.FormulaRow);
                    }).ToList();
                    if (header.Count > MaxColumns) notes.Add($"Sheet “{sheet.Name}”: chỉ đọc {MaxColumns} cột đầu của bảng.");
                    blocks.Add(new TemplateBlock($"b{blocks.Count + 1}", sheet.Name, "TABLE", pendingTitle, r + 1, columns, labels, total, null, null, first + 1,
                        lastData, totalRow));
                    found++;
                    pendingTitle = null;
                    r = end;
                    continue;
                }
                pendingTitle = null;
                r++;
            }
        }
        foreach (var ch in wb.Charts)
        {
            if (blocks.Count >= MaxBlocks) { notes.Add("Có quá nhiều bảng/biểu đồ: phần còn lại không được đọc."); break; }
            var table = blocks.FirstOrDefault(b => b.Sheet == ch.Sheet && b.Kind == "TABLE" && ch.CategoryColumn is { } cc && b.Columns.Any(c => c.Index == cc));
            var cols = new List<TemplateColumn>();
            if (table is not null && ch.CategoryColumn is { } cat) cols.Add(table.Columns.First(c => c.Index == cat) with { Kind = "TEXT" });
            cols.AddRange(ch.Series.Take(6).Select((s, i) => new TemplateColumn(1000 + i, $"S{i + 1}", Clean(s), "NUMBER")));
            blocks.Add(new TemplateBlock($"b{blocks.Count + 1}", ch.Sheet, "CHART", ch.Title, null, cols, [], false, ch.Type, table is null ? null : ch.CategoryColumn));
        }
        if (blocks.Count == 0) notes.Add("Không tìm thấy bảng có dòng tiêu đề (từ 2 ô chữ trở lên), cặp chỉ tiêu – giá trị hoặc biểu đồ trong file.");
        return new TemplateLayout(blocks, notes);
    }

    private static bool IsKpiRow(IReadOnlyList<TemplateCell> row)
    {
        var cells = row.Where(c => c.Text.Length > 0 || c.Formula is not null).ToList();
        return cells.Count == 2 && IsText(cells[0]) && IsValue(cells[1]) && !IsTotalLabel(cells[0].Text);
    }

    private static string Clean(string s)
    {
        var t = Regex.Replace(s, @"\s+", " ").Trim();
        return t.Length > 200 ? t[..200] : t;
    }

    /// <summary>Header texts by column; a second header row (under merged group headers) is joined as “Nhóm – Cột”.</summary>
    private static Dictionary<int, string> HeaderTexts(IReadOnlyList<IReadOnlyList<TemplateCell>> rows, int r, List<(int R1, int C1, int R2, int C2)> merged, out int headerRows)
    {
        var top = rows[r].Where(IsText).ToDictionary(c => c.Column, c => Clean(c.Text));
        headerRows = 1;
        var groups = merged.Where(m => m.R1 == r && m.C2 > m.C1).ToList();
        if (r + 1 < rows.Count)
        {
            var below = rows[r + 1].Where(IsText).ToDictionary(c => c.Column, c => Clean(c.Text));
            var next = r + 2 < rows.Count ? rows[r + 2] : [];
            var belowIsHeader = below.Count >= 2 && (groups.Count > 0 || below.Keys.Any(k => !top.ContainsKey(k))) && !rows[r + 1].Any(IsValue)
                && (next.Count == 0 || next.Any(IsValue) || next.All(c => c.Text.Length == 0));
            if (belowIsHeader)
            {
                headerRows = 2;
                var parents = new Dictionary<int, string>(top);
                foreach (var (col, text) in below)
                {
                    var g = groups.FirstOrDefault(m => col >= m.C1 && col <= m.C2);
                    var parent = g != default ? parents.GetValueOrDefault(g.C1) : null;
                    top[col] = parent is not null && parent != text ? $"{parent} – {text}" : text;
                }
                foreach (var g in groups) if (below.Keys.Any(k => k >= g.C1 && k <= g.C2) && !below.ContainsKey(g.C1)) top.Remove(g.C1);
            }
        }
        return top;
    }

    private static List<(int R1, int C1, int R2, int C2)> Merges(IReadOnlyList<string> ranges)
    {
        var list = new List<(int, int, int, int)>();
        foreach (var range in ranges)
        {
            var parts = range.Split(':');
            if (parts.Length != 2) continue;
            var a = CellRef().Match(parts[0].ToUpperInvariant());
            var b = CellRef().Match(parts[1].ToUpperInvariant());
            if (!a.Success || !b.Success) continue;
            list.Add((int.Parse(a.Groups[2].Value) - 1, ColumnIndex(a.Groups[1].Value)!.Value, int.Parse(b.Groups[2].Value) - 1, ColumnIndex(b.Groups[1].Value)!.Value));
        }
        return list;
    }
}

// ------------------------------------------------------------------ mapping
/// <param name="Target">MEASURE · DIMENSION · CALCULATION · IGNORE · NONE</param>
/// <param name="Confidence">HIGH · MEDIUM · LOW (NONE when nothing matched); USER when the user chose it.</param>
public sealed record TemplateMapping(string BlockId, int Column, string Header, string Target, string? Code, string? Bucket, string? Name, string Confidence,
    IReadOnlyList<string> Alternatives, string? Note);

/// <summary>
/// Deterministic header → model mapping: accent-insensitive names, codes and a short list of construction synonyms, scored HIGH (same words),
/// MEDIUM (one contains the other), LOW (most words shared). Ties and kind mismatches (a text column on a measure) lower the confidence; the user
/// confirms or changes every mapping before a draft is built. Only measures the user may read are candidates.
/// </summary>
public static partial class TemplateMapper
{
    [GeneratedRegex(@"[^a-z0-9%]+")] private static partial Regex NonWord();

    private static readonly Dictionary<string, string[]> DimensionSynonyms = new()
    {
        ["PROJECT"] = ["du an", "cong trinh", "ma du an", "ten du an", "ten cong trinh", "ma cong trinh", "du an cong trinh"],
        ["COST_CODE"] = ["ma chi phi", "khoan muc chi phi", "hang muc chi phi", "khoan muc", "ten chi phi"],
        ["PARTNER"] = ["nha cung cap", "ncc", "doi tac", "nha thau phu", "ten ncc", "ten nha cung cap"],
        ["MATERIAL"] = ["vat tu", "ten vat tu", "ma vat tu", "vat lieu"],
        ["MATERIAL_CATEGORY"] = ["nhom vat tu", "loai vat tu"],
        ["WBS"] = ["wbs", "ma wbs", "hang muc wbs", "ten hang muc wbs", "hang muc cong viec", "ma cong viec"],
        ["INVESTOR"] = ["chu dau tu", "cdt"],
        ["PROJECT_MANAGER"] = ["giam doc du an", "gdda", "quan ly du an"],
        ["BRANCH"] = ["chi nhanh"],
        ["PROJECT_STATUS"] = ["trang thai du an", "tinh trang du an"],
    };
    private static readonly Dictionary<string, string> TimeBuckets = new()
    {
        ["thang"] = "MONTH", ["ky"] = "MONTH", ["ky bao cao"] = "MONTH", ["thoi gian"] = "MONTH", ["nam"] = "YEAR", ["quy"] = "QUARTER", ["ngay"] = "DAY",
        ["thang nam"] = "MONTH",
    };
    private static readonly string[] Ignored = ["stt", "tt", "so tt", "so thu tu", "ghi chu", "dien giai", "don vi tinh", "dvt", "don vi", "ky ten", "nguoi lap"];

    public static string Normalize(string s)
    {
        var d = s.Trim().ToLowerInvariant().Replace('đ', 'd').Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var ch in d) if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
        return NonWord().Replace(sb.ToString(), " ").Trim();
    }

    private sealed record Candidate(string Target, string Code, string? Bucket, string Name, string[] Aliases);

    private static List<Candidate> Candidates(SemanticModelDto dto)
    {
        var list = new List<Candidate>();
        foreach (var m in dto.Measures.Where(m => m.Accessible && m.Status == "ACTIVE"))
            list.Add(new Candidate("MEASURE", m.MeasureCode, null, m.DisplayName, [Normalize(m.DisplayName), Normalize(m.MeasureCode.Replace('_', ' '))]));
        foreach (var d in dto.Dimensions.Where(d => d.IsActive))
        {
            if (d.DimensionType == "TIME")
            {
                foreach (var (alias, bucket) in TimeBuckets) list.Add(new Candidate("DIMENSION", d.DimensionCode, bucket, $"{d.DisplayName} ({BucketName(bucket)})", [alias]));
                continue;
            }
            list.Add(new Candidate("DIMENSION", d.DimensionCode, null, d.DisplayName,
                [Normalize(d.DisplayName), Normalize(d.DimensionCode.Replace('_', ' ')), .. DimensionSynonyms.GetValueOrDefault(d.DimensionCode) ?? []]));
        }
        return list;
    }

    internal static string BucketName(string? b) => b switch { "DAY" => "ngày", "QUARTER" => "quý", "YEAR" => "năm", _ => "tháng" };

    private static int Score(string header, string alias)
    {
        if (header.Length == 0 || alias.Length == 0) return 0;
        if (header == alias) return 3;
        var h = header.Split(' ');
        var a = alias.Split(' ');
        if (a.Length >= 2 && (ContainsWords(h, a) || (h.Length >= 2 && ContainsWords(a, h)))) return 2;
        var shared = h.Intersect(a).Count();
        return shared >= 2 && shared * 2 >= Math.Max(h.Length, a.Length) ? 1 : 0;
    }

    private static bool ContainsWords(string[] hay, string[] needle)
    {
        for (var i = 0; i + needle.Length <= hay.Length; i++)
            if (needle.Select((w, k) => hay[i + k] == w).All(x => x)) return true;
        return false;
    }

    public static IReadOnlyList<TemplateMapping> Map(TemplateLayout layout, SemanticModelDto dto)
    {
        var candidates = Candidates(dto);
        var result = new List<TemplateMapping>();
        foreach (var b in layout.Blocks)
            foreach (var c in b.Columns)
                result.Add(MapColumn(b, c, candidates));
        return result;
    }

    private static TemplateMapping MapColumn(TemplateBlock b, TemplateColumn c, List<Candidate> candidates)
    {
        var h = Normalize(c.Header);
        if (Ignored.Contains(h) || h.Length == 0)
            return new TemplateMapping(b.Id, c.Index, c.Header, "IGNORE", null, null, null, "HIGH", [], "Cột không chứa số liệu cần tính.");
        var scored = candidates.Select(x => (x, Score: x.Aliases.Max(a => Score(h, a)))).Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score).ThenBy(x => x.x.Target == "MEASURE" ? 0 : 1).ToList();
        var valueColumn = c.Kind is "NUMBER" or "FORMULA";
        var textColumn = c.Kind == "TEXT";
        // a kind mismatch (numbers under a dimension name, text under a measure) costs one level
        var adjusted = scored.Select(x => (x.x, Score: x.Score - ((valueColumn && x.x.Target == "DIMENSION") || (textColumn && x.x.Target == "MEASURE") ? 1 : 0)))
            .Where(x => x.Score > 0).OrderByDescending(x => x.Score).ToList();
        if (b.Kind == "KPI") adjusted = adjusted.Where(x => x.x.Target == "MEASURE").ToList();
        // a formula column with only a weak name match is more likely the template's own calculation than a model measure
        if (c.Formula is not null && b.Kind != "KPI" && adjusted.Count > 0 && adjusted[0].Score < 2)
            return new TemplateMapping(b.Id, c.Index, c.Header, "CALCULATION", null, null, null, "LOW", adjusted.Select(x => x.x.Name).Distinct().Take(3).ToList(),
                "Tên cột chỉ gần giống chỉ tiêu có sẵn – sẽ thử chuyển công thức của cột.");
        if (adjusted.Count == 0)
        {
            var calc = c.Formula is not null;
            return new TemplateMapping(b.Id, c.Index, c.Header, calc ? "CALCULATION" : "NONE", null, null, null, calc ? "LOW" : "NONE", [],
                calc ? "Không có chỉ tiêu cùng tên – sẽ thử chuyển công thức của cột." : "Không tìm thấy chỉ tiêu hay chiều phân tích tương ứng.");
        }
        var top = adjusted[0];
        var ties = adjusted.Where(x => x.Score == top.Score && (x.x.Code != top.x.Code || x.x.Bucket != top.x.Bucket)).Select(x => x.x.Name).Distinct().ToList();
        var conf = top.Score >= 3 ? "HIGH" : top.Score == 2 ? "MEDIUM" : "LOW";
        if (ties.Count > 0) conf = "LOW";
        var alternatives = adjusted.Skip(1).Select(x => x.x.Name).Where(n => n != top.x.Name).Distinct().Take(3).ToList();
        return new TemplateMapping(b.Id, c.Index, c.Header, top.x.Target, top.x.Code, top.x.Bucket, top.x.Name, conf, alternatives,
            ties.Count > 0 ? "Nhiều khả năng ngang nhau: " + string.Join(", ", ties.Prepend(top.x.Name)) + "." : null);
    }
}

// ------------------------------------------------------------------ formula translation
/// <summary>
/// Turns a template column formula into a report calculation – text only, never executed. Allowed: references to cells of the same row whose
/// columns are mapped to measures (or already translated calculations), numbers (with %), + − * / and parentheses, and SUM over a range of the
/// same row. Anything else (other rows or sheets, other functions, ranges outside SUM) is refused with the reason.
/// </summary>
public static partial class TemplateFormula
{
    [GeneratedRegex(@"\G(?:(?<range>\$?[A-Za-z]{1,3}\$?\d+:\$?[A-Za-z]{1,3}\$?\d+)|(?<ref>\$?[A-Za-z]{1,3}\$?\d+)(?![A-Za-z0-9_(])|(?<num>\d+(?:\.\d+)?%?)|(?<fn>[A-Za-z_][A-Za-z0-9_.]*)\s*\(|(?<op>[-+*/(),])|(?<ws>\s+)|(?<bad>.))")]
    private static partial Regex Token();
    [GeneratedRegex(@"^\$?([A-Za-z]{1,3})\$?(\d+)$")] private static partial Regex Ref();

    public sealed record Result(string? Expression, string? Error);

    /// <param name="codeOfColumn">Column index → measure / calculation code, for mapped columns of the block.</param>
    public static Result Translate(string formula, int row, IReadOnlyDictionary<int, string> codeOfColumn)
    {
        var f = formula.Trim().TrimStart('=');
        if (f.Length == 0) return new(null, "công thức trống");
        if (f.Length > 500) return new(null, "công thức quá dài");
        if (f.Contains('!')) return new(null, "tham chiếu sang sheet khác");
        if (f.Contains('[')) return new(null, "tham chiếu sang file khác");
        var sb = new StringBuilder();
        var depthSum = new Stack<bool>();
        var pos = 0;
        while (pos < f.Length)
        {
            var m = Token().Match(f, pos);
            if (!m.Success || m.Length == 0) return new(null, $"ký tự không hỗ trợ tại vị trí {pos + 1}");
            pos += m.Length;
            if (m.Groups["ws"].Success) continue;
            if (m.Groups["bad"].Success)
                return new(null, m.Value == "!" ? "tham chiếu sang sheet khác" : $"ký hiệu “{m.Value}” không hỗ trợ");
            if (m.Groups["num"].Success)
            {
                var v = m.Value;
                sb.Append(v.EndsWith('%') ? $"({v[..^1]} / 100)" : v);
                continue;
            }
            if (m.Groups["fn"].Success)
            {
                if (!m.Groups["fn"].Value.Equals("SUM", StringComparison.OrdinalIgnoreCase)) return new(null, $"hàm {m.Groups["fn"].Value.ToUpperInvariant()} không chuyển được");
                sb.Append('(');
                depthSum.Push(true);
                continue;
            }
            if (m.Groups["op"].Success)
            {
                var op = m.Value;
                if (op == "(") depthSum.Push(false);
                if (op == ")") { if (depthSum.Count == 0) return new(null, "thiếu dấu mở ngoặc"); depthSum.Pop(); }
                if (op == ",")
                {
                    if (depthSum.Count == 0 || !depthSum.Peek()) return new(null, "dấu phẩy ngoài hàm SUM");
                    sb.Append(" + ");
                    continue;
                }
                sb.Append(op is "+" or "-" or "*" or "/" ? $" {op} " : op);
                continue;
            }
            if (m.Groups["range"].Success)
            {
                if (depthSum.Count == 0 || !depthSum.Peek()) return new(null, "vùng ô chỉ được dùng trong SUM");
                var ends = m.Value.Split(':').Select(x => Ref().Match(x)).ToArray();
                if (int.Parse(ends[0].Groups[2].Value) != row || int.Parse(ends[1].Groups[2].Value) != row) return new(null, "vùng ô gồm dòng khác");
                var c1 = TemplateLayoutBuilder.ColumnIndex(ends[0].Groups[1].Value)!.Value;
                var c2 = TemplateLayoutBuilder.ColumnIndex(ends[1].Groups[1].Value)!.Value;
                var parts = new List<string>();
                for (var c = Math.Min(c1, c2); c <= Math.Max(c1, c2); c++)
                {
                    if (!codeOfColumn.TryGetValue(c, out var code)) return new(null, $"cột {TemplateLayoutBuilder.Letter(c)} chưa ánh xạ chỉ tiêu");
                    parts.Add($"[{code}]");
                }
                sb.Append(string.Join(" + ", parts));
                continue;
            }
            var r = Ref().Match(m.Value);
            if (int.Parse(r.Groups[2].Value) != row) return new(null, $"tham chiếu {m.Value.ToUpperInvariant()} ở dòng khác");
            var col = TemplateLayoutBuilder.ColumnIndex(r.Groups[1].Value)!.Value;
            if (!codeOfColumn.TryGetValue(col, out var mapped)) return new(null, $"cột {TemplateLayoutBuilder.Letter(col)} chưa ánh xạ chỉ tiêu");
            sb.Append($"[{mapped}]");
        }
        if (depthSum.Count != 0) return new(null, "thiếu dấu đóng ngoặc");
        var expr = Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
        return expr.Contains('[') ? new(expr, null) : new(null, "công thức không dùng cột chỉ tiêu nào");
    }
}

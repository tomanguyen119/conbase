using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Conbase.Application.Analytics.Semantic;
using Conbase.Infrastructure.Contracts;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using C = DocumentFormat.OpenXml.Drawing.Charts;
using Xdr = DocumentFormat.OpenXml.Drawing.Spreadsheet;

namespace Conbase.Infrastructure.Exports;

/// <summary>
/// Fills an analysed .xlsx template with a report run, keeping the template's look: each TABLE block gets the section's rows from its first data
/// row (rows are inserted when there are more rows than the template has, and every reference below – formulas, merged cells, charts, defined
/// names, drawings – moves with them), KPI cells get their values, and the template's own sample numbers are always removed (never shown as data).
/// Nothing is evaluated here: template formulas stay formulas that Excel recalculates when the file opens; a formula column that the report
/// computes is written as the report's value. Sections are matched to blocks by id (a report drafted from the template keeps the block ids).
/// </summary>
public static partial class ExcelTemplateFiller
{
    // a cell reference, optionally with a sheet prefix and a second cell (range); strings are skipped by the caller
    [GeneratedRegex(@"(?<![A-Za-z0-9_.$'!\]])(?:(?<sheet>'(?:[^']|'')+'|[A-Za-z_À-￿][A-Za-z0-9_.À-￿]*)!)?(?<c1>\$?[A-Z]{1,3})(?<r1>\$?\d{1,7})(?::(?<c2>\$?[A-Z]{1,3})(?<r2>\$?\d{1,7}))?(?![A-Za-z0-9_(!])")]
    private static partial Regex RefRegex();
    [GeneratedRegex(@"^([A-Z]{1,3})(\d+)$")] private static partial Regex CellRegex();

    public static TemplateFill Fill(ExportDocument doc, byte[] template, IReadOnlyList<TemplateMapping> mappings, ITemplateWorkbookReader reader)
    {
        ExcelTemplateReader.CheckPackage(template);
        var layout = TemplateLayoutBuilder.Build(reader.Read(template));
        var notes = new List<string>();
        using var ms = new MemoryStream();
        ms.Write(template);
        ms.Position = 0;
        using (var pkg = SpreadsheetDocument.Open(ms, true))
        {
            var wbp = pkg.WorkbookPart ?? throw new InvalidOperationException("Workbook part missing.");
            var sheets = (wbp.Workbook.Sheets?.Elements<Sheet>() ?? []).Where(s => s.Id?.Value is not null && s.Name?.Value is not null)
                .Select(s => (Name: s.Name!.Value!, Part: wbp.GetPartById(s.Id!.Value!) as WorksheetPart)).Where(x => x.Part is not null)
                .ToDictionary(x => x.Name, x => x.Part!);
            foreach (var part in sheets.Values) Unshare(part);
            if (wbp.CalculationChainPart is { } chain) wbp.DeletePart(chain);
            var calc = wbp.Workbook.GetFirstChild<CalculationProperties>();
            if (calc is null)
            {
                // schema order: calcPr precedes oleSize, customWorkbookViews, pivotCaches, … extLst
                calc = new CalculationProperties();
                var after = wbp.Workbook.ChildElements.FirstOrDefault(e => e is OleSize or CustomWorkbookViews or PivotCaches or WebPublishing
                    or FileRecoveryProperties or WebPublishObjects or WorkbookExtensionList);
                if (after is null) wbp.Workbook.Append(calc); else wbp.Workbook.InsertBefore(calc, after);
            }
            calc.FullCalculationOnLoad = true;

            foreach (var group in layout.Blocks.Where(b => b.Kind is "TABLE" or "KPI").GroupBy(b => b.Sheet))
            {
                if (!sheets.TryGetValue(group.Key, out var part)) continue;
                // bottom-up: inserting rows for a lower block never moves an upper block that is still to be filled
                foreach (var block in group.OrderByDescending(Top))
                {
                    var label = block.Title is { Length: > 0 } t ? $"“{t}”" : $"{(block.Kind == "KPI" ? "khối chỉ tiêu" : "bảng")} ở sheet “{block.Sheet}”";
                    var section = doc.Blocks.FirstOrDefault(x => x.Id == block.Id);
                    var problem = section is null ? "báo cáo không có phần tương ứng (phần đã đổi mã hoặc bị xóa)"
                        : section.Denied ? "người nhận không có quyền xem dữ liệu của phần này"
                        : section.Section.Error is not null ? "phần này không chạy được: " + section.Section.Error
                        : section.Section.Result is null ? "phần này không phải bảng/chỉ tiêu" : null;
                    var maps = mappings.Where(m => m.BlockId == block.Id).ToList();
                    if (block.Kind == "KPI") FillKpi(part, block, problem is null ? section!.Section.Result : null, maps);
                    else FillTable(wbp, part, block.Sheet, block, problem is null ? section!.Section.Result : null, maps, notes, label);
                    if (problem is not null) notes.Add($"Mẫu {label}: để trống – {problem}.");
                }
            }
            foreach (var cp in wbp.WorksheetParts.SelectMany(w => w.DrawingsPart?.ChartParts ?? []))
            {
                // cached series values belong to the template's sample data: drop them so the chart is drawn from the filled cells
                foreach (var cache in cp.ChartSpace.Descendants<C.NumberingCache>().ToList()) cache.Remove();
                foreach (var cache in cp.ChartSpace.Descendants<C.StringCache>().ToList()) cache.Remove();
                cp.ChartSpace.Save();
            }
            // cached results of the template's formulas were computed from its sample numbers: drop them (recalculated on open)
            foreach (var part in sheets.Values)
                foreach (var cell in part.Worksheet.Descendants<Cell>().Where(c => c.CellFormula is not null))
                {
                    cell.CellValue?.Remove();
                    cell.DataType = null;
                }
            foreach (var part in sheets.Values) part.Worksheet.Save();
            wbp.Workbook.Save();
        }
        return new TemplateFill(ms.ToArray(), notes);
    }

    private static int Top(TemplateBlock b) => b.Kind == "KPI"
        ? b.Columns.Select(c => CellRegex().Match(c.Letter)).Where(m => m.Success).Select(m => int.Parse(m.Groups[2].Value)).DefaultIfEmpty(0).Min()
        : b.HeaderRow ?? 0;

    // ------------------------------------------------------------------ blocks
    private static void FillKpi(WorksheetPart part, TemplateBlock block, SemanticResult? result, List<TemplateMapping> maps)
    {
        var data = part.Worksheet.GetFirstChild<SheetData>()!;
        foreach (var col in block.Columns)
        {
            var m = CellRegex().Match(col.Letter);
            if (!m.Success) continue;
            var cell = GetCell(data, int.Parse(m.Groups[2].Value), TemplateLayoutBuilder.ColumnIndex(m.Groups[1].Value)!.Value, create: true)!;
            var idx = result is null ? null : ResultIndex(result, maps.FirstOrDefault(x => x.Column == col.Index), block.Id, col.Letter);
            if (idx is { } i && result!.Rows.Count > 0) SetValue(cell, result.Rows[0][i]);
            else Clear(cell);
        }
    }

    private static void FillTable(WorkbookPart wbp, WorksheetPart part, string sheet, TemplateBlock block, SemanticResult? result,
        List<TemplateMapping> maps, List<string> notes, string label)
    {
        if (block.FirstDataRow is not { } first) return;
        var data = part.Worksheet.GetFirstChild<SheetData>()!;
        var sample = block.LastDataRow is { } last && last >= first ? last - first + 1 : 0;
        var rows = result?.Rows ?? [];
        var count = rows.Count;
        var total = block.TotalRow;
        if (count > sample)
        {
            var at = sample > 0 ? block.LastDataRow!.Value : first;
            var k = count - sample;
            InsertRows(wbp, part, sheet, at, k, styleFrom: sample > 0 ? at : (int?)null, block.Columns.Select(c => c.Index).ToList());
            if (total is { } t && t >= at) total = t + k;
        }
        var plan = block.Columns.Select(c =>
        {
            var m = maps.FirstOrDefault(x => x.Column == c.Index);
            var idx = result is null ? null : ResultIndex(result, m, block.Id, c.Letter);
            var isNumberCol = TemplateMapper.Normalize(c.Header) is "stt" or "tt" or "so tt" or "so thu tu";
            var keepFormula = idx is null && !isNumberCol && result is not null && c.Formula is { } f && c.FormulaRow is not null && !f.Contains('!') && !f.Contains('[');
            return (Col: c, Index: idx, Number: isNumberCol, Formula: keepFormula ? c.Formula : null);
        }).ToList();
        var unfilled = plan.Where(p => p.Index is null && !p.Number && p.Formula is null && result is not null && p.Col.Kind != "EMPTY").Select(p => $"“{p.Col.Header}”").ToList();
        if (unfilled.Count > 0) notes.Add($"Mẫu {label}: cột {string.Join(", ", unfilled)} không có số liệu tương ứng trong báo cáo – để trống.");
        for (var i = 0; i < Math.Max(count, sample); i++)
        {
            var rowNo = first + i;
            foreach (var p in plan)
            {
                var cell = GetCell(data, rowNo, p.Col.Index, create: i < count);
                if (cell is null) continue;
                if (i >= count) { Clear(cell); continue; }
                if (p.Number) SetValue(cell, i + 1);
                else if (p.Index is { } ix) SetValue(cell, rows[i][ix]);
                else if (p.Formula is not null) SetFormula(cell, OffsetFormula(p.Formula, rowNo - p.Col.FormulaRow!.Value, 0));
                else Clear(cell);
            }
        }
        if (total is { } tr)
            foreach (var p in plan)
            {
                var cell = GetCell(data, tr, p.Col.Index, create: false);
                if (cell is null || cell.CellFormula is not null) continue; // the template's total formula is recalculated when opened
                if (p.Index is { } ix && result?.Totals is { } totals && ix < totals.Length && totals[ix] is not null) SetValue(cell, totals[ix]);
                else if (cell.DataType is null || cell.DataType.Value == CellValues.Number) Clear(cell); // a sample number, never data
            }
        if (count == 0 && result is not null) notes.Add($"Mẫu {label}: không có dòng dữ liệu phù hợp.");
        if (result is { Truncated: true }) notes.Add($"Mẫu {label}: chỉ gồm {count:N0} dòng đầu (giới hạn của báo cáo).");
    }

    /// <summary>Report column for a template column: the mapped measure / dimension (its name column when there is one) / translated formula.</summary>
    private static int? ResultIndex(SemanticResult r, TemplateMapping? m, string blockId, string letter)
    {
        if (m is null) return null;
        int Find(Func<SemanticColumn, bool> f)
        {
            for (var i = 0; i < r.Columns.Count; i++) if (f(r.Columns[i])) return i;
            return -1;
        }
        var i = m.Target switch
        {
            "MEASURE" when m.Code is not null => Find(c => c.Code == m.Code && c.Kind is not ("DIMENSION" or "LABEL")),
            "DIMENSION" when m.Code is not null => Find(c => c.Code == m.Code && c.Kind == "LABEL") is var l and >= 0 ? l
                : Find(c => c.Code == m.Code && c.Kind == "DIMENSION" && c.Bucket == m.Bucket) is var d and >= 0 ? d
                : Find(c => c.Code == m.Code && c.Kind == "DIMENSION"),
            "CALCULATION" => Find(c => CalcMatches(c.Code, blockId, letter)),
            _ => -1,
        };
        return i >= 0 ? i : null;
    }

    private static bool CalcMatches(string code, string blockId, string letter)
    {
        var baseCode = $"CT_{blockId.ToUpperInvariant()}_{Regex.Replace(letter.ToUpperInvariant(), "[^A-Z0-9]", "")}";
        if (baseCode.Length > 26) baseCode = baseCode[..26];
        return code == baseCode || code.StartsWith(baseCode + "_", StringComparison.Ordinal) && int.TryParse(code[(baseCode.Length + 1)..], out _);
    }

    // ------------------------------------------------------------------ cells
    private static Cell? GetCell(SheetData data, int row, int col, bool create)
    {
        var r = data.Elements<Row>().FirstOrDefault(x => x.RowIndex?.Value == (uint)row);
        if (r is null)
        {
            if (!create) return null;
            r = new Row { RowIndex = (uint)row };
            var after = data.Elements<Row>().LastOrDefault(x => x.RowIndex?.Value < (uint)row);
            if (after is null) data.PrependChild(r); else after.InsertAfterSelf(r);
        }
        var reference = TemplateLayoutBuilder.Letter(col) + row.ToString(CultureInfo.InvariantCulture);
        var cell = r.Elements<Cell>().FirstOrDefault(c => c.CellReference?.Value == reference);
        if (cell is not null || !create) return cell;
        cell = new Cell { CellReference = reference };
        var before = r.Elements<Cell>().FirstOrDefault(c => ColumnOf(c) > col);
        if (before is null) r.Append(cell); else before.InsertBeforeSelf(cell);
        return cell;
    }

    private static int ColumnOf(Cell c)
    {
        var m = CellRegex().Match(c.CellReference?.Value ?? "");
        return m.Success ? TemplateLayoutBuilder.ColumnIndex(m.Groups[1].Value)!.Value : -1;
    }

    private static void Clear(Cell cell)
    {
        cell.CellFormula?.Remove();
        cell.CellValue?.Remove();
        cell.InlineString?.Remove();
        cell.DataType = null;
    }

    private static void SetValue(Cell cell, object? v)
    {
        Clear(cell);
        switch (v)
        {
            case null: return;
            case string s: SetText(cell, s); return;
            case DateTime dt: SetText(cell, dt.TimeOfDay == TimeSpan.Zero ? dt.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) : dt.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)); return;
            case bool b: SetText(cell, b ? "Có" : "Không"); return;
        }
        if (ReportExportModel.IsNumber(v)) cell.CellValue = new CellValue(Convert.ToDecimal(v, CultureInfo.InvariantCulture).ToString("G29", CultureInfo.InvariantCulture));
        else SetText(cell, v.ToString() ?? "");
    }

    /// <summary>Text goes in as an inline string: it is never read as a formula, whatever it starts with.</summary>
    private static void SetText(Cell cell, string s)
    {
        cell.DataType = CellValues.InlineString;
        cell.InlineString = new InlineString(new Text(s) { Space = SpaceProcessingModeValues.Preserve });
    }

    private static void SetFormula(Cell cell, string formula)
    {
        Clear(cell);
        cell.CellFormula = new CellFormula(formula);
    }

    // ------------------------------------------------------------------ shared formulas → plain formulas (so rows can move safely)
    private static void Unshare(WorksheetPart part)
    {
        var cells = part.Worksheet.Descendants<Cell>().Where(c => c.CellFormula?.FormulaType?.Value == CellFormulaValues.Shared).ToList();
        var masters = new Dictionary<uint, (string Formula, int Row, int Col)>();
        foreach (var c in cells)
            if (c.CellFormula!.SharedIndex?.Value is { } si && !string.IsNullOrEmpty(c.CellFormula.Text) && Parse(c.CellReference?.Value) is { } at)
                masters[si] = (c.CellFormula.Text, at.Row, at.Col);
        foreach (var c in cells)
        {
            var f = c.CellFormula!;
            if (f.SharedIndex?.Value is not { } si || !masters.TryGetValue(si, out var master) || Parse(c.CellReference?.Value) is not { } at)
            {
                f.Remove();
                continue;
            }
            var text = string.IsNullOrEmpty(f.Text) ? OffsetFormula(master.Formula, at.Row - master.Row, at.Col - master.Col) : f.Text;
            c.CellFormula = new CellFormula(text);
        }
    }

    private static (int Row, int Col)? Parse(string? reference)
    {
        var m = CellRegex().Match(reference ?? "");
        return m.Success ? (int.Parse(m.Groups[2].Value), TemplateLayoutBuilder.ColumnIndex(m.Groups[1].Value)!.Value) : null;
    }

    // ------------------------------------------------------------------ reference rewriting (text outside string literals only)
    private static string Rewrite(string formula, Func<Match, string> replace)
    {
        var parts = formula.Split('"');
        for (var i = 0; i < parts.Length; i += 2) parts[i] = RefRegex().Replace(parts[i], m => replace(m));
        return string.Join('"', parts);
    }

    /// <summary>Copies a formula to another cell: relative rows / columns move by the offset, $-anchored parts stay (as Excel does).</summary>
    internal static string OffsetFormula(string formula, int dRow, int dCol) => Rewrite(formula, m =>
    {
        string Col(string c)
        {
            if (c.StartsWith('$') || dCol == 0) return c;
            var i = TemplateLayoutBuilder.ColumnIndex(c)!.Value + dCol;
            return i < 0 ? c : TemplateLayoutBuilder.Letter(i);
        }
        string Row(string r) => r.StartsWith('$') || dRow == 0 ? r : Math.Max(1, int.Parse(r) + dRow).ToString(CultureInfo.InvariantCulture);
        var sb = new StringBuilder();
        if (m.Groups["sheet"].Success) sb.Append(m.Groups["sheet"].Value).Append('!');
        sb.Append(Col(m.Groups["c1"].Value)).Append(Row(m.Groups["r1"].Value));
        if (m.Groups["c2"].Success) sb.Append(':').Append(Col(m.Groups["c2"].Value)).Append(Row(m.Groups["r2"].Value));
        return sb.ToString();
    });

    /// <summary>Rows at or below <paramref name="at"/> on <paramref name="sheet"/> move down by <paramref name="k"/> (anchored or not, as Excel does on insert).</summary>
    internal static string ShiftRows(string formula, string sheet, bool sameSheet, int at, int k) => Rewrite(formula, m =>
    {
        var prefix = m.Groups["sheet"].Success ? m.Groups["sheet"].Value : null;
        var targets = prefix is null ? sameSheet : SheetName(prefix) == sheet;
        if (!targets) return m.Value;
        string Row(string r)
        {
            var abs = r.StartsWith('$');
            var n = int.Parse(abs ? r[1..] : r);
            return (abs ? "$" : "") + (n >= at ? n + k : n).ToString(CultureInfo.InvariantCulture);
        }
        var sb = new StringBuilder();
        if (prefix is not null) sb.Append(prefix).Append('!');
        sb.Append(m.Groups["c1"].Value).Append(Row(m.Groups["r1"].Value));
        if (m.Groups["c2"].Success) sb.Append(':').Append(m.Groups["c2"].Value).Append(Row(m.Groups["r2"].Value));
        return sb.ToString();
    });

    private static string SheetName(string prefix) => prefix.StartsWith('\'') ? prefix[1..^1].Replace("''", "'") : prefix;

    private static string ShiftRange(string range, int at, int k) => string.Join(' ', range.Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .Select(r => ShiftRows(r, "", true, at, k)));

    // ------------------------------------------------------------------ row insertion
    private static void InsertRows(WorkbookPart wbp, WorksheetPart part, string sheet, int at, int k, int? styleFrom, IReadOnlyList<int> columns)
    {
        var ws = part.Worksheet;
        var data = ws.GetFirstChild<SheetData>()!;
        foreach (var row in data.Elements<Row>().Where(r => r.RowIndex?.Value >= (uint)at).Reverse().ToList())
        {
            var n = (int)row.RowIndex!.Value + k;
            row.RowIndex = (uint)n;
            foreach (var c in row.Elements<Cell>())
                if (Parse(c.CellReference?.Value) is { } p) c.CellReference = TemplateLayoutBuilder.Letter(p.Col) + n.ToString(CultureInfo.InvariantCulture);
        }
        // new rows take the style of the template's sample row (now at styleFrom + k)
        var source = styleFrom is { } sf ? data.Elements<Row>().FirstOrDefault(r => r.RowIndex?.Value == (uint)(sf + k)) : null;
        var anchor = data.Elements<Row>().LastOrDefault(r => r.RowIndex?.Value < (uint)at);
        for (var i = 0; i < k; i++)
        {
            var rowNo = at + i;
            var row = new Row { RowIndex = (uint)rowNo };
            if (source?.Height is not null) { row.Height = source.Height; row.CustomHeight = source.CustomHeight; }
            if (source?.StyleIndex is not null) { row.StyleIndex = source.StyleIndex; row.CustomFormat = source.CustomFormat; }
            foreach (var col in columns.OrderBy(c => c))
            {
                var style = source?.Elements<Cell>().FirstOrDefault(c => ColumnOf(c) == col)?.StyleIndex;
                row.Append(new Cell { CellReference = TemplateLayoutBuilder.Letter(col) + rowNo.ToString(CultureInfo.InvariantCulture), StyleIndex = style });
            }
            if (anchor is null) data.PrependChild(row); else anchor.InsertAfterSelf(row);
            anchor = row;
        }

        // formulas on every sheet (this sheet: unprefixed refs and refs to it; other sheets: refs to it)
        foreach (var w in wbp.WorksheetParts)
        {
            var same = w == part;
            foreach (var f in w.Worksheet.Descendants<CellFormula>())
            {
                if (!string.IsNullOrEmpty(f.Text)) f.Text = ShiftRows(f.Text, sheet, same, at, k);
                if (same && f.Reference?.Value is { } fr) f.Reference = ShiftRange(fr, at, k);
            }
        }
        foreach (var mc in ws.Descendants<MergeCell>()) if (mc.Reference?.Value is { } r) mc.Reference = ShiftRange(r, at, k);
        foreach (var cf in ws.Descendants<ConditionalFormatting>())
            if (cf.SequenceOfReferences?.Items is { } items) cf.SequenceOfReferences = new ListValue<StringValue>(items.Select(i => new StringValue(ShiftRange(i.Value ?? "", at, k))));
        foreach (var dv in ws.Descendants<DataValidation>())
            if (dv.SequenceOfReferences?.Items is { } items) dv.SequenceOfReferences = new ListValue<StringValue>(items.Select(i => new StringValue(ShiftRange(i.Value ?? "", at, k))));
        foreach (var h in ws.Descendants<Hyperlink>()) if (h.Reference?.Value is { } r) h.Reference = ShiftRange(r, at, k);
        foreach (var af in ws.Descendants<AutoFilter>()) if (af.Reference?.Value is { } r) af.Reference = ShiftRange(r, at, k);
        ws.GetFirstChild<SheetDimension>()?.Remove();
        foreach (var dn in wbp.Workbook.DefinedNames?.Elements<DefinedName>() ?? [])
            if (!string.IsNullOrEmpty(dn.Text)) dn.Text = ShiftRows(dn.Text, sheet, false, at, k);
        foreach (var cp in wbp.WorksheetParts.SelectMany(w => w.DrawingsPart?.ChartParts ?? []))
            foreach (var f in cp.ChartSpace.Descendants<C.Formula>())
                if (!string.IsNullOrEmpty(f.Text)) f.Text = ShiftRows(f.Text, sheet, false, at, k);
        // pictures / charts anchored at or below the inserted rows move down with them (anchor rows are zero-based)
        if (part.DrawingsPart?.WorksheetDrawing is { } drawing)
        {
            foreach (var marker in drawing.Descendants<Xdr.FromMarker>().Cast<OpenXmlCompositeElement>().Concat(drawing.Descendants<Xdr.ToMarker>()))
                if (marker.GetFirstChild<Xdr.RowId>() is { } rid && int.TryParse(rid.Text, out var r0) && r0 + 1 >= at)
                    rid.Text = (r0 + k).ToString(CultureInfo.InvariantCulture);
            drawing.Save();
        }
    }
}

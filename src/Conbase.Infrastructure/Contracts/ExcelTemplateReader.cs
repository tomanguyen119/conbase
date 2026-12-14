using System.Globalization;
using System.IO.Compression;
using Conbase.Application.Analytics.Semantic;
using Conbase.Shared;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using C = DocumentFormat.OpenXml.Drawing.Charts;

namespace Conbase.Infrastructure.Contracts;

/// <summary>
/// Reads a report template (.xlsx) as data. The zip package is checked first – a macro project, a macro-enabled content type, too many entries or a
/// too large uncompressed size are refused before the Open XML SDK opens it. Cells give their text, whether the stored value is a number, and the
/// formula TEXT (never evaluated, never recalculated); hidden sheets are skipped; charts give type, title, series names and the category column.
/// </summary>
public sealed class ExcelTemplateReader : ITemplateWorkbookReader
{
    public const int MaxEntries = 2000, MaxRows = 300, MaxColumns = 60, MaxSheets = 10;
    public const long MaxUncompressed = 100L * 1024 * 1024;

    public TemplateWorkbook Read(byte[] content)
    {
        CheckPackage(content);
        try { return ReadPackage(content); }
        catch (Exception e) when (e is OpenXmlPackageException or InvalidDataException or FormatException or System.Xml.XmlException)
        {
            throw ValidationException.For("file", "Không đọc được file Excel (file hỏng hoặc không phải .xlsx).");
        }
    }

    public static void CheckPackage(byte[] content)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(content), ZipArchiveMode.Read);
            if (zip.Entries.Count > MaxEntries) throw ValidationException.For("file", "File Excel có quá nhiều thành phần.");
            long total = 0;
            foreach (var e in zip.Entries)
            {
                total += e.Length;
                if (total > MaxUncompressed) throw ValidationException.For("file", "File Excel giải nén quá lớn.");
                var name = e.FullName.Replace('\\', '/');
                if (name.EndsWith("vbaProject.bin", StringComparison.OrdinalIgnoreCase) || name.Contains("/activeX/", StringComparison.OrdinalIgnoreCase))
                    throw ValidationException.For("file", "File Excel chứa macro/ActiveX – không được nhận. Lưu lại dạng .xlsx (không macro).");
            }
            var types = zip.GetEntry("[Content_Types].xml") ?? throw ValidationException.For("file", "File không phải gói Excel .xlsx.");
            if (types.Length > 1024 * 1024) throw ValidationException.For("file", "File Excel không hợp lệ.");
            using var r = new StreamReader(types.Open());
            var xml = r.ReadToEnd();
            if (xml.Contains("macroEnabled", StringComparison.OrdinalIgnoreCase) || xml.Contains("vbaProject", StringComparison.OrdinalIgnoreCase))
                throw ValidationException.For("file", "File Excel bật macro – không được nhận. Lưu lại dạng .xlsx (không macro).");
            if (!xml.Contains("spreadsheetml.sheet.main", StringComparison.OrdinalIgnoreCase))
                throw ValidationException.For("file", "File không phải bảng tính Excel .xlsx.");
        }
        catch (InvalidDataException) { throw ValidationException.For("file", "File Excel hỏng (không giải nén được)."); }
    }

    private static TemplateWorkbook ReadPackage(byte[] content)
    {
        using var doc = SpreadsheetDocument.Open(new MemoryStream(content), false);
        var wb = doc.WorkbookPart ?? throw ValidationException.For("file", "File Excel không có workbook.");
        var shared = wb.SharedStringTablePart?.SharedStringTable?.Elements<SharedStringItem>().Select(i => i.InnerText).ToList() ?? [];
        var sheets = new List<TemplateSheet>();
        var charts = new List<TemplateChart>();
        var notes = new List<string>();
        if (wb.ExternalWorkbookParts.Any()) notes.Add("Mẫu có liên kết tới file khác – liên kết bị bỏ qua.");
        foreach (var sheet in wb.Workbook.Sheets?.Elements<Sheet>() ?? [])
        {
            if (sheet.State?.Value is { } st && st != SheetStateValues.Visible) continue;
            if (sheet.Id?.Value is not { } rid || wb.GetPartById(rid) is not WorksheetPart part) continue;
            if (sheets.Count >= MaxSheets) { notes.Add($"Chỉ đọc {MaxSheets} sheet đầu tiên."); break; }
            var name = sheet.Name?.Value ?? $"Sheet{sheets.Count + 1}";
            var rows = new List<IReadOnlyList<TemplateCell>>();
            var truncated = false;
            foreach (var row in part.Worksheet.Descendants<Row>())
            {
                var rowNo = (int)(row.RowIndex?.Value ?? (uint)(rows.Count + 1));
                if (rowNo > MaxRows) { truncated = true; break; }
                while (rows.Count < rowNo - 1) rows.Add([]);
                var cells = new List<TemplateCell>();
                foreach (var cell in row.Elements<Cell>())
                {
                    var col = SpreadsheetReader.Column(cell.CellReference?.Value) ?? cells.Count;
                    if (col >= MaxColumns) continue;
                    var formula = cell.CellFormula?.Text is { Length: > 0 } f ? f.Trim() : null;
                    var (text, numeric) = Value(cell, shared);
                    if (text.Length == 0 && formula is null) continue;
                    cells.Add(new TemplateCell(col, text.Length > 300 ? text[..300] : text, formula is { Length: > 500 } ? formula[..500] : formula, numeric));
                }
                rows.Add(cells);
            }
            if (truncated) notes.Add($"Sheet “{name}”: chỉ đọc {MaxRows} dòng đầu.");
            var merged = part.Worksheet.Descendants<MergeCell>().Select(m => m.Reference?.Value).OfType<string>().Take(500).ToList();
            sheets.Add(new TemplateSheet(name, rows, merged));
            if (part.DrawingsPart is { } dp)
                foreach (var cp in dp.ChartParts.Take(6))
                    if (Chart(cp, name) is { } c) charts.Add(c);
        }
        return new TemplateWorkbook(sheets, charts, notes);
    }

    private static (string Text, bool Numeric) Value(Cell cell, List<string> shared)
    {
        var raw = cell.CellValue?.InnerText;
        var t = cell.DataType?.Value;
        if (t == CellValues.SharedString) return (int.TryParse(raw, out var i) && i >= 0 && i < shared.Count ? shared[i].Trim() : "", false);
        if (t == CellValues.InlineString) return ((cell.InlineString?.InnerText ?? "").Trim(), false);
        if (t == CellValues.Boolean || t == CellValues.Error) return ("", false);
        if (raw is null) return ("", false);
        if (t is null || t == CellValues.Number)
            return decimal.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out _) ? (raw.Trim(), true) : (raw.Trim(), false);
        return (raw.Trim(), false);
    }

    private static TemplateChart? Chart(ChartPart cp, string sheet)
    {
        var plot = cp.ChartSpace?.GetFirstChild<C.Chart>()?.PlotArea;
        if (plot is null) return null;
        string? type = null;
        DocumentFormat.OpenXml.OpenXmlElement? group = null;
        foreach (var el in plot.ChildElements)
        {
            type = el switch
            {
                C.BarChart => "BAR",
                C.Bar3DChart => "BAR",
                C.LineChart or C.Line3DChart => "LINE",
                C.AreaChart or C.Area3DChart => "AREA",
                C.PieChart or C.Pie3DChart => "PIE",
                C.DoughnutChart => "DONUT",
                _ => null,
            };
            if (type is not null) { group = el; break; }
        }
        if (group is null || type is null) return null;
        var title = cp.ChartSpace!.GetFirstChild<C.Chart>()?.Title?.InnerText?.Trim();
        var series = new List<string>();
        int? category = null;
        foreach (var ser in group.ChildElements.Where(e => e.LocalName == "ser").Take(8))
        {
            var tx = ser.GetFirstChild<C.SeriesText>();
            var nm = tx?.StringReference?.StringCache?.InnerText?.Trim() ?? tx?.NumericValue?.Text?.Trim();
            if (!string.IsNullOrWhiteSpace(nm)) series.Add(nm.Length > 200 ? nm[..200] : nm);
            var cat = ser.GetFirstChild<C.CategoryAxisData>();
            var f = cat?.StringReference?.Formula?.Text ?? cat?.NumberReference?.Formula?.Text;
            if (category is null && f is not null) category = CategoryColumn(f, sheet);
        }
        return new TemplateChart(sheet, type, string.IsNullOrWhiteSpace(title) ? null : title.Length > 200 ? title[..200] : title, series, category);
    }

    /// <summary>"'Báo cáo'!$B$5:$B$9" → column of B when the range is on <paramref name="sheet"/>.</summary>
    public static int? CategoryColumn(string formula, string sheet)
    {
        var bang = formula.LastIndexOf('!');
        if (bang > 0)
        {
            var sh = formula[..bang].Trim('\'');
            if (!string.Equals(sh.Replace("''", "'"), sheet, StringComparison.Ordinal)) return null;
        }
        var range = formula[(bang + 1)..].Replace("$", "");
        var first = range.Split(':')[0];
        var letters = new string(first.TakeWhile(char.IsLetter).ToArray());
        return TemplateLayoutBuilder.ColumnIndex(letters);
    }
}

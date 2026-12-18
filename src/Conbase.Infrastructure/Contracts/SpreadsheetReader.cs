using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using Conbase.Application.Documents;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace Conbase.Infrastructure.Contracts;

/// <summary>
/// Reads worksheet cells with the Open XML SDK (already used for Word). Shared strings and inline strings are resolved, numbers are written with an
/// invariant decimal point, booleans as TRUE/FALSE; a formula cell gives its cached value (nothing is recalculated). Hidden sheets are skipped.
/// At most <see cref="ISpreadsheetReader.MaxRows"/> rows × <see cref="ISpreadsheetReader.MaxColumns"/> columns per sheet are read.
/// A ".xls" file is identified by its content, because banks export several formats under that name: the binary Excel 97-2003 workbook (read with
/// ExcelDataReader, MIT), an HTML table, an XML Spreadsheet 2003, an .xlsx renamed to .xls, or tab-separated text.
/// </summary>
public sealed partial class SpreadsheetReader : ISpreadsheetReader
{
    static SpreadsheetReader() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);   // code pages of old .xls / HTML exports

    public IReadOnlyList<SheetTable> Read(Stream content, string fileName) =>
        Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".xlsx" => Xlsx(content),
            ".csv" => [Csv(content)],
            ".xls" => Xls(content),
            _ => [],
        };

    public IEnumerable<IReadOnlyList<string>> StreamRows(Stream content, string fileName, string? sheetName, int maxRows) =>
        Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".xlsx" => StreamXlsx(content, sheetName, maxRows),
            ".csv" => StreamCsv(content, maxRows),
            _ => throw new InvalidDataException("Only .xlsx and .csv files can be streamed."),
        };

    /// <summary>SAX read (OpenXmlReader) of one worksheet part: memory stays flat whatever the row count; shared strings are loaded once.</summary>
    private static IEnumerable<IReadOnlyList<string>> StreamXlsx(Stream s, string? sheetName, int maxRows)
    {
        if (!s.CanSeek)
        {
            var copy = new MemoryStream();
            s.CopyTo(copy);
            copy.Position = 0;
            s = copy;
        }
        ZipGuard.Check(s);
        using var doc = SpreadsheetDocument.Open(s, false);
        var wb = doc.WorkbookPart;
        if (wb?.Workbook.Sheets is null) yield break;
        var sheets = wb.Workbook.Sheets.Elements<Sheet>().Where(x => x.State?.Value is null || x.State.Value == SheetStateValues.Visible).ToList();
        var sheet = (sheetName is null ? null : sheets.FirstOrDefault(x => string.Equals(x.Name?.Value, sheetName, StringComparison.OrdinalIgnoreCase))) ?? sheets.FirstOrDefault();
        if (sheet?.Id?.Value is not { } rid || wb.GetPartById(rid) is not WorksheetPart part) yield break;
        var shared = new List<string>();
        if (wb.SharedStringTablePart is { } ssp)
        {
            using var sr = OpenXmlReader.Create(ssp);
            while (sr.Read())
                if (sr.ElementType == typeof(SharedStringItem) && sr.IsStartElement) shared.Add(((SharedStringItem)sr.LoadCurrentElement()!).InnerText);
        }
        using var reader = OpenXmlReader.Create(part);
        var emitted = 0;
        while (reader.Read())
        {
            if (reader.ElementType != typeof(Row) || !reader.IsStartElement) continue;
            var row = (Row)reader.LoadCurrentElement()!;
            var rowNo = (int)(row.RowIndex?.Value ?? (uint)(emitted + 1));
            if (rowNo > maxRows) yield break;
            while (emitted < rowNo - 1) { emitted++; yield return []; }
            var cells = new List<string>();
            foreach (var cell in row.Elements<Cell>())
            {
                var col = Column(cell.CellReference?.Value) ?? cells.Count;
                if (col >= ISpreadsheetReader.MaxColumns) continue;
                while (cells.Count < col) cells.Add("");
                cells.Add(Value(cell, shared));
            }
            while (cells.Count > 0 && cells[^1].Length == 0) cells.RemoveAt(cells.Count - 1);
            emitted++;
            yield return cells;
        }
    }

    private static IEnumerable<IReadOnlyList<string>> StreamCsv(Stream s, int maxRows)
    {
        using var reader = new StreamReader(s, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        char? sep = null;
        var n = 0;
        while (n < maxRows && reader.ReadLine() is { } line)
        {
            sep ??= line.Count(c => c == ';') > line.Count(c => c == ',') ? ';' : (line.Contains('\t') ? '\t' : ',');
            n++;
            yield return SplitCsv(line, sep.Value).Take(ISpreadsheetReader.MaxColumns).ToList();
        }
    }

    // ------------------------------------------------------------------ .xls (whatever the bank put in it)
    private static readonly byte[] Ole2 = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];

    private static List<SheetTable> Xls(Stream s)
    {
        var ms = new MemoryStream();
        s.CopyTo(ms);
        var bytes = ms.ToArray();
        ms.Position = 0;
        if (bytes.Length >= 8 && bytes.AsSpan(0, 8).SequenceEqual(Ole2)) return Biff(ms);
        if (bytes.Length >= 4 && bytes[0] == 'P' && bytes[1] == 'K' && bytes[2] == 3 && bytes[3] == 4) return Xlsx(ms);
        var text = DecodeText(bytes);
        var head = text.Length > 4000 ? text[..4000] : text;
        if (head.Contains("urn:schemas-microsoft-com:office:spreadsheet", StringComparison.OrdinalIgnoreCase) && head.TrimStart().StartsWith('<'))
            return XmlSpreadsheet(text);
        if (TableTag().IsMatch(text)) return Html(text);
        if (head.Contains('\t')) return [Delimited(text, '\t', "Sheet1")];
        throw new InvalidDataException("Unrecognised .xls content.");
    }

    /// <summary>Excel 97-2003 (BIFF): date cells come back as dates, numbers with an invariant decimal point; hidden sheets are skipped.</summary>
    private static List<SheetTable> Biff(Stream s)
    {
        var result = new List<SheetTable>();
        using var reader = ExcelDataReader.ExcelReaderFactory.CreateBinaryReader(s);
        do
        {
            if (!string.Equals(reader.VisibleState, "visible", StringComparison.OrdinalIgnoreCase)) continue;
            var rows = new List<IReadOnlyList<string>>();
            while (rows.Count < ISpreadsheetReader.MaxRows && reader.Read())
            {
                var cells = new List<string>();
                for (var c = 0; c < Math.Min(reader.FieldCount, ISpreadsheetReader.MaxColumns); c++) cells.Add(CellText(reader.GetValue(c)));
                while (cells.Count > 0 && cells[^1].Length == 0) cells.RemoveAt(cells.Count - 1);
                rows.Add(cells);
            }
            result.Add(new SheetTable(string.IsNullOrWhiteSpace(reader.Name) ? $"Sheet{result.Count + 1}" : reader.Name, rows));
        } while (reader.NextResult());
        return result;
    }

    private static string CellText(object? v) => v switch
    {
        null => "",
        DateTime d => d.TimeOfDay == TimeSpan.Zero ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : d.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        double x => ((decimal)x).ToString(CultureInfo.InvariantCulture),
        float x => ((decimal)x).ToString(CultureInfo.InvariantCulture),
        decimal x => x.ToString(CultureInfo.InvariantCulture),
        int or long or short => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "",
        bool b => b ? "TRUE" : "FALSE",
        _ => (Convert.ToString(v, CultureInfo.InvariantCulture) ?? "").Trim(),
    };

    /// <summary>UTF-8 (with or without BOM), UTF-16 with BOM, otherwise the charset the HTML declares (default UTF-8).</summary>
    internal static string DecodeText(byte[] bytes)
    {
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        var ascii = Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 2048));
        if (Charset().Match(ascii) is { Success: true } m)
        {
            try
            {
                var enc = Encoding.GetEncoding(m.Groups[1].Value);
                if (enc.CodePage != Encoding.UTF8.CodePage) return enc.GetString(bytes);
            }
            catch (ArgumentException) { }
        }
        return Encoding.UTF8.GetString(bytes);
    }

    /// <summary>Every &lt;tr&gt; of the page in order (nested tables flattened), cells as plain text; colspan keeps the columns aligned.</summary>
    internal static List<SheetTable> Html(string html)
    {
        html = Comments().Replace(html, "");
        html = ScriptOrStyle().Replace(html, "");
        var rows = new List<IReadOnlyList<string>>();
        foreach (Match tr in RowTag().Matches(html))
        {
            if (rows.Count >= ISpreadsheetReader.MaxRows) break;
            var cells = new List<string>();
            foreach (Match td in CellTag().Matches(tr.Groups[1].Value))
            {
                if (cells.Count >= ISpreadsheetReader.MaxColumns) break;
                var inner = LineBreak().Replace(td.Groups[2].Value, " ");
                var text = WebUtility.HtmlDecode(AnyTag().Replace(inner, "")).Replace('\u00A0', ' ');
                cells.Add(Spaces().Replace(text, " ").Trim());
                var span = ColSpan().Match(td.Groups[1].Value) is { Success: true } cs && int.TryParse(cs.Groups[1].Value, out var n) ? Math.Clamp(n, 1, 40) : 1;
                for (var i = 1; i < span && cells.Count < ISpreadsheetReader.MaxColumns; i++) cells.Add("");
            }
            while (cells.Count > 0 && cells[^1].Length == 0) cells.RemoveAt(cells.Count - 1);
            rows.Add(cells);
        }
        return [new SheetTable("Sheet1", rows)];
    }

    /// <summary>XML Spreadsheet 2003 (Workbook / Worksheet / Table / Row / Cell / Data, with ss:Index gaps). DTDs are refused.</summary>
    internal static List<SheetTable> XmlSpreadsheet(string xml)
    {
        const string ns = "urn:schemas-microsoft-com:office:spreadsheet";
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true, MaxCharactersInDocument = 200_000_000 };
        var result = new List<SheetTable>();
        using var r = XmlReader.Create(new StringReader(xml), settings);
        List<IReadOnlyList<string>>? rows = null;
        List<string>? cells = null;
        string? name = null, type = null;
        var inData = false;
        var data = new StringBuilder();
        while (r.Read())
        {
            if (r.NodeType == XmlNodeType.Element && r.NamespaceURI == ns)
            {
                switch (r.LocalName)
                {
                    case "Worksheet":
                        name = r.GetAttribute("Name", ns);
                        rows = [];
                        break;
                    case "Row" when rows is not null:
                        if (int.TryParse(r.GetAttribute("Index", ns), out var ri)) while (rows.Count < Math.Min(ri, ISpreadsheetReader.MaxRows) - 1) rows.Add([]);
                        cells = [];
                        if (r.IsEmptyElement) { if (rows.Count < ISpreadsheetReader.MaxRows) rows.Add(cells); cells = null; }
                        break;
                    case "Cell" when cells is not null:
                        if (int.TryParse(r.GetAttribute("Index", ns), out var ci)) while (cells.Count < Math.Min(ci, ISpreadsheetReader.MaxColumns) - 1) cells.Add("");
                        if (r.IsEmptyElement && cells.Count < ISpreadsheetReader.MaxColumns) cells.Add("");
                        else { type = null; data.Clear(); }
                        break;
                    case "Data":
                        type = r.GetAttribute("Type", ns);
                        inData = !r.IsEmptyElement;
                        break;
                }
            }
            else if (inData && r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace) data.Append(r.Value);
            else if (r.NodeType == XmlNodeType.EndElement && r.NamespaceURI == ns)
            {
                switch (r.LocalName)
                {
                    case "Data": inData = false; break;
                    case "Cell" when cells is not null:
                        if (cells.Count < ISpreadsheetReader.MaxColumns) cells.Add(XmlCell(data.ToString(), type));
                        data.Clear();
                        break;
                    case "Row" when rows is not null && cells is not null:
                        while (cells.Count > 0 && cells[^1].Length == 0) cells.RemoveAt(cells.Count - 1);
                        if (rows.Count < ISpreadsheetReader.MaxRows) rows.Add(cells);
                        cells = null;
                        break;
                    case "Worksheet" when rows is not null:
                        result.Add(new SheetTable(string.IsNullOrWhiteSpace(name) ? $"Sheet{result.Count + 1}" : name, rows));
                        rows = null;
                        break;
                }
            }
        }
        return result;
    }

    private static string XmlCell(string v, string? type)
    {
        v = v.Trim();
        if (type == "DateTime" && DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d)) return CellText(d);
        if (type == "Number" && decimal.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) return n.ToString(CultureInfo.InvariantCulture);
        if (type == "Boolean") return v == "1" ? "TRUE" : "FALSE";
        return v;
    }

    [GeneratedRegex(@"<table\b", RegexOptions.IgnoreCase)] private static partial Regex TableTag();
    [GeneratedRegex(@"<tr\b[^>]*>(.*?)(?=<tr\b|</table|$)", RegexOptions.IgnoreCase | RegexOptions.Singleline)] private static partial Regex RowTag();
    [GeneratedRegex(@"<t[dh]\b([^>]*)>(.*?)(?=<t[dh]\b|</tr|$)", RegexOptions.IgnoreCase | RegexOptions.Singleline)] private static partial Regex CellTag();
    [GeneratedRegex(@"colspan\s*=\s*[""']?(\d+)", RegexOptions.IgnoreCase)] private static partial Regex ColSpan();
    [GeneratedRegex(@"<br\s*/?>|</p>|</div>", RegexOptions.IgnoreCase)] private static partial Regex LineBreak();
    [GeneratedRegex(@"<[^>]*>")] private static partial Regex AnyTag();
    [GeneratedRegex(@"<!--.*?-->", RegexOptions.Singleline)] private static partial Regex Comments();
    [GeneratedRegex(@"<(script|style)\b.*?</\1\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)] private static partial Regex ScriptOrStyle();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"charset\s*=\s*[""']?([A-Za-z0-9_\-]+)", RegexOptions.IgnoreCase)] private static partial Regex Charset();

    private static List<SheetTable> Xlsx(Stream s)
    {
        if (!s.CanSeek)
        {
            var copy = new MemoryStream();
            s.CopyTo(copy);
            copy.Position = 0;
            s = copy;
        }
        ZipGuard.Check(s);
        using var doc = SpreadsheetDocument.Open(s, false);
        var wb = doc.WorkbookPart;
        if (wb?.Workbook.Sheets is null) return [];
        var shared = wb.SharedStringTablePart?.SharedStringTable?.Elements<SharedStringItem>().Select(i => i.InnerText).ToList() ?? [];
        var result = new List<SheetTable>();
        foreach (var sheet in wb.Workbook.Sheets.Elements<Sheet>())
        {
            if (sheet.State?.Value is { } st && st != SheetStateValues.Visible) continue;
            if (sheet.Id?.Value is not { } rid || wb.GetPartById(rid) is not WorksheetPart part) continue;
            var rows = new List<IReadOnlyList<string>>();
            foreach (var row in part.Worksheet.Descendants<Row>())
            {
                var rowNo = (int)(row.RowIndex?.Value ?? (uint)(rows.Count + 1));
                if (rowNo > ISpreadsheetReader.MaxRows) break;
                while (rows.Count < rowNo - 1) rows.Add([]);
                var cells = new List<string>();
                foreach (var cell in row.Elements<Cell>())
                {
                    var col = Column(cell.CellReference?.Value) ?? cells.Count;
                    if (col >= ISpreadsheetReader.MaxColumns) continue;
                    while (cells.Count < col) cells.Add("");
                    cells.Add(Value(cell, shared));
                }
                while (cells.Count > 0 && cells[^1].Length == 0) cells.RemoveAt(cells.Count - 1);
                rows.Add(cells);
            }
            result.Add(new SheetTable(sheet.Name?.Value ?? $"Sheet{result.Count + 1}", rows));
        }
        return result;
    }

    private static string Value(Cell cell, List<string> shared)
    {
        var raw = cell.CellValue?.InnerText;
        var t = cell.DataType?.Value;
        if (t == CellValues.SharedString) return int.TryParse(raw, out var i) && i >= 0 && i < shared.Count ? shared[i].Trim() : "";
        if (t == CellValues.InlineString) return (cell.InlineString?.InnerText ?? "").Trim();
        if (t == CellValues.Boolean) return raw == "1" ? "TRUE" : "FALSE";
        if (raw is null) return "";
        if (t is null || t == CellValues.Number)
            return decimal.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d.ToString(CultureInfo.InvariantCulture) : raw.Trim();
        return raw.Trim();
    }

    /// <summary>Zero-based column index of a reference such as "C12".</summary>
    public static int? Column(string? reference)
    {
        if (string.IsNullOrEmpty(reference)) return null;
        var n = 0;
        foreach (var ch in reference)
        {
            if (ch is >= 'A' and <= 'Z') n = n * 26 + (ch - 'A' + 1);
            else break;
        }
        return n == 0 ? null : n - 1;
    }

    private static SheetTable Csv(Stream s)
    {
        using var reader = new StreamReader(s, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var text = reader.ReadToEnd();
        var sep = text.Split('\n').FirstOrDefault() is { } first && first.Count(c => c == ';') > first.Count(c => c == ',') ? ';' : ',';
        return Delimited(text, sep, "CSV");
    }

    private static SheetTable Delimited(string text, char sep, string name)
    {
        var rows = new List<IReadOnlyList<string>>();
        foreach (var line in text.Replace("\r\n", "\n").Split('\n').Take(ISpreadsheetReader.MaxRows))
            rows.Add(SplitCsv(line.TrimEnd('\r'), sep).Take(ISpreadsheetReader.MaxColumns).ToList());
        while (rows.Count > 0 && rows[^1].All(c => c.Length == 0)) rows.RemoveAt(rows.Count - 1);
        return new SheetTable(name, rows);
    }

    public static IEnumerable<string> SplitCsv(string line, char sep)
    {
        var sb = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else sb.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == sep) { yield return sb.ToString().Trim(); sb.Clear(); }
            else sb.Append(c);
        }
        yield return sb.ToString().Trim();
    }
}

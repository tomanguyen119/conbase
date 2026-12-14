using System.Globalization;
using System.Text;
using Conbase.Application.Documents;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace Conbase.Infrastructure.Contracts;

/// <summary>
/// Reads worksheet cells with the Open XML SDK (already used for Word). Shared strings and inline strings are resolved, numbers are written with an
/// invariant decimal point, booleans as TRUE/FALSE; a formula cell gives its cached value (nothing is recalculated). Hidden sheets are skipped.
/// At most <see cref="ISpreadsheetReader.MaxRows"/> rows × <see cref="ISpreadsheetReader.MaxColumns"/> columns per sheet are read.
/// </summary>
public sealed class SpreadsheetReader : ISpreadsheetReader
{
    public IReadOnlyList<SheetTable> Read(Stream content, string fileName) =>
        Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".xlsx" => Xlsx(content),
            ".csv" => [Csv(content)],
            _ => [],
        };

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
        var rows = new List<IReadOnlyList<string>>();
        foreach (var line in text.Replace("\r\n", "\n").Split('\n').Take(ISpreadsheetReader.MaxRows))
            rows.Add(SplitCsv(line, sep).Take(ISpreadsheetReader.MaxColumns).ToList());
        while (rows.Count > 0 && rows[^1].All(c => c.Length == 0)) rows.RemoveAt(rows.Count - 1);
        return new SheetTable("CSV", rows);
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

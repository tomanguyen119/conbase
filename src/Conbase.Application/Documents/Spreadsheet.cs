namespace Conbase.Application.Documents;

/// <summary>One worksheet as text cells (formatted the way Excel shows them, formulas as their cached value). Row/column order is kept; empty rows are kept
/// as empty lists so row numbers match the sheet (RowNo = index + 1).</summary>
public sealed record SheetTable(string Name, IReadOnlyList<IReadOnlyList<string>> Rows);

/// <summary>Reads .xlsx (and .csv) files as plain cell text – no macros, no formulas are evaluated, no external links are followed.</summary>
public interface ISpreadsheetReader
{
    public const int MaxRows = 5000, MaxColumns = 40;
    IReadOnlyList<SheetTable> Read(Stream content, string fileName);

    /// <summary>
    /// Streams the rows of one sheet (the named one, else the first visible one) of a large .xlsx / .csv without loading the workbook as a DOM: for library
    /// imports of 100 000+ rows. Rows keep their sheet position (empty rows are yielded as empty lists); at most <paramref name="maxRows"/> rows and
    /// <see cref="MaxColumns"/> columns. Other formats: <see cref="InvalidDataException"/>.
    /// </summary>
    IEnumerable<IReadOnlyList<string>> StreamRows(Stream content, string fileName, string? sheetName, int maxRows);
}

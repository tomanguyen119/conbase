using System.Text;
using Conbase.Application.Contracts;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace Conbase.Infrastructure.Contracts;

/// <summary>
/// Reads the text layer of a contract file. PDF: one entry per page (PdfPig, content order). Word (.docx) and plain text have no fixed pages, so they are
/// split into sections of about <see cref="SectionChars"/> characters at paragraph boundaries (and at explicit page breaks in Word). A PDF without a
/// text layer (a scan) returns Source NONE: no OCR is done silently, the user is told to provide a text PDF.
/// </summary>
public sealed class ContractTextExtractor : IContractTextExtractor
{
    public const int SectionChars = 3000;
    private const int MinTextChars = 50;

    public async Task<ExtractedText> ExtractAsync(Stream content, string fileName, CancellationToken ct = default)
    {
        var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, ct);
        buffer.Position = 0;
        if (Path.GetExtension(fileName).ToLowerInvariant() is ".docx" or ".xlsx") ZipGuard.Check(buffer);
        return Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".pdf" => Pdf(buffer),
            ".docx" => Docx(buffer),
            ".txt" => Text(buffer),
            ".xlsx" => Xlsx(buffer),
            _ => new ExtractedText("NONE", []),
        };
    }

    private static ExtractedText Pdf(Stream s)
    {
        using var pdf = PdfDocument.Open(s);
        var pages = new List<string>();
        foreach (var page in pdf.GetPages()) pages.Add(Clean(ContentOrderTextExtractor.GetText(page)));
        return pages.Sum(p => p.Trim().Length) < MinTextChars ? new ExtractedText("NONE", pages) : new ExtractedText("PDF_TEXT", pages);
    }

    private static ExtractedText Docx(Stream s)
    {
        using var doc = WordprocessingDocument.Open(s, false);
        var body = doc.MainDocumentPart?.Document?.Body;
        if (body is null) return new ExtractedText("NONE", []);
        var paragraphs = new List<(string Text, bool BreakBefore)>();
        foreach (var p in body.Descendants<Paragraph>())
        {
            var sb = new StringBuilder();
            var pageBreak = false;
            foreach (var el in p.Descendants())
            {
                switch (el)
                {
                    case Text t: sb.Append(t.Text); break;
                    case TabChar: sb.Append('\t'); break;
                    case Break b when b.Type?.Value == BreakValues.Page: pageBreak = true; break;
                    case Break: sb.Append('\n'); break;
                }
            }
            paragraphs.Add((sb.ToString(), pageBreak));
        }
        var sections = Sections(paragraphs);
        return new ExtractedText(sections.Sum(x => x.Trim().Length) < 1 ? "NONE" : "DOCX", sections);
    }

    /// <summary>Excel: each visible sheet becomes one or more sections ("Bảng: name", then one line per row, cells separated by " | ").</summary>
    private static ExtractedText Xlsx(Stream s)
    {
        var lines = new List<(string, bool)>();
        foreach (var sheet in new SpreadsheetReader().Read(s, "x.xlsx"))
        {
            var first = true;
            foreach (var row in sheet.Rows)
            {
                if (row.All(c => c.Length == 0)) continue;
                if (first) { lines.Add(($"Bảng: {sheet.Name}", true)); first = false; }
                lines.Add((string.Join(" | ", row), false));
            }
        }
        var sections = Sections(lines);
        return new ExtractedText(sections.Sum(x => x.Trim().Length) < 1 ? "NONE" : "XLSX", sections);
    }

    private static ExtractedText Text(Stream s)
    {
        using var reader = new StreamReader(s, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var lines = reader.ReadToEnd().Replace("\r\n", "\n").Split('\n').Select(l => (l, false)).ToList();
        var sections = Sections(lines);
        return new ExtractedText(sections.Sum(x => x.Trim().Length) < 1 ? "NONE" : "TEXT", sections);
    }

    /// <summary>Groups paragraphs into sections of about SectionChars, never splitting a paragraph; a page break starts a new section.</summary>
    public static IReadOnlyList<string> Sections(IEnumerable<(string Text, bool BreakBefore)> paragraphs)
    {
        var sections = new List<string>();
        var current = new StringBuilder();
        void Flush()
        {
            var t = Clean(current.ToString());
            if (t.Trim().Length > 0) sections.Add(t);
            current.Clear();
        }
        foreach (var (text, breakBefore) in paragraphs)
        {
            if (breakBefore && current.Length > 0) Flush();
            if (current.Length > 0 && current.Length + text.Length > SectionChars) Flush();
            current.Append(text).Append('\n');
        }
        Flush();
        return sections;
    }

    private static string Clean(string s) => s.Replace("\0", "").Trim();
}

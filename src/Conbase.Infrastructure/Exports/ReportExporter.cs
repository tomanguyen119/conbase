using System.Globalization;
using System.Reflection;
using System.Text;
using ClosedXML.Excel;
using Conbase.Application.Analytics.Semantic;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Writer;
using UglyToad.PdfPig.Content;

namespace Conbase.Infrastructure.Exports;

/// <summary>
/// Writes report runs to files. Every value written is the run's own (the recipient's rights already applied); text is written as text, never as
/// a formula. PDF uses the embedded DejaVu Sans fonts (Bitstream Vera licence) so Vietnamese renders on any server.
/// </summary>
public sealed class ReportExporter(ITemplateWorkbookReader reader) : IReportExporter
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // ------------------------------------------------------------------ helpers shared by the formats
    internal static string Meta(ExportDocument d) =>
        $"Người nhận: {d.RecipientName} · Lập lúc {d.RunAtLocal:dd/MM/yyyy HH:mm} (giờ Việt Nam){(d.Version is { } v ? $" · Phiên bản {v}" : "")}";
    internal const string Disclaimer = "Số liệu lập tự động theo quyền xem dữ liệu của người nhận tại thời điểm lập; phần không có quyền được để trống.";

    /// <summary>KPI blocks become “Chỉ tiêu | Giá trị” rows; other blocks keep their columns.</summary>
    internal static (IReadOnlyList<ExportColumn> Columns, IReadOnlyList<object?[]> Rows, object?[]? Totals) Grid(ExportBlock b)
    {
        if (b.Type != "KPI" || b.Columns.Count == 0) return (b.Columns, b.Rows, b.Totals);
        var row = b.Rows.FirstOrDefault() ?? new object?[b.Columns.Count];
        var cols = new List<ExportColumn> { new("label", "Chỉ tiêu", false, null, null), new("value", "Giá trị", true, null, null) };
        // each KPI row keeps its own column (unit / decimals) in a third, hidden slot used by the writers
        return (cols, b.Columns.Select((c, i) => new object?[] { c.Label, row.Length > i ? row[i] : null, c }).ToList(), null);
    }

    internal static ExportColumn ColumnOf(ExportColumn header, object?[] row, int index) =>
        index == 1 && row.Length == 3 && row[2] is ExportColumn own ? own : header;

    // ------------------------------------------------------------------ XLSX
    public byte[] Xlsx(ExportDocument doc)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Báo cáo");
        ws.Cell(1, 1).Value = doc.ReportName;
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 14;
        ws.Cell(2, 1).Value = Meta(doc);
        var r = 3;
        if (doc.Parameters.Count > 0) ws.Cell(r++, 1).Value = "Tham số: " + string.Join(" · ", doc.Parameters.Select(ReportExportModel.ParameterText));
        ws.Cell(r, 1).Value = Disclaimer;
        ws.Cell(r, 1).Style.Font.Italic = true;
        ws.Cell(r, 1).Style.Font.FontColor = XLColor.Gray;
        r += 2;
        var maxCols = 1;
        foreach (var b in doc.Blocks)
        {
            if (b.Title is { Length: > 0 })
            {
                ws.Cell(r, 1).Value = b.Title;
                ws.Cell(r, 1).Style.Font.Bold = true;
                ws.Cell(r, 1).Style.Font.FontSize = 12;
                r++;
            }
            if (b.Type == "TEXT")
            {
                foreach (var line in (b.Text ?? "").Split('\n')) ws.Cell(r++, 1).Value = line.TrimEnd('\r');
                r++;
                continue;
            }
            if (b.Note is not null)
            {
                ws.Cell(r, 1).Value = b.Note;
                ws.Cell(r, 1).Style.Font.Italic = true;
                ws.Cell(r, 1).Style.Font.FontColor = b.Denied ? XLColor.DarkRed : XLColor.Gray;
                r++;
            }
            var (cols, rows, totals) = Grid(b);
            if (cols.Count == 0) { r++; continue; }
            maxCols = Math.Max(maxCols, cols.Count);
            for (var c = 0; c < cols.Count; c++)
            {
                var cell = ws.Cell(r, c + 1);
                cell.Value = cols[c].Label;
                cell.Style.Font.Bold = true;
                cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8EEF5");
                cell.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
                cell.Style.Alignment.WrapText = true;
                if (cols[c].Numeric) cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
            }
            r++;
            foreach (var row in rows)
            {
                for (var c = 0; c < cols.Count; c++) Put(ws.Cell(r, c + 1), c < row.Length ? row[c] : null, ColumnOf(cols[c], row, c));
                r++;
            }
            if (totals is not null)
            {
                for (var c = 0; c < cols.Count; c++)
                {
                    var cell = ws.Cell(r, c + 1);
                    if (c == 0 && (c >= totals.Length || totals[c] is null)) cell.Value = "Tổng cộng";
                    else Put(cell, c < totals.Length ? totals[c] : null, cols[c]);
                    cell.Style.Font.Bold = true;
                    cell.Style.Border.TopBorder = XLBorderStyleValues.Thin;
                }
                r++;
            }
            r++;
        }
        for (var c = 1; c <= maxCols; c++)
        {
            ws.Column(c).AdjustToContents(5, Math.Min(r, 300));
            if (ws.Column(c).Width > 60) ws.Column(c).Width = 60;
            if (ws.Column(c).Width < 10) ws.Column(c).Width = 10;
        }
        ws.Column(1).Width = Math.Max(ws.Column(1).Width, 24);
        foreach (var row in new[] { 1, 2, 3, 4 }) ws.Cell(row, 1).Style.Alignment.WrapText = false;

        if (doc.Lineage.Count > 0)
        {
            var ls = wb.Worksheets.Add("Định nghĩa chỉ tiêu");
            string[] heads = ["Mã", "Tên chỉ tiêu", "Loại", "Phiên bản", "Nguồn dữ liệu", "Cách tính", "Đơn vị"];
            for (var c = 0; c < heads.Length; c++) { ls.Cell(1, c + 1).Value = heads[c]; ls.Cell(1, c + 1).Style.Font.Bold = true; }
            var lr = 2;
            foreach (var l in doc.Lineage)
            {
                ls.Cell(lr, 1).Value = l.MeasureCode;
                ls.Cell(lr, 2).Value = l.Name;
                ls.Cell(lr, 3).Value = l.Kind == "FORMULA" ? "Công thức" : "Cơ sở";
                ls.Cell(lr, 4).Value = l.Version;
                ls.Cell(lr, 5).Value = l.SourceName ?? "";
                ls.Cell(lr, 6).Value = HowText(l);
                ls.Cell(lr, 7).Value = l.Unit;
                lr++;
            }
            ls.Columns().AdjustToContents(1, Math.Min(lr, 200));
            foreach (var col in ls.ColumnsUsed()) if (col.Width > 70) col.Width = 70;
        }
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    internal static string HowText(LineageItem l) =>
        l.Kind == "FORMULA" ? l.Canonical ?? l.Expression ?? "" : $"{l.Aggregate}({l.Field}){(l.Filters.Count > 0 ? " với " + string.Join("; ", l.Filters) : "")}";

    private static void Put(IXLCell cell, object? v, ExportColumn col)
    {
        switch (v)
        {
            case null: return;
            case string s: cell.Value = s; return; // text, never a formula
            case DateTime dt: cell.Value = dt; cell.Style.DateFormat.Format = dt.TimeOfDay == TimeSpan.Zero ? "dd/MM/yyyy" : "dd/MM/yyyy HH:mm"; return;
            case bool b: cell.Value = b ? "Có" : "Không"; return;
        }
        if (ReportExportModel.IsNumber(v))
        {
            cell.Value = Convert.ToDecimal(v, Inv);
            var dec = Math.Clamp(col.Decimals ?? (col.Unit == "PERCENT" ? 1 : 0), 0, 6);
            var fmt = "#,##0" + (dec > 0 ? "." + new string('0', dec) : "");
            cell.Style.NumberFormat.Format = col.Unit == "PERCENT" ? fmt + "\" %\"" : fmt;
            return;
        }
        cell.Value = v.ToString();
    }

    // ------------------------------------------------------------------ CSV
    public byte[] Csv(ExportDocument doc)
    {
        var sb = new StringBuilder();
        void Line(IEnumerable<string> cells) => sb.Append(string.Join(',', cells.Select(ReportExportModel.CsvCell))).Append("\r\n");
        Line([doc.ReportName]);
        Line([Meta(doc)]);
        foreach (var p in doc.Parameters) Line([ReportExportModel.ParameterText(p)]);
        Line([Disclaimer]);
        foreach (var b in doc.Blocks)
        {
            sb.Append("\r\n");
            if (b.Title is { Length: > 0 }) Line([b.Title]);
            if (b.Type == "TEXT") { Line([b.Text ?? ""]); continue; }
            if (b.Note is not null) Line([b.Note]);
            var (cols, rows, totals) = Grid(b);
            if (cols.Count == 0) continue;
            Line(cols.Select(c => c.Label));
            foreach (var row in rows) Line(cols.Select((c, i) => Raw(i < row.Length ? row[i] : null)));
            if (totals is not null) Line(cols.Select((c, i) => i == 0 && (i >= totals.Length || totals[i] is null) ? "Tổng cộng" : Raw(i < totals.Length ? totals[i] : null)));
        }
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sb.ToString())];
    }

    /// <summary>CSV keeps machine-readable values: numbers with '.' and no grouping, dates as yyyy-MM-dd.</summary>
    private static string Raw(object? v) => v switch
    {
        null => "",
        DateTime dt => dt.TimeOfDay == TimeSpan.Zero ? dt.ToString("yyyy-MM-dd", Inv) : dt.ToString("yyyy-MM-dd HH:mm", Inv),
        bool b => b ? "1" : "0",
        IFormattable f when ReportExportModel.IsNumber(v) => f.ToString(null, Inv),
        _ => v.ToString() ?? "",
    };

    // ------------------------------------------------------------------ PDF
    private static readonly Lazy<(byte[] Regular, byte[] Bold)> Fonts = new(() => (Font("DejaVuSans.ttf"), Font("DejaVuSans-Bold.ttf")));

    private static byte[] Font(string name)
    {
        using var s = typeof(ReportExporter).Assembly.GetManifestResourceStream("Conbase.Fonts." + name)
            ?? throw new InvalidOperationException($"Embedded font {name} is missing.");
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    public byte[] Pdf(ExportDocument doc) => new PdfWriter(doc, Fonts.Value.Regular, Fonts.Value.Bold).Write();

    private sealed class PdfWriter
    {
        private const double W = 841.89, H = 595.28, M = 36, Bottom = 48, Row = 13, Pad = 3;
        private const double Body = 8, Small = 7.5;
        private readonly ExportDocument doc;
        private readonly PdfDocumentBuilder b = new();
        private readonly PdfDocumentBuilder.AddedFont regular, bold;
        private readonly List<PdfPageBuilder> pages = [];
        private PdfPageBuilder page = null!;
        private double y;

        public PdfWriter(ExportDocument doc, byte[] regularFont, byte[] boldFont)
        {
            this.doc = doc;
            regular = b.AddTrueTypeFont(regularFont);
            bold = b.AddTrueTypeFont(boldFont);
        }

        private void NewPage()
        {
            page = b.AddPage(W, H);
            pages.Add(page);
            y = H - M;
        }

        private void Ensure(double height)
        {
            if (y - height < Bottom) NewPage();
        }

        private double Width(string s, double size, bool isBold)
        {
            if (s.Length == 0) return 0;
            var letters = page.MeasureText(s, size, new PdfPoint(0, 0), isBold ? bold : regular);
            return letters.Count == 0 ? 0 : letters[^1].EndBaseLine.X - letters[0].StartBaseLine.X;
        }

        private string Fit(string s, double max, double size, bool isBold)
        {
            if (Width(s, size, isBold) <= max) return s;
            var lo = 0;
            var hi = s.Length;
            while (lo < hi)
            {
                var mid = (lo + hi + 1) / 2;
                if (Width(s[..mid] + "…", size, isBold) <= max) lo = mid; else hi = mid - 1;
            }
            return lo == 0 ? "" : s[..lo] + "…";
        }

        private void Text(string s, double x, double size, bool isBold = false, (byte R, byte G, byte B)? color = null)
        {
            if (s.Length == 0) return;
            if (color is { } c) page.SetTextAndFillColor(c.R, c.G, c.B);
            page.AddText(s, size, new PdfPoint(x, y), isBold ? bold : regular);
            if (color is not null) page.ResetColor();
        }

        private void Paragraph(string text, double size, bool isBold = false, (byte, byte, byte)? color = null)
        {
            foreach (var raw in text.Replace("\r", "").Split('\n'))
            {
                var words = raw.Split(' ');
                var line = "";
                foreach (var w in words)
                {
                    var next = line.Length == 0 ? w : line + " " + w;
                    if (line.Length > 0 && Width(next, size, isBold) > W - 2 * M)
                    {
                        Ensure(size + 4);
                        y -= size + 4;
                        Text(line, M, size, isBold, color);
                        line = w;
                    }
                    else line = next;
                }
                Ensure(size + 4);
                y -= size + 4;
                Text(Fit(line, W - 2 * M, size, isBold), M, size, isBold, color);
            }
        }

        public byte[] Write()
        {
            NewPage();
            y -= 6;
            Paragraph(doc.ReportName, 15, true);
            y -= 2;
            Paragraph(Meta(doc), Body + 1);
            if (doc.Parameters.Count > 0) Paragraph("Tham số: " + string.Join(" · ", doc.Parameters.Select(ReportExportModel.ParameterText)), Body + 1);
            Paragraph(Disclaimer, Small, false, (110, 110, 110));
            y -= 8;
            foreach (var block in doc.Blocks) Block(block);
            if (doc.Lineage.Count > 0)
            {
                Ensure(60);
                y -= 10;
                Paragraph("Định nghĩa chỉ tiêu", 11, true);
                var cols = new List<ExportColumn> { new("c", "Mã", false, null, null), new("n", "Tên chỉ tiêu", false, null, null),
                    new("s", "Nguồn dữ liệu", false, null, null), new("h", "Cách tính", false, null, null) };
                Table(cols, doc.Lineage.Select(l => new object?[] { l.MeasureCode, $"{l.Name} (v{l.Version})", l.SourceName ?? "", HowText(l) }).ToList(), null);
            }
            for (var i = 0; i < pages.Count; i++)
            {
                var p = pages[i];
                p.SetTextAndFillColor(120, 120, 120);
                p.AddText($"{doc.ReportName} · {doc.RunAtLocal:dd/MM/yyyy HH:mm}", Small, new PdfPoint(M, 24), regular);
                var label = $"Trang {i + 1}/{pages.Count}";
                var letters = p.MeasureText(label, Small, new PdfPoint(0, 0), regular);
                var w = letters.Count == 0 ? 0 : letters[^1].EndBaseLine.X - letters[0].StartBaseLine.X;
                p.AddText(label, Small, new PdfPoint(W - M - w, 24), regular);
                p.ResetColor();
            }
            return b.Build();
        }

        private void Block(ExportBlock block)
        {
            Ensure(40);
            y -= 8;
            if (block.Title is { Length: > 0 }) Paragraph(block.Title, 11, true);
            if (block.Type == "TEXT") { Paragraph(block.Text ?? "", Body + 1); return; }
            if (block.Note is not null) Paragraph(block.Note, Small, false, block.Denied ? ((byte)150, (byte)30, (byte)30) : ((byte)110, (byte)110, (byte)110));
            var (cols, rows, totals) = Grid(block);
            if (cols.Count > 0) Table(cols, rows, totals);
        }

        private void Table(IReadOnlyList<ExportColumn> cols, IReadOnlyList<object?[]> rows, object?[]? totals)
        {
            var texts = rows.Select(r => cols.Select((c, i) => i < r.Length ? Cell(r[i], ColumnOf(c, r, i)) : "").ToArray()).ToList();
            var totalTexts = totals is null ? null : cols.Select((c, i) => i == 0 && (i >= totals.Length || totals[i] is null) ? "Tổng cộng"
                : i < totals.Length ? Cell(totals[i], c) : "").ToArray();
            // natural widths from the header and the first rows, scaled to the page
            var widths = cols.Select((c, i) =>
            {
                var w = Math.Min(Width(c.Label, Body, true), 140);
                foreach (var t in texts.Take(150)) w = Math.Max(w, Width(t[i], Body, false));
                if (totalTexts is not null) w = Math.Max(w, Width(totalTexts[i], Body, true));
                return Math.Min(w, 260) + 2 * Pad;
            }).ToArray();
            var avail = W - 2 * M;
            var sum = widths.Sum();
            if (sum > avail) for (var i = 0; i < widths.Length; i++) widths[i] = widths[i] * avail / sum;
            else if (sum < avail * 0.5 && cols.Count <= 2) for (var i = 0; i < widths.Length; i++) widths[i] = Math.Max(widths[i], avail * 0.25);

            void Header()
            {
                Ensure(Row * 2);
                page.SetTextAndFillColor(232, 238, 245);
                page.DrawRectangle(new PdfPoint(M, y - Row), widths.Sum(), Row, 0.5, true);
                page.ResetColor();
                Line(cols.Select(c => c.Label).ToArray(), true);
            }

            void Line(string[] cells, bool isBold)
            {
                var x = M;
                var baseline = y - Row + 3.5;
                for (var i = 0; i < cols.Count; i++)
                {
                    var t = Fit(cells[i], widths[i] - 2 * Pad, Body, isBold);
                    var tx = cols[i].Numeric || (i == 1 && cols.Count == 2 && cols[1].Code == "value")
                        ? x + widths[i] - Pad - Width(t, Body, isBold) : x + Pad;
                    if (t.Length > 0) page.AddText(t, Body, new PdfPoint(tx, baseline), isBold ? bold : regular);
                    x += widths[i];
                }
                y -= Row;
                page.SetStrokeColor(210, 214, 220);
                page.DrawLine(new PdfPoint(M, y), new PdfPoint(M + widths.Sum(), y), 0.4);
                page.ResetColor();
            }

            Header();
            foreach (var t in texts)
            {
                if (y - Row < Bottom) { NewPage(); Header(); }
                Line(t, false);
            }
            if (totalTexts is not null)
            {
                if (y - Row < Bottom) { NewPage(); Header(); }
                Line(totalTexts, true);
            }
        }

        private static string Cell(object? v, ExportColumn c) => ReportExportModel.Format(v, c);
    }

    // ------------------------------------------------------------------ template
    public TemplateFill FillTemplate(ExportDocument doc, byte[] template, IReadOnlyList<TemplateMapping> mappings) =>
        ExcelTemplateFiller.Fill(doc, template, mappings, reader);
}

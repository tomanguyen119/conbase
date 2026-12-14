using System.Text;
using ClosedXML.Excel;
using Conbase.Application.Analytics.Semantic;
using Conbase.Infrastructure.Contracts;
using Conbase.Infrastructure.Exports;
using Conbase.Tests.Integration;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using C = DocumentFormat.OpenXml.Drawing.Charts;

namespace Conbase.Tests.Unit;

/// <summary>Report Studio phase 6 – pure parts: the schedule calendar (Vietnam time), CSV safety, the PDF writer and the template filler.</summary>
public class StudioExportTests
{
    private static DateTime Utc(int y, int mo, int d, int h, int mi) => new(y, mo, d, h, mi, 0, DateTimeKind.Utc);

    [Fact]
    public void Calendar_runs_in_vietnam_time_and_always_moves_forward()
    {
        // 07:00 in Vietnam is 00:00 UTC. At 23:30 UTC on 1 Mar (06:30 on 2 Mar in Vietnam) the next daily 07:00 is the same Vietnamese morning.
        Assert.Equal(Utc(2026, 3, 2, 0, 0), ScheduleCalendar.Next("DAILY", new TimeSpan(7, 0, 0), null, null, Utc(2026, 3, 1, 23, 30)));
        // exactly at the run time → the next day (strictly after)
        Assert.Equal(Utc(2026, 3, 3, 0, 0), ScheduleCalendar.Next("DAILY", new TimeSpan(7, 0, 0), null, null, Utc(2026, 3, 2, 0, 0)));
        // weekly on Monday (1): from Wednesday 4 Mar 2026 → Monday 9 Mar, 08:15 Vietnam = 01:15 UTC
        Assert.Equal(Utc(2026, 3, 9, 1, 15), ScheduleCalendar.Next("WEEKLY", new TimeSpan(8, 15, 0), 1, null, Utc(2026, 3, 4, 5, 0)));
        // Sunday is 7
        Assert.Equal(DayOfWeek.Sunday, (ScheduleCalendar.Next("WEEKLY", new TimeSpan(12, 0, 0), 7, null, Utc(2026, 3, 4, 5, 0)) + TimeSpan.FromHours(7)).DayOfWeek);
        // monthly on the 28th, from 28 Feb after the hour → 28 Mar; a late-evening time crosses the UTC date
        Assert.Equal(Utc(2026, 3, 28, 11, 0), ScheduleCalendar.Next("MONTHLY", new TimeSpan(18, 0, 0), null, 28, Utc(2026, 2, 28, 12, 0)));
        Assert.Equal(Utc(2026, 1, 28, 16, 30), ScheduleCalendar.Next("MONTHLY", new TimeSpan(23, 30, 0), null, 28, Utc(2026, 1, 20, 0, 0)));
        Assert.Equal(new TimeSpan(7, 5, 0), ScheduleCalendar.ParseTime("7:05"));
        Assert.Null(ScheduleCalendar.ParseTime("24:00"));
        Assert.Null(ScheduleCalendar.ParseTime("7h"));
    }

    [Fact]
    public void Csv_cells_never_start_a_formula_and_file_names_are_safe()
    {
        Assert.Equal("'=1+1", ReportExportModel.CsvCell("=1+1"));
        Assert.Equal("'+84 90", ReportExportModel.CsvCell("+84 90"));
        Assert.Equal("'@SUM(A1)", ReportExportModel.CsvCell("@SUM(A1)"));
        Assert.Equal("\"'-2,5\"", ReportExportModel.CsvCell("-2,5"));
        Assert.Equal("\"a \"\"b\"\"\"", ReportExportModel.CsvCell("a \"b\""));
        Assert.Equal("Bao_cao_chi_phi_Du_an_So_1", ReportExportModel.SafeFileName("Báo cáo chi phí / Dự án Số 1"));
        Assert.Equal("BaoCao", ReportExportModel.SafeFileName("///"));
    }

    // ------------------------------------------------------------------ a run built by hand (what the semantic layer returns)
    private static SemanticColumn Dim(string code) => new(code, "DIMENSION", code, "Dự án", "STRING", null, null, null);
    private static SemanticColumn Label(string code) => new(code + "__label", "LABEL", code, "Tên dự án", "STRING", null, null, null);
    private static SemanticColumn Measure(string code, string label, string unit = "MONEY", int dec = 0) => new(code, "MEASURE", code, label, unit == "MONEY" ? "MONEY" : "NUMBER", unit, dec, null);
    private static SemanticResult Result(IReadOnlyList<SemanticColumn> cols, IReadOnlyList<object?[]> rows, object?[]? totals = null) =>
        new(cols, rows, totals, false, 1000, rows.Count, [], [], 1, 3);

    private static ExportDocument Doc(params SectionRun[] sections) =>
        ReportExportModel.Build(new StudioReportRun(7, "Chi phí", 3, Utc(2026, 5, 4, 2, 0),
            [new AppliedParameter("KY", "Kỳ", "PERIOD", "EQ", "2026-05", null, null)], sections), "Báo cáo chi phí – Đường số 1", "Nguyễn Văn Ánh");

    private static readonly SectionRun Kpi = new("k", "KPI", "Tổng quan", "FULL", null, null,
        Result([Measure("COST_COMMITTED", "Chi phí cam kết"), Measure("RATIO", "Tỷ lệ", "PERCENT", 1)], [[121_500_000m, 82.5m]]), null, null, false);
    private static readonly SectionRun Table = new("t", "TABLE", "Theo dự án", "FULL", null, null,
        Result([Dim("PROJECT"), Measure("COST_COMMITTED", "Chi phí cam kết")], [["DA-01", 1_000m], ["=cmd|' /C calc'!A0", 2_000.5m]], [null, 3_000.5m]), null, null, false);
    private static readonly SectionRun Denied = new("d", "TABLE", "Lương", "FULL", null, null, null, null, "Không có quyền.", true);

    [Fact]
    public void Csv_and_xlsx_hold_the_runs_values_as_values_and_text_as_text()
    {
        var doc = Doc(Kpi, Table, Denied);
        var exporter = new ReportExporter(new ExcelTemplateReader());
        var csv = exporter.Csv(doc);
        Assert.Equal(Encoding.UTF8.GetPreamble(), csv[..3]);
        var text = Encoding.UTF8.GetString(csv[3..]);
        Assert.Contains("Chi phí cam kết,121500000", text);
        Assert.Contains("'=cmd|' /C calc'!A0,2000.5", text);
        Assert.Contains("Tổng cộng,3000.5", text);
        Assert.Contains(ReportExportModel.DeniedNote, text);
        Assert.Contains("Nguyễn Văn Ánh", text);
        Assert.Contains("04/05/2026 09:00", text); // 02:00 UTC = 09:00 in Vietnam

        using var wb = new XLWorkbook(new MemoryStream(exporter.Xlsx(doc)));
        var ws = wb.Worksheet("Báo cáo");
        var injected = ws.CellsUsed().Single(c => c.GetString().StartsWith("=cmd"));
        Assert.False(injected.HasFormula);
        var amount = ws.CellsUsed().First(c => c.GetString() == "DA-01").CellRight();
        Assert.Equal(1_000m, amount.GetValue<decimal>());
        Assert.Equal("#,##0", amount.Style.NumberFormat.Format);
        var ratio = ws.CellsUsed().First(c => c.GetString() == "Tỷ lệ").CellRight();
        Assert.Equal(82.5m, ratio.GetValue<decimal>());
        Assert.Contains("%", ratio.Style.NumberFormat.Format);
        Assert.Contains(ws.CellsUsed(), c => c.GetString() == ReportExportModel.DeniedNote);
    }

    [Fact]
    public void Pdf_renders_vietnamese_text_numbers_and_page_numbers()
    {
        var rows = Enumerable.Range(1, 120).Select(i => new object?[] { $"DA-{i:000}", i * 1_000_000m }).ToList();
        var big = new SectionRun("t", "TABLE", "Theo dự án", "FULL", null, null, Result([Dim("PROJECT"), Measure("COST_COMMITTED", "Chi phí cam kết")], rows), null, null, false);
        var pdf = new ReportExporter(new ExcelTemplateReader()).Pdf(Doc(Kpi, big, Denied));
        using var doc = UglyToad.PdfPig.PdfDocument.Open(pdf);
        Assert.True(doc.NumberOfPages >= 3);
        var first = doc.GetPage(1).Text;
        Assert.Contains("Báo cáo chi phí – Đường số 1", first);
        Assert.Contains("Nguyễn Văn Ánh", first);
        Assert.Contains("121.500.000", first);
        Assert.Contains("82,5 %", first);
        Assert.Contains($"Trang 1/{doc.NumberOfPages}", first);
        var all = string.Join("\n", doc.GetPages().Select(p => p.Text));
        Assert.Contains("DA-120", all);
        Assert.Contains("120.000.000", all);
        Assert.Contains("Người nhận không có quyền xem", all);
    }

    [Fact]
    public void Template_fill_inserts_rows_and_moves_formulas_merges_and_chart_ranges_with_them()
    {
        static TemplateMapping Map(string block, int col, string target, string? code) => new(block, col, "", target, code, null, null, "HIGH", [], null);
        var mappings = new List<TemplateMapping>
        {
            Map("b1", TemplateLayoutBuilder.KpiIndexBase + 2, "MEASURE", "COST_COMMITTED"),
            Map("b1", TemplateLayoutBuilder.KpiIndexBase + 3, "MEASURE", "BUDGET_APPROVED"),
            Map("b2", 0, "IGNORE", null), Map("b2", 1, "DIMENSION", "PROJECT"), Map("b2", 2, "MEASURE", "BUDGET_APPROVED"),
            Map("b2", 3, "MEASURE", "COST_COMMITTED"), Map("b2", 4, "CALCULATION", null), Map("b2", 5, "CALCULATION", null),
            Map("b2", 6, "NONE", null), Map("b2", 7, "IGNORE", null),
        };
        var kpi = new SectionRun("b1", "KPI", null, "FULL", null, null,
            Result([Measure("COST_COMMITTED", "Chi phí cam kết"), Measure("BUDGET_APPROVED", "Ngân sách")], [[5m, 7m]]), null, null, false);
        var cols = new[] { Dim("PROJECT"), Label("PROJECT"), Measure("BUDGET_APPROVED", "NS"), Measure("COST_COMMITTED", "CK"), Measure("CT_B2_E", "Còn lại"),
            Measure("CT_B2_F", "Tỷ lệ", "PERCENT", 1) };
        var rows = Enumerable.Range(1, 4).Select(i => new object?[] { $"P{i}", $"Dự án {i}", i * 100m, i * 10m, i * 90m, 10m }).ToList();
        var table = new SectionRun("b2", "TABLE", null, "FULL", null, null, Result(cols, rows, [null, null, 1000m, 100m, 900m, 10m]), null, null, false);

        var fill = ExcelTemplateFiller.Fill(Doc(kpi, table), StudioTemplateTests.CostReport(), mappings, new ExcelTemplateReader());
        Assert.Contains(fill.Notes, n => n.Contains("Lãi vay"));
        using var x = SpreadsheetDocument.Open(new MemoryStream(fill.Content), false);
        var errors = new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(x).Select(e => $"{e.Path?.XPath}: {e.Description}").ToList();
        Assert.True(errors.Count == 0, string.Join("\n", errors));
        var part = x.WorkbookPart!.WorksheetParts.Single();
        var ws = part.Worksheet;
        string? V(string r) => ws.Descendants<Cell>().FirstOrDefault(c => c.CellReference == r) is { } c
            ? c.CellFormula is { } fm ? "=" + fm.Text : c.InlineString?.InnerText ?? c.CellValue?.Text : null;

        Assert.Equal(("5", "7"), (V("B3"), V("B4")));
        Assert.Equal(["1", "2", "3", "4"], new[] { V("A9"), V("A10"), V("A11"), V("A12") });
        Assert.Equal(["Dự án 1", "Dự án 2", "Dự án 3", "Dự án 4"], new[] { V("B9"), V("B10"), V("B11"), V("B12") });
        Assert.Equal(["100", "200", "300", "400"], new[] { V("C9"), V("C10"), V("C11"), V("C12") });
        Assert.Equal("360", V("E12"));
        Assert.True(string.IsNullOrEmpty(V("G11")));
        // the total row moved from 11 to 13 and its SUM grew with the inserted rows
        Assert.Equal("Tổng cộng", V("B13"));
        Assert.Equal("=SUM(C9:C12)", V("C13"));
        Assert.Equal("=SUM(E9:E12)", V("E13"));
        // rows are in order, each cell reference matches its row
        var rowIdx = ws.Descendants<Row>().Select(r => r.RowIndex!.Value).ToList();
        Assert.Equal(rowIdx.OrderBy(i => i), rowIdx);
        Assert.All(ws.Descendants<Row>(), r => Assert.All(r.Elements<Cell>(), c => Assert.EndsWith(r.RowIndex!.Value.ToString(), c.CellReference!.Value)));
        // the merged header above is untouched; the chart now covers the four rows and has no stale cache
        Assert.Contains(ws.Descendants<MergeCell>(), m => m.Reference == "C7:D7");
        var formulas = part.DrawingsPart!.ChartParts.Single().ChartSpace.Descendants<C.Formula>().Select(f => f.Text).ToList();
        Assert.Contains("'Báo cáo'!$D$9:$D$12", formulas);
        Assert.Contains("'Báo cáo'!$B$9:$B$12", formulas);
        Assert.Contains("'Báo cáo'!$D$8", formulas);
        Assert.Empty(part.DrawingsPart.ChartParts.Single().ChartSpace.Descendants<C.StringCache>());
        Assert.True(x.WorkbookPart.Workbook.CalculationProperties!.FullCalculationOnLoad!.Value);
        // the template's sample values are gone
        var all = string.Join("|", ws.Descendants<Cell>().Select(c => c.CellValue?.Text ?? c.InlineString?.InnerText));
        Assert.DoesNotContain("123456", all);
        Assert.DoesNotContain("Dự án mẫu", all);
    }

    [Fact]
    public void Template_fill_leaves_everything_empty_for_a_denied_or_missing_section()
    {
        var fill = ExcelTemplateFiller.Fill(Doc(Denied), StudioTemplateTests.CostReport(), [], new ExcelTemplateReader());
        Assert.Equal(2, fill.Notes.Count(n => n.Contains("để trống")));
        using var x = SpreadsheetDocument.Open(new MemoryStream(fill.Content), false);
        var all = string.Join("|", x.WorkbookPart!.WorksheetParts.Single().Worksheet.Descendants<Cell>().Select(c => c.CellValue?.Text ?? c.InlineString?.InnerText));
        Assert.DoesNotContain("123456", all);
        Assert.DoesNotContain("999999", all);
        Assert.DoesNotContain("500", all);
        Assert.DoesNotContain("Dự án mẫu", all);
    }
}

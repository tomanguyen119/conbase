using Conbase.Application.Analytics.Semantic;
using Conbase.Infrastructure.Contracts;
using Conbase.Shared;

namespace Conbase.Tests.Unit;

/// <summary>Report Studio phase 5: formula translation (text only), layout detection and the package checks of the Excel reader.</summary>
public class TemplateIntelligenceTests
{
    private static readonly Dictionary<int, string> Codes = new() { [2] = "BUDGET_APPROVED", [3] = "COST_COMMITTED", [4] = "CT_B1_E" };

    [Theory]
    [InlineData("=C9-D9", "[BUDGET_APPROVED] - [COST_COMMITTED]")]
    [InlineData("$C$9 - $D9", "[BUDGET_APPROVED] - [COST_COMMITTED]")]
    [InlineData("D9/C9*100", "[COST_COMMITTED] / [BUDGET_APPROVED] * 100")]
    [InlineData("SUM(C9:E9)", "([BUDGET_APPROVED] + [COST_COMMITTED] + [CT_B1_E])")]
    [InlineData("sum(C9,D9)*10%", "([BUDGET_APPROVED] + [COST_COMMITTED]) * (10 / 100)")]
    [InlineData("(C9-D9)/C9", "([BUDGET_APPROVED] - [COST_COMMITTED]) / [BUDGET_APPROVED]")]
    public void Same_row_arithmetic_is_translated(string formula, string expected) =>
        Assert.Equal(expected, TemplateFormula.Translate(formula, 9, Codes).Expression);

    [Theory]
    [InlineData("C10-D9", "dòng khác")]
    [InlineData("Sheet2!C9", "sheet khác")]
    [InlineData("IF(C9>0,D9,0)", "hàm IF")]
    [InlineData("VLOOKUP(C9,A1:B5,2)", "hàm VLOOKUP")]
    [InlineData("C9:D9", "chỉ được dùng trong SUM")]
    [InlineData("SUM(C9:D10)", "dòng khác")]
    [InlineData("F9*2", "cột F chưa ánh xạ")]
    [InlineData("(C9-D9", "đóng ngoặc")]
    [InlineData("C9-D9)", "mở ngoặc")]
    [InlineData("100*2", "không dùng cột")]
    [InlineData("C9&D9", "không hỗ trợ")]
    [InlineData("C9,D9", "dấu phẩy")]
    public void Anything_else_is_refused_with_the_reason(string formula, string reason)
    {
        var r = TemplateFormula.Translate(formula, 9, Codes);
        Assert.Null(r.Expression);
        Assert.Contains(reason, r.Error);
    }

    private static TemplateCell T(int c, string s) => new(c, s, null, false);
    private static TemplateCell N(int c, decimal v) => new(c, v.ToString(System.Globalization.CultureInfo.InvariantCulture), null, true);
    private static TemplateCell F(int c, string f, decimal v) => new(c, v.ToString(System.Globalization.CultureInfo.InvariantCulture), f, true);

    [Fact]
    public void Layout_finds_kpi_pairs_tables_total_rows_and_keeps_no_numbers()
    {
        var rows = new List<IReadOnlyList<TemplateCell>>
        {
            new[] { T(0, "Báo cáo tháng") },
            new[] { T(0, "Doanh thu ghi nhận"), N(1, 123m) },
            new[] { T(0, "Tiền đã thu"), F(1, "B2*0.9", 110m) },
            Array.Empty<TemplateCell>(),
            new[] { T(0, "Tháng"), T(1, "Chi phí thực tế"), T(2, "Chênh lệch") },
            new[] { T(0, "01/2026"), N(1, 5m), F(2, "B6-1", 4m) },
            new[] { T(0, "Tổng"), F(1, "SUM(B6:B6)", 5m) },
        };
        var layout = TemplateLayoutBuilder.Build(new TemplateWorkbook([new TemplateSheet("S", rows, [])], [], []));
        Assert.Equal(["KPI", "TABLE"], layout.Blocks.Select(b => b.Kind));
        Assert.Equal("Báo cáo tháng", layout.Blocks[0].Title);
        Assert.Equal(["Doanh thu ghi nhận", "Tiền đã thu"], layout.Blocks[0].Columns.Select(c => c.Header));
        Assert.Equal("B2*0.9", layout.Blocks[0].Columns[1].Formula);
        var t = layout.Blocks[1];
        Assert.True(t.HasTotalRow);
        Assert.Equal(["TEXT", "NUMBER", "FORMULA"], t.Columns.Select(c => c.Kind));
        Assert.Equal(6, t.Columns[2].FormulaRow);
        Assert.Equal(["01/2026"], t.RowLabels);
        Assert.All(layout.Blocks.SelectMany(b => b.Columns), c => Assert.DoesNotContain("123", c.Header));

        var none = TemplateLayoutBuilder.Build(new TemplateWorkbook([new TemplateSheet("S", [new[] { N(0, 1m) }], [])], [], []));
        Assert.Empty(none.Blocks);
        Assert.Contains("Không tìm thấy", none.Notes.Last());
    }

    [Theory]
    [InlineData("Chi phí", "chi phi")]
    [InlineData("  ĐƠN VỊ TÍNH ", "don vi tinh")]
    [InlineData("Tỷ lệ (%)", "ty le %")]
    public void Headers_are_compared_without_accents_case_or_punctuation(string header, string expected) =>
        Assert.Equal(expected, TemplateMapper.Normalize(header));

    [Fact]
    public void Chart_category_ranges_are_read_only_on_the_same_sheet()
    {
        Assert.Equal(1, ExcelTemplateReader.CategoryColumn("'Báo cáo'!$B$9:$B$10", "Báo cáo"));
        Assert.Null(ExcelTemplateReader.CategoryColumn("Khac!$B$9:$B$10", "Báo cáo"));
        Assert.Equal(27, ExcelTemplateReader.CategoryColumn("$AB$2:$AB$5", "S"));
    }

    [Fact]
    public void Packages_that_are_not_plain_xlsx_are_refused_before_parsing()
    {
        Assert.Throws<ValidationException>(() => new ExcelTemplateReader().Read("not a zip"u8.ToArray()));
        using var ms = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, true))
        using (var w = new StreamWriter(zip.CreateEntry("[Content_Types].xml").Open()))
            w.Write("<Types><Override ContentType=\"application/vnd.ms-excel.sheet.macroEnabled.main+xml\"/></Types>");
        var e = Assert.Throws<ValidationException>(() => new ExcelTemplateReader().Read(ms.ToArray()));
        Assert.Contains("macro", e.Message);
    }
}

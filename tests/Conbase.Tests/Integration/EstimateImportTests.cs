using System.Net;
using System.Net.Http.Headers;
using Conbase.Application.Documents;
using Conbase.Application.Estimates;
using Conbase.Application.Sales;
using Conbase.Application.Tenders;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// H-07 (B1): an Excel BOQ whose quantity / unit price cells hold formula results with many decimals (e.g. 18.849539999999998) is imported – the value
/// is rounded to the allowed precision (6 / 4 decimals, MidpointRounding.AwayFromZero) and the preview shows a per-row warning. Only a truly invalid
/// value (too large) blocks its row, and the preview and the import agree on which rows are imported.
/// </summary>
[Collection("api")]
public class EstimateImportTests(ConbaseFactory f)
{
    /// <summary>The preview as JSON, read with the warnings field (independent of the server record shape).</summary>
    public sealed record PreviewRow(int RowNo, string ItemNo, string ItemType, string Description, long? UomId, decimal? Quantity, decimal? UnitPrice,
        List<string> Issues, List<string>? Warnings);
    public sealed record Preview(long BoqId, List<PreviewRow> Rows, int Importable, int WithIssues);

    private static MultipartFormDataContent Upload(byte[] bytes, string fileName, long tenderId)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", fileName);
        form.Add(new StringContent("BOQ"), "title");
        form.Add(new StringContent("TENDER"), "category");
        form.Add(new StringContent("INTERNAL"), "confidentiality");
        form.Add(new StringContent("tnd.TenderPackage"), "entityName");
        form.Add(new StringContent(tenderId.ToString()), "entityId");
        return form;
    }

    private static readonly object?[][] FormulaSheet =
    [
        ["STT", "Nội dung công việc", "Đơn vị", "Khối lượng", "Đơn giá"],
        ["A", "PHẦN MÓNG", null, null, null],
        // =2*3.14159*0.25*12 stored by Excel as 18.849539999999998; a unit price that is a formula result with 9 decimals
        ["1", "Bê tông cọc tròn", "m3", 18.849539999999998m, 1_850_000.123456789m],
        // exactly half way at the 7th decimal: AwayFromZero → 2.000001 (banker's rounding would give 2.000000)
        ["2", "Đắp đất hoàn trả", "m3", 2.0000005m, 100_000.00005m],
        // truly invalid: larger than the allowed quantity – only this row is refused
        ["3", "Cọc khoan nhồi", "m3", 99_999_999_999_999m, 1m],
    ];

    [Fact]
    public async Task Formula_results_with_many_decimals_are_rounded_with_a_warning_and_only_invalid_rows_are_refused()
    {
        var admin = await f.LoginAsync();
        var investor = await TestData.CreateInvestorAsync(admin);
        var tender = await admin.OkAsync(admin.PostAsync<TenderDetail>("/api/tenders", new
        {
            packageName = "Gói thầu nhập BOQ", investorPartnerId = investor.Id, estimatedValue = 5_000_000_000m, plannedBudget = 0m,
            bidSecurityAmount = 100_000_000m, submissionDeadline = DateTime.UtcNow.AddDays(20), contractType = "LUMP_SUM",
        }));
        var boq = await admin.OkAsync(admin.PostAsync<BoqDetail>("/api/boqs", new { boqName = "BOQ công thức", boqType = "TENDER", tenderPackageId = tender.Id, currencyCode = "VND" }));
        var doc = await admin.OkAsync(admin.SendFormAsync<DocumentDetail>("/api/documents", Upload(TenderIntelligenceTests.Xlsx("KL", FormulaSheet), "boq-cong-thuc.xlsx", tender.Id)));

        // ---- preview: rounded values, a warning per rounded row, the too-large row is an error and not importable
        var preview = await admin.OkAsync(admin.PostAsync<Preview>($"/api/boqs/{boq.Id}/import/preview", new { documentId = doc.Id }));
        Assert.Equal(4, preview.Rows.Count);
        var pile = preview.Rows.Single(r => r.ItemNo == "1");
        Assert.Equal(18.84954m, pile.Quantity);
        Assert.Equal(1_850_000.1235m, pile.UnitPrice);
        Assert.Empty(pile.Issues);
        Assert.NotNull(pile.Warnings);
        Assert.Contains(pile.Warnings!, w => w.Contains("Khối lượng") && w.Contains("làm tròn"));
        Assert.Contains(pile.Warnings!, w => w.Contains("Đơn giá") && w.Contains("làm tròn"));
        var fill = preview.Rows.Single(r => r.ItemNo == "2");
        Assert.Equal(2.000001m, fill.Quantity);
        Assert.Equal(100_000.0001m, fill.UnitPrice);
        var huge = preview.Rows.Single(r => r.ItemNo == "3");
        Assert.Contains(huge.Issues, i => i.Contains("quá lớn"));
        Assert.Equal(3, preview.Importable); // section + the two rounded rows

        // ---- import: exactly what the preview said – two rows imported with the rounded values, the invalid row skipped (not the whole file)
        var result = await admin.OkAsync(admin.PostAsync<BoqImportResult>($"/api/boqs/{boq.Id}/import", new { documentId = doc.Id, sheetName = "KL" }));
        Assert.Equal((2, 1, 1), (result.Imported, result.Sections, result.Skipped));
        Assert.Contains(huge.RowNo, result.SkippedRows);
        var detail = await admin.OkAsync(admin.GetAsync<BoqDetail>($"/api/boqs/{boq.Id}"));
        var p = detail.Items.Single(i => i.ItemNo == "1");
        Assert.Equal((18.84954m, 1_850_000.1235m), (p.Quantity, p.UnitPrice));
        Assert.Equal(2.000001m, detail.Items.Single(i => i.ItemNo == "2").Quantity);
        Assert.DoesNotContain(detail.Items, i => i.ItemNo == "3");
        Assert.Equal(Math.Round(18.84954m * 1_850_000.1235m, 4) + Math.Round(2.000001m * 100_000.0001m, 4), detail.TotalAmount);
    }
}

using Conbase.Application.Construction;
using Conbase.Application.Inventory;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// W2-06 (D1-06 rủi ro còn lại): a receipt line passed "with conditions" (CONDITIONAL) or failed carries the findings of the completed incoming
/// inspection (the condition / the reason) so the stock document can show them; PASSED and PENDING lines carry none.
/// </summary>
[Collection("api")]
public class InventoryQcConditionTests(ConbaseFactory f)
{
    private async Task<(ApiClient Admin, long ProjectId, StockDocDetail Receipt)> ReceivedAsync(string tag)
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var steel = await Commercial.ActiveMaterialAsync(admin, "Thép ĐK " + tag);
        var (supplier, _) = await Commercial.SupplierAsync(f, admin, "NCC ĐK " + tag);
        var po = await Ops.ApprovedPoAsync(admin, director, project.Id, supplier.PartnerId, steel.Id, 20m, 15_000m);
        var site = await Ops.WarehouseAsync(admin, "SITE", project.Id, "Kho ĐK " + tag);
        var receipt = await admin.OkAsync(admin.PostAsync<StockDocDetail>($"/api/stock-documents/from-po/{po.Id}", new { warehouseId = site.Id }));
        return (admin, project.Id, await Ops.PostAsync(admin, receipt));
    }

    private static async Task InspectAsync(ApiClient api, long projectId, long receiptId, string result, string? findings)
    {
        var insp = await api.OkAsync(api.PostAsync<InspectionDto>($"/api/projects/{projectId}/inspections",
            new { inspectionType = "MATERIAL_INCOMING", stockDocumentId = receiptId }));
        await api.OkAsync(api.PostAsync<InspectionDto>($"/api/inspections/{insp.Id}/complete", new { result, findings }));
    }

    [Theory]
    [InlineData("CONDITIONAL", "CONDITIONAL", "Chỉ dùng cho kết cấu phụ")]
    [InlineData("FAIL", "FAILED", "Sai mác thép")]
    [InlineData("PASS", "PASSED", null)]
    public async Task Receipt_line_shows_the_condition_of_its_inspection(string result, string qc, string? expected)
    {
        var (admin, projectId, receipt) = await ReceivedAsync(result);
        Assert.Null(receipt.Lines.Single().QcFindings); // PENDING: nothing yet
        await InspectAsync(admin, projectId, receipt.Id, result, expected);
        var line = (await admin.OkAsync(admin.GetAsync<StockDocDetail>($"/api/stock-documents/{receipt.Id}"))).Lines.Single();
        Assert.Equal(qc, line.QcStatus);
        Assert.Equal(expected, line.QcFindings);
    }
}

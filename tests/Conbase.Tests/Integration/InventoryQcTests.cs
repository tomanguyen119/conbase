using Conbase.Application.Construction;
using Conbase.Application.Inventory;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Q3 / BUG-01 (H-04): material whose incoming inspection FAILED is held in stock – it cannot be issued to a project or moved to an ordinary warehouse,
/// only moved to a quarantine warehouse, returned to the supplier or written off. CONDITIONAL is issuable and kept as its own QC status (BUG-09).
/// A receipt without an inspection result (PENDING) stays issuable: the system has no "QC required" flag per material or warehouse.
/// </summary>
[Collection("api")]
public class InventoryQcTests(ConbaseFactory f)
{
    private sealed record Setup(ApiClient Admin, long ProjectId, long MaterialId, long PoId, long PoLineId, WarehouseDetail Site, StockDocDetail Receipt);

    private async Task<Setup> ReceivedAsync(decimal qty)
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var steel = await Commercial.ActiveMaterialAsync(admin, "Thép QC");
        var (supplier, _) = await Commercial.SupplierAsync(f, admin, "NCC Thép QC");
        var po = await Ops.ApprovedPoAsync(admin, director, project.Id, supplier.PartnerId, steel.Id, qty, 15_000m);
        var site = await Ops.WarehouseAsync(admin, "SITE", project.Id, "Kho công trường QC");
        var receipt = await admin.OkAsync(admin.PostAsync<StockDocDetail>($"/api/stock-documents/from-po/{po.Id}", new { warehouseId = site.Id }));
        receipt = await Ops.PostAsync(admin, receipt);
        Assert.Equal("PENDING", receipt.Lines.Single().QcStatus);
        return new Setup(admin, project.Id, steel.Id, po.Id, po.Lines.Single().Id, site, receipt);
    }

    private static async Task<InspectionDto> InspectAsync(ApiClient api, long projectId, long receiptId, string result, string? findings)
    {
        var insp = await api.OkAsync(api.PostAsync<InspectionDto>($"/api/projects/{projectId}/inspections",
            new { inspectionType = "MATERIAL_INCOMING", stockDocumentId = receiptId }));
        return await api.OkAsync(api.PostAsync<InspectionDto>($"/api/inspections/{insp.Id}/complete", new { result, findings }));
    }

    /// <summary>Creates and posts a document; the refusal comes from the draft check or from posting.</summary>
    private static async Task<ApiClient.Result<StockDocDetail>> TryDocAsync(ApiClient api, object body)
    {
        var draft = await api.PostAsync<StockDocDetail>("/api/stock-documents", body);
        return draft.Error is not null ? draft : await api.PostAsync<StockDocDetail>($"/api/stock-documents/{draft.Data!.Id}/post", null);
    }

    [Fact]
    public async Task Failed_qc_stock_cannot_be_issued_or_transferred_except_to_quarantine_or_back_to_the_supplier()
    {
        var s = await ReceivedAsync(50m);
        var admin = s.Admin;
        // fungible stock: 30 more of the same material (no lot) from opening stock that passed no inspection
        await Ops.DocAsync(admin, new
        {
            docType = "RECEIPT", warehouseId = s.Site.Id, reason = "Tồn đầu kỳ", lines = new[] { new { materialId = s.MaterialId, quantity = 30m, unitCost = 15_000m } },
        });
        await InspectAsync(admin, s.ProjectId, s.Receipt.Id, "FAIL", "Thép sai mác, chứng chỉ không khớp");
        var receipt = await admin.OkAsync(admin.GetAsync<StockDocDetail>($"/api/stock-documents/{s.Receipt.Id}"));
        Assert.Equal("FAILED", receipt.Lines.Single().QcStatus);
        var bal = (await Ops.BalanceAsync(admin, s.Site.Id, s.MaterialId))!;
        Assert.Equal((80m, 50m), (bal.Quantity, bal.QcHoldQuantity));

        // only the 30 units not on hold can be issued to the project
        var tooMuch = await TryDocAsync(admin, new { docType = "ISSUE", warehouseId = s.Site.Id, lines = new[] { new { materialId = s.MaterialId, quantity = 31m } } });
        Assert.Equal("QC_HOLD", tooMuch.Error?.Code);
        await Ops.DocAsync(admin, new { docType = "ISSUE", warehouseId = s.Site.Id, lines = new[] { new { materialId = s.MaterialId, quantity = 30m } } });

        // the held units cannot go to an ordinary warehouse …
        var central = await Ops.WarehouseAsync(admin, "CENTRAL", null, "Kho tổng QC");
        var toCentral = await TryDocAsync(admin, new
        {
            docType = "TRANSFER_OUT", warehouseId = s.Site.Id, counterWarehouseId = central.Id, lines = new[] { new { materialId = s.MaterialId, quantity = 10m } },
        });
        Assert.Equal("QC_HOLD", toCentral.Error?.Code);
        // … but can be moved to a quarantine warehouse, from which nothing is issued to a project or moved back to an ordinary warehouse
        var quarantine = await Ops.WarehouseAsync(admin, "QUARANTINE", null, "Kho cách ly");
        await Ops.DocAsync(admin, new
        {
            docType = "TRANSFER_OUT", warehouseId = s.Site.Id, counterWarehouseId = quarantine.Id, lines = new[] { new { materialId = s.MaterialId, quantity = 20m } },
        });
        bal = (await Ops.BalanceAsync(admin, s.Site.Id, s.MaterialId))!;
        Assert.Equal((30m, 30m), (bal.Quantity, bal.QcHoldQuantity));
        var fromQuarantine = await admin.PostAsync<StockDocDetail>("/api/stock-documents", new
        {
            docType = "ISSUE", warehouseId = quarantine.Id, projectId = s.ProjectId, lines = new[] { new { materialId = s.MaterialId, quantity = 1m } },
        });
        Assert.Equal("QC_QUARANTINE", fromQuarantine.Error?.Code);
        var backOut = await admin.PostAsync<StockDocDetail>("/api/stock-documents", new
        {
            docType = "TRANSFER_OUT", warehouseId = quarantine.Id, counterWarehouseId = central.Id, lines = new[] { new { materialId = s.MaterialId, quantity = 1m } },
        });
        Assert.Equal("QC_QUARANTINE", backOut.Error?.Code);

        // the rest goes back to the supplier: the hold is released with the stock
        await Ops.DocAsync(admin, new
        {
            docType = "RETURN_TO_SUPPLIER", warehouseId = s.Site.Id, poId = s.PoId, reason = "Không đạt QC",
            lines = new[] { new { materialId = s.MaterialId, quantity = 30m, poLineId = s.PoLineId } },
        });
        Assert.Equal(0m, (await Ops.BalanceAsync(admin, s.Site.Id, s.MaterialId))?.Quantity ?? 0m);
        // and the quarantined units go back to the supplier from the quarantine warehouse
        await Ops.DocAsync(admin, new
        {
            docType = "RETURN_TO_SUPPLIER", warehouseId = quarantine.Id, poId = s.PoId, reason = "Không đạt QC",
            lines = new[] { new { materialId = s.MaterialId, quantity = 20m, poLineId = s.PoLineId } },
        });
        var recon = await admin.OkAsync(admin.GetAsync<StockReconciliation>("/api/inventory/reconciliation"));
        Assert.True(recon.Reconciled);
    }

    [Fact]
    public async Task Conditional_qc_is_issuable_and_kept_as_its_own_status()
    {
        var s = await ReceivedAsync(20m);
        var insp = await InspectAsync(s.Admin, s.ProjectId, s.Receipt.Id, "CONDITIONAL", "Dùng cho kết cấu phụ, không dùng cho dầm chính");
        Assert.Equal("CONDITIONAL", insp.Result);
        var receipt = await s.Admin.OkAsync(s.Admin.GetAsync<StockDocDetail>($"/api/stock-documents/{s.Receipt.Id}"));
        Assert.Equal("CONDITIONAL", receipt.Lines.Single().QcStatus);
        Assert.Equal(0m, (await Ops.BalanceAsync(s.Admin, s.Site.Id, s.MaterialId))!.QcHoldQuantity);
        await Ops.DocAsync(s.Admin, new { docType = "ISSUE", warehouseId = s.Site.Id, lines = new[] { new { materialId = s.MaterialId, quantity = 20m } } });
    }

    [Fact]
    public async Task Receipt_waiting_for_inspection_stays_issuable_and_a_later_fail_holds_only_what_is_left()
    {
        var s = await ReceivedAsync(20m);
        // no "QC required" flag exists: PENDING does not block (unchanged behaviour)
        await Ops.DocAsync(s.Admin, new { docType = "ISSUE", warehouseId = s.Site.Id, lines = new[] { new { materialId = s.MaterialId, quantity = 15m } } });
        // a draft saved before the result is refused when posted after it
        var early = await s.Admin.OkAsync(s.Admin.PostAsync<StockDocDetail>("/api/stock-documents", new
        {
            docType = "ISSUE", warehouseId = s.Site.Id, lines = new[] { new { materialId = s.MaterialId, quantity = 5m } },
        }));
        await InspectAsync(s.Admin, s.ProjectId, s.Receipt.Id, "FAIL", "Gỉ sét");
        var bal = (await Ops.BalanceAsync(s.Admin, s.Site.Id, s.MaterialId))!;
        Assert.Equal((5m, 5m), (bal.Quantity, bal.QcHoldQuantity));
        Assert.Equal("QC_HOLD", (await s.Admin.PostAsync<StockDocDetail>($"/api/stock-documents/{early.Id}/post", null)).Error?.Code);
        // a write-off of the failed units is allowed and releases the hold
        await Ops.DocAsync(s.Admin, new { docType = "DAMAGE", warehouseId = s.Site.Id, reason = "Hủy hàng không đạt", lines = new[] { new { materialId = s.MaterialId, quantity = 5m } } });
        Assert.Equal(0m, (await Ops.BalanceAsync(s.Admin, s.Site.Id, s.MaterialId))?.Quantity ?? 0m);
    }
}

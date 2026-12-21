using System.Net;
using Conbase.Application.Inventory;
using Conbase.Application.Materials;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Concurrent postings against the last stock, the serial check under the warehouse lock (CX-02) and the stock-count freeze limited to the materials
/// whose differences wait for approval (M-21 / BUG-06).
/// </summary>
[Collection("api")]
public class InventoryConcurrencyTests(ConbaseFactory f)
{
    private static async Task<StockDocDetail> DraftAsync(ApiClient api, object body) =>
        await api.OkAsync(api.PostAsync<StockDocDetail>("/api/stock-documents", body));

    [Fact]
    public async Task Two_parallel_issues_of_the_last_stock_post_only_one()
    {
        var admin = await f.LoginAsync();
        var other = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var cement = await Commercial.ActiveMaterialAsync(admin, "Xi măng song song", "BAO");
        var site = await Ops.WarehouseAsync(admin, "SITE", project.Id, "Kho song song");
        await Ops.DocAsync(admin, new { docType = "RECEIPT", warehouseId = site.Id, reason = "Tồn đầu kỳ", lines = new[] { new { materialId = cement.Id, quantity = 5m, unitCost = 90_000m } } });

        for (var round = 0; round < 3; round++)
        {
            if (round > 0)
                await Ops.DocAsync(admin, new { docType = "RECEIPT", warehouseId = site.Id, reason = "Nhập thêm", lines = new[] { new { materialId = cement.Id, quantity = 5m, unitCost = 90_000m } } });
            var a = await DraftAsync(admin, new { docType = "ISSUE", warehouseId = site.Id, lines = new[] { new { materialId = cement.Id, quantity = 5m } } });
            var b = await DraftAsync(other, new { docType = "ISSUE", warehouseId = site.Id, lines = new[] { new { materialId = cement.Id, quantity = 5m } } });
            var results = await Task.WhenAll(
                admin.PostAsync<StockDocDetail>($"/api/stock-documents/{a.Id}/post", null),
                other.PostAsync<StockDocDetail>($"/api/stock-documents/{b.Id}/post", null));
            Assert.Single(results, r => r.Status == HttpStatusCode.OK);
            var failed = Assert.Single(results, r => r.Status != HttpStatusCode.OK);
            Assert.Equal("INSUFFICIENT_STOCK", failed.Error?.Code);
            Assert.Equal(0m, (await Ops.BalanceAsync(admin, site.Id, cement.Id))?.Quantity ?? 0m);
        }
        var summary = await Procurement.SummaryAsync(admin, project.Id);
        Assert.Equal(3 * 5m * 90_000m, summary.StockIncurredLedger);
        Assert.True(summary.StockReconciled);
        Assert.True((await admin.OkAsync(admin.GetAsync<StockReconciliation>("/api/inventory/reconciliation"))).Reconciled);
    }

    /// <summary>
    /// CX-02: units of a serial-managed material leaving without serials must come from the stock that has none. The check runs under the warehouse
    /// lock, so two parallel issues cannot both take the same unserialised units and leave serials "in stock" in an empty warehouse.
    /// </summary>
    [Fact]
    public async Task Parallel_issues_without_serials_cannot_both_take_the_unserialised_units()
    {
        var admin = await f.LoginAsync();
        var other = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        for (var round = 0; round < 3; round++)
        {
            var gen = await Commercial.ActiveMaterialAsync(admin, "Máy phát song song", "CAI");
            var site = await Ops.WarehouseAsync(admin, "SITE", project.Id, "Kho serial song song");
            await Ops.DocAsync(admin, new { docType = "RECEIPT", warehouseId = site.Id, reason = "Tồn đầu kỳ", lines = new[] { new { materialId = gen.Id, quantity = 2m, unitCost = 1_000_000m } } });
            await admin.OkAsync(admin.PutAsync<MaterialDetail>($"/api/materials/{gen.Id}", new
            {
                materialName = gen.MaterialName, categoryId = gen.CategoryId, baseUomId = gen.BaseUomId, trackSerial = true, rowVersion = gen.RowVersion,
            }));
            var p = TestData.Unique("PG");
            await Ops.DocAsync(admin, new
            {
                docType = "RECEIPT", warehouseId = site.Id, reason = "Mua thêm",
                lines = new[] { new { materialId = gen.Id, quantity = 2m, unitCost = 1_000_000m, serialNos = new[] { p + "-1", p + "-2" } } },
            });
            var a = await DraftAsync(admin, new { docType = "ISSUE", warehouseId = site.Id, lines = new[] { new { materialId = gen.Id, quantity = 2m } } });
            var b = await DraftAsync(other, new { docType = "ISSUE", warehouseId = site.Id, lines = new[] { new { materialId = gen.Id, quantity = 2m } } });
            var results = await Task.WhenAll(
                admin.PostAsync<StockDocDetail>($"/api/stock-documents/{a.Id}/post", null),
                other.PostAsync<StockDocDetail>($"/api/stock-documents/{b.Id}/post", null));
            Assert.Single(results, r => r.Status == HttpStatusCode.OK);
            Assert.Equal("SERIAL_REQUIRED", Assert.Single(results, r => r.Status != HttpStatusCode.OK).Error?.Code);
            var inStock = await admin.OkAsync(admin.GetAsync<PagedResult<SerialItem>>($"/api/inventory/serials?materialId={gen.Id}&warehouseId={site.Id}"));
            Assert.Equal(2m, (await Ops.BalanceAsync(admin, site.Id, gen.Id))?.Quantity ?? 0m);
            Assert.Equal(2, inStock.Items.Count(s => s.Status == "IN_STOCK"));
        }
    }

    /// <summary>
    /// M-21 / BUG-06: while a count with differences waits for approval only the materials (and lots) with differences stay frozen; the others can be
    /// received and issued. A rejected count reopens with the book and counted quantities of the moved materials carried forward.
    /// </summary>
    [Fact]
    public async Task Pending_count_freezes_only_the_materials_with_differences()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var a = await Commercial.ActiveMaterialAsync(admin, "Xi măng đóng băng", "BAO");
        var b = await Commercial.ActiveMaterialAsync(admin, "Cát đóng băng", "M3");
        var site = await Ops.WarehouseAsync(admin, "SITE", project.Id, "Kho kiểm kê từng phần");
        await Ops.DocAsync(admin, new { docType = "RECEIPT", warehouseId = site.Id, reason = "Tồn đầu kỳ", lines = new[]
        {
            new { materialId = a.Id, quantity = 100m, unitCost = 90_000m }, new { materialId = b.Id, quantity = 50m, unitCost = 300_000m },
        } });

        var count = await admin.OkAsync(admin.PostAsync<StockCountDetail>("/api/stock-counts", new { warehouseId = site.Id }));
        // while counting, the whole warehouse is frozen (unchanged)
        var during = await DraftAsync(admin, new { docType = "ISSUE", warehouseId = site.Id, lines = new[] { new { materialId = b.Id, quantity = 1m } } });
        Assert.Equal("WAREHOUSE_COUNTING", (await admin.PostAsync<StockDocDetail>($"/api/stock-documents/{during.Id}/post", null)).Error?.Code);
        await admin.OkAsync(admin.PostAsync<StockDocDetail>($"/api/stock-documents/{during.Id}/cancel", new { reason = "Đang kiểm kê" }));
        await admin.OkAsync(admin.PutAsync<StockCountDetail>($"/api/stock-counts/{count.Id}/lines", new { lines = new[]
        {
            new { lineId = count.Lines.Single(l => l.MaterialId == a.Id).Id, countedQuantity = 97m }, new { lineId = count.Lines.Single(l => l.MaterialId == b.Id).Id, countedQuantity = 50m },
        } }));
        count = await admin.OkAsync(admin.PostAsync<StockCountDetail>($"/api/stock-counts/{count.Id}/complete", null));
        Assert.Equal("PENDING_APPROVAL", count.Status);

        // B has no difference: it moves; A waits for the approval
        await Ops.DocAsync(admin, new { docType = "ISSUE", warehouseId = site.Id, lines = new[] { new { materialId = b.Id, quantity = 10m } } });
        await Ops.DocAsync(admin, new { docType = "RECEIPT", warehouseId = site.Id, reason = "Nhập thêm", lines = new[] { new { materialId = b.Id, quantity = 4m, unitCost = 300_000m } } });
        var frozen = await DraftAsync(admin, new { docType = "ISSUE", warehouseId = site.Id, lines = new[] { new { materialId = a.Id, quantity = 1m } } });
        Assert.Equal("WAREHOUSE_COUNTING", (await admin.PostAsync<StockDocDetail>($"/api/stock-documents/{frozen.Id}/post", null)).Error?.Code);
        Assert.Equal("WAREHOUSE_COUNTING", (await admin.PostAsync<StockCountDetail>("/api/stock-counts", new { warehouseId = site.Id })).Error?.Code);

        // rejected → counting again; B's book and counted quantities follow the postings made meanwhile (no spurious difference)
        var tasks = await director.OkAsync(director.GetAsync<PagedResult<Conbase.Application.Workflow.TaskListItem>>("/api/workflow/tasks?pageSize=200"));
        var task = Assert.Single(tasks.Items, t => t.InstanceId == count.WorkflowInstanceId);
        await director.OkAsync(director.PostAsync<Conbase.Application.Workflow.InstanceDetail>($"/api/workflow/tasks/{task.TaskId}/act",
            new { action = "REJECT", comment = "Đếm lại xi măng" }));
        count = await admin.OkAsync(admin.GetAsync<StockCountDetail>($"/api/stock-counts/{count.Id}"));
        Assert.Equal("COUNTING", count.Status);
        var lb = count.Lines.Single(l => l.MaterialId == b.Id);
        Assert.Equal((44m, (decimal?)44m), (lb.SystemQuantity, lb.CountedQuantity));
        Assert.Equal(100m, count.Lines.Single(l => l.MaterialId == a.Id).SystemQuantity);

        count = await admin.OkAsync(admin.PostAsync<StockCountDetail>($"/api/stock-counts/{count.Id}/complete", null));
        await Commercial.ApproveAsync(director, count.WorkflowInstanceId!.Value);
        count = await admin.OkAsync(admin.GetAsync<StockCountDetail>($"/api/stock-counts/{count.Id}"));
        Assert.Equal("ADJUSTED", count.Status);
        var adj = await admin.OkAsync(admin.GetAsync<StockDocDetail>($"/api/stock-documents/{count.AdjustmentId}"));
        var line = Assert.Single(adj.Lines);
        Assert.Equal((a.Id, -3m), (line.MaterialId, line.Quantity));
        Assert.Equal(97m, (await Ops.BalanceAsync(admin, site.Id, a.Id))!.Quantity);
        Assert.Equal(44m, (await Ops.BalanceAsync(admin, site.Id, b.Id))!.Quantity);
        Assert.True((await admin.OkAsync(admin.GetAsync<StockReconciliation>("/api/inventory/reconciliation"))).Reconciled);
    }
}

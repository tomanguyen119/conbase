using System.Net;
using Conbase.Application.Construction;
using Conbase.Application.Equipment;
using Conbase.Application.Inventory;
using Conbase.Application.Projects;
using Conbase.Application.Purchasing;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>Phase-4 builders.</summary>
internal static class Ops
{
    /// <summary>Direct purchase order (no request), submitted and approved by the director.</summary>
    public static async Task<PoDetail> ApprovedPoAsync(ApiClient admin, ApiClient director, long projectId, long supplierId, long materialId, decimal qty, decimal price,
        string currencyCode = "VND")
    {
        var po = await admin.OkAsync(admin.PostAsync<PoDetail>("/api/purchase-orders", new
        {
            projectId, supplierPartnerId = supplierId, currencyCode,
            lines = new[] { new { materialId, quantity = qty, unitPrice = price, vatRate = 10m } },
        }));
        po = await admin.OkAsync(admin.PostAsync<PoDetail>($"/api/purchase-orders/{po.Id}/submit", null));
        await Commercial.ApproveAsync(director, po.WorkflowInstanceId!.Value);
        return await admin.OkAsync(admin.GetAsync<PoDetail>($"/api/purchase-orders/{po.Id}"));
    }

    public static Task<WarehouseDetail> WarehouseAsync(ApiClient api, string type, long? projectId, string name = "Kho") =>
        api.OkAsync(api.PostAsync<WarehouseDetail>("/api/warehouses", new { warehouseName = name + " " + TestData.Unique("W"), warehouseType = type, projectId }));

    public static async Task<StockDocDetail> PostAsync(ApiClient api, StockDocDetail doc) =>
        await api.OkAsync(api.PostAsync<StockDocDetail>($"/api/stock-documents/{doc.Id}/post", null));

    public static async Task<StockDocDetail> DocAsync(ApiClient api, object body) =>
        await PostAsync(api, await api.OkAsync(api.PostAsync<StockDocDetail>("/api/stock-documents", body)));

    public static async Task<BalanceItem?> BalanceAsync(ApiClient api, long warehouseId, long materialId) =>
        (await api.OkAsync(api.GetAsync<PagedResult<BalanceItem>>($"/api/inventory/balances?warehouseId={warehouseId}&materialId={materialId}"))).Items.SingleOrDefault();
}

[Collection("api")]
public class InventoryTests(ConbaseFactory f)
{
    /// <summary>V098: a count without differences closes at once; with differences its author cannot approve it, and the adjustment shows its net value.</summary>
    [Fact]
    public async Task Stock_count_with_differences_needs_another_approver_and_the_adjustment_shows_increase_decrease_and_net()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var a = await Commercial.ActiveMaterialAsync(admin, "Xi măng kiểm kê");
        var b = await Commercial.ActiveMaterialAsync(admin, "Cát kiểm kê");
        var w = await Ops.WarehouseAsync(admin, "CENTRAL", null, "Kho kiểm kê");
        await Ops.DocAsync(admin, new { docType = "RECEIPT", warehouseId = w.Id, reason = "Tồn đầu kỳ", lines = new[]
        {
            new { materialId = a.Id, quantity = 100m, unitCost = (decimal?)10_000m }, new { materialId = b.Id, quantity = 50m, unitCost = (decimal?)20_000m },
        } });

        // nothing different → completed directly, no approval
        var clean = await admin.OkAsync(admin.PostAsync<StockCountDetail>("/api/stock-counts", new { warehouseId = w.Id }));
        await admin.OkAsync(admin.PutAsync<StockCountDetail>($"/api/stock-counts/{clean.Id}/lines", new
        {
            lines = clean.Lines.Select(l => new { lineId = l.Id, countedQuantity = (decimal?)l.SystemQuantity }).ToArray(),
        }));
        clean = await admin.OkAsync(admin.PostAsync<StockCountDetail>($"/api/stock-counts/{clean.Id}/complete", null));
        Assert.Equal(("COMPLETED", (long?)null), (clean.Status, clean.WorkflowInstanceId));

        // a storekeeper who is also a director submits a count with differences: the engine refuses his own approval
        var keeper = await TestData.CreateUserAsync(f, admin, "thukho", [("WAREHOUSE", "TENANT", null), ("DIRECTOR", "TENANT", null)]);
        var keeperApi = await f.LoginAsync(keeper.UserName, TestData.Password);
        var count = await keeperApi.OkAsync(keeperApi.PostAsync<StockCountDetail>("/api/stock-counts", new { warehouseId = w.Id }));
        await keeperApi.OkAsync(keeperApi.PutAsync<StockCountDetail>($"/api/stock-counts/{count.Id}/lines", new
        {
            lines = new[]
            {
                new { lineId = count.Lines.Single(l => l.MaterialId == a.Id).Id, countedQuantity = 103m }, // +3 × 10.000
                new { lineId = count.Lines.Single(l => l.MaterialId == b.Id).Id, countedQuantity = 48m },  // −2 × 20.000
            },
        }));
        count = await keeperApi.OkAsync(keeperApi.PostAsync<StockCountDetail>($"/api/stock-counts/{count.Id}/complete", null));
        Assert.Equal("PENDING_APPROVAL", count.Status);
        var own = (await keeperApi.OkAsync(keeperApi.GetAsync<PagedResult<Conbase.Application.Workflow.TaskListItem>>("/api/workflow/tasks?pageSize=200")))
            .Items.SingleOrDefault(t => t.InstanceId == count.WorkflowInstanceId);
        if (own is not null)
            Assert.Equal(HttpStatusCode.Forbidden, (await keeperApi.PostAsync<Conbase.Application.Workflow.InstanceDetail>($"/api/workflow/tasks/{own.TaskId}/act",
                new { action = "APPROVE", comment = "tự duyệt" })).Status);
        Assert.Equal("PENDING_APPROVAL", (await admin.OkAsync(admin.GetAsync<StockCountDetail>($"/api/stock-counts/{count.Id}"))).Status);

        await Commercial.ApproveAsync(director, count.WorkflowInstanceId!.Value);
        count = await admin.OkAsync(admin.GetAsync<StockCountDetail>($"/api/stock-counts/{count.Id}"));
        Assert.Equal("ADJUSTED", count.Status);
        var adj = await admin.OkAsync(admin.GetAsync<StockDocDetail>($"/api/stock-documents/{count.AdjustmentId}"));
        // gross Σ|value| stays as before; increase, decrease and the signed net are shown separately
        Assert.Equal((70_000m, 30_000m, 40_000m, -10_000m), (adj.TotalAmount, adj.IncreaseAmount, adj.DecreaseAmount, adj.NetAmount));
        var listed = await admin.OkAsync(admin.GetAsync<PagedResult<StockDocListItem>>($"/api/stock-documents?warehouseId={w.Id}&docType=ADJUSTMENT"));
        Assert.Equal(-10_000m, Assert.Single(listed.Items).NetAmount);
        Assert.Equal(103m, (await Ops.BalanceAsync(admin, w.Id, a.Id))!.Quantity);
    }

    [Fact]
    public async Task Receipts_transfers_issues_and_counts_keep_balances_equal_to_the_stock_ledger_and_charge_the_project()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id);
        var steel = await Commercial.ActiveMaterialAsync(admin, "Thép D16");
        var (supplier, _) = await Commercial.SupplierAsync(f, admin, "NCC Thép kho");
        var po = await Ops.ApprovedPoAsync(admin, director, project.Id, supplier.PartnerId, steel.Id, 1000m, 15_000m);
        var central = await Ops.WarehouseAsync(admin, "CENTRAL", null, "Kho tổng");
        var site = await Ops.WarehouseAsync(admin, "SITE", project.Id, "Kho công trường");
        Assert.StartsWith("KHO-", central.WarehouseCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<WarehouseDetail>("/api/warehouses", new { warehouseName = "Thiếu dự án", warehouseType = "SITE" })).Status);

        // receipt from the PO: unit cost = PO price, quantities tracked on the PO line, no over-receipt
        var receipt = await admin.OkAsync(admin.PostAsync<StockDocDetail>($"/api/stock-documents/from-po/{po.Id}", new { warehouseId = central.Id }));
        Assert.Equal(("RECEIPT", "DRAFT", 1000m, 15_000m), (receipt.DocType, receipt.Status, receipt.Lines.Single().Quantity, receipt.Lines.Single().UnitCost));
        var poLine = po.Lines.Single();
        receipt = await admin.OkAsync(admin.PutAsync<StockDocDetail>($"/api/stock-documents/{receipt.Id}", new
        {
            docType = "RECEIPT", warehouseId = central.Id, poId = po.Id, rowVersion = receipt.RowVersion,
            lines = new[] { new { materialId = steel.Id, quantity = 600m, poLineId = poLine.Id, lotNo = "L-2026-01" } },
        }));
        receipt = await Ops.PostAsync(admin, receipt);
        Assert.Equal("POSTED", receipt.Status);
        Assert.Equal("PARTIALLY_RECEIVED", (await admin.OkAsync(admin.GetAsync<PoDetail>($"/api/purchase-orders/{po.Id}"))).Status);
        Assert.Equal("INVALID_STATUS", (await admin.PostAsync<StockDocDetail>($"/api/stock-documents/{receipt.Id}/cancel", new { reason = "x" })).Error!.Code);
        var over = await admin.PostAsync<StockDocDetail>("/api/stock-documents", new
        {
            docType = "RECEIPT", warehouseId = central.Id, poId = po.Id, lines = new[] { new { materialId = steel.Id, quantity = 401m, poLineId = poLine.Id } },
        });
        Assert.Equal("QTY_EXCEEDS_PO", over.Error!.Code);
        var rest = await admin.OkAsync(admin.PostAsync<StockDocDetail>($"/api/stock-documents/from-po/{po.Id}", new { warehouseId = central.Id }));
        Assert.Equal(400m, rest.Lines.Single().Quantity);
        await Ops.PostAsync(admin, rest);
        Assert.Equal("RECEIVED", (await admin.OkAsync(admin.GetAsync<PoDetail>($"/api/purchase-orders/{po.Id}"))).Status);
        Assert.Equal("PO_FULLY_RECEIVED", (await admin.PostAsync<StockDocDetail>($"/api/stock-documents/from-po/{po.Id}", new { warehouseId = central.Id })).Error!.Code);

        // return to supplier reduces the net received quantity
        await Ops.DocAsync(admin, new
        {
            docType = "RETURN_TO_SUPPLIER", warehouseId = central.Id, poId = po.Id, reason = "Hàng lỗi",
            lines = new[] { new { materialId = steel.Id, quantity = 50m, poLineId = poLine.Id } },
        });
        Assert.Equal("PARTIALLY_RECEIVED", (await admin.OkAsync(admin.GetAsync<PoDetail>($"/api/purchase-orders/{po.Id}"))).Status);
        var lot = receipt.Lines.Single().LotId!.Value;

        // moving average: opening stock at another price
        await Ops.DocAsync(admin, new
        {
            docType = "RECEIPT", warehouseId = central.Id, reason = "Tồn đầu kỳ", lines = new[] { new { materialId = steel.Id, quantity = 100m, unitCost = 18_000m } },
        });
        var all = await admin.OkAsync(admin.GetAsync<PagedResult<BalanceItem>>($"/api/inventory/balances?warehouseId={central.Id}"));
        Assert.Equal(2, all.Items.Count); // balances are kept per lot: lot L-2026-01 and the lotless batch
        Assert.Equal(600m + 350m + 100m, all.Items.Sum(b => b.Quantity)); // 1000 received − 50 returned + 100 opening
        Assert.Equal(600m * 15_000m + 350m * 15_000m + 100m * 18_000m, all.Items.Sum(b => b.TotalValue));
        var lotless = all.Items.Single(b => b.LotId is null);
        Assert.Equal(Math.Round((350m * 15_000m + 100m * 18_000m) / 450m, 4), lotless.AvgUnitCost);

        // transfer central → site: the paired transfer-in is generated and posted at the same cost
        var transfer = await Ops.DocAsync(admin, new
        {
            docType = "TRANSFER_OUT", warehouseId = central.Id, counterWarehouseId = site.Id,
            lines = new[] { new { materialId = steel.Id, quantity = 300m, lotId = lot } },
        });
        Assert.NotNull(transfer.TransferPairId);
        var pair = await admin.OkAsync(admin.GetAsync<StockDocDetail>($"/api/stock-documents/{transfer.TransferPairId}"));
        Assert.Equal(("TRANSFER_IN", "POSTED", site.Id, 4_500_000m), (pair.DocType, pair.Status, pair.WarehouseId, pair.TotalAmount));
        Assert.Equal(0m, (await Procurement.SummaryAsync(admin, project.Id)).IncurredCost); // moving stock is not a cost

        // issue to the project = INCURRED cost; cannot issue more than on hand
        var issue = await Ops.DocAsync(admin, new { docType = "ISSUE", warehouseId = site.Id, lines = new[] { new { materialId = steel.Id, quantity = 200m, lotId = lot } } });
        Assert.Equal(project.Id, issue.ProjectId);
        Assert.Equal("INSUFFICIENT_STOCK", (await admin.PostAsync<StockDocDetail>("/api/stock-documents", new
        {
            docType = "ISSUE", warehouseId = site.Id, lines = new[] { new { materialId = steel.Id, quantity = 101m, lotId = lot } },
        })).Error!.Code);
        await Ops.DocAsync(admin, new { docType = "RETURN_FROM_SITE", warehouseId = site.Id, lines = new[] { new { materialId = steel.Id, quantity = 20m, lotId = lot } } });

        // stock count freezes the warehouse; the difference is posted as an adjustment (and a project cost in a site warehouse)
        var count = await admin.OkAsync(admin.PostAsync<StockCountDetail>("/api/stock-counts", new { warehouseId = site.Id }));
        var countLine = count.Lines.Single();
        Assert.Equal(120m, countLine.SystemQuantity);
        Assert.Equal("WAREHOUSE_COUNTING", (await admin.PostAsync<StockCountDetail>("/api/stock-counts", new { warehouseId = site.Id })).Error!.Code);
        var frozen = await admin.OkAsync(admin.PostAsync<StockDocDetail>("/api/stock-documents", new
        {
            docType = "ISSUE", warehouseId = site.Id, lines = new[] { new { materialId = steel.Id, quantity = 1m, lotId = lot } },
        }));
        Assert.Equal("WAREHOUSE_COUNTING", (await admin.PostAsync<StockDocDetail>($"/api/stock-documents/{frozen.Id}/post", null)).Error!.Code);
        await admin.OkAsync(admin.PostAsync<StockDocDetail>($"/api/stock-documents/{frozen.Id}/cancel", new { reason = "Đang kiểm kê" }));
        await admin.OkAsync(admin.PutAsync<StockCountDetail>($"/api/stock-counts/{count.Id}/lines", new { lines = new[] { new { lineId = countLine.Id, countedQuantity = 105m } } }));
        // V098: a count with differences is submitted for approval – nothing is posted and the warehouse stays frozen meanwhile
        count = await admin.OkAsync(admin.PostAsync<StockCountDetail>($"/api/stock-counts/{count.Id}/complete", null));
        Assert.Equal(("PENDING_APPROVAL", (long?)null), (count.Status, count.AdjustmentId));
        Assert.NotNull(count.WorkflowInstanceId);
        Assert.Equal(120m, (await Ops.BalanceAsync(admin, site.Id, steel.Id))!.Quantity);
        Assert.Equal("COUNT_PENDING_APPROVAL",
            (await admin.PutAsync<StockCountDetail>($"/api/stock-counts/{count.Id}/lines", new { lines = new[] { new { lineId = countLine.Id, countedQuantity = 110m } } })).Error!.Code);
        Assert.Equal("WAREHOUSE_COUNTING", (await admin.PostAsync<StockCountDetail>("/api/stock-counts", new { warehouseId = site.Id })).Error!.Code);
        // rejected → back to counting (recount), nothing posted
        var tasks = await director.OkAsync(director.GetAsync<PagedResult<Conbase.Application.Workflow.TaskListItem>>("/api/workflow/tasks?pageSize=200"));
        var task = Assert.Single(tasks.Items, t => t.InstanceId == count.WorkflowInstanceId);
        await director.OkAsync(director.PostAsync<Conbase.Application.Workflow.InstanceDetail>($"/api/workflow/tasks/{task.TaskId}/act",
            new { action = "REJECT", comment = "Đếm lại lô thép" }));
        count = await admin.OkAsync(admin.GetAsync<StockCountDetail>($"/api/stock-counts/{count.Id}"));
        Assert.Equal(("COUNTING", (long?)null), (count.Status, count.AdjustmentId));
        await admin.OkAsync(admin.PutAsync<StockCountDetail>($"/api/stock-counts/{count.Id}/lines", new { lines = new[] { new { lineId = countLine.Id, countedQuantity = 110m } } }));
        count = await admin.OkAsync(admin.PostAsync<StockCountDetail>($"/api/stock-counts/{count.Id}/complete", null));
        Assert.Equal("PENDING_APPROVAL", count.Status);
        await Commercial.ApproveAsync(director, count.WorkflowInstanceId!.Value);
        count = await admin.OkAsync(admin.GetAsync<StockCountDetail>($"/api/stock-counts/{count.Id}"));
        Assert.Equal("ADJUSTED", count.Status);
        var adjustment = await admin.OkAsync(admin.GetAsync<StockDocDetail>($"/api/stock-documents/{count.AdjustmentId}"));
        Assert.Equal(("ADJUSTMENT", "POSTED", -10m), (adjustment.DocType, adjustment.Status, adjustment.Lines.Single().Quantity));
        Assert.Equal((150_000m, 0m, 150_000m, -150_000m), (adjustment.TotalAmount, adjustment.IncreaseAmount, adjustment.DecreaseAmount, adjustment.NetAmount));
        Assert.Equal(110m, (await Ops.BalanceAsync(admin, site.Id, steel.Id))!.Quantity);

        // project cost = issued − returned + count loss, and it reconciles with the stock documents
        var summary = await Procurement.SummaryAsync(admin, project.Id);
        Assert.Equal(200m * 15_000m - 20m * 15_000m + 10m * 15_000m, summary.StockIncurredLedger);
        Assert.Equal(summary.StockIncurredDocuments, summary.StockIncurredLedger);
        Assert.True(summary.StockReconciled);
        var ledger = await admin.OkAsync(admin.GetAsync<PagedResult<LedgerEntryDto>>($"/api/projects/{project.Id}/ledger?sourceType=STOCK"));
        Assert.Equal(3, ledger.Items.Count);
        Assert.Contains(ledger.Items, e => e.SourceNo == issue.DocNo && e.Amount == 3_000_000m && e.Stage == "INCURRED");

        // phase-4 condition: every balance equals the sum of its stock-ledger movements
        var recon = await admin.OkAsync(admin.GetAsync<StockReconciliation>("/api/inventory/reconciliation"));
        Assert.True(recon.Reconciled, string.Join("; ", recon.Mismatches.Select(m => $"{m.WarehouseCode}/{m.MaterialCode}: {m.BalanceQty}≠{m.LedgerQty}")));
        var card = await admin.OkAsync(admin.GetAsync<StockCard>($"/api/inventory/stock-card?warehouseId={site.Id}&materialId={steel.Id}&from=2026-01-01"));
        Assert.Equal(4, card.Rows.Count); // transfer-in, issue, return, adjustment
        Assert.Equal(110m, card.ClosingQty);
        Assert.Equal(card.Rows[^1].BalanceValue, card.ClosingValue);
        var nxt = await admin.OkAsync(admin.GetAsync<List<MovementSummaryRow>>($"/api/inventory/movement-summary?warehouseId={central.Id}&from=2026-01-01"));
        var row = Assert.Single(nxt);
        Assert.Equal((1100m, 350m, 750m), (row.InQty, row.OutQty, row.ClosingQty));

        // a warehouse with stock cannot be closed
        Assert.Equal("WAREHOUSE_NOT_EMPTY", (await admin.PostAsync<WarehouseDetail>($"/api/warehouses/{site.Id}/close", null)).Error!.Code);
    }

    [Fact]
    public async Task Warehouse_scope_and_permissions_are_enforced_by_the_api()
    {
        var admin = await f.LoginAsync();
        var investor = await TestData.CreateInvestorAsync(admin);
        var mine = await TestData.CreateProjectAsync(admin, investor.Id);
        var other = await TestData.CreateProjectAsync(admin, investor.Id);
        var cement = await Commercial.ActiveMaterialAsync(admin, "Xi măng kho", "BAO");
        var mySite = await Ops.WarehouseAsync(admin, "SITE", mine.Id);
        var otherSite = await Ops.WarehouseAsync(admin, "SITE", other.Id);
        await Ops.DocAsync(admin, new { docType = "RECEIPT", warehouseId = otherSite.Id, lines = new[] { new { materialId = cement.Id, quantity = 10m, unitCost = 90_000m } } });

        var keeperUser = await TestData.CreateUserAsync(f, admin, "thukho", [("WAREHOUSE", "PROJECT", mine.Id)]);
        var keeper = await f.LoginAsync(keeperUser.UserName, TestData.Password);
        var list = await keeper.OkAsync(keeper.GetAsync<PagedResult<WarehouseListItem>>("/api/warehouses?pageSize=200"));
        Assert.Contains(list.Items, w => w.Id == mySite.Id);
        Assert.DoesNotContain(list.Items, w => w.Id == otherSite.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await keeper.GetAsync<WarehouseDetail>($"/api/warehouses/{otherSite.Id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await keeper.PostAsync<StockDocDetail>("/api/stock-documents", new
        {
            docType = "ISSUE", warehouseId = otherSite.Id, lines = new[] { new { materialId = cement.Id, quantity = 1m } },
        })).Status);
        Assert.DoesNotContain((await keeper.OkAsync(keeper.GetAsync<PagedResult<BalanceItem>>("/api/inventory/balances?pageSize=200"))).Items, b => b.WarehouseId == otherSite.Id);
        await Ops.DocAsync(keeper, new { docType = "RECEIPT", warehouseId = mySite.Id, lines = new[] { new { materialId = cement.Id, quantity = 5m, unitCost = 90_000m } } });

        // the site engineer can see stock but not move it
        var engUser = await TestData.CreateUserAsync(f, admin, "ksk", [("SITE_ENGINEER", "PROJECT", mine.Id)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);
        await eng.OkAsync(eng.GetAsync<WarehouseDetail>($"/api/warehouses/{mySite.Id}"));
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<StockDocDetail>("/api/stock-documents", new
        {
            docType = "ISSUE", warehouseId = mySite.Id, lines = new[] { new { materialId = cement.Id, quantity = 1m } },
        })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<WarehouseDetail>("/api/warehouses", new { warehouseName = "x", warehouseType = "CENTRAL" })).Status);
    }
}

[Collection("api")]
public class ConstructionTests(ConbaseFactory f)
{
    [Fact]
    public async Task Project_progress_is_computed_from_verified_progress_entries_with_four_eyes()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var pmUser = await TestData.CreateUserAsync(f, admin, "pm", [("PROJECT_MANAGER", "ASSIGNED_PROJECTS", null)]);
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id, pmUser.Id);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var concrete = boq.Items.Single(i => i.ItemNo == "A.1");
        var pm = await f.LoginAsync(pmUser.UserName, TestData.Password);
        var engUser = await TestData.CreateUserAsync(f, admin, "ks", [("SITE_ENGINEER", "PROJECT", project.Id)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);

        // WBS: A (weight 2) = A1 (3) + A2 (1); B (weight 1)
        var wbs = await pm.OkAsync(pm.PostAsync<ProjectProgress>($"/api/projects/{project.Id}/wbs", new { wbsCode = "A", wbsName = "Phần móng", weight = 2m }));
        var a = wbs.Items.Single(i => i.WbsCode == "A");
        await pm.OkAsync(pm.PostAsync<ProjectProgress>($"/api/projects/{project.Id}/wbs", new { parentId = a.Id, wbsCode = "A1", wbsName = "Bê tông móng", weight = 3m }));
        await pm.OkAsync(pm.PostAsync<ProjectProgress>($"/api/projects/{project.Id}/wbs", new { parentId = a.Id, wbsCode = "A2", wbsName = "Giằng móng", weight = 1m }));
        wbs = await pm.OkAsync(pm.PostAsync<ProjectProgress>($"/api/projects/{project.Id}/wbs", new { wbsCode = "B", wbsName = "Phần thân", weight = 1m }));
        Assert.Equal(HttpStatusCode.Conflict, (await pm.PostAsync<ProjectProgress>($"/api/projects/{project.Id}/wbs", new { wbsCode = "B", wbsName = "Trùng", weight = 1m })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<ProjectProgress>($"/api/projects/{project.Id}/wbs", new { wbsCode = "C", wbsName = "x", weight = 1m })).Status);
        var a1 = wbs.Items.Single(i => i.WbsCode == "A1");
        var b = wbs.Items.Single(i => i.WbsCode == "B");
        Assert.Equal(HttpStatusCode.BadRequest, (await eng.PostAsync<ProgressEntryDto>($"/api/projects/{project.Id}/progress", new { wbsItemId = a.Id, progressPercent = 10m })).Status);

        // engineer reports, cannot verify; the PM verifies
        var entry = await eng.OkAsync(eng.PostAsync<ProgressEntryDto>($"/api/projects/{project.Id}/progress", new
        {
            wbsItemId = a1.Id, boqItemId = concrete.Id, quantity = 50m, progressPercent = 60m, note = "Đổ bê tông móng M1-M6",
        }));
        Assert.Equal("PROGRESS_PENDING", (await eng.PostAsync<ProgressEntryDto>($"/api/projects/{project.Id}/progress", new { wbsItemId = a1.Id, progressPercent = 70m })).Error!.Code);
        entry = await eng.OkAsync(eng.PostAsync<ProgressEntryDto>($"/api/progress-entries/{entry.Id}/submit", null));
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<ProgressEntryDto>($"/api/progress-entries/{entry.Id}/verify", null)).Status);
        Assert.Equal(0m, (await pm.OkAsync(pm.GetAsync<ProjectProgress>($"/api/projects/{project.Id}/wbs"))).ProgressPercent); // nothing before verification
        entry = await pm.OkAsync(pm.PostAsync<ProgressEntryDto>($"/api/progress-entries/{entry.Id}/verify", null));
        Assert.Equal("VERIFIED", entry.Status);

        var progress = await pm.OkAsync(pm.GetAsync<ProjectProgress>($"/api/projects/{project.Id}/wbs"));
        Assert.Equal(60m, progress.Items.Single(i => i.WbsCode == "A1").ProgressPercent);
        Assert.Equal(45m, progress.Items.Single(i => i.WbsCode == "A").ProgressPercent); // (3×60 + 1×0) / 4
        Assert.Equal(30m, progress.ProgressPercent);                                     // (2×45 + 1×0) / 3
        Assert.True(progress.Reconciled);
        Assert.Equal(30m, (await admin.OkAsync(admin.GetAsync<ProjectDetail>($"/api/projects/{project.Id}"))).ProgressPercent);
        Assert.NotNull(progress.Items.Single(i => i.WbsCode == "A1").ActualStart);

        // the PM cannot verify their own report
        var own = await pm.OkAsync(pm.PostAsync<ProgressEntryDto>($"/api/projects/{project.Id}/progress", new { wbsItemId = b.Id, progressPercent = 100m }));
        await pm.OkAsync(pm.PostAsync<ProgressEntryDto>($"/api/progress-entries/{own.Id}/submit", null));
        Assert.Equal("FOUR_EYES", (await pm.PostAsync<ProgressEntryDto>($"/api/progress-entries/{own.Id}/verify", null)).Error!.Code);
        await admin.OkAsync(admin.PostAsync<ProgressEntryDto>($"/api/progress-entries/{own.Id}/verify", null));
        progress = await pm.OkAsync(pm.GetAsync<ProjectProgress>($"/api/projects/{project.Id}/wbs"));
        Assert.Equal(63.33m, progress.ProgressPercent); // (2×45 + 1×100) / 3
        Assert.NotNull(progress.Items.Single(i => i.WbsCode == "B").ActualEnd);
        Assert.True(progress.Reconciled);

        // no regression below verified progress, BOQ quantity is capped, reported items keep their history
        Assert.Equal(HttpStatusCode.BadRequest, (await eng.PostAsync<ProgressEntryDto>($"/api/projects/{project.Id}/progress", new { wbsItemId = a1.Id, progressPercent = 50m })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await eng.PostAsync<ProgressEntryDto>($"/api/projects/{project.Id}/progress", new
        {
            wbsItemId = a1.Id, boqItemId = concrete.Id, quantity = 51m, progressPercent = 80m,
        })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await pm.PostAsync<ProjectProgress>($"/api/projects/{project.Id}/wbs", new { parentId = a1.Id, wbsCode = "A1.1", wbsName = "x", weight = 1m })).Status);
        Assert.Equal("WBS_HAS_PROGRESS", (await pm.DeleteAsync<ProjectProgress>($"/api/projects/{project.Id}/wbs/{a1.Id}")).Error!.Code);

        // a rejected report does not move progress
        var rejected = await eng.OkAsync(eng.PostAsync<ProgressEntryDto>($"/api/projects/{project.Id}/progress", new { wbsItemId = a1.Id, progressPercent = 90m }));
        await eng.OkAsync(eng.PostAsync<ProgressEntryDto>($"/api/progress-entries/{rejected.Id}/submit", null));
        rejected = await pm.OkAsync(pm.PostAsync<ProgressEntryDto>($"/api/progress-entries/{rejected.Id}/reject", new { reason = "Chưa nghiệm thu" }));
        Assert.Equal("REJECTED", rejected.Status);
        Assert.Equal(63.33m, (await pm.OkAsync(pm.GetAsync<ProjectProgress>($"/api/projects/{project.Id}/wbs"))).ProgressPercent);
    }

    [Fact]
    public async Task Site_diary_quality_safety_and_incidents_follow_their_rules()
    {
        var admin = await f.LoginAsync();
        var pmUser = await TestData.CreateUserAsync(f, admin, "pm", [("PROJECT_MANAGER", "ASSIGNED_PROJECTS", null)]);
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id, pmUser.Id);
        var other = await TestData.CreateProjectAsync(admin, investor.Id);
        var pm = await f.LoginAsync(pmUser.UserName, TestData.Password);
        var engUser = await TestData.CreateUserAsync(f, admin, "ks", [("SITE_ENGINEER", "PROJECT", project.Id)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);

        var diary = await eng.OkAsync(eng.PostAsync<DiaryDetail>($"/api/projects/{project.Id}/diaries", new
        {
            diaryDate = "2026-12-01", weatherMorning = "Nắng", weatherAfternoon = "Mưa rào", temperatureC = 31m, workSummary = "Đổ bê tông móng M1",
            manpower = new[] { new { tradeName = "Thợ bê tông", headCount = 12 }, new { tradeName = "Thợ sắt", headCount = 8 } },
        }));
        Assert.Equal((20, "DRAFT"), (diary.ManpowerCount, diary.Status));
        Assert.Equal(HttpStatusCode.Conflict, (await eng.PostAsync<DiaryDetail>($"/api/projects/{project.Id}/diaries", new { diaryDate = "2026-12-01" })).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await eng.PostAsync<DiaryDetail>($"/api/projects/{other.Id}/diaries", new { diaryDate = "2026-12-01" })).Status);
        diary = await eng.OkAsync(eng.PostAsync<DiaryDetail>($"/api/site-diaries/{diary.Id}/submit", null));
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<DiaryDetail>($"/api/site-diaries/{diary.Id}/confirm", null)).Status);
        diary = await pm.OkAsync(pm.PostAsync<DiaryDetail>($"/api/site-diaries/{diary.Id}/confirm", null));
        Assert.Equal("CONFIRMED", diary.Status);
        Assert.Equal(pmUser.Id, diary.ConfirmedBy);

        var own = await pm.OkAsync(pm.PostAsync<DiaryDetail>($"/api/projects/{project.Id}/diaries", new { diaryDate = "2026-12-02" }));
        await pm.OkAsync(pm.PostAsync<DiaryDetail>($"/api/site-diaries/{own.Id}/submit", null));
        Assert.Equal("FOUR_EYES", (await pm.PostAsync<DiaryDetail>($"/api/site-diaries/{own.Id}/confirm", null)).Error!.Code);

        // quality: a failed inspection needs findings; NCRs follow their workflow
        var insp = await eng.OkAsync(eng.PostAsync<InspectionDto>($"/api/projects/{project.Id}/inspections", new { inspectionType = "WORK" }));
        Assert.Equal(HttpStatusCode.BadRequest, (await eng.PostAsync<InspectionDto>($"/api/inspections/{insp.Id}/complete", new { result = "FAIL" })).Status);
        insp = await eng.OkAsync(eng.PostAsync<InspectionDto>($"/api/inspections/{insp.Id}/complete", new { result = "FAIL", findings = "Rỗ mặt bê tông" }));
        Assert.Equal(("FAIL", "DONE"), (insp.Result, insp.Status));
        var ncr = await eng.OkAsync(eng.PostAsync<NcrDto>($"/api/projects/{project.Id}/ncrs", new { inspectionId = insp.Id, description = "Sửa rỗ mặt", severity = "MAJOR" }));
        Assert.Equal("INVALID_TRANSITION", (await eng.PostAsync<NcrDto>($"/api/ncrs/{ncr.Id}/status", new { status = "OPEN" })).Error!.Code);
        ncr = await eng.OkAsync(eng.PostAsync<NcrDto>($"/api/ncrs/{ncr.Id}/status", new { status = "CLOSED" }));
        Assert.NotNull(ncr.ClosedAt);

        // safety & incidents
        var violation = await eng.OkAsync(eng.PostAsync<SafetyDto>($"/api/projects/{project.Id}/safety", new { recordType = "VIOLATION", severity = "HIGH", description = "Không đeo dây an toàn" }));
        Assert.Equal("OPEN", violation.Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await eng.PostAsync<SafetyDto>($"/api/safety-records/{violation.Id}/close", new { })).Status);
        Assert.Equal("CLOSED", (await eng.OkAsync(eng.PostAsync<SafetyDto>($"/api/safety-records/{violation.Id}/close", new { correctiveAction = "Nhắc nhở, huấn luyện lại" }))).Status);
        var incident = await eng.OkAsync(eng.PostAsync<IncidentDto>($"/api/projects/{project.Id}/incidents", new
        {
            incidentAt = DateTime.UtcNow.AddHours(-2), incidentType = "ACCIDENT", severity = "HIGH", description = "Té ngã giàn giáo", injuredCount = 1, location = "Trục A-3",
        }));
        Assert.StartsWith("SC-", incident.IncidentNo);
        Assert.Equal(HttpStatusCode.BadRequest, (await eng.PostAsync<IncidentDto>($"/api/incidents/{incident.Id}/status", new { status = "RESOLVED" })).Status);
        incident = await eng.OkAsync(eng.PostAsync<IncidentDto>($"/api/incidents/{incident.Id}/status", new
        {
            status = "RESOLVED", rootCause = "Lan can tạm bị tháo", correctiveAction = "Lắp lại lan can, kiểm tra hằng ngày",
        }));
        Assert.Equal("RESOLVED", incident.Status);
        var notes = await pm.OkAsync(pm.GetAsync<PagedResult<Conbase.Application.Notifications.NotificationDto>>("/api/notifications?pageSize=50"));
        Assert.Contains(notes.Items, n => n.Title.Contains(incident.IncidentNo));
    }
}

[Collection("api")]
public class EquipmentTests(ConbaseFactory f)
{
    [Fact]
    public async Task Equipment_costs_are_incurred_on_the_assigned_project_and_reversed_not_deleted()
    {
        var admin = await f.LoginAsync();
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<EquipmentDetail>("/api/equipment", new
        {
            equipmentName = "Cẩu thuê", equipmentType = "MACHINE", ownershipType = "RENTED",
        })).Status);
        var eq = await admin.OkAsync(admin.PostAsync<EquipmentDetail>("/api/equipment", new
        {
            equipmentName = "Máy xúc Komatsu PC200", equipmentType = "MACHINE", ownershipType = "OWNED", model = "PC200-8", purchaseCost = 2_500_000_000m,
            usefulLifeMonths = 96, residualValue = 250_000_000m,
        }));
        Assert.StartsWith("TB-", eq.EquipmentCode);
        Assert.Equal("EQUIPMENT_NOT_ASSIGNED", (await admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/usage", new { hours = 8m })).Error!.Code);

        eq = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/assign", new { projectId = project.Id, fromDate = "2026-12-01", dailyRate = 3_000_000m }));
        Assert.Equal(("IN_USE", project.Id), (eq.Condition, eq.CurrentProjectId));
        Assert.Equal("EQUIPMENT_NOT_AVAILABLE", (await admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/assign", new { projectId = project.Id })).Error!.Code);
        eq = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/usage", new { usageDate = "2026-12-02", hours = 8m, fuelLiters = 120m, operatorName = "Nguyễn Văn A" }));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/usage", new { usageDate = "2026-12-02", hours = 2m })).Status);
        Assert.Equal(8m, eq.TotalHours);

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/costs", new
        {
            costDate = "2026-11-20", costType = "FUEL", amount = 1_000_000m,
        })).Status); // before the assignment
        eq = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/costs", new { costDate = "2026-12-02", costType = "FUEL", amount = 2_400_000m, description = "120 lít dầu" }));
        var summary = await Procurement.SummaryAsync(admin, project.Id);
        Assert.Equal((2_400_000m, 2_400_000m, true), (summary.EquipmentIncurredLedger, summary.EquipmentIncurredDocuments, summary.EquipmentReconciled));

        var cost = eq.Costs.Single();
        eq = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/costs/{cost.Id}/reverse", new { reason = "Nhập trùng" }));
        Assert.True(eq.Costs.Single().Reversed);
        Assert.Equal("ALREADY_REVERSED", (await admin.PostAsync<EquipmentDetail>($"/api/equipment/costs/{cost.Id}/reverse", new { reason = "x" })).Error!.Code);
        summary = await Procurement.SummaryAsync(admin, project.Id);
        Assert.Equal((0m, 0m, true), (summary.EquipmentIncurredLedger, summary.EquipmentIncurredDocuments, summary.EquipmentReconciled));
        var ledger = await admin.OkAsync(admin.GetAsync<PagedResult<LedgerEntryDto>>($"/api/projects/{project.Id}/ledger?sourceType=EQUIPMENT"));
        Assert.Equal(2, ledger.Items.Count); // original + reversal, nothing deleted

        Assert.Equal("EQUIPMENT_IN_USE", (await admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/dispose", new { reason = "x" })).Error!.Code);
        eq = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/return", new { toDate = "2026-12-05" }));
        Assert.Equal(("AVAILABLE", (long?)null), (eq.Condition, eq.CurrentProjectId));
        Assert.Equal("RETURNED", eq.Assignments.Single().Status);
        eq = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/maintenance", new { maintenanceType = "PREVENTIVE", plannedDate = "2026-12-20" }));
        eq = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/maintenance/{eq.Maintenance.Single().Id}/complete", new { cost = 5_000_000m, meterReading = 1250m }));
        Assert.Equal("DONE", eq.Maintenance.Single().Status);

        // roles without equipment rights are refused
        var engUser = await TestData.CreateUserAsync(f, admin, "kstb", [("SITE_ENGINEER", "PROJECT", project.Id)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);
        await eng.OkAsync(eng.GetAsync<EquipmentDetail>($"/api/equipment/{eq.Id}"));
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/assign", new { projectId = project.Id })).Status);
    }
}

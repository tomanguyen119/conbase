using System.Text.Json;
using Conbase.Application.Construction;
using Conbase.Application.Finance;
using Conbase.Application.Inventory;
using Conbase.Application.Purchasing;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Đợt 2 – W2-03: sổ chi phí mua hàng.
/// 1. Dòng quyết toán đơn hàng (PO_SETTLEMENT) kế thừa phân bổ WBS/CBS của đơn hàng (phân bổ theo dòng trước, rồi phân bổ chứng từ) → báo cáo theo WBS
///    khớp tổng dự án.
/// 2. Hàng giao thẳng công trường (dòng hóa đơn ghép vượt số lượng nhận kho) được quyết toán và ghi INCURRED đúng một lần, khi quyết toán (đơn đóng – không
///    nhập kho thêm được, nên không trùng với phiếu nhập/xuất).
/// 3. (W2b-B, BAD-022 – thay cách làm cũ "ghi INCURRED toàn bộ + cảnh báo") chênh lệch giá: phần của hàng còn tồn điều chỉnh giá trị tồn kho, phần đã xuất
///    vào chi phí.
/// 4. (W2b-B, BAD-021) hàng giao thẳng ghi chi phí khi công trường xác nhận nhận hàng; quyết toán chỉ ghi chênh lệch.
/// </summary>
[Collection("api")]
public class PurchaseCostLedgerTests(ConbaseFactory f)
{
    private static string Alloc(long projectId) => $"/api/projects/{projectId}/cost-allocation";

    private static async Task<long> WbsAsync(ApiClient api, long projectId, string code, string name) =>
        (await api.OkAsync(api.PostAsync<ProjectProgress>($"/api/projects/{projectId}/wbs", new { parentId = (long?)null, wbsCode = code, wbsName = name, weight = 1m })))
        .Items.Single(i => i.WbsCode == code).Id;

    private async Task<decimal> LedgerAsync(long projectId, string stage, string? sourceType = null, long? sourceId = null)
    {
        await using var cn = new SqlConnection(f.ConnectionString);
        return await cn.ExecuteScalarAsync<decimal>("""
            SELECT ISNULL(SUM(Amount), 0) FROM fin.ProjectLedger
            WHERE ProjectId = @projectId AND Category = N'COST' AND Stage = @stage AND (@sourceType IS NULL OR SourceType = @sourceType)
              AND (@sourceId IS NULL OR SourceId = @sourceId)
            """, new { projectId, stage, sourceType, sourceId });
    }

    private static async Task<PoDetail> TwoLinePoAsync(ApiClient admin, long projectId, long supplierId, (long Material, decimal Qty, decimal Price) a,
        (long Material, decimal Qty, decimal Price) b) =>
        await admin.OkAsync(admin.PostAsync<PoDetail>("/api/purchase-orders", new
        {
            projectId, supplierPartnerId = supplierId, currencyCode = "VND",
            lines = new object[]
            {
                new { materialId = a.Material, quantity = a.Qty, unitPrice = a.Price, vatRate = 10m },
                new { materialId = b.Material, quantity = b.Qty, unitPrice = b.Price, vatRate = 10m },
            },
        }));

    private static async Task<PoDetail> ApproveAsync(ApiClient admin, ApiClient director, PoDetail po)
    {
        po = await admin.OkAsync(admin.PostAsync<PoDetail>($"/api/purchase-orders/{po.Id}/submit", null));
        await Commercial.ApproveAsync(director, po.WorkflowInstanceId!.Value);
        return await admin.OkAsync(admin.GetAsync<PoDetail>($"/api/purchase-orders/{po.Id}"));
    }

    private static async Task DiscountAsync(ApiClient admin, long poId, long poLineId, decimal qty, decimal discount)
    {
        var d = await admin.OkAsync(admin.PostAsync<DiscrepancyDetail>("/api/receipt-discrepancies", new
        {
            poId, lines = new[] { new { poLineId, issueType = "DEFECT", deliveredQuantity = qty, actualQuantity = qty, acceptedQuantity = qty - 10 } },
        }));
        d = await admin.OkAsync(admin.PostAsync<DiscrepancyDetail>($"/api/receipt-discrepancies/{d.Id}/confirm", null));
        await admin.OkAsync(admin.PostAsync<DiscrepancyDetail>($"/api/receipt-discrepancies/{d.Id}/resolve", new
        {
            lines = new[] { new { lineId = d.Lines.Single().Id, resolution = "DISCOUNT", discountAmount = (decimal?)discount } },
        }));
    }

    private static async Task<ApInvoiceDetail> PostedInvoiceAsync(ApiClient admin, long partnerId, long projectId, long poId, decimal subtotal, object[]? lines = null)
    {
        var inv = await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>("/api/ap-invoices", new
        {
            partnerId, projectId, poId, invoiceNo = TestData.Unique("HD"), invoiceDate = "2026-12-01", subtotalAmount = subtotal, vatAmount = subtotal / 10,
            description = "Vật tư", lines,
        }));
        return await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>($"/api/ap-invoices/{inv.Id}/post", null));
    }

    private static async Task SettleAsync(ApiClient admin, ApiClient director, long poId)
    {
        var st = await admin.OkAsync(admin.PostAsync<SupplierRequestDetail>("/api/supplier-payment-requests", new { requestType = "SETTLEMENT", poId }));
        st = await admin.OkAsync(admin.PostAsync<SupplierRequestDetail>($"/api/supplier-payment-requests/{st.Id}/submit", null));
        await Commercial.ApproveAsync(director, st.WorkflowInstanceId!.Value);
    }

    private static decimal Wbs(CostBreakdown b, long? wbs, Func<CostBreakdownRow, decimal> pick) => b.Rows.Where(r => r.WbsItemId == wbs).Sum(pick);

    [Fact]
    public async Task W2_03_1_settlement_rows_follow_the_order_split_so_the_wbs_report_adds_up_to_the_project()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var a = await WbsAsync(admin, project.Id, "01", "Móng");
        var b = await WbsAsync(admin, project.Id, "02", "Thân");
        var brick = await Commercial.ActiveMaterialAsync(admin, "Gạch phân bổ QT", "VIEN");
        var sand = await Commercial.ActiveMaterialAsync(admin, "Cát phân bổ QT", "M3");
        var (s, _) = await Commercial.SupplierAsync(f, admin, "NCC phân bổ quyết toán");
        var site = await Ops.WarehouseAsync(admin, "SITE", project.Id, "Kho phân bổ QT");
        // brick 100 × 100,000 = 10,000,000; sand 50 × 200,000 = 10,000,000
        var po = await ApproveAsync(admin, director, await TwoLinePoAsync(admin, project.Id, s.PartnerId, (brick.Id, 100m, 100_000m), (sand.Id, 50m, 200_000m)));
        var bl = po.Lines.Single(l => l.MaterialId == brick.Id);
        var sl = po.Lines.Single(l => l.MaterialId == sand.Id);
        // the order is split 60 / 40 over the two WBS items; the sand line has its own split: all on "Thân"
        await admin.OkAsync(admin.PostAsync<CostSourceDetail>(Alloc(project.Id), new
        {
            sourceType = "PO", sourceId = po.Id, method = "RATIO", reason = (string?)null, expectedVersionNo = (int?)null,
            lines = new[] { new { wbsItemId = (long?)a, costCodeId = (long?)null, basisValue = 60m, note = (string?)null },
                            new { wbsItemId = (long?)b, costCodeId = (long?)null, basisValue = 40m, note = (string?)null } },
        }));
        await admin.OkAsync(admin.PostAsync<CostSourceDetail>(Alloc(project.Id), new
        {
            sourceType = "PO", sourceId = po.Id, sourceLineId = (long?)sl.Id, method = "RATIO", reason = (string?)null, expectedVersionNo = (int?)null,
            lines = new[] { new { wbsItemId = (long?)b, costCodeId = (long?)null, basisValue = 100m, note = (string?)null } },
        }));

        await Ops.DocAsync(admin, new
        {
            docType = "RECEIPT", warehouseId = site.Id, poId = po.Id,
            lines = new[] { new { materialId = brick.Id, quantity = 100m, poLineId = bl.Id }, new { materialId = sand.Id, quantity = 50m, poLineId = sl.Id } },
        });
        // 1,000,000 discount on chipped bricks: the supplier bills 19,000,000
        await DiscountAsync(admin, po.Id, bl.Id, 100m, 1_000_000m);
        await PostedInvoiceAsync(admin, s.PartnerId, project.Id, po.Id, 19_000_000m);
        await SettleAsync(admin, director, po.Id);

        // settlement: −500,000 COMMITTED on each line (variance spread by received value); BAD-022: every brick and all the sand are still in stock,
        // so the variance adjusts the stock value and none of it is project cost yet
        Assert.Equal(19_000_000m, await LedgerAsync(project.Id, "COMMITTED"));
        Assert.Equal(0m, await LedgerAsync(project.Id, "INCURRED", "PO_SETTLEMENT", po.Id));

        var bd = await admin.OkAsync(admin.GetAsync<CostBreakdown>($"{Alloc(project.Id)}/breakdown"));
        // nothing left outside the WBS: the report by WBS adds up to the project totals
        Assert.Equal((0m, 0m), (bd.UnallocatedCommitted, bd.UnallocatedIncurred));
        Assert.Equal(19_000_000m, bd.Committed);
        Assert.Equal(bd.Committed, Wbs(bd, a, r => r.Committed) + Wbs(bd, b, r => r.Committed));
        Assert.Equal(bd.Incurred, Wbs(bd, a, r => r.Incurred) + Wbs(bd, b, r => r.Incurred));
        // and in the order's proportions: brick 9,500,000 → 60 / 40; sand 9,500,000 → all on "Thân"
        Assert.Equal(5_700_000m, Wbs(bd, a, r => r.Committed));
        Assert.Equal(3_800_000m + 9_500_000m, Wbs(bd, b, r => r.Committed));
        Assert.Equal((0m, 0m), (Wbs(bd, a, r => r.Incurred), Wbs(bd, b, r => r.Incurred)));
        await using var cn = new SqlConnection(f.ConnectionString);
        var bases = (await cn.QueryAsync<string>("""
            SELECT DISTINCT f.Basis FROM prj.Project p CROSS APPLY fin.fn_ProjectCostAllocated(p.TenantId, p.Id, 0) f
            WHERE p.Id = @projectId AND f.SourceType = N'PO_SETTLEMENT'
            """, new { projectId = project.Id })).OrderBy(x => x).ToArray();
        Assert.Equal(new[] { "PO" }, bases);
    }

    [Fact]
    public async Task W2_03_2_goods_delivered_straight_to_site_are_settled_and_costed_once()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var concrete = await Commercial.ActiveMaterialAsync(admin, "Bê tông giao thẳng QT", "M3");
        var sand = await Commercial.ActiveMaterialAsync(admin, "Cát giao thẳng QT", "M3");
        var (s, _) = await Commercial.SupplierAsync(f, admin, "NCC giao thẳng quyết toán");
        var site = await Ops.WarehouseAsync(admin, "SITE", project.Id, "Kho giao thẳng QT");
        // concrete 30 × 1,500,000 = 45,000,000; sand 20 × 300,000 = 6,000,000
        var po = await ApproveAsync(admin, director, await TwoLinePoAsync(admin, project.Id, s.PartnerId, (concrete.Id, 30m, 1_500_000m), (sand.Id, 20m, 300_000m)));
        var cl = po.Lines.Single(l => l.MaterialId == concrete.Id);
        var sl = po.Lines.Single(l => l.MaterialId == sand.Id);
        // 10 m3 of concrete and the sand go through the site warehouse; 20 m3 of concrete are poured on arrival (no receipt)
        await Ops.DocAsync(admin, new
        {
            docType = "RECEIPT", warehouseId = site.Id, poId = po.Id,
            lines = new[] { new { materialId = concrete.Id, quantity = 10m, poLineId = cl.Id }, new { materialId = sand.Id, quantity = 20m, poLineId = sl.Id } },
        });
        // the invoice matches the whole 30 m3 of concrete: 20 m3 are confirmed as delivered straight to site
        await PostedInvoiceAsync(admin, s.PartnerId, project.Id, po.Id, 51_000_000m, [
            new { description = "Bê tông M300", uomText = "m3", quantity = 30m, unitPrice = 1_500_000m, vatRate = 10m, amount = 45_000_000m,
                  matches = new[] { new { poLineId = cl.Id, quantity = 30m, amount = 45_000_000m } } },
            new { description = "Cát", uomText = "m3", quantity = 20m, unitPrice = 300_000m, vatRate = 10m, amount = 6_000_000m,
                  matches = new[] { new { poLineId = sl.Id, quantity = 20m, amount = 6_000_000m } } },
        ]);
        // what went through stock is costed when issued: 15,000,000 + 6,000,000
        await Ops.DocAsync(admin, new
        {
            docType = "ISSUE", warehouseId = site.Id, projectId = project.Id,
            lines = new[] { new { materialId = concrete.Id, quantity = 10m }, new { materialId = sand.Id, quantity = 20m } },
        });
        Assert.Equal(21_000_000m, await LedgerAsync(project.Id, "INCURRED"));

        // the order can be settled: the goods delivered straight to site count as accepted
        await SettleAsync(admin, director, po.Id);
        Assert.Equal("CLOSED", (await admin.OkAsync(admin.GetAsync<PoDetail>($"/api/purchase-orders/{po.Id}"))).Status);
        // the 20 m3 poured on arrival are costed once, on the concrete line (its CBS); nothing else moves (no price variance)
        await using (var cn = new SqlConnection(f.ConnectionString))
        {
            var rows = (await cn.QueryAsync<(string Stage, long SourceLineId, decimal Amount)>(
                "SELECT Stage, SourceLineId, Amount FROM fin.ProjectLedger WHERE SourceType = N'PO_SETTLEMENT' AND SourceId = @id ORDER BY Stage, SourceLineId",
                new { id = po.Id })).ToList();
            Assert.Equal(new[] { ("INCURRED", cl.Id, 30_000_000m) }, rows.ToArray());
        }
        // the project cost is exactly what is owed: 51,000,000 committed and incurred
        Assert.Equal(51_000_000m, await LedgerAsync(project.Id, "COMMITTED"));
        Assert.Equal(51_000_000m, await LedgerAsync(project.Id, "INCURRED"));
        var summary = await Procurement.SummaryAsync(admin, project.Id);
        Assert.True(summary.PoReconciled);
        // the order is closed: the same concrete cannot come through a receipt afterwards (no second cost)
        var late = await admin.PostAsync<StockDocDetail>("/api/stock-documents", new
        {
            docType = "RECEIPT", warehouseId = site.Id, poId = po.Id, lines = new[] { new { materialId = concrete.Id, quantity = 20m, poLineId = cl.Id } },
        });
        if (late.Error is null)
            late = await admin.PostAsync<StockDocDetail>($"/api/stock-documents/{late.Data!.Id}/post", null);
        Assert.Equal("PO_NOT_RECEIVABLE", late.Error!.Code);

        // an order delivered entirely straight to site (never received) can be settled too: its whole value is costed at settlement
        var gravel = await Commercial.ActiveMaterialAsync(admin, "Đá giao thẳng QT", "M3");
        var po2 = await Ops.ApprovedPoAsync(admin, director, project.Id, s.PartnerId, gravel.Id, 10m, 500_000m);
        await PostedInvoiceAsync(admin, s.PartnerId, project.Id, po2.Id, 5_000_000m, [
            new { description = "Đá 1x2", uomText = "m3", quantity = 10m, unitPrice = 500_000m, vatRate = 10m, amount = 5_000_000m,
                  matches = new[] { new { poLineId = po2.Lines.Single().Id, quantity = 10m, amount = 5_000_000m } } },
        ]);
        await SettleAsync(admin, director, po2.Id);
        Assert.Equal(5_000_000m, await LedgerAsync(project.Id, "INCURRED", "PO_SETTLEMENT", po2.Id));
        Assert.Equal(0m, await LedgerAsync(project.Id, "COMMITTED", "PO_SETTLEMENT", po2.Id));
    }

    /// <summary>
    /// BAD-022 (thay W2-03 mục 3): chênh lệch giá hóa đơn khi quyết toán – phần của lượng hàng còn tồn (ước theo tồn hiện có của vật tư ở các kho đã nhận dòng
    /// đơn) điều chỉnh giá trị tồn kho (chứng từ REVALUATION, bình quân gia quyền); chỉ phần của lượng đã xuất vào chi phí thực hiện.
    /// </summary>
    [Fact]
    public async Task BAD022_price_variance_splits_between_stock_still_on_hand_and_cost_of_goods_issued()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var brick = await Commercial.ActiveMaterialAsync(admin, "Gạch tồn quyết toán", "VIEN");
        var (s, _) = await Commercial.SupplierAsync(f, admin, "NCC gạch tồn QT");
        var site = await Ops.WarehouseAsync(admin, "SITE", project.Id, "Kho gạch tồn QT");
        var po = await Ops.ApprovedPoAsync(admin, director, project.Id, s.PartnerId, brick.Id, 100m, 100_000m);
        var line = po.Lines.Single();
        await Ops.DocAsync(admin, new
        {
            docType = "RECEIPT", warehouseId = site.Id, poId = po.Id, lines = new[] { new { materialId = brick.Id, quantity = 100m, poLineId = line.Id } },
        });
        await DiscountAsync(admin, po.Id, line.Id, 100m, 1_000_000m);
        await PostedInvoiceAsync(admin, s.PartnerId, project.Id, po.Id, 9_000_000m);
        // 40 issued to the works, 60 still in the site warehouse
        await Ops.DocAsync(admin, new
        {
            docType = "ISSUE", warehouseId = site.Id, projectId = project.Id, lines = new[] { new { materialId = brick.Id, quantity = 40m } },
        });

        // the settlement tells the user how the variance will be split
        var pos = await admin.OkAsync(admin.GetAsync<JsonElement>($"/api/supplier-payment-requests/po/{po.Id}/position"));
        var warning = Assert.Single(pos.GetProperty("settlementWarnings").EnumerateArray()).GetString()!.Replace(",", ".");
        Assert.Contains("-600.000", warning); // stock share
        Assert.Contains("-400.000", warning); // cost share
        await SettleAsync(admin, director, po.Id);

        // −1,000,000 variance: 60 % (60 bricks on hand) adjusts the stock value, 40 % (issued) is project cost
        Assert.Equal(-400_000m, await LedgerAsync(project.Id, "INCURRED", "PO_SETTLEMENT", po.Id));
        var bal = (await Ops.BalanceAsync(admin, site.Id, brick.Id))!;
        Assert.Equal((60m, 5_400_000m, 90_000m), (bal.Quantity, bal.TotalValue, bal.AvgUnitCost));
        await using (var cn = new SqlConnection(f.ConnectionString))
        {
            // the stock ledger (source of the stock value) carries the adjustment on a posted REVALUATION document of the order, quantity unchanged
            var reval = (await cn.QueryAsync<(string DocType, string Status, decimal QtyIn, decimal QtyOut, decimal Value)>("""
                SELECT d.DocType, d.Status, sl.QtyIn, sl.QtyOut, sl.ValueIn - sl.ValueOut FROM inv.StockDocument d JOIN inv.StockDocumentLine l ON l.DocumentId = d.Id
                JOIN inv.StockLedger sl ON sl.DocumentLineId = l.Id WHERE d.PoId = @poId AND d.DocType NOT IN (N'RECEIPT')
                """, new { poId = po.Id })).ToList();
            Assert.Equal(new[] { ("REVALUATION", "POSTED", 0m, 0m, -600_000m) }, reval.ToArray());
            var mismatch = await cn.ExecuteScalarAsync<int>("""
                SELECT COUNT(*) FROM inv.StockBalance b
                WHERE b.WarehouseId = @wh AND b.TotalValue <> (SELECT SUM(sl.ValueIn - sl.ValueOut) FROM inv.StockLedger sl WHERE sl.WarehouseId = b.WarehouseId
                                                             AND sl.MaterialId = b.MaterialId)
                """, new { wh = site.Id });
            Assert.Equal(0, mismatch);
        }
        // once the rest is issued, the project has paid exactly the invoices: 4,000,000 − 400,000 + 5,400,000 = 9,000,000
        await Ops.DocAsync(admin, new
        {
            docType = "ISSUE", warehouseId = site.Id, projectId = project.Id, lines = new[] { new { materialId = brick.Id, quantity = 60m } },
        });
        Assert.Equal(9_000_000m, await LedgerAsync(project.Id, "INCURRED"));
        Assert.Equal(9_000_000m, await LedgerAsync(project.Id, "COMMITTED"));
        var control = await admin.OkAsync(admin.GetAsync<CostControl>($"/api/projects/{project.Id}/cost-control"));
        Assert.Equal(9_000_000m, control.EstimateAtCompletion);
    }

    private static Task<ApiClient.Result<JsonElement>> ConfirmDirectAsync(ApiClient api, long poId, object body) =>
        api.PostAsync<JsonElement>($"/api/purchase-orders/{poId}/direct-deliveries", body);

    /// <summary>
    /// BAD-021: hàng giao thẳng công trường ghi chi phí thực hiện khi công trường xác nhận nhận hàng (đợt giao của đơn, theo đơn giá PO); kho từ chối phiếu
    /// nhập cho phần đã xác nhận giao thẳng; quyết toán chỉ ghi chênh lệch (không ghi lại giá trị hàng giao thẳng).
    /// </summary>
    [Fact]
    public async Task BAD021_drop_ship_is_costed_when_the_site_confirms_it_and_settlement_posts_only_the_difference()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var concrete = await Commercial.ActiveMaterialAsync(admin, "Bê tông xác nhận giao thẳng", "M3");
        var sand = await Commercial.ActiveMaterialAsync(admin, "Cát xác nhận giao thẳng", "M3");
        var (s, _) = await Commercial.SupplierAsync(f, admin, "NCC xác nhận giao thẳng");
        var site = await Ops.WarehouseAsync(admin, "SITE", project.Id, "Kho xác nhận giao thẳng");
        // concrete 30 × 1,500,000 = 45,000,000; sand 20 × 300,000 = 6,000,000
        var po = await ApproveAsync(admin, director, await TwoLinePoAsync(admin, project.Id, s.PartnerId, (concrete.Id, 30m, 1_500_000m), (sand.Id, 20m, 300_000m)));
        var cl = po.Lines.Single(l => l.MaterialId == concrete.Id);
        var sl = po.Lines.Single(l => l.MaterialId == sand.Id);
        await Ops.DocAsync(admin, new
        {
            docType = "RECEIPT", warehouseId = site.Id, poId = po.Id, lines = new[] { new { materialId = sand.Id, quantity = 20m, poLineId = sl.Id } },
        });

        // the site confirms 20 m3 of concrete poured on arrival: cost incurred now, at the order price
        var confirmed = await ConfirmDirectAsync(admin, po.Id, new { note = "Đổ bê tông móng", lines = new[] { new { poLineId = cl.Id, quantity = 20m } } });
        Assert.True(confirmed.Error is null, $"{confirmed.Status} {confirmed.Body}");
        var delivery = confirmed.Data;
        Assert.Equal(("DELIVERED", true), (delivery.GetProperty("status").GetString(), delivery.GetProperty("directToSite").GetBoolean()));
        Assert.Equal(30_000_000m, await LedgerAsync(project.Id, "INCURRED", "PO_DELIVERY"));
        Assert.Equal(51_000_000m, await LedgerAsync(project.Id, "COMMITTED")); // the commitment stays until settlement
        // more than is still open on the line is refused
        Assert.Equal("QTY_EXCEEDS_PO", (await ConfirmDirectAsync(admin, po.Id, new { lines = new[] { new { poLineId = cl.Id, quantity = 11m } } })).Error?.Code);

        // the warehouse refuses a receipt of the quantity already confirmed as delivered straight to site (no double count) ...
        var twice = await admin.PostAsync<StockDocDetail>("/api/stock-documents", new
        {
            docType = "RECEIPT", warehouseId = site.Id, poId = po.Id, lines = new[] { new { materialId = concrete.Id, quantity = 15m, poLineId = cl.Id } },
        });
        Assert.Equal("PO_LINE_DIRECT_DELIVERED", twice.Error?.Code);
        // ... and the receipt drafted from the order only offers what is left (10 m3)
        var fromPo = await admin.OkAsync(admin.PostAsync<StockDocDetail>($"/api/stock-documents/from-po/{po.Id}", new { warehouseId = site.Id }));
        Assert.Equal(10m, fromPo.Lines.Single().Quantity);
        await Ops.PostAsync(admin, fromPo);
        Assert.Equal("RECEIVED", (await admin.OkAsync(admin.GetAsync<PoDetail>($"/api/purchase-orders/{po.Id}"))).Status);
        await Ops.DocAsync(admin, new
        {
            docType = "ISSUE", warehouseId = site.Id, projectId = project.Id,
            lines = new[] { new { materialId = concrete.Id, quantity = 10m }, new { materialId = sand.Id, quantity = 20m } },
        });
        Assert.Equal(30_000_000m + 15_000_000m + 6_000_000m, await LedgerAsync(project.Id, "INCURRED"));

        // the supplier grants 1 % off (510,000, agreed on the sand delivery) and invoices 50,490,000: every unit is already used, so the settlement
        // posts only that difference, spread by the goods value of the lines (drop-ship included)
        await DiscountAsync(admin, po.Id, sl.Id, 20m, 510_000m);
        await PostedInvoiceAsync(admin, s.PartnerId, project.Id, po.Id, 50_490_000m, [
            new { description = "Bê tông M300", uomText = "m3", quantity = 30m, unitPrice = 1_485_000m, vatRate = 10m, amount = 44_550_000m,
                  matches = new[] { new { poLineId = cl.Id, quantity = 30m, amount = 44_550_000m } } },
            new { description = "Cát", uomText = "m3", quantity = 20m, unitPrice = 297_000m, vatRate = 10m, amount = 5_940_000m,
                  matches = new[] { new { poLineId = sl.Id, quantity = 20m, amount = 5_940_000m } } },
        ]);
        await SettleAsync(admin, director, po.Id);
        await using (var cn = new SqlConnection(f.ConnectionString))
        {
            var rows = (await cn.QueryAsync<(string Stage, long SourceLineId, decimal Amount)>(
                "SELECT Stage, SourceLineId, Amount FROM fin.ProjectLedger WHERE SourceType = N'PO_SETTLEMENT' AND SourceId = @id ORDER BY Stage, SourceLineId",
                new { id = po.Id })).ToList();
            Assert.Equal(new[] { ("COMMITTED", cl.Id, -450_000m), ("COMMITTED", sl.Id, -60_000m), ("INCURRED", cl.Id, -450_000m), ("INCURRED", sl.Id, -60_000m) },
                rows.OrderBy(r => r.Stage).ThenBy(r => r.SourceLineId == cl.Id ? 0 : 1).ToArray());
        }
        Assert.Equal(50_490_000m, await LedgerAsync(project.Id, "INCURRED"));
        Assert.Equal(50_490_000m, await LedgerAsync(project.Id, "COMMITTED"));
        Assert.True((await Procurement.SummaryAsync(admin, project.Id)).PoReconciled);
        // the drop-ship cost relieves the order line's commitment once: the forecast is what is owed
        var control = await admin.OkAsync(admin.GetAsync<CostControl>($"/api/projects/{project.Id}/cost-control"));
        Assert.Equal(50_490_000m, control.EstimateAtCompletion);
    }
}

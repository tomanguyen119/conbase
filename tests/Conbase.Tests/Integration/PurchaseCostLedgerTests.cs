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
/// 3. Chênh lệch giá khi quyết toán mà hàng của đơn còn tồn kho: giữ ghi INCURRED toàn bộ (giá tồn bình quân gia quyền không điều chỉnh an toàn được từ phân
///    hệ tài chính) và cảnh báo trên vị thế / đề nghị quyết toán.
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

        // settlement: −500,000 COMMITTED and −500,000 INCURRED on each line (variance spread by received value)
        Assert.Equal(19_000_000m, await LedgerAsync(project.Id, "COMMITTED"));
        Assert.Equal(-1_000_000m, await LedgerAsync(project.Id, "INCURRED", "PO_SETTLEMENT", po.Id));

        var bd = await admin.OkAsync(admin.GetAsync<CostBreakdown>($"{Alloc(project.Id)}/breakdown"));
        // nothing left outside the WBS: the report by WBS adds up to the project totals
        Assert.Equal((0m, 0m), (bd.UnallocatedCommitted, bd.UnallocatedIncurred));
        Assert.Equal(19_000_000m, bd.Committed);
        Assert.Equal(bd.Committed, Wbs(bd, a, r => r.Committed) + Wbs(bd, b, r => r.Committed));
        Assert.Equal(bd.Incurred, Wbs(bd, a, r => r.Incurred) + Wbs(bd, b, r => r.Incurred));
        // and in the order's proportions: brick 9,500,000 → 60 / 40; sand 9,500,000 → all on "Thân"
        Assert.Equal(5_700_000m, Wbs(bd, a, r => r.Committed));
        Assert.Equal(3_800_000m + 9_500_000m, Wbs(bd, b, r => r.Committed));
        Assert.Equal(-300_000m, Wbs(bd, a, r => r.Incurred));
        Assert.Equal(-200_000m - 500_000m, Wbs(bd, b, r => r.Incurred));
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

    [Fact]
    public async Task W2_03_3_price_variance_with_goods_still_in_stock_is_kept_whole_and_flagged_on_the_settlement()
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

        var pos = await admin.OkAsync(admin.GetAsync<JsonElement>($"/api/supplier-payment-requests/po/{po.Id}/position"));
        Assert.True(pos.TryGetProperty("settlementWarnings", out var warnings));
        var warning = Assert.Single(warnings.EnumerateArray()).GetString()!;
        Assert.Contains("6.000.000", warning.Replace(",", "."));   // goods of the order still in stock, at the order price
        Assert.Contains("-1.000.000", warning.Replace(",", ".")); // the variance posted whole

        var st = await admin.OkAsync(admin.PostAsync<JsonElement>("/api/supplier-payment-requests", new { requestType = "SETTLEMENT", poId = po.Id }));
        Assert.True(st.TryGetProperty("warnings", out var sw));
        Assert.Single(sw.EnumerateArray());
        var id = st.GetProperty("id").GetInt64();
        var sub = await admin.OkAsync(admin.PostAsync<SupplierRequestDetail>($"/api/supplier-payment-requests/{id}/submit", null));
        await Commercial.ApproveAsync(director, sub.WorkflowInstanceId!.Value);
        // kept as before: the whole variance is INCURRED at settlement (the stock value stays at the order price)
        Assert.Equal(-1_000_000m, await LedgerAsync(project.Id, "INCURRED", "PO_SETTLEMENT", po.Id));
        Assert.Equal(4_000_000m - 1_000_000m, await LedgerAsync(project.Id, "INCURRED"));
    }
}

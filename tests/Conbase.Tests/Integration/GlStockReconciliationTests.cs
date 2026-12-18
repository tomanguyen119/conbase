using Conbase.Application.Accounting;
using Conbase.Application.Admin;
using Conbase.Application.Inventory;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Simulation finding "lệch không giải thích: Vật tư tồn kho (152)": the stock ledger counts every document, the ledger only what was posted since the
/// start date. The reconciliation explains the parts like it does for bank accounts; a transfer of the whole stock no longer leaks a rounding residue.
/// </summary>
[Collection("api")]
public class GlStockReconciliationTests(ConbaseFactory f)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");

    private static async Task<StockDocDetail> ReceiptAsync(ApiClient api, long warehouseId, long materialId, decimal qty, decimal cost, DateOnly date)
    {
        var doc = await api.OkAsync(api.PostAsync<StockDocDetail>("/api/stock-documents", new
        {
            docType = "RECEIPT", warehouseId, docDate = D(date), reason = "Nhập kho",
            lines = new[] { new { materialId, quantity = qty, unitCost = (decimal?)cost } },
        }));
        return await Ops.PostAsync(api, doc);
    }

    [Fact]
    public async Task Stock_account_difference_is_explained_and_transfers_keep_the_value()
    {
        var admin = await f.LoginAsync();
        var c = await admin.OkAsync(admin.PostAsync<CompanyDto>("/api/admin/companies", new { companyCode = TestData.Unique("KHO"), companyName = "Công ty đối chiếu kho", baseCurrencyCode = "VND" }));
        admin.UseCompany(c.Id);
        var brick = await Commercial.ActiveMaterialAsync(admin, "Gạch tuynel", "VIEN");
        var central = await Ops.WarehouseAsync(admin, "CENTRAL", null, "Kho trung tâm");
        var second = await Ops.WarehouseAsync(admin, "CENTRAL", null, "Kho phụ");
        var start = Today.AddDays(-5);

        // opening stock dated before the start date (no opening entry), then a receipt after it: average 30,010,000 / 30,000 = 1,000.3333…
        await ReceiptAsync(admin, central.Id, brick.Id, 20_000m, 1_000m, Today.AddDays(-10));
        await ReceiptAsync(admin, central.Id, brick.Id, 10_000m, 1_001m, Today.AddDays(-2));
        // the whole stock moves: the destination receives exactly the value that left (30,000 × 1,000.3333 would lose 1 đồng)
        var transfer = await admin.OkAsync(admin.PostAsync<StockDocDetail>("/api/stock-documents", new
        {
            docType = "TRANSFER_OUT", warehouseId = central.Id, counterWarehouseId = second.Id, docDate = D(Today.AddDays(-1)), reason = "Chuyển kho",
            lines = new[] { new { materialId = brick.Id, quantity = 30_000m, unitCost = (decimal?)null } },
        }));
        await Ops.PostAsync(admin, transfer);
        Assert.Equal(30_010_000m, (await Ops.BalanceAsync(admin, second.Id, brick.Id))!.TotalValue);

        await admin.OkAsync(admin.PostAsync<int>("/api/gl/accounts/seed", new { }));
        await admin.OkAsync(admin.PostAsync<GlRunDto>("/api/gl/enable", new { startDate = D(start), confirm = true }));
        // posted in the stock ledger after the last posting run: no entry yet
        await ReceiptAsync(admin, second.Id, brick.Id, 5m, 2_000m, Today);

        var recon = await admin.OkAsync(admin.GetAsync<List<GlReconItem>>("/api/gl/reconciliation"));
        var stock = recon.Single(x => x.Code == "STOCK");
        Assert.Equal((30_020_000m, 10_010_000m), (stock.Subledger, stock.Ledger));
        Assert.Equal(-20_000_000m, stock.Explained.Single(e => e.Label.StartsWith("Phiếu kho trước ngày")).Amount);
        Assert.Equal(-10_000m, stock.Explained.Single(e => e.Label.StartsWith("Phiếu kho đã ghi sổ kho chưa có bút toán")).Amount);
        Assert.Equal(0m, stock.Unexplained);
    }
}

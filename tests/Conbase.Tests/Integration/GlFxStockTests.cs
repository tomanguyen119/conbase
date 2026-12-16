using Conbase.Application.Accounting;
using Conbase.Application.Admin;
using Conbase.Application.Finance;
using Conbase.Application.Inventory;
using Conbase.Application.Purchasing;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Stock received on a USD purchase order: valued in VND at the order price × the company's rate of the receipt date (posting refused without a rate,
/// the draft shows 0 until then); the ledger posts it automatically with the USD amount kept on "received not invoiced", the USD supplier invoice
/// clears that amount at its own rate and the remaining VND is the realized difference the closing settles.
/// </summary>
[Collection("api")]
public class GlFxStockTests(ConbaseFactory f)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");

    [Fact]
    public async Task Usd_order_receipt_is_valued_in_vnd_and_posts_with_its_usd_amount()
    {
        var admin = await f.LoginAsync();
        var c = await admin.OkAsync(admin.PostAsync<CompanyDto>("/api/admin/companies", new { companyCode = TestData.Unique("FXK"), companyName = "Công ty nhập khẩu", baseCurrencyCode = "VND" }));
        admin.UseCompany(c.Id);
        var dirUser = await TestData.CreateUserAsync(f, admin, "dirfx", [("DIRECTOR", "TENANT", null)], c.Id);
        var director = await f.LoginAsync(dirUser.UserName, TestData.Password);
        director.UseCompany(c.Id);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var pump = await Commercial.ActiveMaterialAsync(admin, "Bơm nhập khẩu", "KG");
        var (s, _) = await Commercial.SupplierAsync(f, admin, "NCC nước ngoài");
        // the approval converts the commitment into VND (V059): today's rate first
        await admin.OkAsync(admin.PutAsync<GlRateDto>("/api/gl/fx/rates", new { currencyCode = "USD", rateDate = D(Today), rate = 25_200m }));
        var po = await Ops.ApprovedPoAsync(admin, director, project.Id, s.PartnerId, pump.Id, 10m, 100m, "USD");
        var central = await Ops.WarehouseAsync(admin, "CENTRAL", null, "Kho nhập khẩu");
        var receiptDate = Today.AddDays(-1);

        // ---- draft without a rate: cost 0, posting refused with a clear reason
        var doc = await admin.OkAsync(admin.PostAsync<StockDocDetail>($"/api/stock-documents/from-po/{po.Id}", new { warehouseId = central.Id }));
        doc = await admin.OkAsync(admin.PutAsync<StockDocDetail>($"/api/stock-documents/{doc.Id}", new
        {
            docType = "RECEIPT", warehouseId = central.Id, poId = po.Id, docDate = D(receiptDate), rowVersion = doc.RowVersion,
            lines = new[] { new { materialId = pump.Id, quantity = 10m, poLineId = po.Lines.Single().Id } },
        }));
        Assert.Equal(0m, doc.Lines.Single().UnitCost);
        var refused = await admin.PostAsync<StockDocDetail>($"/api/stock-documents/{doc.Id}/post", null);
        Assert.Equal("FX_RATE_MISSING", refused.Error!.Code);
        Assert.Contains("USD", refused.Error.Message);

        // ---- with the rate of the receipt date: 100 USD × 25 000 per unit, stock worth 25 000 000 VND
        await admin.OkAsync(admin.PutAsync<GlRateDto>("/api/gl/fx/rates", new { currencyCode = "USD", rateDate = D(receiptDate), rate = 25_000m }));
        doc = await Ops.PostAsync(admin, doc);
        Assert.Equal(("POSTED", 2_500_000m), (doc.Status, doc.Lines.Single().UnitCost));
        Assert.Equal(25_000_000m, (await Ops.BalanceAsync(admin, central.Id, pump.Id))!.TotalValue);

        // ---- the USD invoice a day later at 25 200
        await admin.OkAsync(admin.PutAsync<GlRateDto>("/api/gl/fx/rates", new { currencyCode = "USD", rateDate = D(Today), rate = 25_200m }));
        var inv = await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>("/api/ap-invoices", new
        {
            partnerId = s.PartnerId, projectId = project.Id, poId = po.Id, invoiceNo = TestData.Unique("INV"), invoiceDate = D(Today), subtotalAmount = 1_000m, vatAmount = 100m,
        }));
        await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>($"/api/ap-invoices/{inv.Id}/post", null));

        // ---- the ledger: both documents post automatically, "received not invoiced" nets to 0 USD with 200 000 VND left
        await admin.OkAsync(admin.PostAsync<int>("/api/gl/accounts/seed", new { }));
        await admin.OkAsync(admin.PostAsync<GlRunDto>("/api/gl/enable", new { startDate = "2026-01-02", confirm = true }));
        var issues = await admin.OkAsync(admin.GetAsync<PagedResult<GlIssueDto>>("/api/gl/issues?pageSize=100"));
        Assert.DoesNotContain(issues.Items, i => i.SourceType is "STOCK_DOC" or "AP_INVOICE");

        var stockEntry = await EntryAsync(admin, "STOCK_DOC", doc.Id);
        var grniIn = stockEntry.Lines.Single(l => l.AccountCode == "3388");
        Assert.Equal((25_000_000m, "USD", 1_000m), (grniIn.Credit, grniIn.CurrencyCode, Math.Abs(grniIn.FxAmount!.Value)));
        var stockLine = stockEntry.Lines.Single(l => l.AccountCode.StartsWith("152"));
        Assert.Equal((25_000_000m, (string?)null), (stockLine.Debit, stockLine.CurrencyCode));

        var apEntry = await EntryAsync(admin, "AP_INVOICE", inv.Id);
        var grniOut = apEntry.Lines.Single(l => l.AccountCode == "3388");
        Assert.Equal((25_200_000m, "USD", 1_000m), (grniOut.Debit, grniOut.CurrencyCode, grniOut.FxAmount!.Value));
        var ap = apEntry.Lines.Single(l => l.AccountCode == "331");
        Assert.Equal((27_720_000m, "USD"), (ap.Credit, ap.CurrencyCode));

        var fx = await admin.OkAsync(admin.GetAsync<GlFxView>($"/api/gl/fx?asOf={D(Today)}"));
        var grni = fx.Balances.Single(b => b.AccountCode == "3388");
        Assert.Equal((0m, 200_000m, -200_000m), (grni.FxBalance, grni.VndBalance, grni.Difference!.Value));
        Assert.Equal(0m, fx.Balances.Single(b => b.AccountCode == "331").Difference!.Value);

        // ---- the closing would settle it as a 200 000 exchange loss
        var preview = await admin.OkAsync(admin.PostAsync<GlClosingPreview>("/api/gl/closings/preview", new { to = D(Today) }));
        Assert.Equal(-200_000m, preview.FxDifference);
    }

    private static async Task<GlEntryDetail> EntryAsync(ApiClient api, string sourceType, long sourceId)
    {
        var list = await api.OkAsync(api.GetAsync<PagedResult<GlEntryListItem>>($"/api/gl/entries?sourceType={sourceType}&pageSize=200"));
        var item = Assert.Single(list.Items, e => e.SourceId == sourceId && e.Kind == "AUTO");
        return await api.OkAsync(api.GetAsync<GlEntryDetail>($"/api/gl/entries/{item.Id}"));
    }
}

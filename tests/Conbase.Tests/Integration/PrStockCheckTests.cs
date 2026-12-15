using System.Net;
using Conbase.Application.Inventory;
using Conbase.Application.Purchasing;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>Before buying, a material request shows stock on site, stock elsewhere, goods still on order and other open requests of the project.</summary>
[Collection("api")]
public class PrStockCheckTests(ConbaseFactory f)
{
    [Fact]
    public async Task Request_shows_site_stock_other_warehouses_open_orders_and_other_requests()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var other = await Fin.ActiveProjectAsync(f, admin, director);
        var cement = await Commercial.ActiveMaterialAsync(admin, "Xi măng tồn kho", "BAO");
        var unused = await Commercial.ActiveMaterialAsync(admin, "Vật tư chưa có", "KG");
        var (s, _) = await Commercial.SupplierAsync(f, admin, "NCC kiểm tồn");

        var site = await Ops.WarehouseAsync(admin, "SITE", project.Id, "Kho CT kiểm tồn");
        var central = await Ops.WarehouseAsync(admin, "CENTRAL", null, "Kho tổng kiểm tồn");
        var otherSite = await Ops.WarehouseAsync(admin, "SITE", other.Id, "Kho CT khác");
        async Task In(WarehouseDetail w, decimal q) =>
            await Ops.DocAsync(admin, new { docType = "RECEIPT", warehouseId = w.Id, reason = "Tồn đầu kỳ", lines = new[] { new { materialId = cement.Id, quantity = q, unitCost = 90_000m } } });
        await In(site, 30m);
        await In(central, 200m);
        await In(otherSite, 15m);

        // 100 bags ordered for the project, 40 delivered: 60 still coming
        var po = await Ops.ApprovedPoAsync(admin, director, project.Id, s.PartnerId, cement.Id, 100m, 90_000m);
        await Ops.DocAsync(admin, new
        {
            docType = "RECEIPT", warehouseId = site.Id, poId = po.Id, lines = new[] { new { materialId = cement.Id, quantity = 40m, poLineId = po.Lines.Single().Id } },
        });
        // an approved request not yet ordered, and a draft (not counted)
        async Task<PrDetail> Pr(decimal q) => await admin.OkAsync(admin.PostAsync<PrDetail>("/api/purchase-requests", new
        {
            projectId = project.Id, purpose = "Thi công", lines = new[] { new { materialId = cement.Id, quantity = q, estimatedUnitPrice = 90_000m } },
        }));
        var approved = await Pr(25m);
        approved = await admin.OkAsync(admin.PostAsync<PrDetail>($"/api/purchase-requests/{approved.Id}/submit", null));
        await Commercial.ApproveAsync(director, approved.WorkflowInstanceId!.Value);
        var draft = await Pr(50m);

        var check = await admin.OkAsync(admin.GetAsync<PrStockCheck>($"/api/purchase-requests/{draft.Id}/stock-check"));
        Assert.True(check.CanViewWarehouses);
        var c = Assert.Single(check.Items);
        Assert.Equal((70m, 215m, 60m, 25m), (c.SiteStock, c.OtherStock, c.OnOrder, c.Requested));
        Assert.Equal(155m, c.Covered);
        Assert.Equal("BAO", c.UomCode);
        Assert.Equal(site.Id, c.Warehouses![0].WarehouseId); // the project's own warehouse first
        Assert.Equal(new[] { 70m, 200m, 15m }, c.Warehouses.Select(w => w.Quantity).ToArray());

        // the approved request does not count itself
        var own = Assert.Single((await admin.OkAsync(admin.GetAsync<PrStockCheck>($"/api/purchase-requests/{approved.Id}/stock-check"))).Items);
        Assert.Equal(0m, own.Requested);

        // while writing a new request: any materials, unknown stock reads zero
        var form = await admin.OkAsync(admin.GetAsync<PrStockCheck>(
            $"/api/purchase-requests/stock-check?projectId={project.Id}&materialIds={cement.Id}&materialIds={unused.Id}"));
        Assert.Equal(2, form.Items.Count);
        var none = form.Items.Single(i => i.MaterialId == unused.Id);
        Assert.Equal(0m, none.Covered + none.OtherStock);
        Assert.Empty(none.Warehouses!);
        // another project sees the 30+40 bags on this site as "other"
        var fromOther = Assert.Single((await admin.OkAsync(admin.GetAsync<PrStockCheck>(
            $"/api/purchase-requests/stock-check?projectId={other.Id}&materialIds={cement.Id}"))).Items);
        Assert.Equal((15m, 270m, 0m, 0m), (fromOther.SiteStock, fromOther.OtherStock, fromOther.OnOrder, fromOther.Requested));

        // a request of another project cannot be passed as the one to exclude
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync<PrStockCheck>(
            $"/api/purchase-requests/stock-check?projectId={other.Id}&materialIds={cement.Id}&excludePrId={draft.Id}")).Status);

        // buyers without the stock permission get the totals, not the warehouses; payables-only users get nothing
        var buyerUser = await TestData.CreateUserAsync(f, admin, "muahang_ton", [("PROCUREMENT", "TENANT", null)]);
        var buyer = await f.LoginAsync(buyerUser.UserName, TestData.Password);
        var limited = await buyer.OkAsync(buyer.GetAsync<PrStockCheck>($"/api/purchase-requests/{draft.Id}/stock-check"));
        Assert.False(limited.CanViewWarehouses);
        Assert.Null(Assert.Single(limited.Items).Warehouses);
        Assert.Equal(70m, limited.Items[0].SiteStock);
        var engUser = await TestData.CreateUserAsync(f, admin, "congno_ton", [("AI_AGENT_FINANCE", "TENANT", null)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.GetAsync<PrStockCheck>($"/api/purchase-requests/{draft.Id}/stock-check")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync<PrStockCheck>("/api/purchase-requests/987654321/stock-check")).Status);
    }
}

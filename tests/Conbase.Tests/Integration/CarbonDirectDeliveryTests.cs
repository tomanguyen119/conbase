using Conbase.Application.Carbon;
using Conbase.Application.Finance;
using Conbase.Application.Inventory;
using Conbase.Application.Purchasing;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// V073: material invoiced against an order line that never went through a warehouse (ready-mixed concrete poured on arrival) is delivered straight to
/// site and counted as a MATERIAL activity from the invoice; once the order line is received into a warehouse the record is voided, because the stock
/// issue counts it – nothing is counted twice.
/// </summary>
[Collection("api")]
public class CarbonDirectDeliveryTests(ConbaseFactory f)
{
    [Fact]
    public async Task Invoiced_order_lines_never_received_are_counted_once_as_direct_deliveries()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var concrete = await Commercial.ActiveMaterialAsync(admin, "Bê tông tươi M300", "M3");
        var sand = await Commercial.ActiveMaterialAsync(admin, "Cát vàng", "M3");
        var (s, _) = await Commercial.SupplierAsync(f, admin, "NCC bê tông giao thẳng");
        var po = await admin.OkAsync(admin.PostAsync<PoDetail>("/api/purchase-orders", new
        {
            projectId = project.Id, supplierPartnerId = s.PartnerId, currencyCode = "VND",
            lines = new object[]
            {
                new { materialId = concrete.Id, quantity = 30m, unitPrice = 1_500_000m, vatRate = 10m },
                new { materialId = sand.Id, quantity = 20m, unitPrice = 300_000m, vatRate = 10m },
            },
        }));
        po = await admin.OkAsync(admin.PostAsync<PoDetail>($"/api/purchase-orders/{po.Id}/submit", null));
        await Commercial.ApproveAsync(director, po.WorkflowInstanceId!.Value);
        po = await admin.OkAsync(admin.GetAsync<PoDetail>($"/api/purchase-orders/{po.Id}"));
        var cl = po.Lines.Single(l => l.MaterialId == concrete.Id);
        var sl = po.Lines.Single(l => l.MaterialId == sand.Id);

        // sand goes through the site warehouse; concrete is poured on arrival (no receipt)
        var site = await Ops.WarehouseAsync(admin, "SITE", project.Id, "Kho CT giao thẳng");
        await Ops.DocAsync(admin, new
        {
            docType = "RECEIPT", warehouseId = site.Id, poId = po.Id, lines = new[] { new { materialId = sand.Id, quantity = 20m, poLineId = sl.Id } },
        });
        var inv = await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>("/api/ap-invoices", new
        {
            partnerId = s.PartnerId, projectId = project.Id, poId = po.Id, invoiceNo = TestData.Unique("HD"), invoiceDate = "2026-12-01",
            subtotalAmount = 24_000_000m, vatAmount = 2_400_000m,
            lines = new object[]
            {
                new { description = "Bê tông thương phẩm M300 (bơm)", uomText = "m3", quantity = 12m, unitPrice = 1_500_000m, vatRate = 10m, amount = 18_000_000m,
                      matches = new[] { new { poLineId = cl.Id, quantity = 12m, amount = 18_000_000m } } },
                new { description = "Cát vàng", uomText = "m3", quantity = 20m, unitPrice = 300_000m, vatRate = 10m, amount = 6_000_000m,
                      matches = new[] { new { poLineId = sl.Id, quantity = 20m, amount = 6_000_000m } } },
            },
        }));
        await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>($"/api/ap-invoices/{inv.Id}/post", null));

        var sync = await admin.OkAsync(admin.PostAsync<SyncResult>($"/api/projects/{project.Id}/carbon-sync", null));
        Assert.Equal((1, 0, 0), (sync.Added, sync.Updated, sync.Voided));
        var list = await admin.OkAsync(admin.GetAsync<PagedResult<ActivityDto>>($"/api/projects/{project.Id}/carbon-activities"));
        var direct = list.Items.Single();
        Assert.Equal(("DIRECT_DELIVERY", "MATERIAL", 12m, "M3", concrete.Id, (byte)3, "S3_MATERIAL", inv.InvoiceNo),
            (direct.SourceType, direct.ActivityType, direct.Quantity, direct.Unit, direct.MaterialId!.Value, direct.Scope, direct.ScopeCategory, direct.SourceRef));
        Assert.Equal(new DateOnly(2026, 12, 1), direct.ActivityDate);
        // run again: nothing new
        var again = await admin.OkAsync(admin.PostAsync<SyncResult>($"/api/projects/{project.Id}/carbon-sync", null));
        Assert.Equal((0, 0, 0), (again.Added, again.Updated, again.Voided));

        // the rest of the concrete is received into the site warehouse after all: the line is now stock – counted when issued, not twice
        await Ops.DocAsync(admin, new
        {
            docType = "RECEIPT", warehouseId = site.Id, poId = po.Id, lines = new[] { new { materialId = concrete.Id, quantity = 18m, poLineId = cl.Id } },
        });
        var later = await admin.OkAsync(admin.PostAsync<SyncResult>($"/api/projects/{project.Id}/carbon-sync", null));
        Assert.Equal((0, 1), (later.Added, later.Voided));
        var all = await admin.OkAsync(admin.GetAsync<PagedResult<ActivityDto>>($"/api/projects/{project.Id}/carbon-activities?includeVoid=true"));
        Assert.Equal("VOID", all.Items.Single(a => a.Id == direct.Id).Status);
    }
}

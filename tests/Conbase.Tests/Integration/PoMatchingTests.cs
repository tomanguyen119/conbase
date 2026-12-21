using System.Net;
using System.Text.Json;
using Conbase.Application.Finance;
using Conbase.Application.Inventory;
using Conbase.Application.Purchasing;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>Three-way match: ordered – received (net of returns and discounts) – invoiced, per order and summed over the filter.</summary>
[Collection("api")]
public class PoMatchingTests(ConbaseFactory f)
{
    private static Task<PoMatchPage> ListAsync(ApiClient api, long projectId, string? status = null) =>
        api.OkAsync(api.GetAsync<PoMatchPage>($"/api/po-matching?projectId={projectId}{(status is null ? "" : $"&status={status}")}"));

    private static async Task<ApInvoiceDetail> InvoiceAsync(ApiClient api, long partnerId, long projectId, long poId, decimal subtotal)
    {
        var inv = await api.OkAsync(api.PostAsync<ApInvoiceDetail>("/api/ap-invoices", new
        {
            partnerId, projectId, poId, invoiceNo = TestData.Unique("HD"), invoiceDate = "2026-12-01", subtotalAmount = subtotal, vatAmount = subtotal / 10,
        }));
        return await api.OkAsync(api.PostAsync<ApInvoiceDetail>($"/api/ap-invoices/{inv.Id}/post", null));
    }

    private static async Task<StockDocDetail> ReceiveAsync(ApiClient api, PoDetail po, long warehouseId, long materialId, decimal qty)
    {
        var doc = await api.OkAsync(api.PostAsync<StockDocDetail>($"/api/stock-documents/from-po/{po.Id}", new { warehouseId }));
        doc = await api.OkAsync(api.PutAsync<StockDocDetail>($"/api/stock-documents/{doc.Id}", new
        {
            docType = "RECEIPT", warehouseId, poId = po.Id, rowVersion = doc.RowVersion,
            lines = new[] { new { materialId, quantity = qty, poLineId = po.Lines.Single().Id } },
        }));
        return await Ops.PostAsync(api, doc);
    }

    [Fact]
    public async Task Orders_move_from_waiting_to_uninvoiced_to_matched_and_invoices_ahead_of_goods_are_flagged()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var sand = await Commercial.ActiveMaterialAsync(admin, "Cát đối chiếu", "M3");
        var (s, _) = await Commercial.SupplierAsync(f, admin, "NCC cát đối chiếu");
        var site = await Ops.WarehouseAsync(admin, "SITE", project.Id, "Kho cát");
        var a = await Ops.ApprovedPoAsync(admin, director, project.Id, s.PartnerId, sand.Id, 100m, 1_000m);

        var row = (await ListAsync(admin, project.Id)).Page.Items.Single(x => x.PoId == a.Id);
        Assert.Equal(PoMatchStatus.WaitingGoods, row.MatchStatus);
        Assert.Equal(100_000m, row.OrderedSubtotal);
        Assert.Equal(0m, row.ReceivedSubtotal);

        // 60 m3 in, nothing invoiced: goods received not invoiced
        await ReceiveAsync(admin, a, site.Id, sand.Id, 60m);
        row = (await ListAsync(admin, project.Id)).Page.Items.Single(x => x.PoId == a.Id);
        Assert.Equal(PoMatchStatus.Uninvoiced, row.MatchStatus);
        Assert.Equal(60_000m, row.ReceivedSubtotal);
        Assert.Equal(-60_000m, row.Difference);
        Assert.NotNull(row.LastReceiptDate);

        // invoiced what came in, the rest is still on its way
        await InvoiceAsync(admin, s.PartnerId, project.Id, a.Id, 60_000m);
        row = (await ListAsync(admin, project.Id)).Page.Items.Single(x => x.PoId == a.Id);
        Assert.Equal(PoMatchStatus.WaitingGoods, row.MatchStatus);
        Assert.Equal(0m, row.Difference);

        await ReceiveAsync(admin, a, site.Id, sand.Id, 40m);
        Assert.Equal(PoMatchStatus.Uninvoiced, (await ListAsync(admin, project.Id)).Page.Items.Single(x => x.PoId == a.Id).MatchStatus);
        await InvoiceAsync(admin, s.PartnerId, project.Id, a.Id, 40_000m);
        row = (await ListAsync(admin, project.Id)).Page.Items.Single(x => x.PoId == a.Id);
        Assert.Equal(PoMatchStatus.Matched, row.MatchStatus);
        Assert.Equal("RECEIVED", row.PoStatus);

        // second order invoiced before any delivery
        var b = await Ops.ApprovedPoAsync(admin, director, project.Id, s.PartnerId, sand.Id, 50m, 2_000m);
        await InvoiceAsync(admin, s.PartnerId, project.Id, b.Id, 30_000m);
        var page = await ListAsync(admin, project.Id);
        Assert.Equal(b.Id, page.Page.Items[0].PoId); // problems first
        Assert.Equal(PoMatchStatus.OverInvoiced, page.Page.Items[0].MatchStatus);
        Assert.Equal(new PoMatchSummary(2, 1, 30_000m, 0, 0m, 0, 1), page.Summary);
        var over = await ListAsync(admin, project.Id, PoMatchStatus.OverInvoiced);
        Assert.Equal(b.Id, Assert.Single(over.Page.Items).PoId);
        Assert.Equal(2, over.Summary.Total); // the summary ignores the status filter

        // the payment position (supplier requests) reads the same numbers
        var pos = await admin.OkAsync(admin.GetAsync<PoPaymentPosition>($"/api/supplier-payment-requests/po/{a.Id}/position"));
        Assert.Equal(100_000m, pos.ReceivedSubtotal);
        Assert.Equal(100_000m, pos.InvoicedSubtotal);

        var detail = await admin.OkAsync(admin.GetAsync<PoMatchDetail>($"/api/po-matching/{a.Id}"));
        var line = Assert.Single(detail.Lines);
        Assert.Equal(100m, line.NetQuantity);
        Assert.Equal(0m, line.RemainingQuantity);
        Assert.Equal(new[] { 60_000m, 40_000m }, detail.StockDocuments.Select(d => d.Value).ToArray());
        Assert.All(detail.StockDocuments, d => Assert.Equal("POSTED", d.Status));
        Assert.Equal(new[] { 60_000m, 40_000m }, detail.Invoices.Select(i => i.SubtotalAmount).ToArray());
        Assert.Empty(detail.Discrepancies);
    }

    [Fact]
    public async Task Matching_needs_order_or_payable_view_and_rejects_unknown_statuses()
    {
        var admin = await f.LoginAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync<PoMatchPage>("/api/po-matching?status=WHATEVER")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync<PoMatchDetail>("/api/po-matching/987654321")).Status);
        var engineerUser = await TestData.CreateUserAsync(f, admin, "kysu", [("SITE_ENGINEER", "TENANT", null)]);
        var engineer = await f.LoginAsync(engineerUser.UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.GetAsync<PoMatchPage>("/api/po-matching")).Status);
        // payables accountants (no order permission) may look
        var accountantUser = await TestData.CreateUserAsync(f, admin, "congno", [("AI_AGENT_FINANCE", "TENANT", null)]);
        var accountant = await f.LoginAsync(accountantUser.UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.OK, (await accountant.GetAsync<PoMatchPage>("/api/po-matching")).Status);
    }

    /// <summary>
    /// AQ-04-01 (W2b-B): goods the site confirmed as delivered straight to site (BAD-021) count as delivered in the three-way match – an order delivered
    /// that way and invoiced exactly is matched, not "over-invoiced".
    /// </summary>
    [Fact]
    public async Task AQ0401_confirmed_drop_ship_counts_as_delivered_in_the_three_way_match()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var gravel = await Commercial.ActiveMaterialAsync(admin, "Đá giao thẳng đối chiếu", "M3");
        var (s, _) = await Commercial.SupplierAsync(f, admin, "NCC đá giao thẳng đối chiếu");
        var po = await Ops.ApprovedPoAsync(admin, director, project.Id, s.PartnerId, gravel.Id, 10m, 500_000m);
        var confirmed = await admin.PostAsync<JsonElement>($"/api/purchase-orders/{po.Id}/direct-deliveries",
            new { lines = new[] { new { poLineId = po.Lines.Single().Id, quantity = 10m } } });
        Assert.True(confirmed.Error is null, $"{confirmed.Status} {confirmed.Body}");
        await InvoiceAsync(admin, s.PartnerId, project.Id, po.Id, 5_000_000m);

        var detail = await admin.OkAsync(admin.GetAsync<JsonElement>($"/api/po-matching/{po.Id}"));
        var head = detail.GetProperty("head");
        Assert.Equal(PoMatchStatus.Matched, head.GetProperty("matchStatus").GetString());
        Assert.Equal((5_000_000m, 0m), (head.GetProperty("settledSubtotal").GetDecimal(), head.GetProperty("difference").GetDecimal()));
        Assert.Equal(10m, detail.GetProperty("lines")[0].GetProperty("directQuantity").GetDecimal());
        Assert.Contains((await ListAsync(admin, project.Id, PoMatchStatus.Matched)).Page.Items, r => r.PoId == po.Id);
    }
}

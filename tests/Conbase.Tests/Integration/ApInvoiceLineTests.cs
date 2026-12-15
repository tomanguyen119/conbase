using System.Net;
using Conbase.Application.Finance;
using Conbase.Application.Inventory;
using Conbase.Application.Purchasing;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Supplier invoice lines follow the invoice (own names, units, grouping, discount lines); matching them to order lines is optional, many-to-many, in the
/// order's unit, and allowed after posting.
/// </summary>
[Collection("api")]
public class ApInvoiceLineTests(ConbaseFactory f)
{
    private sealed record Setup(ApiClient Admin, long ProjectId, long PartnerId, PoDetail Po, PoLineDto Cement, PoLineDto Steel);

    /// <summary>Order: 100 bags of cement at 90,000 and 1,000 kg of steel at 16,000; 30 bags and all the steel received.</summary>
    private async Task<Setup> SetupAsync()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var cement = await Commercial.ActiveMaterialAsync(admin, "Xi măng PCB40", "BAO");
        var steel = await Commercial.ActiveMaterialAsync(admin, "Thép D10", "KG");
        var (s, _) = await Commercial.SupplierAsync(f, admin, "NCC vật liệu dòng HĐ");
        var po = await admin.OkAsync(admin.PostAsync<PoDetail>("/api/purchase-orders", new
        {
            projectId = project.Id, supplierPartnerId = s.PartnerId, currencyCode = "VND",
            lines = new object[]
            {
                new { materialId = cement.Id, quantity = 100m, unitPrice = 90_000m, vatRate = 10m },
                new { materialId = steel.Id, quantity = 1_000m, unitPrice = 16_000m, vatRate = 10m },
            },
        }));
        po = await admin.OkAsync(admin.PostAsync<PoDetail>($"/api/purchase-orders/{po.Id}/submit", null));
        await Commercial.ApproveAsync(director, po.WorkflowInstanceId!.Value);
        po = await admin.OkAsync(admin.GetAsync<PoDetail>($"/api/purchase-orders/{po.Id}"));
        var cl = po.Lines.Single(l => l.MaterialId == cement.Id);
        var sl = po.Lines.Single(l => l.MaterialId == steel.Id);

        var site = await Ops.WarehouseAsync(admin, "SITE", project.Id, "Kho dòng HĐ");
        var doc = await admin.OkAsync(admin.PostAsync<StockDocDetail>($"/api/stock-documents/from-po/{po.Id}", new { warehouseId = site.Id }));
        doc = await admin.OkAsync(admin.PutAsync<StockDocDetail>($"/api/stock-documents/{doc.Id}", new
        {
            docType = "RECEIPT", warehouseId = site.Id, poId = po.Id, rowVersion = doc.RowVersion,
            lines = new object[]
            {
                new { materialId = cement.Id, quantity = 30m, poLineId = cl.Id },
                new { materialId = steel.Id, quantity = 1_000m, poLineId = sl.Id },
            },
        }));
        await Ops.PostAsync(admin, doc);
        return new Setup(admin, project.Id, s.PartnerId, po, cl, sl);
    }

    private static object Invoice(Setup x, decimal subtotal, decimal vat, object[]? lines, long? poId = -1, string? rowVersion = null) => new
    {
        partnerId = x.PartnerId, projectId = x.ProjectId, poId = poId == -1 ? x.Po.Id : poId, invoiceNo = TestData.Unique("HD"), invoiceDate = "2026-12-01",
        subtotalAmount = subtotal, vatAmount = vat, lines, rowVersion,
    };

    [Fact]
    public async Task Lines_follow_the_invoice_and_are_matched_to_order_lines_in_the_order_unit_even_after_posting()
    {
        var x = await SetupAsync();
        var api = x.Admin;
        // cement billed in tonnes (2 t = 40 bags), steel grouped with transport, a commercial discount line
        object Cement(object[]? matches) => new
        {
            description = "Xi măng Nghi Sơn PCB40 (bao 50kg)", uomText = "tấn", quantity = 2m, unitPrice = 1_800_000m, vatRate = 10m, amount = 3_600_000m, matches,
        };
        var steelLine = new { description = "Thép cuộn D10 + vận chuyển đến chân công trình", uomText = "lô", quantity = 1m, unitPrice = 16_500_000m, vatRate = 10m,
            amount = 16_500_000m };
        var discount = new { description = "Chiết khấu thương mại", vatRate = 10m, amount = -300_000m };

        // the lines must add up to the header
        var bad = await api.PostAsync<ApInvoiceDetail>("/api/ap-invoices", Invoice(x, 19_700_000m, 1_980_000m, [Cement(null), steelLine, discount]));
        Assert.Equal(HttpStatusCode.BadRequest, bad.Status);
        // a discount line is not matched to goods
        var negMatch = await api.PostAsync<ApInvoiceDetail>("/api/ap-invoices", Invoice(x, 19_800_000m, 1_980_000m, [Cement(null), steelLine,
            new { description = "Chiết khấu thương mại", vatRate = 10m, amount = -300_000m, matches = new[] { new { poLineId = x.Cement.Id, quantity = 1m, amount = 1m } } }]));
        Assert.Equal(HttpStatusCode.BadRequest, negMatch.Status);
        // never more than ordered (in the order's unit)
        var tooMuch = await api.PostAsync<ApInvoiceDetail>("/api/ap-invoices", Invoice(x, 19_800_000m, 1_980_000m,
            [Cement([new { poLineId = x.Cement.Id, quantity = 101m, amount = 3_600_000m }]), steelLine, discount]));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, tooMuch.Status);
        Assert.Equal("MATCH_EXCEEDS_ORDER", tooMuch.Error!.Code);
        // matched amount cannot exceed the line
        var overLine = await api.PostAsync<ApInvoiceDetail>("/api/ap-invoices", Invoice(x, 19_800_000m, 1_980_000m,
            [Cement([new { poLineId = x.Cement.Id, quantity = 40m, amount = 3_600_001m }]), steelLine, discount]));
        Assert.Equal(HttpStatusCode.BadRequest, overLine.Status);

        var inv = await api.OkAsync(api.PostAsync<ApInvoiceDetail>("/api/ap-invoices", Invoice(x, 19_800_000m, 1_980_000m,
            [Cement([new { poLineId = x.Cement.Id, quantity = 40m, amount = 3_600_000m }]), steelLine, discount])));
        Assert.Equal(3, inv.Lines.Count);
        Assert.Equal(new[] { 360_000m, 1_650_000m, -30_000m }, inv.Lines.Select(l => l.VatAmount).ToArray()); // VAT from the rate
        Assert.Equal("tấn", inv.Lines[0].UomText);
        var m = Assert.Single(inv.Lines[0].Matches);
        Assert.Equal((x.Cement.Id, 40m, "BAO"), (m.PoLineId, m.Quantity, m.UomCode));
        Assert.Empty(inv.Lines[1].Matches);

        inv = await api.OkAsync(api.PostAsync<ApInvoiceDetail>($"/api/ap-invoices/{inv.Id}/post", null));
        Assert.Equal("POSTED", inv.Status);
        Assert.Equal(3, inv.Lines.Count);

        // matched after posting: the grouped steel line, goods part only
        var steelId = inv.Lines[1].Id;
        var stale = inv.RowVersion;
        inv = await api.OkAsync(api.PutAsync<ApInvoiceDetail>($"/api/ap-invoices/{inv.Id}/matches", new
        {
            rowVersion = inv.RowVersion, lines = new[] { new { lineId = steelId, matches = new[] { new { poLineId = x.Steel.Id, quantity = 1_000m, amount = 16_000_000m } } } },
        }));
        Assert.Equal(16_000_000m, inv.Lines[1].MatchedAmount);
        Assert.Single(inv.Lines[0].Matches); // lines not sent keep their matches
        Assert.Equal("POSTED", inv.Status);
        Assert.Equal(19_800_000m, inv.SubtotalAmount); // no money changed
        var conflict = await api.PutAsync<ApInvoiceDetail>($"/api/ap-invoices/{inv.Id}/matches", new
        {
            rowVersion = stale, lines = new[] { new { lineId = steelId, matches = Array.Empty<object>() } },
        });
        Assert.Equal(HttpStatusCode.Conflict, conflict.Status);
        var foreign = await api.PutAsync<ApInvoiceDetail>($"/api/ap-invoices/{inv.Id}/matches", new
        {
            rowVersion = inv.RowVersion, lines = new[] { new { lineId = 987654321L, matches = Array.Empty<object>() } },
        });
        Assert.Equal(HttpStatusCode.BadRequest, foreign.Status);

        // three-way match per line: 40 bags billed, 30 received
        var detail = await api.OkAsync(api.GetAsync<PoMatchDetail>($"/api/po-matching/{x.Po.Id}"));
        var c = detail.Lines.Single(l => l.Id == x.Cement.Id);
        Assert.Equal((40m, 3_600_000m, 30m, 10m), (c.InvoicedQuantity, c.InvoicedAmount, c.NetQuantity, c.OverInvoicedQuantity));
        var st = detail.Lines.Single(l => l.Id == x.Steel.Id);
        Assert.Equal((1_000m, 0m), (st.InvoicedQuantity, st.OverInvoicedQuantity));
        var di = Assert.Single(detail.Invoices);
        Assert.Equal((3, 19_600_000m), (di.LineCount, di.MatchedAmount));
        Assert.Equal(200_000m, detail.UnmatchedInvoicedAmount); // transport 500,000 less the 300,000 discount

        // a second invoice cannot match more than the 60 bags still unbilled
        var lines = await api.OkAsync(api.GetAsync<List<PoLineForInvoice>>($"/api/ap-invoices/po-lines/{x.Po.Id}"));
        Assert.Equal((40m, 3_600_000m, 30m), (lines.Single(l => l.Id == x.Cement.Id).MatchedElsewhere, lines.Single(l => l.Id == x.Cement.Id).MatchedAmountElsewhere,
            lines.Single(l => l.Id == x.Cement.Id).NetReceived));
        var second = await api.PostAsync<ApInvoiceDetail>("/api/ap-invoices", Invoice(x, 1_000_000m, 100_000m,
            [new { description = "Xi măng", vatRate = 10m, amount = 1_000_000m, matches = new[] { new { poLineId = x.Cement.Id, quantity = 61m, amount = 1_000_000m } } }]));
        Assert.Equal("MATCH_EXCEEDS_ORDER", second.Error!.Code);
        // the line of another order is refused
        var other = await api.PostAsync<ApInvoiceDetail>("/api/ap-invoices", Invoice(x, 1_000_000m, 100_000m,
            [new { description = "Xi măng", vatRate = 10m, amount = 1_000_000m, matches = new[] { new { poLineId = 987654321L, quantity = 1m, amount = 1_000_000m } } }]));
        Assert.Equal(HttpStatusCode.BadRequest, other.Status);

        // a cancelled invoice frees what it matched and can no longer be matched
        inv = await api.OkAsync(api.PostAsync<ApInvoiceDetail>($"/api/ap-invoices/{inv.Id}/cancel", new { reason = "Sai hóa đơn" }));
        lines = await api.OkAsync(api.GetAsync<List<PoLineForInvoice>>($"/api/ap-invoices/po-lines/{x.Po.Id}"));
        Assert.All(lines, l => Assert.Equal(0m, l.MatchedElsewhere));
        var cancelled = await api.PutAsync<ApInvoiceDetail>($"/api/ap-invoices/{inv.Id}/matches", new
        {
            rowVersion = inv.RowVersion, lines = new[] { new { lineId = steelId, matches = Array.Empty<object>() } },
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, cancelled.Status);
    }

    [Fact]
    public async Task Header_only_invoices_keep_working_and_lines_can_be_added_or_removed_while_draft()
    {
        var x = await SetupAsync();
        var api = x.Admin;
        var inv = await api.OkAsync(api.PostAsync<ApInvoiceDetail>("/api/ap-invoices", Invoice(x, 2_700_000m, 270_000m, null)));
        Assert.Empty(inv.Lines);
        var noLines = await api.PutAsync<ApInvoiceDetail>($"/api/ap-invoices/{inv.Id}/matches", new
        {
            rowVersion = inv.RowVersion, lines = new[] { new { lineId = 1L, matches = Array.Empty<object>() } },
        });
        Assert.Equal("NO_INVOICE_LINES", noLines.Error!.Code);

        // lines entered on edit, VAT given per line (rounded on the invoice)
        var body = Invoice(x, 2_700_000m, 270_000m, [
            new { description = "XM PCB40", uomText = "bao", quantity = 30m, unitPrice = 90_000m, amount = 2_700_000m, vatAmount = 270_000m,
                matches = new[] { new { poLineId = x.Cement.Id, quantity = 30m, amount = 2_700_000m } } },
        ], rowVersion: inv.RowVersion);
        inv = await api.OkAsync(api.PutAsync<ApInvoiceDetail>($"/api/ap-invoices/{inv.Id}", body));
        Assert.Equal(30m, Assert.Single(Assert.Single(inv.Lines).Matches).Quantity);

        // removing the lines on edit goes back to totals only
        inv = await api.OkAsync(api.PutAsync<ApInvoiceDetail>($"/api/ap-invoices/{inv.Id}", Invoice(x, 2_700_000m, 270_000m, null, rowVersion: inv.RowVersion)));
        Assert.Empty(inv.Lines);
        inv = await api.OkAsync(api.PostAsync<ApInvoiceDetail>($"/api/ap-invoices/{inv.Id}/post", null));
        var di = Assert.Single((await api.OkAsync(api.GetAsync<PoMatchDetail>($"/api/po-matching/{x.Po.Id}"))).Invoices);
        Assert.Equal((0, 0m, 2_700_000m), (di.LineCount, di.MatchedAmount, di.UnmatchedAmount));

        // an invoice without an order may have lines but no matches
        var direct = await api.OkAsync(api.PostAsync<ApInvoiceDetail>("/api/ap-invoices", Invoice(x, 500_000m, 0m,
            [new { description = "Thuê máy cắt 1 ngày", uomText = "ca", quantity = 1m, unitPrice = 500_000m, vatRate = 0m, amount = 500_000m }], poId: null)));
        Assert.Single(direct.Lines);
        var directMatch = await api.PostAsync<ApInvoiceDetail>("/api/ap-invoices", Invoice(x, 500_000m, 0m,
            [new { description = "Thuê máy", amount = 500_000m, matches = new[] { new { poLineId = x.Cement.Id, quantity = 1m, amount = 1m } } }], poId: null));
        Assert.Equal(HttpStatusCode.BadRequest, directMatch.Status);

        // order lines for matching need payable view and project access
        var engineerUser = await TestData.CreateUserAsync(f, api, "kysu_hd", [("SITE_ENGINEER", "TENANT", null)]);
        var engineer = await f.LoginAsync(engineerUser.UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await engineer.GetAsync<List<PoLineForInvoice>>($"/api/ap-invoices/po-lines/{x.Po.Id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await api.GetAsync<List<PoLineForInvoice>>("/api/ap-invoices/po-lines/987654321")).Status);
    }
}

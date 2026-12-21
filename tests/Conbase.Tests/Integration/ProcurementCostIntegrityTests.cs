using System.Net;
using Conbase.Application.Finance;
using Conbase.Application.Inventory;
using Conbase.Application.Purchasing;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Đợt 1 – D1-05: toàn vẹn chi phí mua hàng.
/// H-06: hóa đơn không theo đơn hàng + phiếu nhập thủ công không được tính chi phí vật tư hai lần.
/// M-02 / M-06: quyết toán đơn hàng giải tỏa cam kết về giá trị hóa đơn và đưa chênh lệch giá (giảm giá) vào chi phí thực hiện.
/// M-03: tiền chi cho hóa đơn của đơn hàng không vượt giá trị hàng đã nhận (gồm VAT).
/// </summary>
[Collection("api")]
public class ProcurementCostIntegrityTests(ConbaseFactory f)
{
    private async Task<decimal> LedgerAsync(long projectId, string stage, string? sourceType = null, long? sourceId = null)
    {
        await using var cn = new SqlConnection(f.ConnectionString);
        return await cn.ExecuteScalarAsync<decimal>("""
            SELECT ISNULL(SUM(Amount), 0) FROM fin.ProjectLedger
            WHERE ProjectId = @projectId AND Category = N'COST' AND Stage = @stage AND (@sourceType IS NULL OR SourceType = @sourceType)
              AND (@sourceId IS NULL OR SourceId = @sourceId)
            """, new { projectId, stage, sourceType, sourceId });
    }

    private static object Invoice(long partnerId, long projectId, decimal subtotal, long? poId = null, long? stockDocumentId = null, bool directCost = false,
        string description = "Vật tư") => new
    {
        partnerId, projectId, poId, invoiceNo = TestData.Unique("HD"), invoiceDate = "2026-12-01", subtotalAmount = subtotal, vatAmount = subtotal / 10,
        description, stockDocumentId, directCost,
    };

    [Fact]
    public async Task H06_non_po_invoice_of_goods_received_by_manual_receipt_is_not_costed_twice()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var cement = await Commercial.ActiveMaterialAsync(admin, "Xi măng mua lẻ", "BAO");
        var (s, _) = await Commercial.SupplierAsync(f, admin, "NCC mua lẻ không đơn");
        var site = await Ops.WarehouseAsync(admin, "SITE", project.Id, "Kho mua lẻ");

        // 100 bags bought without an order and received with a manual receipt at 90,000 → stock 9,000,000 (cost reaches the project when issued)
        var receipt = await Ops.DocAsync(admin, new
        {
            docType = "RECEIPT", warehouseId = site.Id, lines = new[] { new { materialId = cement.Id, quantity = 100m, unitCost = 90_000m } },
        });
        Assert.Equal(("POSTED", 9_000_000m), (receipt.Status, receipt.TotalAmount));

        // the supplier's invoice for the same goods may not silently post a second cost: link the receipt or confirm a direct cost
        var plain = await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>("/api/ap-invoices", Invoice(s.PartnerId, project.Id, 9_200_000m)));
        var refused = await admin.PostAsync<ApInvoiceDetail>($"/api/ap-invoices/{plain.Id}/post", null);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.Status);
        Assert.Equal("INVOICE_STOCK_LINK_REQUIRED", refused.Error!.Code);
        Assert.Contains(receipt.DocNo, refused.Error.Message);
        Assert.Equal(0m, await LedgerAsync(project.Id, "INCURRED"));
        await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>($"/api/ap-invoices/{plain.Id}/cancel", new { reason = "Lập lại có phiếu nhập" }));

        // linked to the receipt: payable for the whole invoice, cost only for the price difference (9.2M invoiced − 9.0M in stock)
        var linked = await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>("/api/ap-invoices",
            Invoice(s.PartnerId, project.Id, 9_200_000m, stockDocumentId: receipt.Id)));
        Assert.Equal((receipt.Id, receipt.DocNo), (linked.StockDocumentId, linked.StockDocNo));
        linked = await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>($"/api/ap-invoices/{linked.Id}/post", null));
        Assert.Equal("POSTED", linked.Status);
        Assert.NotNull(linked.PayableId);
        Assert.Equal(10_120_000m, (await admin.OkAsync(admin.GetAsync<PayableDetail>($"/api/payables/{linked.PayableId}"))).Amount);
        Assert.Equal(200_000m, await LedgerAsync(project.Id, "INCURRED", "AP_INVOICE", linked.Id));
        Assert.Equal(200_000m, await LedgerAsync(project.Id, "INCURRED"));

        // one receipt is billed by one live invoice
        var twice = await admin.PostAsync<ApInvoiceDetail>("/api/ap-invoices", Invoice(s.PartnerId, project.Id, 1_000_000m, stockDocumentId: receipt.Id));
        Assert.Equal("STOCK_RECEIPT_INVOICED", twice.Error!.Code);
        // only a posted manual receipt (not a draft, not an order receipt) can be linked, and never together with a direct-cost confirmation
        var draft = await admin.OkAsync(admin.PostAsync<StockDocDetail>("/api/stock-documents", new
        {
            docType = "RECEIPT", warehouseId = site.Id, lines = new[] { new { materialId = cement.Id, quantity = 1m, unitCost = 90_000m } },
        }));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<ApInvoiceDetail>("/api/ap-invoices",
            Invoice(s.PartnerId, project.Id, 1_000_000m, stockDocumentId: draft.Id))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<ApInvoiceDetail>("/api/ap-invoices",
            Invoice(s.PartnerId, project.Id, 1_000_000m, stockDocumentId: receipt.Id, directCost: true))).Status);

        // a later manual receipt (unlinked) again requires the choice; a service invoice confirmed as direct cost is costed in full
        var second = await Ops.DocAsync(admin, new
        {
            docType = "RECEIPT", warehouseId = site.Id, lines = new[] { new { materialId = cement.Id, quantity = 10m, unitCost = 90_000m } },
        });
        var crane = await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>("/api/ap-invoices", Invoice(s.PartnerId, project.Id, 2_000_000m, description: "Thuê cẩu")));
        Assert.Equal("INVOICE_STOCK_LINK_REQUIRED", (await admin.PostAsync<ApInvoiceDetail>($"/api/ap-invoices/{crane.Id}/post", null)).Error!.Code);
        var direct = await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>("/api/ap-invoices",
            Invoice(s.PartnerId, project.Id, 2_000_000m, directCost: true, description: "Thuê cẩu")));
        Assert.True(direct.DirectCost);
        await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>($"/api/ap-invoices/{direct.Id}/post", null));
        Assert.Equal(2_000_000m, await LedgerAsync(project.Id, "INCURRED", "AP_INVOICE", direct.Id));

        // cancelling the linked invoice reverses its variance and frees the receipt for a corrected invoice
        await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>($"/api/ap-invoices/{linked.Id}/cancel", new { reason = "Sai đơn giá" }));
        Assert.Equal(0m, await LedgerAsync(project.Id, "INCURRED", "AP_INVOICE", linked.Id));
        var again = await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>("/api/ap-invoices",
            Invoice(s.PartnerId, project.Id, 9_000_000m, stockDocumentId: receipt.Id)));
        await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>($"/api/ap-invoices/{again.Id}/post", null));
        Assert.Equal(0m, await LedgerAsync(project.Id, "INCURRED", "AP_INVOICE", again.Id)); // same price as the receipt: no cost at all
        Assert.NotEqual(second.Id, receipt.Id);
    }

    [Fact]
    public async Task M02_M06_settlement_relieves_the_unreceived_commitment_and_brings_the_discount_into_incurred_cost()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var brick = await Commercial.ActiveMaterialAsync(admin, "Gạch quyết toán", "VIEN");
        var (s, _) = await Commercial.SupplierAsync(f, admin, "NCC gạch quyết toán");
        var site = await Ops.WarehouseAsync(admin, "SITE", project.Id, "Kho gạch QT");
        // order 10,000 × 1,000 = 10,000,000 committed
        var po = await Ops.ApprovedPoAsync(admin, director, project.Id, s.PartnerId, brick.Id, 10_000m, 1_000m);
        var line = po.Lines.Single();
        Assert.Equal(10_000_000m, await LedgerAsync(project.Id, "COMMITTED"));

        // 9,500 received (stock valued at the order price, 9,500,000)
        await Ops.DocAsync(admin, new
        {
            docType = "RECEIPT", warehouseId = site.Id, poId = po.Id, lines = new[] { new { materialId = brick.Id, quantity = 9_500m, poLineId = line.Id } },
        });
        // 500 never delivered (written off), 500 chipped bricks kept at a 300,000 discount
        var shortD = await admin.OkAsync(admin.PostAsync<DiscrepancyDetail>("/api/receipt-discrepancies", new
        {
            poId = po.Id, lines = new[] { new { poLineId = line.Id, issueType = "SHORT", deliveredQuantity = 10_000m, actualQuantity = 9_500m, acceptedQuantity = 9_500m } },
        }));
        shortD = await admin.OkAsync(admin.PostAsync<DiscrepancyDetail>($"/api/receipt-discrepancies/{shortD.Id}/confirm", null));
        await admin.OkAsync(admin.PostAsync<DiscrepancyDetail>($"/api/receipt-discrepancies/{shortD.Id}/resolve", new
        {
            lines = new[] { new { lineId = shortD.Lines.Single().Id, resolution = "RETURN", discountAmount = (decimal?)null } },
        }));
        var defect = await admin.OkAsync(admin.PostAsync<DiscrepancyDetail>("/api/receipt-discrepancies", new
        {
            poId = po.Id, lines = new[] { new { poLineId = line.Id, issueType = "DEFECT", deliveredQuantity = 9_500m, actualQuantity = 9_500m, acceptedQuantity = 9_000m } },
        }));
        defect = await admin.OkAsync(admin.PostAsync<DiscrepancyDetail>($"/api/receipt-discrepancies/{defect.Id}/confirm", null));
        await admin.OkAsync(admin.PostAsync<DiscrepancyDetail>($"/api/receipt-discrepancies/{defect.Id}/resolve", new
        {
            lines = new[] { new { lineId = defect.Lines.Single().Id, resolution = "DISCOUNT", discountAmount = (decimal?)300_000m } },
        }));
        // the supplier bills 9,500,000 − 300,000 = 9,200,000
        var inv = await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>("/api/ap-invoices", Invoice(s.PartnerId, project.Id, 9_200_000m, poId: po.Id)));
        await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>($"/api/ap-invoices/{inv.Id}/post", null));
        Assert.Equal(10_000_000m, await LedgerAsync(project.Id, "COMMITTED")); // nothing changes before the order is settled

        var st = await admin.OkAsync(admin.PostAsync<SupplierRequestDetail>("/api/supplier-payment-requests", new { requestType = "SETTLEMENT", poId = po.Id }));
        st = await admin.OkAsync(admin.PostAsync<SupplierRequestDetail>($"/api/supplier-payment-requests/{st.Id}/submit", null));
        await Commercial.ApproveAsync(director, st.WorkflowInstanceId!.Value);
        Assert.Equal("CLOSED", (await admin.OkAsync(admin.GetAsync<PoDetail>($"/api/purchase-orders/{po.Id}"))).Status);

        // M-02: the commitment is brought down to what is finally owed (9,200,000); the order still reconciles with its documents
        Assert.Equal(9_200_000m, await LedgerAsync(project.Id, "COMMITTED"));
        Assert.Equal(-800_000m, await LedgerAsync(project.Id, "COMMITTED", "PO_SETTLEMENT", po.Id));
        var summary = await Procurement.SummaryAsync(admin, project.Id);
        Assert.Equal((9_200_000m, 9_200_000m, true), (summary.PoCommittedLedger, summary.PoCommittedDocuments, summary.PoReconciled));
        // M-06 + BAD-022 (W2b-B): the 9,500 bricks are all still in stock, so the 300,000 discount lowers their stock value (9,200,000) instead of the
        // project cost; it reaches the project when they are issued
        Assert.Equal(0m, await LedgerAsync(project.Id, "INCURRED", "PO_SETTLEMENT", po.Id));
        Assert.Equal(9_200_000m, (await Ops.BalanceAsync(admin, site.Id, brick.Id))!.TotalValue);
        await using (var cn = new SqlConnection(f.ConnectionString))
        {
            var rows = (await cn.QueryAsync<(string Stage, long SourceLineId, decimal Amount)>(
                "SELECT Stage, SourceLineId, Amount FROM fin.ProjectLedger WHERE SourceType = N'PO_SETTLEMENT' AND SourceId = @id ORDER BY Stage", new { id = po.Id })).ToList();
            Assert.Equal(new[] { ("COMMITTED", line.Id, -800_000m) }, rows.ToArray()); // one row per stage and line
        }
        // D1-04 × D1-05: the settlement rows join the order line's material pool, so the cost forecast is exactly what is finally owed (9,200,000),
        // not lowered a second time by the settlement's commitment relief nor left with the written-off 500 bricks still open
        var control = await admin.OkAsync(admin.GetAsync<CostControl>($"/api/projects/{project.Id}/cost-control"));
        Assert.Equal(9_200_000m, control.EstimateAtCompletion);
        // once the bricks are issued to the works the forecast does not move (the incurred cost takes the place of the open commitment)
        await Ops.DocAsync(admin, new
        {
            docType = "ISSUE", warehouseId = site.Id, projectId = project.Id, lines = new[] { new { materialId = brick.Id, quantity = 9_500m } },
        });
        control = await admin.OkAsync(admin.GetAsync<CostControl>($"/api/projects/{project.Id}/cost-control"));
        Assert.Equal(9_200_000m, control.EstimateAtCompletion);
        Assert.Equal(9_200_000m, await LedgerAsync(project.Id, "INCURRED")); // the issue carries the discounted stock value
        // a settled order cannot be settled again (the adjustment is posted once)
        Assert.Equal("PO_SETTLED", (await admin.PostAsync<SupplierRequestDetail>("/api/supplier-payment-requests", new { requestType = "SETTLEMENT", poId = po.Id })).Error!.Code);
    }

    [Fact]
    public async Task M03_cash_for_order_invoices_never_exceeds_the_goods_received()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var pipe = await Commercial.ActiveMaterialAsync(admin, "Ống thép trả trước", "CAY");
        var (s, _) = await Commercial.SupplierAsync(f, admin, "NCC ống thép hóa đơn trước");
        var site = await Ops.WarehouseAsync(admin, "SITE", project.Id, "Kho ống");
        var bank = await Fin.BankAsync(admin, 500_000_000m);
        var po = await Ops.ApprovedPoAsync(admin, director, project.Id, s.PartnerId, pipe.Id, 10m, 1_000_000m);
        var line = po.Lines.Single();

        // the supplier invoices 6 pipes before delivering anything: the invoice is recorded (flagged by the three-way match) …
        var inv = await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>("/api/ap-invoices", Invoice(s.PartnerId, project.Id, 6_000_000m, poId: po.Id)));
        inv = await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>($"/api/ap-invoices/{inv.Id}/post", null));
        var payable = inv.PayableId!.Value;
        // … but no money is planned for goods not received
        var plan = await admin.OkAsync(admin.PostAsync<PlanDetail>("/api/payment-plans", new { weekDate = Fin.NextWeek() }));
        var none = await admin.PostAsync<PlanDetail>($"/api/payment-plans/{plan.Id}/lines", new { payableId = payable, amount = 1_000_000m, sourceBankAccountId = bank.Id });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, none.Status);
        Assert.Equal("PAYMENT_EXCEEDS_RECEIVED", none.Error!.Code);

        // 5 received: up to 5 × 1,000,000 + VAT = 5,500,000
        await Ops.DocAsync(admin, new
        {
            docType = "RECEIPT", warehouseId = site.Id, poId = po.Id, lines = new[] { new { materialId = pipe.Id, quantity = 5m, poLineId = line.Id } },
        });
        Assert.Equal("PAYMENT_EXCEEDS_RECEIVED", (await admin.PostAsync<PlanDetail>($"/api/payment-plans/{plan.Id}/lines",
            new { payableId = payable, amount = 5_500_001m, sourceBankAccountId = bank.Id })).Error!.Code);
        plan = await admin.OkAsync(admin.PostAsync<PlanDetail>($"/api/payment-plans/{plan.Id}/lines", new { payableId = payable, amount = 5_500_000m, sourceBankAccountId = bank.Id }));
        var planLine = plan.Lines.Single();
        Assert.Equal("PAYMENT_EXCEEDS_RECEIVED", (await admin.PutAsync<PlanDetail>($"/api/payment-plans/{plan.Id}/lines/{planLine.Id}", new { amount = 6_600_000m })).Error!.Code);
        // the 6th pipe arrives: the whole invoice can be planned
        await Ops.DocAsync(admin, new
        {
            docType = "RECEIPT", warehouseId = site.Id, poId = po.Id, lines = new[] { new { materialId = pipe.Id, quantity = 1m, poLineId = line.Id } },
        });
        plan = await admin.OkAsync(admin.PutAsync<PlanDetail>($"/api/payment-plans/{plan.Id}/lines/{planLine.Id}", new { amount = 6_600_000m, sourceBankAccountId = bank.Id }));
        plan = await admin.OkAsync(admin.PostAsync<PlanDetail>($"/api/payment-plans/{plan.Id}/submit", null));
        await Commercial.ApproveAsync(director, plan.WorkflowInstanceId!.Value);

        // 2 pipes are returned before the money leaves: the payment order is refused (4 × 1,100,000 = 4,400,000 < 6,600,000)
        await Ops.DocAsync(admin, new
        {
            docType = "RETURN_TO_SUPPLIER", warehouseId = site.Id, poId = po.Id, lines = new[] { new { materialId = pipe.Id, quantity = 2m, poLineId = line.Id } },
        });
        var order = await admin.PostAsync<PaymentOrderDto>($"/api/payment-plans/{plan.Id}/lines/{planLine.Id}/order", new { });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, order.Status);
        Assert.Equal("PAYMENT_EXCEEDS_RECEIVED", order.Error!.Code);

        // the PAYMENT request cannot offset more advance than the goods received either (no advance here: the cap applies to its recovery only)
        var pos = await admin.OkAsync(admin.GetAsync<PoPaymentPosition>($"/api/supplier-payment-requests/po/{po.Id}/position"));
        Assert.Equal((4_000_000m, 6_000_000m), (pos.ReceivedSubtotal, pos.InvoicedSubtotal));
    }
}

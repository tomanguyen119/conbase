using System.Net;
using Conbase.Application.Finance;
using Conbase.Application.Inventory;
using Conbase.Application.Purchasing;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>Procurement part 2: receipt discrepancy record, supplier advance / payment / settlement requests per purchase order.</summary>
[Collection("api")]
public class SupplierSettlementTests(ConbaseFactory f)
{
    private async Task<int> NotificationsAsync(string entity, long entityId)
    {
        await using var db = f.OpenDb();
        return await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.Notification WHERE EntityName = @entity AND EntityId = @entityId", new { entity, entityId });
    }

    private static async Task<SupplierRequestDetail> ApprovedRequestAsync(ApiClient api, ApiClient director, object body)
    {
        var r = await api.OkAsync(api.PostAsync<SupplierRequestDetail>("/api/supplier-payment-requests", body));
        r = await api.OkAsync(api.PostAsync<SupplierRequestDetail>($"/api/supplier-payment-requests/{r.Id}/submit", null));
        Assert.Equal("PENDING_APPROVAL", r.Status);
        await Commercial.ApproveAsync(director, r.WorkflowInstanceId!.Value);
        r = await api.OkAsync(api.GetAsync<SupplierRequestDetail>($"/api/supplier-payment-requests/{r.Id}"));
        Assert.Equal("APPROVED", r.Status);
        return r;
    }

    private static Task<PoPaymentPosition> PositionAsync(ApiClient api, long poId) =>
        api.OkAsync(api.GetAsync<PoPaymentPosition>($"/api/supplier-payment-requests/po/{poId}/position"));

    [Fact]
    public async Task Discrepancy_discount_lowers_the_invoice_cap_advance_is_recovered_and_settlement_closes_the_order()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var accountant = await Fin.AccountantAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var steel = await Commercial.ActiveMaterialAsync(admin, "Thép D20");
        var cement = await Commercial.ActiveMaterialAsync(admin, "Xi măng PC40", "BAO");
        var (s, _) = await Commercial.SupplierAsync(f, admin, "NCC vật tư quyết toán");
        var keeperUser = await TestData.CreateUserAsync(f, admin, "thukho2", [("WAREHOUSE", "TENANT", null)]);
        var keeper = await f.LoginAsync(keeperUser.UserName, TestData.Password);
        var viewerUser = await TestData.CreateUserAsync(f, admin, "xem", [("VIEWER", "TENANT", null)]);
        var viewer = await f.LoginAsync(viewerUser.UserName, TestData.Password);
        var site = await Ops.WarehouseAsync(admin, "SITE", project.Id, "Kho công trình");

        // order: steel 1000 × 15,000 + cement 200 × 90,000 = 33,000,000 + VAT 10 % = 36,300,000
        var po = await admin.OkAsync(admin.PostAsync<PoDetail>("/api/purchase-orders", new
        {
            projectId = project.Id, supplierPartnerId = s.PartnerId, currencyCode = "VND", deliveryWarehouseId = site.Id,
            lines = new[] { new { materialId = steel.Id, quantity = 1000m, unitPrice = 15_000m, vatRate = 10m }, new { materialId = cement.Id, quantity = 200m, unitPrice = 90_000m, vatRate = 10m } },
        }));
        po = await admin.OkAsync(admin.PostAsync<PoDetail>($"/api/purchase-orders/{po.Id}/submit", null));
        await Commercial.ApproveAsync(director, po.WorkflowInstanceId!.Value);
        po = await admin.OkAsync(admin.GetAsync<PoDetail>($"/api/purchase-orders/{po.Id}"));
        Assert.Equal(36_300_000m, po.TotalAmount);
        var steelLine = po.Lines.Single(l => l.MaterialId == steel.Id);
        var cementLine = po.Lines.Single(l => l.MaterialId == cement.Id);

        // ---- advance: capped by the order total, approved by the director, creates one ADVANCE payable
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<SupplierRequestDetail>("/api/supplier-payment-requests", new
        {
            requestType = "ADVANCE", poId = po.Id, amount = 36_300_001m,
        })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync<SupplierRequestDetail>("/api/supplier-payment-requests", new
        {
            requestType = "ADVANCE", poId = po.Id, amount = 1m,
        })).Status);
        var adv = await ApprovedRequestAsync(admin, director, new { requestType = "ADVANCE", poId = po.Id, amount = 10_000_000m, description = "Tạm ứng 30 %" });
        Assert.NotNull(adv.PayableId);
        var advPayable = await admin.OkAsync(admin.GetAsync<PayableDetail>($"/api/payables/{adv.PayableId}"));
        Assert.Equal(("ADVANCE", 10_000_000m, (long?)null), (advPayable.SourceType, advPayable.Amount, advPayable.ContractId));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<SupplierRequestDetail>("/api/supplier-payment-requests", new
        {
            requestType = "ADVANCE", poId = po.Id, amount = 26_300_001m, // 36.3M − 10M already advanced
        })).Status);
        var pos = await PositionAsync(viewer, po.Id);
        Assert.Equal((10_000_000m, 0m, 10_000_000m), (pos.AdvanceRequested, pos.AdvancePaid, pos.AdvanceUnpaid));
        Assert.Contains(pos.SettlementBlockers, b => b.Contains("chưa nhận hàng"));

        // the advance is paid through the payment plan (cash out confirmed by a second user)
        var bank = await Fin.BankAsync(admin, 500_000_000m);
        var plan = await Fin.ApprovedPlanAsync(admin, director, advPayable.Id, 10_000_000m, bank.Id);
        var order = await admin.OkAsync(admin.PostAsync<PaymentOrderDto>($"/api/payment-plans/{plan.Id}/lines/{plan.Lines.Single().Id}/order", new { }));
        await admin.OkAsync(admin.PostAsync<PaymentOrderDto>($"/api/payment-orders/{order.Id}/sent", null));
        await accountant.OkAsync(accountant.PostAsync<PaymentOrderDto>($"/api/payment-orders/{order.Id}/confirm", new { bankReference = TestData.Unique("FT") }));
        pos = await PositionAsync(admin, po.Id);
        Assert.Equal((10_000_000m, 0m, 10_000_000m), (pos.AdvancePaid, pos.AdvanceUnpaid, pos.AdvanceOutstanding));

        // ---- receipt: steel 900 accepted (100 rejected as defective), cement 200 received (20 bags damaged, kept at a discount)
        var receipt = await keeper.OkAsync(keeper.PostAsync<StockDocDetail>($"/api/stock-documents/from-po/{po.Id}", new { warehouseId = site.Id }));
        receipt = await keeper.OkAsync(keeper.PutAsync<StockDocDetail>($"/api/stock-documents/{receipt.Id}", new
        {
            docType = "RECEIPT", warehouseId = site.Id, poId = po.Id, rowVersion = receipt.RowVersion,
            lines = new[] { new { materialId = steel.Id, quantity = 900m, poLineId = steelLine.Id }, new { materialId = cement.Id, quantity = 200m, poLineId = cementLine.Id } },
        }));
        await Ops.PostAsync(keeper, receipt);
        Assert.Equal("PARTIALLY_RECEIVED", (await admin.OkAsync(admin.GetAsync<PoDetail>($"/api/purchase-orders/{po.Id}"))).Status);

        // ---- discrepancy record: the issue quantity follows from the counted quantities
        var info = await keeper.OkAsync(keeper.GetAsync<DiscrepancyPoInfo>($"/api/receipt-discrepancies/po/{po.Id}"));
        Assert.Equal((2, site.Id), (info.Lines.Count, info.DeliveryWarehouseId));
        Assert.Equal(HttpStatusCode.BadRequest, (await keeper.PostAsync<DiscrepancyDetail>("/api/receipt-discrepancies", new
        {
            poId = po.Id, lines = new[] { new { poLineId = steelLine.Id, issueType = "SHORT", deliveredQuantity = 900m, actualQuantity = 900m, acceptedQuantity = 900m } },
        })).Status); // nothing missing
        Assert.Equal(HttpStatusCode.BadRequest, (await keeper.PostAsync<DiscrepancyDetail>("/api/receipt-discrepancies", new
        {
            poId = po.Id, lines = new[] { new { poLineId = steelLine.Id, issueType = "DEFECT", deliveredQuantity = 1000m, actualQuantity = 1000m, acceptedQuantity = 1001m } },
        })).Status);
        var d = await keeper.OkAsync(keeper.PostAsync<DiscrepancyDetail>("/api/receipt-discrepancies", new
        {
            poId = po.Id, stockDocumentId = receipt.Id, deliveryNoteNo = "PGH-0912", supplierRepName = "Nguyễn Văn Giao",
            lines = new[]
            {
                new { poLineId = steelLine.Id, issueType = "DEFECT", deliveredQuantity = 1000m, actualQuantity = 1000m, acceptedQuantity = 900m, note = "Thép gỉ sét" },
                new { poLineId = cementLine.Id, issueType = "DEFECT", deliveredQuantity = 200m, actualQuantity = 200m, acceptedQuantity = 180m, note = "Bao rách" },
            },
        }));
        Assert.Equal(("DRAFT", site.Id), (d.Status, d.WarehouseId)); // warehouse taken from the receipt
        Assert.Equal([100m, 20m], d.Lines.Select(l => l.IssueQuantity));
        pos = await PositionAsync(admin, po.Id);
        Assert.Equal(1, pos.OpenDiscrepancies);
        d = await keeper.OkAsync(keeper.PostAsync<DiscrepancyDetail>($"/api/receipt-discrepancies/{d.Id}/confirm", null));
        Assert.Equal("CONFIRMED", d.Status);
        Assert.True(await NotificationsAsync("inv.ReceiptDiscrepancy", d.Id) >= 1); // the order's creator (purchasing) is told

        // resolution belongs to purchasing; DISCOUNT ≤ issue qty × price; SHORT-only resolutions are enforced per type
        var steelD = d.Lines.Single(l => l.PoLineId == steelLine.Id);
        var cementD = d.Lines.Single(l => l.PoLineId == cementLine.Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await keeper.PostAsync<DiscrepancyDetail>($"/api/receipt-discrepancies/{d.Id}/resolve", new
        {
            lines = new[] { new { lineId = steelD.Id, resolution = "RETURN", discountAmount = (decimal?)null } },
        })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<DiscrepancyDetail>($"/api/receipt-discrepancies/{d.Id}/resolve", new
        {
            lines = new[] { new { lineId = steelD.Id, resolution = "RETURN", discountAmount = (decimal?)null }, new { lineId = cementD.Id, resolution = "DISCOUNT", discountAmount = (decimal?)1_800_001m } },
        })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<DiscrepancyDetail>($"/api/receipt-discrepancies/{d.Id}/resolve", new
        {
            lines = new[] { new { lineId = steelD.Id, resolution = "RETURN", discountAmount = (decimal?)null } }, // a line left without resolution
        })).Status);
        d = await admin.OkAsync(admin.PostAsync<DiscrepancyDetail>($"/api/receipt-discrepancies/{d.Id}/resolve", new
        {
            note = "Thép trả lại không giao bù; xi măng giảm giá",
            lines = new[] { new { lineId = steelD.Id, resolution = "RETURN", discountAmount = (decimal?)null }, new { lineId = cementD.Id, resolution = "DISCOUNT", discountAmount = (decimal?)1_000_000m } },
        }));
        Assert.Equal("RESOLVED", d.Status);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await keeper.PostAsync<DiscrepancyDetail>($"/api/receipt-discrepancies/{d.Id}/cancel", new { reason = "x" })).Status);
        var list = await viewer.OkAsync(viewer.GetAsync<PagedResult<DiscrepancyListItem>>($"/api/receipt-discrepancies?poId={po.Id}"));
        Assert.Equal(1_000_000m, Assert.Single(list.Items).DiscountAmount);

        // ---- invoices: the discount lowers the cap (33M − 1M = 32M before VAT)
        var inv1 = await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>("/api/ap-invoices", new
        {
            partnerId = s.PartnerId, projectId = project.Id, poId = po.Id, invoiceSeries = "1C26TSS", invoiceNo = TestData.Unique("HD"), invoiceDate = "2026-12-01",
            subtotalAmount = 20_000_000m, vatAmount = 2_000_000m,
        }));
        inv1 = await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>($"/api/ap-invoices/{inv1.Id}/post", null));
        var over = await admin.PostAsync<ApInvoiceDetail>("/api/ap-invoices", new
        {
            partnerId = s.PartnerId, projectId = project.Id, poId = po.Id, invoiceNo = TestData.Unique("HD"), invoiceDate = "2026-12-02",
            subtotalAmount = 12_000_001m, vatAmount = 0m,
        });
        Assert.Equal("INVOICE_EXCEEDS_PO", over.Error!.Code);
        // the second invoice brings the total to what was actually received less the discount: 31.5M − 1M = 30.5M
        var inv2 = await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>("/api/ap-invoices", new
        {
            partnerId = s.PartnerId, projectId = project.Id, poId = po.Id, invoiceSeries = "1C26TSS", invoiceNo = TestData.Unique("HD"), invoiceDate = "2026-12-03",
            subtotalAmount = 10_500_000m, vatAmount = 1_050_000m,
        }));
        inv2 = await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>($"/api/ap-invoices/{inv2.Id}/post", null));

        // ---- payment request: recovery ≤ advance paid and not recovered; an invoice can be in one live request only
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<SupplierRequestDetail>("/api/supplier-payment-requests", new
        {
            requestType = "PAYMENT", poId = po.Id, payableIds = new[] { inv1.PayableId!.Value }, advanceRecovery = 10_000_001m,
        })).Status);
        var pay = await admin.OkAsync(admin.PostAsync<SupplierRequestDetail>("/api/supplier-payment-requests", new
        {
            requestType = "PAYMENT", poId = po.Id, payableIds = new[] { inv1.PayableId!.Value }, advanceRecovery = 6_000_000m,
        }));
        Assert.Equal((22_000_000m, 6_000_000m, 16_000_000m), (pay.GrossAmount, pay.AdvanceRecovery, pay.NetAmount));
        Assert.Equal(6_000_000m, Assert.Single(pay.Items).Recovery);
        Assert.Equal("PAYABLE_IN_REQUEST", (await admin.PostAsync<SupplierRequestDetail>("/api/supplier-payment-requests", new
        {
            requestType = "PAYMENT", poId = po.Id, payableIds = new[] { inv1.PayableId!.Value },
        })).Error!.Code);
        pos = await PositionAsync(admin, po.Id);
        Assert.Equal((6_000_000m, 4_000_000m), (pos.AdvanceRecoveryPending, pos.AdvanceOutstanding));
        Assert.Contains(pos.SettlementBlockers, b => b.Contains("đang nháp hoặc chờ duyệt"));
        pay = await admin.OkAsync(admin.PostAsync<SupplierRequestDetail>($"/api/supplier-payment-requests/{pay.Id}/submit", null));
        await Commercial.ApproveAsync(director, pay.WorkflowInstanceId!.Value);
        Assert.Equal(6_000_000m, (await admin.OkAsync(admin.GetAsync<PayableDetail>($"/api/payables/{inv1.PayableId}"))).PaidAmount); // non-cash offset
        Assert.Equal(500_000_000m - 10_000_000m, (await admin.OkAsync(admin.GetAsync<BankAccountDto>($"/api/bank-accounts/{bank.Id}"))).Balance); // no cash moved

        // ---- settlement: recovers the remaining 4M advance and closes the order
        pos = await PositionAsync(admin, po.Id);
        Assert.Empty(pos.SettlementBlockers);
        Assert.Equal((31_500_000m, 1_000_000m, 30_500_000m, 4_000_000m), (pos.ReceivedSubtotal, pos.DiscountValue, pos.InvoicedSubtotal, pos.AdvanceOutstanding));
        var st = await ApprovedRequestAsync(admin, director, new { requestType = "SETTLEMENT", poId = po.Id, description = "Quyết toán đơn hàng" });
        Assert.StartsWith("DNQT-", st.RequestNo);
        Assert.StartsWith("DNTU-", adv.RequestNo);
        Assert.StartsWith("DNTT-", pay.RequestNo);
        Assert.Equal((33_000_000m, 31_500_000m, 1_000_000m, 30_500_000m, 10_000_000m), (st.OrderedValue, st.ReceivedValue, st.DiscountValue, st.InvoicedValue, st.AdvancePaid));
        Assert.Equal((16_000_000m + 11_550_000m, 4_000_000m), (st.GrossAmount, st.AdvanceRecovery));
        Assert.Equal("CLOSED", (await admin.OkAsync(admin.GetAsync<PoDetail>($"/api/purchase-orders/{po.Id}"))).Status);
        Assert.Equal(10_000_000m, (await admin.OkAsync(admin.GetAsync<PayableDetail>($"/api/payables/{inv1.PayableId}"))).PaidAmount);
        pos = await PositionAsync(admin, po.Id);
        Assert.True(pos.Settled);
        Assert.Equal(0m, pos.AdvanceOutstanding);

        // a settled order takes no more invoices, advances, receipts or settlements
        Assert.Equal("PO_SETTLED", (await admin.PostAsync<ApInvoiceDetail>("/api/ap-invoices", new
        {
            partnerId = s.PartnerId, projectId = project.Id, poId = po.Id, invoiceNo = TestData.Unique("HD"), invoiceDate = "2026-12-04", subtotalAmount = 1m, vatAmount = 0m,
        })).Error!.Code);
        Assert.Equal("PO_SETTLED", (await admin.PostAsync<SupplierRequestDetail>("/api/supplier-payment-requests", new
        {
            requestType = "ADVANCE", poId = po.Id, amount = 1m,
        })).Error!.Code);
        Assert.Equal("PO_NOT_RECEIVABLE", (await keeper.PostAsync<StockDocDetail>($"/api/stock-documents/from-po/{po.Id}", new { warehouseId = site.Id })).Error!.Code);
    }

    [Fact]
    public async Task Settlement_is_blocked_by_open_discrepancies_and_unrecorded_shortfalls_and_drafts_can_be_cancelled()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var brick = await Commercial.ActiveMaterialAsync(admin, "Gạch đặc", "VIEN");
        var (s, _) = await Commercial.SupplierAsync(f, admin, "NCC gạch thiếu hàng");
        var site = await Ops.WarehouseAsync(admin, "SITE", project.Id, "Kho gạch");
        var po = await Ops.ApprovedPoAsync(admin, director, project.Id, s.PartnerId, brick.Id, 10_000m, 1_000m);
        var receipt = await admin.OkAsync(admin.PostAsync<StockDocDetail>($"/api/stock-documents/from-po/{po.Id}", new { warehouseId = site.Id }));
        receipt = await admin.OkAsync(admin.PutAsync<StockDocDetail>($"/api/stock-documents/{receipt.Id}", new
        {
            docType = "RECEIPT", warehouseId = site.Id, poId = po.Id, rowVersion = receipt.RowVersion,
            lines = new[] { new { materialId = brick.Id, quantity = 9_500m, poLineId = po.Lines.Single().Id } },
        }));
        await Ops.PostAsync(admin, receipt);
        var inv = await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>("/api/ap-invoices", new
        {
            partnerId = s.PartnerId, projectId = project.Id, poId = po.Id, invoiceNo = TestData.Unique("HD"), invoiceDate = "2026-12-01", subtotalAmount = 9_500_000m, vatAmount = 950_000m,
        }));
        await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>($"/api/ap-invoices/{inv.Id}/post", null));

        // 500 bricks never delivered: settlement needs that shortfall written off by a discrepancy record
        var pos = await PositionAsync(admin, po.Id);
        Assert.Contains(pos.SettlementBlockers, b => b.Contains("chưa nhận đủ"));
        Assert.Equal("SETTLEMENT_BLOCKED", (await admin.PostAsync<SupplierRequestDetail>("/api/supplier-payment-requests", new
        {
            requestType = "SETTLEMENT", poId = po.Id,
        })).Error!.Code);

        // a draft record blocks too, and a cancelled one no longer does
        var d = await admin.OkAsync(admin.PostAsync<DiscrepancyDetail>("/api/receipt-discrepancies", new
        {
            poId = po.Id, lines = new[] { new { poLineId = po.Lines.Single().Id, issueType = "SHORT", deliveredQuantity = 10_000m, actualQuantity = 9_500m, acceptedQuantity = 9_500m } },
        }));
        Assert.Equal(500m, d.Lines.Single().IssueQuantity);
        Assert.Contains((await PositionAsync(admin, po.Id)).SettlementBlockers, b => b.Contains("biên bản sai lệch"));
        // SHORT can only be returned (written off) or re-delivered
        d = await admin.OkAsync(admin.PostAsync<DiscrepancyDetail>($"/api/receipt-discrepancies/{d.Id}/confirm", null));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<DiscrepancyDetail>($"/api/receipt-discrepancies/{d.Id}/resolve", new
        {
            lines = new[] { new { lineId = d.Lines.Single().Id, resolution = "DISCOUNT", discountAmount = (decimal?)1m } },
        })).Status);
        d = await admin.OkAsync(admin.PostAsync<DiscrepancyDetail>($"/api/receipt-discrepancies/{d.Id}/resolve", new
        {
            lines = new[] { new { lineId = d.Lines.Single().Id, resolution = "RETURN", discountAmount = (decimal?)null } },
        }));
        pos = await PositionAsync(admin, po.Id);
        Assert.Empty(pos.SettlementBlockers);

        // a draft request can be cancelled with a reason; then the order settles with nothing to recover
        var draft = await admin.OkAsync(admin.PostAsync<SupplierRequestDetail>("/api/supplier-payment-requests", new { requestType = "ADVANCE", poId = po.Id, amount = 1_000m }));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<SupplierRequestDetail>($"/api/supplier-payment-requests/{draft.Id}/cancel", new { reason = "" })).Status);
        draft = await admin.OkAsync(admin.PostAsync<SupplierRequestDetail>($"/api/supplier-payment-requests/{draft.Id}/cancel", new { reason = "Lập nhầm" }));
        Assert.Equal("CANCELLED", draft.Status);
        var st = await ApprovedRequestAsync(admin, director, new { requestType = "SETTLEMENT", poId = po.Id });
        Assert.Equal((0m, 10_450_000m), (st.AdvanceRecovery, st.NetAmount));
        Assert.Equal("CLOSED", (await admin.OkAsync(admin.GetAsync<PoDetail>($"/api/purchase-orders/{po.Id}"))).Status);
        var reqs = await admin.OkAsync(admin.GetAsync<PagedResult<SupplierRequestListItem>>($"/api/supplier-payment-requests?poId={po.Id}&requestType=SETTLEMENT"));
        Assert.Equal("APPROVED", Assert.Single(reqs.Items).Status);
    }

    private static async Task PayAsync(ApiClient admin, ApiClient accountant, PlanDetail plan)
    {
        var order = await admin.OkAsync(admin.PostAsync<PaymentOrderDto>($"/api/payment-plans/{plan.Id}/lines/{plan.Lines.Single().Id}/order", new { }));
        await admin.OkAsync(admin.PostAsync<PaymentOrderDto>($"/api/payment-orders/{order.Id}/sent", null));
        await accountant.OkAsync(accountant.PostAsync<PaymentOrderDto>($"/api/payment-orders/{order.Id}/confirm", new { bankReference = TestData.Unique("FT") }));
    }

    /// <summary>BUG-KT-02: invoice payables of an order with a paid, unrecovered advance cannot be paid in full in cash (total cash ≤ goods received).</summary>
    [Fact]
    public async Task Payment_plan_and_order_leave_room_to_recover_the_paid_supplier_advance()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var accountant = await Fin.AccountantAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var sand = await Commercial.ActiveMaterialAsync(admin, "Cát vàng", "M3");
        var (s, _) = await Commercial.SupplierAsync(f, admin, "NCC cát tạm ứng");
        var site = await Ops.WarehouseAsync(admin, "SITE", project.Id, "Kho cát");
        var bank = await Fin.BankAsync(admin, 500_000_000m);
        // order 100 m3 × 200,000 = 20M + VAT 2M = 22M; advance 10M approved, not yet paid
        var po = await Ops.ApprovedPoAsync(admin, director, project.Id, s.PartnerId, sand.Id, 100m, 200_000m);
        var adv = await ApprovedRequestAsync(admin, director, new { requestType = "ADVANCE", poId = po.Id, amount = 10_000_000m });
        var receipt = await admin.OkAsync(admin.PostAsync<StockDocDetail>($"/api/stock-documents/from-po/{po.Id}", new { warehouseId = site.Id }));
        receipt = await admin.OkAsync(admin.PutAsync<StockDocDetail>($"/api/stock-documents/{receipt.Id}", new
        {
            docType = "RECEIPT", warehouseId = site.Id, poId = po.Id, rowVersion = receipt.RowVersion,
            lines = new[] { new { materialId = sand.Id, quantity = 60m, poLineId = po.Lines.Single().Id } },
        }));
        await Ops.PostAsync(admin, receipt);
        // invoice of what was received: 60 × 200,000 = 12M + VAT 1.2M = 13.2M
        var inv = await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>("/api/ap-invoices", new
        {
            partnerId = s.PartnerId, projectId = project.Id, poId = po.Id, invoiceNo = TestData.Unique("HD"), invoiceDate = "2026-12-01",
            subtotalAmount = 12_000_000m, vatAmount = 1_200_000m,
        }));
        inv = await admin.OkAsync(admin.PostAsync<ApInvoiceDetail>($"/api/ap-invoices/{inv.Id}/post", null));
        var invPayable = inv.PayableId!.Value;

        // the invoice is planned in full while the advance is still unpaid (nothing to recover yet) …
        var invoicePlan = await Fin.ApprovedPlanAsync(admin, director, invPayable, 13_200_000m, bank.Id);
        // … then the advance is paid: ordering the invoice line now would pay 10M + 13.2M for 13.2M of goods
        await PayAsync(admin, accountant, await Fin.ApprovedPlanAsync(admin, director, adv.PayableId!.Value, 10_000_000m, bank.Id));
        var blocked = await admin.PostAsync<PaymentOrderDto>($"/api/payment-plans/{invoicePlan.Id}/lines/{invoicePlan.Lines.Single().Id}/order", new { });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, blocked.Status);
        Assert.Equal("ADVANCE_NOT_RECOVERED", blocked.Error!.Code);
        await admin.OkAsync(admin.PostAsync<PlanDetail>($"/api/payment-plans/{invoicePlan.Id}/close", null)); // releases the reservation

        // planning: at most open invoice amount − unrecovered advance (13.2M − 10M = 3.2M), on add and on edit
        var plan = await admin.OkAsync(admin.PostAsync<PlanDetail>("/api/payment-plans", new { weekDate = Fin.NextWeek() }));
        var over = await admin.PostAsync<PlanDetail>($"/api/payment-plans/{plan.Id}/lines", new { payableId = invPayable, amount = 13_200_000m, sourceBankAccountId = bank.Id });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, over.Status);
        Assert.Equal("ADVANCE_NOT_RECOVERED", over.Error!.Code);
        Assert.Contains("3.200.000", over.Error.Message.Replace(",", "."));
        plan = await admin.OkAsync(admin.PostAsync<PlanDetail>($"/api/payment-plans/{plan.Id}/lines", new { payableId = invPayable, amount = 3_200_000m, sourceBankAccountId = bank.Id }));
        var line = plan.Lines.Single();
        Assert.Equal("ADVANCE_NOT_RECOVERED", (await admin.PutAsync<PlanDetail>($"/api/payment-plans/{plan.Id}/lines/{line.Id}", new { amount = 3_200_001m })).Error!.Code);
        plan = await admin.OkAsync(admin.PutAsync<PlanDetail>($"/api/payment-plans/{plan.Id}/lines/{line.Id}", new { amount = 3_000_000m })); // lowering is fine

        // the advance is recovered through a PAYMENT request on the rest of the invoice: afterwards the invoice can be planned to the end
        var pay = await ApprovedRequestAsync(admin, director, new { requestType = "PAYMENT", poId = po.Id, payableIds = new[] { invPayable }, advanceRecovery = 10_000_000m });
        Assert.Equal((10_200_000m, 10_000_000m), (pay.GrossAmount, pay.AdvanceRecovery));
        Assert.Equal(0m, (await PositionAsync(admin, po.Id)).AdvanceOutstanding);
        plan = await admin.OkAsync(admin.PutAsync<PlanDetail>($"/api/payment-plans/{plan.Id}/lines/{line.Id}", new { amount = 3_200_000m }));
        Assert.Equal(3_200_000m, plan.Lines.Single().ProposedAmount);
    }
}

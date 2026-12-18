using System.Net;
using Conbase.Application.Contracts;
using Conbase.Application.Inventory;
using Conbase.Application.Purchasing;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>Procurement round 3: price-adjustment appendices of framework contracts, delivery schedule of purchase orders.</summary>
[Collection("api")]
public class PriceAppendixDeliveryTests(ConbaseFactory f)
{
    private static DateOnly Today => Conbase.Infrastructure.Services.SystemClock.BusinessDate(DateTime.UtcNow);

    private async Task<int> NotificationsAsync(long userId, string entity, long entityId)
    {
        await using var db = f.OpenDb();
        return await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.Notification WHERE UserId = @userId AND EntityName = @entity AND EntityId = @entityId",
            new { userId, entity, entityId });
    }

    [Fact]
    public async Task Price_appendix_applies_new_prices_from_its_effective_date_after_approval_and_extends_expiry_and_ceiling()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var cement = await Commercial.ActiveMaterialAsync(admin, "Xi măng PCB40", "BAO");
        var steel = await Commercial.ActiveMaterialAsync(admin, "Thép D16", "KG");
        var (s, _) = await Commercial.SupplierAsync(f, admin, "NCC phụ lục giá");
        var expiry = Today.AddDays(60);
        var contract = await admin.OkAsync(admin.PostAsync<ContractDetail>("/api/contracts", new
        {
            contractType = "SUPPLY", projectId = project.Id, partnerId = s.PartnerId, contractName = "HĐ nguyên tắc vật tư", signedDate = Today.AddDays(-10),
            effectiveDate = Today.AddDays(-10), expiryDate = expiry, currencyCode = "VND", originalValue = 0m, vatRate = 8m, advancePercent = 0m,
            retentionPercent = 0m, warrantyMonths = 0, pricingType = "UNIT_PRICE", isFramework = true, frameworkCeiling = 100_000_000m,
            priceItems = new[] { new { materialId = cement.Id, unitPrice = 85_000m, vatRate = 8m, maxQuantity = 300m } },
        }));
        // not before approval of the contract
        var early = await admin.PostAsync<PriceAppendixDetail>($"/api/price-appendices/contract/{contract.Id}", new
        {
            effectiveDate = Today, items = new[] { new { materialId = cement.Id, unitPrice = 90_000m, vatRate = 8m } },
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, early.Status);
        contract = await admin.OkAsync(admin.PostAsync<ContractDetail>($"/api/contracts/{contract.Id}/submit", null));
        await Commercial.ApproveAsync(director, contract.WorkflowInstanceId!.Value);

        // validations: effective date required, a line must change the price, something must change
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<PriceAppendixDetail>($"/api/price-appendices/contract/{contract.Id}", new
        {
            items = new[] { new { materialId = cement.Id, unitPrice = 90_000m, vatRate = 8m } },
        })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<PriceAppendixDetail>($"/api/price-appendices/contract/{contract.Id}", new
        {
            effectiveDate = Today, items = new[] { new { materialId = cement.Id, unitPrice = 85_000m, vatRate = 8m, maxQuantity = 300m } },
        })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<PriceAppendixDetail>($"/api/price-appendices/contract/{contract.Id}", new
        {
            effectiveDate = Today, newExpiryDate = expiry.AddDays(-1), items = Array.Empty<object>(),
        })).Status);

        var appendix = await admin.OkAsync(admin.PostAsync<PriceAppendixDetail>($"/api/price-appendices/contract/{contract.Id}", new
        {
            effectiveDate = Today, newExpiryDate = expiry.AddDays(120), newCeiling = 150_000_000m, description = "Điều chỉnh giá theo thị trường",
            items = new object[]
            {
                new { materialId = cement.Id, unitPrice = 90_000m, vatRate = 8m, maxQuantity = 400m },
                new { materialId = steel.Id, unitPrice = 18_500m, vatRate = 10m },
            },
        }));
        Assert.Equal(("PL-01", "DRAFT", 2), (appendix.AppendixNo, appendix.Status, appendix.Items.Count));
        var cementLine = appendix.Items.Single(i => i.MaterialId == cement.Id);
        Assert.Equal((85_000m, 90_000m), (cementLine.OldUnitPrice, cementLine.UnitPrice));
        Assert.Null(appendix.Items.Single(i => i.MaterialId == steel.Id).OldUnitPrice); // new material on the list
        // one open appendix per contract
        Assert.Equal("APPENDIX_OPEN", (await admin.PostAsync<PriceAppendixDetail>($"/api/price-appendices/contract/{contract.Id}", new
        {
            effectiveDate = Today, newCeiling = 120_000_000m, items = Array.Empty<object>(),
        })).Error!.Code);

        // pending approval: orders still take the signed price
        appendix = await admin.OkAsync(admin.PostAsync<PriceAppendixDetail>($"/api/price-appendices/{appendix.Id}/submit", null));
        Assert.Equal("PENDING_APPROVAL", appendix.Status);
        var before = await admin.OkAsync(admin.PostAsync<PoDetail>("/api/purchase-orders", new
        {
            projectId = project.Id, supplierPartnerId = s.PartnerId, currencyCode = "VND", contractId = contract.Id, orderDate = Today,
            lines = new[] { new { materialId = cement.Id, quantity = 10m, unitPrice = 1m, vatRate = 0m } },
        }));
        Assert.Equal(85_000m, before.Lines.Single().UnitPrice);
        await admin.OkAsync(admin.PostAsync<PoDetail>($"/api/purchase-orders/{before.Id}/cancel", new { reason = "Thử giá" }));

        await Commercial.ApproveAsync(director, appendix.WorkflowInstanceId!.Value);
        appendix = await admin.OkAsync(admin.GetAsync<PriceAppendixDetail>($"/api/price-appendices/{appendix.Id}"));
        Assert.Equal("APPROVED", appendix.Status);
        contract = await admin.OkAsync(admin.GetAsync<ContractDetail>($"/api/contracts/{contract.Id}"));
        Assert.Equal((expiry.AddDays(120), 150_000_000m), (contract.ExpiryDate, contract.FrameworkCeiling));
        var listed = contract.PriceItems!.Single(p => p.MaterialId == cement.Id);
        Assert.Equal((90_000m, 400m, "PL-01", Today), (listed.UnitPrice, listed.MaxQuantity, listed.AppendixNo, listed.PriceFrom));
        Assert.Equal(18_500m, contract.PriceItems!.Single(p => p.MaterialId == steel.Id).UnitPrice);
        var pl = Assert.Single(contract.Appendices, a => a.AppendixType == "PRICE_ADJUSTMENT");
        Assert.Equal(("APPROVED", Today, 150_000_000m), (pl.Status, pl.EffectiveDate, pl.NewCeiling));

        // an order dated before the appendix keeps the signed price and cap; from the effective date the new price and cap apply
        var old = await admin.OkAsync(admin.PostAsync<PoDetail>("/api/purchase-orders", new
        {
            projectId = project.Id, supplierPartnerId = s.PartnerId, currencyCode = "VND", contractId = contract.Id, orderDate = Today.AddDays(-1),
            lines = new[] { new { materialId = cement.Id, quantity = 10m, unitPrice = 1m, vatRate = 0m } },
        }));
        Assert.Equal(85_000m, old.Lines.Single().UnitPrice);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<PoDetail>("/api/purchase-orders", new
        {
            projectId = project.Id, supplierPartnerId = s.PartnerId, currencyCode = "VND", contractId = contract.Id, orderDate = Today.AddDays(-1),
            lines = new[] { new { materialId = steel.Id, quantity = 1m, unitPrice = 1m, vatRate = 0m } },
        })).Status); // steel was not on the list yet
        var po = await admin.OkAsync(admin.PostAsync<PoDetail>("/api/purchase-orders", new
        {
            projectId = project.Id, supplierPartnerId = s.PartnerId, currencyCode = "VND", contractId = contract.Id,
            lines = new object[]
            {
                new { materialId = cement.Id, quantity = 350m, unitPrice = 1m, vatRate = 0m },
                new { materialId = steel.Id, quantity = 100m, unitPrice = 1m, vatRate = 0m },
            },
        }));
        Assert.Equal((90_000m, 8m), (po.Lines.Single(l => l.MaterialId == cement.Id).UnitPrice, po.Lines.Single(l => l.MaterialId == cement.Id).VatRate));
        Assert.Equal((18_500m, 10m), (po.Lines.Single(l => l.MaterialId == steel.Id).UnitPrice, po.Lines.Single(l => l.MaterialId == steel.Id).VatRate));

        // a non-framework contract has no price appendix
        var plain = await admin.OkAsync(admin.PostAsync<ContractDetail>("/api/contracts", new
        {
            contractType = "SUPPLY", projectId = project.Id, partnerId = s.PartnerId, contractName = "HĐ thường", currencyCode = "VND", originalValue = 10_000_000m,
            vatRate = 8m, advancePercent = 0m, retentionPercent = 0m, warrantyMonths = 0, pricingType = "LUMP_SUM",
        }));
        Assert.Equal("NOT_FRAMEWORK", (await admin.PostAsync<PriceAppendixDetail>($"/api/price-appendices/contract/{plain.Id}", new
        {
            effectiveDate = Today, newCeiling = 1m, items = Array.Empty<object>(),
        })).Error!.Code);
    }

    [Fact]
    public async Task Deliveries_split_an_order_notify_the_storekeeper_track_delays_and_close_when_their_receipt_is_posted()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var cement = await Commercial.ActiveMaterialAsync(admin, "Xi măng PCB40", "BAO");
        var (s, _) = await Commercial.SupplierAsync(f, admin, "NCC giao nhiều đợt");
        var keeperUser = await TestData.CreateUserAsync(f, admin, "thukho", [("WAREHOUSE", "TENANT", null)]);
        var keeper = await f.LoginAsync(keeperUser.UserName, TestData.Password);
        var site = await admin.OkAsync(admin.PostAsync<WarehouseDetail>("/api/warehouses", new
        {
            warehouseName = "Kho công trình " + TestData.Unique("W"), warehouseType = "SITE", projectId = project.Id, keeperUserId = keeperUser.Id,
        }));
        var po = await admin.OkAsync(admin.PostAsync<PoDetail>("/api/purchase-orders", new
        {
            projectId = project.Id, supplierPartnerId = s.PartnerId, currencyCode = "VND", deliveryWarehouseId = site.Id, expectedDeliveryDate = Today.AddDays(2),
            lines = new[] { new { materialId = cement.Id, quantity = 100m, unitPrice = 90_000m, vatRate = 8m } },
        }));
        var lineId = po.Lines.Single().Id;
        // only an approved order is delivered
        Assert.Equal("PO_NOT_DELIVERABLE", (await admin.PostAsync<DeliveryDto>($"/api/purchase-orders/{po.Id}/deliveries", new
        {
            expectedDate = Today.AddDays(2), lines = new[] { new { poLineId = lineId, plannedQuantity = 10m } },
        })).Error!.Code);
        po = await admin.OkAsync(admin.PostAsync<PoDetail>($"/api/purchase-orders/{po.Id}/submit", null));
        await Commercial.ApproveAsync(director, po.WorkflowInstanceId!.Value);
        var noticesAfterApproval = await NotificationsAsync(keeperUser.Id, "pur.PurchaseOrder", po.Id);

        var d1 = await admin.OkAsync(admin.PostAsync<DeliveryDto>($"/api/purchase-orders/{po.Id}/deliveries", new
        {
            expectedDate = Today.AddDays(2), carrier = "Vận tải An Phát", lines = new[] { new { poLineId = lineId, plannedQuantity = 60m } },
        }));
        Assert.Equal(("GH-01", "SCHEDULED", Today.AddDays(2), Today.AddDays(2)), (d1.DeliveryNo, d1.Status, d1.ExpectedDate, d1.OriginalDate));
        Assert.Equal(noticesAfterApproval + 1, await NotificationsAsync(keeperUser.Id, "pur.PurchaseOrder", po.Id));
        // the second shipment cannot plan more than what is left (100 − 60)
        var over = await admin.PostAsync<DeliveryDto>($"/api/purchase-orders/{po.Id}/deliveries", new
        {
            expectedDate = Today.AddDays(5), lines = new[] { new { poLineId = lineId, plannedQuantity = 50m } },
        });
        Assert.Equal(HttpStatusCode.BadRequest, over.Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<DeliveryDto>($"/api/purchase-orders/{po.Id}/deliveries", new
        {
            expectedDate = Today.AddDays(-1), lines = new[] { new { poLineId = lineId, plannedQuantity = 10m } },
        })).Status);
        var d2 = await admin.OkAsync(admin.PostAsync<DeliveryDto>($"/api/purchase-orders/{po.Id}/deliveries", new
        {
            expectedDate = Today.AddDays(5), lines = new[] { new { poLineId = lineId, plannedQuantity = 40m } },
        }));
        Assert.Equal("GH-02", d2.DeliveryNo);
        // the storekeeper plans nothing, but sees the schedule
        Assert.Equal(HttpStatusCode.Forbidden, (await keeper.PostAsync<DeliveryDto>($"/api/purchase-orders/{po.Id}/deliveries", new
        {
            expectedDate = Today.AddDays(5), lines = new[] { new { poLineId = lineId, plannedQuantity = 1m } },
        })).Status);
        Assert.Equal(2, (await keeper.OkAsync(keeper.GetAsync<List<DeliveryDto>>($"/api/purchase-orders/{po.Id}/deliveries"))).Count);

        // moved later than promised → DELAYED with the reason; the first promised date is kept for the on-time rate
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<DeliveryDto>($"/api/deliveries/{d1.Id}/reschedule", new
        {
            expectedDate = Today.AddDays(4), rowVersion = d1.RowVersion,
        })).Status);
        d1 = await admin.OkAsync(admin.PostAsync<DeliveryDto>($"/api/deliveries/{d1.Id}/reschedule", new
        {
            expectedDate = Today.AddDays(4), reason = "Nhà máy chậm xuất hàng", rowVersion = d1.RowVersion,
        }));
        Assert.Equal(("DELAYED", Today.AddDays(4), Today.AddDays(2), "Nhà máy chậm xuất hàng"), (d1.Status, d1.ExpectedDate, d1.OriginalDate, d1.DelayReason));
        d1 = await admin.OkAsync(admin.PostAsync<DeliveryDto>($"/api/deliveries/{d1.Id}/dispatch", new { vehicleNo = "29C-123.45", rowVersion = d1.RowVersion }));
        Assert.Equal(("IN_TRANSIT", "29C-123.45", "Vận tải An Phát"), (d1.Status, d1.VehicleNo, d1.Carrier));
        Assert.NotNull(d1.DispatchedAt);
        Assert.Equal("INVALID_STATUS", (await admin.PutAsync<DeliveryDto>($"/api/deliveries/{d1.Id}", new
        {
            lines = new[] { new { poLineId = lineId, plannedQuantity = 50m } }, rowVersion = d1.RowVersion,
        })).Error!.Code);

        // the receiving inbox shows the next shipment
        var pending = (await keeper.OkAsync(keeper.GetAsync<PagedResult<PendingReceiptItem>>("/api/stock-documents/pending-receipts?mine=true")))
            .Items.Single(i => i.PoId == po.Id);
        Assert.Equal((d1.Id, "GH-01", Today.AddDays(4)), (pending.NextDeliveryId, pending.NextDeliveryNo, pending.NextDeliveryDate));

        // receipt for the shipment: its planned quantity, linked to it; one draft per shipment; a shipment with a receipt is not cancelled
        var receipt = await keeper.OkAsync(keeper.PostAsync<StockDocDetail>($"/api/stock-documents/from-po/{po.Id}", new { warehouseId = site.Id, deliveryId = d1.Id }));
        Assert.Equal(60m, receipt.Lines.Single().Quantity);
        Assert.Contains("GH-01", receipt.Reason);
        Assert.Equal("DELIVERY_HAS_RECEIPT", (await keeper.PostAsync<StockDocDetail>($"/api/stock-documents/from-po/{po.Id}", new
        {
            warehouseId = site.Id, deliveryId = d1.Id,
        })).Error!.Code);
        Assert.Equal("DELIVERY_HAS_RECEIPT", (await admin.PostAsync<DeliveryDto>($"/api/deliveries/{d1.Id}/cancel", new { reason = "x" })).Error!.Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await keeper.PostAsync<StockDocDetail>($"/api/stock-documents/from-po/{po.Id}", new
        {
            warehouseId = site.Id, deliveryId = 999_999_999L,
        })).Status);
        await keeper.OkAsync(keeper.PostAsync<StockDocDetail>($"/api/stock-documents/{receipt.Id}/post", null));
        d1 = await admin.OkAsync(admin.GetAsync<DeliveryDto>($"/api/deliveries/{d1.Id}"));
        Assert.Equal(("DELIVERED", Today, receipt.Id, receipt.DocNo), (d1.Status, d1.ActualDate, d1.StockDocumentId, d1.StockDocNo));
        Assert.False(d1.IsOverdue);

        // the rest arrives without a shipment record: the second shipment has nothing left and closes itself
        var rest = await keeper.OkAsync(keeper.PostAsync<StockDocDetail>($"/api/stock-documents/from-po/{po.Id}", new { warehouseId = site.Id }));
        Assert.Equal(40m, rest.Lines.Single().Quantity);
        await keeper.OkAsync(keeper.PostAsync<StockDocDetail>($"/api/stock-documents/{rest.Id}/post", null));
        d2 = await admin.OkAsync(admin.GetAsync<DeliveryDto>($"/api/deliveries/{d2.Id}"));
        Assert.Equal("CANCELLED", d2.Status);
        Assert.NotNull(d2.CancelReason);

        // a delivered shipment is final
        Assert.Equal("INVALID_STATUS", (await admin.PostAsync<DeliveryDto>($"/api/deliveries/{d1.Id}/reschedule", new
        {
            expectedDate = Today.AddDays(9), reason = "x", rowVersion = d1.RowVersion,
        })).Error!.Code);
    }

    [Fact]
    public async Task Cancelled_delivery_frees_its_quantity_and_needs_a_reason()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var sand = await Commercial.ActiveMaterialAsync(admin, "Cát vàng", "M3");
        var (s, _) = await Commercial.SupplierAsync(f, admin, "NCC cát");
        var po = await admin.OkAsync(admin.PostAsync<PoDetail>("/api/purchase-orders", new
        {
            projectId = project.Id, supplierPartnerId = s.PartnerId, currencyCode = "VND",
            lines = new[] { new { materialId = sand.Id, quantity = 20m, unitPrice = 300_000m, vatRate = 8m } },
        }));
        po = await admin.OkAsync(admin.PostAsync<PoDetail>($"/api/purchase-orders/{po.Id}/submit", null));
        await Commercial.ApproveAsync(director, po.WorkflowInstanceId!.Value);
        var lineId = po.Lines.Single().Id;
        var d = await admin.OkAsync(admin.PostAsync<DeliveryDto>($"/api/purchase-orders/{po.Id}/deliveries", new
        {
            expectedDate = Today.AddDays(1), lines = new[] { new { poLineId = lineId, plannedQuantity = 20m } },
        }));
        // editing the lines of a scheduled delivery is checked against the others, not itself
        d = await admin.OkAsync(admin.PutAsync<DeliveryDto>($"/api/deliveries/{d.Id}", new
        {
            note = "Giao buổi sáng", lines = new[] { new { poLineId = lineId, plannedQuantity = 15m, note = "xe 10 khối" } }, rowVersion = d.RowVersion,
        }));
        Assert.Equal((15m, "Giao buổi sáng"), (d.Lines.Single().PlannedQuantity, d.Note));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<DeliveryDto>($"/api/purchase-orders/{po.Id}/deliveries", new
        {
            expectedDate = Today.AddDays(2), lines = new[] { new { poLineId = lineId, plannedQuantity = 6m } },
        })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<DeliveryDto>($"/api/deliveries/{d.Id}/cancel", new { reason = " " })).Status);
        d = await admin.OkAsync(admin.PostAsync<DeliveryDto>($"/api/deliveries/{d.Id}/cancel", new { reason = "NCC hết hàng" }));
        Assert.Equal(("CANCELLED", "NCC hết hàng"), (d.Status, d.CancelReason));
        var again = await admin.OkAsync(admin.PostAsync<DeliveryDto>($"/api/purchase-orders/{po.Id}/deliveries", new
        {
            expectedDate = Today.AddDays(2), lines = new[] { new { poLineId = lineId, plannedQuantity = 20m } },
        }));
        Assert.Equal("GH-02", again.DeliveryNo);
    }

    [Fact]
    public async Task Supplier_confirms_dispatch_and_reports_a_new_date_on_the_portal_only_for_its_own_sent_orders()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var cement = await Commercial.ActiveMaterialAsync(admin, "Xi măng PCB40", "BAO");
        var (s, portal) = await Commercial.SupplierAsync(f, admin, "NCC cổng giao hàng");
        var (_, other) = await Commercial.SupplierAsync(f, admin, "NCC khác");
        var keeperUser = await TestData.CreateUserAsync(f, admin, "thukho", [("WAREHOUSE", "TENANT", null)]);
        var site = await admin.OkAsync(admin.PostAsync<WarehouseDetail>("/api/warehouses", new
        {
            warehouseName = "Kho công trình " + TestData.Unique("W"), warehouseType = "SITE", projectId = project.Id, keeperUserId = keeperUser.Id,
        }));
        var po = await admin.OkAsync(admin.PostAsync<PoDetail>("/api/purchase-orders", new
        {
            projectId = project.Id, supplierPartnerId = s.PartnerId, currencyCode = "VND", deliveryWarehouseId = site.Id,
            lines = new[] { new { materialId = cement.Id, quantity = 100m, unitPrice = 90_000m, vatRate = 8m } },
        }));
        po = await admin.OkAsync(admin.PostAsync<PoDetail>($"/api/purchase-orders/{po.Id}/submit", null));
        await Commercial.ApproveAsync(director, po.WorkflowInstanceId!.Value);
        var lineId = po.Lines.Single().Id;
        var d1 = await admin.OkAsync(admin.PostAsync<DeliveryDto>($"/api/purchase-orders/{po.Id}/deliveries", new
        {
            expectedDate = Today.AddDays(2), note = "Giao giờ hành chính", lines = new[] { new { poLineId = lineId, plannedQuantity = 60m } },
        }));
        var d2 = await admin.OkAsync(admin.PostAsync<DeliveryDto>($"/api/purchase-orders/{po.Id}/deliveries", new
        {
            expectedDate = Today.AddDays(6), lines = new[] { new { poLineId = lineId, plannedQuantity = 40m } },
        }));

        // not visible before the order is sent to the supplier
        Assert.Empty(await portal.OkAsync(portal.GetAsync<List<PortalDeliveryDto>>($"/api/portal/purchase-orders/{po.Id}/deliveries")));
        Assert.Equal(HttpStatusCode.NotFound, (await portal.PostAsync<PortalDeliveryDto>($"/api/portal/deliveries/{d1.Id}/dispatch", new
        {
            vehicleNo = "29C-1", rowVersion = d1.RowVersion,
        })).Status);
        await admin.OkAsync(admin.PostAsync<PoDetail>($"/api/purchase-orders/{po.Id}/send", null));

        var list = await portal.OkAsync(portal.GetAsync<List<PortalDeliveryDto>>($"/api/portal/purchase-orders/{po.Id}/deliveries"));
        Assert.Equal(["GH-01", "GH-02"], list.Select(x => x.DeliveryNo));
        Assert.Equal((60m, "Giao giờ hành chính"), (list[0].Lines.Single().PlannedQuantity, list[0].Note));
        // another supplier sees and touches nothing; internal endpoints stay closed to the portal
        Assert.Empty(await other.OkAsync(other.GetAsync<List<PortalDeliveryDto>>($"/api/portal/purchase-orders/{po.Id}/deliveries")));
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync<PortalDeliveryDto>($"/api/portal/deliveries/{d1.Id}/dispatch", new
        {
            vehicleNo = "29C-1", rowVersion = list[0].RowVersion,
        })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await portal.GetAsync<List<DeliveryDto>>($"/api/purchase-orders/{po.Id}/deliveries")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await portal.PostAsync<DeliveryDto>($"/api/deliveries/{d1.Id}/cancel", new { reason = "x" })).Status);

        // dispatch needs the vehicle; the keeper and the buyer are told
        var keeperBefore = await NotificationsAsync(keeperUser.Id, "pur.PurchaseOrder", po.Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await portal.PostAsync<PortalDeliveryDto>($"/api/portal/deliveries/{d1.Id}/dispatch", new
        {
            carrier = "Xe nhà", rowVersion = list[0].RowVersion,
        })).Status);
        var sent = await portal.OkAsync(portal.PostAsync<PortalDeliveryDto>($"/api/portal/deliveries/{d1.Id}/dispatch", new
        {
            carrier = "Xe nhà máy", vehicleNo = "51D-678.90", rowVersion = list[0].RowVersion,
        }));
        Assert.Equal(("IN_TRANSIT", "51D-678.90"), (sent.Status, sent.VehicleNo));
        Assert.Equal(keeperBefore + 1, await NotificationsAsync(keeperUser.Id, "pur.PurchaseOrder", po.Id));
        var internalView = await admin.OkAsync(admin.GetAsync<DeliveryDto>($"/api/deliveries/{d1.Id}"));
        Assert.NotNull(internalView.DispatchedByName);
        // a stale copy is refused
        Assert.Equal(HttpStatusCode.Conflict, (await portal.PostAsync<PortalDeliveryDto>($"/api/portal/deliveries/{d2.Id}/reschedule", new
        {
            expectedDate = Today.AddDays(9), reason = "Hết xe", rowVersion = d1.RowVersion,
        })).Status);

        // reporting a later date than first promised: delayed, reason kept with its source
        Assert.Equal(HttpStatusCode.BadRequest, (await portal.PostAsync<PortalDeliveryDto>($"/api/portal/deliveries/{d2.Id}/reschedule", new
        {
            expectedDate = Today.AddDays(9), rowVersion = list[1].RowVersion,
        })).Status);
        var moved = await portal.OkAsync(portal.PostAsync<PortalDeliveryDto>($"/api/portal/deliveries/{d2.Id}/reschedule", new
        {
            expectedDate = Today.AddDays(9), reason = "Nhà máy bảo trì", rowVersion = list[1].RowVersion,
        }));
        Assert.Equal(("DELAYED", Today.AddDays(9), Today.AddDays(6), "NCC báo: Nhà máy bảo trì"), (moved.Status, moved.ExpectedDate, moved.OriginalDate, moved.DelayReason));
        Assert.True(await NotificationsAsync(po.CreatedBy!.Value, "pur.PurchaseOrder", po.Id) >= 2); // the buyer heard of both
        Assert.Equal("INVALID_STATUS", (await portal.PostAsync<PortalDeliveryDto>($"/api/portal/deliveries/{d1.Id}/dispatch", new
        {
            vehicleNo = "51D-1", rowVersion = sent.RowVersion,
        })).Error!.Code);
    }
}

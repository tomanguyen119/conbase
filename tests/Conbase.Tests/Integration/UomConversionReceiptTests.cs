using Conbase.Application.Inventory;
using Conbase.Application.Materials;
using Conbase.Application.Purchasing;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// V070: a free purchase-order line may be ordered in another unit of the material (tonnes of steel kept in kg, bags of cement kept in kg). The factor
/// is fixed on the order line; the receipt is entered in the order's unit, stock is kept in the base unit at the order price per base unit, and the
/// order counts received / returned quantities in its own unit.
/// </summary>
[Collection("api")]
public class UomConversionReceiptTests(ConbaseFactory f)
{
    private static async Task<PoDetail> ApprovedAsync(ApiClient admin, ApiClient director, long projectId, long supplierId, object line)
    {
        var po = await admin.OkAsync(admin.PostAsync<PoDetail>("/api/purchase-orders", new
        {
            projectId, supplierPartnerId = supplierId, currencyCode = "VND", lines = new[] { line },
        }));
        po = await admin.OkAsync(admin.PostAsync<PoDetail>($"/api/purchase-orders/{po.Id}/submit", null));
        await Commercial.ApproveAsync(director, po.WorkflowInstanceId!.Value);
        return await admin.OkAsync(admin.GetAsync<PoDetail>($"/api/purchase-orders/{po.Id}"));
    }

    [Fact]
    public async Task Steel_ordered_in_tonnes_is_received_and_returned_in_kg()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var steel = await Commercial.ActiveMaterialAsync(admin, "Thép cuộn", "KG");
        var uoms = (await Commercial.CatalogAsync(admin)).Uoms;
        var tan = uoms.Single(u => u.UomCode == "TAN");
        var (s, _) = await Commercial.SupplierAsync(f, admin, "NCC thép tấn");

        // tonne ↔ kg is an exact pair: nothing to declare; 2 t at 15 000 000 per tonne
        var po = await ApprovedAsync(admin, director, project.Id, s.PartnerId, new { materialId = steel.Id, quantity = 2m, unitPrice = 15_000_000m, vatRate = 10m, uomId = tan.Id });
        var pl = po.Lines.Single();
        Assert.Equal(("TAN", 1000m, "KG", 30_000_000m), (pl.UomCode, pl.BaseFactor!.Value, pl.BaseUomCode, po.SubtotalAmount));

        var central = await Ops.WarehouseAsync(admin, "CENTRAL", null, "Kho thép");
        var doc = await admin.OkAsync(admin.PostAsync<StockDocDetail>($"/api/stock-documents/from-po/{po.Id}", new { warehouseId = central.Id }));
        var line = doc.Lines.Single();
        // the draft keeps what was entered (2 t) and what goes into stock (2 000 kg at 15 000 per kg)
        Assert.Equal(("TAN", 2m, 2_000m, "KG", 15_000m, 30_000_000m), (line.EntryUomCode, line.EntryQuantity!.Value, line.Quantity, line.UomCode, line.UnitCost, line.Amount));

        // more than ordered, counted in tonnes, is refused
        var over = await admin.PutAsync<StockDocDetail>($"/api/stock-documents/{doc.Id}", new
        {
            docType = "RECEIPT", warehouseId = central.Id, poId = po.Id, rowVersion = doc.RowVersion,
            lines = new[] { new { materialId = steel.Id, quantity = 2.5m, poLineId = pl.Id } },
        });
        Assert.Equal("QTY_EXCEEDS_PO", over.Error!.Code);

        doc = await Ops.PostAsync(admin, doc);
        var bal = (await Ops.BalanceAsync(admin, central.Id, steel.Id))!;
        Assert.Equal((2_000m, 30_000_000m, 15_000m), (bal.Quantity, bal.TotalValue, bal.AvgUnitCost));
        po = await admin.OkAsync(admin.GetAsync<PoDetail>($"/api/purchase-orders/{po.Id}"));
        Assert.Equal(("RECEIVED", 2m), (po.Status, po.Lines.Single().ReceivedQuantity));

        // return 0.5 t to the supplier: 500 kg leave the warehouse
        var ret = await Ops.DocAsync(admin, new
        {
            docType = "RETURN_TO_SUPPLIER", warehouseId = central.Id, poId = po.Id, reason = "Trả thép sai quy cách",
            lines = new[] { new { materialId = steel.Id, quantity = 0.5m, poLineId = pl.Id } },
        });
        Assert.Equal((500m, 0.5m), (ret.Lines.Single().Quantity, ret.Lines.Single().EntryQuantity!.Value));
        bal = (await Ops.BalanceAsync(admin, central.Id, steel.Id))!;
        Assert.Equal((1_500m, 22_500_000m), (bal.Quantity, bal.TotalValue));
        // more than the 1.5 t still received cannot be returned
        var tooMuch = await admin.PostAsync<StockDocDetail>("/api/stock-documents", new
        {
            docType = "RETURN_TO_SUPPLIER", warehouseId = central.Id, poId = po.Id,
            lines = new[] { new { materialId = steel.Id, quantity = 1.6m, poLineId = pl.Id } },
        });
        Assert.Equal("QTY_EXCEEDS_RECEIVED", tooMuch.Error!.Code);

        // the order is open again for the returned half tonne
        po = await admin.OkAsync(admin.GetAsync<PoDetail>($"/api/purchase-orders/{po.Id}"));
        var again = await admin.OkAsync(admin.PostAsync<StockDocDetail>($"/api/stock-documents/from-po/{po.Id}", new { warehouseId = central.Id }));
        Assert.Equal((0.5m, 500m), (again.Lines.Single().EntryQuantity!.Value, again.Lines.Single().Quantity));
    }

    [Fact]
    public async Task Cement_in_bags_needs_a_declared_conversion_that_the_order_keeps()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var cement = await Commercial.ActiveMaterialAsync(admin, "Xi măng rời", "KG");
        var other = await Commercial.ActiveMaterialAsync(admin, "Xi măng khác", "KG");
        var bao = (await Commercial.CatalogAsync(admin)).Uoms.Single(u => u.UomCode == "BAO");
        var (s, _) = await Commercial.SupplierAsync(f, admin, "NCC xi măng bao");
        var line = new { materialId = cement.Id, quantity = 10m, unitPrice = 90_000m, vatRate = 10m, uomId = bao.Id };

        // no conversion declared yet
        var refused = await admin.PostAsync<PoDetail>("/api/purchase-orders", new { projectId = project.Id, supplierPartnerId = s.PartnerId, currencyCode = "VND", lines = new[] { line } });
        Assert.Equal("UOM_NO_CONVERSION", refused.Error!.Code);

        // 1 bag = 50 kg for this cement only; the same pair the other way round is a duplicate
        var conv = await admin.OkAsync(admin.PostAsync<UomConversionDto>("/api/materials/uom-conversions", new { materialId = cement.Id, fromUomId = bao.Id, toUomId = cement.BaseUomId, factor = 50m }));
        Assert.Equal(("BAO", "KG", 50m), (conv.FromUomCode, conv.ToUomCode, conv.Factor));
        var dup = await admin.PostAsync<UomConversionDto>("/api/materials/uom-conversions", new { materialId = cement.Id, fromUomId = cement.BaseUomId, toUomId = bao.Id, factor = 0.02m });
        Assert.Equal("DUPLICATE_CONVERSION", dup.Error!.Code);
        var bad = await admin.PostAsync<UomConversionDto>("/api/materials/uom-conversions", new { materialId = cement.Id, fromUomId = bao.Id, toUomId = bao.Id, factor = 1m });
        Assert.Equal(400, (int)bad.Status);
        var listed = await admin.OkAsync(admin.GetAsync<IReadOnlyList<UomConversionDto>>($"/api/materials/uom-conversions?materialId={cement.Id}"));
        Assert.Contains(listed, c => c.Id == conv.Id);
        // the other cement has no such conversion
        var otherRefused = await admin.PostAsync<PoDetail>("/api/purchase-orders", new
        {
            projectId = project.Id, supplierPartnerId = s.PartnerId, currencyCode = "VND",
            lines = new[] { new { materialId = other.Id, quantity = 10m, unitPrice = 90_000m, vatRate = 10m, uomId = bao.Id } },
        });
        Assert.Equal("UOM_NO_CONVERSION", otherRefused.Error!.Code);

        var po = await ApprovedAsync(admin, director, project.Id, s.PartnerId, line);
        Assert.Equal(50m, po.Lines.Single().BaseFactor);

        // removing the declaration does not change the order already placed
        await admin.OkAsync(admin.DeleteAsync<bool>($"/api/materials/uom-conversions/{conv.Id}"));
        var central = await Ops.WarehouseAsync(admin, "CENTRAL", null, "Kho xi măng");
        var doc = await admin.OkAsync(admin.PostAsync<StockDocDetail>($"/api/stock-documents/from-po/{po.Id}", new { warehouseId = central.Id }));
        doc = await Ops.PostAsync(admin, doc);
        var l = doc.Lines.Single();
        Assert.Equal((10m, "BAO", 500m, 1_800m, 900_000m), (l.EntryQuantity!.Value, l.EntryUomCode, l.Quantity, l.UnitCost, l.Amount));
        var bal = (await Ops.BalanceAsync(admin, central.Id, cement.Id))!;
        Assert.Equal((500m, 900_000m), (bal.Quantity, bal.TotalValue));
        // the order's received value (three-way match) is counted in bags at the bag price
        po = await admin.OkAsync(admin.GetAsync<PoDetail>($"/api/purchase-orders/{po.Id}"));
        Assert.Equal(10m, po.Lines.Single().ReceivedQuantity);
    }

    [Fact]
    public async Task Conversions_are_validated_and_need_manage_rights()
    {
        var admin = await f.LoginAsync();
        var steel = await Commercial.ActiveMaterialAsync(admin, "Thép hình", "KG");
        var tan = (await Commercial.CatalogAsync(admin)).Uoms.Single(u => u.UomCode == "TAN");
        var unknown = await admin.PostAsync<UomConversionDto>("/api/materials/uom-conversions", new { materialId = 999_999_999L, fromUomId = tan.Id, toUomId = steel.BaseUomId, factor = 1000m });
        Assert.Equal(400, (int)unknown.Status);
        var tooPrecise = await admin.PostAsync<UomConversionDto>("/api/materials/uom-conversions", new { materialId = steel.Id, fromUomId = tan.Id, toUomId = steel.BaseUomId, factor = 0.0000001m });
        Assert.Equal(400, (int)tooPrecise.Status);

        var viewer = await f.LoginAsync((await TestData.CreateUserAsync(f, admin, "uomview", [("VIEWER", "COMPANY", null)])).UserName, TestData.Password);
        var denied = await viewer.PostAsync<UomConversionDto>("/api/materials/uom-conversions", new { materialId = steel.Id, fromUomId = tan.Id, toUomId = steel.BaseUomId, factor = 1000m });
        Assert.Equal(403, (int)denied.Status);
    }

    [Fact]
    public async Task An_rfq_quoted_in_tonnes_orders_in_tonnes_and_request_lines_stay_in_the_base_unit()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var steel = await Commercial.ActiveMaterialAsync(admin, "Thép tấm", "KG");
        var tan = (await Commercial.CatalogAsync(admin)).Uoms.Single(u => u.UomCode == "TAN");
        var (s, portal) = await Commercial.SupplierAsync(f, admin, "NCC thép báo giá tấn");

        // before V070 the order line took the base unit (kg) with the price per tonne: 3 kg at 16 000 000
        var rfq = await admin.OkAsync(admin.PostAsync<Conbase.Application.Rfqs.RfqDetail>("/api/rfqs", new
        {
            projectId = project.Id, title = "Thép tấm theo tấn", rfqType = "MATERIAL", deadlineAt = DateTime.UtcNow.AddDays(3), currencyCode = "VND",
            lines = new[] { new { materialId = steel.Id, quantity = 3m, uomId = tan.Id } },
        }));
        var award = await Procurement.AwardAsync(admin, director, rfq, s.PartnerId, portal, 16_000_000m);
        var po = await admin.OkAsync(admin.PostAsync<PoDetail>($"/api/purchase-orders/from-award/{award.Id}", new { }));
        var pl = po.Lines.Single();
        Assert.Equal(("TAN", 3m, 16_000_000m, 1000m, 48_000_000m), (pl.UomCode, pl.Quantity, pl.UnitPrice, pl.BaseFactor!.Value, po.SubtotalAmount));

        // a request counts in kg: an RFQ line linked to it must stay in kg
        var pr = await admin.OkAsync(admin.PostAsync<PrDetail>("/api/purchase-requests", new
        {
            projectId = project.Id, requiredDate = "2027-01-15", purpose = "Thép tấm",
            lines = new[] { new { materialId = steel.Id, quantity = 3_000m, estimatedUnitPrice = 16_000m } },
        }));
        pr = await admin.OkAsync(admin.PostAsync<PrDetail>($"/api/purchase-requests/{pr.Id}/submit", null));
        await Commercial.ApproveAsync(director, pr.WorkflowInstanceId!.Value);
        var fromPr = await admin.OkAsync(admin.PostAsync<Conbase.Application.Rfqs.RfqDetail>($"/api/purchase-requests/{pr.Id}/rfq", new
        {
            title = "Thép tấm theo đề nghị", deadlineAt = DateTime.UtcNow.AddDays(3), currencyCode = "VND",
        }));
        var l = fromPr.Lines.Single();
        var mixed = await admin.PutAsync<Conbase.Application.Rfqs.RfqDetail>($"/api/rfqs/{fromPr.Id}", new
        {
            projectId = project.Id, title = fromPr.Title, rfqType = "MATERIAL", deadlineAt = DateTime.UtcNow.AddDays(3), currencyCode = "VND", rowVersion = fromPr.RowVersion,
            purchaseRequestId = pr.Id, lines = new[] { new { materialId = steel.Id, quantity = 3m, uomId = tan.Id, prLineId = l.PrLineId } },
        });
        Assert.Equal(400, (int)mixed.Status);
        Assert.Contains("lines[0].uomId", mixed.Body);
    }
}

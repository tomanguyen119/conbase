using Conbase.Shared;
using Conbase.Application.Inventory;
using Conbase.Application.Materials;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// V071: materials managed by serial number (pumps, generators, formwork sets). Every unit received gets its own serial; issues, returns, transfers
/// and damage name the units that move, and each unit's place and history can be looked up.
/// </summary>
[Collection("api")]
public class StockSerialTests(ConbaseFactory f)
{
    private static async Task<MaterialDetail> SerialMaterialAsync(ApiClient admin, string name)
    {
        var cat = await Commercial.CategoryAsync(admin);
        var uom = (await Commercial.CatalogAsync(admin)).Uoms.Single(u => u.UomCode == "CAI");
        var m = await admin.OkAsync(admin.PostAsync<MaterialDetail>("/api/materials", new
        {
            materialName = name + " " + TestData.Unique("M"), categoryId = cat.Id, baseUomId = uom.Id, trackSerial = true,
        }));
        return await admin.OkAsync(admin.PostAsync<MaterialDetail>($"/api/materials/{m.Id}/status", new { status = "ACTIVE" }));
    }

    private static async Task<PagedResult<SerialItem>> SerialsAsync(ApiClient api, string query) =>
        await api.OkAsync(api.GetAsync<PagedResult<SerialItem>>("/api/inventory/serials?" + query));

    [Fact]
    public async Task Units_are_received_issued_returned_and_moved_by_serial()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var pump = await SerialMaterialAsync(admin, "Máy bơm chìm");
        Assert.True(pump.TrackSerial);
        var central = await Ops.WarehouseAsync(admin, "CENTRAL", null, "Kho thiết bị");
        var site = await Ops.WarehouseAsync(admin, "SITE", project.Id, "Kho công trường");
        var p = TestData.Unique("SN");
        string[] sns = [p + "-1", p + "-2", p + "-3"];

        // a receipt needs one serial per unit, a whole number of units, and serials that are new
        var noSerial = await admin.PostAsync<StockDocDetail>("/api/stock-documents", new
        {
            docType = "RECEIPT", warehouseId = central.Id, reason = "Tồn đầu kỳ", lines = new[] { new { materialId = pump.Id, quantity = 3m, unitCost = 5_000_000m } },
        });
        Assert.Equal("VALIDATION_ERROR", noSerial.Error!.Code);
        Assert.True(noSerial.Error!.Details!.ContainsKey("lines[0].serialNos"));
        var wrongCount = await admin.PostAsync<StockDocDetail>("/api/stock-documents", new
        {
            docType = "RECEIPT", warehouseId = central.Id, reason = "Tồn đầu kỳ",
            lines = new[] { new { materialId = pump.Id, quantity = 3m, unitCost = 5_000_000m, serialNos = new[] { sns[0], sns[1] } } },
        });
        Assert.True(wrongCount.Error!.Details!.ContainsKey("lines[0].serialNos"));
        var repeated = await admin.PostAsync<StockDocDetail>("/api/stock-documents", new
        {
            docType = "RECEIPT", warehouseId = central.Id, reason = "Tồn đầu kỳ",
            lines = new[] { new { materialId = pump.Id, quantity = 2m, unitCost = 5_000_000m, serialNos = new[] { sns[0], sns[0].ToLowerInvariant() } } },
        });
        Assert.True(repeated.Error!.Details!.ContainsKey("lines[0].serialNos"));

        var receipt = await Ops.DocAsync(admin, new
        {
            docType = "RECEIPT", warehouseId = central.Id, reason = "Tồn đầu kỳ",
            lines = new[] { new { materialId = pump.Id, quantity = 3m, unitCost = 5_000_000m, serialNos = sns } },
        });
        Assert.Equal(sns, receipt.Lines.Single().SerialNos);
        var inStock = await SerialsAsync(admin, $"materialId={pump.Id}");
        Assert.Equal(3, inStock.Items.Count(s => s.Status == "IN_STOCK" && s.WarehouseId == central.Id));

        // the same serial cannot be received twice
        var again = await admin.PostAsync<StockDocDetail>("/api/stock-documents", new
        {
            docType = "RECEIPT", warehouseId = central.Id, reason = "Nhập trùng",
            lines = new[] { new { materialId = pump.Id, quantity = 1m, unitCost = 5_000_000m, serialNos = new[] { sns[1] } } },
        });
        Assert.Equal("SERIAL_STATE", again.Error!.Code);
        // a material without serials does not take them
        var plain = await Commercial.ActiveMaterialAsync(admin, "Cát vàng", "M3");
        var stray = await admin.PostAsync<StockDocDetail>("/api/stock-documents", new
        {
            docType = "RECEIPT", warehouseId = central.Id, reason = "Tồn đầu kỳ",
            lines = new[] { new { materialId = plain.Id, quantity = 1m, unitCost = 100_000m, serialNos = new[] { "X1" } } },
        });
        Assert.True(stray.Error!.Details!.ContainsKey("lines[0].serialNos"));

        // transfer two units to the site; the generated transfer-in carries them
        var transfer = await Ops.DocAsync(admin, new
        {
            docType = "TRANSFER_OUT", warehouseId = central.Id, counterWarehouseId = site.Id,
            lines = new[] { new { materialId = pump.Id, quantity = 2m, serialNos = new[] { sns[0], sns[1] } } },
        });
        var pair = await admin.OkAsync(admin.GetAsync<StockDocDetail>($"/api/stock-documents/{transfer.TransferPairId}"));
        Assert.Equal(new[] { sns[0], sns[1] }, pair.Lines.Single().SerialNos);
        var atSite = await SerialsAsync(admin, $"warehouseId={site.Id}");
        Assert.Equal(new[] { sns[0], sns[1] }, atSite.Items.Select(s => s.SerialNo).OrderBy(s => s));

        // a unit that is not in this warehouse cannot leave it
        var elsewhere = await admin.PostAsync<StockDocDetail>("/api/stock-documents", new
        {
            docType = "ISSUE", warehouseId = site.Id, lines = new[] { new { materialId = pump.Id, quantity = 1m, serialNos = new[] { sns[2] } } },
        });
        Assert.Equal("SERIAL_STATE", elsewhere.Error!.Code);
        // units with serials in stock cannot leave without naming them
        var unnamed = await admin.PostAsync<StockDocDetail>("/api/stock-documents", new
        {
            docType = "ISSUE", warehouseId = site.Id, lines = new[] { new { materialId = pump.Id, quantity = 1m } },
        });
        Assert.Equal("SERIAL_REQUIRED", unnamed.Error!.Code);

        // issue one unit to the project, then return it from site
        var issue = await Ops.DocAsync(admin, new
        {
            docType = "ISSUE", warehouseId = site.Id, lines = new[] { new { materialId = pump.Id, quantity = 1m, serialNos = new[] { sns[0] } } },
        });
        var issued = (await SerialsAsync(admin, $"search={sns[0]}")).Items.Single();
        Assert.Equal(("ISSUED", (long?)null, (long?)project.Id, (long?)issue.Id), (issued.Status, issued.WarehouseId, issued.ProjectId, issued.LastDocumentId));
        // only units issued to the project can come back
        var notIssued = await admin.PostAsync<StockDocDetail>("/api/stock-documents", new
        {
            docType = "RETURN_FROM_SITE", warehouseId = site.Id, lines = new[] { new { materialId = pump.Id, quantity = 1m, serialNos = new[] { sns[1] } } },
        });
        Assert.Equal("SERIAL_STATE", notIssued.Error!.Code);
        await Ops.DocAsync(admin, new
        {
            docType = "RETURN_FROM_SITE", warehouseId = site.Id, lines = new[] { new { materialId = pump.Id, quantity = 1m, serialNos = new[] { sns[0] } } },
        });
        var back = (await SerialsAsync(admin, $"search={sns[0]}")).Items.Single();
        Assert.Equal(("IN_STOCK", (long?)site.Id), (back.Status, back.WarehouseId));

        // the unit's history: received, transferred out and in, issued, returned
        var history = await admin.OkAsync(admin.GetAsync<IReadOnlyList<SerialMove>>($"/api/inventory/serials/{back.Id}/history"));
        Assert.Equal(new[] { "RECEIPT", "TRANSFER_OUT", "TRANSFER_IN", "ISSUE", "RETURN_FROM_SITE" }, history.Select(h => h.DocType));

        // a damaged unit is written off by serial
        await Ops.DocAsync(admin, new
        {
            docType = "DAMAGE", warehouseId = central.Id, reason = "Cháy động cơ",
            lines = new[] { new { materialId = pump.Id, quantity = 1m, serialNos = new[] { sns[2] } } },
        });
        Assert.Equal("DAMAGED", (await SerialsAsync(admin, $"search={sns[2]}")).Items.Single().Status);
        Assert.Equal("VALIDATION_ERROR", (await admin.GetAsync<PagedResult<SerialItem>>("/api/inventory/serials?status=LOST")).Error!.Code);
    }

    [Fact]
    public async Task Stock_received_before_serials_still_issues_without_them()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        // the material was stocked before it became serial-managed
        var gen = await Commercial.ActiveMaterialAsync(admin, "Máy phát điện", "CAI");
        var site = await Ops.WarehouseAsync(admin, "SITE", project.Id, "Kho công trường");
        await Ops.DocAsync(admin, new
        {
            docType = "RECEIPT", warehouseId = site.Id, reason = "Tồn đầu kỳ", lines = new[] { new { materialId = gen.Id, quantity = 2m, unitCost = 30_000_000m } },
        });
        await admin.OkAsync(admin.PutAsync<MaterialDetail>($"/api/materials/{gen.Id}", new
        {
            materialName = gen.MaterialName, categoryId = gen.CategoryId, baseUomId = gen.BaseUomId, trackSerial = true, rowVersion = gen.RowVersion,
        }));
        var sn = TestData.Unique("GEN");
        await Ops.DocAsync(admin, new
        {
            docType = "RECEIPT", warehouseId = site.Id, reason = "Mua thêm",
            lines = new[] { new { materialId = gen.Id, quantity = 1m, unitCost = 30_000_000m, serialNos = new[] { sn } } },
        });

        // the two old units leave without serials; a third unnamed unit would be the serial-managed one
        await Ops.DocAsync(admin, new { docType = "ISSUE", warehouseId = site.Id, lines = new[] { new { materialId = gen.Id, quantity = 2m } } });
        var third = await admin.PostAsync<StockDocDetail>("/api/stock-documents", new
        {
            docType = "ISSUE", warehouseId = site.Id, lines = new[] { new { materialId = gen.Id, quantity = 1m } },
        });
        Assert.Equal("SERIAL_REQUIRED", third.Error!.Code);
        await Ops.DocAsync(admin, new { docType = "ISSUE", warehouseId = site.Id, lines = new[] { new { materialId = gen.Id, quantity = 1m, serialNos = new[] { sn } } } });
        Assert.Equal(0m, (await Ops.BalanceAsync(admin, site.Id, gen.Id))?.Quantity ?? 0m);
    }
}

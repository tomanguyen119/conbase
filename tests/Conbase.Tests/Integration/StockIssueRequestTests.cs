using System.Net;
using Dapper;
using Conbase.Application.Construction;
using Conbase.Application.Inventory;
using Conbase.Application.Rfqs;
using Conbase.Application.Purchasing;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// W2-04: đề nghị cấp vật tư từ kho (mở rộng phiếu yêu cầu vật tư): giữ chỗ tồn khi duyệt, xuất kho theo dòng đề nghị, đóng khi cấp đủ, nhả giữ chỗ khi
/// hủy / đóng, kế thừa WBS / BOQ, cảnh báo vượt định mức; và BUG-05 (chuyển kho hai chiều đồng thời không deadlock).
/// </summary>
[Collection("api")]
public class StockIssueRequestTests(ConbaseFactory f)
{
    private static Task<StockDocDetail> DraftAsync(ApiClient api, object body) => api.OkAsync(api.PostAsync<StockDocDetail>("/api/stock-documents", body));

    private static async Task<long> WbsAsync(ApiClient api, long projectId, string code, string name) =>
        (await api.OkAsync(api.PostAsync<ProjectProgress>($"/api/projects/{projectId}/wbs", new { wbsCode = code, wbsName = name, weight = 1m })))
        .Items.Single(i => i.WbsCode == code).Id;

    private static Task<ApiClient.Result<PrDetail>> TryRequestAsync(ApiClient api, long projectId, long warehouseId, long? wbsItemId, params object[] lines) =>
        api.PostAsync<PrDetail>("/api/purchase-requests", new
        {
            projectId, requestType = "STOCK_ISSUE", supplyWarehouseId = warehouseId, wbsItemId, purpose = "Cấp vật tư thi công", lines,
        });

    /// <summary>Stock-issue request written, submitted and approved by the director.</summary>
    private static async Task<PrDetail> ApprovedRequestAsync(ApiClient admin, ApiClient director, long projectId, long warehouseId, long? wbsItemId, params object[] lines)
    {
        var pr = await admin.OkAsync(TryRequestAsync(admin, projectId, warehouseId, wbsItemId, lines));
        pr = await admin.OkAsync(admin.PostAsync<PrDetail>($"/api/purchase-requests/{pr.Id}/submit", null));
        Assert.Equal("PENDING_APPROVAL", pr.Status);
        await Commercial.ApproveAsync(director, pr.WorkflowInstanceId!.Value);
        return await admin.OkAsync(admin.GetAsync<PrDetail>($"/api/purchase-requests/{pr.Id}"));
    }

    private static Task<PrDetail> GetAsync(ApiClient api, long id) => api.OkAsync(api.GetAsync<PrDetail>($"/api/purchase-requests/{id}"));

    private static async Task<decimal> ReservedAsync(ApiClient api, long warehouseId, long materialId) =>
        (await Ops.BalanceAsync(api, warehouseId, materialId))?.ReservedQuantity ?? 0m;

    private static Task<ApiClient.Result<StockDocDetail>> FromRequestAsync(ApiClient api, long prId, object? lines = null) =>
        api.PostAsync<StockDocDetail>($"/api/stock-documents/from-request/{prId}", new { lines });

    /// <summary>
    /// 1–3: the approved request reserves its stock at the supply warehouse; others can only take what is free; issues against the request use its
    /// reservation, never exceed the request line, inherit WBS / BOQ (cost lands on the request's WBS item) and close the request when complete.
    /// </summary>
    [Fact]
    public async Task Approved_request_reserves_stock_issues_against_its_lines_and_closes_when_complete()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var cement = await Commercial.ActiveMaterialAsync(admin, "Xi măng cấp phát", "BAO");
        var central = await Ops.WarehouseAsync(admin, "CENTRAL", null, "Kho tổng cấp phát");
        await Ops.DocAsync(admin, new { docType = "RECEIPT", warehouseId = central.Id, reason = "Tồn đầu kỳ", lines = new[] { new { materialId = cement.Id, quantity = 100m, unitCost = 90_000m } } });
        var wbs = await WbsAsync(admin, project.Id, "01", "Móng");

        var pr = await admin.OkAsync(TryRequestAsync(admin, project.Id, central.Id, wbs, new { materialId = cement.Id, quantity = 60m }));
        Assert.Equal(("STOCK_ISSUE", central.Id, wbs), (pr.RequestType, pr.SupplyWarehouseId, pr.WbsItemId));
        Assert.StartsWith("DNC-", pr.PrNo);
        Assert.Equal(0m, await ReservedAsync(admin, central.Id, cement.Id)); // a draft reserves nothing
        pr = await admin.OkAsync(admin.PostAsync<PrDetail>($"/api/purchase-requests/{pr.Id}/submit", null));
        Assert.Equal("PR_NOT_APPROVED", (await FromRequestAsync(admin, pr.Id)).Error?.Code);
        // a draft for someone else written while the stock was still free
        var early = await DraftAsync(admin, new { docType = "ISSUE", warehouseId = central.Id, projectId = project.Id, lines = new[] { new { materialId = cement.Id, quantity = 50m } } });
        await Commercial.ApproveAsync(director, pr.WorkflowInstanceId!.Value);
        pr = await GetAsync(admin, pr.Id);
        Assert.Equal("APPROVED", pr.Status);
        Assert.Equal(60m, pr.Lines.Single().StockReservedQuantity);
        Assert.Equal(60m, await ReservedAsync(admin, central.Id, cement.Id));

        // available for anyone else = 100 − 60 reserved: 50 refused (draft check), 40 fine
        Assert.Equal("STOCK_RESERVED", (await admin.PostAsync<StockDocDetail>("/api/stock-documents", new
        {
            docType = "ISSUE", warehouseId = central.Id, projectId = project.Id, lines = new[] { new { materialId = cement.Id, quantity = 50m } },
        })).Error?.Code);
        var transfer = await admin.PostAsync<StockDocDetail>("/api/stock-documents", new
        {
            docType = "TRANSFER_OUT", warehouseId = central.Id, counterWarehouseId = (await Ops.WarehouseAsync(admin, "CENTRAL", null, "Kho phụ")).Id,
            lines = new[] { new { materialId = cement.Id, quantity = 41m } },
        });
        Assert.Equal("STOCK_RESERVED", transfer.Error?.Code);
        // ... is refused when posted after the reservation took the stock (checked again under the warehouse lock)
        Assert.Equal("STOCK_RESERVED", (await admin.PostAsync<StockDocDetail>($"/api/stock-documents/{early.Id}/post", null)).Error?.Code);
        await admin.OkAsync(admin.PostAsync<StockDocDetail>($"/api/stock-documents/{early.Id}/cancel", new { reason = "Tồn đã giữ chỗ" }));
        await Ops.DocAsync(admin, new { docType = "ISSUE", warehouseId = central.Id, projectId = project.Id, lines = new[] { new { materialId = cement.Id, quantity = 40m } } });

        var lineId = pr.Lines.Single().Id;
        // partial issue against the request: WBS of the request, line linked, reservation and remaining go down
        var first = await admin.OkAsync(FromRequestAsync(admin, pr.Id, new[] { new { prLineId = lineId, quantity = 25m } }));
        Assert.Equal((wbs, pr.Id, (long?)lineId), (first.WbsItemId, first.PurchaseRequestId, first.Lines.Single().PrLineId));
        Assert.Equal(project.Id, first.ProjectId);
        Assert.Equal("ISSUE_EXCEEDS_REQUEST", (await FromRequestAsync(admin, pr.Id, new[] { new { prLineId = lineId, quantity = 61m } })).Error?.Code);
        await Ops.PostAsync(admin, first);
        pr = await GetAsync(admin, pr.Id);
        Assert.Equal(("APPROVED", 25m, 35m), (pr.Status, pr.Lines.Single().IssuedQuantity, pr.Lines.Single().StockReservedQuantity));
        Assert.Equal(35m, await ReservedAsync(admin, central.Id, cement.Id));
        Assert.Single(pr.StockIssues);

        // a hand-made issue naming the request may not take another warehouse nor a WBS item other than the request's
        var otherWbs = await WbsAsync(admin, project.Id, "02", "Thân");
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<StockDocDetail>("/api/stock-documents", new
        {
            docType = "ISSUE", warehouseId = central.Id, projectId = project.Id, wbsItemId = otherWbs, purchaseRequestId = pr.Id,
            lines = new[] { new { materialId = cement.Id, quantity = 1m, prLineId = lineId } },
        })).Status);

        // the rest (no lines given = everything still to issue) closes the request and frees the warehouse
        var rest = await admin.OkAsync(FromRequestAsync(admin, pr.Id));
        Assert.Equal(35m, rest.Lines.Single().Quantity);
        await Ops.PostAsync(admin, rest);
        pr = await GetAsync(admin, pr.Id);
        Assert.Equal(("CLOSED", 60m, 0m), (pr.Status, pr.Lines.Single().IssuedQuantity, pr.Lines.Single().StockReservedQuantity));
        Assert.Equal(0m, await ReservedAsync(admin, central.Id, cement.Id));
        Assert.Equal(0m, (await Ops.BalanceAsync(admin, central.Id, cement.Id))?.Quantity ?? 0m);
        Assert.Equal("PR_NOT_APPROVED", (await FromRequestAsync(admin, pr.Id)).Error?.Code);

        // cost of the issues against the request sits on the request's WBS item
        await using var db = f.OpenDb();
        var onWbs = await db.ExecuteScalarAsync<decimal>("""
            SELECT ISNULL(SUM(l.Amount), 0) FROM fin.ProjectLedger l JOIN inv.StockDocument d ON d.Id = l.SourceId
            WHERE l.SourceType = N'STOCK' AND d.PurchaseRequestId = @prId AND l.WbsItemId = @wbs AND l.Stage = N'INCURRED'
            """, new { prId = pr.Id, wbs });
        Assert.Equal(60m * 90_000m, onWbs);
        Assert.True((await admin.OkAsync(admin.GetAsync<StockReconciliation>("/api/inventory/reconciliation"))).Reconciled);
    }

    /// <summary>1 + Q3: available = on hand − QC hold − reserved; approval reserves only what is free; the request's own issue uses its reservation.</summary>
    [Fact]
    public async Task Reservation_takes_only_free_stock_net_of_qc_hold_and_others_cannot_take_it()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var steel = await Commercial.ActiveMaterialAsync(admin, "Thép cấp phát QC");
        var (supplier, _) = await Commercial.SupplierAsync(f, admin, "NCC thép cấp phát");
        var po = await Ops.ApprovedPoAsync(admin, director, project.Id, supplier.PartnerId, steel.Id, 50m, 15_000m);
        var site = await Ops.WarehouseAsync(admin, "SITE", project.Id, "Kho CT cấp phát QC");
        var receipt = await Ops.PostAsync(admin, await admin.OkAsync(admin.PostAsync<StockDocDetail>($"/api/stock-documents/from-po/{po.Id}", new { warehouseId = site.Id })));
        await Ops.DocAsync(admin, new { docType = "RECEIPT", warehouseId = site.Id, reason = "Tồn đầu kỳ", lines = new[] { new { materialId = steel.Id, quantity = 30m, unitCost = 15_000m } } });
        var insp = await admin.OkAsync(admin.PostAsync<InspectionDto>($"/api/projects/{project.Id}/inspections",
            new { inspectionType = "MATERIAL_INCOMING", stockDocumentId = receipt.Id }));
        await admin.OkAsync(admin.PostAsync<InspectionDto>($"/api/inspections/{insp.Id}/complete", new { result = "FAIL", findings = "Sai mác thép" }));
        Assert.Equal((80m, 50m), ((await Ops.BalanceAsync(admin, site.Id, steel.Id))!.Quantity, (await Ops.BalanceAsync(admin, site.Id, steel.Id))!.QcHoldQuantity));

        // 40 requested, only 80 − 50 held = 30 free: 30 reserved
        var pr = await ApprovedRequestAsync(admin, director, project.Id, site.Id, null, new { materialId = steel.Id, quantity = 40m });
        Assert.Equal(30m, pr.Lines.Single().StockReservedQuantity);
        Assert.Equal(30m, await ReservedAsync(admin, site.Id, steel.Id));
        // nothing is left for an issue that does not name the request (posting re-checks under lock)
        var other = await admin.PostAsync<StockDocDetail>("/api/stock-documents", new
        {
            docType = "ISSUE", warehouseId = site.Id, lines = new[] { new { materialId = steel.Id, quantity = 1m } },
        });
        Assert.Equal("STOCK_RESERVED", other.Error?.Code);
        // the request takes its 30; the 10 not covered cannot come from failed stock
        Assert.Equal("QC_HOLD", (await FromRequestAsync(admin, pr.Id)).Error?.Code); // all 40 still to issue
        await Ops.PostAsync(admin, await admin.OkAsync(FromRequestAsync(admin, pr.Id, new[] { new { prLineId = pr.Lines.Single().Id, quantity = 30m } })));
        pr = await GetAsync(admin, pr.Id);
        Assert.Equal(("APPROVED", 30m, 0m), (pr.Status, pr.Lines.Single().IssuedQuantity, pr.Lines.Single().StockReservedQuantity));
        Assert.Equal(0m, await ReservedAsync(admin, site.Id, steel.Id));
        // closing by hand stops it (10 never issued)
        pr = await admin.OkAsync(admin.PostAsync<PrDetail>($"/api/purchase-requests/{pr.Id}/close", null));
        Assert.Equal("CLOSED", pr.Status);
    }

    /// <summary>2: cancel / close release the reservation; a draft issue of a closed request cannot be posted; purchasing flows refuse a stock-issue request.</summary>
    [Fact]
    public async Task Cancel_and_close_release_the_reservation_and_purchasing_refuses_stock_issue_requests()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var sand = await Commercial.ActiveMaterialAsync(admin, "Cát cấp phát", "M3");
        var (supplier, _) = await Commercial.SupplierAsync(f, admin, "NCC cát cấp phát");
        var central = await Ops.WarehouseAsync(admin, "CENTRAL", null, "Kho tổng hủy giữ chỗ");
        await Ops.DocAsync(admin, new { docType = "RECEIPT", warehouseId = central.Id, reason = "Tồn đầu kỳ", lines = new[] { new { materialId = sand.Id, quantity = 50m, unitCost = 300_000m } } });

        var a = await ApprovedRequestAsync(admin, director, project.Id, central.Id, null, new { materialId = sand.Id, quantity = 20m });
        Assert.Equal(20m, await ReservedAsync(admin, central.Id, sand.Id));
        // not a purchase: no RFQ, no order
        Assert.Equal("PR_STOCK_ISSUE", (await admin.PostAsync<RfqDetail>($"/api/purchase-requests/{a.Id}/rfq", new
        {
            title = "Báo giá", deadlineAt = DateTime.UtcNow.AddDays(3), currencyCode = "VND", deliveryLocation = (string?)null, terms = (string?)null, lineIds = (long[]?)null,
        })).Error?.Code);
        Assert.Equal("PR_STOCK_ISSUE", (await admin.PostAsync<PoDetail>($"/api/purchase-orders/from-request/{a.Id}", new
        {
            supplierPartnerId = supplier.PartnerId, currencyCode = "VND", vatRate = 10m,
        })).Error?.Code);
        Assert.Equal("PR_STOCK_ISSUE", (await admin.PostAsync<PoDetail>("/api/purchase-orders", new
        {
            projectId = project.Id, supplierPartnerId = supplier.PartnerId, currencyCode = "VND",
            lines = new[] { new { materialId = sand.Id, quantity = 5m, unitPrice = 300_000m, vatRate = 10m, prLineId = a.Lines.Single().Id } },
        })).Error?.Code);
        // cancel with nothing issued: reservation back
        a = await admin.OkAsync(admin.PostAsync<PrDetail>($"/api/purchase-requests/{a.Id}/cancel", new { reason = "Đổi biện pháp thi công" }));
        Assert.Equal(("CANCELLED", 0m), (a.Status, a.Lines.Single().StockReservedQuantity));
        Assert.Equal(0m, await ReservedAsync(admin, central.Id, sand.Id));

        // partly issued: cancel refused, close releases the rest; the draft written before closing cannot be posted
        var b = await ApprovedRequestAsync(admin, director, project.Id, central.Id, null, new { materialId = sand.Id, quantity = 30m });
        Assert.Equal(30m, await ReservedAsync(admin, central.Id, sand.Id));
        await Ops.PostAsync(admin, await admin.OkAsync(FromRequestAsync(admin, b.Id, new[] { new { prLineId = b.Lines.Single().Id, quantity = 10m } })));
        var pending = await admin.OkAsync(FromRequestAsync(admin, b.Id, new[] { new { prLineId = b.Lines.Single().Id, quantity = 5m } }));
        Assert.Equal("PR_PARTLY_ISSUED", (await admin.PostAsync<PrDetail>($"/api/purchase-requests/{b.Id}/cancel", new { reason = "Thôi" })).Error?.Code);
        Assert.Equal(20m, await ReservedAsync(admin, central.Id, sand.Id));
        b = await admin.OkAsync(admin.PostAsync<PrDetail>($"/api/purchase-requests/{b.Id}/close", null));
        Assert.Equal(("CLOSED", 10m, 0m), (b.Status, b.Lines.Single().IssuedQuantity, b.Lines.Single().StockReservedQuantity));
        Assert.Equal(0m, await ReservedAsync(admin, central.Id, sand.Id));
        Assert.Equal("PR_NOT_APPROVED", (await admin.PostAsync<StockDocDetail>($"/api/stock-documents/{pending.Id}/post", null)).Error?.Code);
        // the 40 left are free again for anyone
        await Ops.DocAsync(admin, new { docType = "ISSUE", warehouseId = central.Id, projectId = project.Id, lines = new[] { new { materialId = sand.Id, quantity = 40m } } });

        // a site warehouse supplies only its own project; a purchase request names no supply warehouse
        var otherProject = await Fin.ActiveProjectAsync(f, admin, director);
        var site = await Ops.WarehouseAsync(admin, "SITE", otherProject.Id, "Kho CT dự án khác");
        Assert.Equal(HttpStatusCode.BadRequest, (await TryRequestAsync(admin, project.Id, site.Id, null, new { materialId = sand.Id, quantity = 1m })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<PrDetail>("/api/purchase-requests", new
        {
            projectId = project.Id, supplyWarehouseId = central.Id, lines = new[] { new { materialId = sand.Id, quantity = 1m } },
        })).Status);
        // the request list can be filtered by type
        var list = await admin.OkAsync(admin.GetAsync<PagedResult<PrListItem>>($"/api/purchase-requests?projectId={project.Id}&requestType=STOCK_ISSUE"));
        Assert.Equal(2, list.Items.Count);
        Assert.All(list.Items, i => Assert.Equal("STOCK_ISSUE", i.RequestType));
    }

    /// <summary>2 (concurrency): two issues of the whole remaining quantity of one request line posted together – one goes through, never more than requested.</summary>
    [Fact]
    public async Task Two_parallel_issues_of_one_request_line_never_exceed_it()
    {
        var admin = await f.LoginAsync();
        var other = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var brick = await Commercial.ActiveMaterialAsync(admin, "Gạch cấp phát song song", "VIEN");
        var central = await Ops.WarehouseAsync(admin, "CENTRAL", null, "Kho tổng song song đề nghị");
        await Ops.DocAsync(admin, new { docType = "RECEIPT", warehouseId = central.Id, reason = "Tồn đầu kỳ", lines = new[] { new { materialId = brick.Id, quantity = 1000m, unitCost = 1_500m } } });
        for (var round = 0; round < 3; round++)
        {
            var pr = await ApprovedRequestAsync(admin, director, project.Id, central.Id, null, new { materialId = brick.Id, quantity = 100m });
            var x = await admin.OkAsync(FromRequestAsync(admin, pr.Id));
            var y = await other.OkAsync(FromRequestAsync(other, pr.Id));
            var results = await Task.WhenAll(
                admin.PostAsync<StockDocDetail>($"/api/stock-documents/{x.Id}/post", null),
                other.PostAsync<StockDocDetail>($"/api/stock-documents/{y.Id}/post", null));
            Assert.Single(results, r => r.Status == HttpStatusCode.OK);
            var failed = Assert.Single(results, r => r.Status != HttpStatusCode.OK);
            Assert.Contains(failed.Error?.Code, new[] { "ISSUE_EXCEEDS_REQUEST", "PR_NOT_APPROVED" });
            pr = await GetAsync(admin, pr.Id);
            Assert.Equal(("CLOSED", 100m, 0m), (pr.Status, pr.Lines.Single().IssuedQuantity, pr.Lines.Single().StockReservedQuantity));
            Assert.Equal(0m, await ReservedAsync(admin, central.Id, brick.Id));
            Assert.Equal(1000m - 100m * (round + 1), (await Ops.BalanceAsync(admin, central.Id, brick.Id))!.Quantity);
        }
    }

    /// <summary>3–4: BOQ item must sit under the request's WBS item; the BOQ norm (est.BoqItemResource, same base unit) × quantity is a warning, not a block.</summary>
    [Fact]
    public async Task Norm_of_the_boq_item_warns_when_issued_plus_requested_exceeds_it()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var cement = await Commercial.ActiveMaterialAsync(admin, "Xi măng định mức", "BAO");
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var item = boq.Items.Single(i => i.ItemNo == "A.1"); // 100 m3 concrete
        var wbs = await WbsAsync(admin, project.Id, "01", "Móng");
        var otherWbs = await WbsAsync(admin, project.Id, "02", "Thân");
        await using (var db = f.OpenDb())
        {
            // norm: 0.3 bag of cement per m3 (in the material's base unit) – typed by the estimator, not by the system
            await db.ExecuteAsync("""
                DECLARE @t bigint = (SELECT TenantId FROM est.BoqItem WHERE Id = @itemId);
                DECLARE @uom bigint = (SELECT BaseUomId FROM mat.Material WHERE Id = @materialId);
                INSERT est.Resource(TenantId, ResourceCode, ResourceName, ResourceType, UomText, UomId, MaterialId, SearchKey)
                VALUES (@t, @code, N'Xi măng định mức', N'MATERIAL', N'BAO', @uom, @materialId, @code);
                INSERT est.BoqItemResource(TenantId, BoqItemId, ResourceId, ComponentType, ResourceCode, ResourceName, UomText, NormConsumption, Consumption, UnitPrice, PriceMode, ManualReason)
                VALUES (@t, @itemId, SCOPE_IDENTITY(), N'MATERIAL', @code, N'Xi măng định mức', N'BAO', 0.3, 0.3, 90000, N'MANUAL', N'Test');
                UPDATE est.BoqItem SET WbsItemId = @wbs WHERE Id = @itemId;
                """, new { itemId = item.Id, materialId = cement.Id, code = TestData.Unique("XMDM"), wbs });
        }
        var central = await Ops.WarehouseAsync(admin, "CENTRAL", null, "Kho tổng định mức");
        await Ops.DocAsync(admin, new { docType = "RECEIPT", warehouseId = central.Id, reason = "Tồn đầu kỳ", lines = new[] { new { materialId = cement.Id, quantity = 100m, unitCost = 90_000m } } });

        // the BOQ item belongs to WBS 01: a request for WBS 02 cannot name it
        Assert.Equal(HttpStatusCode.BadRequest, (await TryRequestAsync(admin, project.Id, central.Id, otherWbs, new { materialId = cement.Id, quantity = 5m, boqItemId = item.Id })).Status);

        // within the norm (30 bags): no warning; issued 25 against BOQ A.1 (inherited by the issue line)
        var first = await ApprovedRequestAsync(admin, director, project.Id, central.Id, wbs, new { materialId = cement.Id, quantity = 25m, boqItemId = item.Id });
        Assert.Empty(first.NormWarnings);
        var doc = await Ops.PostAsync(admin, await admin.OkAsync(FromRequestAsync(admin, first.Id)));
        Assert.Equal(item.Id, doc.Lines.Single().BoqItemId);

        // 25 issued + 10 more requested = 35 > 30: warned, still allowed to submit and approve
        var second = await admin.OkAsync(TryRequestAsync(admin, project.Id, central.Id, wbs, new { materialId = cement.Id, quantity = 10m, boqItemId = item.Id }));
        var w = Assert.Single(second.NormWarnings);
        Assert.Equal((30m, 25m, 10m, 5m), (w.NormQuantity, w.IssuedQuantity, w.RequestedQuantity, w.ExcessQuantity));
        second = await admin.OkAsync(admin.PostAsync<PrDetail>($"/api/purchase-requests/{second.Id}/submit", null));
        await Commercial.ApproveAsync(director, second.WorkflowInstanceId!.Value);
        Assert.Equal("APPROVED", (await GetAsync(admin, second.Id)).Status);

        // a line without a norm (no BOQ item) gives no warning
        var free = await admin.OkAsync(TryRequestAsync(admin, project.Id, central.Id, wbs, new { materialId = cement.Id, quantity = 50m }));
        Assert.Empty(free.NormWarnings);
    }

    /// <summary>BUG-05: A→B and B→A posted at the same time both go through (warehouses are locked in Id order, no SQL deadlock / 503).</summary>
    [Fact]
    public async Task Two_way_transfers_posted_together_do_not_deadlock()
    {
        var admin = await f.LoginAsync();
        var other = await f.LoginAsync();
        var mats = new List<long>();
        for (var i = 0; i < 4; i++) mats.Add((await Commercial.ActiveMaterialAsync(admin, $"Thép chuyển hai chiều {i}", "KG")).Id);
        var a = await Ops.WarehouseAsync(admin, "CENTRAL", null, "Kho A hai chiều");
        var b = await Ops.WarehouseAsync(admin, "CENTRAL", null, "Kho B hai chiều");
        foreach (var w in new[] { a, b })
            await Ops.DocAsync(admin, new { docType = "RECEIPT", warehouseId = w.Id, reason = "Tồn đầu kỳ", lines = mats.Select(m => new { materialId = m, quantity = 1000m, unitCost = 10_000m }).ToArray() });

        for (var round = 0; round < 8; round++)
        {
            var ab = await DraftAsync(admin, new { docType = "TRANSFER_OUT", warehouseId = a.Id, counterWarehouseId = b.Id, lines = mats.Select(m => new { materialId = m, quantity = 1m }).ToArray() });
            var ba = await DraftAsync(other, new { docType = "TRANSFER_OUT", warehouseId = b.Id, counterWarehouseId = a.Id, lines = mats.Select(m => new { materialId = m, quantity = 1m }).ToArray() });
            var results = await Task.WhenAll(
                admin.PostAsync<StockDocDetail>($"/api/stock-documents/{ab.Id}/post", null),
                other.PostAsync<StockDocDetail>($"/api/stock-documents/{ba.Id}/post", null));
            Assert.All(results, r => Assert.True(r.Status == HttpStatusCode.OK, $"vòng {round}: {r.Status} {r.Error?.Code}"));
        }
        foreach (var m in mats)
        {
            Assert.Equal(1000m, (await Ops.BalanceAsync(admin, a.Id, m))!.Quantity);
            Assert.Equal(1000m, (await Ops.BalanceAsync(admin, b.Id, m))!.Quantity);
        }
        Assert.True((await admin.OkAsync(admin.GetAsync<StockReconciliation>("/api/inventory/reconciliation"))).Reconciled);
    }

    /// <summary>
    /// BAD-023 (W2b-B): a partial reservation is not topped up when goods come in; the requester of an approved stock-issue request with an unreserved
    /// shortfall is told (notification) once per document receiving the material into the supply warehouse – not for other warehouses.
    /// </summary>
    [Fact]
    public async Task BAD023_partial_reservation_is_not_topped_up_and_the_requester_is_told_once_per_receipt()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var cement = await Commercial.ActiveMaterialAsync(admin, "Xi măng giữ chỗ thiếu", "BAO");
        var sand = await Commercial.ActiveMaterialAsync(admin, "Cát không đề nghị", "M3");
        var central = await Ops.WarehouseAsync(admin, "CENTRAL", null, "Kho tổng giữ chỗ thiếu");
        var other = await Ops.WarehouseAsync(admin, "CENTRAL", null, "Kho khác giữ chỗ thiếu");
        await Ops.DocAsync(admin, new { docType = "RECEIPT", warehouseId = central.Id, reason = "Tồn đầu kỳ", lines = new[] { new { materialId = cement.Id, quantity = 40m, unitCost = 90_000m } } });
        var pr = await ApprovedRequestAsync(admin, director, project.Id, central.Id, null, new { materialId = cement.Id, quantity = 60m });
        Assert.Equal(40m, pr.Lines.Single().StockReservedQuantity); // 20 short

        await using var db = f.OpenDb();
        var requester = await db.ExecuteScalarAsync<long>("SELECT RequestedBy FROM pur.PurchaseRequest WHERE Id = @id", new { id = pr.Id });
        async Task<List<(long UserId, string Title, string Body)>> NoticesAsync() =>
            (await db.QueryAsync<(long, string, string)>("""
                SELECT UserId, Title, Body FROM core.Notification WHERE EntityName = N'pur.PurchaseRequest' AND EntityId = @id AND DedupKey LIKE N'PR_SHORTFALL:%'
                ORDER BY Id
                """, new { id = pr.Id })).ToList();

        // goods into another warehouse, or another material into the supply warehouse: nobody is told
        await Ops.DocAsync(admin, new { docType = "RECEIPT", warehouseId = other.Id, reason = "Nhập kho khác", lines = new[] { new { materialId = cement.Id, quantity = 30m, unitCost = 90_000m } } });
        await Ops.DocAsync(admin, new { docType = "RECEIPT", warehouseId = central.Id, reason = "Nhập cát", lines = new[] { new { materialId = sand.Id, quantity = 5m, unitCost = 200_000m } } });
        Assert.Empty(await NoticesAsync());

        // cement comes into the supply warehouse: the reservation is not topped up, the requester is told once
        var receipt = await Ops.DocAsync(admin, new { docType = "RECEIPT", warehouseId = central.Id, reason = "Nhập bổ sung", lines = new[] { new { materialId = cement.Id, quantity = 30m, unitCost = 90_000m } } });
        pr = await GetAsync(admin, pr.Id);
        Assert.Equal(40m, pr.Lines.Single().StockReservedQuantity);
        Assert.Equal(40m, await ReservedAsync(admin, central.Id, cement.Id));
        var notice = Assert.Single(await NoticesAsync());
        Assert.Equal(requester, notice.UserId);
        Assert.Contains(pr.PrNo, notice.Title);
        Assert.Contains(receipt.DocNo, notice.Body);
        Assert.Contains("20", notice.Body); // the unreserved shortfall

        // a second receipt is a second notice (one per receipt)
        await Ops.DocAsync(admin, new { docType = "RECEIPT", warehouseId = central.Id, reason = "Nhập thêm", lines = new[] { new { materialId = cement.Id, quantity = 5m, unitCost = 90_000m } } });
        Assert.Equal(2, (await NoticesAsync()).Count);
        Assert.Equal(40m, (await GetAsync(admin, pr.Id)).Lines.Single().StockReservedQuantity);
    }
}

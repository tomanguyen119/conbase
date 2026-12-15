using System.Net;
using Conbase.Application.Contracts;
using Conbase.Application.Inventory;
using Conbase.Application.Purchasing;
using Conbase.Application.Rfqs;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>Procurement phase: framework contracts (price lists), delivery warehouse + storekeeper notice, purchase plan with buyer assignment.</summary>
[Collection("api")]
public class PurchasingPlanTests(ConbaseFactory f)
{
    private static async Task<PrDetail> ApprovedPrAsync(ApiClient api, ApiClient director, long projectId, params (long MaterialId, decimal Qty)[] lines)
    {
        var pr = await api.OkAsync(api.PostAsync<PrDetail>("/api/purchase-requests", new
        {
            projectId, purpose = "Vật tư thi công", lines = lines.Select(l => new { materialId = l.MaterialId, quantity = l.Qty, estimatedUnitPrice = 90_000m }).ToArray(),
        }));
        pr = await api.OkAsync(api.PostAsync<PrDetail>($"/api/purchase-requests/{pr.Id}/submit", null));
        await Commercial.ApproveAsync(director, pr.WorkflowInstanceId!.Value);
        return await api.OkAsync(api.GetAsync<PrDetail>($"/api/purchase-requests/{pr.Id}"));
    }

    private async Task<int> NotificationsAsync(long userId, string entity, long entityId)
    {
        await using var db = f.OpenDb();
        return await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.Notification WHERE UserId = @userId AND EntityName = @entity AND EntityId = @entityId",
            new { userId, entity, entityId });
    }

    [Fact]
    public async Task Framework_contract_prices_and_caps_orders_commits_only_through_orders_and_the_storekeeper_is_told_to_receive()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var cement = await Commercial.ActiveMaterialAsync(admin, "Xi măng PCB40", "BAO");
        var sand = await Commercial.ActiveMaterialAsync(admin, "Cát vàng", "M3");
        var (s, _) = await Commercial.SupplierAsync(f, admin, "NCC Xi măng nguyên tắc");
        var keeperUser = await TestData.CreateUserAsync(f, admin, "thukho", [("WAREHOUSE", "TENANT", null)]);
        var keeper = await f.LoginAsync(keeperUser.UserName, TestData.Password);
        var site = await admin.OkAsync(admin.PostAsync<WarehouseDetail>("/api/warehouses", new
        {
            warehouseName = "Kho công trình " + TestData.Unique("W"), warehouseType = "SITE", projectId = project.Id, keeperUserId = keeperUser.Id,
        }));

        // framework rules: supply only, no BOQ lines, a price list is required
        var bad = await admin.PostAsync<ContractDetail>("/api/contracts", new
        {
            contractType = "SUBCONTRACT", projectId = project.Id, partnerId = s.PartnerId, contractName = "x", currencyCode = "VND", originalValue = 0m, vatRate = 8m,
            advancePercent = 0m, retentionPercent = 0m, warrantyMonths = 0, pricingType = "UNIT_PRICE", isFramework = true,
            priceItems = new[] { new { materialId = cement.Id, unitPrice = 85_000m, vatRate = 8m } },
        });
        Assert.Equal(HttpStatusCode.BadRequest, bad.Status);
        var contract = await admin.OkAsync(admin.PostAsync<ContractDetail>("/api/contracts", new
        {
            contractType = "SUPPLY", projectId = project.Id, partnerId = s.PartnerId, contractName = "HĐ nguyên tắc xi măng 2027", signedDate = "2026-12-01",
            currencyCode = "VND", originalValue = 999_000_000m, vatRate = 8m, advancePercent = 0m, retentionPercent = 0m, warrantyMonths = 0, pricingType = "LUMP_SUM",
            isFramework = true, priceItems = new[] { new { materialId = cement.Id, unitPrice = 85_000m, vatRate = 8m, maxQuantity = 300m, note = "giao tại chân công trình" } },
        }));
        Assert.True(contract.IsFramework);
        Assert.Equal((0m, "UNIT_PRICE"), (contract.OriginalValue, contract.PricingType)); // value typed by the user is ignored: a price list has no value
        Assert.Equal(85_000m, Assert.Single(contract.PriceItems!).UnitPrice);
        contract = await admin.OkAsync(admin.PostAsync<ContractDetail>($"/api/contracts/{contract.Id}/submit", null));
        await Commercial.ApproveAsync(director, contract.WorkflowInstanceId!.Value);
        contract = await admin.OkAsync(admin.GetAsync<ContractDetail>($"/api/contracts/{contract.Id}"));
        Assert.Equal(("ACTIVE", 0m), (contract.Status, contract.LedgerCommitted)); // nothing committed by the contract itself
        Assert.Equal("FRAMEWORK_NO_VARIATION", (await admin.PostAsync<VariationDetail>($"/api/contracts/{contract.Id}/variations", new
        {
            title = "Tăng", variationType = "ADDITION", timeImpactDays = 0, lines = new[] { new { description = "x", quantity = 1m, unitPrice = 1m } },
        })).Error!.Code);
        var options = await admin.OkAsync(admin.GetAsync<List<FrameworkContractOption>>($"/api/purchase-orders/framework-contracts?supplierPartnerId={s.PartnerId}"));
        Assert.Equal(contract.Id, Assert.Single(options).Id);

        // a request for 200 cement + sand → the framework order takes the cement line only, at the contract price and VAT
        var pr = await ApprovedPrAsync(admin, director, project.Id, (cement.Id, 200m), (sand.Id, 10m));
        var po = await admin.OkAsync(admin.PostAsync<PoDetail>($"/api/purchase-orders/from-request/{pr.Id}", new
        {
            supplierPartnerId = s.PartnerId, currencyCode = "VND", vatRate = 10m, contractId = contract.Id, expectedDeliveryDate = DateOnly.FromDateTime(DateTime.Today.AddDays(3)),
        }));
        var line = Assert.Single(po.Lines);
        Assert.Equal((cement.Id, 200m, 85_000m, 8m), (line.MaterialId, line.Quantity, line.UnitPrice, line.VatRate));
        Assert.Equal((contract.Id, site.Id), (po.ContractId, po.DeliveryWarehouseId)); // the project's only site warehouse is the default

        // caps: max quantity of the price list (200 held by the draft + 150 > 300) and materials outside the list
        var over = await admin.PostAsync<PoDetail>("/api/purchase-orders", new
        {
            projectId = project.Id, supplierPartnerId = s.PartnerId, currencyCode = "VND", contractId = contract.Id,
            lines = new[] { new { materialId = cement.Id, quantity = 150m, unitPrice = 1m, vatRate = 0m } },
        });
        Assert.Equal("FRAMEWORK_QTY_EXCEEDED", over.Error!.Code);
        var unlisted = await admin.PostAsync<PoDetail>("/api/purchase-orders", new
        {
            projectId = project.Id, supplierPartnerId = s.PartnerId, currencyCode = "VND", contractId = contract.Id,
            lines = new[] { new { materialId = sand.Id, quantity = 1m, unitPrice = 1m, vatRate = 0m } },
        });
        Assert.Equal(HttpStatusCode.BadRequest, unlisted.Status);
        // editing the draft cannot move it to another contract or price
        var edited = await admin.OkAsync(admin.PutAsync<PoDetail>($"/api/purchase-orders/{po.Id}", new
        {
            projectId = project.Id, supplierPartnerId = s.PartnerId, currencyCode = "VND", contractId = contract.Id, deliveryWarehouseId = site.Id,
            rowVersion = po.RowVersion, lines = new[] { new { materialId = cement.Id, quantity = 100m, unitPrice = 1m, vatRate = 0m, prLineId = line.PrLineId } },
        }));
        Assert.Equal((100m, 85_000m, 8_500_000m), (edited.Lines.Single().Quantity, edited.Lines.Single().UnitPrice, edited.SubtotalAmount));

        // approval: the order is the commitment, the storekeeper is notified and sees it in the receiving inbox
        po = await admin.OkAsync(admin.PostAsync<PoDetail>($"/api/purchase-orders/{po.Id}/submit", null));
        await Commercial.ApproveAsync(director, po.WorkflowInstanceId!.Value);
        po = await admin.OkAsync(admin.GetAsync<PoDetail>($"/api/purchase-orders/{po.Id}"));
        Assert.Equal(po.SubtotalAmount, po.LedgerCommitted);
        Assert.Equal(1, await NotificationsAsync(keeperUser.Id, "pur.PurchaseOrder", po.Id));
        contract = await admin.OkAsync(admin.GetAsync<ContractDetail>($"/api/contracts/{contract.Id}"));
        Assert.Equal((0m, 8_500_000m, 100m), (contract.LedgerCommitted, contract.FrameworkOrdered, contract.PriceItems!.Single().OrderedQuantity));
        // acceptance / payment claims do not run on a framework contract (the orders are paid by invoice)
        Assert.Equal("FRAMEWORK_CONTRACT", (await admin.PostAsync<object>("/api/payment-claims/preview", new { contractId = contract.Id, acceptanceIds = Array.Empty<long>() })).Error?.Code);

        var inbox = await keeper.OkAsync(keeper.GetAsync<PagedResult<PendingReceiptItem>>("/api/stock-documents/pending-receipts?mine=true"));
        var pending = Assert.Single(inbox.Items, i => i.PoId == po.Id);
        Assert.Equal((1, 8_500_000m, site.Id), (pending.OpenLines, pending.OpenValue, pending.DeliveryWarehouseId));
        var receipt = await keeper.OkAsync(keeper.PostAsync<StockDocDetail>($"/api/stock-documents/from-po/{po.Id}", new { warehouseId = site.Id }));
        Assert.Equal(receipt.Id, (await keeper.OkAsync(keeper.GetAsync<PagedResult<PendingReceiptItem>>("/api/stock-documents/pending-receipts?mine=true")))
            .Items.Single(i => i.PoId == po.Id).DraftReceiptId);
        await keeper.OkAsync(keeper.PostAsync<StockDocDetail>($"/api/stock-documents/{receipt.Id}/post", null));
        inbox = await keeper.OkAsync(keeper.GetAsync<PagedResult<PendingReceiptItem>>("/api/stock-documents/pending-receipts?mine=true"));
        Assert.DoesNotContain(inbox.Items, i => i.PoId == po.Id);
    }

    [Fact]
    public async Task Purchase_plan_assigns_request_lines_to_buyers_notifies_them_and_tracks_progress_from_rfqs_and_orders()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var steel = await Commercial.ActiveMaterialAsync(admin, "Thép D16");
        var brick = await Commercial.ActiveMaterialAsync(admin, "Gạch đặc", "VIEN");
        var (s, _) = await Commercial.SupplierAsync(f, admin, "NCC Gạch");
        var b1 = await TestData.CreateUserAsync(f, admin, "muathep", [("PROCUREMENT", "TENANT", null)]);
        var b2 = await TestData.CreateUserAsync(f, admin, "muagach", [("PROCUREMENT", "TENANT", null)]);
        var buyer1 = await f.LoginAsync(b1.UserName, TestData.Password);
        var buyer2 = await f.LoginAsync(b2.UserName, TestData.Password);
        var viewer = await f.LoginAsync((await TestData.CreateUserAsync(f, admin, "xem", [("VIEWER", "TENANT", null)])).UserName, TestData.Password);

        // default buyer per material category → suggested on the candidates
        var rules = await admin.OkAsync(admin.PutAsync<List<BuyerRuleDto>>("/api/purchase-plans/buyer-rules", new { categoryId = steel.CategoryId, buyerUserId = b1.Id }));
        Assert.Contains(rules, r => r.CategoryId == steel.CategoryId && r.BuyerUserId == b1.Id);
        var pr = await ApprovedPrAsync(admin, director, project.Id, (steel.Id, 5_000m), (brick.Id, 20_000m));
        var steelLine = pr.Lines.Single(l => l.MaterialId == steel.Id);
        var brickLine = pr.Lines.Single(l => l.MaterialId == brick.Id);
        var candidates = await admin.OkAsync(admin.GetAsync<List<PurchasePlanCandidate>>($"/api/purchase-plans/candidates?projectId={project.Id}"));
        Assert.Equal(b1.Id, candidates.Single(c => c.PrLineId == steelLine.Id).SuggestedBuyerUserId);
        Assert.Null(candidates.Single(c => c.PrLineId == brickLine.Id).SuggestedBuyerUserId);

        var plan = await admin.OkAsync(admin.PostAsync<PurchasePlanDetail>("/api/purchase-plans", new
        {
            projectId = project.Id, title = "Mua vật tư phần thô",
            lines = new object[]
            {
                new { prLineId = steelLine.Id, buyerUserId = b1.Id, method = "RFQ", plannedDate = DateOnly.FromDateTime(DateTime.Today.AddDays(5)) },
                new { prLineId = brickLine.Id },
            },
        }));
        Assert.Equal(("DRAFT", 2), (plan.Status, plan.Lines.Count));
        Assert.All(plan.Lines, l => Assert.Equal("NOT_STARTED", l.Progress));
        Assert.Equal("PLAN_NOT_ASSIGNED", (await admin.PostAsync<PurchasePlanDetail>($"/api/purchase-plans/{plan.Id}/issue", null)).Error!.Code);
        // a request line belongs to one active plan only
        var dup = await admin.PostAsync<PurchasePlanDetail>("/api/purchase-plans", new { projectId = project.Id, lines = new[] { new { prLineId = steelLine.Id } } });
        Assert.Equal(HttpStatusCode.Conflict, dup.Status);
        Assert.DoesNotContain(await admin.OkAsync(admin.GetAsync<List<PurchasePlanCandidate>>($"/api/purchase-plans/candidates?projectId={project.Id}")),
            c => c.PrLineId == steelLine.Id);
        // FRAMEWORK needs an active framework contract
        var brickPlanLine = plan.Lines.Single(l => l.PrLineId == brickLine.Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync<PurchasePlanDetail>($"/api/purchase-plans/{plan.Id}/lines/{brickPlanLine.Id}",
            new { buyerUserId = b2.Id, method = "FRAMEWORK" })).Status);
        plan = await admin.OkAsync(admin.PutAsync<PurchasePlanDetail>($"/api/purchase-plans/{plan.Id}/lines/{brickPlanLine.Id}", new { buyerUserId = b2.Id, method = "DIRECT" }));

        // read-only roles see plans but cannot change or issue them
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync<PagedResult<PurchasePlanListItem>>("/api/purchase-plans")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync<PurchasePlanDetail>($"/api/purchase-plans/{plan.Id}/issue", null)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PutAsync<List<BuyerRuleDto>>("/api/purchase-plans/buyer-rules", new { categoryId = brick.CategoryId, buyerUserId = b2.Id })).Status);
        // buyer options: internal users only, names only, for purchasing managers
        var buyers = await admin.OkAsync(admin.GetAsync<List<BuyerOption>>("/api/purchase-plans/buyers?search=muagach"));
        Assert.Contains(buyers, b => b.Id == b2.Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync<List<BuyerOption>>("/api/purchase-plans/buyers")).Status);

        plan = await admin.OkAsync(admin.PostAsync<PurchasePlanDetail>($"/api/purchase-plans/{plan.Id}/issue", null));
        Assert.Equal("APPROVED", plan.Status);
        Assert.NotNull(plan.IssuedAt);
        Assert.Equal(1, await NotificationsAsync(b1.Id, "pur.PurchasePlan", plan.Id));
        Assert.Equal(1, await NotificationsAsync(b2.Id, "pur.PurchasePlan", plan.Id));

        // buyer 1 sees only their line and starts it with a quotation request
        var tasks1 = await buyer1.OkAsync(buyer1.GetAsync<PagedResult<MyPurchaseTask>>("/api/purchase-plans/my-tasks"));
        var t1 = Assert.Single(tasks1.Items, t => t.PlanId == plan.Id);
        Assert.Equal((steel.Id, "RFQ", "NOT_STARTED"), (t1.MaterialId, t1.Method, t1.Progress));
        await buyer1.OkAsync(buyer1.PostAsync<RfqDetail>($"/api/purchase-requests/{pr.Id}/rfq", new
        {
            title = "Báo giá thép", deadlineAt = DateTime.UtcNow.AddDays(7), currencyCode = "VND", lineIds = new[] { steelLine.Id },
        }));
        t1 = (await buyer1.OkAsync(buyer1.GetAsync<PagedResult<MyPurchaseTask>>("/api/purchase-plans/my-tasks"))).Items.Single(t => t.PlanId == plan.Id);
        Assert.Equal("IN_PROGRESS", t1.Progress);

        // buyer 2 orders the bricks directly; approval makes the line DONE and it leaves the open task list
        var po = await buyer2.OkAsync(buyer2.PostAsync<PoDetail>("/api/purchase-orders", new
        {
            projectId = project.Id, supplierPartnerId = s.PartnerId, currencyCode = "VND",
            lines = new[] { new { materialId = brick.Id, quantity = 20_000m, unitPrice = 1_200m, vatRate = 10m, prLineId = brickLine.Id } },
        }));
        po = await buyer2.OkAsync(buyer2.PostAsync<PoDetail>($"/api/purchase-orders/{po.Id}/submit", null));
        await Commercial.ApproveAsync(director, po.WorkflowInstanceId!.Value);
        Assert.DoesNotContain((await buyer2.OkAsync(buyer2.GetAsync<PagedResult<MyPurchaseTask>>("/api/purchase-plans/my-tasks"))).Items, t => t.PlanId == plan.Id);
        Assert.Contains((await buyer2.OkAsync(buyer2.GetAsync<PagedResult<MyPurchaseTask>>("/api/purchase-plans/my-tasks?openOnly=false"))).Items,
            t => t.PlanId == plan.Id && t.Progress == "DONE");
        plan = await admin.OkAsync(admin.GetAsync<PurchasePlanDetail>($"/api/purchase-plans/{plan.Id}"));
        Assert.Equal(("IN_PROGRESS", "DONE"), (plan.Lines.Single(l => l.PrLineId == steelLine.Id).Progress, plan.Lines.Single(l => l.PrLineId == brickLine.Id).Progress));
        var list = await admin.OkAsync(admin.GetAsync<PagedResult<PurchasePlanListItem>>($"/api/purchase-plans?projectId={project.Id}"));
        Assert.Equal((2, 2, 1), (list.Items.Single().Lines, list.Items.Single().Buyers, list.Items.Single().DoneLines));

        // cancelling frees the request lines for another plan; buyers are told
        plan = await admin.OkAsync(admin.PostAsync<PurchasePlanDetail>($"/api/purchase-plans/{plan.Id}/cancel", new { reason = "Đổi phân công" }));
        Assert.Equal("CANCELLED", plan.Status);
        Assert.Equal(2, await NotificationsAsync(b1.Id, "pur.PurchasePlan", plan.Id));
        Assert.Contains(await admin.OkAsync(admin.GetAsync<List<PurchasePlanCandidate>>($"/api/purchase-plans/candidates?projectId={project.Id}")),
            c => c.PrLineId == steelLine.Id);
    }
}

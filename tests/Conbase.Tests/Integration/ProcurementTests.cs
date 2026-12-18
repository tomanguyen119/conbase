using System.Net;
using System.Net.Http.Headers;
using Conbase.Application.Contracts;
using Conbase.Application.Documents;
using Conbase.Application.Estimates;
using Conbase.Application.Materials;
using Conbase.Application.Projects;
using Conbase.Application.Purchasing;
using Conbase.Application.Rfqs;
using Conbase.Application.Subcontracts;
using Conbase.Application.Vendors;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>Phase-3 builders: approved BOQ, awarded RFQ.</summary>
internal static class Procurement
{
    public static async Task<BoqDetail> ApprovedBoqAsync(ApiClient admin, ApiClient director, long projectId)
    {
        var m3 = (await Commercial.CatalogAsync(admin)).Uoms.Single(u => u.UomCode == "M3");
        var boq = await admin.OkAsync(admin.PostAsync<BoqDetail>("/api/boqs", new { boqName = "BOQ hợp đồng", boqType = "CONTRACT", projectId, currencyCode = "VND" }));
        boq = await admin.OkAsync(admin.PostAsync<BoqDetail>($"/api/boqs/{boq.Id}/items", new { itemNo = "A", itemType = "SECTION", description = "Phần móng", quantity = 0m, unitPrice = 0m, sortOrder = 1 }));
        var section = boq.Items.Single();
        boq = await admin.OkAsync(admin.PostAsync<BoqDetail>($"/api/boqs/{boq.Id}/items", new
        {
            parentItemId = section.Id, itemNo = "A.1", itemType = "WORK", description = "Bê tông móng M300", uomId = m3.Id, quantity = 100m, unitPrice = 2_000_000m, sortOrder = 2,
        }));
        boq = await admin.OkAsync(admin.PostAsync<BoqDetail>($"/api/boqs/{boq.Id}/items", new
        {
            parentItemId = section.Id, itemNo = "A.2", itemType = "WORK", description = "Bê tông lót M100", uomId = m3.Id, quantity = 20m, unitPrice = 1_200_000m, sortOrder = 3,
        }));
        return await EstimateReview.ApproveBoqAsync(admin, director, boq.Id);
    }

    /// <summary>
    /// Invite → issue → quote → close → open (by the director: four-eyes) → award → approve (by the director). The quotation carries no
    /// quotation-level costs unless <paramref name="quote"/> is given (V098: those become adjustment lines of the contract / order).
    /// </summary>
    public static async Task<AwardDto> AwardAsync(ApiClient admin, ApiClient director, RfqDetail rfq, long partnerId, ApiClient portal, decimal unitPrice,
        object? quote = null)
    {
        await admin.OkAsync(admin.PostAsync<RfqDetail>($"/api/rfqs/{rfq.Id}/invitations", new { partnerIds = new[] { partnerId } }));
        await admin.OkAsync(admin.PostAsync<RfqDetail>($"/api/rfqs/{rfq.Id}/issue", null));
        await portal.OkAsync(portal.PostAsync<PortalRfqDetail>($"/api/portal/rfqs/{rfq.Id}/quotations", quote ?? Commercial.Quote(rfq, unitPrice, shippingCost: 0m)));
        await admin.OkAsync(admin.PostAsync<RfqDetail>($"/api/rfqs/{rfq.Id}/close", null));
        await director.OkAsync(director.PostAsync<RfqDetail>($"/api/rfqs/{rfq.Id}/open", null)); // four-eyes: not the RFQ's author
        var cmp = await admin.OkAsync(admin.GetAsync<ComparisonDto>($"/api/rfqs/{rfq.Id}/comparison"));
        var proposed = await admin.OkAsync(admin.PostAsync<RfqDetail>($"/api/rfqs/{rfq.Id}/award", new { quotationId = cmp.Suppliers.Single().QuotationId, reason = "Đạt yêu cầu" }));
        await Commercial.ApproveAsync(director, proposed.Awards.Single().WorkflowInstanceId!.Value);
        return (await admin.OkAsync(admin.GetAsync<RfqDetail>($"/api/rfqs/{rfq.Id}"))).Awards.Single();
    }

    public static Task<ProjectCostSummary> SummaryAsync(ApiClient api, long projectId) =>
        api.OkAsync(api.GetAsync<ProjectCostSummary>($"/api/projects/{projectId}/cost-summary"));
}

[Collection("api")]
public class PurchasingTests(ConbaseFactory f)
{
    [Fact]
    public async Task Request_to_rfq_to_award_to_po_commits_cost_that_matches_the_order_and_cancellation_reverses_it()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id);
        var steel = await Commercial.ActiveMaterialAsync(admin, "Thép D20");
        var (a, portalA) = await Commercial.SupplierAsync(f, admin, "NCC Thép A");
        var (_, portalB) = await Commercial.SupplierAsync(f, admin, "NCC Thép B");

        // purchase request → approval
        var pr = await admin.OkAsync(admin.PostAsync<PrDetail>("/api/purchase-requests", new
        {
            projectId = project.Id, requiredDate = "2027-01-15", purpose = "Thép móng block A",
            lines = new[] { new { materialId = steel.Id, quantity = 10_000m, estimatedUnitPrice = 16_000m } },
        }));
        Assert.Equal("DRAFT", pr.Status);
        Assert.Equal(160_000_000m, pr.EstimatedAmount);
        var noRfqYet = await admin.PostAsync<RfqDetail>($"/api/purchase-requests/{pr.Id}/rfq", new { title = "x", deadlineAt = DateTime.UtcNow.AddDays(3), currencyCode = "VND" });
        Assert.Equal("PR_NOT_APPROVED", noRfqYet.Error!.Code);
        pr = await admin.OkAsync(admin.PostAsync<PrDetail>($"/api/purchase-requests/{pr.Id}/submit", null));
        Assert.Equal("PENDING_APPROVAL", pr.Status);
        await Commercial.ApproveAsync(director, pr.WorkflowInstanceId!.Value);
        Assert.Equal("APPROVED", (await admin.OkAsync(admin.GetAsync<PrDetail>($"/api/purchase-requests/{pr.Id}"))).Status);

        // RFQ generated from the request keeps the link to the request line
        var rfq = await admin.OkAsync(admin.PostAsync<RfqDetail>($"/api/purchase-requests/{pr.Id}/rfq", new
        {
            title = "Báo giá thép D20", deadlineAt = DateTime.UtcNow.AddDays(3), currencyCode = "VND", deliveryLocation = "Công trường",
        }));
        Assert.Equal(pr.Id, rfq.PurchaseRequestId);
        Assert.Equal(pr.Lines.Single().Id, rfq.Lines.Single().PrLineId);
        var award = await Procurement.AwardAsync(admin, director, rfq, a.PartnerId, portalA, 15_500m);

        // PO from the award: awarded price, remaining quantity; over-ordering is refused
        var po = await admin.OkAsync(admin.PostAsync<PoDetail>($"/api/purchase-orders/from-award/{award.Id}", new { expectedDeliveryDate = "2027-01-20" }));
        Assert.Equal("DRAFT", po.Status);
        var line = po.Lines.Single();
        Assert.Equal(10_000m, line.Quantity);
        Assert.Equal(15_500m, line.UnitPrice);
        Assert.Equal(155_000_000m, po.SubtotalAmount);
        Assert.Equal(15_500_000m, po.VatAmount);
        Assert.Equal("AWARD_FULLY_ORDERED", (await admin.PostAsync<PoDetail>($"/api/purchase-orders/from-award/{award.Id}", new { })).Error!.Code);
        var over = await admin.PutAsync<PoDetail>($"/api/purchase-orders/{po.Id}", new
        {
            projectId = project.Id, supplierPartnerId = a.PartnerId, rfqAwardId = award.Id, currencyCode = "VND", rowVersion = po.RowVersion,
            lines = new[] { new { materialId = steel.Id, quantity = 10_001m, unitPrice = 1m, vatRate = 10m, prLineId = line.PrLineId, awardLineId = line.AwardLineId } },
        });
        Assert.Equal("QTY_EXCEEDS_AWARD", over.Error!.Code);

        // nothing is committed before approval
        Assert.Equal(0m, (await Procurement.SummaryAsync(admin, project.Id)).CommittedCost);
        po = await admin.OkAsync(admin.PostAsync<PoDetail>($"/api/purchase-orders/{po.Id}/submit", null));
        Assert.Equal("PENDING_APPROVAL", po.Status);
        await Commercial.ApproveAsync(director, po.WorkflowInstanceId!.Value);
        po = await admin.OkAsync(admin.GetAsync<PoDetail>($"/api/purchase-orders/{po.Id}"));
        Assert.Equal("APPROVED", po.Status);
        Assert.Equal(po.SubtotalAmount, po.LedgerCommitted);

        // done condition of phase 3: COMMITTED cost ledger == approved PO documents
        var summary = await Procurement.SummaryAsync(admin, project.Id);
        Assert.Equal(155_000_000m, summary.CommittedCost);
        Assert.Equal(summary.PoCommittedDocuments, summary.PoCommittedLedger);
        Assert.True(summary.PoReconciled);
        var ledger = await admin.OkAsync(admin.GetAsync<PagedResult<LedgerEntryDto>>($"/api/projects/{project.Id}/ledger"));
        var entry = Assert.Single(ledger.Items);
        Assert.Equal(("COST", "COMMITTED", "PO", po.PoNo), (entry.Category, entry.Stage, entry.SourceType, entry.SourceNo));
        var prAfter = await admin.OkAsync(admin.GetAsync<PrDetail>($"/api/purchase-requests/{pr.Id}"));
        Assert.Equal("ORDERED", prAfter.Status);
        Assert.Equal(10_000m, prAfter.Lines.Single().OrderedQuantity);

        // the supplier sees its PO only once sent; the competitor never does
        Assert.DoesNotContain((await portalA.OkAsync(portalA.GetAsync<PagedResult<PortalPoListItem>>("/api/portal/purchase-orders"))).Items, x => x.Id == po.Id);
        await admin.OkAsync(admin.PostAsync<PoDetail>($"/api/purchase-orders/{po.Id}/send", null));
        Assert.Contains((await portalA.OkAsync(portalA.GetAsync<PagedResult<PortalPoListItem>>("/api/portal/purchase-orders"))).Items, x => x.Id == po.Id);
        Assert.Equal(155_000_000m, (await portalA.OkAsync(portalA.GetAsync<PortalPoDetail>($"/api/portal/purchase-orders/{po.Id}"))).SubtotalAmount);
        Assert.Equal(HttpStatusCode.NotFound, (await portalB.GetAsync<PortalPoDetail>($"/api/portal/purchase-orders/{po.Id}")).Status);
        Assert.DoesNotContain((await portalB.OkAsync(portalB.GetAsync<PagedResult<PortalPoListItem>>("/api/portal/purchase-orders"))).Items, x => x.Id == po.Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await portalA.GetAsync<PoDetail>($"/api/purchase-orders/{po.Id}")).Status);

        // cancelling a sent, unreceived PO needs a reason and reverses (never deletes) the commitment
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<PoDetail>($"/api/purchase-orders/{po.Id}/cancel", new { })).Status);
        po = await admin.OkAsync(admin.PostAsync<PoDetail>($"/api/purchase-orders/{po.Id}/cancel", new { reason = "NCC không giao được" }));
        Assert.Equal("CANCELLED", po.Status);
        summary = await Procurement.SummaryAsync(admin, project.Id);
        Assert.Equal(0m, summary.CommittedCost);
        Assert.True(summary.PoReconciled);
        ledger = await admin.OkAsync(admin.GetAsync<PagedResult<LedgerEntryDto>>($"/api/projects/{project.Id}/ledger"));
        Assert.Equal(2, ledger.Items.Count);
        Assert.Contains(ledger.Items, e => e.Amount == -155_000_000m && e.ReversalOfId == entry.Id);
        prAfter = await admin.OkAsync(admin.GetAsync<PrDetail>($"/api/purchase-requests/{pr.Id}"));
        Assert.Equal("APPROVED", prAfter.Status);
        Assert.Equal(0m, prAfter.Lines.Single().OrderedQuantity);

        // an award is committed either by orders or by a contract, never both
        var supply = await admin.OkAsync(admin.PostAsync<ContractDetail>($"/api/contracts/from-award/{award.Id}", new { signedDate = "2026-12-01" }));
        Assert.Equal(("SUPPLY", 155_000_000m), (supply.ContractType, supply.OriginalValue));
        Assert.Equal("AWARD_HAS_CONTRACT", (await admin.PostAsync<PoDetail>($"/api/purchase-orders/from-award/{award.Id}", new { })).Error!.Code);
    }

    [Fact]
    public async Task Request_quantities_cap_direct_orders_and_roles_without_order_rights_are_refused()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id);
        var other = await TestData.CreateProjectAsync(admin, investor.Id);
        var cement = await Commercial.ActiveMaterialAsync(admin, "Xi măng PCB40", "BAO");
        var (s, _) = await Commercial.SupplierAsync(f, admin, "NCC Xi măng");

        var engineer = await TestData.CreateUserAsync(f, admin, "kscp", [("SITE_ENGINEER", "TENANT", null)]);
        var site = await f.LoginAsync(engineer.UserName, TestData.Password);
        var pr = await site.OkAsync(site.PostAsync<PrDetail>("/api/purchase-requests", new
        {
            projectId = project.Id, purpose = "Xi măng đổ sàn", lines = new[] { new { materialId = cement.Id, quantity = 500m, estimatedUnitPrice = 90_000m } },
        }));
        pr = await site.OkAsync(site.PostAsync<PrDetail>($"/api/purchase-requests/{pr.Id}/submit", null));
        await Commercial.ApproveAsync(director, pr.WorkflowInstanceId!.Value);

        // no order rights → refused by the API, whatever the UI shows
        var denied = await site.PostAsync<PoDetail>($"/api/purchase-orders/from-request/{pr.Id}", new { supplierPartnerId = s.PartnerId, currencyCode = "VND", vatRate = 8m });
        Assert.Equal(HttpStatusCode.Forbidden, denied.Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await site.GetAsync<ProjectCostSummary>($"/api/projects/{project.Id}/cost-summary")).Status);

        var po = await admin.OkAsync(admin.PostAsync<PoDetail>($"/api/purchase-orders/from-request/{pr.Id}", new { supplierPartnerId = s.PartnerId, currencyCode = "VND", vatRate = 8m }));
        var prLine = pr.Lines.Single();
        Assert.Equal(500m, po.Lines.Single().Quantity);
        // a second order on the same request line is capped by what the first one holds (draft included)
        var second = await admin.PostAsync<PoDetail>("/api/purchase-orders", new
        {
            projectId = project.Id, supplierPartnerId = s.PartnerId, currencyCode = "VND",
            lines = new[] { new { materialId = cement.Id, quantity = 1m, unitPrice = 90_000m, vatRate = 8m, prLineId = prLine.Id } },
        });
        Assert.Equal("QTY_EXCEEDS_REQUEST", second.Error!.Code);
        // request lines cannot be borrowed by another project's order
        var foreign = await admin.PostAsync<PoDetail>("/api/purchase-orders", new
        {
            projectId = other.Id, supplierPartnerId = s.PartnerId, currencyCode = "VND",
            lines = new[] { new { materialId = cement.Id, quantity = 1m, unitPrice = 90_000m, vatRate = 8m, prLineId = prLine.Id } },
        });
        Assert.Equal(HttpStatusCode.BadRequest, foreign.Status);
        // a request with an open order cannot be cancelled
        Assert.Equal("PR_HAS_ORDERS", (await admin.PostAsync<PrDetail>($"/api/purchase-requests/{pr.Id}/cancel", new { reason = "x" })).Error!.Code);
    }
}

[Collection("api")]
public class ContractTests(ConbaseFactory f)
{
    [Fact]
    public async Task A_variation_item_of_the_project_boq_not_yet_on_the_contract_becomes_a_contract_line_that_can_be_accepted()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var concrete = boq.Items.Single(i => i.ItemNo == "A.1");
        var lean = boq.Items.Single(i => i.ItemNo == "A.2");
        var (sub, subPortal) = await Commercial.SupplierAsync(f, admin, "Thầu phụ phát sinh", "SUBCONTRACTOR");
        var wp = await admin.OkAsync(admin.PostAsync<WorkPackageDetail>("/api/work-packages", new
        {
            projectId = project.Id, packageName = "Bê tông móng", scopeOfWork = "Thi công bê tông móng", items = new[] { new { boqItemId = concrete.Id, quantity = 10m } },
        }));
        var rfq = await admin.OkAsync(admin.PostAsync<RfqDetail>($"/api/work-packages/{wp.Id}/rfq", new { deadlineAt = DateTime.UtcNow.AddDays(5), currencyCode = "VND" }));
        var award = await Procurement.AwardAsync(admin, director, rfq, sub.PartnerId, subPortal, 1_500_000m);
        var contract = await admin.OkAsync(admin.PostAsync<ContractDetail>($"/api/contracts/from-award/{award.Id}", new { signedDate = "2026-12-01" }));
        contract = await admin.OkAsync(admin.PostAsync<ContractDetail>($"/api/contracts/{contract.Id}/submit", null));
        await Commercial.ApproveAsync(director, contract.WorkflowInstanceId!.Value);
        Assert.Equal(15_000_000m, (await admin.OkAsync(admin.GetAsync<ContractDetail>($"/api/contracts/{contract.Id}"))).CurrentValue);

        // a new item not on the contract cannot be cut, and appears once
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<VariationDetail>($"/api/contracts/{contract.Id}/variations", new
        {
            title = "Cắt hạng mục chưa có", variationType = "OMISSION", timeImpactDays = 0,
            lines = new object[] { new { boqItemId = (long?)lean.Id, quantity = -1m, unitPrice = 1_000_000m } },
        })).Status);
        var variation = await admin.OkAsync(admin.PostAsync<VariationDetail>($"/api/contracts/{contract.Id}/variations", new
        {
            title = "Bổ sung bê tông lót", variationType = "ADDITION", timeImpactDays = 0,
            lines = new object[] { new { boqItemId = (long?)lean.Id, quantity = 5m, unitPrice = 1_100_000m } },
        }));
        Assert.Equal(5_500_000m, variation.ProposedAmount);
        variation = await admin.OkAsync(admin.PostAsync<VariationDetail>($"/api/variations/{variation.Id}/submit", null));
        await Commercial.ApproveAsync(director, variation.WorkflowInstanceId!.Value);

        contract = await admin.OkAsync(admin.GetAsync<ContractDetail>($"/api/contracts/{contract.Id}"));
        var added = contract.Lines.Single(l => l.BoqItemId == lean.Id);
        Assert.Equal((0m, 5m, 1_100_000m), (added.ContractQuantity, added.VariationQuantity, added.UnitPrice));
        Assert.Equal(20_500_000m, contract.CurrentValue);
        Assert.Equal(contract.CurrentValue, contract.Lines.Sum(l => (l.ContractQuantity + l.VariationQuantity) * l.UnitPrice)); // lines carry the whole value

        // …and the new line is accepted like any other
        var acceptance = await Fin.ApprovedAcceptanceAsync(admin, director, "SUBCONTRACTOR", project.Id, contract.Id, lean.Id, 5m);
        Assert.Equal("APPROVED", acceptance.Status);
        Assert.Equal(5m, (await admin.OkAsync(admin.GetAsync<ContractDetail>($"/api/contracts/{contract.Id}"))).Lines.Single(l => l.BoqItemId == lean.Id).AcceptedQuantity);
    }

    [Fact]
    public async Task A_variation_on_a_contract_line_keeps_the_contract_price_so_the_lines_always_add_up_to_the_current_value()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var concrete = boq.Items.Single(i => i.ItemNo == "A.1");
        var lean = boq.Items.Single(i => i.ItemNo == "A.2");
        var (sub, subPortal) = await Commercial.SupplierAsync(f, admin, "Thầu phụ đơn giá", "SUBCONTRACTOR");
        var wp = await admin.OkAsync(admin.PostAsync<WorkPackageDetail>("/api/work-packages", new
        {
            projectId = project.Id, packageName = "Bê tông móng", scopeOfWork = "Thi công bê tông móng", items = new[] { new { boqItemId = concrete.Id, quantity = 10m } },
        }));
        var rfq = await admin.OkAsync(admin.PostAsync<RfqDetail>($"/api/work-packages/{wp.Id}/rfq", new { deadlineAt = DateTime.UtcNow.AddDays(5), currencyCode = "VND" }));
        var award = await Procurement.AwardAsync(admin, director, rfq, sub.PartnerId, subPortal, 1_500_000m);
        var contract = await admin.OkAsync(admin.PostAsync<ContractDetail>($"/api/contracts/from-award/{award.Id}", new { signedDate = "2026-12-01" }));
        contract = await admin.OkAsync(admin.PostAsync<ContractDetail>($"/api/contracts/{contract.Id}/submit", null));
        await Commercial.ApproveAsync(director, contract.WorkflowInstanceId!.Value);

        object Body(long boqItemId, decimal qty, decimal price) => new
        {
            title = "Phát sinh", variationType = qty > 0 ? "ADDITION" : "OMISSION", timeImpactDays = 0,
            lines = new object[] { new { boqItemId = (long?)boqItemId, quantity = qty, unitPrice = price } },
        };
        // an item already on the contract: another price is refused (422 with the way to do it), on create and on update
        var mismatch = await admin.PostAsync<VariationDetail>($"/api/contracts/{contract.Id}/variations", Body(concrete.Id, 5m, 1_600_000m));
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "VARIATION_PRICE_MISMATCH"), (mismatch.Status, mismatch.Error!.Code));
        Assert.Contains("1.500.000", mismatch.Error.Message.Replace(",", "."));
        Assert.Contains("BOQ", mismatch.Error.Message);
        var ok = await admin.OkAsync(admin.PostAsync<VariationDetail>($"/api/contracts/{contract.Id}/variations", Body(concrete.Id, 5m, 1_500_000m)));
        Assert.Equal("VARIATION_PRICE_MISMATCH", (await admin.PutAsync<VariationDetail>($"/api/variations/{ok.Id}", new
        {
            title = "Phát sinh", variationType = "ADDITION", timeImpactDays = 0, rowVersion = ok.RowVersion,
            lines = new object[] { new { boqItemId = (long?)concrete.Id, quantity = 5m, unitPrice = 1m } },
        })).Error!.Code);

        // two drafts take the same new BOQ item at different prices: the first approved fixes the line's price, the second cannot be submitted
        var first = await admin.OkAsync(admin.PostAsync<VariationDetail>($"/api/contracts/{contract.Id}/variations", Body(lean.Id, 4m, 1_100_000m)));
        var second = await admin.OkAsync(admin.PostAsync<VariationDetail>($"/api/contracts/{contract.Id}/variations", Body(lean.Id, 2m, 1_250_000m)));
        foreach (var v in new[] { ok, first })
        {
            var s = await admin.OkAsync(admin.PostAsync<VariationDetail>($"/api/variations/{v.Id}/submit", null));
            await Commercial.ApproveAsync(director, s.WorkflowInstanceId!.Value);
        }
        Assert.Equal("VARIATION_PRICE_MISMATCH", (await admin.PostAsync<VariationDetail>($"/api/variations/{second.Id}/submit", null)).Error!.Code);
        // a cut of the line at its contract price is fine
        var cut = await admin.OkAsync(admin.PostAsync<VariationDetail>($"/api/contracts/{contract.Id}/variations", Body(lean.Id, -1m, 1_100_000m)));
        cut = await admin.OkAsync(admin.PostAsync<VariationDetail>($"/api/variations/{cut.Id}/submit", null));
        await Commercial.ApproveAsync(director, cut.WorkflowInstanceId!.Value);

        contract = await admin.OkAsync(admin.GetAsync<ContractDetail>($"/api/contracts/{contract.Id}"));
        Assert.Equal(15_000_000m + 7_500_000m + 4_400_000m - 1_100_000m, contract.CurrentValue);
        Assert.Equal(contract.CurrentValue, contract.Lines.Sum(l => (l.ContractQuantity + l.VariationQuantity) * l.UnitPrice));
        Assert.Equal(contract.CurrentValue, contract.LedgerCommitted);
    }

    [Fact]
    public async Task A_cancelled_work_package_cannot_be_contracted_from_its_award()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var concrete = boq.Items.Single(i => i.ItemNo == "A.1");
        var (sub, subPortal) = await Commercial.SupplierAsync(f, admin, "Thầu phụ gói hủy", "SUBCONTRACTOR");
        var wp = await admin.OkAsync(admin.PostAsync<WorkPackageDetail>("/api/work-packages", new
        {
            projectId = project.Id, packageName = "Bê tông móng (hủy)", scopeOfWork = "Thi công bê tông móng",
            items = new[] { new { boqItemId = concrete.Id, quantity = 10m } },
        }));
        var rfq = await admin.OkAsync(admin.PostAsync<RfqDetail>($"/api/work-packages/{wp.Id}/rfq", new { deadlineAt = DateTime.UtcNow.AddDays(5), currencyCode = "VND" }));
        var award = await Procurement.AwardAsync(admin, director, rfq, sub.PartnerId, subPortal, 1_500_000m);
        Assert.Equal("CANCELLED", (await admin.OkAsync(admin.PostAsync<WorkPackageDetail>($"/api/work-packages/{wp.Id}/cancel", new { reason = "Chủ đầu tư bỏ hạng mục" }))).Status);

        var refused = await admin.PostAsync<ContractDetail>($"/api/contracts/from-award/{award.Id}", new { contractName = "HĐ gói đã hủy" });
        Assert.Equal(("PACKAGE_CANCELLED", HttpStatusCode.UnprocessableEntity), (refused.Error!.Code, refused.Status));
        Assert.Equal(0, (await admin.OkAsync(admin.GetAsync<PagedResult<ContractListItem>>($"/api/contracts?projectId={project.Id}"))).Items.Count);
    }

    [Fact]
    public async Task Work_package_to_subcontract_rfq_to_contract_with_variation_keeps_contract_value_and_ledger_in_step()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var concrete = boq.Items.Single(i => i.ItemNo == "A.1");
        var lean = boq.Items.Single(i => i.ItemNo == "A.2");
        var (sub, subPortal) = await Commercial.SupplierAsync(f, admin, "Thầu phụ bê tông", "SUBCONTRACTOR");
        var (supplierOnly, _) = await Commercial.SupplierAsync(f, admin, "NCC chỉ cung cấp");

        // work package: BOQ quantities can be packaged once only
        var wp = await admin.OkAsync(admin.PostAsync<WorkPackageDetail>("/api/work-packages", new
        {
            projectId = project.Id, packageName = "Bê tông móng", scopeOfWork = "Cung cấp và thi công bê tông móng",
            items = new[] { new { boqItemId = concrete.Id, quantity = 80m }, new { boqItemId = lean.Id, quantity = 20m } },
        }));
        Assert.Equal("GT-001", wp.PackageCode);
        Assert.Equal(80m * 2_000_000m + 20m * 1_200_000m, wp.BudgetAmount);
        var tooMuch = await admin.PostAsync<WorkPackageDetail>("/api/work-packages", new
        {
            projectId = project.Id, packageName = "Bê tông bổ sung", items = new[] { new { boqItemId = concrete.Id, quantity = 21m } },
        });
        Assert.Equal("QTY_EXCEEDS_BOQ", tooMuch.Error!.Code);
        var section = boq.Items.Single(i => i.ItemNo == "A");
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<WorkPackageDetail>("/api/work-packages", new
        {
            projectId = project.Id, packageName = "Sai", items = new[] { new { boqItemId = section.Id, quantity = 1m } },
        })).Status);

        // subcontract RFQ from the package; only subcontractors can be invited
        var rfq = await admin.OkAsync(admin.PostAsync<RfqDetail>($"/api/work-packages/{wp.Id}/rfq", new { deadlineAt = DateTime.UtcNow.AddDays(5), currencyCode = "VND" }));
        Assert.Equal("SUBCONTRACT", rfq.RfqType);
        Assert.Equal(wp.Id, rfq.WorkPackageId);
        Assert.Equal(2, rfq.Lines.Count);
        Assert.All(rfq.Lines, l => Assert.NotNull(l.BoqItemId));
        Assert.Equal("BIDDING", (await admin.OkAsync(admin.GetAsync<WorkPackageDetail>($"/api/work-packages/{wp.Id}"))).Status);
        Assert.Equal("INVALID_STATUS", (await admin.PostAsync<RfqDetail>($"/api/work-packages/{wp.Id}/rfq", new { deadlineAt = DateTime.UtcNow.AddDays(5), currencyCode = "VND" })).Error!.Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<RfqDetail>($"/api/rfqs/{rfq.Id}/invitations", new { partnerIds = new[] { supplierOnly.PartnerId } })).Status);
        var award = await Procurement.AwardAsync(admin, director, rfq, sub.PartnerId, subPortal, 1_500_000m);
        Assert.Equal("AWARDED", (await admin.OkAsync(admin.GetAsync<WorkPackageDetail>($"/api/work-packages/{wp.Id}"))).Status);

        // contract from the award: unit-price lines at the awarded price
        var contract = await admin.OkAsync(admin.PostAsync<ContractDetail>($"/api/contracts/from-award/{award.Id}", new
        {
            contractName = "HĐ thầu phụ bê tông móng", effectiveDate = "2026-03-01", expiryDate = "2026-09-30",
        }));
        Assert.Equal(("SUBCONTRACT", "COST", "UNIT_PRICE", "DRAFT"), (contract.ContractType, contract.Direction, contract.PricingType, contract.Status));
        Assert.Equal(100m * 1_500_000m, contract.OriginalValue);
        Assert.Equal(wp.Id, contract.WorkPackageId);
        Assert.Equal(boq.Id, contract.BoqId); // header BOQ carried over from the awarded lines
        Assert.Equal("AWARD_HAS_CONTRACT", (await admin.PostAsync<ContractDetail>($"/api/contracts/from-award/{award.Id}", new { })).Error!.Code);
        Assert.Equal("AWARD_IS_SUBCONTRACT", (await admin.PostAsync<PoDetail>($"/api/purchase-orders/from-award/{award.Id}", new { })).Error!.Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<ContractDetail>($"/api/contracts/{contract.Id}/submit", null)).Status); // no signed date yet

        contract = await admin.OkAsync(admin.PutAsync<ContractDetail>($"/api/contracts/{contract.Id}", new
        {
            contractType = contract.ContractType, projectId = project.Id, partnerId = sub.PartnerId, contractName = contract.ContractName, contractNo = (string?)null,
            signedDate = "2026-02-25", effectiveDate = "2026-03-01", expiryDate = "2026-09-30", currencyCode = "VND", originalValue = 0m, vatRate = 8m,
            advancePercent = 10m, retentionPercent = 5m, warrantyMonths = 12, pricingType = "UNIT_PRICE", boqId = boq.Id, rfqAwardId = award.Id,
            workPackageId = wp.Id, rowVersion = contract.RowVersion,
            lines = contract.Lines.Select(l => new { boqItemId = l.BoqItemId, quantity = l.ContractQuantity, unitPrice = l.UnitPrice }).ToArray(),
            paymentTerms = new object[]
            {
                new { description = "Tạm ứng", termType = "ADVANCE", percent = 10m, dueDays = 7 },
                new { description = "Thanh toán theo khối lượng", termType = "PROGRESS", percent = 85m, dueDays = 30 },
                new { description = "Hoàn trả giữ lại", termType = "RETENTION_RELEASE", percent = 5m, dueDays = 365 },
            },
        }));
        Assert.Equal(150_000_000m, contract.OriginalValue); // unit-price contracts take their value from the lines
        Assert.Equal(3, contract.PaymentTerms.Count);
        contract = await admin.OkAsync(admin.PostAsync<ContractDetail>($"/api/contracts/{contract.Id}/submit", null));
        Assert.Equal("PENDING_APPROVAL", contract.Status);
        Assert.Equal(0m, (await Procurement.SummaryAsync(admin, project.Id)).CommittedCost);
        await Commercial.ApproveAsync(director, contract.WorkflowInstanceId!.Value);
        contract = await admin.OkAsync(admin.GetAsync<ContractDetail>($"/api/contracts/{contract.Id}"));
        Assert.Equal("ACTIVE", contract.Status);
        Assert.Equal(150_000_000m, contract.LedgerCommitted);
        Assert.Equal("CONTRACTED", (await admin.OkAsync(admin.GetAsync<WorkPackageDetail>($"/api/work-packages/{wp.Id}"))).Status);

        // guarantee
        contract = await admin.OkAsync(admin.PostAsync<ContractDetail>($"/api/contracts/{contract.Id}/guarantees", new
        {
            guaranteeType = "PERFORMANCE", issuingBank = "Vietcombank", guaranteeNo = "BL-001", amount = 15_000_000m, issueDate = "2026-02-25", expiryDate = "2026-12-31",
        }));
        var g = Assert.Single(contract.Guarantees);
        Assert.Equal("ACTIVE", g.Status);

        // variation: +10 m3 on an existing line and a new item; cannot go below the contract quantity
        var below = await admin.PostAsync<VariationDetail>($"/api/contracts/{contract.Id}/variations", new
        {
            title = "Cắt giảm quá mức", variationType = "OMISSION", timeImpactDays = 0,
            lines = new[] { new { boqItemId = (long?)concrete.Id, description = (string?)null, uomId = (long?)null, quantity = -81m, unitPrice = 1_500_000m } },
        });
        Assert.Equal("VARIATION_BELOW_ACCEPTED", below.Error!.Code);
        // a free-text item cannot go on a contract with a bill of quantities: it could never be accepted, paid or settled
        var freeText = await admin.PostAsync<VariationDetail>($"/api/contracts/{contract.Id}/variations", new
        {
            title = "Ván khuôn bổ sung", variationType = "ADDITION", timeImpactDays = 0,
            lines = new object[] { new { boqItemId = (long?)null, description = "Ván khuôn bổ sung", quantity = 1m, unitPrice = 5_000_000m } },
        });
        Assert.Equal("VARIATION_NEEDS_BOQ_ITEM", freeText.Error!.Code);
        var variation = await admin.OkAsync(admin.PostAsync<VariationDetail>($"/api/contracts/{contract.Id}/variations", new
        {
            title = "Bổ sung bê tông giằng móng", variationType = "ADDITION", reason = "Thay đổi thiết kế", timeImpactDays = 15,
            lines = new object[] { new { boqItemId = (long?)concrete.Id, quantity = 10m, unitPrice = 1_500_000m } },
        }));
        Assert.Equal("PS-01", variation.VariationNo);
        Assert.Equal(15_000_000m, variation.ProposedAmount);
        variation = await admin.OkAsync(admin.PostAsync<VariationDetail>($"/api/variations/{variation.Id}/submit", null));
        await Commercial.ApproveAsync(director, variation.WorkflowInstanceId!.Value);

        contract = await admin.OkAsync(admin.GetAsync<ContractDetail>($"/api/contracts/{contract.Id}"));
        Assert.Equal(15_000_000m, contract.ApprovedVariationValue);
        Assert.Equal(165_000_000m, contract.CurrentValue);
        Assert.Equal(new DateOnly(2026, 10, 15), contract.ExpiryDate);
        Assert.Equal(10m, contract.Lines.Single(l => l.BoqItemId == concrete.Id).VariationQuantity);
        var appendix = Assert.Single(contract.Appendices);
        Assert.Equal(("PL-01", "VARIATION", "APPROVED", 15_000_000m), (appendix.AppendixNo, appendix.AppendixType, appendix.Status, appendix.ValueChange));
        Assert.Equal(contract.CurrentValue, contract.LedgerCommitted);
        var summary = await Procurement.SummaryAsync(admin, project.Id);
        Assert.Equal(165_000_000m, summary.CommittedCost);
        Assert.True(summary.ContractReconciled);
        Assert.Equal(summary.ContractCommittedDocuments, summary.ContractCommittedLedger);

        // the approved variation is no longer editable
        Assert.Equal("INVALID_STATUS", (await admin.PostAsync<VariationDetail>($"/api/variations/{variation.Id}/cancel", null)).Error!.Code);

        // termination: needs ctr.contract.approve and a reason; the commitment is reversed
        var buyerUser = await TestData.CreateUserAsync(f, admin, "muahang", [("PROCUREMENT", "TENANT", null)]);
        var buyer = await f.LoginAsync(buyerUser.UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await buyer.PostAsync<ContractDetail>($"/api/contracts/{contract.Id}/status", new { status = "TERMINATED", reason = "x" })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await director.PostAsync<ContractDetail>($"/api/contracts/{contract.Id}/status", new { status = "TERMINATED" })).Status);
        contract = await director.OkAsync(director.PostAsync<ContractDetail>($"/api/contracts/{contract.Id}/status", new { status = "TERMINATED", reason = "Thầu phụ vi phạm tiến độ" }));
        Assert.Equal("TERMINATED", contract.Status);
        Assert.Equal(0m, contract.LedgerCommitted);
        summary = await Procurement.SummaryAsync(admin, project.Id);
        Assert.Equal(0m, summary.CommittedCost);
        Assert.True(summary.ContractReconciled);
        Assert.Equal("INVALID_TRANSITION", (await admin.PostAsync<ContractDetail>($"/api/contracts/{contract.Id}/status", new { status = "ACTIVE" })).Error!.Code);
    }

    [Fact]
    public async Task Revenue_contract_commits_revenue_and_contracts_follow_partner_roles_and_project_scope()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var investor = await TestData.CreateInvestorAsync(admin);
        var pmUser = await TestData.CreateUserAsync(f, admin, "pmctr", [("PROJECT_MANAGER", "ASSIGNED_PROJECTS", null)]);
        var mine = await TestData.CreateProjectAsync(admin, investor.Id, pmUser.Id);
        var other = await TestData.CreateProjectAsync(admin, investor.Id);
        var (supplier, _) = await Commercial.SupplierAsync(f, admin, "NCC vật tư");

        object Body(long projectId, long partnerId, string type, string? no = null) => new
        {
            contractType = type, projectId, partnerId, contractName = "Hợp đồng " + type, contractNo = no, signedDate = "2026-01-10", effectiveDate = "2026-01-15",
            expiryDate = "2026-12-31", currencyCode = "VND", originalValue = 12_000_000_000m, vatRate = 8m, advancePercent = 15m, retentionPercent = 5m,
            warrantyMonths = 24, pricingType = "LUMP_SUM",
            paymentTerms = new[] { new { description = "Tạm ứng", termType = "ADVANCE", percent = 60m }, new { description = "Đợt 2", termType = "PROGRESS", percent = 50m } },
        };

        // payment terms over 100 %, supplier as investor-contract partner → refused
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<ContractDetail>("/api/contracts", Body(mine.Id, investor.Id, "INVESTOR"))).Status);
        var wrongRole = await admin.PostAsync<ContractDetail>("/api/contracts", new
        {
            contractType = "SUBCONTRACT", projectId = mine.Id, partnerId = supplier.PartnerId, contractName = "x", signedDate = "2026-01-10", currencyCode = "VND",
            originalValue = 1m, vatRate = 8m, advancePercent = 0m, retentionPercent = 0m, warrantyMonths = 0, pricingType = "LUMP_SUM",
        });
        Assert.Equal(HttpStatusCode.BadRequest, wrongRole.Status);

        var no = TestData.Unique("HD");
        var main = await admin.OkAsync(admin.PostAsync<ContractDetail>("/api/contracts", new
        {
            contractType = "INVESTOR", projectId = mine.Id, partnerId = investor.Id, contractName = "Hợp đồng thi công chính", contractNo = no, signedDate = "2026-01-10",
            effectiveDate = "2026-01-15", expiryDate = "2026-12-31", currencyCode = "VND", originalValue = 12_000_000_000m, vatRate = 8m, advancePercent = 15m,
            retentionPercent = 5m, warrantyMonths = 24, pricingType = "LUMP_SUM",
        }));
        Assert.Equal(("REVENUE", no), (main.Direction, main.ContractNo));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync<ContractDetail>("/api/contracts", new
        {
            contractType = "INVESTOR", projectId = mine.Id, partnerId = investor.Id, contractName = "Trùng số", contractNo = no, currencyCode = "VND", originalValue = 1m,
            vatRate = 0m, advancePercent = 0m, retentionPercent = 0m, warrantyMonths = 0, pricingType = "LUMP_SUM",
        })).Status);
        main = await admin.OkAsync(admin.PostAsync<ContractDetail>($"/api/contracts/{main.Id}/submit", null));
        await Commercial.ApproveAsync(director, main.WorkflowInstanceId!.Value);
        var summary = await Procurement.SummaryAsync(admin, mine.Id);
        Assert.Equal(12_000_000_000m, summary.CommittedRevenue);
        Assert.Equal(0m, summary.CommittedCost);

        // supply contract on the other project: the PM of "mine" cannot see it (404, not 403) nor list it
        var supply = await admin.OkAsync(admin.PostAsync<ContractDetail>("/api/contracts", new
        {
            contractType = "SUPPLY", projectId = other.Id, partnerId = supplier.PartnerId, contractName = "Cung cấp thép", signedDate = "2026-02-01", currencyCode = "VND",
            originalValue = 500_000_000m, vatRate = 10m, advancePercent = 0m, retentionPercent = 0m, warrantyMonths = 0, pricingType = "LUMP_SUM",
        }));
        var pm = await f.LoginAsync(pmUser.UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.NotFound, (await pm.GetAsync<ContractDetail>($"/api/contracts/{supply.Id}")).Status);
        var list = await pm.OkAsync(pm.GetAsync<PagedResult<ContractListItem>>("/api/contracts?pageSize=200"));
        Assert.Contains(list.Items, c => c.Id == main.Id);
        Assert.DoesNotContain(list.Items, c => c.Id == supply.Id);
        // template 18/12/2026: the PM drafts contracts of their own project only (approval stays with CONTRACT); a site engineer may view but not create
        object Draft(long projectId) => new
        {
            contractType = "SUPPLY", projectId, partnerId = supplier.PartnerId, contractName = "x", currencyCode = "VND", originalValue = 1m, vatRate = 0m,
            advancePercent = 0m, retentionPercent = 0m, warrantyMonths = 0, pricingType = "LUMP_SUM",
        };
        Assert.Contains((await pm.PostAsync<ContractDetail>("/api/contracts", Draft(other.Id))).Status, new[] { HttpStatusCode.Forbidden, HttpStatusCode.NotFound });
        var engUser = await TestData.CreateUserAsync(f, admin, "ctks", [("SITE_ENGINEER", "PROJECT", mine.Id)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);
        await eng.OkAsync(eng.GetAsync<ContractDetail>($"/api/contracts/{main.Id}"));
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<ContractDetail>("/api/contracts", Draft(mine.Id))).Status);
        // a draft can be cancelled, never deleted
        supply = await admin.OkAsync(admin.PostAsync<ContractDetail>($"/api/contracts/{supply.Id}/status", new { status = "CANCELLED", reason = "Đổi NCC" }));
        Assert.Equal("CANCELLED", supply.Status);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync<object>($"/api/contracts/{main.Id}")).Status); // no delete endpoint exists
    }

    [Fact]
    public async Task Work_package_takes_estimate_items_and_new_items_and_the_estimate_quantity_rule_still_holds()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var concrete = boq.Items.Single(i => i.ItemNo == "A.1");
        var m2 = (await Commercial.CatalogAsync(admin)).Uoms.Single(u => u.UomCode == "M2");

        // sources: the estimate's work items (no sections) with what is free to package, plus the units
        var src = await admin.OkAsync(admin.GetAsync<WorkPackageSources>($"/api/work-packages/sources?projectId={project.Id}"));
        Assert.Equal(["A.1", "A.2"], src.BoqItems.Select(i => i.ItemNo).ToArray());
        var a1 = src.BoqItems.Single(i => i.ItemNo == "A.1");
        Assert.Equal((100m, 0m, 100m, "A", "Phần móng"), (a1.Quantity, a1.Packaged, a1.Remaining, a1.SectionNo, a1.SectionDescription));
        Assert.Contains(src.Uoms, u => u.Id == m2.Id);

        // estimate item + two new items (one numbered by hand, one numbered by the server)
        var wp = await admin.OkAsync(admin.PostAsync<WorkPackageDetail>("/api/work-packages", new
        {
            projectId = project.Id, packageName = "Móng và chống thấm",
            items = new object[]
            {
                new { boqItemId = concrete.Id, quantity = 80m },
                new { description = "Chống thấm sàn tầng hầm", uomId = m2.Id, unitPrice = 150_000m, quantity = 200m, note = "Ngoài dự toán" },
                new { itemNo = "PS.1", description = "Vệ sinh mặt bằng", uomId = m2.Id, unitPrice = 10_000m, quantity = 500m },
            },
        }));
        Assert.Equal(80m * 2_000_000m + 200m * 150_000m + 500m * 10_000m, wp.BudgetAmount);
        Assert.Equal(3, wp.Items.Count);
        var fromEstimate = wp.Items.Single(i => !i.IsCustom);
        Assert.Equal((concrete.Id, 100m), (fromEstimate.BoqItemId!.Value, fromEstimate.BoqQuantity!.Value));
        var custom = wp.Items.Where(i => i.IsCustom).OrderBy(i => i.ItemNo).ToList();
        Assert.Equal(["PS.1", "PS.2"], custom.Select(i => i.ItemNo).ToArray());
        Assert.All(custom, i => Assert.Null(i.BoqItemId));
        Assert.Equal(("Chống thấm sàn tầng hầm", "M2", 30_000_000m), (custom[1].Description, custom[1].UomCode, custom[1].Amount));

        // the estimate quantity is shown as packaged; the package's own quantities count as free when it is being edited
        a1 = (await admin.OkAsync(admin.GetAsync<WorkPackageSources>($"/api/work-packages/sources?projectId={project.Id}"))).BoqItems.Single(i => i.ItemNo == "A.1");
        Assert.Equal((80m, 20m), (a1.Packaged, a1.Remaining));
        a1 = (await admin.OkAsync(admin.GetAsync<WorkPackageSources>($"/api/work-packages/sources?projectId={project.Id}&excludePackageId={wp.Id}"))).BoqItems.Single(i => i.ItemNo == "A.1");
        Assert.Equal(100m, a1.Remaining);
        Assert.Equal("QTY_EXCEEDS_BOQ", (await admin.PostAsync<WorkPackageDetail>("/api/work-packages", new
        {
            projectId = project.Id, packageName = "Thêm", items = new[] { new { boqItemId = concrete.Id, quantity = 21m } },
        })).Error!.Code);

        // validation: a new item needs description, unit and price; an estimate item takes them from the estimate; numbers are unique
        async Task<HttpStatusCode> Bad(object item) => (await admin.PostAsync<WorkPackageDetail>("/api/work-packages",
            new { projectId = project.Id, packageName = "Sai", items = new[] { item } })).Status;
        Assert.Equal(HttpStatusCode.BadRequest, await Bad(new { description = "Thiếu ĐVT", unitPrice = 1m, quantity = 1m }));
        Assert.Equal(HttpStatusCode.BadRequest, await Bad(new { uomId = m2.Id, unitPrice = 1m, quantity = 1m }));
        Assert.Equal(HttpStatusCode.BadRequest, await Bad(new { description = "Giá âm", uomId = m2.Id, unitPrice = -1m, quantity = 1m }));
        Assert.Equal(HttpStatusCode.BadRequest, await Bad(new { description = "ĐVT lạ", uomId = 999_999_999L, unitPrice = 1m, quantity = 1m }));
        Assert.Equal(HttpStatusCode.BadRequest, await Bad(new { boqItemId = concrete.Id, description = "Đổi mô tả", quantity = 1m }));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<WorkPackageDetail>("/api/work-packages", new
        {
            projectId = project.Id, packageName = "Trùng số",
            items = new[] { new { itemNo = "X", description = "a", uomId = m2.Id, unitPrice = 1m, quantity = 1m }, new { itemNo = "x", description = "b", uomId = m2.Id, unitPrice = 1m, quantity = 1m } },
        })).Status);
        // sources of a package from another project are refused
        var other = await TestData.CreateProjectAsync(admin, investor.Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync<WorkPackageSources>($"/api/work-packages/sources?projectId={other.Id}&excludePackageId={wp.Id}")).Status);

        // edit: drop a new item, keep the rest (the package's own estimate quantity may be kept in full)
        wp = await admin.OkAsync(admin.PutAsync<WorkPackageDetail>($"/api/work-packages/{wp.Id}", new
        {
            projectId = project.Id, packageName = wp.PackageName, rowVersion = wp.RowVersion,
            items = new object[]
            {
                new { boqItemId = concrete.Id, quantity = 100m },
                new { itemNo = "PS.2", description = "Chống thấm sàn tầng hầm", uomId = m2.Id, unitPrice = 150_000m, quantity = 200m },
            },
        }));
        Assert.Equal(2, wp.Items.Count);
        Assert.Equal(100m * 2_000_000m + 200m * 150_000m, wp.BudgetAmount);

        // RFQ: estimate lines keep their BOQ link, new items go out by description and unit
        var rfq = await admin.OkAsync(admin.PostAsync<RfqDetail>($"/api/work-packages/{wp.Id}/rfq", new { deadlineAt = DateTime.UtcNow.AddDays(5), currencyCode = "VND" }));
        Assert.Equal(2, rfq.Lines.Count);
        Assert.Single(rfq.Lines, l => l.BoqItemId == concrete.Id);
        var newLine = Assert.Single(rfq.Lines, l => l.BoqItemId is null);
        Assert.Equal(("Chống thấm sàn tầng hầm", 200m), (newLine.Description, newLine.Quantity));

        // award → contract: not every line is in the estimate, so the contract is lump-sum at the awarded value
        var (sub, subPortal) = await Commercial.SupplierAsync(f, admin, "Thầu phụ móng & chống thấm", "SUBCONTRACTOR");
        var award = await Procurement.AwardAsync(admin, director, rfq, sub.PartnerId, subPortal, 100_000m);
        var contract = await admin.OkAsync(admin.PostAsync<ContractDetail>($"/api/contracts/from-award/{award.Id}", new { contractName = "HĐ móng & chống thấm" }));
        Assert.Equal(("SUBCONTRACT", "LUMP_SUM"), (contract.ContractType, contract.PricingType));
        Assert.Equal(300m * 100_000m, contract.OriginalValue);
        Assert.Equal(wp.Id, contract.WorkPackageId);
    }
}

[Collection("api")]
public class PortalFileTests(ConbaseFactory f)
{
    private static MultipartFormDataContent Pdf(string title)
    {
        var bytes = "%PDF-1.4\n% giấy phép kinh doanh\n"u8.ToArray();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        return new MultipartFormDataContent { { file, "file", "giay-phep.pdf" }, { new StringContent(title), "title" } };
    }

    [Fact]
    public async Task Vendor_uploads_its_own_files_attaches_them_to_legal_records_and_cannot_reach_other_vendors_files()
    {
        var admin = await f.LoginAsync();
        var (a, portalA) = await Commercial.SupplierAsync(f, admin, "NCC có hồ sơ");
        var (_, portalB) = await Commercial.SupplierAsync(f, admin, "NCC khác");

        var up = await portalA.OkAsync(portalA.SendFormAsync<PortalFileDto>("/api/portal/files", Pdf("Giấy phép kinh doanh")));
        Assert.Equal("giay-phep.pdf", up.FileName);
        Assert.StartsWith("TLNCC-", up.DocumentNo);
        Assert.Contains((await portalA.OkAsync(portalA.GetAsync<PagedResult<PortalFileDto>>("/api/portal/files"))).Items, x => x.Id == up.Id);
        Assert.DoesNotContain((await portalB.OkAsync(portalB.GetAsync<PagedResult<PortalFileDto>>("/api/portal/files"))).Items, x => x.Id == up.Id);
        var dl = await portalA.Http.GetAsync($"/api/portal/files/{up.Id}/download");
        Assert.Equal(HttpStatusCode.OK, dl.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await portalB.Http.GetAsync($"/api/portal/files/{up.Id}/download")).StatusCode);
        Assert.Single(f.Exports.For("SUPPLIER_PORTAL", up.Id)); // docs/27: only the owner's download reached the pipeline

        // a disguised executable is refused by content sniffing
        var fake = new MultipartFormDataContent { { new ByteArrayContent("MZ\0\0binary"u8.ToArray()), "file", "virus.pdf" } };
        Assert.Equal(HttpStatusCode.BadRequest, (await portalA.SendFormAsync<PortalFileDto>("/api/portal/files", fake)).Status);

        // attach to a legal record; another vendor cannot attach someone else's file
        Assert.Equal(HttpStatusCode.BadRequest, (await portalB.PostAsync<VendorDetail>("/api/portal/legal-documents", new
        {
            docType = "BUSINESS_LICENSE", docNo = "0312", issueDate = "2020-01-01", documentId = up.Id,
        })).Status);
        var profile = await portalA.OkAsync(portalA.PostAsync<VendorDetail>("/api/portal/legal-documents", new
        {
            docType = "BUSINESS_LICENSE", docNo = "0312", issueDate = "2020-01-01", documentId = up.Id,
        }));
        Assert.Contains(profile.LegalDocuments, d => d.DocumentId == up.Id);

        // internal staff see the attachment through the normal document permissions
        var internalView = await admin.OkAsync(admin.GetAsync<VendorDetail>($"/api/vendors/{a.PartnerId}"));
        Assert.Contains(internalView.LegalDocuments, d => d.DocumentId == up.Id);
        Assert.Equal(HttpStatusCode.OK, (await admin.Http.GetAsync($"/api/documents/{up.Id}/download")).StatusCode);
        // internal users cannot use the portal endpoints
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync<object>("/api/portal/files")).Status);
    }
}

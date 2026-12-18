using Conbase.Application.Contracts;
using Conbase.Application.Estimates;
using Conbase.Application.Finance;
using Conbase.Application.Purchasing;
using Conbase.Application.Rfqs;
using Conbase.Application.Subcontracts;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// V098 – discount / shipping / other costs quoted at quotation level become adjustment lines of the contract or purchase order drawn up from the
/// award: the quoted unit prices stay, value (excl. VAT) + VAT equals the approved award total, and the COMMITTED ledger equals the document value.
/// </summary>
[Collection("api")]
public class AwardAdjustmentTests(ConbaseFactory f)
{
    [Fact]
    public async Task Subcontract_contract_from_an_award_with_a_discount_equals_the_awarded_total_and_acceptances_carry_the_discount()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director); // acceptances need a project under construction
        var m2 = (await Commercial.CatalogAsync(admin)).Uoms.Single(u => u.UomCode == "M2");
        var boq = await admin.OkAsync(admin.PostAsync<BoqDetail>("/api/boqs", new { boqName = "BOQ hoàn thiện", boqType = "CONTRACT", projectId = project.Id, currencyCode = "VND" }));
        boq = await admin.OkAsync(admin.PostAsync<BoqDetail>($"/api/boqs/{boq.Id}/items", new
        {
            itemNo = "1", itemType = "WORK", description = "Sơn tường ngoài nhà", uomId = m2.Id, quantity = 1_000m, unitPrice = 110_000m, sortOrder = 1,
        }));
        boq = await EstimateReview.ApproveBoqAsync(admin, director, boq.Id);
        var item = boq.Items.Single();
        var (sub, subPortal) = await Commercial.SupplierAsync(f, admin, "Thầu phụ sơn", "SUBCONTRACTOR");
        var wp = await admin.OkAsync(admin.PostAsync<WorkPackageDetail>("/api/work-packages", new
        {
            projectId = project.Id, packageName = "Sơn ngoài nhà", scopeOfWork = "Cung cấp và thi công sơn", items = new[] { new { boqItemId = item.Id, quantity = 1_000m } },
        }));
        var rfq = await admin.OkAsync(admin.PostAsync<RfqDetail>($"/api/work-packages/{wp.Id}/rfq", new { deadlineAt = DateTime.UtcNow.AddDays(5), currencyCode = "VND" }));

        // 1.000 m² × 95.000 = 95.000.000; VAT 8% = 7.600.000; discount 10.000.000 → quotation total 92.600.000
        var award = await Procurement.AwardAsync(admin, director, rfq, sub.PartnerId, subPortal, 95_000m,
            Commercial.Quote(rfq, 95_000m, shippingCost: 0m, discountAmount: 10_000_000m, vatRate: 8m));
        Assert.Equal(92_600_000m, award.AwardedAmount);

        var contract = await admin.OkAsync(admin.PostAsync<ContractDetail>($"/api/contracts/from-award/{award.Id}", new { signedDate = "2026-12-01" }));
        Assert.Equal(("UNIT_PRICE", 8m), (contract.PricingType, contract.VatRate));
        var line = Assert.Single(contract.Lines);
        Assert.Equal((1_000m, 95_000m), (line.ContractQuantity, line.UnitPrice)); // the quoted unit price stays
        var discount = Assert.Single(contract.Adjustments);
        Assert.Equal(("DISCOUNT", -10_000_000m, -9_259_259m, 8m), (discount.AdjustmentType, discount.GrossAmount, discount.Amount, discount.VatRate));
        Assert.Equal(85_740_741m, contract.OriginalValue);
        Assert.Equal(92_600_000m, Math.Round(contract.OriginalValue * (1 + contract.VatRate / 100m), 0)); // = approved award total, not 102.600.000

        // editing the draft keeps the adjustment (a unit-price contract is worth its lines + adjustments)
        contract = await admin.OkAsync(admin.PutAsync<ContractDetail>($"/api/contracts/{contract.Id}", new
        {
            contractType = contract.ContractType, projectId = project.Id, partnerId = sub.PartnerId, contractName = contract.ContractName, contractNo = (string?)null,
            signedDate = "2026-12-01", effectiveDate = (string?)null, expiryDate = (string?)null, currencyCode = "VND", originalValue = 0m, vatRate = 8m,
            advancePercent = 0m, retentionPercent = 0m, warrantyMonths = 12, pricingType = "UNIT_PRICE", boqId = contract.BoqId, rfqAwardId = award.Id,
            workPackageId = wp.Id, rowVersion = contract.RowVersion,
            lines = contract.Lines.Select(l => new { boqItemId = l.BoqItemId, quantity = l.ContractQuantity, unitPrice = l.UnitPrice }).ToArray(),
            paymentTerms = new[] { new { description = "Theo khối lượng", termType = "PROGRESS", percent = 100m, dueDays = 30 } },
        }));
        Assert.Equal(85_740_741m, contract.OriginalValue);
        Assert.Single(contract.Adjustments);

        contract = await admin.OkAsync(admin.PostAsync<ContractDetail>($"/api/contracts/{contract.Id}/submit", null));
        await Commercial.ApproveAsync(director, contract.WorkflowInstanceId!.Value);
        contract = await admin.OkAsync(admin.GetAsync<ContractDetail>($"/api/contracts/{contract.Id}"));
        Assert.Equal(("ACTIVE", 85_740_741m), (contract.Status, contract.LedgerCommitted)); // COMMITTED = contract value after adjustment
        Assert.True((await Procurement.SummaryAsync(admin, project.Id)).ContractReconciled);

        // acceptances carry the discount pro rata (cumulative); the last one closes exactly on the contract value
        async Task<AcceptanceDetail> AcceptAsync(decimal qty)
        {
            var a = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>("/api/acceptances", new
            {
                acceptanceType = "SUBCONTRACTOR", projectId = project.Id, contractId = contract.Id, lines = new[] { new { boqItemId = item.Id, quantity = qty } },
            }));
            a = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>($"/api/acceptances/{a.Id}/submit", null));
            await Commercial.ApproveAsync(director, a.WorkflowInstanceId!.Value);
            return await admin.OkAsync(admin.GetAsync<AcceptanceDetail>($"/api/acceptances/{a.Id}"));
        }
        var first = await AcceptAsync(400m);
        Assert.Equal((-3_703_704m, 34_296_296m), (first.AdjustmentAmount, first.TotalAmount)); // 38.000.000 − 9.259.259 × 40%
        Assert.Equal(first.TotalAmount, first.LedgerIncurred);
        var second = await AcceptAsync(600m);
        Assert.Equal((-5_555_555m, 51_444_445m), (second.AdjustmentAmount, second.TotalAmount));
        Assert.Equal(contract.OriginalValue, first.TotalAmount + second.TotalAmount);
        var summary = await Procurement.SummaryAsync(admin, project.Id);
        Assert.True(summary.AcceptanceReconciled);
        Assert.Equal(contract.OriginalValue, summary.AcceptanceIncurredLedger);
    }

    [Fact]
    public async Task Purchase_orders_from_an_award_with_quotation_costs_carry_adjustment_lines_spread_over_partial_orders()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id);
        var steel = await Commercial.ActiveMaterialAsync(admin, "Thép D22");
        var (a, portalA) = await Commercial.SupplierAsync(f, admin, "NCC Thép điều chỉnh");
        var rfq = await admin.OkAsync(admin.PostAsync<RfqDetail>("/api/rfqs", new
        {
            projectId = project.Id, title = "Thép D22", rfqType = "MATERIAL", deadlineAt = DateTime.UtcNow.AddDays(3), currencyCode = "VND",
            lines = new[] { new { materialId = steel.Id, quantity = 10_000m } },
        }));
        // 155.000.000 + VAT 15.500.000 + shipping 2.200.000 + other 1.100.000 − discount 5.500.000 = 168.300.000
        var award = await Procurement.AwardAsync(admin, director, rfq, a.PartnerId, portalA, 15_500m,
            Commercial.Quote(rfq, 15_500m, shippingCost: 2_200_000m, otherCost: 1_100_000m, discountAmount: 5_500_000m));
        Assert.Equal(168_300_000m, award.AwardedAmount);

        // first order: 4.000 kg (40% of the award value) → 40% of each quoted amount
        var po1 = await admin.OkAsync(admin.PostAsync<PoDetail>($"/api/purchase-orders/from-award/{award.Id}", new { }));
        Assert.Equal(168_300_000m, po1.TotalAmount); // the whole award at once equals the award total
        var l1 = po1.Lines.Single();
        po1 = await admin.OkAsync(admin.PutAsync<PoDetail>($"/api/purchase-orders/{po1.Id}", new
        {
            projectId = project.Id, supplierPartnerId = a.PartnerId, rfqAwardId = award.Id, currencyCode = "VND", rowVersion = po1.RowVersion,
            lines = new[] { new { materialId = steel.Id, quantity = 4_000m, unitPrice = l1.UnitPrice, vatRate = l1.VatRate, awardLineId = l1.AwardLineId } },
        }));
        Assert.Equal(15_500m, po1.Lines.Single().UnitPrice);
        Assert.Equal(new[] { ("DISCOUNT", -2_200_000m, -2_000_000m), ("SHIPPING", 880_000m, 800_000m), ("OTHER", 440_000m, 400_000m) },
            po1.Adjustments.Select(x => (x.AdjustmentType, x.GrossAmount, x.Amount)).ToArray());
        Assert.Equal((61_200_000m, 6_120_000m), (po1.SubtotalAmount, po1.VatAmount));

        // second order: the rest, closing exactly on the quoted amounts
        var po2 = await admin.OkAsync(admin.PostAsync<PoDetail>($"/api/purchase-orders/from-award/{award.Id}", new { }));
        Assert.Equal(6_000m, po2.Lines.Single().Quantity);
        Assert.Equal(new[] { ("DISCOUNT", -3_300_000m, -3_000_000m), ("SHIPPING", 1_320_000m, 1_200_000m), ("OTHER", 660_000m, 600_000m) },
            po2.Adjustments.Select(x => (x.AdjustmentType, x.GrossAmount, x.Amount)).ToArray());
        Assert.Equal(award.AwardedAmount, po1.TotalAmount + po2.TotalAmount);
        Assert.Equal(153_000_000m, po1.SubtotalAmount + po2.SubtotalAmount);

        // approval commits the order value including its adjustment lines
        po1 = await admin.OkAsync(admin.PostAsync<PoDetail>($"/api/purchase-orders/{po1.Id}/submit", null));
        await Commercial.ApproveAsync(director, po1.WorkflowInstanceId!.Value);
        po1 = await admin.OkAsync(admin.GetAsync<PoDetail>($"/api/purchase-orders/{po1.Id}"));
        Assert.Equal(("APPROVED", 61_200_000m), (po1.Status, po1.LedgerCommitted));
        var summary = await Procurement.SummaryAsync(admin, project.Id);
        Assert.True(summary.PoReconciled);
        Assert.Equal(61_200_000m, summary.CommittedCost);

        // the supplier sees the adjustment lines of a sent order in the portal
        await admin.OkAsync(admin.PostAsync<PoDetail>($"/api/purchase-orders/{po1.Id}/send", null));
        var portalPo = await portalA.OkAsync(portalA.GetAsync<PortalPoDetail>($"/api/portal/purchase-orders/{po1.Id}"));
        Assert.Equal(3, portalPo.Adjustments.Count);
        Assert.Equal(po1.TotalAmount, portalPo.TotalAmount);
    }

    [Fact]
    public void Adjustments_split_over_vat_rates_and_partial_shares_close_on_the_quoted_amount()
    {
        var lines = new List<(decimal, decimal)> { (100_000_000m, 10m), (50_000_000m, 8m) };
        var built = AwardAdjustments.Build([(AwardAdjustments.Discount, -16_400_000m)], lines, 0, null);
        Assert.Equal(2, built.Count);
        Assert.Equal(-16_400_000m, built.Sum(x => x.GrossAmount));
        Assert.All(built, x => Assert.Equal(Math.Round(x.GrossAmount / (1 + x.VatRate / 100m), 0), x.Amount));

        var quoted = new List<(string, decimal)> { (AwardAdjustments.Shipping, 1_000_000m) };
        var first = AwardAdjustments.Share(quoted, 300m, 0m, 100m, new Dictionary<string, decimal>(), 0);
        Assert.Equal(333_333m, first.Single().Gross);
        var last = AwardAdjustments.Share(quoted, 300m, 100m, 200m, new Dictionary<string, decimal> { [AwardAdjustments.Shipping] = 333_333m }, 0);
        Assert.Equal(666_667m, last.Single().Gross);
    }
}

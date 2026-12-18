using System.Net;
using Conbase.Application.Estimates;
using Conbase.Application.Sales;
using Conbase.Application.Tenders;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Construction estimation – phase 6 (docs/19 §5.8, V079): an internal estimate taken from the contract estimate keeps the contract line of every line
/// (the contract estimate is never changed) and shows the planned margin line by line and against the target cost; tender pricing scenarios with a
/// commercial discount; the internal bid floor requested by one person and approved by another, enforced when a price is sent to approval, with
/// exceptions. Prices here are test values.
/// </summary>
[Collection("api")]
public class InternalEstimateBidFloorTests(ConbaseFactory f)
{
    private static object Row(string key, string itemNo, string type, string desc, long? uomId = null, decimal qty = 0, decimal price = 0, int sort = 0,
        string? parentKey = null) =>
        new { key, itemNo, itemType = type, description = desc, uomId, quantity = qty, unitPrice = price, sortOrder = sort, parentKey };

    [Fact]
    public async Task Internal_estimate_from_the_contract_estimate_shows_the_planned_margin_and_never_changes_the_contract()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var qsUser = await TestData.CreateUserAsync(f, admin, "qsi", [("QS", "PROJECT", project.Id)]);
        var qs = await f.LoginAsync(qsUser.UserName, TestData.Password);
        var m3 = (await Commercial.CatalogAsync(admin)).Uoms.Single(u => u.UomCode == "M3").Id;

        // contract estimate: 2 sections, 3 lines = 100 × 1 000 000 + 50 × 400 000 + 20 × 500 000 = 130 000 000
        var contractFile = await qs.OkAsync(qs.PostAsync<EstimateFileDetail>("/api/estimate-files",
            new { fileName = "Dự toán hợp đồng", fileType = "CONTRACT", projectId = project.Id, currencyCode = "VND" }));
        var contractBoq = contractFile.Versions.Single().BoqId;
        var sheet = await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{contractBoq}/sheet"));
        await qs.OkAsync(qs.PostAsync<BoqBatchResult>($"/api/boqs/{contractBoq}/items/batch", new
        {
            baseRevision = sheet.ContentRevision,
            upserts = new[]
            {
                Row("s1", "1", "SECTION", "Phần móng", sort: 1),
                Row("c1", "1.1", "WORK", "Bê tông móng", m3, 100m, 1_000_000m, 2, "s1"),
                Row("c2", "1.2", "WORK", "Cốt thép móng", m3, 50m, 400_000m, 3, "s1"),
                Row("s2", "2", "SECTION", "Phần thân", sort: 4),
                Row("c3", "2.1", "WORK", "Xây tường", m3, 20m, 500_000m, 5, "s2"),
            },
        }));
        var contractBefore = await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{contractBoq}/sheet"));
        Assert.Equal(130_000_000m, contractBefore.TotalAmount);

        // internal dossier: the contract version is offered as a source; only an INTERNAL dossier takes it
        var internalFile = await qs.OkAsync(qs.PostAsync<EstimateFileDetail>("/api/estimate-files",
            new { fileName = "Dự toán thi công nội bộ", fileType = "INTERNAL", projectId = project.Id, currencyCode = "VND" }));
        var sources = await qs.OkAsync(qs.GetAsync<List<ContractSourceDto>>($"/api/estimate-files/{internalFile.Id}/contract-sources"));
        Assert.Contains(sources, s => s.BoqId == contractBoq && s.Items == 3);
        Assert.Empty(await qs.OkAsync(qs.GetAsync<List<ContractSourceDto>>($"/api/estimate-files/{contractFile.Id}/contract-sources")));
        Assert.Equal(HttpStatusCode.BadRequest, (await qs.PostAsync<EstimateFileDetail>($"/api/estimate-files/{contractFile.Id}/variants",
            new { variantCode = "B", fromContractBoqId = contractBoq })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await qs.PostAsync<EstimateFileDetail>($"/api/estimate-files/{internalFile.Id}/variants",
            new { variantCode = "B", fromContractBoqId = internalFile.Versions.Single().BoqId })).Status);

        var withB = await qs.OkAsync(qs.PostAsync<EstimateFileDetail>($"/api/estimate-files/{internalFile.Id}/variants",
            new { variantCode = "B", variantName = "Từ hợp đồng", fromContractBoqId = contractBoq }));
        var internalBoq = withB.Versions.Single(v => v.VariantCode == "B");
        Assert.Equal(130_000_000m, internalBoq.TotalAmount);
        Assert.Contains("hợp đồng", internalBoq.RevisionNote);

        // margin right after the copy: 0 on every line
        var margin = await qs.OkAsync(qs.GetAsync<ContractMargin>($"/api/boqs/{internalBoq.BoqId}/contract-margin"));
        Assert.Equal((3, 0, 0), (margin.Matched, margin.Added, margin.Missing));
        Assert.Equal(0m, margin.Margin);

        // the estimator re-prices concrete, removes masonry, adds dewatering (method); the contract estimate stays as it was
        var own = await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{internalBoq.BoqId}/sheet"));
        var concrete = own.Rows.Single(r => r.ItemNo == "1.1");
        var masonry = own.Rows.Single(r => r.ItemNo == "2.1");
        var foundation = own.Rows.Single(r => r.ItemNo == "1");
        await qs.OkAsync(qs.PostAsync<BoqBatchResult>($"/api/boqs/{internalBoq.BoqId}/items/batch", new
        {
            baseRevision = own.ContentRevision,
            deletes = new[] { masonry.Id },
            upserts = new object[]
            {
                new { id = concrete.Id, key = (string?)null, itemNo = "1.1", itemType = "WORK", description = concrete.Description, uomId = m3, quantity = 100m,
                    unitPrice = 900_000m, sortOrder = concrete.SortOrder, parentItemId = foundation.Id },
                new { id = (long?)null, key = "a1", itemNo = "1.3", itemType = "WORK", description = "Bơm hút nước hố móng", uomId = m3, quantity = 1m,
                    unitPrice = 3_000_000m, sortOrder = 9, parentItemId = foundation.Id },
            },
        }));
        Assert.Equal(130_000_000m, (await qs.OkAsync(qs.GetAsync<BoqSheet>($"/api/boqs/{contractBoq}/sheet"))).TotalAmount);

        margin = await qs.OkAsync(qs.GetAsync<ContractMargin>($"/api/boqs/{internalBoq.BoqId}/contract-margin"));
        // internal = 90 000 000 + 20 000 000 + 3 000 000 = 113 000 000; margin = 17 000 000 (13,08 %)
        Assert.Equal(130_000_000m, margin.ContractAmount);
        Assert.Equal(113_000_000m, margin.Amount);
        Assert.Equal(17_000_000m, margin.Margin);
        Assert.Equal(13.08m, margin.MarginPct);
        Assert.Equal((2, 1, 1), (margin.Matched, margin.Added, margin.Missing));
        var rows = margin.Sections.SelectMany(s => s.Rows).ToList();
        var c1 = rows.Single(r => r.ItemNo == "1.1");
        Assert.Equal(("MATCHED", 10_000_000m, 10m), (c1.Kind, c1.Margin, c1.MarginPct!.Value));
        var added = rows.Single(r => r.Kind == "ADDED");
        Assert.Equal(-3_000_000m, added.Margin);
        var missing = rows.Single(r => r.Kind == "MISSING");
        Assert.Equal(("2.1", 10_000_000m), (missing.ItemNo, missing.ContractAmount));
        Assert.Contains(margin.Sections, s => s.SectionName == "Phần thân" && s.Margin == 10_000_000m);
        Assert.Contains(margin.Notes, n => n.Contains("chưa có trong dự toán nội bộ"));

        // target cost: QS sets it on the draft; margin at target
        Assert.Equal(HttpStatusCode.BadRequest, (await qs.PutAsync<TargetCostResult>($"/api/boqs/{internalBoq.BoqId}/target-cost", new { targetCost = -1m })).Status);
        await qs.OkAsync(qs.PutAsync<TargetCostResult>($"/api/boqs/{internalBoq.BoqId}/target-cost", new { targetCost = 110_000_000m }));
        margin = await qs.OkAsync(qs.GetAsync<ContractMargin>($"/api/boqs/{internalBoq.BoqId}/contract-margin"));
        Assert.Equal((110_000_000m, 3_000_000m, 20_000_000m), (margin.TargetCost!.Value, margin.TargetGap!.Value, margin.MarginAtTarget!.Value));
        // target cost only on internal estimates
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await qs.PutAsync<TargetCostResult>($"/api/boqs/{contractBoq}/target-cost", new { targetCost = 1m })).Status);
        // a BOQ not made from a contract has no margin
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await qs.GetAsync<ContractMargin>($"/api/boqs/{contractBoq}/contract-margin")).Status);

        // a new version of the internal estimate keeps the contract link, the target and the line references
        await director.OkAsync(director.PostAsync<BoqDetail>($"/api/boqs/{internalBoq.BoqId}/approve", null));
        var v2 = await qs.OkAsync(qs.PostAsync<BoqDetail>($"/api/boqs/{internalBoq.BoqId}/versions", new { revisionNote = "Điều chỉnh biện pháp" }));
        var m2 = await qs.OkAsync(qs.GetAsync<ContractMargin>($"/api/boqs/{v2.Id}/contract-margin"));
        Assert.Equal((17_000_000m, 110_000_000m, 2), (m2.Margin, m2.TargetCost!.Value, m2.Matched));

        // outsiders see nothing
        var other = await f.LoginAsync((await TestData.CreateUserAsync(f, admin, "qso", [("QS", "PROJECT", (await Fin.ActiveProjectAsync(f, admin, director)).Id)])).UserName,
            TestData.Password);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync<ContractMargin>($"/api/boqs/{internalBoq.BoqId}/contract-margin")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync<List<ContractSourceDto>>($"/api/estimate-files/{internalFile.Id}/contract-sources")).Status);
    }

    [Fact]
    public async Task Bid_floor_is_approved_by_another_person_and_a_price_below_it_needs_an_approved_exception()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var investor = (await TestData.CreateInvestorAsync(admin)).Id;
        var tender = await admin.OkAsync(admin.PostAsync<TenderDetail>("/api/tenders", new
        {
            packageName = "Gói thầu giá sàn", investorPartnerId = investor, estimatedValue = 5_000_000_000m, plannedBudget = 0m, bidSecurityAmount = 0m,
            submissionDeadline = DateTime.UtcNow.AddDays(20), contractType = "LUMP_SUM",
        }));
        var url = $"/api/tenders/{tender.Id}";
        var qs = await f.LoginAsync((await TestData.CreateUserAsync(f, admin, "qsf", [("QS", "COMPANY", null)])).UserName, TestData.Password);
        var sales = await f.LoginAsync((await TestData.CreateUserAsync(f, admin, "slf", [("SALES", "COMPANY", null)])).UserName, TestData.Password);

        // scenario with a 3 % commercial discount: list = 4 000 000 000 × 1,1 = 4 400 000 000; discount 132 000 000; price 4 268 000 000; VAT 8 %
        var body = new
        {
            scenarioName = "Cạnh tranh", scenarioType = "COMPETITIVE", estimateId = (long?)null, rowVersion = (string?)null,
            lines = new[] { new { component = "MATERIAL", amount = 4_000_000_000m, note = (string?)null } },
            companyOverheadPct = 0m, contingencyPct = 0m, insurancePct = 0m, profitPct = 10m, vatPct = 8m, commercialDiscountPct = 3m, note = (string?)null,
        };
        Assert.Equal(HttpStatusCode.BadRequest, (await qs.PostAsync<PricingScenarioDto>($"{url}/pricing-scenarios", body with { commercialDiscountPct = 60m })).Status);
        var sc = await qs.OkAsync(qs.PostAsync<PricingScenarioDto>($"{url}/pricing-scenarios", body));
        Assert.Equal((4_400_000_000m, 132_000_000m, 4_268_000_000m, 268_000_000m), (sc.Figures.ListPriceExclVat, sc.Figures.Discount, sc.Figures.PriceExclVat, sc.Figures.Profit));
        Assert.Equal(6.28m, sc.Figures.MarginPct);
        Assert.Equal(4_609_440_000m, sc.Figures.BidPrice);
        Assert.Equal(3m, sc.CommercialDiscountPct);
        Assert.False(sc.BelowFloor);
        var plain = Pricing.Compute(new Dictionary<string, decimal> { ["MATERIAL"] = 4_000_000_000m }, 0, 0, 0, 10m, 8m);
        Assert.Equal((0m, 4_400_000_000m, 4_400_000_000m), (plain.Discount, plain.ListPriceExclVat, plain.PriceExclVat));

        // floor: QS proposes, sales cannot, QS cannot approve (no permission), the requester never approves own request
        var floorBody = new { amount = 4_700_000_000m, basis = "Giá thành nội bộ + chi phí chung tối thiểu", scenarioId = (long?)sc.Id };
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.PostAsync<BidFloorOverview>($"{url}/bid-floor", floorBody)).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await qs.PostAsync<BidFloorOverview>($"{url}/bid-floor", floorBody with { basis = " " })).Status);
        var ov = await qs.OkAsync(qs.PostAsync<BidFloorOverview>($"{url}/bid-floor", floorBody));
        Assert.NotNull(ov.Pending);
        Assert.Null(ov.Current);
        Assert.Equal(HttpStatusCode.Conflict, (await qs.PostAsync<BidFloorOverview>($"{url}/bid-floor", floorBody)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await qs.PostAsync<BidFloorOverview>($"/api/bid-floors/{ov.Pending!.Id}/approve",
            new { rowVersion = ov.Pending.RowVersion })).Status);
        // the database refuses a decision by the requester even if the service were bypassed
        await using (var db = new SqlConnection(f.ConnectionString))
            await Assert.ThrowsAsync<SqlException>(() => db.ExecuteAsync(
                "UPDATE tnd.BidFloor SET Status = N'APPROVED', DecidedBy = RequestedBy, DecidedAt = SYSUTCDATETIME() WHERE Id = @id", new { id = ov.Pending.Id }));
        // the admin (who has the approve permission) asks for an exception... not before a floor is in force
        Assert.Equal("NO_FLOOR", (await admin.PostAsync<BidFloorOverview>($"{url}/bid-floor/exceptions", new { amount = 1m, basis = "x" })).Error!.Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await director.PostAsync<BidFloorOverview>($"/api/bid-floors/{ov.Pending.Id}/reject",
            new { rowVersion = ov.Pending.RowVersion })).Status);
        ov = await director.OkAsync(director.PostAsync<BidFloorOverview>($"/api/bid-floors/{ov.Pending.Id}/approve",
            new { note = "Đồng ý", rowVersion = ov.Pending.RowVersion }));
        Assert.Equal((4_700_000_000m, "APPROVED"), (ov.Current!.Amount, ov.Current.Status));
        Assert.Equal(4_700_000_000m, ov.LowestAllowed);

        // the scenario is now below the floor: flagged, and proposing it is refused
        var pricing = await qs.OkAsync(qs.GetAsync<TenderPricingDto>($"{url}/pricing"));
        Assert.True(pricing.Scenarios.Single(s => s.Id == sc.Id).BelowFloor);
        Assert.Contains(pricing.Notes, n => n.Contains("Giá sàn nội bộ"));
        var refused = await admin.PostAsync<TenderDetail>($"/api/pricing-scenarios/{sc.Id}/propose-price", new { discountPct = 0m });
        Assert.Equal("BID_BELOW_FLOOR", refused.Error!.Code);
        // the same rule on the manual price submission
        Assert.Equal("BID_BELOW_FLOOR", (await admin.PostAsync<TenderDetail>($"{url}/price-revisions",
            new { estimateId = (long?)null, bidPrice = 4_000_000_000m, discountPct = 0m, reason = "Tay" })).Error!.Code);

        // exception: must be under the floor; another person approves; then the proposal goes through with the scenario's own discount
        Assert.Equal(HttpStatusCode.BadRequest, (await qs.PostAsync<BidFloorOverview>($"{url}/bid-floor/exceptions",
            new { amount = 4_800_000_000m, basis = "Chiến lược" })).Status);
        ov = await qs.OkAsync(qs.PostAsync<BidFloorOverview>($"{url}/bid-floor/exceptions",
            new { amount = 4_600_000_000m, basis = "Chủ đầu tư chiến lược, gói thầu mở thị trường", scenarioId = (long?)sc.Id }));
        var exc = ov.Exceptions.Single(e => e.Status == "PENDING");
        ov = await director.OkAsync(director.PostAsync<BidFloorOverview>($"/api/bid-floors/{exc.Id}/approve", new { rowVersion = exc.RowVersion }));
        Assert.Equal(4_600_000_000m, ov.LowestAllowed);
        pricing = await qs.OkAsync(qs.GetAsync<TenderPricingDto>($"{url}/pricing"));
        var flagged = pricing.Scenarios.Single(s => s.Id == sc.Id);
        Assert.True(flagged.BelowFloor && flagged.FloorExceptionCovers);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<TenderDetail>($"/api/pricing-scenarios/{sc.Id}/propose-price",
            new { discountPct = 5m })).Status);
        var proposed = await admin.OkAsync(admin.PostAsync<TenderDetail>($"/api/pricing-scenarios/{sc.Id}/propose-price", new { discountPct = 0m }));
        var rev = Assert.Single(proposed.Revisions);
        Assert.Equal((4_609_440_000m, 3m), (rev.BidPrice, rev.DiscountPct));

        // a new approved floor supersedes the old one and its exceptions; the requester can never approve own request
        ov = await admin.OkAsync(admin.PostAsync<BidFloorOverview>($"{url}/bid-floor", floorBody with { amount = 4_500_000_000m }));
        var pend = ov.Pending!;
        Assert.Equal(HttpStatusCode.Forbidden, (await qs.PostAsync<BidFloorOverview>($"/api/bid-floors/{pend.Id}/cancel", new { rowVersion = pend.RowVersion })).Status);
        Assert.Equal("SELF_APPROVAL", (await admin.PostAsync<BidFloorOverview>($"/api/bid-floors/{pend.Id}/approve", new { rowVersion = pend.RowVersion })).Error!.Code);
        ov = await director.OkAsync(director.PostAsync<BidFloorOverview>($"/api/bid-floors/{pend.Id}/approve", new { rowVersion = pend.RowVersion }));
        Assert.Equal(4_500_000_000m, ov.Current!.Amount);
        Assert.Empty(ov.Exceptions);
        Assert.Contains(ov.History, h => h.Kind == "FLOOR" && h.Status == "SUPERSEDED");
        Assert.Contains(ov.History, h => h.Kind == "EXCEPTION" && h.Status == "SUPERSEDED");

        // floors are price data: hidden from roles without pricing view
        var viewer = await f.LoginAsync((await TestData.CreateUserAsync(f, admin, "vwf", [("VIEWER", "COMPANY", null)])).UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync<BidFloorOverview>($"{url}/bid-floor")).Status);
    }
}

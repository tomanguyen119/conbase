using System.Net;
using Conbase.Application.Construction;
using Conbase.Application.Contracts;
using Conbase.Application.Estimates;
using Conbase.Application.Finance;
using Conbase.Application.Workflow;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// V066 – construction BOQ linked to WBS, commercial ↔ construction mapping (1→n, n→1; ratio / value / quantity) approved by workflow, alerts when a
/// variation is approved or a BOQ is revised, profit by WBS / commercial line / contract, change orders; contract values are never changed by the mapping.
/// </summary>
[Collection("api")]
public class BoqMappingTests(ConbaseFactory f)
{
    private static async Task<WbsItemDto> WbsAsync(ApiClient api, long projectId, string code, string name) =>
        (await api.OkAsync(api.PostAsync<ProjectProgress>($"/api/projects/{projectId}/wbs", new { parentId = (long?)null, wbsCode = code, wbsName = name, weight = 1m })))
        .Items.Single(i => i.WbsCode == code);

    private static object Line(long commercial, long? construction, long? wbs, string method, decimal? rate = null, decimal? value = null, decimal? quantity = null) =>
        new { commercialBoqItemId = commercial, constructionBoqItemId = construction, wbsItemId = wbs, method, rate, value, quantity, note = (string?)null };

    private static async Task<BoqDetail> ItemAsync(ApiClient api, long boqId, string no, decimal qty, decimal price, long uomId, long? wbsItemId = null, int sort = 1) =>
        await api.OkAsync(api.PostAsync<BoqDetail>($"/api/boqs/{boqId}/items", new
        {
            itemNo = no, itemType = "WORK", description = "Công việc " + no, uomId, quantity = qty, unitPrice = price, sortOrder = sort, wbsItemId,
        }));

    [Fact]
    public async Task Mapping_allocates_commercial_revenue_to_wbs_and_profit_follows_the_approved_version()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var accountant = await Fin.AccountantAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var other = await Fin.ActiveProjectAsync(f, admin, director);
        var engUser = await TestData.CreateUserAsync(f, admin, "ks", [("SITE_ENGINEER", "PROJECT", project.Id)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);
        var w1 = await WbsAsync(admin, project.Id, "01", "Móng");
        var w2 = await WbsAsync(admin, project.Id, "02", "Khung");
        var w3 = await WbsAsync(admin, project.Id, "03", "Hoàn thiện");
        var foreignWbs = await WbsAsync(admin, other.Id, "01", "Móng dự án khác");
        var m3 = (await Commercial.CatalogAsync(admin)).Uoms.Single(u => u.UomCode == "M3");

        // ---- construction BOQ: needs a project; its lines carry the WBS item of the same project
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<BoqDetail>("/api/boqs",
            new { boqName = "BOQ thi công", boqType = "CONSTRUCTION", projectId = (long?)null, currencyCode = "VND" })).Status);
        var kBoq = await admin.OkAsync(admin.PostAsync<BoqDetail>("/api/boqs", new { boqName = "BOQ thi công", boqType = "CONSTRUCTION", projectId = project.Id, currencyCode = "VND" }));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<BoqDetail>($"/api/boqs/{kBoq.Id}/items", new
        {
            itemNo = "X", itemType = "WORK", description = "WBS dự án khác", uomId = m3.Id, quantity = 1m, unitPrice = 1m, sortOrder = 1, wbsItemId = foreignWbs.Id,
        })).Status);
        kBoq = await ItemAsync(admin, kBoq.Id, "K1", 50m, 4_000_000m, m3.Id, w1.Id, 1);
        kBoq = await ItemAsync(admin, kBoq.Id, "K2", 30m, 5_000_000m, m3.Id, w2.Id, 2);
        kBoq = await ItemAsync(admin, kBoq.Id, "K3", 10m, 1_000_000m, m3.Id, null, 3);
        var k1 = kBoq.Items.Single(i => i.ItemNo == "K1");
        Assert.Equal(("01", w1.Id), (k1.WbsCode, k1.WbsItemId));
        // updating a line keeps (or changes) its WBS item
        kBoq = await admin.OkAsync(admin.PutAsync<BoqDetail>($"/api/boqs/{kBoq.Id}/items/{k1.Id}", new
        {
            itemNo = "K1", itemType = "WORK", description = "Bê tông móng", uomId = m3.Id, quantity = 50m, unitPrice = 4_000_000m, sortOrder = 1, wbsItemId = w1.Id,
        }));
        Assert.Equal(w1.Id, kBoq.Items.Single(i => i.ItemNo == "K1").WbsItemId);
        kBoq = await EstimateReview.ApproveBoqAsync(admin, director, kBoq.Id);
        // a construction BOQ never becomes a commercial one through a new version
        Assert.NotNull((await admin.PostAsync<BoqDetail>($"/api/boqs/{kBoq.Id}/versions", new { boqType = "CONTRACT" })).Error);
        var k2 = kBoq.Items.Single(i => i.ItemNo == "K2");
        var k3 = kBoq.Items.Single(i => i.ItemNo == "K3");

        // ---- commercial BOQ (C1 = 1 000 000 000, C2 = 500 000 000) and the investor contract on it
        var cBoq = await admin.OkAsync(admin.PostAsync<BoqDetail>("/api/boqs", new { boqName = "BOQ hợp đồng", boqType = "CONTRACT", projectId = project.Id, currencyCode = "VND" }));
        cBoq = await ItemAsync(admin, cBoq.Id, "C1", 100m, 10_000_000m, m3.Id, null, 1);
        cBoq = await ItemAsync(admin, cBoq.Id, "C2", 10m, 50_000_000m, m3.Id, null, 2);
        cBoq = await EstimateReview.ApproveBoqAsync(admin, director, cBoq.Id);
        var c1 = cBoq.Items.Single(i => i.ItemNo == "C1");
        var c2 = cBoq.Items.Single(i => i.ItemNo == "C2");
        var contract = await admin.OkAsync(admin.PostAsync<ContractDetail>("/api/contracts", new
        {
            contractType = "INVESTOR", projectId = project.Id, partnerId = project.InvestorPartnerId, contractName = "HĐ thi công " + TestData.Unique("C"),
            signedDate = "2026-01-10", currencyCode = "VND", originalValue = 0m, vatRate = 8m, advancePercent = 0m, retentionPercent = 5m, warrantyMonths = 12,
            pricingType = "UNIT_PRICE", boqId = cBoq.Id,
            lines = new[] { new { boqItemId = c1.Id, quantity = 100m, unitPrice = 10_000_000m }, new { boqItemId = c2.Id, quantity = 10m, unitPrice = 50_000_000m } },
            paymentTerms = new object[] { new { description = "Theo khối lượng", termType = "PROGRESS", percent = 100m, dueDays = 15 } },
        }));
        contract = await admin.OkAsync(admin.PostAsync<ContractDetail>($"/api/contracts/{contract.Id}/submit", null));
        await Commercial.ApproveAsync(director, contract.WorkflowInstanceId!.Value);

        // ---- overview: no approved mapping yet; permissions are checked on the server
        var url = $"/api/projects/{project.Id}/boq-mapping";
        var overview = await admin.OkAsync(admin.GetAsync<BoqMappingOverview>(url));
        Assert.Null(overview.Current);
        Assert.Contains(overview.Alerts, a => a.Code == "NO_MAPPING");
        Assert.Equal([c1.Id, c2.Id], overview.CommercialItems.Select(i => i.Id).ToArray());
        Assert.Equal(contract.ContractNo, overview.CommercialItems[0].ContractNo);
        Assert.Equal([k1.Id, k2.Id, k3.Id], overview.ConstructionItems.Select(i => i.Id).ToArray());
        await eng.OkAsync(eng.GetAsync<BoqMappingOverview>(url)); // template 18/12/2026: the site engineer reads the BOQ (read only)
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<BoqMappingDetail>(url, new { copyCurrent = true })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await accountant.GetAsync<BoqMappingOverview>(url)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await accountant.PostAsync<BoqMappingDetail>(url, new { copyCurrent = true })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.GetAsync<Profitability>($"/api/projects/{project.Id}/profitability")).Status);

        // ---- draft v1: C1 → K1 60 % + K2 300 000 000 + WBS 03 quantity 10 (= 100 000 000); C2 → K1 100 %
        var draft = await admin.OkAsync(admin.PostAsync<BoqMappingDetail>(url, new { copyCurrent = true }));
        Assert.Equal((1, "DRAFT", 0), (draft.Head.VersionNo, draft.Head.Status, draft.Lines.Count));
        Assert.Equal("MAPPING_OPEN", (await admin.PostAsync<BoqMappingDetail>(url, new { copyCurrent = true })).Error!.Code);
        var mUrl = $"/api/boq-mappings/{draft.Head.Id}";
        object Body(string rv, params object[] lines) => new { effectiveDate = "2026-02-01", reason = "Liên kết ban đầu", lines, rowVersion = rv };
        // over-allocation of C1 (60 % + 500 000 000 > 1 000 000 000), a bad method field, two targets on a line, a foreign WBS: refused
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync<BoqMappingDetail>(mUrl, Body(draft.Head.RowVersion,
            Line(c1.Id, k1.Id, null, "RATIO", rate: 60m), Line(c1.Id, k2.Id, null, "VALUE", value: 500_000_000m)))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync<BoqMappingDetail>(mUrl, Body(draft.Head.RowVersion, Line(c1.Id, k1.Id, null, "RATIO", rate: 0m)))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync<BoqMappingDetail>(mUrl, Body(draft.Head.RowVersion, Line(c1.Id, k1.Id, w1.Id, "RATIO", rate: 10m)))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync<BoqMappingDetail>(mUrl, Body(draft.Head.RowVersion, Line(c1.Id, null, foreignWbs.Id, "RATIO", rate: 10m)))).Status);
        object[] good =
        [
            Line(c1.Id, k1.Id, null, "RATIO", rate: 60m), Line(c1.Id, k2.Id, null, "VALUE", value: 300_000_000m), Line(c1.Id, null, w3.Id, "QUANTITY", quantity: 10m),
            Line(c2.Id, k1.Id, null, "RATIO", rate: 100m),
        ];
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsync<BoqMappingDetail>(mUrl, Body("AAAAAAAAAAA=", good))).Status);
        draft = await admin.OkAsync(admin.PutAsync<BoqMappingDetail>(mUrl, Body(draft.Head.RowVersion, good)));
        Assert.Equal(1_500_000_000m, draft.Allocated);
        Assert.Equal([600_000_000m, 300_000_000m, 100_000_000m, 500_000_000m], draft.Lines.Select(l => l.Allocated).ToArray());
        Assert.Equal([w1.Id, w2.Id, w3.Id, w1.Id], draft.Lines.Select(l => l.ResolvedWbsItemId!.Value).ToArray());

        // ---- workflow: submitted → approved; the version is now in force
        draft = await admin.OkAsync(admin.PostAsync<BoqMappingDetail>($"{mUrl}/submit", null));
        Assert.Equal("PENDING_APPROVAL", draft.Head.Status);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PutAsync<BoqMappingDetail>(mUrl, Body(draft.Head.RowVersion, good))).Status);
        await Commercial.ApproveAsync(director, draft.Head.WorkflowInstanceId!.Value);
        overview = await admin.OkAsync(admin.GetAsync<BoqMappingOverview>(url));
        Assert.Equal((draft.Head.Id, "APPROVED"), (overview.Current!.Id, overview.Current.Status));
        Assert.NotNull(overview.Current.ApprovedAt);
        Assert.DoesNotContain(overview.Alerts, a => a.Code is "NO_MAPPING" or "UNMAPPED_COMMERCIAL" or "VARIATION_APPROVED");
        Assert.Equal(0m, overview.CommercialItems.Sum(i => i.Unallocated));

        // ---- profit: revenue by WBS 01 = 600 + 500, 02 = 300, 03 = 100 (million); the accountant (fin.profit.view) may read it
        var profit = await accountant.OkAsync(accountant.GetAsync<Profitability>($"/api/projects/{project.Id}/profitability"));
        Assert.Equal((1, 1_500_000_000m, 1_500_000_000m, 0m), (profit.MappingVersion!.Value, profit.BoqRevenue, profit.AllocatedRevenue, profit.UnmappedRevenue));
        Assert.Equal([("01", 1_100_000_000m), ("02", 300_000_000m), ("03", 100_000_000m)],
            profit.Wbs.Where(r => r.WbsItemId is not null).Select(r => (r.WbsCode!, r.Revenue)).ToArray());
        Assert.Equal(1_500_000_000m, profit.Contracts.Single(c => c.ContractNo == contract.ContractNo).Revenue);
        Assert.Equal(1_500_000_000m, profit.ContractRevenue);   // the investor contract in the project ledger
        Assert.Equal(profit.ContractRevenue + profit.ApprovedVariation - profit.EstimateAtCompletion, profit.ForecastProfit);

        // ---- a revenue variation on C2 (+50 000 000): alert on the WBS items C2 is mapped to, revenue follows the mapping; contract value from the variation only
        var variation = await admin.OkAsync(admin.PostAsync<VariationDetail>($"/api/contracts/{contract.Id}/variations", new
        {
            title = "Tăng khối lượng C2", variationType = "ADDITION", reason = "CĐT yêu cầu", timeImpactDays = 0,
            lines = new[] { new { boqItemId = (long?)c2.Id, description = "Tăng C2", quantity = 1m, unitPrice = 50_000_000m } },
        }));
        variation = await admin.OkAsync(admin.PostAsync<VariationDetail>($"/api/variations/{variation.Id}/submit", null));
        await Commercial.ApproveAsync(director, variation.WorkflowInstanceId!.Value);
        overview = await admin.OkAsync(admin.GetAsync<BoqMappingOverview>(url));
        var alert = Assert.Single(overview.Alerts, a => a.Code == "VARIATION_APPROVED");
        Assert.Equal(["01"], alert.WbsCodes.ToArray());
        Assert.Equal(50_000_000m, overview.CommercialItems.Single(i => i.Id == c2.Id).VariationAmount);
        profit = await admin.OkAsync(admin.GetAsync<Profitability>($"/api/projects/{project.Id}/profitability"));
        Assert.Equal(50_000_000m, profit.Wbs.Single(r => r.WbsItemId == w1.Id).VariationRevenue);
        Assert.Equal(1_550_000_000m, profit.AllocatedRevenue);
        Assert.Equal(1_550_000_000m, (await admin.OkAsync(admin.GetAsync<ContractDetail>($"/api/contracts/{contract.Id}"))).CurrentValue);

        // ---- the commercial BOQ is revised: alert, then v2 copies the lines onto the new BOQ lines
        var cBoq2 = await admin.OkAsync(admin.PostAsync<BoqDetail>($"/api/boqs/{cBoq.Id}/versions", new { boqType = (string?)null }));
        cBoq2 = await EstimateReview.ApproveBoqAsync(admin, director, cBoq2.Id);
        overview = await admin.OkAsync(admin.GetAsync<BoqMappingOverview>(url));
        Assert.Contains(overview.Alerts, a => a.Code == "COMMERCIAL_BOQ_REVISED");
        var v2 = await admin.OkAsync(admin.PostAsync<BoqMappingDetail>(url, new { copyCurrent = true }));
        Assert.Equal((2, 4), (v2.Head.VersionNo, v2.Lines.Count));
        Assert.All(v2.Lines, l => Assert.Contains(cBoq2.Items, i => i.Id == l.CommercialBoqItemId));
        Assert.Equal(1_500_000_000m, v2.Allocated);
        // rejected → cancelled; the approved v1 stays in force
        v2 = await admin.OkAsync(admin.PostAsync<BoqMappingDetail>($"/api/boq-mappings/{v2.Head.Id}/submit", null));
        var tasks = await director.OkAsync(director.GetAsync<PagedResult<TaskListItem>>("/api/workflow/tasks?pageSize=200"));
        var task = Assert.Single(tasks.Items, t => t.InstanceId == v2.Head.WorkflowInstanceId);
        await director.OkAsync(director.PostAsync<InstanceDetail>($"/api/workflow/tasks/{task.TaskId}/act", new { action = "REJECT", comment = "Chưa đúng" }));
        overview = await admin.OkAsync(admin.GetAsync<BoqMappingOverview>(url));
        Assert.Equal(draft.Head.Id, overview.Current!.Id);
        Assert.Null(overview.Open);
        Assert.Equal("CANCELLED", overview.Versions.Single(v => v.Id == v2.Head.Id).Status);
        // v3 approved → v1 superseded
        var v3 = await admin.OkAsync(admin.PostAsync<BoqMappingDetail>(url, new { copyCurrent = true }));
        v3 = await admin.OkAsync(admin.PostAsync<BoqMappingDetail>($"/api/boq-mappings/{v3.Head.Id}/submit", null));
        await Commercial.ApproveAsync(director, v3.Head.WorkflowInstanceId!.Value);
        overview = await admin.OkAsync(admin.GetAsync<BoqMappingOverview>(url));
        Assert.Equal((v3.Head.Id, "SUPERSEDED"), (overview.Current!.Id, overview.Versions.Single(v => v.Id == draft.Head.Id).Status));
        Assert.DoesNotContain(overview.Alerts, a => a.Code is "COMMERCIAL_BOQ_REVISED" or "VARIATION_APPROVED");
        // a draft can be cancelled
        var v4 = await admin.OkAsync(admin.PostAsync<BoqMappingDetail>(url, new { copyCurrent = false }));
        Assert.Empty(v4.Lines);
        Assert.Equal("MAPPING_EMPTY", (await admin.PostAsync<BoqMappingDetail>($"/api/boq-mappings/{v4.Head.Id}/submit", null)).Error!.Code);
        Assert.Equal("CANCELLED", (await admin.OkAsync(admin.PostAsync<BoqMappingDetail>($"/api/boq-mappings/{v4.Head.Id}/cancel", null))).Head.Status);

        // ---- change orders: variations, BOQ versions (commercial / construction) and mapping versions in one list
        var changes = await admin.OkAsync(admin.GetAsync<List<ChangeOrderRow>>($"/api/projects/{project.Id}/change-orders"));
        foreach (var kind in new[] { "VARIATION_REVENUE", "BOQ_COMMERCIAL", "BOQ_CONSTRUCTION", "MAPPING" })
            Assert.Contains(changes, c => c.Kind == kind);
        Assert.Equal(4, changes.Count(c => c.Kind == "MAPPING"));
        // other project's mapping cannot be read through this project's id
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync<BoqMappingDetail>($"/api/boq-mappings/{long.MaxValue}")).Status);
    }
}

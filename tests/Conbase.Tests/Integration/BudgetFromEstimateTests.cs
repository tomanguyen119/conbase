using System.Net;
using Conbase.Application.Construction;
using Conbase.Application.Estimates;
using Conbase.Application.Finance;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// H-03 (discovery C B2): a budget filled from an estimate keeps the material / labour / equipment split of the items priced by unit price analysis –
/// each element goes to the cost code mapped for it (required when the estimate has such a split); lines without a split keep their own cost code.
/// The estimate's overhead line (chi phí chung) can be taken in as its own budget line.
/// </summary>
[Collection("api")]
public class BudgetFromEstimateTests(ConbaseFactory f)
{
    private static async Task<WbsItemDto> WbsAsync(ApiClient api, long projectId, string code, string name) =>
        (await api.OkAsync(api.PostAsync<ProjectProgress>($"/api/projects/{projectId}/wbs", new { parentId = (long?)null, wbsCode = code, wbsName = name, weight = 1m })))
        .Items.Single(i => i.WbsCode == code);

    private static async Task<CostCodeDto> CodeAsync(ApiClient api, string name, string element) =>
        await api.OkAsync(api.PostAsync<CostCodeDto>("/api/boqs/cost-codes", new { costCode = TestData.Unique("NS"), costName = name, costElement = element }));

    [Fact]
    public async Task Analysed_items_are_split_by_element_onto_the_mapped_cost_codes_and_overhead_can_be_a_budget_line()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var accountant = await Fin.AccountantAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var foundation = await WbsAsync(admin, project.Id, "01", "Móng");
        var frame = await WbsAsync(admin, project.Id, "02", "Khung");
        var concrete = await CodeAsync(admin, "Bê tông", "MATERIAL");
        var labour = await CodeAsync(admin, "Nhân công", "LABOR");
        var machine = await CodeAsync(admin, "Máy thi công", "EQUIPMENT");
        var other = await CodeAsync(admin, "Chi phí khác", "OTHER");
        var overhead = await CodeAsync(admin, "Chi phí chung", "OVERHEAD");

        // ---- A.1 analysed: 100 m3 × (VL 1 400 000 + NC 400 000 + M 200 000) on code "Bê tông"; A.2 priced by hand (24 000 000) on "Chi phí khác"
        var m3 = (await Commercial.CatalogAsync(admin)).Uoms.Single(u => u.UomCode == "M3");
        var boq = await admin.OkAsync(admin.PostAsync<BoqDetail>("/api/boqs", new { boqName = "BOQ ngân sách", boqType = "CONTRACT", projectId = project.Id, currencyCode = "VND" }));
        boq = await admin.OkAsync(admin.PostAsync<BoqDetail>($"/api/boqs/{boq.Id}/items", new
        {
            itemNo = "A.1", itemType = "WORK", description = "Bê tông móng", uomId = m3.Id, quantity = 100m, unitPrice = 2_000_000m, costCodeId = concrete.Id, sortOrder = 1,
        }));
        boq = await admin.OkAsync(admin.PostAsync<BoqDetail>($"/api/boqs/{boq.Id}/items", new
        {
            itemNo = "A.2", itemType = "WORK", description = "Cốp pha khung", uomId = m3.Id, quantity = 20m, unitPrice = 1_200_000m, costCodeId = other.Id, sortOrder = 2,
        }));
        await using (var cn = new SqlConnection(f.ConnectionString))
            await cn.ExecuteAsync("""
                UPDATE est.BoqItem SET WbsItemId = CASE ItemNo WHEN N'A.1' THEN @foundation ELSE @frame END WHERE BoqId = @boq;
                UPDATE est.BoqItem SET PriceSource = N'ANALYSIS', MaterialCost = 1400000, LaborCost = 400000, EquipmentCost = 200000
                WHERE BoqId = @boq AND ItemNo = N'A.1';
                """, new { foundation = foundation.Id, frame = frame.Id, boq = boq.Id });
        boq = await EstimateReview.ApproveBoqAsync(admin, director, boq.Id);
        var est = await admin.OkAsync(admin.PostAsync<EstimateDto>("/api/estimates", new { boqId = boq.Id, estimateType = "BUDGET", overheadPct = 5m, profitPct = 5m, vatPct = 8m }));
        await EstimateReview.ApproveEstimateAsync(admin, director, est.Id);
        var budget = await accountant.OkAsync(accountant.PostAsync<BudgetDetail>($"/api/projects/{project.Id}/budgets", null));
        var url = $"/api/budgets/{budget.Id}/from-estimate";

        // ---- the split exists: labour and equipment of A.1 need a cost code (before the fix: all 200 000 000 went to "Bê tông")
        var missing = await accountant.PostAsync<BudgetDetail>(url, new { estimateId = est.Id, rowVersion = budget.RowVersion });
        Assert.Equal("ESTIMATE_ELEMENT_COST_CODE_MISSING", missing.Error?.Code);
        Assert.Contains("40.000.000", missing.Error!.Message.Replace(",", "."));
        Assert.Contains("20.000.000", missing.Error.Message.Replace(",", "."));
        // a code of another element is refused for labour
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<BudgetDetail>(url, new
        {
            estimateId = est.Id, rowVersion = budget.RowVersion, elementCostCodes = new { labor = concrete.Id, equipment = machine.Id },
        })).Status);
        // an unknown overhead line is refused
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<BudgetDetail>(url, new
        {
            estimateId = est.Id, rowVersion = budget.RowVersion, elementCostCodes = new { labor = labour.Id, equipment = machine.Id },
            indirectLines = new[] { new { lineCode = "XYZ", costCodeId = overhead.Id } },
        })).Status);
        // the direct cost total is not an indirect cost
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PostAsync<BudgetDetail>(url, new
        {
            estimateId = est.Id, rowVersion = budget.RowVersion, elementCostCodes = new { labor = labour.Id, equipment = machine.Id },
            indirectLines = new[] { new { lineCode = "TT", costCodeId = overhead.Id } },
        })).Status);

        budget = await accountant.OkAsync(accountant.PostAsync<BudgetDetail>(url, new
        {
            estimateId = est.Id, rowVersion = budget.RowVersion, elementCostCodes = new { labor = labour.Id, equipment = machine.Id },
        }));
        Assert.Equal(224_000_000m, budget.TotalAmount);
        decimal Amount(BudgetDetail b, CostCodeDto code, WbsItemDto? w) => b.Lines.Single(l => l.CostCodeId == code.Id && l.WbsItemId == w?.Id).Amount;
        Assert.Equal((140_000_000m, 40_000_000m, 20_000_000m, 24_000_000m),
            (Amount(budget, concrete, foundation), Amount(budget, labour, foundation), Amount(budget, machine, foundation), Amount(budget, other, frame)));

        // ---- with the overhead line "C" (5 % of 224 000 000) as its own budget line, without WBS
        budget = await accountant.OkAsync(accountant.PostAsync<BudgetDetail>(url, new
        {
            estimateId = est.Id, rowVersion = budget.RowVersion, elementCostCodes = new { labor = labour.Id, equipment = machine.Id },
            indirectLines = new[] { new { lineCode = "C", costCodeId = overhead.Id } },
        }));
        Assert.Equal((235_200_000m, 11_200_000m), (budget.TotalAmount, Amount(budget, overhead, null)));
    }
}

using Conbase.Application.Construction;
using Conbase.Application.Contracts;
using Conbase.Application.Estimates;
using Conbase.Application.Finance;
using Conbase.Application.Inventory;
using Conbase.Application.Purchasing;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// H-02 (discovery D B-01): EAC must not add a commitment and the actual cost that consumes it when they sit in different WBS × CBS cells – the
/// commitment of a contract (with its variations / settlement) is relieved by the acceptances of that contract, the commitment of purchase orders
/// by the material issued on the project. M-22 (D B-08): the budget BLOCK rule checks contract / variation commitments per cost code after their split.
/// </summary>
[Collection("api")]
public class CostControlEacTests(ConbaseFactory f)
{
    private static string Url(long projectId) => $"/api/projects/{projectId}/cost-allocation";
    private static object Line(long? wbs, decimal basis, long? code = null) => new { wbsItemId = wbs, costCodeId = code, basisValue = basis, note = (string?)null };
    private static object Save(string type, long id, object[] lines) =>
        new { sourceType = type, sourceId = id, method = "RATIO", lines, reason = (string?)null, expectedVersionNo = (int?)null };

    private static async Task<long> WbsAsync(ApiClient api, long projectId, string code, string name) =>
        (await api.OkAsync(api.PostAsync<ProjectProgress>($"/api/projects/{projectId}/wbs", new { parentId = (long?)null, wbsCode = code, wbsName = name, weight = 1m })))
        .Items.Single(i => i.WbsCode == code).Id;

    private static Task<CostControl> ControlAsync(ApiClient api, long projectId) => api.OkAsync(api.GetAsync<CostControl>($"/api/projects/{projectId}/cost-control"));
    private static decimal At(CostControl c, long? wbs, Func<CostControlRow, decimal> pick) => c.Rows.Where(r => r.WbsItemId == wbs).Sum(pick);

    private static async Task<ContractDetail> DraftContractAsync(ApiClient admin, long projectId, long partnerId, long boqItemId, decimal qty, decimal price) =>
        await admin.OkAsync(admin.PostAsync<ContractDetail>("/api/contracts", new
        {
            contractType = "SUBCONTRACT", projectId, partnerId, contractName = "Hợp đồng " + TestData.Unique("C"), signedDate = "2026-01-10",
            currencyCode = "VND", originalValue = 0m, vatRate = 8m, advancePercent = 0m, retentionPercent = 0m, warrantyMonths = 12, pricingType = "UNIT_PRICE",
            lines = new[] { new { boqItemId, quantity = qty, unitPrice = price } },
            paymentTerms = new object[] { new { description = "Theo nghiệm thu", termType = "PROGRESS", percent = 100m, dueDays = 15 } },
        }));

    [Fact]
    public async Task Subcontract_committed_unallocated_and_accepted_on_a_wbs_counts_once_in_the_eac()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var p = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, p.Id);
        var a1 = boq.Items.Single(i => i.ItemNo == "A.1");
        var (sub, _) = await Commercial.SupplierAsync(f, admin, "Thầu phụ EAC " + TestData.Unique("S"), "SUBCONTRACTOR");
        var w1 = await WbsAsync(admin, p.Id, "01", "Móng");

        // contract 60 × 1 200 000 = 72 000 000, not split → committed on (no WBS, no code)
        var c = await DraftContractAsync(admin, p.Id, sub.PartnerId, a1.Id, 60m, 1_200_000m);
        c = await admin.OkAsync(admin.PostAsync<ContractDetail>($"/api/contracts/{c.Id}/submit", null));
        await Commercial.ApproveAsync(director, c.WorkflowInstanceId!.Value);
        var cc = await ControlAsync(admin, p.Id);
        Assert.Equal((72_000_000m, 72_000_000m), (cc.Committed, cc.EstimateAtCompletion));

        // acceptance of 25 m3 (30 000 000) on WBS 01 – incurred on (01, no code), the commitment of the contract is consumed by it
        var acc = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>("/api/acceptances", new
        {
            acceptanceType = "SUBCONTRACTOR", projectId = p.Id, contractId = c.Id, wbsItemId = w1,
            lines = new[] { new { boqItemId = a1.Id, quantity = 25m, note = (string?)null } },
        }));
        acc = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>($"/api/acceptances/{acc.Id}/submit", null));
        await Commercial.ApproveAsync(director, acc.WorkflowInstanceId!.Value);
        cc = await ControlAsync(admin, p.Id);
        Assert.Equal((72_000_000m, 30_000_000m), (cc.Committed, cc.Incurred));
        // before the fix: 72 000 000 (cell without WBS) + 30 000 000 (cell 01) = 102 000 000
        Assert.Equal(72_000_000m, cc.EstimateAtCompletion);
        Assert.Equal(42_000_000m, cc.EstimateToComplete);
        Assert.Equal((30_000_000m, 42_000_000m), (At(cc, w1, r => r.EstimateAtCompletion), At(cc, null, r => r.EstimateAtCompletion)));
        // the by-code report and the rows agree
        var report = await admin.OkAsync(admin.GetAsync<CostReport>($"/api/projects/{p.Id}/cost-report"));
        Assert.Equal(cc.EstimateAtCompletion, report.EstimateAtCompletion);
    }

    [Fact]
    public async Task Order_committed_on_one_wbs_and_issued_to_another_counts_once_in_the_eac()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var p = await Fin.ActiveProjectAsync(f, admin, director);
        var pA = await WbsAsync(admin, p.Id, "01", "Móng");
        var pB = await WbsAsync(admin, p.Id, "02", "Thân");
        var steel = await Commercial.ActiveMaterialAsync(admin, "Thép " + TestData.Unique("T"));
        var (supplier, _) = await Commercial.SupplierAsync(f, admin, "NCC thép " + TestData.Unique("S"));
        var site = await Ops.WarehouseAsync(admin, "SITE", p.Id, "Kho công trường");

        var po = await admin.OkAsync(admin.PostAsync<PoDetail>("/api/purchase-orders", new
        {
            projectId = p.Id, supplierPartnerId = supplier.PartnerId, currencyCode = "VND",
            lines = new[] { new { materialId = steel.Id, quantity = 100m, unitPrice = 50_000m, vatRate = 10m } },
        }));
        await admin.OkAsync(admin.PostAsync<CostSourceDetail>(Url(p.Id), Save("PO", po.Id, [Line(pA, 100)])));
        po = await admin.OkAsync(admin.PostAsync<PoDetail>($"/api/purchase-orders/{po.Id}/submit", null));
        await Commercial.ApproveAsync(director, po.WorkflowInstanceId!.Value);
        po = await admin.OkAsync(admin.GetAsync<PoDetail>($"/api/purchase-orders/{po.Id}"));
        var receipt = await admin.OkAsync(admin.PostAsync<StockDocDetail>($"/api/stock-documents/from-po/{po.Id}", new { warehouseId = site.Id }));
        receipt = await admin.OkAsync(admin.PutAsync<StockDocDetail>($"/api/stock-documents/{receipt.Id}", new
        {
            docType = "RECEIPT", warehouseId = site.Id, poId = po.Id, rowVersion = receipt.RowVersion,
            lines = new[] { new { materialId = steel.Id, quantity = 100m, poLineId = po.Lines.Single().Id } },
        }));
        await Ops.PostAsync(admin, receipt);
        await Ops.DocAsync(admin, new
        {
            docType = "ISSUE", warehouseId = site.Id, projectId = p.Id, wbsItemId = pB, lines = new[] { new { materialId = steel.Id, quantity = 40m } },
        });
        var cc = await ControlAsync(admin, p.Id);
        Assert.Equal((5_000_000m, 2_000_000m), (cc.Committed, cc.Incurred));
        // before the fix: 5 000 000 (01) + 2 000 000 (02) = 7 000 000 for 5 000 000 of steel
        Assert.Equal(5_000_000m, cc.EstimateAtCompletion);
        Assert.Equal((3_000_000m, 2_000_000m), (At(cc, pA, r => r.EstimateAtCompletion), At(cc, pB, r => r.EstimateAtCompletion)));

        // more issued than ordered: the order is used up, the EAC is what was spent
        await Ops.DocAsync(admin, new
        {
            docType = "ISSUE", warehouseId = site.Id, projectId = p.Id, wbsItemId = pB, lines = new[] { new { materialId = steel.Id, quantity = 60m } },
        });
        cc = await ControlAsync(admin, p.Id);
        Assert.Equal((5_000_000m, 5_000_000m, 0m), (cc.Incurred, cc.EstimateAtCompletion, At(cc, pA, r => r.EstimateAtCompletion)));
    }

    [Fact]
    public async Task Block_rule_checks_contract_and_variation_commitments_on_the_cost_code_of_their_split()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var p = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, p.Id);
        var a1 = boq.Items.Single(i => i.ItemNo == "A.1");
        var (sub, _) = await Commercial.SupplierAsync(f, admin, "Thầu phụ NS " + TestData.Unique("S"), "SUBCONTRACTOR");
        var w1 = await WbsAsync(admin, p.Id, "01", "Móng");
        var codeX = await admin.OkAsync(admin.PostAsync<CostCodeDto>("/api/boqs/cost-codes", new { costCode = TestData.Unique("TP"), costName = "Thầu phụ móng", costElement = "SUBCONTRACT" }));
        var codeY = await admin.OkAsync(admin.PostAsync<CostCodeDto>("/api/boqs/cost-codes", new { costCode = TestData.Unique("VL"), costName = "Vật liệu", costElement = "MATERIAL" }));

        // budget: X 100 000 000, Y 100 000 000 (project 200 000 000); rule BLOCK
        var budget = await admin.OkAsync(admin.PostAsync<BudgetDetail>($"/api/projects/{p.Id}/budgets", null));
        budget = await admin.OkAsync(admin.PutAsync<BudgetDetail>($"/api/budgets/{budget.Id}", new
        {
            lines = new object[]
            {
                new { costCodeId = codeX.Id, wbsItemId = (long?)null, description = "Thầu phụ", amount = 100_000_000m },
                new { costCodeId = codeY.Id, wbsItemId = (long?)null, description = "Vật liệu", amount = 100_000_000m },
            },
            rowVersion = budget.RowVersion,
        }));
        budget = await admin.OkAsync(admin.PostAsync<BudgetDetail>($"/api/budgets/{budget.Id}/submit", null));
        await Commercial.ApproveAsync(director, budget.WorkflowInstanceId!.Value);
        var policyUrl = $"/api/projects/{p.Id}/cost-allocation/policy";
        var policy = await admin.OkAsync(admin.GetAsync<ProjectCostPolicyDto>(policyUrl));
        await admin.OkAsync(admin.PutAsync<ProjectCostPolicyDto>(policyUrl, new { missingWbsRule = "WARN", budgetOverrunRule = "BLOCK", rowVersion = policy.RowVersion }));

        // contract A 72 000 000 split to code X before approval: within X's budget
        var a = await DraftContractAsync(admin, p.Id, sub.PartnerId, a1.Id, 60m, 1_200_000m);
        await admin.OkAsync(admin.PostAsync<CostSourceDetail>(Url(p.Id), Save("CONTRACT", a.Id, [Line(w1, 100, codeX.Id)])));
        a = await admin.OkAsync(admin.PostAsync<ContractDetail>($"/api/contracts/{a.Id}/submit", null));
        await Commercial.ApproveAsync(director, a.WorkflowInstanceId!.Value);

        // a variation of +36 000 000 follows the contract's split: X would reach 108 000 000 > 100 000 000 (project total 108 000 000 < 200 000 000)
        var v = await admin.OkAsync(admin.PostAsync<VariationDetail>($"/api/contracts/{a.Id}/variations", new
        {
            title = "Bổ sung", variationType = "ADDITION", timeImpactDays = 0,
            lines = new object[] { new { boqItemId = (long?)a1.Id, quantity = 30m, unitPrice = 1_200_000m } },
        }));
        v = await admin.OkAsync(admin.PostAsync<VariationDetail>($"/api/variations/{v.Id}/submit", null));
        var refused = await ActAsync(director, v.WorkflowInstanceId!.Value);
        Assert.Equal("BUDGET_EXCEEDED", refused.Error?.Code);
        Assert.Contains(codeX.CostCode, refused.Error!.Message);

        // contract B 72 000 000 split to code X: refused although the project total stays within budget
        var b = await DraftContractAsync(admin, p.Id, sub.PartnerId, a1.Id, 60m, 1_200_000m);
        await admin.OkAsync(admin.PostAsync<CostSourceDetail>(Url(p.Id), Save("CONTRACT", b.Id, [Line(w1, 100, codeX.Id)])));
        b = await admin.OkAsync(admin.PostAsync<ContractDetail>($"/api/contracts/{b.Id}/submit", null));
        refused = await ActAsync(director, b.WorkflowInstanceId!.Value);
        Assert.Equal("BUDGET_EXCEEDED", refused.Error?.Code);
        Assert.Contains(codeX.CostCode, refused.Error!.Message);
        Assert.Equal(72_000_000m, (await ControlAsync(admin, p.Id)).Committed);
    }

    private static async Task<ApiClient.Result<Conbase.Application.Workflow.InstanceDetail>> ActAsync(ApiClient director, long instanceId)
    {
        var tasks = await director.OkAsync(director.GetAsync<PagedResult<Conbase.Application.Workflow.TaskListItem>>("/api/workflow/tasks?pageSize=200"));
        var task = tasks.Items.Single(t => t.InstanceId == instanceId);
        return await director.PostAsync<Conbase.Application.Workflow.InstanceDetail>($"/api/workflow/tasks/{task.TaskId}/act", new { action = "APPROVE", comment = "Đồng ý" });
    }
}

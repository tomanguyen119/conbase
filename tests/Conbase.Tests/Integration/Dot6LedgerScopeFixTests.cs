using Conbase.Application.Admin;
using Conbase.Application.Construction;
using Conbase.Application.Contracts;
using Conbase.Application.Equipment;
using Conbase.Application.Estimates;
using Conbase.Application.Finance;
using Conbase.Application.Workflow;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Đợt 6 – D6-02 (owner-approved bug fixes):
/// BAD-027 (P12) ledger entries of an acceptance carry the cost code of their contract line's BOQ item, the contract / variation / settlement entries the
/// code shared by the contract's lines; the WBS follows the acceptance, else the contract's split.
/// BAD-028 (P26) the settlement gate (WBS_SETTLED) stops every cost source – cash vouchers charged to a project and depreciation runs included.
/// BAD-029 (P33) every submission carries the branch of its project: branch-scoped definitions and BRANCH role holders apply to every document type, at
/// every step.
/// </summary>
[Collection("api")]
public class Dot6LedgerScopeFixTests(ConbaseFactory f)
{
    private static async Task<long> WbsAsync(ApiClient api, long projectId, string code) =>
        (await api.OkAsync(api.PostAsync<ProjectProgress>($"/api/projects/{projectId}/wbs", new { parentId = (long?)null, wbsCode = code, wbsName = "Hạng mục " + code, weight = 1m })))
        .Items.Single(i => i.WbsCode == code).Id;

    private static Task<CostCodeDto> CostCodeAsync(ApiClient api, string name) =>
        api.OkAsync(api.PostAsync<CostCodeDto>("/api/boqs/cost-codes", new { costCode = TestData.Unique("D6"), costName = name, costElement = "SUBCONTRACT" }));

    private static async Task<AcceptanceDetail> AcceptAsync(ApiClient api, ApiClient director, long projectId, long contractId, long? wbsItemId,
        params (long BoqItemId, decimal Qty)[] lines)
    {
        var a = await api.OkAsync(api.PostAsync<AcceptanceDetail>("/api/acceptances", new
        {
            acceptanceType = "SUBCONTRACTOR", projectId, contractId, wbsItemId,
            lines = lines.Select(l => new { boqItemId = l.BoqItemId, quantity = l.Qty, note = (string?)null }).ToArray(),
        }));
        a = await api.OkAsync(api.PostAsync<AcceptanceDetail>($"/api/acceptances/{a.Id}/submit", null));
        await Commercial.ApproveAsync(director, a.WorkflowInstanceId!.Value);
        a = await api.OkAsync(api.GetAsync<AcceptanceDetail>($"/api/acceptances/{a.Id}"));
        Assert.Equal("APPROVED", a.Status);
        return a;
    }

    // ------------------------------------------------------------------------------------------------ BAD-027
    [Fact]
    public async Task Bad027_acceptance_entries_carry_the_boq_cost_code_and_land_on_the_contract_split_or_the_acceptance_wbs()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var a1 = boq.Items.Single(i => i.ItemNo == "A.1");
        var a2 = boq.Items.Single(i => i.ItemNo == "A.2");
        var concrete = await CostCodeAsync(admin, "Thầu phụ bê tông móng");
        var lean = await CostCodeAsync(admin, "Thầu phụ bê tông lót");
        await using (var db = f.OpenDb())
        {
            await db.ExecuteAsync("UPDATE est.BoqItem SET CostCodeId = @c WHERE Id = @id", new { c = concrete.Id, id = a1.Id });
            await db.ExecuteAsync("UPDATE est.BoqItem SET CostCodeId = @c WHERE Id = @id", new { c = lean.Id, id = a2.Id });
        }
        var w1 = await WbsAsync(admin, project.Id, "01");
        var w2 = await WbsAsync(admin, project.Id, "02");
        var (sub, _) = await Commercial.SupplierAsync(f, admin, "Thầu phụ D6-02 " + TestData.Unique("S"), "SUBCONTRACTOR");

        // contract over both lines (two codes): its commitment shares no code – its split decides, as before
        var mixed = await Fin.ContractAsync(admin, director, "SUBCONTRACT", project.Id, sub.PartnerId, [(a1.Id, 50m, 1_000_000m), (a2.Id, 10m, 500_000m)], 8m, 0m, 0m);
        // a contract over one code: its commitment carries that code
        var single = await Fin.ContractAsync(admin, director, "SUBCONTRACT", project.Id, sub.PartnerId, [(a1.Id, 20m, 1_000_000m)], 8m, 0m, 0m);
        await using (var db = f.OpenDb())
        {
            Assert.Null(await db.ExecuteScalarAsync<long?>(
                "SELECT CostCodeId FROM fin.ProjectLedger WHERE SourceType = N'CONTRACT' AND SourceId = @id AND Stage = N'COMMITTED'", new { id = mixed.Id }));
            Assert.Equal(concrete.Id, await db.ExecuteScalarAsync<long?>(
                "SELECT CostCodeId FROM fin.ProjectLedger WHERE SourceType = N'CONTRACT' AND SourceId = @id AND Stage = N'COMMITTED'", new { id = single.Id }));
        }

        // the contract is split onto WBS 01 (the split names no code)
        await admin.OkAsync(admin.PostAsync<CostSourceDetail>($"/api/projects/{project.Id}/cost-allocation", new
        {
            sourceType = "CONTRACT", sourceId = mixed.Id, method = "RATIO", reason = (string?)null, expectedVersionNo = (int?)null,
            lines = new[] { new { wbsItemId = (long?)w1, costCodeId = (long?)null, basisValue = 100m, note = (string?)null } },
        }));

        // acceptance without a WBS of its own: each line carries its BOQ code and lands on the contract's WBS
        var acc = await AcceptAsync(admin, director, project.Id, mixed.Id, null, (a1.Id, 10m), (a2.Id, 4m));
        // acceptance naming WBS 02: the WBS of the acceptance, the code of the line (before the fix: (02, no code))
        var accOn2 = await AcceptAsync(admin, director, project.Id, mixed.Id, w2, (a1.Id, 5m));
        await using (var db = f.OpenDb())
        {
            var posted = (await db.QueryAsync<(long? CostCodeId, decimal Amount)>(
                "SELECT CostCodeId, Amount FROM fin.ProjectLedger WHERE SourceType = N'ACCEPTANCE' AND SourceId = @id ORDER BY Amount DESC", new { id = acc.Id })).ToList();
            Assert.Equal([((long?)concrete.Id, 10_000_000m), ((long?)lean.Id, 2_000_000m)], posted);

            var tenantId = await db.ExecuteScalarAsync<long>("SELECT TenantId FROM prj.Project WHERE Id = @id", new { id = project.Id });
            var split = (await db.QueryAsync<(long SourceId, long? WbsItemId, long? CostCodeId, decimal Amount, string Basis)>("""
                SELECT SourceId, WbsItemId, CostCodeId, SUM(Amount) AS Amount, MIN(Basis) AS Basis FROM fin.fn_ProjectCostAllocated(@tenantId, @projectId, 0)
                WHERE SourceType = N'ACCEPTANCE' GROUP BY SourceId, WbsItemId, CostCodeId
                """, new { tenantId, projectId = project.Id })).OrderBy(r => r.SourceId).ThenByDescending(r => r.Amount).ToList();
            Assert.Equal(
            [
                (acc.Id, (long?)w1, (long?)concrete.Id, 10_000_000m, "CONTRACT"),
                (acc.Id, (long?)w1, (long?)lean.Id, 2_000_000m, "CONTRACT"),
                (accOn2.Id, (long?)w2, (long?)concrete.Id, 5_000_000m, "DOCUMENT"),
            ], split);
        }
    }

    [Fact]
    public void Bad027_a_contract_shares_a_code_only_when_every_line_has_the_same_one()
    {
        Assert.Equal(7L, new ContractCostCodeMap([new(1, 7), new(2, 7)]).Shared);
        Assert.Null(new ContractCostCodeMap([new(1, 7), new(2, 8)]).Shared);
        Assert.Null(new ContractCostCodeMap([new(1, 7), new(2, null)]).Shared);
        Assert.Null(new ContractCostCodeMap([]).Shared);
        var map = new ContractCostCodeMap([new(1, 7), new(2, null)]);
        Assert.Equal((7L, (long?)null, (long?)null, (long?)null), (map.ForLine(1)!.Value, map.ForLine(2), map.ForLine(null), map.ForLine(99)));
    }

    // ------------------------------------------------------------------------------------------------ BAD-028
    private static async Task SettleProjectAsync(ConbaseFactory f, long projectId, long? wbsItemId = null)
    {
        await using var db = f.OpenDb();
        await db.ExecuteAsync("""
            INSERT fin.CostSettlement(TenantId, CompanyId, ProjectId, WbsItemId, SettlementNo, AsOfDate, Status, ApprovedAt)
            SELECT TenantId, CompanyId, Id, @wbsItemId, @no, CAST(SYSUTCDATETIME() AS date), N'APPROVED', SYSUTCDATETIME() FROM prj.Project WHERE Id = @projectId
            """, new { no = TestData.Unique("QTCP"), projectId, wbsItemId });
    }

    private static async Task<decimal> CostAsync(ConbaseFactory f, long projectId, string sourceType)
    {
        await using var db = f.OpenDb();
        return await db.ExecuteScalarAsync<decimal>("SELECT ISNULL(SUM(Amount), 0) FROM fin.ProjectLedger WHERE ProjectId = @projectId AND SourceType = @sourceType",
            new { projectId, sourceType });
    }

    [Fact]
    public async Task Bad028_a_cash_voucher_cannot_charge_a_settled_project_or_wbs_item()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var accountant = await Fin.AccountantAsync(f, admin);
        var settled = await Fin.ActiveProjectAsync(f, admin, director);
        var open = await Fin.ActiveProjectAsync(f, admin, director);
        var bank = await Fin.BankAsync(accountant, 100_000_000m);
        var today = Conbase.Infrastructure.Services.SystemClock.BusinessDate(DateTime.UtcNow).ToString("yyyy-MM-dd");
        async Task<CashVoucherDetail> InterestAsync() => await accountant.OkAsync(accountant.PostAsync<CashVoucherDetail>("/api/cash-vouchers", new
        {
            direction = "OUT", category = "LOAN_INTEREST", bankAccountId = bank.Id, targetAccountId = (long?)null, voucherDate = today, amount = 3_000_000m,
            partnerId = (long?)null, personName = (string?)null, reference = (string?)null, description = "Lãi vay tháng", originalDocs = (string?)null,
            statementLineId = (long?)null,
        }));
        object Lines(long projectId) => new { lines = new[] { new { projectId, costCodeId = (long?)null, amount = 3_000_000m, note = (string?)null } } };

        // the whole project settled: the voucher is refused (before the fix it was charged)
        await SettleProjectAsync(f, settled.Id);
        var v = await InterestAsync();
        var refused = await accountant.PutAsync<CashVoucherDetail>($"/api/cash-vouchers/{v.Id}/allocations", Lines(settled.Id));
        Assert.Equal("WBS_SETTLED", refused.Error?.Code);
        Assert.Equal(0m, await CostAsync(f, settled.Id, "CASH_VOUCHER"));

        // a WBS item settled: a voucher already split onto it cannot charge it again when it is allocated anew; another project is not affected
        var w = await WbsAsync(admin, open.Id, "01");
        var v2 = await InterestAsync();
        await accountant.OkAsync(accountant.PutAsync<CashVoucherDetail>($"/api/cash-vouchers/{v2.Id}/allocations", Lines(open.Id)));
        await admin.OkAsync(admin.PostAsync<CostSourceDetail>($"/api/projects/{open.Id}/cost-allocation", new
        {
            sourceType = "CASH_VOUCHER", sourceId = v2.Id, method = "RATIO", reason = (string?)null, expectedVersionNo = (int?)null,
            lines = new[] { new { wbsItemId = (long?)w, costCodeId = (long?)null, basisValue = 100m, note = (string?)null } },
        }));
        await SettleProjectAsync(f, open.Id, w);
        var again = await accountant.PutAsync<CashVoucherDetail>($"/api/cash-vouchers/{v2.Id}/allocations", Lines(open.Id));
        Assert.Equal("WBS_SETTLED", again.Error?.Code);
        Assert.Equal(6_000_000m, await CostAsync(f, open.Id, "CASH_VOUCHER")); // INCURRED + SETTLED of the first allocation, unchanged
    }

    [Fact]
    public async Task Bad028_a_depreciation_run_cannot_charge_a_settled_project()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        int y;
        await using (var db = f.OpenDb())
        {
            // a year no other test uses, after every posted run (runs go in period order)
            var used = (await db.QueryAsync<int>("SELECT DISTINCT YEAR(StartDate) FROM core.FiscalPeriod")).ToHashSet();
            var lastRun = await db.ExecuteScalarAsync<int?>("""
                SELECT MAX(YEAR(fp.StartDate)) FROM eqp.DepreciationRun r JOIN core.FiscalPeriod fp ON fp.Id = r.FiscalPeriodId WHERE r.Status = N'POSTED'
                """) ?? 1944;
            y = Enumerable.Range(Math.Max(1945, lastRun + 1), 60).First(x => !used.Contains(x) && !used.Contains(x - 1));
        }
        var period = await admin.OkAsync(admin.PostAsync<FiscalPeriodDto>("/api/admin/fiscal-periods", new
        {
            periodCode = $"{y}-03", startDate = $"{y}-03-01", endDate = $"{y}-03-31",
        }));
        var eq = await admin.OkAsync(admin.PostAsync<EquipmentDetail>("/api/equipment", new
        {
            equipmentName = "Máy khấu hao D6-02 " + TestData.Unique("E"), equipmentType = "MACHINE", ownershipType = "OWNED",
            purchaseDate = $"{y - 1}-12-01", purchaseCost = 12_000_000m, usefulLifeMonths = 12, residualValue = 0m,
        }));
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/assign", new { projectId = project.Id, fromDate = $"{y}-03-01" }));
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/return", new { toDate = $"{y}-03-31" }));
        var preview = await admin.OkAsync(admin.PostAsync<DepreciationPreview>("/api/equipment-depreciation/preview", new { fiscalPeriodId = period.Id, postToProjects = true }));
        Assert.Contains(preview.Lines.Single(l => l.EquipmentId == eq.Id).Projects, p => p.ProjectId == project.Id && p.Amount > 0);

        await SettleProjectAsync(f, project.Id);
        var run = await admin.PostAsync<DepreciationRunDetail>("/api/equipment-depreciation", new { fiscalPeriodId = period.Id, postToProjects = true, note = "Trích D6-02" });
        Assert.Equal("WBS_SETTLED", run.Error?.Code);
        Assert.Equal(0m, await CostAsync(f, project.Id, "EQUIPMENT_DEPRECIATION"));
    }

    [Fact]
    public void Bad028_the_gate_follows_the_allocation_rules_for_every_source()
    {
        var p = new Application.Purchasing.LedgerPosting(1, "COST", "INCURRED", null, null, 100m, "PO_SETTLEMENT", 10, 5, null);
        AllocationTarget[] po = [new("PO", 11, null), new("PO", 12, 5), new("PO", 13, 6)];
        Assert.Equal([12L], CostPolicyGate.LandingWbs(p, po).Select(x => x!.Value));                  // the order line's split first
        Assert.Equal([11L], CostPolicyGate.LandingWbs(p with { SourceLineId = 7 }, po).Select(x => x!.Value)); // else the order's split
        Assert.Equal([20L], CostPolicyGate.LandingWbs(p with { WbsItemId = 20 }, po).Select(x => x!.Value));   // a WBS on the posting before inheritance
        AllocationTarget[] own = [new("OWN", 30, null), new("LINE", 31, 5), new("CONTRACT", 32, null)];
        Assert.Equal([31L], CostPolicyGate.LandingWbs(p, own).Select(x => x!.Value));
        Assert.Equal([30L], CostPolicyGate.LandingWbs(p with { SourceLineId = 9, WbsItemId = 20 }, own).Select(x => x!.Value));
        Assert.Equal([32L], CostPolicyGate.LandingWbs(p, [new("CONTRACT", 32, null)]).Select(x => x!.Value));
        Assert.Empty(CostPolicyGate.LandingWbs(p, []));
    }

    // ------------------------------------------------------------------------------------------------ BAD-029
    [Fact]
    public async Task Bad029_a_contract_submission_takes_the_project_branch_for_the_definition_and_every_step()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var a1 = boq.Items.Single(i => i.ItemNo == "A.1");
        var (sub, _) = await Commercial.SupplierAsync(f, admin, "Thầu phụ chi nhánh " + TestData.Unique("S"), "SUBCONTRACTOR");

        // a branch of its own, the project in it, a role held only at that branch by two people
        var branch = await admin.OkAsync(admin.PostAsync<BranchDto>("/api/admin/branches", new { branchCode = TestData.Unique("CN"), branchName = "Chi nhánh D6-02" }));
        await using (var db = f.OpenDb())
            await db.ExecuteAsync("UPDATE prj.Project SET BranchId = @b WHERE Id = @p", new { b = branch.Id, p = project.Id });
        var role = await admin.OkAsync(admin.PostAsync<RoleDetail>("/api/admin/roles", new
        {
            roleCode = TestData.Unique("CNDUYET"), roleName = "Duyệt HĐ chi nhánh", description = (string?)null, permissions = new[] { "wf.instance.view" },
        }));
        async Task<ApiClient> BranchApproverAsync(string prefix)
        {
            var u = await TestData.CreateUserAsync(f, admin, prefix, []);
            await admin.OkAsync(admin.PostAsync<RoleAssignmentDto>($"/api/admin/users/{u.Id}/roles", new { roleId = role.Id, scopeType = "BRANCH", branchId = branch.Id }));
            return await f.LoginAsync(u.UserName, TestData.Password);
        }
        var first = await BranchApproverAsync("cn1");
        var second = await BranchApproverAsync("cn2");

        var def = await admin.OkAsync(admin.PostAsync<DefinitionDto>("/api/workflow/definitions", new
        {
            workflowCode = TestData.Unique("CNHD"), workflowName = "Hợp đồng – chi nhánh", documentType = "CONTRACT", branchId = branch.Id, priority = 0, isActive = true,
            steps = new object[]
            {
                new { stepNo = 1, stepName = "Chi nhánh kiểm tra", approvalMode = "ANY", approverType = "ROLE", approverRoleId = role.Id, slaHours = 24, allowDelegate = true },
                new { stepNo = 2, stepName = "Chi nhánh duyệt", approvalMode = "ALL", approverType = "ROLE", approverRoleId = role.Id, slaHours = 24, allowDelegate = true },
            },
        }));

        var c = await admin.OkAsync(admin.PostAsync<ContractDetail>("/api/contracts", new
        {
            contractType = "SUBCONTRACT", projectId = project.Id, partnerId = sub.PartnerId, contractName = "HĐ chi nhánh " + TestData.Unique("C"), signedDate = "2026-01-10",
            currencyCode = "VND", originalValue = 0m, vatRate = 8m, advancePercent = 0m, retentionPercent = 0m, warrantyMonths = 12, pricingType = "UNIT_PRICE",
            lines = new[] { new { boqItemId = a1.Id, quantity = 10m, unitPrice = 1_000_000m } },
            paymentTerms = new object[] { new { description = "Theo nghiệm thu", termType = "PROGRESS", percent = 100m, dueDays = 15 } },
        }));
        c = await admin.OkAsync(admin.PostAsync<ContractDetail>($"/api/contracts/{c.Id}/submit", null));
        var instanceId = c.WorkflowInstanceId!.Value;
        await using (var db = f.OpenDb())
        {
            // before the fix: BranchId null → the company-wide definition (the director), the branch definition never applied
            Assert.Equal(def.Id, await db.ExecuteScalarAsync<long>("SELECT DefinitionId FROM wf.WorkflowInstance WHERE Id = @instanceId", new { instanceId }));
            // V122: the request keeps its branch for the later steps
            Assert.Equal(branch.Id, await db.ExecuteScalarAsync<long?>("SELECT BranchId FROM wf.WorkflowInstance WHERE Id = @instanceId", new { instanceId }));
        }

        // step 1: either branch holder; step 2 (resolved after a decision, not at submission): both branch holders
        await Commercial.ApproveAsync(first, instanceId);
        var tasks = await second.OkAsync(second.GetAsync<PagedResult<TaskListItem>>("/api/workflow/tasks?pageSize=200"));
        Assert.Equal(2, Assert.Single(tasks.Items, t => t.InstanceId == instanceId).StepNo);
        await Commercial.ApproveAsync(first, instanceId);
        await Commercial.ApproveAsync(second, instanceId);
        Assert.Equal("ACTIVE", (await admin.OkAsync(admin.GetAsync<ContractDetail>($"/api/contracts/{c.Id}"))).Status);
    }
}

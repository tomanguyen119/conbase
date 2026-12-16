using System.Net;
using Conbase.Application.Construction;
using Conbase.Application.Contracts;
using Conbase.Application.Estimates;
using Conbase.Application.Finance;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// V063 – cost allocation to WBS / CBS: a versioned split of a source document applied to its ledger entries when read. The ledger, its totals and the
/// reconciliations never change; acceptances inherit their contract's split; the project rule BLOCK refuses cost without a WBS.
/// </summary>
[Collection("api")]
public class CostAllocationTests(ConbaseFactory f)
{
    private static readonly string Today = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd");

    private static string Url(long projectId) => $"/api/projects/{projectId}/cost-allocation";

    private static object Line(long? wbs, decimal basis, long? costCode = null) => new { wbsItemId = wbs, costCodeId = costCode, basisValue = basis, note = (string?)null };

    private static object Save(string type, long id, string method, object[] lines, int? expected, string? reason = null) =>
        new { sourceType = type, sourceId = id, method, lines, reason, expectedVersionNo = expected };

    private static async Task<long> WbsAsync(ApiClient api, long projectId, string code, string name) =>
        (await api.OkAsync(api.PostAsync<ProjectProgress>($"/api/projects/{projectId}/wbs", new { parentId = (long?)null, wbsCode = code, wbsName = name, weight = 1m })))
        .Items.Single(i => i.WbsCode == code).Id;

    private static decimal Wbs(CostBreakdown b, long? wbs, Func<CostBreakdownRow, decimal> pick) => b.Rows.Where(r => r.WbsItemId == wbs).Sum(pick);

    [Fact]
    public async Task Contract_split_is_versioned_inherited_by_acceptances_and_never_changes_the_ledger_totals()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var other = await Fin.ActiveProjectAsync(f, admin, director);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, project.Id);
        var a1 = boq.Items.Single(i => i.ItemNo == "A.1");
        var (sub, _) = await Commercial.SupplierAsync(f, admin, "Thầu phụ phân bổ", "SUBCONTRACTOR");
        var foundation = await WbsAsync(admin, project.Id, "01", "Móng");
        var frame = await WbsAsync(admin, project.Id, "02", "Khung");
        var foreign = await WbsAsync(admin, other.Id, "01", "Móng dự án khác");
        var cc = await admin.OkAsync(admin.PostAsync<CostCodeDto>("/api/boqs/cost-codes", new
        {
            costCode = TestData.Unique("PB"), costName = "Thầu phụ móng", costElement = "SUBCONTRACT",
        }));
        var url = Url(project.Id);

        // ---- a draft cost contract is listed (not posted, not allocated) and can be split before approval
        var c = await admin.OkAsync(admin.PostAsync<ContractDetail>("/api/contracts", new
        {
            contractType = "SUBCONTRACT", projectId = project.Id, partnerId = sub.PartnerId, contractName = "Hợp đồng " + TestData.Unique("C"), signedDate = "2026-01-10",
            currencyCode = "VND", originalValue = 0m, vatRate = 8m, advancePercent = 0m, retentionPercent = 0m, warrantyMonths = 12, pricingType = "UNIT_PRICE",
            lines = new[] { new { boqItemId = a1.Id, quantity = 60m, unitPrice = 1_200_000m } }, // 72 000 000
            paymentTerms = new object[] { new { description = "Theo nghiệm thu", termType = "PROGRESS", percent = 100m, dueDays = 15 } },
        }));
        var draft = (await admin.OkAsync(admin.GetAsync<List<CostSourceDto>>($"{url}/sources?unallocated=true"))).Single(s => s.SourceType == "CONTRACT" && s.SourceId == c.Id);
        Assert.Equal((false, "NONE", c.ContractNo), (draft.Posted, draft.Basis, draft.SourceNo));

        // validation: lines, ratio total, duplicates, WBS of another project, unknown source
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<CostSourceDetail>(url, Save("CONTRACT", c.Id, "RATIO", [], null))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<CostSourceDetail>(url, Save("CONTRACT", c.Id, "RATIO", [Line(foundation, 60), Line(frame, 30)], null))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<CostSourceDetail>(url, Save("CONTRACT", c.Id, "RATIO", [Line(foundation, 50), Line(foundation, 50)], null))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<CostSourceDetail>(url, Save("CONTRACT", c.Id, "RATIO", [Line(foreign, 100)], null))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<CostSourceDetail>(url, Save("CONTRACT", long.MaxValue, "RATIO", [Line(frame, 100)], null))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<CostSourceDetail>(url, Save("PAYMENT", c.Id, "RATIO", [Line(frame, 100)], null))).Status);
        // VALUE on the draft: the lines add up to the contract value
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<CostSourceDetail>(url, Save("CONTRACT", c.Id, "VALUE", [Line(foundation, 70_000_000)], null))).Status);

        var v1 = await admin.OkAsync(admin.PostAsync<CostSourceDetail>(url, Save("CONTRACT", c.Id, "RATIO", [Line(foundation, 60, cc.Id), Line(frame, 40)], null)));
        Assert.Equal((1, "OWN"), (v1.Source.ActiveVersionNo!.Value, v1.Source.Basis));
        Assert.Equal("ACTIVE", v1.Versions.Single().Status);
        // a second "first" split is a concurrent change
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync<CostSourceDetail>(url, Save("CONTRACT", c.Id, "RATIO", [Line(frame, 100)], null, "x"))).Status);

        // ---- approval posts 72 000 000 COMMITTED: split 60 / 40, the first line also re-coded to the cost code
        c = await admin.OkAsync(admin.PostAsync<ContractDetail>($"/api/contracts/{c.Id}/submit", null));
        await Commercial.ApproveAsync(director, c.WorkflowInstanceId!.Value);
        var b = await admin.OkAsync(admin.GetAsync<CostBreakdown>($"{url}/breakdown"));
        Assert.Equal(43_200_000m, Wbs(b, foundation, r => r.Committed));
        Assert.Equal(28_800_000m, Wbs(b, frame, r => r.Committed));
        Assert.Equal(cc.Id, b.Rows.Single(r => r.WbsItemId == foundation).CostCodeId);
        Assert.Equal((72_000_000m, 0m, "VND", "WARN"), (b.Committed, b.UnallocatedCommitted, b.CurrencyCode, b.MissingWbsRule));

        // ---- an acceptance without WBS inherits the contract's split; one with a WBS keeps its own
        var inherited = await Fin.ApprovedAcceptanceAsync(admin, director, "SUBCONTRACTOR", project.Id, c.Id, a1.Id, 25m); // 30 000 000
        var own = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>("/api/acceptances", new
        {
            acceptanceType = "SUBCONTRACTOR", projectId = project.Id, contractId = c.Id, wbsItemId = frame,
            lines = new[] { new { boqItemId = a1.Id, quantity = 10m, note = (string?)null } }, // 12 000 000
        }));
        own = await admin.OkAsync(admin.PostAsync<AcceptanceDetail>($"/api/acceptances/{own.Id}/submit", null));
        await Commercial.ApproveAsync(director, own.WorkflowInstanceId!.Value);
        await using (var cn = new SqlConnection(f.ConnectionString))
            Assert.Equal(frame, await cn.ExecuteScalarAsync<long?>(
                "SELECT WbsItemId FROM fin.ProjectLedger WHERE SourceType = N'ACCEPTANCE' AND SourceId = @id", new { id = own.Id }));
        b = await admin.OkAsync(admin.GetAsync<CostBreakdown>($"{url}/breakdown"));
        Assert.Equal(18_000_000m, Wbs(b, foundation, r => r.Incurred));
        Assert.Equal(12_000_000m + 12_000_000m, Wbs(b, frame, r => r.Incurred));
        Assert.Equal(0m, b.UnallocatedIncurred);
        var sources = await admin.OkAsync(admin.GetAsync<List<CostSourceDto>>($"{url}/sources"));
        Assert.Equal("CONTRACT", sources.Single(s => s.SourceType == "ACCEPTANCE" && s.SourceId == inherited.Id).Basis);
        Assert.Equal("DOCUMENT", sources.Single(s => s.SourceType == "ACCEPTANCE" && s.SourceId == own.Id).Basis);
        var before = await Procurement.SummaryAsync(admin, project.Id);
        Assert.Equal((72_000_000m, 42_000_000m), (before.CommittedCost, before.IncurredCost));

        // ---- re-split the contract by value: needs a reason, the version in force, and the posted amount
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<CostSourceDetail>(url,
            Save("CONTRACT", c.Id, "VALUE", [Line(foundation, 18_000_000), Line(frame, 54_000_000)], 1))).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync<CostSourceDetail>(url,
            Save("CONTRACT", c.Id, "VALUE", [Line(foundation, 18_000_000), Line(frame, 54_000_000)], 2, "Điều chỉnh"))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<CostSourceDetail>(url,
            Save("CONTRACT", c.Id, "VALUE", [Line(foundation, 18_000_000), Line(frame, 50_000_000)], 1, "Điều chỉnh"))).Status);
        var v2 = await admin.OkAsync(admin.PostAsync<CostSourceDetail>(url,
            Save("CONTRACT", c.Id, "VALUE", [Line(foundation, 18_000_000), Line(frame, 54_000_000)], 1, "Điều chỉnh theo thiết kế")));
        Assert.Equal(["ACTIVE", "SUPERSEDED"], v2.Versions.Select(v => v.Status).ToArray());
        Assert.Equal(2, v2.Source.ActiveVersionNo);
        Assert.Contains(v2.Split, s => s.Stage == "COMMITTED" && s.WbsItemId == frame && s.Amount == 54_000_000m);
        b = await admin.OkAsync(admin.GetAsync<CostBreakdown>($"{url}/breakdown"));
        Assert.Equal((18_000_000m, 7_500_000m), (Wbs(b, foundation, r => r.Committed), Wbs(b, foundation, r => r.Incurred)));
        Assert.Equal((54_000_000m, 22_500_000m + 12_000_000m), (Wbs(b, frame, r => r.Committed), Wbs(b, frame, r => r.Incurred)));

        // ---- cancelling the split: the inherited acceptance becomes "not allocated"; totals and reconciliations never move
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<CostSourceDetail>($"{url}/cancel",
            new { sourceType = "CONTRACT", sourceId = c.Id, reason = " ", expectedVersionNo = 2 })).Status);
        var cancelled = await admin.OkAsync(admin.PostAsync<CostSourceDetail>($"{url}/cancel",
            new { sourceType = "CONTRACT", sourceId = c.Id, reason = "Chờ thiết kế mới", expectedVersionNo = 2 }));
        Assert.Null(cancelled.Source.ActiveVersionNo);
        Assert.Equal("CANCELLED", cancelled.Versions.First().Status);
        b = await admin.OkAsync(admin.GetAsync<CostBreakdown>($"{url}/breakdown"));
        Assert.Equal((72_000_000m, 30_000_000m, 2), (b.UnallocatedCommitted, b.UnallocatedIncurred, b.UnallocatedSources));
        var unallocated = await admin.OkAsync(admin.GetAsync<List<CostSourceDto>>($"{url}/sources?unallocated=true"));
        Assert.Contains(unallocated, s => s.SourceType == "ACCEPTANCE" && s.SourceId == inherited.Id);
        Assert.DoesNotContain(unallocated, s => s.SourceType == "ACCEPTANCE" && s.SourceId == own.Id);
        var after = await Procurement.SummaryAsync(admin, project.Id);
        Assert.Equal((before.CommittedCost, before.IncurredCost), (after.CommittedCost, after.IncurredCost));
        Assert.True(after.ContractReconciled && after.AcceptanceReconciled);
        // the ledger itself was never touched by the allocation: one row per source line, none reversed
        await using (var cn = new SqlConnection(f.ConnectionString))
            Assert.Equal((3, 0), await cn.QuerySingleAsync<(int, int)>("""
                SELECT COUNT(*), SUM(CASE WHEN ReversalOfId IS NOT NULL THEN 1 ELSE 0 END) FROM fin.ProjectLedger
                WHERE ProjectId = @p AND Category = N'COST'
                """, new { p = project.Id }));
    }

    [Fact]
    public async Task Block_rule_refuses_cost_without_wbs_and_only_finance_managers_change_allocations()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var accountant = await Fin.AccountantAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var wbs = await WbsAsync(admin, project.Id, "01", "Hoàn thiện");
        var (supplier, _) = await Commercial.SupplierAsync(f, admin, "NCC dịch vụ");
        var url = Url(project.Id);
        var engUser = await TestData.CreateUserAsync(f, admin, "ks", [("SITE_ENGINEER", "PROJECT", project.Id)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);

        // ---- policy: WARN by default; a site engineer can neither read nor change it
        var policy = await admin.OkAsync(admin.GetAsync<ProjectCostPolicyDto>($"{url}/policy"));
        Assert.Equal(("WARN", (string?)null), (policy.MissingWbsRule, policy.RowVersion));
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.GetAsync<List<CostSourceDto>>($"{url}/sources")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PutAsync<ProjectCostPolicyDto>($"{url}/policy", new { missingWbsRule = "ALLOW" })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync<ProjectCostPolicyDto>($"{url}/policy", new { missingWbsRule = "NEVER" })).Status);
        policy = await admin.OkAsync(admin.PutAsync<ProjectCostPolicyDto>($"{url}/policy", new { missingWbsRule = "BLOCK" }));
        Assert.Equal("BLOCK", policy.MissingWbsRule);
        // a stale copy (created meanwhile / old row version) is refused
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsync<ProjectCostPolicyDto>($"{url}/policy", new { missingWbsRule = "ALLOW" })).Status);

        // ---- an invoice without WBS cannot post; split to a WBS item first, then it posts
        var inv = await accountant.OkAsync(accountant.PostAsync<ApInvoiceDetail>("/api/ap-invoices", new
        {
            partnerId = supplier.PartnerId, projectId = project.Id, poId = (long?)null, paymentClaimId = (long?)null, outsideContract = false,
            invoiceSeries = "1C26TDV", invoiceNo = TestData.Unique("HD"), invoiceDate = Today, subtotalAmount = 5_000_000m, vatAmount = 400_000m,
            dueDate = (string?)null, description = "Dịch vụ vệ sinh công trường",
        }));
        var refused = await accountant.PostAsync<ApInvoiceDetail>($"/api/ap-invoices/{inv.Id}/post", null);
        Assert.Equal("WBS_REQUIRED", refused.Error!.Code);
        Assert.Equal("DRAFT", (await accountant.OkAsync(accountant.GetAsync<ApInvoiceDetail>($"/api/ap-invoices/{inv.Id}"))).Status);
        // a site engineer does not manage budgets: cannot allocate
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<CostSourceDetail>(url, Save("AP_INVOICE", inv.Id, "RATIO", [Line(wbs, 100)], null))).Status);
        // a split with a line on a cost code only still leaves cost without WBS
        var cc = await admin.OkAsync(admin.PostAsync<CostCodeDto>("/api/boqs/cost-codes", new { costCode = TestData.Unique("DV"), costName = "Dịch vụ", costElement = "OTHER" }));
        await admin.OkAsync(admin.PostAsync<CostSourceDetail>(url, Save("AP_INVOICE", inv.Id, "VALUE", [Line(wbs, 3_000_000), Line(null, 2_000_000, cc.Id)], null)));
        Assert.Equal("WBS_REQUIRED", (await accountant.PostAsync<ApInvoiceDetail>($"/api/ap-invoices/{inv.Id}/post", null)).Error!.Code);
        await admin.OkAsync(admin.PostAsync<CostSourceDetail>(url, Save("AP_INVOICE", inv.Id, "RATIO", [Line(wbs, 100, cc.Id)], 1, "Toàn bộ cho hoàn thiện")));
        inv = await accountant.OkAsync(accountant.PostAsync<ApInvoiceDetail>($"/api/ap-invoices/{inv.Id}/post", null));
        Assert.Equal("POSTED", inv.Status);
        var b = await admin.OkAsync(admin.GetAsync<CostBreakdown>($"{url}/breakdown"));
        Assert.Equal((5_000_000m, 0m, "BLOCK"), (Wbs(b, wbs, r => r.Incurred), b.UnallocatedIncurred, b.MissingWbsRule));

        // ---- back to ALLOW with the current row version; another project's user sees nothing of this project
        await admin.OkAsync(admin.PutAsync<ProjectCostPolicyDto>($"{url}/policy", new { missingWbsRule = "ALLOW", rowVersion = policy.RowVersion }));
        var otherProject = await Fin.ActiveProjectAsync(f, admin, director);
        var pmUser = await TestData.CreateUserAsync(f, admin, "pm", [("PROJECT_MANAGER", "PROJECT", otherProject.Id)]);
        var pm = await f.LoginAsync(pmUser.UserName, TestData.Password);
        var status = (await pm.GetAsync<CostBreakdown>($"{url}/breakdown")).Status;
        Assert.True(status is HttpStatusCode.NotFound or HttpStatusCode.Forbidden, status.ToString());
    }
}

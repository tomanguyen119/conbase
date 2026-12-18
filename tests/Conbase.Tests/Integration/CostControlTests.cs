using System.Net;
using ClosedXML.Excel;
using Conbase.Application.Construction;
using Conbase.Application.Estimates;
using Conbase.Application.Finance;
using Conbase.Application.Purchasing;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// V064 / V065 – budget by WBS × CBS with monthly phasing (from an approved estimate, by hand or from Excel), cost control rows with EAC by forecast /
/// committed / remaining budget / CPI, the by-code report as their sum, drill-down to the documents, and the budget-overrun rule BLOCK.
/// </summary>
[Collection("api")]
public class CostControlTests(ConbaseFactory f)
{
    private static readonly string Today = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd");

    private static async Task<WbsItemDto> WbsAsync(ApiClient api, long projectId, string code, string name) =>
        (await api.OkAsync(api.PostAsync<ProjectProgress>($"/api/projects/{projectId}/wbs", new { parentId = (long?)null, wbsCode = code, wbsName = name, weight = 1m })))
        .Items.Single(i => i.WbsCode == code);

    private static async Task<CostCodeDto> CodeAsync(ApiClient api, string name, string element) =>
        await api.OkAsync(api.PostAsync<CostCodeDto>("/api/boqs/cost-codes", new { costCode = TestData.Unique("NS"), costName = name, costElement = element }));

    private static object Period(string month, decimal amount) => new { month, amount };

    private static MultipartFormDataContent Form(byte[] bytes, bool apply, string? rowVersion)
    {
        var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(bytes), "file", "ngansach.xlsx");
        form.Add(new StringContent(apply ? "true" : "false"), "apply");
        if (rowVersion is not null) form.Add(new StringContent(rowVersion), "rowVersion");
        return form;
    }

    private static byte[] Workbook(string[] headers, params object?[][] rows)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("NS");
        for (var c = 0; c < headers.Length; c++) ws.Cell(1, c + 1).Value = headers[c];
        for (var r = 0; r < rows.Length; r++)
            for (var c = 0; c < rows[r].Length; c++)
                if (rows[r][c] is { } v) ws.Cell(r + 2, c + 1).Value = v.ToString();
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    [Fact]
    public async Task Budget_comes_from_an_approved_estimate_or_excel_with_monthly_phasing_copied_to_the_next_version()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var accountant = await Fin.AccountantAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var engUser = await TestData.CreateUserAsync(f, admin, "ks", [("SITE_ENGINEER", "PROJECT", project.Id)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);
        var foundation = await WbsAsync(admin, project.Id, "01", "Móng");
        var frame = await WbsAsync(admin, project.Id, "02", "Khung");
        var concrete = await CodeAsync(admin, "Bê tông", "MATERIAL");
        var other = await CodeAsync(admin, "Chi phí khác", "OTHER");

        // ---- BOQ: A.1 on a cost code (200 000 000), A.2 without one (24 000 000); items linked to WBS (as the WBS Builder "from BOQ" does)
        var m3 = (await Commercial.CatalogAsync(admin)).Uoms.Single(u => u.UomCode == "M3");
        var boq = await admin.OkAsync(admin.PostAsync<BoqDetail>("/api/boqs", new { boqName = "BOQ ngân sách", boqType = "CONTRACT", projectId = project.Id, currencyCode = "VND" }));
        boq = await admin.OkAsync(admin.PostAsync<BoqDetail>($"/api/boqs/{boq.Id}/items", new { itemNo = "A", itemType = "SECTION", description = "Phần thân", quantity = 0m, unitPrice = 0m, sortOrder = 1 }));
        var section = boq.Items.Single();
        boq = await admin.OkAsync(admin.PostAsync<BoqDetail>($"/api/boqs/{boq.Id}/items", new
        {
            parentItemId = section.Id, itemNo = "A.1", itemType = "WORK", description = "Bê tông móng", uomId = m3.Id, quantity = 100m, unitPrice = 2_000_000m,
            costCodeId = concrete.Id, sortOrder = 2,
        }));
        boq = await admin.OkAsync(admin.PostAsync<BoqDetail>($"/api/boqs/{boq.Id}/items", new
        {
            parentItemId = section.Id, itemNo = "A.2", itemType = "WORK", description = "Cốp pha khung", uomId = m3.Id, quantity = 20m, unitPrice = 1_200_000m, sortOrder = 3,
        }));
        await using (var cn = new SqlConnection(f.ConnectionString))
            await cn.ExecuteAsync("""
                UPDATE est.BoqItem SET WbsItemId = CASE ItemNo WHEN N'A.1' THEN @foundation ELSE @frame END WHERE BoqId = @boq AND ItemNo IN (N'A.1', N'A.2')
                """, new { foundation = foundation.Id, frame = frame.Id, boq = boq.Id });
        boq = await EstimateReview.ApproveBoqAsync(admin, director, boq.Id);
        var est = await admin.OkAsync(admin.PostAsync<EstimateDto>("/api/estimates", new { boqId = boq.Id, estimateType = "BUDGET", overheadPct = 5m, profitPct = 5m, vatPct = 8m }));

        var budget = await accountant.OkAsync(accountant.PostAsync<BudgetDetail>($"/api/projects/{project.Id}/budgets", null));
        // an estimate not approved yet is refused, and is not offered
        Assert.Empty(await accountant.OkAsync(accountant.GetAsync<List<BudgetEstimateOption>>($"/api/projects/{project.Id}/budget-estimates")));
        Assert.Equal("ESTIMATE_NOT_APPROVED", (await accountant.PostAsync<BudgetDetail>($"/api/budgets/{budget.Id}/from-estimate",
            new { estimateId = est.Id, defaultCostCodeId = other.Id, rowVersion = budget.RowVersion })).Error!.Code);
        await EstimateReview.ApproveEstimateAsync(admin, director, est.Id);
        Assert.Equal(est.Id, (await accountant.OkAsync(accountant.GetAsync<List<BudgetEstimateOption>>($"/api/projects/{project.Id}/budget-estimates"))).Single().Id);
        // the site engineer does not manage budgets
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<BudgetDetail>($"/api/budgets/{budget.Id}/from-estimate",
            new { estimateId = est.Id, defaultCostCodeId = other.Id, rowVersion = budget.RowVersion })).Status);
        // A.2 has no cost code: refused without a default, with the amount concerned
        var missing = await accountant.PostAsync<BudgetDetail>($"/api/budgets/{budget.Id}/from-estimate", new { estimateId = est.Id, rowVersion = budget.RowVersion });
        Assert.Equal("ESTIMATE_COST_CODE_MISSING", missing.Error!.Code);
        Assert.Contains("24.000.000", missing.Error.Message.Replace(",", "."));
        budget = await accountant.OkAsync(accountant.PostAsync<BudgetDetail>($"/api/budgets/{budget.Id}/from-estimate",
            new { estimateId = est.Id, defaultCostCodeId = other.Id, rowVersion = budget.RowVersion }));
        Assert.Equal((224_000_000m, est.Id, est.EstimateNo), (budget.TotalAmount, budget.EstimateId!.Value, budget.EstimateNo));
        Assert.Equal(200_000_000m, budget.Lines.Single(l => l.CostCodeId == concrete.Id && l.WbsItemId == foundation.Id).Amount);
        Assert.Equal(24_000_000m, budget.Lines.Single(l => l.CostCodeId == other.Id && l.WbsItemId == frame.Id).Amount);

        // ---- monthly phasing: checked against the line amount
        object Lines(object[] p1, object[] p2) => new
        {
            lines = new object[]
            {
                new { costCodeId = concrete.Id, wbsItemId = foundation.Id, description = "Móng", amount = 200_000_000m, periods = p1 },
                new { costCodeId = other.Id, wbsItemId = frame.Id, description = "Khung", amount = 24_000_000m, periods = p2 },
            },
            rowVersion = budget.RowVersion,
        };
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PutAsync<BudgetDetail>($"/api/budgets/{budget.Id}",
            Lines([Period("2026-01", 120_000_000m), Period("2026-02", 100_000_000m)], []))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PutAsync<BudgetDetail>($"/api/budgets/{budget.Id}", Lines([Period("2026-13", 1m)], []))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PutAsync<BudgetDetail>($"/api/budgets/{budget.Id}",
            Lines([Period("2026-01", 1m), Period("2026-01", 2m)], []))).Status);
        budget = await accountant.OkAsync(accountant.PutAsync<BudgetDetail>($"/api/budgets/{budget.Id}",
            Lines([Period("2026-01", 120_000_000m), Period("2026-02", 80_000_000m)], [Period("2026-02", 20_000_000m), Period("2026-03", 0m)])));
        var line1 = budget.Lines.Single(l => l.CostCodeId == concrete.Id);
        Assert.Equal(["2026-01", "2026-02"], line1.Periods.Select(p => p.Month).ToArray());
        Assert.Equal(20_000_000m, budget.Lines.Single(l => l.CostCodeId == other.Id).Periods.Single().Amount); // zero months are dropped

        // ---- Excel export: one column per phased month
        var file = await accountant.Http.GetAsync($"/api/budgets/{budget.Id}/export");
        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        Assert.Single(f.Exports.For("FINANCE", budget.Id)); // docs/27: through the Export Security Pipeline
        using (var wb = new XLWorkbook(new MemoryStream(await file.Content.ReadAsByteArrayAsync())))
        {
            var ws = wb.Worksheets.First();
            Assert.Equal(["Mã chi phí", "Tên chi phí", "Mã WBS", "Tên hạng mục WBS", "Diễn giải", "Số tiền", "2026-01", "2026-02"],
                Enumerable.Range(1, 8).Select(c => ws.Cell(1, c).GetString()).ToArray());
            Assert.Contains(Enumerable.Range(2, 2), r => ws.Cell(r, 1).GetString() == concrete.CostCode && ws.Cell(r, 3).GetString() == "01"
                && ws.Cell(r, 6).GetString() == "200000000" && ws.Cell(r, 7).GetString() == "120000000");
        }

        // ---- Excel import: every row checked first; nothing is written with an error
        string[] headers = ["Mã chi phí", "Mã WBS", "Diễn giải", "Số tiền", "2026-04", "2026-05"];
        var bad = await accountant.OkAsync(accountant.SendFormAsync<BudgetImportResult>($"/api/budgets/{budget.Id}/import", Form(Workbook(headers,
            [concrete.CostCode, "01", "Móng", "150000000", "100000000", "60000000"],   // phasing above the amount
            ["KHONG-CO", "", "x", "1", null, null],                                     // unknown code
            [other.CostCode, "99", "x", "1", null, null],                               // unknown WBS
            [other.CostCode, "", "x", "-5", null, null]), apply: true, budget.RowVersion)));
        Assert.False(bad.Applied);
        Assert.Equal([2, 3, 4, 5], bad.Errors.Select(e => e.Row).ToArray());
        Assert.Equal(224_000_000m, (await accountant.OkAsync(accountant.GetAsync<BudgetDetail>($"/api/budgets/{budget.Id}"))).TotalAmount);
        var good = Workbook(headers, [concrete.CostCode, "01", "Móng", "150000000", "100000000", "50000000"], [other.CostCode, "", "Dự phòng", "30000000", null, null]);
        var check = await accountant.OkAsync(accountant.SendFormAsync<BudgetImportResult>($"/api/budgets/{budget.Id}/import", Form(good, apply: false, null)));
        Assert.Equal((false, 2, 180_000_000m, 1, 0), (check.Applied, check.Lines, check.Total, check.PhasedLines, check.Errors.Count));
        // a stale row version is a concurrent change
        Assert.Equal(HttpStatusCode.Conflict, (await accountant.SendFormAsync<BudgetImportResult>($"/api/budgets/{budget.Id}/import",
            Form(good, apply: true, "AAAAAAAAAAA="))).Status);
        var imported = await accountant.OkAsync(accountant.SendFormAsync<BudgetImportResult>($"/api/budgets/{budget.Id}/import", Form(good, apply: true, budget.RowVersion)));
        Assert.True(imported.Applied);
        budget = imported.Budget!;
        Assert.Equal(180_000_000m, budget.TotalAmount);
        Assert.Null(budget.Lines.Single(l => l.CostCodeId == other.Id).WbsItemId);
        Assert.Equal(150_000_000m, budget.Lines.Single(l => l.CostCodeId == concrete.Id).Periods.Sum(p => p.Amount));

        // ---- approve, then a revision starts from the approved lines and their phasing
        budget = await accountant.OkAsync(accountant.PostAsync<BudgetDetail>($"/api/budgets/{budget.Id}/submit", null));
        await Commercial.ApproveAsync(director, budget.WorkflowInstanceId!.Value);
        var revised = await accountant.OkAsync(accountant.PostAsync<BudgetDetail>($"/api/projects/{project.Id}/budgets", null));
        Assert.Equal(("REVISED", 180_000_000m), (revised.BudgetType, revised.TotalAmount));
        Assert.Equal(["2026-04", "2026-05"], revised.Lines.Single(l => l.CostCodeId == concrete.Id).Periods.Select(p => p.Month).ToArray());
        // cost control: the approved budget, phased months and the not-phased rest
        var cc = await admin.OkAsync(admin.GetAsync<CostControl>($"/api/projects/{project.Id}/cost-control"));
        Assert.Equal((180_000_000m, 30_000_000m), (cc.Budget, cc.UnphasedBudget));
        Assert.Equal([("2026-04", 100_000_000m, 100_000_000m), ("2026-05", 50_000_000m, 150_000_000m)],
            cc.Months.Select(m => (m.Month, m.Planned, m.CumulativePlanned)).ToArray());
    }

    [Fact]
    public async Task Cost_control_works_out_eac_by_forecast_remaining_budget_and_cpi_and_the_block_rule_refuses_commitments_over_budget()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var accountant = await Fin.AccountantAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var engUser = await TestData.CreateUserAsync(f, admin, "ks", [("SITE_ENGINEER", "PROJECT", project.Id)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);
        var w1 = await WbsAsync(admin, project.Id, "01", "Móng");
        var w2 = await WbsAsync(admin, project.Id, "02", "Khung");
        var code = await CodeAsync(admin, "Vật liệu chính", "MATERIAL");
        var url = $"/api/projects/{project.Id}/cost-control";
        var policyUrl = $"/api/projects/{project.Id}/cost-allocation/policy";

        var budget = await admin.OkAsync(admin.PostAsync<BudgetDetail>($"/api/projects/{project.Id}/budgets", null));
        budget = await admin.OkAsync(admin.PutAsync<BudgetDetail>($"/api/budgets/{budget.Id}", new
        {
            lines = new object[]
            {
                new { costCodeId = code.Id, wbsItemId = w1.Id, description = "Móng", amount = 100_000_000m, periods = new[] { Period("2026-01", 60_000_000m) } },
                new { costCodeId = code.Id, wbsItemId = w2.Id, description = "Khung", amount = 50_000_000m },
            },
            rowVersion = budget.RowVersion,
        }));
        budget = await admin.OkAsync(admin.PostAsync<BudgetDetail>($"/api/budgets/{budget.Id}/submit", null));
        await Commercial.ApproveAsync(director, budget.WorkflowInstanceId!.Value);

        // ---- a purchase order on the code, split to w1 before approval: 60 000 000 committed
        var cement = await Commercial.ActiveMaterialAsync(admin, "Xi măng " + TestData.Unique("X"));
        var (supplier, _) = await Commercial.SupplierAsync(f, admin, "NCC vật liệu " + TestData.Unique("S"));
        async Task<PoDetail> PoAsync(decimal qty)
        {
            var po = await admin.OkAsync(admin.PostAsync<PoDetail>("/api/purchase-orders", new
            {
                projectId = project.Id, supplierPartnerId = supplier.PartnerId, currencyCode = "VND",
                lines = new[] { new { materialId = cement.Id, quantity = qty, unitPrice = 60_000m, vatRate = 10m, costCodeId = (long?)code.Id } },
            }));
            await admin.OkAsync(admin.PostAsync<CostSourceDetail>($"/api/projects/{project.Id}/cost-allocation", new
            {
                sourceType = "PO", sourceId = po.Id, method = "RATIO", reason = (string?)null, expectedVersionNo = (int?)null,
                lines = new[] { new { wbsItemId = (long?)w1.Id, costCodeId = (long?)null, basisValue = 100m, note = (string?)null } },
            }));
            return await admin.OkAsync(admin.PostAsync<PoDetail>($"/api/purchase-orders/{po.Id}/submit", null));
        }
        var po1 = await PoAsync(1_000m);
        await Commercial.ApproveAsync(director, po1.WorkflowInstanceId!.Value);

        CostControlRow Row(CostControl c, WbsItemDto w) => c.Rows.Single(r => r.WbsItemId == w.Id && r.CostCodeId == code.Id);
        var cc = await admin.OkAsync(admin.GetAsync<CostControl>(url));
        Assert.Equal(("COMMITTED", "NONE"), (cc.EacMethod, cc.BudgetOverrunRule));
        Assert.Equal((100_000_000m, 60_000_000m, 60_000_000m, 40_000_000m, "COMMITTED"),
            (Row(cc, w1).Budget, Row(cc, w1).Committed, Row(cc, w1).EstimateAtCompletion, Row(cc, w1).Variance, Row(cc, w1).EacBasis));
        Assert.Equal(0m, Row(cc, w2).EstimateAtCompletion);
        // the by-code report is the sum of the rows
        var report = await admin.OkAsync(admin.GetAsync<CostReport>($"/api/projects/{project.Id}/cost-report"));
        var byCode = report.Lines.Single(l => l.CostCodeId == code.Id);
        Assert.Equal((150_000_000m, 60_000_000m, cc.EstimateAtCompletion), (byCode.Budget, byCode.Committed, byCode.EstimateAtCompletion));

        // ---- EAC method "remaining budget": at least the budget of every row
        var policy = await admin.OkAsync(admin.GetAsync<ProjectCostPolicyDto>(policyUrl));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync<ProjectCostPolicyDto>(policyUrl, new { missingWbsRule = "WARN", eacMethod = "GUESS" })).Status);
        policy = await admin.OkAsync(admin.PutAsync<ProjectCostPolicyDto>(policyUrl, new { missingWbsRule = "WARN", eacMethod = "BUDGET_REMAINING", rowVersion = policy.RowVersion }));
        cc = await admin.OkAsync(admin.GetAsync<CostControl>(url));
        Assert.Equal((100_000_000m, 50_000_000m, "BUDGET_REMAINING"), (Row(cc, w1).EstimateAtCompletion, Row(cc, w2).EstimateAtCompletion, Row(cc, w2).EacBasis));

        // ---- a forecast on (code, w2) by remaining quantity × unit cost overrides the method for that row only
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<List<ForecastDto>>($"/api/projects/{project.Id}/cost-forecasts", new
        {
            costCodeId = code.Id, wbsItemId = w2.Id, estimateToComplete = 0m, method = "REMAINING_QTY", remainingQuantity = 10m,
        })).Status);
        var forecasts = await admin.OkAsync(admin.PostAsync<List<ForecastDto>>($"/api/projects/{project.Id}/cost-forecasts", new
        {
            costCodeId = code.Id, wbsItemId = w2.Id, estimateToComplete = 1m, note = "Còn 10 tấn thép", method = "REMAINING_QTY", remainingQuantity = 10m, unitCost = 7_000_000m,
        }));
        var f1 = forecasts.Single(x => x.WbsItemId == w2.Id);
        Assert.Equal((70_000_000m, "REMAINING_QTY", "02"), (f1.EstimateToComplete, f1.Method, f1.WbsCode));
        // the same day and key replaces it (no second row)
        forecasts = await admin.OkAsync(admin.PostAsync<List<ForecastDto>>($"/api/projects/{project.Id}/cost-forecasts", new
        {
            costCodeId = code.Id, wbsItemId = w2.Id, estimateToComplete = 1m, method = "REMAINING_QTY", remainingQuantity = 10m, unitCost = 6_000_000m,
        }));
        Assert.Equal(60_000_000m, forecasts.Single(x => x.WbsItemId == w2.Id).EstimateToComplete);
        cc = await admin.OkAsync(admin.GetAsync<CostControl>(url));
        Assert.Equal((60_000_000m, -10_000_000m, "FORECAST", false), (Row(cc, w2).EstimateAtCompletion, Row(cc, w2).Variance, Row(cc, w2).EacBasis, Row(cc, w2).OverBudget));
        Assert.Equal(100_000_000m, Row(cc, w1).EstimateAtCompletion);
        // the WARN rule flags the row over budget
        policy = await admin.OkAsync(admin.PutAsync<ProjectCostPolicyDto>(policyUrl, new { missingWbsRule = "WARN", budgetOverrunRule = "WARN", rowVersion = policy.RowVersion }));
        Assert.Equal(("WARN", "BUDGET_REMAINING"), (policy.BudgetOverrunRule, policy.EacMethod)); // a value not sent is kept
        cc = await admin.OkAsync(admin.GetAsync<CostControl>(url));
        Assert.Equal((true, 1), (Row(cc, w2).OverBudget, cc.OverBudgetRows));

        // ---- CPI: 30 000 000 incurred on w1 at 20 % progress → EV 20 000 000, CPI 0.6667, EAC 100 000 000 × 30 / 20 = 150 000 000
        var inv = await accountant.OkAsync(accountant.PostAsync<ApInvoiceDetail>("/api/ap-invoices", new
        {
            partnerId = supplier.PartnerId, projectId = project.Id, poId = (long?)null, paymentClaimId = (long?)null, outsideContract = false,
            invoiceSeries = "1C26TCC", invoiceNo = TestData.Unique("HD"), invoiceDate = Today, subtotalAmount = 30_000_000m, vatAmount = 3_000_000m,
            dueDate = (string?)null, description = "Vật liệu móng",
        }));
        await admin.OkAsync(admin.PostAsync<CostSourceDetail>($"/api/projects/{project.Id}/cost-allocation", new
        {
            sourceType = "AP_INVOICE", sourceId = inv.Id, method = "RATIO", reason = (string?)null, expectedVersionNo = (int?)null,
            lines = new[] { new { wbsItemId = (long?)w1.Id, costCodeId = (long?)code.Id, basisValue = 100m, note = (string?)null } },
        }));
        await accountant.OkAsync(accountant.PostAsync<ApInvoiceDetail>($"/api/ap-invoices/{inv.Id}/post", null));
        var entry = await eng.OkAsync(eng.PostAsync<ProgressEntryDto>($"/api/projects/{project.Id}/progress", new { wbsItemId = w1.Id, progressPercent = 20m }));
        await eng.OkAsync(eng.PostAsync<ProgressEntryDto>($"/api/progress-entries/{entry.Id}/submit", null));
        await admin.OkAsync(admin.PostAsync<ProgressEntryDto>($"/api/progress-entries/{entry.Id}/verify", null));
        policy = await admin.OkAsync(admin.PutAsync<ProjectCostPolicyDto>(policyUrl, new { missingWbsRule = "WARN", eacMethod = "CPI", rowVersion = policy.RowVersion }));
        cc = await admin.OkAsync(admin.GetAsync<CostControl>(url));
        var r1 = Row(cc, w1);
        Assert.Equal((30_000_000m, 20_000_000m, 0.6667m, 150_000_000m, "CPI", true), (r1.Incurred, r1.EarnedValue, r1.Cpi, r1.EstimateAtCompletion, r1.EacBasis, r1.OverBudget));
        Assert.Equal(120_000_000m, r1.EstimateToComplete);
        // w2 has no progress: CPI falls back to the remaining budget – but its forecast wins
        Assert.Equal("FORECAST", Row(cc, w2).EacBasis);
        Assert.Equal(cc.EstimateAtCompletion, (await admin.OkAsync(admin.GetAsync<CostReport>($"/api/projects/{project.Id}/cost-report"))).EstimateAtCompletion);

        // ---- drill-down to the documents of a cell (ledger readers only)
        var entries = await accountant.OkAsync(accountant.GetAsync<List<CostControlEntry>>($"{url}/entries?wbsItemId={w1.Id}&costCodeId={code.Id}"));
        Assert.Equal([("AP_INVOICE", "INCURRED", 30_000_000m, "OWN"), ("PO", "COMMITTED", 60_000_000m, "OWN")],
            entries.OrderBy(e => e.SourceType).Select(e => (e.SourceType, e.Stage, e.Amount, e.Basis)).ToArray());
        Assert.Equal(po1.PoNo, entries.Single(e => e.SourceType == "PO").SourceNo);
        Assert.Empty(await accountant.OkAsync(accountant.GetAsync<List<CostControlEntry>>($"{url}/entries?wbsItemId=0&costCodeId=0")));
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.GetAsync<CostControl>(url)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.GetAsync<List<CostControlEntry>>($"{url}/entries?wbsItemId={w1.Id}&costCodeId={code.Id}")).Status);

        // ---- BLOCK: code budget 150 000 000, committed 60 000 000. +48 000 000 passes; +48 000 000 more would make 156 000 000 – refused
        await admin.OkAsync(admin.PutAsync<ProjectCostPolicyDto>(policyUrl, new { missingWbsRule = "WARN", budgetOverrunRule = "BLOCK", rowVersion = policy.RowVersion }));
        var po2 = await PoAsync(800m);
        await Commercial.ApproveAsync(director, po2.WorkflowInstanceId!.Value);
        var po3 = await PoAsync(800m);
        var tasks = await director.OkAsync(director.GetAsync<PagedResult<Conbase.Application.Workflow.TaskListItem>>("/api/workflow/tasks?pageSize=200"));
        var task = tasks.Items.Single(t => t.InstanceId == po3.WorkflowInstanceId);
        var refused = await director.PostAsync<Conbase.Application.Workflow.InstanceDetail>($"/api/workflow/tasks/{task.TaskId}/act", new { action = "APPROVE", comment = "Đồng ý" });
        Assert.Equal("BUDGET_EXCEEDED", refused.Error!.Code);
        Assert.Contains(code.CostCode, refused.Error.Message);
        Assert.Equal(108_000_000m, (await Procurement.SummaryAsync(admin, project.Id)).CommittedCost);
        Assert.NotEqual("APPROVED", (await admin.OkAsync(admin.GetAsync<PoDetail>($"/api/purchase-orders/{po3.Id}"))).Status);
    }
}

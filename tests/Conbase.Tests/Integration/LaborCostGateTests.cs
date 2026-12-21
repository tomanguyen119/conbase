using System.Net;
using Conbase.Application.Admin;
using Conbase.Application.Construction;
using Conbase.Application.Finance;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Đợt 2 – W2-02: labour cost.
/// D2-3: a labour batch (manual or HrOnline pull) is refused on a CLOSED / CANCELLED project (PROJECT_NOT_OPEN) and on a settled scope (WBS_SETTLED),
/// the same gate stock documents and equipment costs go through.
/// Lines: a labour batch may name a WBS item / cost code per line (checked against the project) instead of always landing "not allocated".
/// D7: read-only reconciliation of site-diary person-days against the labour batches of the same fiscal period.
/// </summary>
[Collection("api")]
public class LaborCostGateTests(ConbaseFactory f)
{
    private static async Task<FiscalPeriodDto> PeriodAsync(ConbaseFactory f, ApiClient admin, int month = 6)
    {
        int year;
        await using (var db = f.OpenDb())
        {
            var used = (await db.QueryAsync<int>("SELECT DISTINCT YEAR(StartDate) FROM core.FiscalPeriod")).ToHashSet();
            year = Enumerable.Range(1600, 300).Where(y => !used.Contains(y)).OrderBy(_ => Random.Shared.Next()).First();
        }
        var last = DateTime.DaysInMonth(year, month);
        return await admin.OkAsync(admin.PostAsync<FiscalPeriodDto>("/api/admin/fiscal-periods", new
        {
            periodCode = $"{year}-{month:00}", startDate = $"{year}-{month:00}-01", endDate = $"{year}-{month:00}-{last}",
        }));
    }

    private static async Task<long> WbsAsync(ApiClient api, long projectId, string code) =>
        (await api.OkAsync(api.PostAsync<ProjectProgress>($"/api/projects/{projectId}/wbs", new { parentId = (long?)null, wbsCode = code, wbsName = "Hạng mục " + code, weight = 1m })))
        .Items.Single(i => i.WbsCode == code).Id;

    private static object Import(long periodId, decimal amount, object[]? lines = null) => new
    {
        fiscalPeriodId = periodId, hrOnlineBatchRef = TestData.Unique("HRO"), employeeCount = 10, amount, lines,
    };

    private static object Line(long? wbs, long? code, decimal amount) => new { wbsItemId = wbs, costCodeId = code, amount };

    private async Task<decimal> LaborLedgerAsync(long projectId)
    {
        await using var db = f.OpenDb();
        return await db.ExecuteScalarAsync<decimal>("SELECT ISNULL(SUM(Amount), 0) FROM fin.ProjectLedger WHERE ProjectId = @projectId AND SourceType = N'LABOR'", new { projectId });
    }

    private async Task SettleAsync(long projectId, long? wbsItemId)
    {
        await using var db = f.OpenDb();
        await db.ExecuteAsync("""
            INSERT fin.CostSettlement(TenantId, CompanyId, ProjectId, WbsItemId, SettlementNo, AsOfDate, Status, ApprovedAt)
            SELECT TenantId, CompanyId, Id, @wbsItemId, @no, CAST(SYSUTCDATETIME() AS date), N'APPROVED', SYSUTCDATETIME() FROM prj.Project WHERE Id = @projectId
            """, new { no = TestData.Unique("QTCP"), projectId, wbsItemId });
    }

    private async Task SetStatusAsync(long projectId, string status)
    {
        await using var db = f.OpenDb();
        await db.ExecuteAsync("UPDATE prj.Project SET Status = @status WHERE Id = @projectId", new { projectId, status });
    }

    // ------------------------------------------------------------------------------------------------ D2-3
    [Fact]
    public async Task D23_labor_cost_is_refused_on_a_closed_project()
    {
        var admin = await f.LoginAsync();
        var investor = await TestData.CreateInvestorAsync(admin);
        var period = await PeriodAsync(f, admin);
        var closed = await TestData.CreateProjectAsync(admin, investor.Id);
        await SetStatusAsync(closed.Id, "CLOSED");
        var r = await admin.PostAsync<List<LaborImportDto>>($"/api/projects/{closed.Id}/labor-costs", Import(period.Id, 100_000_000m));
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "PROJECT_NOT_OPEN"), (r.Status, r.Error?.Code));
        Assert.Equal(0m, await LaborLedgerAsync(closed.Id));

        var cancelled = await TestData.CreateProjectAsync(admin, investor.Id);
        await SetStatusAsync(cancelled.Id, "CANCELLED");
        Assert.Equal("PROJECT_NOT_OPEN", (await admin.PostAsync<List<LaborImportDto>>($"/api/projects/{cancelled.Id}/labor-costs", Import(period.Id, 1m))).Error?.Code);

        // a completed project (not yet closed) still receives late labour cost, as other cost sources
        var completed = await TestData.CreateProjectAsync(admin, investor.Id);
        await SetStatusAsync(completed.Id, "COMPLETED");
        await admin.OkAsync(admin.PostAsync<List<LaborImportDto>>($"/api/projects/{completed.Id}/labor-costs", Import(period.Id, 5_000_000m)));
        Assert.Equal(5_000_000m, await LaborLedgerAsync(completed.Id));
    }

    [Fact]
    public async Task D23_labor_cost_respects_the_settlement_gate_of_the_project_and_of_a_wbs_item()
    {
        var admin = await f.LoginAsync();
        var investor = await TestData.CreateInvestorAsync(admin);
        var period = await PeriodAsync(f, admin);

        var whole = await TestData.CreateProjectAsync(admin, investor.Id);
        await SettleAsync(whole.Id, null);
        var r = await admin.PostAsync<List<LaborImportDto>>($"/api/projects/{whole.Id}/labor-costs", Import(period.Id, 200_000_000m));
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "WBS_SETTLED"), (r.Status, r.Error?.Code));
        Assert.Equal(0m, await LaborLedgerAsync(whole.Id));

        var part = await TestData.CreateProjectAsync(admin, investor.Id);
        var settled = await WbsAsync(admin, part.Id, "M1");
        var open = await WbsAsync(admin, part.Id, "M2");
        await SettleAsync(part.Id, settled);
        var onSettled = await admin.PostAsync<List<LaborImportDto>>($"/api/projects/{part.Id}/labor-costs",
            Import(period.Id, 30_000_000m, [Line(open, null, 10_000_000m), Line(settled, null, 20_000_000m)]));
        Assert.Equal("WBS_SETTLED", onSettled.Error?.Code);
        Assert.Equal(0m, await LaborLedgerAsync(part.Id));
        await admin.OkAsync(admin.PostAsync<List<LaborImportDto>>($"/api/projects/{part.Id}/labor-costs", Import(period.Id, 30_000_000m, [Line(open, null, 30_000_000m)])));
        Assert.Equal(30_000_000m, await LaborLedgerAsync(part.Id));
    }

    // ------------------------------------------------------------------------------------------------ lines (WBS / cost code)
    [Fact]
    public async Task Labor_batch_lines_carry_a_wbs_item_and_cost_code_of_the_project()
    {
        var admin = await f.LoginAsync();
        var investor = await TestData.CreateInvestorAsync(admin);
        var period = await PeriodAsync(f, admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id);
        var other = await TestData.CreateProjectAsync(admin, investor.Id);
        var wbs = await WbsAsync(admin, project.Id, "N1");
        var foreign = await WbsAsync(admin, other.Id, "X1");
        var code = (await admin.OkAsync(admin.PostAsync<Conbase.Application.Estimates.CostCodeDto>("/api/boqs/cost-codes",
            new { costCode = TestData.Unique("NC"), costName = "Nhân công trực tiếp", costElement = "LABOR" }))).Id;

        // a WBS item of another project, and lines that do not add up to the batch, are refused
        var bad = await admin.PostAsync<List<LaborImportDto>>($"/api/projects/{project.Id}/labor-costs", Import(period.Id, 10_000_000m, [Line(foreign, null, 10_000_000m)]));
        Assert.Equal(HttpStatusCode.BadRequest, bad.Status);
        var sum = await admin.PostAsync<List<LaborImportDto>>($"/api/projects/{project.Id}/labor-costs", Import(period.Id, 10_000_000m, [Line(wbs, null, 9_000_000m)]));
        Assert.Equal(HttpStatusCode.BadRequest, sum.Status);
        var badCode = await admin.PostAsync<List<LaborImportDto>>($"/api/projects/{project.Id}/labor-costs", Import(period.Id, 10_000_000m, [Line(null, 0, 10_000_000m)]));
        Assert.Equal(HttpStatusCode.BadRequest, badCode.Status);
        Assert.Equal(0m, await LaborLedgerAsync(project.Id));

        var list = await admin.OkAsync(admin.PostAsync<List<LaborImportDto>>($"/api/projects/{project.Id}/labor-costs",
            Import(period.Id, 10_000_000m, [Line(wbs, code, 6_000_000m), Line(null, code, 4_000_000m)])));
        var imported = Assert.Single(list);
        Assert.Equal(2, imported.Lines.Count);
        Assert.Contains(imported.Lines, l => l.WbsItemId == wbs && l.WbsCode == "N1" && l.CostCodeId == code && l.Amount == 6_000_000m);
        Assert.Contains(imported.Lines, l => l.WbsItemId == null && l.CostCodeId == code && l.Amount == 4_000_000m);
        await using (var db = f.OpenDb())
        {
            var rows = (await db.QueryAsync<(long? WbsItemId, long? CostCodeId, decimal Amount)>(
                "SELECT WbsItemId, CostCodeId, Amount FROM fin.ProjectLedger WHERE ProjectId = @id AND SourceType = N'LABOR' ORDER BY SourceLineId", new { id = project.Id })).ToList();
            Assert.Equal([((long?)wbs, (long?)code, 6_000_000m), (null, code, 4_000_000m)], rows);
        }

        // without lines the batch posts as before (one entry, not allocated)
        var plain = await admin.OkAsync(admin.PostAsync<List<LaborImportDto>>($"/api/projects/{other.Id}/labor-costs", Import(period.Id, 7_000_000m)));
        var p = Assert.Single(plain);
        var only = Assert.Single(p.Lines);
        Assert.Equal(((long?)null, (long?)null, 7_000_000m), (only.WbsItemId, only.CostCodeId, only.Amount));
    }

    // ------------------------------------------------------------------------------------------------ D7
    [Fact]
    public async Task D7_reconciliation_compares_site_diary_person_days_with_labor_batches_of_the_period()
    {
        var admin = await f.LoginAsync();
        var investor = await TestData.CreateInvestorAsync(admin);
        var pmUser = await TestData.CreateUserAsync(f, admin, "pm", [("PROJECT_MANAGER", "ASSIGNED_PROJECTS", null)]);
        var project = await TestData.CreateProjectAsync(admin, investor.Id, pmUser.Id);
        var other = await TestData.CreateProjectAsync(admin, investor.Id);
        var period = await PeriodAsync(f, admin);
        var y = period.StartDate.Year;

        async Task<long> DiaryAsync(string date, params (string Trade, int Count)[] crew) =>
            (await admin.OkAsync(admin.PostAsync<DiaryDetail>($"/api/projects/{project.Id}/diaries", new
            {
                diaryDate = date, workSummary = "Thi công", manpower = crew.Select(c => new { tradeName = c.Trade, headCount = c.Count }).ToArray(),
            }))).Id;
        var d1 = await DiaryAsync($"{y}-06-02", ("Thợ nề", 12), ("Thợ sắt", 8));
        var d2 = await DiaryAsync($"{y}-06-03", ("Thợ nề", 10));
        await DiaryAsync($"{y}-06-04", ("Phụ hồ", 5)); // still a draft
        await DiaryAsync($"{y}-07-01", ("Thợ nề", 99)); // next month: outside the period
        await using (var db = f.OpenDb())
            await db.ExecuteAsync("UPDATE ops.SiteDiary SET Status = N'CONFIRMED' WHERE Id IN @ids", new { ids = new[] { d1, d2 } });

        await admin.OkAsync(admin.PostAsync<List<LaborImportDto>>($"/api/projects/{project.Id}/labor-costs", Import(period.Id, 120_000_000m)));
        await admin.OkAsync(admin.PostAsync<List<LaborImportDto>>($"/api/projects/{project.Id}/labor-costs", Import(period.Id, 30_000_000m)));

        var pm = await f.LoginAsync(pmUser.UserName, TestData.Password);
        var rec = await pm.OkAsync(pm.GetAsync<List<LaborReconciliationRow>>($"/api/projects/{project.Id}/labor-reconciliation?fiscalPeriodId={period.Id}"));
        var row = Assert.Single(rec);
        Assert.Equal((period.Id, period.PeriodCode), (row.FiscalPeriodId, row.PeriodCode));
        Assert.Equal((2, 30, 1, 5), (row.ConfirmedDiaryDays, row.ConfirmedPersonDays, row.UnconfirmedDiaryDays, row.UnconfirmedPersonDays));
        Assert.Equal((2, 20, 150_000_000m), (row.LaborBatches, row.LaborEmployeeCount, row.LaborAmount));
        Assert.Equal("BOTH", row.Coverage);

        // all periods with data: the July diary appears as diary without labour cost only when its period exists – here only June is declared
        var all = await pm.OkAsync(pm.GetAsync<List<LaborReconciliationRow>>($"/api/projects/{project.Id}/labor-reconciliation"));
        Assert.Contains(all, r => r.FiscalPeriodId == period.Id && r.LaborAmount == 150_000_000m);

        // data scope: a project outside the PM's projects is not found; a user without finance report view is refused
        Assert.Equal(HttpStatusCode.NotFound, (await pm.GetAsync<List<LaborReconciliationRow>>($"/api/projects/{other.Id}/labor-reconciliation")).Status);
        var engUser = await TestData.CreateUserAsync(f, admin, "ks", [("SITE_ENGINEER", "PROJECT", project.Id)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.GetAsync<List<LaborReconciliationRow>>($"/api/projects/{project.Id}/labor-reconciliation")).Status);
    }
}

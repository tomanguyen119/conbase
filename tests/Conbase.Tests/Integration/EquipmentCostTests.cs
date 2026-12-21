using System.Net;
using Conbase.Application.Equipment;
using Conbase.Application.Purchasing;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Đợt 1 – D1-03: equipment cost. M-20 the daily rate of an assignment is charged to the project (cost ledger, source EQUIPMENT) per period, once;
/// BUG-07(E) an assignment starting in the future is PLANNED and does not lock the equipment; M-04 equipment cost respects the settlement gate.
/// </summary>
[Collection("api")]
public class EquipmentCostTests(ConbaseFactory f)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");

    private static Task<EquipmentDetail> MachineAsync(ApiClient admin, string name) =>
        admin.OkAsync(admin.PostAsync<EquipmentDetail>("/api/equipment", new { equipmentName = name + " " + TestData.Unique("M"), equipmentType = "MACHINE", ownershipType = "OWNED" }));

    private static async Task<decimal> LedgerAsync(ApiClient admin, long projectId) =>
        (await admin.OkAsync(admin.GetAsync<PagedResult<LedgerEntryDto>>($"/api/projects/{projectId}/ledger?sourceType=EQUIPMENT&pageSize=200"))).Items.Sum(e => e.Amount);

    [Fact]
    public async Task M20_daily_rate_is_charged_to_the_project_once_per_period_and_on_return()
    {
        var admin = await f.LoginAsync();
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id);
        var eq = await MachineAsync(admin, "Máy đào đơn giá ngày");
        var from = Today.AddDays(-9);
        eq = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/assign", new { projectId = project.Id, fromDate = D(from), dailyRate = 1_000_000m }));
        Assert.Equal("IN_USE", eq.Condition);

        // month-end style charge: 5 days (from .. from+4)
        eq = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/charge-rate", new { toDate = D(from.AddDays(4)) }));
        var charge = Assert.Single(eq.Costs);
        Assert.Equal(("RENTAL", 5_000_000m, from.AddDays(4)), (charge.CostType, charge.Amount, charge.CostDate));
        Assert.Equal(5_000_000m, await LedgerAsync(admin, project.Id));

        // idempotent: the same period is not charged twice
        eq = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/charge-rate", new { toDate = D(from.AddDays(4)) }));
        Assert.Single(eq.Costs);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/charge-rate", new { toDate = D(Today.AddDays(1)) })).Status);

        // the return charges the rest: from+5 .. today = 5 days
        eq = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/return", new { toDate = D(Today) }));
        Assert.Equal(2, eq.Costs.Count);
        Assert.Equal(10_000_000m, eq.TotalOperatingCost);
        Assert.Equal(10_000_000m, await LedgerAsync(admin, project.Id));
        var summary = await Procurement.SummaryAsync(admin, project.Id);
        Assert.True(summary.EquipmentReconciled);

        // an assignment without a daily rate charges nothing
        var eq2 = await MachineAsync(admin, "Máy không đơn giá");
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq2.Id}/assign", new { projectId = project.Id, fromDate = D(Today.AddDays(-3)) }));
        eq2 = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq2.Id}/return", new { toDate = D(Today) }));
        Assert.Empty(eq2.Costs);
    }

    [Fact]
    public async Task Bug07_future_assignment_is_planned_and_does_not_lock_the_equipment()
    {
        var admin = await f.LoginAsync();
        var investor = await TestData.CreateInvestorAsync(admin);
        var later = await TestData.CreateProjectAsync(admin, investor.Id);
        var now = await TestData.CreateProjectAsync(admin, investor.Id);
        var eq = await MachineAsync(admin, "Máy lu kế hoạch");

        eq = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/assign", new { projectId = later.Id, fromDate = D(Today.AddDays(30)), dailyRate = 500_000m }));
        Assert.Equal(("AVAILABLE", (long?)null), (eq.Condition, eq.CurrentProjectId));
        Assert.Equal("PLANNED", Assert.Single(eq.Assignments).Status);
        Assert.Equal("EQUIPMENT_ALREADY_PLANNED",
            (await admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/assign", new { projectId = now.Id, fromDate = D(Today.AddDays(40)) })).Error!.Code);
        Assert.Equal("ASSIGNMENT_NOT_DUE", (await admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/start-assignment", null)).Error!.Code);

        // this month the machine works on another project
        eq = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/assign", new { projectId = now.Id, fromDate = D(Today.AddDays(-2)) }));
        Assert.Equal(("IN_USE", (long?)now.Id), (eq.Condition, eq.CurrentProjectId));
        eq = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/return", new { toDate = D(Today) }));

        // the planned date arrives: the planned assignment starts
        using (var db = f.OpenDb())
            await db.ExecuteAsync("UPDATE eqp.Assignment SET FromDate = @d WHERE EquipmentId = @id AND Status = N'PLANNED'", new { d = Today.ToDateTime(TimeOnly.MinValue), id = eq.Id });
        eq = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/start-assignment", null));
        Assert.Equal(("IN_USE", (long?)later.Id), (eq.Condition, eq.CurrentProjectId));
        Assert.Equal("ACTIVE", eq.Assignments.Single(a => a.ProjectId == later.Id).Status);

        // a planned assignment can be cancelled
        var eq3 = await MachineAsync(admin, "Máy hủy kế hoạch");
        eq3 = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq3.Id}/assign", new { projectId = later.Id, fromDate = D(Today.AddDays(10)) }));
        eq3 = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq3.Id}/cancel-planned", null));
        Assert.Empty(eq3.Assignments);
    }

    [Fact]
    public async Task M04_equipment_cost_respects_the_settlement_gate()
    {
        var admin = await f.LoginAsync();
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id);
        var eq = await MachineAsync(admin, "Máy quyết toán");
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/assign", new { projectId = project.Id, fromDate = D(Today.AddDays(-5)), dailyRate = 1_000_000m }));
        using (var db = f.OpenDb())
            await db.ExecuteAsync("""
                INSERT fin.CostSettlement(TenantId, CompanyId, ProjectId, WbsItemId, SettlementNo, AsOfDate, Status, ApprovedAt)
                SELECT TenantId, CompanyId, Id, NULL, @no, CAST(SYSUTCDATETIME() AS date), N'APPROVED', SYSUTCDATETIME() FROM prj.Project WHERE Id = @id
                """, new { no = TestData.Unique("QTCP"), id = project.Id });

        var manual = await admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/costs", new { costDate = D(Today), costType = "REPAIR", amount = 200_000_000m });
        Assert.Equal("WBS_SETTLED", manual.Error?.Code);
        var charge = await admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/charge-rate", new { toDate = D(Today) });
        Assert.Equal("WBS_SETTLED", charge.Error?.Code);
        Assert.Equal(0m, await LedgerAsync(admin, project.Id));
    }
}

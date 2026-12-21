using System.Net;
using Conbase.Application.Equipment;
using Conbase.Application.Construction;
using Conbase.Application.Purchasing;
using Conbase.Infrastructure.Jobs;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Đợt 2 – W2-01: equipment cost chain. D9 / D2-2 a completed maintenance with a cost is posted once to the project the equipment works on;
/// D2 / D2-5 a manual RENTAL cost on days charged by the daily rate (and the reverse) is refused; D3 an exact duplicate FUEL cost is refused, a
/// similar one warned; WBS / cost code on an operating cost; the background job starts due planned assignments and charges the daily rate to the
/// end of the previous month.
/// </summary>
[Collection("api")]
public class EquipmentCostChainTests(ConbaseFactory f)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");

    private static Task<EquipmentDetail> MachineAsync(ApiClient admin, string name) =>
        admin.OkAsync(admin.PostAsync<EquipmentDetail>("/api/equipment", new { equipmentName = name + " " + TestData.Unique("M"), equipmentType = "MACHINE", ownershipType = "OWNED" }));

    private static async Task<List<LedgerEntryDto>> LedgerAsync(ApiClient admin, long projectId) =>
        (await admin.OkAsync(admin.GetAsync<PagedResult<LedgerEntryDto>>($"/api/projects/{projectId}/ledger?sourceType=EQUIPMENT&pageSize=200"))).Items.ToList();

    private async Task<(ApiClient Admin, long ProjectId, long InvestorId)> ProjectAsync()
    {
        var admin = await f.LoginAsync();
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id);
        return (admin, project.Id, investor.Id);
    }

    [Fact]
    public async Task D9_completed_maintenance_cost_is_posted_once_to_the_project_the_equipment_works_on()
    {
        var (admin, projectId, _) = await ProjectAsync();
        var eq = await MachineAsync(admin, "Máy đào bảo dưỡng");
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/assign", new { projectId, fromDate = D(Today.AddDays(-5)) }));
        eq = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/maintenance", new { maintenanceType = "REPAIR", plannedDate = D(Today) }));
        var m = Assert.Single(eq.Maintenance);
        eq = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/maintenance/{m.Id}/complete",
            new { performedDate = D(Today.AddDays(-1)), cost = 3_000_000m, description = "Thay xi lanh thủy lực" }));

        var cost = Assert.Single(eq.Costs);
        Assert.Equal(("REPAIR", 3_000_000m, Today.AddDays(-1), projectId, (long?)m.Id), (cost.CostType, cost.Amount, cost.CostDate, cost.ProjectId, cost.MaintenanceId));
        Assert.Equal(3_000_000m, (await LedgerAsync(admin, projectId)).Sum(e => e.Amount));
        Assert.True((await Procurement.SummaryAsync(admin, projectId)).EquipmentReconciled);
        // once: a completed maintenance cannot be completed again
        Assert.Equal("INVALID_STATUS", (await admin.PostAsync<EquipmentDetail>($"/api/equipment/maintenance/{m.Id}/complete", new { cost = 1m })).Error?.Code);
        // a wrong cost is reversed like any operating cost
        eq = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/costs/{cost.Id}/reverse", new { reason = "Ghi nhầm số tiền" }));
        Assert.Equal(0m, (await LedgerAsync(admin, projectId)).Sum(e => e.Amount));

        // not on a project on the completion date: kept on the maintenance only (general cost), nothing posted
        var idle = await MachineAsync(admin, "Máy ở kho");
        idle = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{idle.Id}/maintenance", new { maintenanceType = "PREVENTIVE", cost = 1_000_000m }));
        idle = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/maintenance/{idle.Maintenance.Single().Id}/complete", new { performedDate = D(Today) }));
        Assert.Equal(("DONE", 1_000_000m), (idle.Maintenance.Single().Status, idle.Maintenance.Single().Cost));
        Assert.Empty(idle.Costs);

        // the settlement gate applies: nothing is completed or posted on a settled project
        var (_, settledId, _) = await ProjectAsync();
        var eq3 = await MachineAsync(admin, "Máy dự án quyết toán");
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq3.Id}/assign", new { projectId = settledId, fromDate = D(Today.AddDays(-3)) }));
        eq3 = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq3.Id}/maintenance", new { maintenanceType = "REPAIR" }));
        using (var db = f.OpenDb())
            await db.ExecuteAsync("""
                INSERT fin.CostSettlement(TenantId, CompanyId, ProjectId, WbsItemId, SettlementNo, AsOfDate, Status, ApprovedAt)
                SELECT TenantId, CompanyId, Id, NULL, @no, CAST(SYSUTCDATETIME() AS date), N'APPROVED', SYSUTCDATETIME() FROM prj.Project WHERE Id = @id
                """, new { no = TestData.Unique("QTCP"), id = settledId });
        var refused = await admin.PostAsync<EquipmentDetail>($"/api/equipment/maintenance/{eq3.Maintenance.Single().Id}/complete", new { cost = 5_000_000m });
        Assert.Equal("WBS_SETTLED", refused.Error?.Code);
        eq3 = await admin.OkAsync(admin.GetAsync<EquipmentDetail>($"/api/equipment/{eq3.Id}"));
        Assert.Equal("PLANNED", eq3.Maintenance.Single().Status);
        Assert.Empty(eq3.Costs);
    }

    [Fact]
    public async Task D2_manual_rental_on_days_charged_by_the_daily_rate_is_refused_and_the_reverse()
    {
        var (admin, projectId, _) = await ProjectAsync();
        var eq = await MachineAsync(admin, "Cẩu đơn giá ngày");
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/assign", new { projectId, fromDate = D(Today.AddDays(-9)), dailyRate = 1_000_000m }));

        // a day the return / period close will charge
        var dup = await admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/costs", new { costDate = D(Today.AddDays(-3)), costType = "RENTAL", amount = 1_000_000m });
        Assert.Equal("EQUIPMENT_RENTAL_DUPLICATE", dup.Error?.Code);
        // a day already charged
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/charge-rate", new { toDate = D(Today.AddDays(-5)) }));
        dup = await admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/costs", new { costDate = D(Today.AddDays(-7)), costType = "RENTAL", amount = 1_000_000m });
        Assert.Equal("EQUIPMENT_RENTAL_DUPLICATE", dup.Error?.Code);
        // other cost types are not concerned
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/costs", new { costDate = D(Today.AddDays(-3)), costType = "TRANSPORT", amount = 800_000m }));

        // an assignment without a daily rate: manual rental is the only rental cost
        var free = await MachineAsync(admin, "Cẩu không đơn giá");
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{free.Id}/assign", new { projectId, fromDate = D(Today.AddDays(-4)) }));
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{free.Id}/costs", new { costDate = D(Today.AddDays(-2)), costType = "RENTAL", amount = 2_000_000m }));

        // the reverse: a manual rental entered on a day (here: while the rate was not charged) stops the daily-rate charge over that day
        var legacy = await MachineAsync(admin, "Cẩu nhập tay");
        legacy = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{legacy.Id}/assign", new { projectId, fromDate = D(Today.AddDays(-6)), dailyRate = 500_000m }));
        using (var db = f.OpenDb())
            await db.ExecuteAsync("UPDATE eqp.Assignment SET ChargeDailyRate = 0 WHERE EquipmentId = @id", new { id = legacy.Id });
        legacy = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{legacy.Id}/costs", new { costDate = D(Today.AddDays(-2)), costType = "RENTAL", amount = 3_000_000m }));
        var manual = Assert.Single(legacy.Costs);
        using (var db = f.OpenDb())
            await db.ExecuteAsync("UPDATE eqp.Assignment SET ChargeDailyRate = 1 WHERE EquipmentId = @id", new { id = legacy.Id });
        var charge = await admin.PostAsync<EquipmentDetail>($"/api/equipment/{legacy.Id}/charge-rate", new { toDate = D(Today) });
        Assert.Equal("EQUIPMENT_RENTAL_DUPLICATE", charge.Error?.Code);
        // before that day the rate is charged
        legacy = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{legacy.Id}/charge-rate", new { toDate = D(Today.AddDays(-3)) }));
        Assert.Equal(2_000_000m, legacy.Costs.Single(c => c.Id != manual.Id).Amount);
        // once the manual rental is reversed, the rest is charged
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/costs/{manual.Id}/reverse", new { reason = "Đã tính theo đơn giá ngày" }));
        legacy = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{legacy.Id}/charge-rate", new { toDate = D(Today) }));
        Assert.Equal(3_500_000m, legacy.TotalOperatingCost);
    }

    [Fact]
    public async Task D3_exact_duplicate_fuel_cost_is_refused_and_a_similar_one_is_warned()
    {
        var (admin, projectId, investorId) = await ProjectAsync();
        var eq = await MachineAsync(admin, "Máy ủi nhiên liệu");
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/assign", new { projectId, fromDate = D(Today.AddDays(-5)) }));
        var day = Today.AddDays(-1);
        var first = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/costs", new { costDate = D(day), costType = "FUEL", amount = 2_000_000m }));
        Assert.Empty(first.Warnings);

        var dup = await admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/costs", new { costDate = D(day), costType = "FUEL", amount = 2_000_000m });
        Assert.Equal("DUPLICATE_EQUIPMENT_COST", dup.Error?.Code);

        // another amount the same day: recorded, with a warning
        var second = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/costs", new { costDate = D(day), costType = "FUEL", amount = 1_500_000m }));
        Assert.Contains(second.Warnings, w => w.Contains("nhiên liệu", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(2, second.Costs.Count);

        // a fuel expense request of the project on that day: warned (it names no equipment, so it cannot be refused)
        using (var db = f.OpenDb())
            await db.ExecuteAsync("""
                INSERT fin.ExpenseRequest(TenantId, CompanyId, RequestNo, ProjectId, PartnerId, Category, RequestDate, ExpenseDate, Description, SubtotalAmount, Status)
                SELECT TenantId, CompanyId, @no, Id, @partner, N'FUEL', @day, @day, N'Dầu diesel', 5000000, N'PENDING_APPROVAL' FROM prj.Project WHERE Id = @id
                """, new { no = TestData.Unique("DNTT"), partner = investorId, day = day.ToDateTime(TimeOnly.MinValue), id = projectId });
        var third = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/costs", new { costDate = D(day), costType = "FUEL", amount = 700_000m }));
        Assert.Contains(third.Warnings, w => w.Contains("đề nghị thanh toán", StringComparison.OrdinalIgnoreCase));

        // after the first entry is reversed, the same amount can be recorded again
        var firstCost = third.Costs.Single(c => c.Amount == 2_000_000m);
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/costs/{firstCost.Id}/reverse", new { reason = "Nhập nhầm ngày" }));
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/costs", new { costDate = D(day), costType = "FUEL", amount = 2_000_000m }));
    }

    [Fact]
    public async Task Operating_cost_takes_an_optional_wbs_item_and_cost_code_of_the_project()
    {
        var (admin, projectId, investorId) = await ProjectAsync();
        var wbs = (await admin.OkAsync(admin.PostAsync<ProjectProgress>($"/api/projects/{projectId}/wbs", new { wbsCode = "M1", wbsName = "Đào đất móng", weight = 1m }))).Items.Single();
        var other = await TestData.CreateProjectAsync(admin, investorId);
        var otherWbs = (await admin.OkAsync(admin.PostAsync<ProjectProgress>($"/api/projects/{other.Id}/wbs", new { wbsCode = "X", wbsName = "Khác", weight = 1m }))).Items.Single();
        var cc = await admin.OkAsync(admin.PostAsync<Conbase.Application.Estimates.CostCodeDto>("/api/boqs/cost-codes", new { costCode = TestData.Unique("CM"), costName = "Ca máy", costElement = "EQUIPMENT" }));
        var eq = await MachineAsync(admin, "Máy đào WBS");
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/assign", new { projectId, fromDate = D(Today.AddDays(-3)) }));

        var bad = await admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/costs", new { costDate = D(Today), costType = "OPERATOR", amount = 900_000m, wbsItemId = otherWbs.Id });
        Assert.Equal(HttpStatusCode.BadRequest, bad.Status);
        Assert.True(bad.Error?.Details?.ContainsKey("wbsItemId"));
        bad = await admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/costs", new { costDate = D(Today), costType = "OPERATOR", amount = 900_000m, costCodeId = 999_999_999L });
        Assert.True(bad.Error?.Details?.ContainsKey("costCodeId"));

        eq = await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/costs",
            new { costDate = D(Today), costType = "OPERATOR", amount = 900_000m, wbsItemId = wbs.Id, costCodeId = cc.Id }));
        var cost = Assert.Single(eq.Costs);
        Assert.Equal(((long?)wbs.Id, "M1", cc.CostCode), (cost.WbsItemId, cost.WbsCode, cost.CostCode));
        using (var db = f.OpenDb())
        {
            var posted = await db.QuerySingleAsync<(long? WbsItemId, long? CostCodeId)>(
                "SELECT WbsItemId, CostCodeId FROM fin.ProjectLedger WHERE SourceType = N'EQUIPMENT' AND SourceId = @Id", new { cost.Id });
            Assert.Equal(((long?)wbs.Id, (long?)cc.Id), posted);
        }
        // a stopped WBS item is refused
        await admin.OkAsync(admin.PostAsync<ProjectProgress>($"/api/projects/{projectId}/wbs/{wbs.Id}/status", new { status = "INACTIVE" }));
        bad = await admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/costs", new { costDate = D(Today), costType = "OTHER", amount = 100_000m, wbsItemId = wbs.Id });
        Assert.True(bad.Error?.Details?.ContainsKey("wbsItemId"));
    }

    [Fact]
    public async Task Scheduler_starts_due_planned_assignments_and_charges_the_daily_rate_to_the_previous_month_end()
    {
        var (admin, projectId, _) = await ProjectAsync();
        var planned = await MachineAsync(admin, "Máy kế hoạch tự bắt đầu");
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{planned.Id}/assign", new { projectId, fromDate = D(Today.AddDays(20)), dailyRate = 300_000m }));
        using (var db = f.OpenDb())
            await db.ExecuteAsync("UPDATE eqp.Assignment SET FromDate = @d WHERE EquipmentId = @id AND Status = N'PLANNED'",
                new { d = Today.AddDays(-1).ToDateTime(TimeOnly.MinValue), id = planned.Id });
        var notDue = await MachineAsync(admin, "Máy kế hoạch chưa đến ngày");
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{notDue.Id}/assign", new { projectId, fromDate = D(Today.AddDays(5)) }));

        var prevEnd = new DateOnly(Today.Year, Today.Month, 1).AddDays(-1);
        var running = await MachineAsync(admin, "Máy chốt cuối tháng");
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{running.Id}/assign", new { projectId, fromDate = D(prevEnd.AddDays(-4)), dailyRate = 100_000m }));

        var job = new EquipmentCostScheduler(f.Services.GetRequiredService<IServiceScopeFactory>(), new JobOptions(), NullLogger<EquipmentCostScheduler>.Instance);
        await job.RunOnceAsync(CancellationToken.None);
        await job.RunOnceAsync(CancellationToken.None); // idempotent

        planned = await admin.OkAsync(admin.GetAsync<EquipmentDetail>($"/api/equipment/{planned.Id}"));
        Assert.Equal(("IN_USE", (long?)projectId, "ACTIVE"), (planned.Condition, planned.CurrentProjectId, planned.Assignments.Single().Status));
        Assert.Equal(Today.AddDays(-1), planned.Assignments.Single().FromDate);
        notDue = await admin.OkAsync(admin.GetAsync<EquipmentDetail>($"/api/equipment/{notDue.Id}"));
        Assert.Equal(("AVAILABLE", "PLANNED"), (notDue.Condition, notDue.Assignments.Single().Status));

        running = await admin.OkAsync(admin.GetAsync<EquipmentDetail>($"/api/equipment/{running.Id}"));
        var charge = Assert.Single(running.Costs);
        Assert.Equal(("RENTAL", 500_000m, prevEnd), (charge.CostType, charge.Amount, charge.CostDate));
        // the planned machine started this month: nothing charged before its start
        Assert.Empty(planned.Costs.Where(c => c.CostDate <= prevEnd));
    }
    [Fact]
    public async Task Operating_cost_is_refused_on_a_closed_or_cancelled_project_but_allowed_on_a_completed_one()
    {
        var (admin, projectId, _) = await ProjectAsync();
        var eq = await MachineAsync(admin, "Máy đào đóng dự án");
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/assign", new { projectId, fromDate = D(Today.AddDays(-3)) }));
        async Task Status(string s) { await using var db = f.OpenDb(); await db.ExecuteAsync("UPDATE prj.Project SET Status = @s WHERE Id = @projectId", new { s, projectId }); }
        object Cost(decimal a) => new { projectId, costDate = D(Today.AddDays(-1)), costType = "OPERATOR", amount = a };

        foreach (var s in new[] { "CLOSED", "CANCELLED" })
        {
            await Status(s);
            var r = await admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/costs", Cost(500_000m));
            Assert.Equal((HttpStatusCode.UnprocessableEntity, "PROJECT_NOT_OPEN"), (r.Status, r.Error?.Code));
        }
        Assert.Empty(await LedgerAsync(admin, projectId));
        await Status("COMPLETED");
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{eq.Id}/costs", Cost(700_000m)));
        Assert.Equal(700_000m, (await LedgerAsync(admin, projectId)).Sum(e => e.Amount));
    }
}

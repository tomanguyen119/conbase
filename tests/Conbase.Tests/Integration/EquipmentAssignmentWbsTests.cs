using System.Net;
using Conbase.Application.Construction;
using Conbase.Infrastructure.Jobs;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// BAD-020 (BAD-P03): lệnh điều động thiết bị có hạng mục WBS tùy chọn (cùng dự án, đang dùng, nhận chi phí). Chi phí tự sinh – đơn giá ngày (nút "Ghi chi
/// phí đến nay", thu hồi, tác vụ nền) và chi phí bảo dưỡng – ghi sổ với WBS của lệnh điều động; chi phí nhập tay không chọn WBS lấy WBS của lệnh điều
/// động. Lệnh điều động không có WBS: như cũ ("chưa phân bổ"). Kiểu đọc phản hồi khai báo cục bộ để test biên dịch được trên mã cũ.
/// </summary>
[Collection("api")]
public class EquipmentAssignmentWbsTests(ConbaseFactory f)
{
    private sealed record AssignmentView(long Id, long ProjectId, string Status, long? WbsItemId, string? WbsCode);
    private sealed record CostView(long Id, string CostType, decimal Amount, long? WbsItemId, string? WbsCode, long? MaintenanceId);
    private sealed record MaintView(long Id, string Status);
    private sealed record EquipmentView(long Id, string EquipmentCode, List<AssignmentView> Assignments, List<CostView> Costs, List<MaintView> Maintenance);

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");

    private static Task<EquipmentView> MachineAsync(ApiClient admin, string name) =>
        admin.OkAsync(admin.PostAsync<EquipmentView>("/api/equipment", new { equipmentName = name + " " + TestData.Unique("M"), equipmentType = "MACHINE", ownershipType = "OWNED" }));

    private static async Task<long> WbsAsync(ApiClient api, long projectId, string code, long? parentId = null)
    {
        var p = await api.OkAsync(api.PostAsync<ProjectProgress>($"/api/projects/{projectId}/wbs", new { parentId, wbsCode = code, wbsName = "Hạng mục " + code, weight = 1m }));
        return p.Items.Single(i => i.WbsCode == code).Id;
    }

    private async Task<long?> PostedWbsAsync(long costId)
    {
        await using var db = f.OpenDb();
        return await db.QuerySingleAsync<long?>("SELECT WbsItemId FROM fin.ProjectLedger WHERE SourceType = N'EQUIPMENT' AND SourceId = @costId AND ReversalOfId IS NULL",
            new { costId });
    }

    [Fact]
    public async Task Assignment_wbs_is_validated_and_carried_by_daily_rate_maintenance_and_manual_costs()
    {
        var admin = await f.LoginAsync();
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id);
        var other = await TestData.CreateProjectAsync(admin, investor.Id);
        var heading = await WbsAsync(admin, project.Id, "H");
        var m1 = await WbsAsync(admin, project.Id, "M1", heading);
        var m2 = await WbsAsync(admin, project.Id, "M2", heading);
        var stopped = await WbsAsync(admin, project.Id, "S");
        var foreign = await WbsAsync(admin, other.Id, "X");
        await using (var db = f.OpenDb())
            await db.ExecuteAsync("UPDATE prj.WbsItem SET IsCostBearing = 0 WHERE Id = @heading", new { heading }); // summary item: takes no cost
        await admin.OkAsync(admin.PostAsync<ProjectProgress>($"/api/projects/{project.Id}/wbs/{stopped}/status", new { status = "INACTIVE" }));

        var eq = await MachineAsync(admin, "Máy đào có WBS");
        object Assign(long? wbsItemId) => new { projectId = project.Id, fromDate = D(Today.AddDays(-6)), dailyRate = 1_000_000m, wbsItemId };
        // validation: same project, active, cost-bearing (as the WBS of an operating cost)
        foreach (var bad in new[] { foreign, stopped, heading, 999_999_999L })
        {
            var r = await admin.PostAsync<EquipmentView>($"/api/equipment/{eq.Id}/assign", Assign(bad));
            Assert.Equal(HttpStatusCode.BadRequest, r.Status);
            Assert.True(r.Error?.Details?.ContainsKey("wbsItemId"));
        }
        eq = await admin.OkAsync(admin.PostAsync<EquipmentView>($"/api/equipment/{eq.Id}/assign", Assign(m1)));
        var a = Assert.Single(eq.Assignments);
        Assert.Equal(((long?)m1, "M1"), (a.WbsItemId, a.WbsCode));

        // daily rate (button "Ghi chi phí đến nay"): posted on the assignment's WBS
        eq = await admin.OkAsync(admin.PostAsync<EquipmentView>($"/api/equipment/{eq.Id}/charge-rate", new { toDate = D(Today.AddDays(-4)) }));
        var rate = Assert.Single(eq.Costs);
        Assert.Equal((3_000_000m, (long?)m1, "M1"), (rate.Amount, rate.WbsItemId, rate.WbsCode));
        Assert.Equal(m1, await PostedWbsAsync(rate.Id));

        // completed maintenance: posted on the WBS of the assignment that covers the day
        eq = await admin.OkAsync(admin.PostAsync<EquipmentView>($"/api/equipment/{eq.Id}/maintenance", new { maintenanceType = "REPAIR" }));
        eq = await admin.OkAsync(admin.PostAsync<EquipmentView>($"/api/equipment/maintenance/{eq.Maintenance.Single().Id}/complete",
            new { performedDate = D(Today.AddDays(-2)), cost = 2_500_000m }));
        var repair = eq.Costs.Single(c => c.MaintenanceId is not null);
        Assert.Equal(m1, await PostedWbsAsync(repair.Id));

        // manual cost: no WBS given → the assignment's WBS; a WBS given → that one
        eq = await admin.OkAsync(admin.PostAsync<EquipmentView>($"/api/equipment/{eq.Id}/costs", new { costDate = D(Today.AddDays(-1)), costType = "FUEL", amount = 700_000m }));
        var fuel = eq.Costs.Single(c => c.CostType == "FUEL");
        Assert.Equal(m1, await PostedWbsAsync(fuel.Id));
        eq = await admin.OkAsync(admin.PostAsync<EquipmentView>($"/api/equipment/{eq.Id}/costs",
            new { costDate = D(Today.AddDays(-1)), costType = "OPERATOR", amount = 400_000m, wbsItemId = m2 }));
        Assert.Equal(m2, await PostedWbsAsync(eq.Costs.Single(c => c.CostType == "OPERATOR").Id));

        // return: the rest of the daily rate on the assignment's WBS too
        eq = await admin.OkAsync(admin.PostAsync<EquipmentView>($"/api/equipment/{eq.Id}/return", new { toDate = D(Today) }));
        var rest = eq.Costs.Single(c => c.CostType == "RENTAL" && c.Id != rate.Id);
        Assert.Equal((4_000_000m, (long?)m1), (rest.Amount, await PostedWbsAsync(rest.Id)));

        // an assignment without WBS: unchanged – the daily rate and a manual cost stay "not allocated"
        var plain = await MachineAsync(admin, "Máy không WBS");
        plain = await admin.OkAsync(admin.PostAsync<EquipmentView>($"/api/equipment/{plain.Id}/assign",
            new { projectId = project.Id, fromDate = D(Today.AddDays(-2)), dailyRate = 500_000m }));
        Assert.Null(plain.Assignments.Single().WbsItemId);
        plain = await admin.OkAsync(admin.PostAsync<EquipmentView>($"/api/equipment/{plain.Id}/charge-rate", new { toDate = D(Today) }));
        Assert.Null(await PostedWbsAsync(plain.Costs.Single().Id));
        plain = await admin.OkAsync(admin.PostAsync<EquipmentView>($"/api/equipment/{plain.Id}/costs", new { costDate = D(Today), costType = "TRANSPORT", amount = 300_000m }));
        Assert.Null(await PostedWbsAsync(plain.Costs.Single(c => c.CostType == "TRANSPORT").Id));
    }

    [Fact]
    public async Task Scheduler_charges_the_daily_rate_on_the_assignment_wbs_and_falls_back_when_the_wbs_no_longer_takes_cost()
    {
        var admin = await f.LoginAsync();
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id);
        var w = await WbsAsync(admin, project.Id, "K1");
        var gone = await WbsAsync(admin, project.Id, "K2");
        var prevEnd = new DateOnly(Today.Year, Today.Month, 1).AddDays(-1);

        var eq = await MachineAsync(admin, "Máy chốt tháng có WBS");
        await admin.OkAsync(admin.PostAsync<EquipmentView>($"/api/equipment/{eq.Id}/assign",
            new { projectId = project.Id, fromDate = D(prevEnd.AddDays(-1)), dailyRate = 200_000m, wbsItemId = w }));
        // the WBS of this assignment stops taking cost after the assignment: the machine must not get stuck – the charge falls back to "not allocated"
        var eq2 = await MachineAsync(admin, "Máy WBS đã ngừng");
        await admin.OkAsync(admin.PostAsync<EquipmentView>($"/api/equipment/{eq2.Id}/assign",
            new { projectId = project.Id, fromDate = D(prevEnd.AddDays(-1)), dailyRate = 100_000m, wbsItemId = gone }));
        await admin.OkAsync(admin.PostAsync<ProjectProgress>($"/api/projects/{project.Id}/wbs/{gone}/status", new { status = "INACTIVE" }));

        var job = new EquipmentCostScheduler(f.Services.GetRequiredService<IServiceScopeFactory>(), new JobOptions(), NullLogger<EquipmentCostScheduler>.Instance);
        await job.RunOnceAsync(CancellationToken.None);

        eq = await admin.OkAsync(admin.GetAsync<EquipmentView>($"/api/equipment/{eq.Id}"));
        var charge = Assert.Single(eq.Costs);
        Assert.Equal((400_000m, (long?)w), (charge.Amount, await PostedWbsAsync(charge.Id)));
        eq2 = await admin.OkAsync(admin.GetAsync<EquipmentView>($"/api/equipment/{eq2.Id}"));
        Assert.Null(await PostedWbsAsync(Assert.Single(eq2.Costs).Id));
    }
}

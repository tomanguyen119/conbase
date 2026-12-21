using Conbase.Application.Equipment;
using Conbase.Application.Projects;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// BAD-018 (BAD-P01, mở rộng Q1): thiết bị đang điều động (lệnh điều động ACTIVE, máy IN_USE) vào dự án là một "mục mở" chặn chuyển dự án sang
/// Hoàn thành / Đóng – cùng lỗi PROJECT_HAS_OPEN_ITEMS, danh sách máy trong details["equipment"] ("id|mã máy|IN_USE"). Thu hồi máy xong thì chuyển được.
/// </summary>
[Collection("api")]
public class ProjectEquipmentOpenItemTests(ConbaseFactory f)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");

    private static Task<EquipmentDetail> MachineAsync(ApiClient admin, string name) =>
        admin.OkAsync(admin.PostAsync<EquipmentDetail>("/api/equipment", new { equipmentName = name + " " + TestData.Unique("M"), equipmentType = "MACHINE", ownershipType = "OWNED" }));

    [Fact]
    public async Task Equipment_still_assigned_blocks_completing_and_closing_the_project_until_returned()
    {
        var admin = await f.LoginAsync();
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id);
        async Task SetStatus(string s) { await using var db = f.OpenDb(); await db.ExecuteAsync("UPDATE prj.Project SET Status = @s WHERE Id = @Id", new { s, project.Id }); }
        await SetStatus("ACTIVE");

        var digger = await MachineAsync(admin, "Máy đào còn ở công trường");
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{digger.Id}/assign", new { projectId = project.Id, fromDate = D(Today.AddDays(-3)) }));
        // a machine only planned for a later date is not on site: not an open item
        var later = await MachineAsync(admin, "Máy kế hoạch");
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{later.Id}/assign", new { projectId = project.Id, fromDate = D(Today.AddDays(10)) }));

        var blocked = await admin.PostAsync<ProjectDetail>($"/api/projects/{project.Id}/status", new { status = "COMPLETED" });
        Assert.Equal("PROJECT_HAS_OPEN_ITEMS", blocked.Error?.Code);
        Assert.Contains("1 thiết bị đang điều động", blocked.Error!.Message);
        Assert.Equal([$"{digger.Id}|{digger.EquipmentCode}|IN_USE"], blocked.Error.Details!["equipment"]);
        Assert.Equal("ACTIVE", (await admin.OkAsync(admin.GetAsync<ProjectDetail>($"/api/projects/{project.Id}"))).Status);

        // returned: the project can be completed
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{digger.Id}/return", new { toDate = D(Today) }));
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{later.Id}/cancel-planned", null));
        var done = await admin.OkAsync(admin.PostAsync<ProjectDetail>($"/api/projects/{project.Id}/status", new { status = "COMPLETED" }));
        Assert.Equal("COMPLETED", done.Status);

        // closing is refused the same way (a machine left on a completed project, e.g. data from before this check)
        var crane = await MachineAsync(admin, "Cẩu còn ở công trường");
        await SetStatus("ACTIVE");
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{crane.Id}/assign", new { projectId = project.Id, fromDate = D(Today.AddDays(-1)) }));
        await SetStatus("COMPLETED");
        var notClosed = await admin.PostAsync<ProjectDetail>($"/api/projects/{project.Id}/status", new { status = "CLOSED" });
        Assert.Equal("PROJECT_HAS_OPEN_ITEMS", notClosed.Error?.Code);
        Assert.Equal(["equipment"], notClosed.Error!.Details!.Keys.ToArray());
        Assert.Equal([$"{crane.Id}|{crane.EquipmentCode}|IN_USE"], notClosed.Error.Details["equipment"]);
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{crane.Id}/return", new { toDate = D(Today) }));
        Assert.Equal("CLOSED", (await admin.OkAsync(admin.PostAsync<ProjectDetail>($"/api/projects/{project.Id}/status", new { status = "CLOSED" }))).Status);
    }
}

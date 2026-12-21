using System.Net;
using Conbase.Application.Construction;
using Conbase.Application.Equipment;
using Conbase.Application.Work;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Đợt 2 – W2-08: parallel schedule / site data (E/B4). D5 verified WBS progress flows one way into the Gantt tasks linked to the WBS item (leaf tasks,
/// never over a hand update made after the last sync; Gantt → WBS never). D8 a site diary records the equipment on site as a structured list taken from
/// the project's assignments, warns about equipment without an assignment that day, and can create the day's machine-hours log (eqp.UsageLog) once.
/// The view records below are local so that this file also compiles against the code before the change (FAIL-before evidence).
/// </summary>
[Collection("api")]
public class SiteScheduleSyncTests(ConbaseFactory f)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");

    private sealed record SyncTask(long Id, decimal ProgressPercent, DateOnly? ActualStart, DateOnly? ActualEnd, long? WbsItemId, string? WbsCode,
        string? ProgressSource, DateTime? WbsSyncedAt);
    private sealed record SyncGantt(List<SyncTask> Tasks);
    private sealed record DiaryEq(long EquipmentId, string EquipmentCode, long? AssignmentId, bool Assigned, decimal? UsageHours, string? Note);
    private sealed record DiaryView(long Id, string? EquipmentSummary, List<DiaryEq>? Equipment, List<string>? Warnings, string RowVersion);
    private sealed record SiteEq(long EquipmentId, string EquipmentCode, long AssignmentId);

    private sealed record Ctx(ApiClient Admin, ApiClient Pm, ApiClient Eng, long ProjectId);

    private async Task<Ctx> SetupAsync()
    {
        var admin = await f.LoginAsync();
        var pmUser = await TestData.CreateUserAsync(f, admin, "pm", [("PROJECT_MANAGER", "ASSIGNED_PROJECTS", null)]);
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id, pmUser.Id);
        var engUser = await TestData.CreateUserAsync(f, admin, "ks", [("SITE_ENGINEER", "PROJECT", project.Id)]);
        return new Ctx(admin, await f.LoginAsync(pmUser.UserName, TestData.Password), await f.LoginAsync(engUser.UserName, TestData.Password), project.Id);
    }

    private static async Task<WbsItemDto> WbsAsync(ApiClient api, long projectId, string code) =>
        (await api.OkAsync(api.PostAsync<ProjectProgress>($"/api/projects/{projectId}/wbs", new { wbsCode = code, wbsName = "Hạng mục " + code, weight = 1m })))
        .Items.Single(i => i.WbsCode == code);

    private static async Task VerifiedAsync(Ctx c, long wbsItemId, decimal percent)
    {
        var e = await c.Eng.OkAsync(c.Eng.PostAsync<ProgressEntryDto>($"/api/projects/{c.ProjectId}/progress", new { wbsItemId, progressPercent = percent }));
        await c.Eng.OkAsync(c.Eng.PostAsync<ProgressEntryDto>($"/api/progress-entries/{e.Id}/submit", null));
        await c.Pm.OkAsync(c.Pm.PostAsync<ProgressEntryDto>($"/api/progress-entries/{e.Id}/verify", null));
    }

    private static Task<TaskDetail> NewTaskAsync(ApiClient api, long projectId, string title, long? wbsItemId, long? parentTaskId = null) =>
        api.OkAsync(api.PostAsync<TaskDetail>("/api/work/tasks", new
        {
            projectId, parentTaskId, title, priority = "MEDIUM", wbsItemId, startDate = D(Today.AddDays(-10)), dueDate = D(Today.AddDays(20)),
            requiresApproval = false, isMilestone = false,
        }));

    private async Task<SyncTask> TaskAsync(ApiClient api, long projectId, long id)
    {
        var view = await api.OkAsync(api.GetAsync<SyncGantt>($"/api/work/gantt?projectId={projectId}"));
        return view.Tasks.Single(t => t.Id == id);
    }

    [Fact]
    public async Task D5_verified_wbs_progress_is_synced_one_way_to_linked_leaf_tasks_but_not_over_hand_updates()
    {
        var c = await SetupAsync();
        var a = await WbsAsync(c.Pm, c.ProjectId, "A");
        var leaf = await NewTaskAsync(c.Admin, c.ProjectId, "Đổ bê tông móng", a.Id);
        var parent = await NewTaskAsync(c.Admin, c.ProjectId, "Móng (nhóm)", a.Id);
        await NewTaskAsync(c.Admin, c.ProjectId, "Ván khuôn", null, parent.Task.Id);
        var hand = await NewTaskAsync(c.Admin, c.ProjectId, "Cốt thép (nhập tay)", a.Id);
        var free = await NewTaskAsync(c.Admin, c.ProjectId, "Không gắn WBS", null);
        // hand update before any sync: never overwritten by the sync
        await c.Admin.OkAsync(c.Admin.PostAsync<TaskDetail>($"/api/work/tasks/{hand.Task.Id}/progress", new { progressPercent = 70m }));

        await VerifiedAsync(c, a.Id, 40m);
        var t = await TaskAsync(c.Pm, c.ProjectId, leaf.Task.Id);
        Assert.Equal((40m, Today, (DateOnly?)null, "WBS"), (t.ProgressPercent, t.ActualStart!.Value, t.ActualEnd, t.ProgressSource));
        Assert.Equal((a.Id, "A"), (t.WbsItemId!.Value, t.WbsCode));
        Assert.NotNull(t.WbsSyncedAt);
        Assert.Equal(0m, (await TaskAsync(c.Pm, c.ProjectId, parent.Task.Id)).ProgressPercent); // not a leaf task
        var h = await TaskAsync(c.Pm, c.ProjectId, hand.Task.Id);
        Assert.Equal((70m, "MANUAL"), (h.ProgressPercent, h.ProgressSource));
        Assert.Equal(0m, (await TaskAsync(c.Pm, c.ProjectId, free.Task.Id)).ProgressPercent);

        // a hand update after the sync wins over the next verified report
        await c.Admin.OkAsync(c.Admin.PostAsync<TaskDetail>($"/api/work/tasks/{leaf.Task.Id}/progress", new { progressPercent = 55m }));
        await VerifiedAsync(c, a.Id, 60m);
        t = await TaskAsync(c.Pm, c.ProjectId, leaf.Task.Id);
        Assert.Equal((55m, "MANUAL"), (t.ProgressPercent, t.ProgressSource));

        // "Đồng bộ lại từ WBS" brings the task back to the WBS figures; then the 100% report also closes the actual dates
        await c.Admin.OkAsync(c.Admin.PostAsync<TaskDetail>($"/api/work/tasks/{leaf.Task.Id}/sync-wbs", null));
        Assert.Equal((60m, "WBS"), ((t = await TaskAsync(c.Pm, c.ProjectId, leaf.Task.Id)).ProgressPercent, t.ProgressSource));
        await VerifiedAsync(c, a.Id, 100m);
        t = await TaskAsync(c.Pm, c.ProjectId, leaf.Task.Id);
        Assert.Equal((100m, Today, Today), (t.ProgressPercent, t.ActualStart!.Value, t.ActualEnd!.Value));
        Assert.Equal(70m, (await TaskAsync(c.Pm, c.ProjectId, hand.Task.Id)).ProgressPercent);

        // one way only: a hand update of the task never changes the WBS item
        var wbs = (await c.Pm.OkAsync(c.Pm.GetAsync<ProjectProgress>($"/api/projects/{c.ProjectId}/wbs"))).Items.Single(i => i.Id == a.Id);
        Assert.Equal(100m, wbs.ProgressPercent);
        using var db = f.OpenDb();
        Assert.True(await db.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM core.AuditLog WHERE EntityName = N'prj.ProjectTask' AND EntityId = @Id AND Action = N'WBS_SYNC'", new { leaf.Task.Id }) > 0);
    }

    [Fact]
    public async Task D8_site_diary_lists_assigned_equipment_warns_about_unassigned_and_creates_the_usage_log_once()
    {
        var c = await SetupAsync();
        var admin = c.Admin;
        var investor = await TestData.CreateInvestorAsync(admin);
        var other = await TestData.CreateProjectAsync(admin, investor.Id);
        var on = await admin.OkAsync(admin.PostAsync<EquipmentDetail>("/api/equipment", new { equipmentName = "Máy đào " + TestData.Unique("M"), equipmentType = "MACHINE", ownershipType = "OWNED" }));
        var off = await admin.OkAsync(admin.PostAsync<EquipmentDetail>("/api/equipment", new { equipmentName = "Cẩu " + TestData.Unique("M"), equipmentType = "MACHINE", ownershipType = "OWNED" }));
        var away = await admin.OkAsync(admin.PostAsync<EquipmentDetail>("/api/equipment", new { equipmentName = "Lu " + TestData.Unique("M"), equipmentType = "MACHINE", ownershipType = "OWNED" }));
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{on.Id}/assign", new { projectId = c.ProjectId, fromDate = D(Today.AddDays(-5)) }));
        await admin.OkAsync(admin.PostAsync<EquipmentDetail>($"/api/equipment/{away.Id}/assign", new { projectId = other.Id, fromDate = D(Today.AddDays(-5)) }));

        // the picker offers the equipment assigned to this project on that day only
        var site = await admin.OkAsync(admin.GetAsync<List<SiteEq>>($"/api/projects/{c.ProjectId}/diary-equipment?date={D(Today)}"));
        Assert.Equal([on.Id], site.Select(s => s.EquipmentId).ToArray());

        var r = await admin.PostAsync<DiaryView>($"/api/projects/{c.ProjectId}/diaries", new
        {
            diaryDate = D(Today), equipmentSummary = "Máy đào, cẩu (ghi tay)",
            equipment = new object[]
            {
                new { equipmentId = on.Id, note = "Đào móng", createUsageLog = true, hours = 8m, fuelLiters = 40m, operatorName = "Nguyễn Văn A" },
                new { equipmentId = off.Id, note = "Cẩu thép" },
            },
        });
        Assert.Equal(HttpStatusCode.Created, r.Status);
        var d = r.Data!;
        Assert.Equal("Máy đào, cẩu (ghi tay)", d.EquipmentSummary); // the free text stays
        Assert.NotNull(d.Equipment);
        Assert.Equal(2, d.Equipment!.Count);
        var eOn = d.Equipment.Single(e => e.EquipmentId == on.Id);
        Assert.True(eOn.Assigned);
        Assert.Equal(8m, eOn.UsageHours);
        var eOff = d.Equipment.Single(e => e.EquipmentId == off.Id);
        Assert.False(eOff.Assigned);
        Assert.Contains(d.Warnings!, w => w.Contains(eOff.EquipmentCode));

        using var db = f.OpenDb();
        const string usage = "SELECT COUNT(*) FROM eqp.UsageLog WHERE EquipmentId = @e AND ProjectId = @p AND UsageDate = @d";
        Assert.Equal(1, await db.ExecuteScalarAsync<int>(usage, new { e = on.Id, p = c.ProjectId, d = Today.ToDateTime(TimeOnly.MinValue) }));

        // saving again with the usage option does not create a second machine-hours log; equipment of another project cannot take one
        var again = await admin.OkAsync(admin.PutAsync<DiaryView>($"/api/site-diaries/{d.Id}", new
        {
            diaryDate = D(Today), rowVersion = d.RowVersion,
            equipment = new object[] { new { equipmentId = on.Id, createUsageLog = true, hours = 6m }, new { equipmentId = away.Id } },
        }));
        Assert.Equal(1, await db.ExecuteScalarAsync<int>(usage, new { e = on.Id, p = c.ProjectId, d = Today.ToDateTime(TimeOnly.MinValue) }));
        Assert.Equal(8m, again.Equipment!.Single(e => e.EquipmentId == on.Id).UsageHours);
        Assert.False(again.Equipment!.Single(e => e.EquipmentId == away.Id).Assigned);
        var refused = await admin.PutAsync<DiaryView>($"/api/site-diaries/{d.Id}", new
        {
            diaryDate = D(Today), rowVersion = again.RowVersion, equipment = new object[] { new { equipmentId = away.Id, createUsageLog = true, hours = 3m } },
        });
        Assert.Equal(HttpStatusCode.BadRequest, refused.Status);

        // a diary of a day before the assignment: the same equipment is not assigned that day
        var early = await admin.OkAsync(admin.PostAsync<DiaryView>($"/api/projects/{c.ProjectId}/diaries", new
        {
            diaryDate = D(Today.AddDays(-7)), equipment = new object[] { new { equipmentId = on.Id } },
        }));
        Assert.False(Assert.Single(early.Equipment!).Assigned);
        Assert.Single(early.Warnings!);
    }
}

using System.Net;
using Conbase.Application.Construction;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Đợt 1 – D1-03: guards of construction progress. M-10 a stopped (INACTIVE) WBS branch no longer weighs in the progress; M-11 a progress entry cannot
/// carry a BOQ item mapped to another WBS item; BUG-07 deleted drafts do not count as progress of a WBS item; BUG-08 progress of a project that is not
/// open cannot be submitted / verified; BUG-10 a 0% report does not set the actual start.
/// </summary>
[Collection("api")]
public class ProgressGuardTests(ConbaseFactory f)
{
    private sealed record Ctx(ApiClient Pm, ApiClient Eng, long ProjectId);

    private async Task<Ctx> SetupAsync()
    {
        var admin = await f.LoginAsync();
        var pmUser = await TestData.CreateUserAsync(f, admin, "pm", [("PROJECT_MANAGER", "ASSIGNED_PROJECTS", null)]);
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id, pmUser.Id);
        var engUser = await TestData.CreateUserAsync(f, admin, "ks", [("SITE_ENGINEER", "PROJECT", project.Id)]);
        return new Ctx(await f.LoginAsync(pmUser.UserName, TestData.Password), await f.LoginAsync(engUser.UserName, TestData.Password), project.Id);
    }

    private static async Task<WbsItemDto> WbsAsync(ApiClient api, long projectId, string code, decimal weight = 1m, long? parentId = null) =>
        (await api.OkAsync(api.PostAsync<ProjectProgress>($"/api/projects/{projectId}/wbs", new { parentId, wbsCode = code, wbsName = "Hạng mục " + code, weight })))
        .Items.Single(i => i.WbsCode == code);

    /// <summary>Engineer reports and submits, the PM verifies.</summary>
    private static async Task<ProgressEntryDto> VerifiedAsync(Ctx c, long wbsItemId, decimal percent, object? extra = null)
    {
        var e = await c.Eng.OkAsync(c.Eng.PostAsync<ProgressEntryDto>($"/api/projects/{c.ProjectId}/progress", extra ?? new { wbsItemId, progressPercent = percent }));
        await c.Eng.OkAsync(c.Eng.PostAsync<ProgressEntryDto>($"/api/progress-entries/{e.Id}/submit", null));
        return await c.Pm.OkAsync(c.Pm.PostAsync<ProgressEntryDto>($"/api/progress-entries/{e.Id}/verify", null));
    }

    [Fact]
    public async Task M10_stopped_wbs_branch_is_not_weighted_in_project_progress()
    {
        var c = await SetupAsync();
        var a = await WbsAsync(c.Pm, c.ProjectId, "A");
        var b = await WbsAsync(c.Pm, c.ProjectId, "B");
        await VerifiedAsync(c, a.Id, 100m);
        Assert.Equal(50m, (await c.Pm.OkAsync(c.Pm.GetAsync<ProjectProgress>($"/api/projects/{c.ProjectId}/wbs"))).ProgressPercent);

        // B is stopped before any work: the project is done
        var p = await c.Pm.OkAsync(c.Pm.PostAsync<ProjectProgress>($"/api/projects/{c.ProjectId}/wbs/{b.Id}/status", new { status = "INACTIVE" }));
        Assert.Equal((100m, 100m, true), (p.ProgressPercent, p.ComputedPercent, p.Reconciled));

        // resumed: weighted again
        p = await c.Pm.OkAsync(c.Pm.PostAsync<ProjectProgress>($"/api/projects/{c.ProjectId}/wbs/{b.Id}/status", new { status = "ACTIVE" }));
        Assert.Equal((50m, 50m, true), (p.ProgressPercent, p.ComputedPercent, p.Reconciled));
    }

    [Fact]
    public async Task M11_progress_entry_refuses_a_boq_item_of_another_wbs_item()
    {
        var c = await SetupAsync();
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var boq = await Procurement.ApprovedBoqAsync(admin, director, c.ProjectId);
        var concrete = boq.Items.Single(i => i.ItemNo == "A.1");
        var lean = boq.Items.Single(i => i.ItemNo == "A.2");
        var a = await WbsAsync(c.Pm, c.ProjectId, "A");
        var b = await WbsAsync(c.Pm, c.ProjectId, "B");
        using (var db = f.OpenDb())
            await db.ExecuteAsync("UPDATE est.BoqItem SET WbsItemId = @wbs WHERE Id = @id", new { wbs = a.Id, id = concrete.Id });

        // BOQ A.1 belongs to WBS A: refused on B, accepted on A
        var wrong = await c.Eng.PostAsync<ProgressEntryDto>($"/api/projects/{c.ProjectId}/progress",
            new { wbsItemId = b.Id, boqItemId = concrete.Id, quantity = 5m, progressPercent = 10m });
        Assert.Equal(HttpStatusCode.BadRequest, wrong.Status);
        Assert.Contains("boqItemId", wrong.Error!.Details!.Keys);
        await c.Eng.OkAsync(c.Eng.PostAsync<ProgressEntryDto>($"/api/projects/{c.ProjectId}/progress",
            new { wbsItemId = a.Id, boqItemId = concrete.Id, quantity = 5m, progressPercent = 10m }));
        // a BOQ item not mapped to any WBS item stays usable on any WBS item (existing behaviour)
        await c.Eng.OkAsync(c.Eng.PostAsync<ProgressEntryDto>($"/api/projects/{c.ProjectId}/progress",
            new { wbsItemId = b.Id, boqItemId = lean.Id, quantity = 2m, progressPercent = 10m }));
    }

    [Fact]
    public async Task Bug07_deleted_draft_does_not_block_children_or_deleting_the_wbs_item()
    {
        var c = await SetupAsync();
        var a = await WbsAsync(c.Pm, c.ProjectId, "A");
        var d = await c.Eng.OkAsync(c.Eng.PostAsync<ProgressEntryDto>($"/api/projects/{c.ProjectId}/progress", new { wbsItemId = a.Id, progressPercent = 5m }));
        await c.Eng.OkAsync(c.Eng.DeleteAsync<object?>($"/api/progress-entries/{d.Id}"));

        // a child can be added under A (its only report was a deleted draft)
        var child = await WbsAsync(c.Pm, c.ProjectId, "A1", parentId: a.Id);
        // and a leaf whose only report is a deleted draft can be deleted
        var d2 = await c.Eng.OkAsync(c.Eng.PostAsync<ProgressEntryDto>($"/api/projects/{c.ProjectId}/progress", new { wbsItemId = child.Id, progressPercent = 5m }));
        await c.Eng.OkAsync(c.Eng.DeleteAsync<object?>($"/api/progress-entries/{d2.Id}"));
        var p = await c.Pm.OkAsync(c.Pm.DeleteAsync<ProjectProgress>($"/api/projects/{c.ProjectId}/wbs/{child.Id}"));
        Assert.DoesNotContain(p.Items, i => i.Id == child.Id);

        // a live (rejected) report still protects the item from deletion
        var b = await WbsAsync(c.Pm, c.ProjectId, "B");
        var r = await c.Eng.OkAsync(c.Eng.PostAsync<ProgressEntryDto>($"/api/projects/{c.ProjectId}/progress", new { wbsItemId = b.Id, progressPercent = 5m }));
        await c.Eng.OkAsync(c.Eng.PostAsync<ProgressEntryDto>($"/api/progress-entries/{r.Id}/submit", null));
        await c.Pm.OkAsync(c.Pm.PostAsync<ProgressEntryDto>($"/api/progress-entries/{r.Id}/reject", new { reason = "Sai số liệu" }));
        Assert.Equal("WBS_HAS_PROGRESS", (await c.Pm.DeleteAsync<ProjectProgress>($"/api/projects/{c.ProjectId}/wbs/{b.Id}")).Error!.Code);
    }

    [Theory]
    [InlineData("ON_HOLD")]
    [InlineData("COMPLETED")]
    [InlineData("CLOSED")]
    public async Task Bug08_progress_of_a_project_that_is_not_open_cannot_be_verified(string status)
    {
        var c = await SetupAsync();
        var a = await WbsAsync(c.Pm, c.ProjectId, "A");
        var e = await c.Eng.OkAsync(c.Eng.PostAsync<ProgressEntryDto>($"/api/projects/{c.ProjectId}/progress", new { wbsItemId = a.Id, progressPercent = 40m }));
        await c.Eng.OkAsync(c.Eng.PostAsync<ProgressEntryDto>($"/api/progress-entries/{e.Id}/submit", null));
        using var db = f.OpenDb();
        await db.ExecuteAsync("UPDATE prj.Project SET Status = @status WHERE Id = @id", new { status, id = c.ProjectId });

        var refused = await c.Pm.PostAsync<ProgressEntryDto>($"/api/progress-entries/{e.Id}/verify", null);
        Assert.Equal("PROJECT_NOT_OPEN", refused.Error?.Code);
        Assert.Equal(0m, await db.ExecuteScalarAsync<decimal>("SELECT ProgressPercent FROM prj.Project WHERE Id = @id", new { id = c.ProjectId }));
        // rejecting stays possible (it changes no progress)
        await c.Pm.OkAsync(c.Pm.PostAsync<ProgressEntryDto>($"/api/progress-entries/{e.Id}/reject", new { reason = "Dự án đã dừng" }));
    }

    [Fact]
    public async Task Bug10_zero_percent_report_does_not_set_actual_start()
    {
        var c = await SetupAsync();
        var a = await WbsAsync(c.Pm, c.ProjectId, "A");
        await VerifiedAsync(c, a.Id, 0m);
        var item = (await c.Pm.OkAsync(c.Pm.GetAsync<ProjectProgress>($"/api/projects/{c.ProjectId}/wbs"))).Items.Single(i => i.Id == a.Id);
        Assert.Null(item.ActualStart);
        var started = await VerifiedAsync(c, a.Id, 20m);
        item = (await c.Pm.OkAsync(c.Pm.GetAsync<ProjectProgress>($"/api/projects/{c.ProjectId}/wbs"))).Items.Single(i => i.Id == a.Id);
        Assert.Equal(started.EntryDate, item.ActualStart);
    }
}

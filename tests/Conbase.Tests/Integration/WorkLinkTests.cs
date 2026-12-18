using System.Net;
using Conbase.Application.Construction;
using Conbase.Application.Purchasing;
using Conbase.Application.Work;
using Conbase.Infrastructure.Jobs;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Work Management phase 6 (V089): tasks linked to construction records (tenant, project and view permission checked on the server), idempotent
/// "Tạo công việc" from a record, progress proposals that only reach physical progress through the existing verification, status notices once.
/// </summary>
[Collection("api")]
public class WorkLinkTests(ConbaseFactory f)
{
    private static object NewTask(long projectId, string title, long? assignee = null, long? wbsItemId = null) => new
    {
        projectId, parentTaskId = (long?)null, title, description = (string?)null, priority = "MEDIUM", assigneeUserId = assignee, wbsItemId,
        startDate = "2026-01-05", dueDate = "2027-06-30", estimatedHours = (decimal?)null, reminderAt = (DateTime?)null, requiresApproval = false,
        rowVersion = (string?)null,
    };

    private static object FollowUp(string client, string title, long? assignee = null) => new
    {
        clientRequestId = client, title, description = "Theo dõi", priority = "HIGH", assigneeUserId = assignee, wbsItemId = (long?)null,
        startDate = (string?)null, dueDate = "2027-03-31", estimatedHours = (decimal?)null, reminderAt = (DateTime?)null, requiresApproval = false,
    };

    private static Task<FieldIssueDetail> IssueAsync(ApiClient api, long projectId, string title, string severity = "MEDIUM", long? assignee = null) =>
        api.OkAsync(api.PostAsync<FieldIssueDetail>($"/api/projects/{projectId}/field-issues", new
        {
            issueType = "QUALITY", title, description = "Mô tả " + title, severity, location = "Trục A", assigneeUserId = assignee, dueDate = "2027-02-28",
        }));

    private static Task<TaskDetail> Move(ApiClient api, TaskDetail t, string status) =>
        api.OkAsync(api.PostAsync<TaskDetail>($"/api/work/tasks/{t.Task.Id}/status", new { statusCode = status, note = (string?)null, rowVersion = t.Task.RowVersion }));

    private static string Links(long taskId) => $"/api/work/tasks/{taskId}/links";
    private static string Record(string entity, long id) => $"/api/work/records/{entity}/{id}/tasks";

    private async Task<(ApiClient Admin, ApiClient Director, long ProjectId, long OtherProjectId)> SetupAsync()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var other = await Fin.ActiveProjectAsync(f, admin, director);
        return (admin, director, project.Id, other.Id);
    }

    [Fact]
    public async Task Links_are_refused_across_projects_and_tenants_and_hidden_records_stay_hidden()
    {
        var (admin, _, pid, otherPid) = await SetupAsync();
        // QS: sees tasks and field issues of the project, but not purchase requests (no pur.request.view)
        var qsUser = await TestData.CreateUserAsync(f, admin, "wlq", [("QS", "PROJECT", pid)]);
        var qs = await f.LoginAsync(qsUser.UserName, TestData.Password);

        var issue = await IssueAsync(admin, pid, "Nứt chân tường trục 3");
        var foreign = await IssueAsync(admin, otherPid, "Vấn đề dự án khác");
        var cement = await Commercial.ActiveMaterialAsync(admin, "Xi măng " + TestData.Unique("X"));
        var pr = await admin.OkAsync(admin.PostAsync<PrDetail>("/api/purchase-requests", new
        {
            projectId = pid, purpose = "Xi măng xây tường", lines = new[] { new { materialId = cement.Id, quantity = 50m, estimatedUnitPrice = 90_000m } },
        }));
        var task = await admin.OkAsync(admin.PostAsync<TaskDetail>("/api/work/tasks", NewTask(pid, "Xử lý vết nứt", qsUser.Id)));

        // link + idempotent re-link
        var v = await admin.OkAsync(admin.PostAsync<TaskLinksView>(Links(task.Task.Id), new { entityName = "ops.FieldIssue", entityId = issue.Id }));
        v = await admin.OkAsync(admin.PostAsync<TaskLinksView>(Links(task.Task.Id), new { entityName = "ops.FieldIssue", entityId = issue.Id }));
        var link = Assert.Single(v.Links);
        Assert.Equal((issue.IssueNo, true, "RELATED", "OPEN"), (link.Code, link.Visible, link.LinkKind, link.Status));

        // another project of the same tenant, unknown kinds, missing ids
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<TaskLinksView>(Links(task.Task.Id), new { entityName = "ops.FieldIssue", entityId = foreign.Id })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<TaskLinksView>(Links(task.Task.Id), new { entityName = "core.AppUser", entityId = 1 })).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync<TaskLinksView>(Links(task.Task.Id), new { entityName = "ops.FieldIssue", entityId = 987_654_321 })).Status);
        await admin.OkAsync(admin.PostAsync<TaskLinksView>(Links(task.Task.Id), new { entityName = "pur.PurchaseRequest", entityId = pr.Id }));

        // the assignee without pur.request.view: the purchase request shows only as "hidden" and cannot be linked or opened through the task
        var mine = await qs.OkAsync(qs.GetAsync<TaskLinksView>(Links(task.Task.Id)));
        Assert.True(mine.CanEdit);
        var hidden = mine.Links.Single(l => l.EntityName == "pur.PurchaseRequest");
        Assert.Equal((false, true, (string?)null, (string?)null), (hidden.Visible, hidden.Exists, hidden.Code, hidden.Title));
        Assert.True(mine.Links.Single(l => l.EntityName == "ops.FieldIssue").Visible);
        var t2 = await admin.OkAsync(admin.PostAsync<TaskDetail>("/api/work/tasks", NewTask(pid, "Việc khác", qsUser.Id)));
        Assert.Equal(HttpStatusCode.NotFound, (await qs.PostAsync<TaskLinksView>(Links(t2.Task.Id), new { entityName = "pur.PurchaseRequest", entityId = pr.Id })).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await qs.GetAsync<RecordTasksView>(Record("pur.PurchaseRequest", pr.Id))).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await qs.GetAsync<IReadOnlyList<LinkCandidateDto>>($"/api/work/tasks/{t2.Task.Id}/link-candidates?entityName=pur.PurchaseRequest")).Status);
        var candidates = await qs.OkAsync(qs.GetAsync<IReadOnlyList<LinkCandidateDto>>($"/api/work/tasks/{t2.Task.Id}/link-candidates?entityName=ops.FieldIssue&search=" + Uri.EscapeDataString("Nứt")));
        Assert.Equal(issue.Id, Assert.Single(candidates).EntityId);
        Assert.DoesNotContain(candidates, c => c.EntityId == foreign.Id);

        // the record's own screen lists its tasks
        var onIssue = await qs.OkAsync(qs.GetAsync<RecordTasksView>(Record("ops.FieldIssue", issue.Id)));
        Assert.Contains(onIssue.Tasks, t => t.TaskId == task.Task.Id);

        // another tenant sees nothing of it
        var (adminB, _, _) = await IdentityKit.NewTenantAsync(f);
        Assert.Equal(HttpStatusCode.NotFound, (await adminB.GetAsync<TaskLinksView>(Links(task.Task.Id))).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await adminB.GetAsync<RecordTasksView>(Record("ops.FieldIssue", issue.Id))).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await adminB.PostAsync<TaskDetail>(Record("ops.FieldIssue", issue.Id), FollowUp(Guid.NewGuid().ToString("N"), "x"))).Status);

        // a deleted task disappears from the record's screen; a closed task keeps its links but they are frozen
        var gone = await admin.OkAsync(admin.PostAsync<TaskDetail>("/api/work/tasks", NewTask(pid, "Sẽ bị xóa")));
        await admin.OkAsync(admin.PostAsync<TaskLinksView>(Links(gone.Task.Id), new { entityName = "ops.FieldIssue", entityId = issue.Id }));
        Assert.Equal(2, (await admin.OkAsync(admin.GetAsync<RecordTasksView>(Record("ops.FieldIssue", issue.Id)))).Tasks.Count);
        await admin.OkAsync(admin.DeleteAsync<bool>($"/api/work/tasks/{gone.Task.Id}?rowVersion={Uri.EscapeDataString(gone.Task.RowVersion)}"));
        Assert.Single((await admin.OkAsync(admin.GetAsync<RecordTasksView>(Record("ops.FieldIssue", issue.Id)))).Tasks);

        var done = await Move(admin, await admin.OkAsync(admin.GetAsync<TaskDetail>($"/api/work/tasks/{task.Task.Id}")), "DONE");
        Assert.False((await admin.OkAsync(admin.GetAsync<TaskLinksView>(Links(done.Task.Id)))).CanEdit);
        Assert.Equal("TASK_CLOSED", (await admin.DeleteAsync<TaskLinksView>($"{Links(done.Task.Id)}/{link.Id}")).Error!.Code);

        // an open task: the assignee removes a link; audit trail written
        await admin.OkAsync(admin.PostAsync<TaskLinksView>(Links(t2.Task.Id), new { entityName = "ops.FieldIssue", entityId = issue.Id }));
        var l2 = (await qs.OkAsync(qs.GetAsync<TaskLinksView>(Links(t2.Task.Id)))).Links.Single();
        Assert.Empty((await qs.OkAsync(qs.DeleteAsync<TaskLinksView>($"{Links(t2.Task.Id)}/{l2.Id}"))).Links);
        using var db = f.OpenDb();
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AuditLog WHERE EntityName = N'prj.ProjectTask' AND EntityId = @Id AND Action = N'UNLINK'",
            new { t2.Task.Id }));
    }

    [Fact]
    public async Task Create_from_record_is_prefilled_atomic_and_never_creates_twice()
    {
        var (admin, _, pid, _) = await SetupAsync();
        var engUser = await TestData.CreateUserAsync(f, admin, "wlc", [("SITE_ENGINEER", "PROJECT", pid)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);
        var issue = await IssueAsync(admin, pid, "Thấm trần tầng hầm", "HIGH", engUser.Id);

        var view = await admin.OkAsync(admin.GetAsync<RecordTasksView>(Record("ops.FieldIssue", issue.Id)));
        Assert.True(view.CanCreate);
        Assert.Equal(("HIGH", engUser.Id, pid), (view.Draft!.Priority, view.Draft.AssigneeUserId, view.Draft.ProjectId));
        Assert.Contains(issue.IssueNo, view.Draft.Title);
        // a site engineer may see but not create tasks (prj.task.manage)
        Assert.False((await eng.OkAsync(eng.GetAsync<RecordTasksView>(Record("ops.FieldIssue", issue.Id)))).CanCreate);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<TaskDetail>(Record("ops.FieldIssue", issue.Id), FollowUp(Guid.NewGuid().ToString("N"), "x"))).Status);

        // double click + a parallel retry with the same request id: one task, one link
        var client = Guid.NewGuid().ToString("N");
        var results = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => admin.PostAsync<TaskDetail>(Record("ops.FieldIssue", issue.Id), FollowUp(client, "Chống thấm trần hầm", engUser.Id))));
        Assert.All(results, r => Assert.Equal(HttpStatusCode.OK, r.Status));
        var ids = results.Select(r => r.Data!.Task.Id).Distinct().ToList();
        var taskId = Assert.Single(ids);
        var again = await admin.OkAsync(admin.PostAsync<TaskDetail>(Record("ops.FieldIssue", issue.Id), FollowUp(client, "Chống thấm trần hầm", engUser.Id)));
        Assert.Equal(taskId, again.Task.Id);
        using var db = f.OpenDb();
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM prj.ProjectTask WHERE ProjectId = @pid AND Title = N'Chống thấm trần hầm'", new { pid }));
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM prj.TaskLink WHERE ClientRequestId = @client AND LinkKind = N'SOURCE'", new { client }));
        var links = await admin.OkAsync(admin.GetAsync<TaskLinksView>(Links(taskId)));
        Assert.Equal(("SOURCE", issue.Id), (links.Links.Single().LinkKind, links.Links.Single().EntityId));
        // the assignee got exactly one "assigned" notice
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.Notification WHERE UserId = @u AND EntityName = N'prj.ProjectTask' AND EntityId = @taskId",
            new { u = engUser.Id, taskId }));

        // the request id belongs to that record: reusing it elsewhere is refused
        var other = await IssueAsync(admin, pid, "Rò rỉ ống cấp nước");
        Assert.Equal("CLIENT_REQUEST_REUSED", (await admin.PostAsync<TaskDetail>(Record("ops.FieldIssue", other.Id), FollowUp(client, "x"))).Error!.Code);
        // an invalid task leaves nothing behind (task and link in one transaction)
        var bad = Guid.NewGuid().ToString("N");
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<TaskDetail>(Record("ops.FieldIssue", other.Id), FollowUp(bad, "  "))).Status);
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM prj.TaskLink WHERE ClientRequestId = @bad", new { bad }));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<TaskDetail>(Record("ops.FieldIssue", other.Id), FollowUp("short", "x"))).Status);

        // a closed record needs no follow-up
        await admin.OkAsync(admin.PostAsync<FieldIssueDetail>($"/api/field-issues/{other.Id}/cancel", new { note = "Báo trùng", rowVersion = other.RowVersion }));
        var closed = await admin.OkAsync(admin.GetAsync<RecordTasksView>(Record("ops.FieldIssue", other.Id)));
        Assert.False(closed.CanCreate);
        Assert.Null(closed.Draft);
        Assert.Equal("FOLLOW_UP_NOT_ALLOWED", (await admin.PostAsync<TaskDetail>(Record("ops.FieldIssue", other.Id), FollowUp(Guid.NewGuid().ToString("N"), "x"))).Error!.Code);
    }

    [Fact]
    public async Task Progress_is_only_proposed_and_reaches_the_wbs_through_the_existing_verification()
    {
        var (admin, _, pid, _) = await SetupAsync();
        var engUser = await TestData.CreateUserAsync(f, admin, "wlp", [("SITE_ENGINEER", "PROJECT", pid)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);
        var qsUser = await TestData.CreateUserAsync(f, admin, "wlr", [("QS", "PROJECT", pid)]);
        var qs = await f.LoginAsync(qsUser.UserName, TestData.Password);
        var wbs = (await admin.OkAsync(admin.PostAsync<ProjectProgress>($"/api/projects/{pid}/wbs", new { wbsCode = "M1", wbsName = "Móng khối A", weight = 1m }))).Items.Single();

        var a = await admin.OkAsync(admin.PostAsync<TaskDetail>("/api/work/tasks", NewTask(pid, "Đào đất móng", engUser.Id, wbs.Id)));
        var b = await admin.OkAsync(admin.PostAsync<TaskDetail>("/api/work/tasks", NewTask(pid, "Đổ bê tông móng", engUser.Id, wbs.Id)));
        var proposals = await admin.OkAsync(admin.GetAsync<IReadOnlyList<WbsProposalDto>>($"/api/work/wbs-proposals?projectId={pid}"));
        var p = Assert.Single(proposals);
        Assert.Equal((2, 0, false, "ALL_LINKED_TASKS_DONE"), (p.TaskCount, p.DoneCount, p.Ready, p.Rule));
        var input = new { projectId = pid, wbsItemId = wbs.Id, entryDate = (string?)null, progressPercent = 100m, note = "Theo biên bản hiện trường", submit = true };
        Assert.Equal("PROPOSAL_NOT_READY", (await eng.PostAsync<ProgressProposalResult>("/api/work/wbs-proposals", input)).Error!.Code);

        // task % at 100 and both tasks done: the WBS item is still at 0 – nothing is synchronised
        a = await eng.OkAsync(eng.PostAsync<TaskDetail>($"/api/work/tasks/{a.Task.Id}/progress", new { progressPercent = 100m, rowVersion = a.Task.RowVersion }));
        await Move(admin, a, "DONE");
        await Move(admin, b, "DONE");
        async Task<decimal> WbsPercent() => (await admin.OkAsync(admin.GetAsync<ProjectProgress>($"/api/projects/{pid}/wbs"))).Items.Single(i => i.Id == wbs.Id).ProgressPercent;
        Assert.Equal(0m, await WbsPercent());
        p = Assert.Single(await admin.OkAsync(admin.GetAsync<IReadOnlyList<WbsProposalDto>>($"/api/work/wbs-proposals?projectId={pid}")));
        Assert.True(p.Ready);

        // only someone who may report progress proposes; the report is a submitted draft, the WBS still at 0
        Assert.Equal(HttpStatusCode.Forbidden, (await qs.PostAsync<ProgressProposalResult>("/api/work/wbs-proposals", input)).Status);
        var r = await eng.OkAsync(eng.PostAsync<ProgressProposalResult>("/api/work/wbs-proposals", input));
        Assert.Equal(("SUBMITTED", 100m), (r.Entry.Status, r.Entry.ProgressPercent));
        Assert.Equal([a.Task.Id, b.Task.Id], r.LinkedTaskIds.OrderBy(x => x).ToArray());
        Assert.Equal(0m, await WbsPercent());
        Assert.Equal("PROPOSAL_NOT_READY", (await eng.PostAsync<ProgressProposalResult>("/api/work/wbs-proposals", input)).Error!.Code);
        var onTask = await eng.OkAsync(eng.GetAsync<TaskLinksView>(Links(a.Task.Id)));
        Assert.Equal(("ops.ProgressEntry", "PROGRESS", r.Entry.Id), (onTask.Links.Single().EntityName, onTask.Links.Single().LinkKind, onTask.Links.Single().EntityId));

        // the existing verification (ops.progress.verify, never the reporter) is the only way to the WBS
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<ProgressEntryDto>($"/api/progress-entries/{r.Entry.Id}/verify", null)).Status);
        await admin.OkAsync(admin.PostAsync<ProgressEntryDto>($"/api/progress-entries/{r.Entry.Id}/verify", null));
        Assert.Equal(100m, await WbsPercent());
        p = Assert.Single(await admin.OkAsync(admin.GetAsync<IReadOnlyList<WbsProposalDto>>($"/api/work/wbs-proposals?projectId={pid}")));
        Assert.False(p.Ready);
        Assert.Equal(100m, p.VerifiedPercent);
    }

    [Fact]
    public async Task A_status_change_of_a_linked_record_is_notified_once()
    {
        var (admin, _, pid, _) = await SetupAsync();
        var engUser = await TestData.CreateUserAsync(f, admin, "wln", [("SITE_ENGINEER", "PROJECT", pid)]);
        var issue = await IssueAsync(admin, pid, "Lún nền kho vật tư");
        var task = await admin.OkAsync(admin.PostAsync<TaskDetail>("/api/work/tasks", NewTask(pid, "Gia cố nền kho", engUser.Id)));
        var link = (await admin.OkAsync(admin.PostAsync<TaskLinksView>(Links(task.Task.Id), new { entityName = "ops.FieldIssue", entityId = issue.Id }))).Links.Single();

        var job = new TaskLinkWatchScheduler(f.Services.GetRequiredService<IServiceScopeFactory>(), new JobOptions(), NullLogger<TaskLinkWatchScheduler>.Instance);
        await job.RunOnceAsync(CancellationToken.None);
        using var db = f.OpenDb();
        const string count = "SELECT COUNT(*) FROM core.Notification WHERE UserId = @u AND EntityName = N'prj.ProjectTask' AND EntityId = @Id AND Title LIKE N'%liên kết%'";
        Assert.Equal(0, await db.ExecuteScalarAsync<int>(count, new { u = engUser.Id, task.Task.Id }));

        await admin.OkAsync(admin.PostAsync<FieldIssueDetail>($"/api/field-issues/{issue.Id}/cancel", new { note = "Đo lại không lún", rowVersion = issue.RowVersion }));
        var before = await db.QuerySingleAsync<(string, int)>("SELECT LastSeenStatus, SeenChanges FROM prj.TaskLink WHERE Id = @Id", new { link.Id });
        await job.RunOnceAsync(CancellationToken.None);
        await job.RunOnceAsync(CancellationToken.None);
        Assert.Equal(1, await db.ExecuteScalarAsync<int>(count, new { u = engUser.Id, task.Task.Id }));
        Assert.Equal("CANCELLED", await db.ExecuteScalarAsync<string>("SELECT LastSeenStatus FROM prj.TaskLink WHERE Id = @Id", new { link.Id }));
        // a crash between notify and mark: the same transition is not announced twice
        await db.ExecuteAsync("UPDATE prj.TaskLink SET LastSeenStatus = @s, SeenChanges = @n WHERE Id = @Id", new { s = before.Item1, n = before.Item2, link.Id });
        await job.RunOnceAsync(CancellationToken.None);
        Assert.Equal(1, await db.ExecuteScalarAsync<int>(count, new { u = engUser.Id, task.Task.Id }));
        // the notice names the record kind and status, never the record's code
        var title = await db.ExecuteScalarAsync<string>("SELECT TOP 1 Title FROM core.Notification WHERE UserId = @u AND EntityId = @Id AND Title LIKE N'%liên kết%'",
            new { u = engUser.Id, task.Task.Id });
        Assert.DoesNotContain(issue.IssueNo, title);
        Assert.Contains("Đã hủy", title);
    }
}

using System.Net;
using System.Net.Http.Headers;
using Conbase.Application.Work;
using Conbase.Infrastructure.Jobs;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using WorkTask = Conbase.Application.Work.TaskListItem;

namespace Conbase.Tests.Integration;

/// <summary>Work Management phase 1 (V084): tasks on the existing prj.ProjectTask, workflow, members, checklist, comments, attachments, reminders.</summary>
[Collection("api")]
public class WorkManagementTests(ConbaseFactory f)
{
    private static object Task(long projectId, string title, long? assignee = null, long? parent = null, bool approval = false, string? due = null,
        string? rowVersion = null) => new
    {
        projectId, parentTaskId = parent, title, description = "Mô tả " + title, priority = "HIGH", assigneeUserId = assignee, wbsItemId = (long?)null,
        startDate = "2026-01-05", dueDate = due ?? "2026-12-20", estimatedHours = 16m, reminderAt = (DateTime?)null, requiresApproval = approval, rowVersion,
    };

    private static Task<TaskDetail> Move(ApiClient api, TaskDetail t, string status, string? note = null) =>
        api.OkAsync(api.PostAsync<TaskDetail>($"/api/work/tasks/{t.Task.Id}/status", new { statusCode = status, note, rowVersion = t.Task.RowVersion }));

    private async Task<(ApiClient Admin, Conbase.Application.Projects.ProjectDetail Project, long AdminId)> SetupAsync()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var adminId = (await admin.OkAsync(admin.GetAsync<Conbase.Application.Auth.MeResponse>("/api/auth/me"))).UserId;
        return (admin, project, adminId);
    }

    [Fact]
    public void Role_templates_never_give_the_tenant_wide_workflow_to_a_project_role()
    {
        // the status workflow is the whole tenant's: a project-scoped manager may run tasks but not redesign everyone's workflow
        var templates = Conbase.Infrastructure.Bootstrap.RoleTemplates.All.ToDictionary(t => t.Code, t => t.Includes);
        Assert.True(templates["PROJECT_MANAGER"](Conbase.Domain.Permissions.WorkTask.Manage));
        Assert.False(templates["PROJECT_MANAGER"](Conbase.Domain.Permissions.WorkTask.Config));
        Assert.All(templates.Where(t => t.Key != "ADMIN"), t => Assert.False(t.Value(Conbase.Domain.Permissions.WorkTask.Config), t.Key));
        Assert.True(templates["SITE_ENGINEER"](Conbase.Domain.Permissions.WorkTask.View));
        Assert.False(templates["SITE_ENGINEER"](Conbase.Domain.Permissions.WorkTask.Manage));
    }

    [Fact]
    public async Task Task_lifecycle_with_subtasks_checklist_progress_and_optimistic_concurrency()
    {
        var (admin, project, _) = await SetupAsync();
        var engUser = await TestData.CreateUserAsync(f, admin, "wme", [("SITE_ENGINEER", "PROJECT", project.Id)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);

        var task = await admin.OkAsync(admin.PostAsync<TaskDetail>("/api/work/tasks", Task(project.Id, "Đổ bê tông sàn tầng 3", engUser.Id)));
        Assert.StartsWith("CV-", task.Task.TaskNo);
        Assert.Equal(("TODO", "TODO"), (task.Task.StatusCode, task.Task.Category));
        Assert.Single(task.History);
        Assert.True(task.Can.CanEdit);

        // the assignee sees it in "my work", may work on it but not edit it
        var my = await eng.OkAsync(eng.GetAsync<MyWork>("/api/work/my"));
        var mine = Assert.Single(my.Items, i => i.Id == task.Task.Id);
        Assert.Equal("ASSIGNEE", mine.MyRole);
        var engView = await eng.OkAsync(eng.GetAsync<TaskDetail>($"/api/work/tasks/{task.Task.Id}"));
        Assert.False(engView.Can.CanEdit);
        Assert.True(engView.Can.CanWork);
        var engEdit = await eng.PutAsync<TaskDetail>($"/api/work/tasks/{task.Task.Id}", Task(project.Id, "Sửa", engUser.Id, rowVersion: engView.Task.RowVersion));
        Assert.Equal(HttpStatusCode.Forbidden, engEdit.Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<TaskDetail>("/api/work/tasks", Task(project.Id, "Không được tạo"))).Status);

        var started = await Move(eng, engView, "IN_PROGRESS", "Bắt đầu");
        Assert.Equal("IN_PROGRESS", started.Task.Category);
        Assert.NotNull(started.Task.ActualStart);

        // stale rowVersion → 409, nothing changed
        var stale = await eng.PostAsync<TaskDetail>($"/api/work/tasks/{task.Task.Id}/progress", new { progressPercent = 40m, rowVersion = engView.Task.RowVersion });
        Assert.Equal(HttpStatusCode.Conflict, stale.Status);
        Assert.Equal("CONCURRENCY_CONFLICT", stale.Error!.Code);
        var progressed = await eng.OkAsync(eng.PostAsync<TaskDetail>($"/api/work/tasks/{task.Task.Id}/progress",
            new { progressPercent = 40m, rowVersion = started.Task.RowVersion }));
        Assert.Equal(40m, progressed.Task.ProgressPercent);
        Assert.Equal(HttpStatusCode.BadRequest, (await eng.PostAsync<TaskDetail>($"/api/work/tasks/{task.Task.Id}/progress",
            new { progressPercent = 140m, rowVersion = progressed.Task.RowVersion })).Status);

        // checklist
        var withCheck = await eng.OkAsync(eng.PostAsync<TaskDetail>($"/api/work/tasks/{task.Task.Id}/checklist", new { title = "Nghiệm thu cốt thép" }));
        var item = Assert.Single(withCheck.Checklist);
        var done = await eng.OkAsync(eng.PutAsync<TaskDetail>($"/api/work/tasks/{task.Task.Id}/checklist/{item.Id}",
            new { title = item.Title, isDone = true, rowVersion = item.RowVersion }));
        Assert.True(done.Checklist[0].IsDone);
        Assert.Equal(engUser.FullName, done.Checklist[0].DoneByName);
        Assert.Equal(HttpStatusCode.Conflict, (await eng.PutAsync<TaskDetail>($"/api/work/tasks/{task.Task.Id}/checklist/{item.Id}",
            new { title = item.Title, isDone = false, rowVersion = item.RowVersion })).Status);

        // sub-task: the parent cannot be completed while it is open; no cycles; delete refused while children exist
        var sub = await admin.OkAsync(admin.PostAsync<TaskDetail>("/api/work/tasks", Task(project.Id, "Lắp cốp pha", engUser.Id, parent: task.Task.Id)));
        Assert.Equal(task.Task.Id, sub.Task.ParentTaskId);
        var parent = await admin.OkAsync(admin.GetAsync<TaskDetail>($"/api/work/tasks/{task.Task.Id}"));
        Assert.Single(parent.Subtasks);
        var cycle = await admin.PutAsync<TaskDetail>($"/api/work/tasks/{task.Task.Id}",
            Task(project.Id, parent.Task.Title, engUser.Id, parent: sub.Task.Id, rowVersion: parent.Task.RowVersion));
        Assert.Equal(HttpStatusCode.BadRequest, cycle.Status);
        var blocked = await eng.PostAsync<TaskDetail>($"/api/work/tasks/{task.Task.Id}/status", new { statusCode = "DONE", rowVersion = parent.Task.RowVersion });
        Assert.Equal("OPEN_SUBTASKS", blocked.Error!.Code);
        var del = await admin.DeleteAsync<bool>($"/api/work/tasks/{task.Task.Id}?rowVersion={Uri.EscapeDataString(parent.Task.RowVersion)}");
        Assert.Equal("TASK_HAS_SUBTASKS", del.Error!.Code);

        await Move(eng, sub, "DONE");
        parent = await eng.OkAsync(eng.GetAsync<TaskDetail>($"/api/work/tasks/{task.Task.Id}"));
        var completed = await Move(eng, parent, "DONE", "Xong");
        Assert.Equal(("DONE", 100m), (completed.Task.Category, completed.Task.ProgressPercent));
        Assert.NotNull(completed.Task.CompletedAt);
        Assert.Equal(["TODO", "IN_PROGRESS", "DONE"], completed.History.OrderBy(h => h.Id).Select(h => h.ToStatusCode).ToArray());
        // closed tasks are not edited until reopened
        Assert.Equal("TASK_CLOSED", (await admin.PutAsync<TaskDetail>($"/api/work/tasks/{task.Task.Id}",
            Task(project.Id, "Sửa sau khi xong", engUser.Id, rowVersion: completed.Task.RowVersion))).Error!.Code);

        // the existing project counters still count open tasks through prj.ProjectTask.Status (kept in step with the category)
        using var db = f.OpenDb();
        Assert.Equal("DONE", await db.ExecuteScalarAsync<string>("SELECT Status FROM prj.ProjectTask WHERE Id = @Id", new { task.Task.Id }));
        // audit trail
        Assert.True(await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AuditLog WHERE EntityName = N'prj.ProjectTask' AND EntityId = @Id",
            new { task.Task.Id }) >= 5);
    }

    [Fact]
    public async Task Approval_is_four_eyes_and_the_assignee_cannot_approve()
    {
        var (admin, project, _) = await SetupAsync();
        var engUser = await TestData.CreateUserAsync(f, admin, "wma", [("SITE_ENGINEER", "PROJECT", project.Id)]);
        var revUser = await TestData.CreateUserAsync(f, admin, "wmr", [("SITE_ENGINEER", "PROJECT", project.Id)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);
        var rev = await f.LoginAsync(revUser.UserName, TestData.Password);

        var t = await admin.OkAsync(admin.PostAsync<TaskDetail>("/api/work/tasks", Task(project.Id, "Lập hồ sơ nghiệm thu", engUser.Id, approval: true)));
        Assert.Contains((await admin.OkAsync(admin.GetAsync<PagedResult<WorkTask>>($"/api/work/tasks?projectId={project.Id}&pageSize=200"))).Items,
            i => i.Id == t.Task.Id && i.RequiresApproval);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.PostAsync<TaskDetail>($"/api/work/tasks/{t.Task.Id}/members", new { userId = engUser.Id, memberRole = "APPROVER" })).Status);
        t = await admin.OkAsync(admin.PostAsync<TaskDetail>($"/api/work/tasks/{t.Task.Id}/members", new { userId = revUser.Id, memberRole = "APPROVER" }));
        // idempotent
        t = await admin.OkAsync(admin.PostAsync<TaskDetail>($"/api/work/tasks/{t.Task.Id}/members", new { userId = revUser.Id, memberRole = "APPROVER" }));
        Assert.Single(t.Members);

        var mine = await eng.OkAsync(eng.GetAsync<TaskDetail>($"/api/work/tasks/{t.Task.Id}"));
        Assert.False(mine.Can.CanApprove);
        var review = await Move(eng, mine, "REVIEW", "Đã nộp hồ sơ");
        var self = await eng.PostAsync<TaskDetail>($"/api/work/tasks/{t.Task.Id}/status", new { statusCode = "DONE", rowVersion = review.Task.RowVersion });
        Assert.Equal(HttpStatusCode.Forbidden, self.Status);

        // the project manager does not override a named approver
        var pmTry = await admin.PostAsync<TaskDetail>($"/api/work/tasks/{t.Task.Id}/status", new { statusCode = "DONE", rowVersion = review.Task.RowVersion });
        Assert.Equal(HttpStatusCode.Forbidden, pmTry.Status);

        var revView = await rev.OkAsync(rev.GetAsync<TaskDetail>($"/api/work/tasks/{t.Task.Id}"));
        Assert.True(revView.Can.CanApprove);
        var approved = await Move(rev, revView, "DONE", "Đạt");
        Assert.Equal("DONE", approved.Task.Category);
        Assert.Equal(revUser.FullName, approved.History.OrderByDescending(h => h.Id).First().ChangedByName);

        // the assignee was told, once
        using var db = f.OpenDb();
        Assert.Equal(1, await db.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM core.Notification WHERE UserId = @u AND EntityName = N'prj.ProjectTask' AND EntityId = @Id AND Title LIKE N'%Hoàn thành'",
            new { u = engUser.Id, t.Task.Id }));
    }

    [Fact]
    public async Task Workflow_transitions_and_wip_limits_are_enforced_by_the_server()
    {
        var (admin, project, _) = await SetupAsync();
        var original = await admin.OkAsync(admin.GetAsync<TaskWorkflowDto>("/api/work/workflow"));
        Assert.Contains(original.Statuses, s => s.StatusCode == "REVIEW");
        var engUser = await TestData.CreateUserAsync(f, admin, "wmw", [("SITE_ENGINEER", "PROJECT", project.Id)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PutAsync<TaskWorkflowDto>("/api/work/workflow", new { statuses = original.Statuses })).Status);

        object Statuses(int? wip, bool reviewActive = true) => original.Statuses.Select(s => new
        {
            s.StatusCode, s.StatusName, s.Category, s.SortOrder, wipLimit = s.StatusCode == "IN_PROGRESS" ? wip : s.WipLimit, s.IsDefault,
            isActive = s.StatusCode == "REVIEW" ? reviewActive : s.IsActive,
        }).ToArray();
        try
        {
            // a status left out cannot be deleted; an unreachable status is refused
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync<TaskWorkflowDto>("/api/work/workflow",
                new { statuses = original.Statuses.Where(s => s.StatusCode != "REVIEW").ToArray() })).Status);
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync<TaskWorkflowDto>("/api/work/workflow", new
            {
                statuses = Statuses(null), transitions = new[] { new { fromStatusCode = "TODO", toStatusCode = "IN_PROGRESS" } },
            })).Status);

            var transitions = new[]
            {
                ("TODO", "IN_PROGRESS"), ("TODO", "CANCELLED"), ("IN_PROGRESS", "REVIEW"), ("IN_PROGRESS", "TODO"), ("REVIEW", "DONE"),
                ("REVIEW", "IN_PROGRESS"), ("DONE", "IN_PROGRESS"), ("CANCELLED", "TODO"),
            }.Select(t => new { fromStatusCode = t.Item1, toStatusCode = t.Item2 }).ToArray();
            var saved = await admin.OkAsync(admin.PutAsync<TaskWorkflowDto>("/api/work/workflow", new { statuses = Statuses(1), transitions }));
            Assert.Equal(1, saved.Statuses.Single(s => s.StatusCode == "IN_PROGRESS").WipLimit);
            Assert.Equal(transitions.Length, saved.Transitions.Count);

            var a = await admin.OkAsync(admin.PostAsync<TaskDetail>("/api/work/tasks", Task(project.Id, "Việc A", engUser.Id)));
            var b = await admin.OkAsync(admin.PostAsync<TaskDetail>("/api/work/tasks", Task(project.Id, "Việc B", engUser.Id)));
            Assert.Equal(["CANCELLED", "IN_PROGRESS"], a.AllowedStatusCodes.Order().ToArray());
            var skip = await eng.PostAsync<TaskDetail>($"/api/work/tasks/{a.Task.Id}/status", new { statusCode = "DONE", rowVersion = a.Task.RowVersion });
            Assert.Equal("TRANSITION_NOT_ALLOWED", skip.Error!.Code);

            var aStarted = await Move(eng, a, "IN_PROGRESS");
            var wip = await eng.PostAsync<TaskDetail>($"/api/work/tasks/{b.Task.Id}/status", new { statusCode = "IN_PROGRESS", rowVersion = b.Task.RowVersion });
            Assert.Equal(HttpStatusCode.UnprocessableEntity, wip.Status);
            Assert.Equal("WIP_LIMIT", wip.Error!.Code);

            var board = await eng.OkAsync(eng.GetAsync<TaskBoard>($"/api/work/board?projectId={project.Id}"));
            var col = board.Columns.Single(c => c.Status.StatusCode == "IN_PROGRESS");
            Assert.Equal((1, false), (col.Count, col.OverLimit));
            Assert.Contains(board.Items, i => i.Id == b.Task.Id && i.StatusCode == "TODO" && !i.RequiresApproval);
            Assert.Equal($"{project.ProjectCode} – {project.ProjectName}", board.ProjectLabel);

            // a status with open tasks is not switched off
            var inReview = await Move(eng, aStarted, "REVIEW");
            Assert.Equal("STATUS_IN_USE", (await admin.PutAsync<TaskWorkflowDto>("/api/work/workflow",
                new { statuses = Statuses(1, reviewActive: false), transitions })).Error!.Code);

            // cancelling needs a task manager
            var cancel = await eng.PostAsync<TaskDetail>($"/api/work/tasks/{b.Task.Id}/status", new { statusCode = "CANCELLED", rowVersion = b.Task.RowVersion });
            Assert.Equal(HttpStatusCode.Forbidden, cancel.Status);
            await Move(admin, b, "CANCELLED");
            await Move(eng, inReview, "DONE");
        }
        finally
        {
            await admin.OkAsync(admin.PutAsync<TaskWorkflowDto>("/api/work/workflow", new { statuses = Statuses(null), transitions = Array.Empty<object>() }));
        }
    }

    [Fact]
    public async Task Tasks_are_visible_only_in_scope_or_to_participants_and_never_across_tenants()
    {
        var (admin, project, _) = await SetupAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var other = await Fin.ActiveProjectAsync(f, admin, director);
        var engUser = await TestData.CreateUserAsync(f, admin, "wms", [("SITE_ENGINEER", "PROJECT", project.Id)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);

        var inScope = await admin.OkAsync(admin.PostAsync<TaskDetail>("/api/work/tasks", Task(project.Id, "Trong phạm vi")));
        var outside = await admin.OkAsync(admin.PostAsync<TaskDetail>("/api/work/tasks", Task(other.Id, "Ngoài phạm vi")));
        var assigned = await admin.OkAsync(admin.PostAsync<TaskDetail>("/api/work/tasks", Task(other.Id, "Được giao dù ngoài phạm vi", engUser.Id)));

        Assert.Equal(HttpStatusCode.NotFound, (await eng.GetAsync<TaskDetail>($"/api/work/tasks/{outside.Task.Id}")).Status);
        Assert.Equal(HttpStatusCode.OK, (await eng.GetAsync<TaskDetail>($"/api/work/tasks/{inScope.Task.Id}")).Status);
        Assert.Equal(HttpStatusCode.OK, (await eng.GetAsync<TaskDetail>($"/api/work/tasks/{assigned.Task.Id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await eng.GetAsync<TaskBoard>($"/api/work/board?projectId={other.Id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await eng.GetAsync<PagedResult<WorkTask>>($"/api/work/tasks?projectId={other.Id}")).Status);

        var list = await eng.OkAsync(eng.GetAsync<PagedResult<WorkTask>>("/api/work/tasks?pageSize=200&search=" + Uri.EscapeDataString("phạm vi")));
        Assert.Contains(list.Items, i => i.Id == inScope.Task.Id);
        Assert.Contains(list.Items, i => i.Id == assigned.Task.Id);
        Assert.DoesNotContain(list.Items, i => i.Id == outside.Task.Id);
        // a stranger cannot watch a task it cannot see
        Assert.Equal(HttpStatusCode.NotFound, (await eng.PostAsync<TaskDetail>($"/api/work/tasks/{outside.Task.Id}/watch", null)).Status);
        var (adminB, _, _) = await IdentityKit.NewTenantAsync(f);
        Assert.Equal(HttpStatusCode.NotFound, (await adminB.GetAsync<TaskDetail>($"/api/work/tasks/{inScope.Task.Id}")).Status);
        var listB = await adminB.OkAsync(adminB.GetAsync<PagedResult<WorkTask>>("/api/work/tasks?pageSize=200"));
        Assert.DoesNotContain(listB.Items, i => i.Id == inScope.Task.Id);
        // tenant B gets its own default workflow on first use
        var wfB = await adminB.OkAsync(adminB.GetAsync<TaskWorkflowDto>("/api/work/workflow"));
        Assert.Equal(5, wfB.Statuses.Count);
    }

    [Fact]
    public async Task Comments_are_idempotent_mentions_are_controlled_and_notifications_are_sent_once()
    {
        var (admin, project, adminId) = await SetupAsync();
        var engUser = await TestData.CreateUserAsync(f, admin, "wmc", [("SITE_ENGINEER", "PROJECT", project.Id)]);
        var outsider = await TestData.CreateUserAsync(f, admin, "wmo", [("SITE_ENGINEER", "PROJECT", project.Id)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);
        var t = await admin.OkAsync(admin.PostAsync<TaskDetail>("/api/work/tasks", Task(project.Id, "Kiểm tra an toàn giàn giáo", engUser.Id)));

        var key = "cmt-" + Guid.NewGuid().ToString("N")[..12];
        var c1 = await eng.OkAsync(eng.PostAsync<TaskDetail>($"/api/work/tasks/{t.Task.Id}/comments", new { body = "Đã kiểm tra tầng 1", clientRequestId = key }));
        var c2 = await eng.OkAsync(eng.PostAsync<TaskDetail>($"/api/work/tasks/{t.Task.Id}/comments", new { body = "Đã kiểm tra tầng 1", clientRequestId = key }));
        Assert.Single(c1.Comments);
        Assert.Single(c2.Comments);
        // the same key on another task is refused, not silently merged
        var t2 = await admin.OkAsync(admin.PostAsync<TaskDetail>("/api/work/tasks", Task(project.Id, "Việc khác", engUser.Id)));
        Assert.Equal("CLIENT_REQUEST_REUSED",
            (await eng.PostAsync<TaskDetail>($"/api/work/tasks/{t2.Task.Id}/comments", new { body = "x", clientRequestId = key })).Error!.Code);

        // the assignee cannot drag a stranger into the task by mentioning them
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<TaskDetail>($"/api/work/tasks/{t.Task.Id}/comments",
            new { body = $"Nhờ @[{outsider.Id}] xem giúp" })).Status);
        // a task manager can: the person becomes a watcher and is notified once, even if the client retries
        var key2 = "cmt-" + Guid.NewGuid().ToString("N")[..12];
        var withWatcher = await admin.OkAsync(admin.PostAsync<TaskDetail>($"/api/work/tasks/{t.Task.Id}/comments",
            new { body = $"@[{outsider.Id}] phối hợp kiểm tra", clientRequestId = key2 }));
        await admin.OkAsync(admin.PostAsync<TaskDetail>($"/api/work/tasks/{t.Task.Id}/comments",
            new { body = $"@[{outsider.Id}] phối hợp kiểm tra", clientRequestId = key2 }));
        Assert.Contains(withWatcher.Members, m => m.UserId == outsider.Id && m.MemberRole == "WATCHER");

        using var db = f.OpenDb();
        Assert.Equal(1, await db.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM core.Notification WHERE UserId = @u AND EntityName = N'prj.ProjectTask' AND EntityId = @Id AND Title LIKE N'%nhắc tên%'",
            new { u = outsider.Id, t.Task.Id }));
        // the creator heard about the assignee's comment exactly once
        Assert.Equal(1, await db.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM core.Notification WHERE UserId = @u AND EntityName = N'prj.ProjectTask' AND EntityId = @Id AND Title LIKE N'Bình luận mới%'",
            new { u = adminId, t.Task.Id }));
        // the watcher can stop watching on its own
        var outsiderApi = await f.LoginAsync(outsider.UserName, TestData.Password);
        var watcher = withWatcher.Members.Single(m => m.UserId == outsider.Id);
        var after = await outsiderApi.OkAsync(outsiderApi.DeleteAsync<TaskDetail>($"/api/work/tasks/{t.Task.Id}/members/{watcher.Id}"));
        Assert.DoesNotContain(after.Members, m => m.UserId == outsider.Id);
    }

    [Fact]
    public async Task Attachments_are_stored_as_documents_and_served_only_through_the_task()
    {
        var (admin, project, _) = await SetupAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var other = await Fin.ActiveProjectAsync(f, admin, director);
        var stranger = await TestData.CreateUserAsync(f, admin, "wmx", [("SITE_ENGINEER", "PROJECT", other.Id)]);
        var strangerApi = await f.LoginAsync(stranger.UserName, TestData.Password);
        var t = await admin.OkAsync(admin.PostAsync<TaskDetail>("/api/work/tasks", Task(project.Id, "Bản vẽ biện pháp")));

        MultipartFormDataContent Form(string name, byte[] bytes, string type)
        {
            var form = new MultipartFormDataContent();
            var file = new ByteArrayContent(bytes);
            file.Headers.ContentType = new MediaTypeHeaderValue(type);
            form.Add(file, "file", name);
            return form;
        }
        var pdf = "%PDF-1.7\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF"u8.ToArray();
        var withFile = await admin.OkAsync(admin.SendFormAsync<TaskDetail>($"/api/work/tasks/{t.Task.Id}/attachments", Form("bien-phap.pdf", pdf, "application/pdf")));
        var att = Assert.Single(withFile.Attachments);
        Assert.Equal("bien-phap.pdf", att.FileName);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.SendFormAsync<TaskDetail>($"/api/work/tasks/{t.Task.Id}/attachments", Form("x.exe", "MZ"u8.ToArray(), "application/octet-stream"))).Status);

        var download = await admin.SendAsync<object>(new HttpRequestMessage(HttpMethod.Get, $"/api/work/tasks/{t.Task.Id}/attachments/{att.DocumentId}"));
        Assert.Equal(HttpStatusCode.OK, download.Status);
        Assert.StartsWith("%PDF", download.Body);
        Assert.Contains(f.Exports.For("WORK", att.DocumentId), x => x.Request is { DocumentType: "TASK_ATTACHMENT", Purpose: "DOWNLOAD" }); // docs/27
        Assert.Contains(f.Exports.For("WORK", att.DocumentId), x => x.Streamed); // sent straight from storage (no watermark decided), docs/26 §7
        Assert.Equal(HttpStatusCode.NotFound,
            (await strangerApi.SendAsync<object>(new HttpRequestMessage(HttpMethod.Get, $"/api/work/tasks/{t.Task.Id}/attachments/{att.DocumentId}"))).Status);
        // a document of another task is not reachable through this one
        var t2 = await admin.OkAsync(admin.PostAsync<TaskDetail>("/api/work/tasks", Task(project.Id, "Việc khác")));
        Assert.Equal(HttpStatusCode.NotFound,
            (await admin.SendAsync<object>(new HttpRequestMessage(HttpMethod.Get, $"/api/work/tasks/{t2.Task.Id}/attachments/{att.DocumentId}"))).Status);
    }

    [Fact]
    public async Task Reminder_job_notifies_once_even_when_rerun_or_after_a_crash_between_notify_and_mark()
    {
        var (admin, project, _) = await SetupAsync();
        var engUser = await TestData.CreateUserAsync(f, admin, "wmj", [("SITE_ENGINEER", "PROJECT", project.Id)]);
        var t = await admin.OkAsync(admin.PostAsync<TaskDetail>("/api/work/tasks", Task(project.Id, "Nộp nhật ký công trường", engUser.Id)));
        using var db = f.OpenDb();
        // due yesterday, reminder a minute ago (set directly: the API refuses reminders in the past)
        await db.ExecuteAsync("""
            UPDATE prj.ProjectTask SET ReminderAt = DATEADD(MINUTE, -1, SYSUTCDATETIME()), DueDate = DATEADD(DAY, -1, CAST(SYSDATETIME() AS date)) WHERE Id = @Id
            """, new { t.Task.Id });

        var job = new TaskReminderScheduler(f.Services.GetRequiredService<IServiceScopeFactory>(), new JobOptions(), NullLogger<TaskReminderScheduler>.Instance);
        await job.RunOnceAsync(CancellationToken.None);
        await job.RunOnceAsync(CancellationToken.None);
        // simulate a crash after notifying but before marking: the dedup key still prevents a second notice
        await db.ExecuteAsync("UPDATE prj.ProjectTask SET ReminderSentAt = NULL, OverdueNotifiedOn = NULL WHERE Id = @Id", new { t.Task.Id });
        await job.RunOnceAsync(CancellationToken.None);

        const string count = "SELECT COUNT(*) FROM core.Notification WHERE UserId = @u AND EntityName = N'prj.ProjectTask' AND EntityId = @Id AND Title LIKE @title";
        Assert.Equal(1, await db.ExecuteScalarAsync<int>(count, new { u = engUser.Id, t.Task.Id, title = "Nhắc việc%" }));
        Assert.Equal(1, await db.ExecuteScalarAsync<int>(count, new { u = engUser.Id, t.Task.Id, title = "%quá hạn%" }));

        // the task shows as overdue and lands in the Report Studio source
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);
        var my = await eng.OkAsync(eng.GetAsync<MyWork>("/api/work/my"));
        Assert.True(my.Items.Single(i => i.Id == t.Task.Id).Overdue);
        Assert.True(my.Summary.Overdue >= 1);
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM rpt.vw_ProjectTask WHERE TaskNo = @TaskNo AND IsOverdue = 1", new { t.Task.TaskNo }));
    }
}

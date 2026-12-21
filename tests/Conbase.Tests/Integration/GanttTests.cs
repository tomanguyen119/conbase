using System.Net;
using Conbase.Application.Construction;
using Conbase.Application.Work;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>Work Management phase 2 (V085): Gantt – links with lag and no cycles, preview → confirm, row versions, closed tasks, baselines, scope.</summary>
[Collection("api")]
public class GanttTests(ConbaseFactory f)
{
    private static object NewTask(long projectId, string title, string start, string due, long? assignee = null, bool milestone = false) => new
    {
        projectId, parentTaskId = (long?)null, title, description = (string?)null, priority = "MEDIUM", assigneeUserId = assignee, wbsItemId = (long?)null,
        startDate = start, dueDate = due, estimatedHours = (decimal?)null, reminderAt = (DateTime?)null, requiresApproval = false, isMilestone = milestone,
        rowVersion = (string?)null,
    };

    private static GanttTask T(GanttView v, long id) => v.Tasks.Single(t => t.Id == id);
    private static string Url(long projectId) => $"/api/work/gantt?projectId={projectId}";

    private async Task<(ApiClient Admin, long ProjectId)> SetupAsync()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        return (admin, project.Id);
    }

    [Fact]
    public async Task Links_are_previewed_without_saving_then_applied_with_row_versions_and_never_left_broken()
    {
        var (admin, pid) = await SetupAsync();
        var engUser = await TestData.CreateUserAsync(f, admin, "gte", [("SITE_ENGINEER", "PROJECT", pid)]);
        var a = await admin.OkAsync(admin.PostAsync<TaskDetail>("/api/work/tasks", NewTask(pid, "Đào móng", "2026-01-05", "2026-01-09", engUser.Id)));
        var b = await admin.OkAsync(admin.PostAsync<TaskDetail>("/api/work/tasks", NewTask(pid, "Đổ bê tông móng", "2026-01-08", "2026-01-10", engUser.Id)));
        var m = await admin.OkAsync(admin.PostAsync<TaskDetail>("/api/work/tasks", NewTask(pid, "Nghiệm thu móng", "2026-01-02", "2026-01-20", milestone: true)));
        Assert.True(m.Task.IsMilestone);
        Assert.Equal(m.Task.DueDate, m.Task.StartDate); // a milestone is one day
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<TaskDetail>("/api/work/tasks",
            NewTask(pid, "Mốc thiếu hạn", "2026-01-02", null!, milestone: true))).Status);

        // a link that the current dates break is refused unless the shifts come with it
        var link = new { projectId = pid, predecessorTaskId = a.Task.Id, successorTaskId = b.Task.Id, dependencyType = "FS", lagDays = 0 };
        Assert.Equal("DEPENDENCY_VIOLATION", (await admin.PostAsync<GanttView>("/api/work/gantt/dependencies", link)).Error!.Code);

        // preview: nothing is written
        var preview = await admin.OkAsync(admin.PostAsync<GanttPreview>("/api/work/gantt/preview", new
        {
            projectId = pid, changes = Array.Empty<object>(), newDependency = new { predecessorTaskId = a.Task.Id, successorTaskId = b.Task.Id, dependencyType = "FS", lagDays = 0 },
        }));
        var shift = Assert.Single(preview.Changes);
        Assert.Equal((b.Task.Id, new DateOnly(2026, 1, 10), new DateOnly(2026, 1, 12), true), (shift.TaskId, shift.NewStart, shift.NewDue, shift.Cascaded));
        Assert.Empty(preview.Violations);
        Assert.Equal(new DateOnly(2026, 1, 20), preview.FinishBefore);
        using (var db = f.OpenDb())
        {
            Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM prj.TaskDependency WHERE ProjectId = @pid", new { pid }));
            Assert.Equal(new DateTime(2026, 1, 8), await db.ExecuteScalarAsync<DateTime>("SELECT StartDate FROM prj.ProjectTask WHERE Id = @Id", new { b.Task.Id }));
        }

        // the confirmed preview is saved atomically with the link
        var view = await admin.OkAsync(admin.PostAsync<GanttView>("/api/work/gantt/dependencies", new
        {
            projectId = pid, predecessorTaskId = a.Task.Id, successorTaskId = b.Task.Id, dependencyType = "fs", lagDays = 0,
            shifts = preview.Changes.Select(c => new { c.TaskId, startDate = c.NewStart, dueDate = c.NewDue, c.RowVersion }),
        }));
        var dep = Assert.Single(view.Dependencies);
        Assert.Equal(("FS", false), (dep.DependencyType, dep.Violated));
        Assert.Equal(new DateOnly(2026, 1, 10), T(view, b.Task.Id).StartDate);
        Assert.True(view.CanManage);
        Assert.True(T(view, m.Task.Id).IsMilestone);

        // duplicates, loops, bad types and lags are refused
        Assert.Equal("DEPENDENCY_EXISTS", (await admin.PostAsync<GanttView>("/api/work/gantt/dependencies", link)).Error!.Code);
        Assert.Equal("DEPENDENCY_CYCLE", (await admin.PostAsync<GanttView>("/api/work/gantt/dependencies",
            new { projectId = pid, predecessorTaskId = b.Task.Id, successorTaskId = a.Task.Id, dependencyType = "SS", lagDays = 0 })).Error!.Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<GanttView>("/api/work/gantt/dependencies",
            new { projectId = pid, predecessorTaskId = a.Task.Id, successorTaskId = m.Task.Id, dependencyType = "XX", lagDays = 0 })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<GanttView>("/api/work/gantt/dependencies",
            new { projectId = pid, predecessorTaskId = a.Task.Id, successorTaskId = m.Task.Id, dependencyType = "FS", lagDays = 400 })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<GanttView>("/api/work/gantt/dependencies",
            new { projectId = pid, predecessorTaskId = a.Task.Id, successorTaskId = a.Task.Id, dependencyType = "FS", lagDays = 0 })).Status);
        var milestoneLink = await admin.OkAsync(admin.PostAsync<GanttView>("/api/work/gantt/dependencies",
            new { projectId = pid, predecessorTaskId = b.Task.Id, successorTaskId = m.Task.Id, dependencyType = "FS", lagDays = 2 }));
        Assert.Equal(2, milestoneLink.Dependencies.Count);

        // critical path: the milestone is fixed on Tue 20th; A → B have float before B + 2 days must end. D6-05: counted in WORKING days of the
        // company calendar (Mon–Fri when none is configured): B (Sat 10 – Mon 12) is one working day, B must end by Thu 15 so that the 2-day lag (Fri 16, Mon 19) meets the milestone → 3 days (5 calendar days before)
        Assert.True(T(milestoneLink, m.Task.Id).IsCritical);
        Assert.Equal(3, T(milestoneLink, b.Task.Id).TotalFloat);
        Assert.Equal(3, T(milestoneLink, a.Task.Id).TotalFloat);
        Assert.False(T(milestoneLink, a.Task.Id).IsCritical);

        // dragging A two days later: preview pushes B (A's successor) but not the milestone (still has room)
        var aNow = T(milestoneLink, a.Task.Id);
        var drag = await admin.OkAsync(admin.PostAsync<GanttPreview>("/api/work/gantt/preview", new
        {
            projectId = pid, changes = new[] { new { taskId = a.Task.Id, startDate = "2026-01-07", dueDate = "2026-01-11", rowVersion = aNow.RowVersion } },
        }));
        Assert.Equal([a.Task.Id, b.Task.Id], drag.Changes.Select(c => c.TaskId).ToArray());
        Assert.Equal((new DateOnly(2026, 1, 12), new DateOnly(2026, 1, 14)), (drag.Changes[1].NewStart, drag.Changes[1].NewDue));
        // without cascade the preview reports the broken link instead
        var noCascade = await admin.OkAsync(admin.PostAsync<GanttPreview>("/api/work/gantt/preview", new
        {
            projectId = pid, cascade = false, changes = new[] { new { taskId = a.Task.Id, startDate = "2026-01-07", dueDate = "2026-01-11", rowVersion = aNow.RowVersion } },
        }));
        Assert.Single(noCascade.Violations);
        // applying only A would break A → B: refused, nothing written
        var partial = await admin.PostAsync<GanttView>("/api/work/gantt/apply", new
        {
            projectId = pid, changes = new[] { new { taskId = a.Task.Id, startDate = "2026-01-07", dueDate = "2026-01-11", rowVersion = aNow.RowVersion } },
        });
        Assert.Equal("DEPENDENCY_VIOLATION", partial.Error!.Code);
        var all = drag.Changes.Select(c => new { taskId = c.TaskId, startDate = c.NewStart, dueDate = c.NewDue, rowVersion = c.RowVersion }).ToArray();
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<GanttView>("/api/work/gantt/apply",
            new { projectId = pid, changes = all.Select(c => new { c.taskId, c.startDate, c.dueDate, rowVersion = (string?)null }) })).Status);
        var applied = await admin.OkAsync(admin.PostAsync<GanttView>("/api/work/gantt/apply", new { projectId = pid, changes = all }));
        Assert.Equal(new DateOnly(2026, 1, 12), T(applied, b.Task.Id).StartDate);
        Assert.All(applied.Dependencies, d => Assert.False(d.Violated));
        // the same row versions again → somebody (we) already changed them
        var stale = await admin.PostAsync<GanttView>("/api/work/gantt/apply", new { projectId = pid, changes = all });
        Assert.Equal((HttpStatusCode.Conflict, "CONCURRENCY_CONFLICT"), (stale.Status, stale.Error!.Code));

        // milestone: start must equal due
        var mNow = T(applied, m.Task.Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<GanttView>("/api/work/gantt/apply", new
        {
            projectId = pid, changes = new[] { new { taskId = m.Task.Id, startDate = "2026-01-21", dueDate = "2026-01-22", rowVersion = mNow.RowVersion } },
        })).Status);

        using (var db = f.OpenDb())
        {
            // audit + one due-date notification per task and date for the assignee (not for the one who moved it)
            Assert.True(await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AuditLog WHERE EntityName = N'prj.ProjectTask' AND EntityId = @Id AND Action = N'RESCHEDULE'",
                new { b.Task.Id }) >= 2);
            Assert.Equal(1, await db.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM core.Notification WHERE UserId = @u AND EntityName = N'prj.ProjectTask' AND EntityId = @Id AND Title LIKE N'Hạn công việc%14/01/2026'",
                new { u = engUser.Id, b.Task.Id }));
        }

        // closed tasks are never moved
        var done = await admin.OkAsync(admin.PostAsync<TaskDetail>($"/api/work/tasks/{m.Task.Id}/status", new { statusCode = "DONE", rowVersion = mNow.RowVersion }));
        var closed = await admin.PostAsync<GanttPreview>("/api/work/gantt/preview", new
        {
            projectId = pid, changes = new[] { new { taskId = m.Task.Id, startDate = "2026-01-25", dueDate = "2026-01-25", rowVersion = done.Task.RowVersion } },
        });
        Assert.Equal("TASK_CLOSED", closed.Error!.Code);
        var afterClose = await admin.OkAsync(admin.GetAsync<GanttView>(Url(pid)));
        Assert.True(T(afterClose, m.Task.Id).Locked);
        Assert.NotNull(T(afterClose, m.Task.Id).CompletedDate);

        // removing a link; deleting a task removes its links
        var removed = await admin.OkAsync(admin.DeleteAsync<GanttView>($"/api/work/gantt/dependencies/{dep.Id}?projectId={pid}"));
        Assert.Single(removed.Dependencies);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync<GanttView>($"/api/work/gantt/dependencies/{dep.Id}?projectId={pid}")).Status);
        var bNow = T(removed, b.Task.Id);
        await admin.OkAsync(admin.DeleteAsync<bool>($"/api/work/tasks/{b.Task.Id}?rowVersion={Uri.EscapeDataString(bNow.RowVersion)}"));
        Assert.Empty((await admin.OkAsync(admin.GetAsync<GanttView>(Url(pid)))).Dependencies);
    }

    [Fact]
    public async Task Baselines_freeze_task_dates_and_reading_or_changing_the_plan_follows_permissions_and_scope()
    {
        var (admin, pid) = await SetupAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var other = await Fin.ActiveProjectAsync(f, admin, director);
        var a = await admin.OkAsync(admin.PostAsync<TaskDetail>("/api/work/tasks", NewTask(pid, "Lắp dựng cột", "2026-02-02", "2026-02-06")));
        var x = await admin.OkAsync(admin.PostAsync<TaskDetail>("/api/work/tasks", NewTask(other.Id, "Việc dự án khác", "2026-02-02", "2026-02-06")));

        // one plan version covers WBS and tasks (the existing WBS baseline)
        var bl = await admin.OkAsync(admin.PostAsync<WbsBaselineDto>($"/api/projects/{pid}/wbs/baselines", new { baselineName = "Kế hoạch ban đầu" }));
        var view = await admin.OkAsync(admin.GetAsync<GanttView>(Url(pid)));
        var aNow = T(view, a.Task.Id);
        await admin.OkAsync(admin.PostAsync<GanttView>("/api/work/gantt/apply", new
        {
            projectId = pid, changes = new[] { new { taskId = a.Task.Id, startDate = "2026-02-09", dueDate = "2026-02-13", rowVersion = aNow.RowVersion } },
        }));
        var withBaseline = await admin.OkAsync(admin.GetAsync<GanttView>($"{Url(pid)}&baselineId={bl.Id}"));
        var bt = T(withBaseline, a.Task.Id);
        Assert.Equal((new DateOnly(2026, 2, 2), new DateOnly(2026, 2, 6)), (bt.BaselineStart, bt.BaselineDue));
        Assert.Equal(new DateOnly(2026, 2, 9), bt.StartDate);
        Assert.Contains(withBaseline.Baselines, b => b.Id == bl.Id && b.TaskCount >= 1);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync<GanttView>($"{Url(pid)}&baselineId=999999999")).Status);

        // links never cross projects
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<GanttView>("/api/work/gantt/dependencies",
            new { projectId = pid, predecessorTaskId = a.Task.Id, successorTaskId = x.Task.Id, dependencyType = "FS", lagDays = 0 })).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync<GanttPreview>("/api/work/gantt/preview", new
        {
            projectId = pid, changes = new[] { new { taskId = x.Task.Id, startDate = "2026-03-01", dueDate = "2026-03-02", rowVersion = x.Task.RowVersion } },
        })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<GanttPreview>("/api/work/gantt/preview", new
        {
            projectId = pid, changes = new[]
            {
                new { taskId = a.Task.Id, startDate = "2026-03-01", dueDate = "2026-03-02", rowVersion = aNow.RowVersion },
                new { taskId = a.Task.Id, startDate = "2026-03-03", dueDate = "2026-03-04", rowVersion = aNow.RowVersion },
            },
        })).Status);

        // a site engineer reads the plan (no manage) and cannot change it; someone outside the project sees nothing
        var engUser = await TestData.CreateUserAsync(f, admin, "gtv", [("SITE_ENGINEER", "PROJECT", pid)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);
        var engView = await eng.OkAsync(eng.GetAsync<GanttView>(Url(pid)));
        Assert.False(engView.CanManage);
        Assert.Contains(engView.Tasks, t => t.Id == a.Task.Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<GanttPreview>("/api/work/gantt/preview",
            new { projectId = pid, changes = Array.Empty<object>() })).Status);
        var outsider = await TestData.CreateUserAsync(f, admin, "gto", [("SITE_ENGINEER", "PROJECT", other.Id)]);
        var o = await f.LoginAsync(outsider.UserName, TestData.Password);
        Assert.Contains((await o.GetAsync<GanttView>(Url(pid))).Status, new[] { HttpStatusCode.Forbidden, HttpStatusCode.NotFound });
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync<GanttView>(Url(987654321))).Status);
    }
}

using System.Net;
using Conbase.Application.Admin;
using Conbase.Application.Analytics;
using Conbase.Application.Analytics.Semantic;
using Conbase.Application.Work;
using Conbase.Infrastructure.Jobs;
using Conbase.Infrastructure.Services;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>Work Management phase 4 (V087): task templates, recurring tasks (idempotent generator) and the Report Studio task sources / dashboards.</summary>
[Collection("api")]
public class WorkTemplateTests(ConbaseFactory f)
{
    private const string T = "/api/work/templates", R = "/api/work/recurrences";

    private static DateOnly Today => SystemClock.BusinessDate(DateTime.UtcNow);

    private static object Item(string key, string? parent, string title, int? s, int? d, params string[] checklist) => new
    {
        key, parentKey = parent, title, description = "Mô tả " + title, priority = "HIGH", estimatedHours = 4m, startOffsetDays = s, dueOffsetDays = d,
        requiresApproval = false, checklist,
    };

    private static object Template(string name, params object[] items) => new { templateName = name, description = "Mẫu kiểm thử", isActive = true, items };

    private static object Task(long projectId, string title, long? assignee = null, long? parent = null, string start = "2026-01-05", string due = "2026-01-09") => new
    {
        projectId, parentTaskId = parent, title, description = (string?)null, priority = "MEDIUM", assigneeUserId = assignee, wbsItemId = (long?)null,
        startDate = start, dueDate = due, estimatedHours = 8m, reminderAt = (DateTime?)null, requiresApproval = false,
    };

    private static object Rule(long projectId, long templateId, string name, long? assignee, string frequency = "DAILY", int interval = 1,
        int? weekDays = null, int? monthDay = null, DateOnly? start = null, DateOnly? end = null, int? max = null, int lead = 2, string? rowVersion = null) => new
    {
        projectId, templateId, ruleName = name, assigneeUserId = assignee, frequency, intervalCount = interval, weekDays, monthDay,
        startDate = (start ?? Today).ToString("yyyy-MM-dd"), endDate = end?.ToString("yyyy-MM-dd"), maxOccurrences = max, leadDays = lead, rowVersion,
    };

    private async Task<(ApiClient Admin, ApiClient Director, Conbase.Application.Projects.ProjectDetail Project)> SetupAsync()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        return (admin, director, await Fin.ActiveProjectAsync(f, admin, director));
    }

    private TaskRecurrenceScheduler Job() =>
        new(f.Services.GetRequiredService<IServiceScopeFactory>(), new JobOptions(), NullLogger<TaskRecurrenceScheduler>.Instance);

    [Fact]
    public async Task Save_a_task_as_template_then_apply_it_atomically_inside_the_callers_scope()
    {
        var (admin, director, project) = await SetupAsync();
        var other = await Fin.ActiveProjectAsync(f, admin, director);
        var pmUser = await TestData.CreateUserAsync(f, admin, "wtp", [("PROJECT_MANAGER", "PROJECT", project.Id)]);
        var engUser = await TestData.CreateUserAsync(f, admin, "wte", [("SITE_ENGINEER", "PROJECT", project.Id)]);
        var pm = await f.LoginAsync(pmUser.UserName, TestData.Password);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);

        // a task with a sub-task and a checklist → "Lưu thành mẫu": dates become offsets from the earliest date of the tree
        var root = await admin.OkAsync(admin.PostAsync<TaskDetail>("/api/work/tasks", Task(project.Id, "Nghiệm thu cốt thép", start: "2026-03-02", due: "2026-03-06")));
        await admin.OkAsync(admin.PostAsync<TaskDetail>($"/api/work/tasks/{root.Task.Id}/checklist", new { title = "Biên bản lấy mẫu", isDone = (bool?)null, rowVersion = (string?)null }));
        await admin.OkAsync(admin.PostAsync<TaskDetail>($"/api/work/tasks/{root.Task.Id}/checklist", new { title = "Ảnh hiện trường", isDone = (bool?)null, rowVersion = (string?)null }));
        await admin.OkAsync(admin.PostAsync<TaskDetail>("/api/work/tasks", Task(project.Id, "Chuẩn bị hồ sơ", parent: root.Task.Id, start: "2026-03-03", due: "2026-03-04")));
        var name = "Nghiệm thu " + TestData.Unique("M");
        // only prj.task.config may create templates (the project manager runs tasks but does not maintain the tenant's templates)
        Assert.Equal(HttpStatusCode.Forbidden, (await pm.PostAsync<TaskTemplateDetail>($"{T}/from-task/{root.Task.Id}", new { templateName = name })).Status);
        var tpl = await admin.OkAsync(admin.PostAsync<TaskTemplateDetail>($"{T}/from-task/{root.Task.Id}", new { templateName = name, description = "Từ công việc" }));
        Assert.Equal(root.Task.Id, tpl.Template.SourceTaskId);
        Assert.Equal(2, tpl.Items.Count);
        Assert.Equal(("Nghiệm thu cốt thép", 0, 0, 4), (tpl.Items[0].Title, tpl.Items[0].Depth, tpl.Items[0].StartOffsetDays!.Value, tpl.Items[0].DueOffsetDays!.Value));
        Assert.Equal(["Biên bản lấy mẫu", "Ảnh hiện trường"], tpl.Items[0].Checklist);
        Assert.Equal(("Chuẩn bị hồ sơ", 1, 1, 2), (tpl.Items[1].Title, tpl.Items[1].Depth, tpl.Items[1].StartOffsetDays!.Value, tpl.Items[1].DueOffsetDays!.Value));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<TaskTemplateDetail>($"{T}/from-task/{root.Task.Id}", new { templateName = name })).Status);

        // the PM may use templates; the site engineer may not even list them
        Assert.Contains((await pm.OkAsync(pm.GetAsync<List<TaskTemplateListItem>>(T))), t => t.Id == tpl.Template.Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.GetAsync<List<TaskTemplateListItem>>(T)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<ApplyTemplateResult>($"{T}/{tpl.Template.Id}/apply", new { projectId = project.Id, startDate = "2027-03-01" })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await pm.PutAsync<TaskTemplateDetail>($"{T}/{tpl.Template.Id}", Template(name, Item("a", null, "x", 0, 1)))).Status);

        // apply: real tasks, dates relative to the chosen start, sub-task under its parent, checklist copied, one notice per created task
        var applied = await pm.OkAsync(pm.PostAsync<ApplyTemplateResult>($"{T}/{tpl.Template.Id}/apply",
            new { projectId = project.Id, startDate = "2027-03-01", assigneeUserId = engUser.Id }));
        Assert.Equal(2, applied.CreatedCount);
        var made = await admin.OkAsync(admin.GetAsync<TaskDetail>($"/api/work/tasks/{Assert.Single(applied.RootTaskIds)}"));
        Assert.Equal((new DateOnly(2027, 3, 1), new DateOnly(2027, 3, 5), "TODO", engUser.Id), (made.Task.StartDate!.Value, made.Task.DueDate!.Value, made.Task.Category, made.Task.AssigneeUserId!.Value));
        Assert.Equal(["Biên bản lấy mẫu", "Ảnh hiện trường"], made.Checklist.Select(c => c.Title));
        var sub = Assert.Single(made.Subtasks);
        Assert.Equal((new DateOnly(2027, 3, 2), new DateOnly(2027, 3, 3)), (sub.StartDate!.Value, sub.DueDate!.Value));
        Assert.Single(made.History);
        using var db = f.OpenDb();
        Assert.Equal(2, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM prj.ProjectTask WHERE TemplateId = @Id", new { tpl.Template.Id }));
        Assert.Equal(2, await db.ExecuteScalarAsync<int>("""
            SELECT COUNT(*) FROM core.Notification WHERE UserId = @u AND EntityName = N'prj.ProjectTask' AND EntityId IN @ids
            """, new { u = engUser.Id, ids = new[] { made.Task.Id, sub.Id } }));
        Assert.True(await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AuditLog WHERE EntityName = N'prj.TaskTemplate' AND EntityId = @Id AND Action = N'APPLY'", new { tpl.Template.Id }) == 1);

        // scope: the PM cannot apply to a project outside the assignment; a project that is not open is refused
        var outside = await pm.PostAsync<ApplyTemplateResult>($"{T}/{tpl.Template.Id}/apply", new { projectId = other.Id, startDate = "2027-03-01" });
        Assert.Contains(outside.Status, new[] { HttpStatusCode.NotFound, HttpStatusCode.Forbidden });
        await db.ExecuteAsync("UPDATE prj.Project SET Status = N'ON_HOLD' WHERE Id = @Id", new { other.Id });
        var closed = await admin.PostAsync<ApplyTemplateResult>($"{T}/{tpl.Template.Id}/apply", new { projectId = other.Id, startDate = "2027-03-01" });
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "PROJECT_NOT_OPEN"), (closed.Status, closed.Error!.Code));
        await db.ExecuteAsync("UPDATE prj.Project SET Status = N'ACTIVE' WHERE Id = @Id", new { other.Id });

        // atomic: a failure at the very end (the notice of the last task) leaves NOTHING behind – no task, no checklist, no history
        var boom = "BOOM-" + TestData.Unique("X");
        var big = await admin.OkAsync(admin.PostAsync<TaskTemplateDetail>(T, Template("Nguyên tử " + TestData.Unique("M"),
            Item("a", null, "Việc 1", 0, 1), Item("b", "a", "Việc 2", 0, 1, "ok"), Item("c", null, boom, 2, 3, "cuối"))));
        await db.ExecuteAsync($"""
            CREATE TRIGGER core.TR_test_boom ON core.Notification AFTER INSERT AS
            IF EXISTS (SELECT 1 FROM inserted WHERE Body = N'{boom}') THROW 50999, N'simulated failure', 1;
            """);
        try
        {
            var failed = await admin.PostAsync<ApplyTemplateResult>($"{T}/{big.Template.Id}/apply",
                new { projectId = project.Id, startDate = "2027-04-01", assigneeUserId = engUser.Id });
            Assert.True((int)failed.Status >= 500, failed.Body);
        }
        finally { await db.ExecuteAsync("DROP TRIGGER core.TR_test_boom"); }
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM prj.ProjectTask WHERE TemplateId = @Id", new { big.Template.Id }));
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM prj.TaskChecklistItem WHERE Title = N'cuối'"));
        Assert.Equal(3, (await admin.OkAsync(admin.PostAsync<ApplyTemplateResult>($"{T}/{big.Template.Id}/apply",
            new { projectId = project.Id, startDate = "2027-04-01", assigneeUserId = engUser.Id }))).CreatedCount);

        // edit with a stale rowVersion → 409; deactivated templates cannot be applied and vanish from the PM's list
        var cur = await admin.OkAsync(admin.GetAsync<TaskTemplateDetail>($"{T}/{big.Template.Id}"));
        var upd = await admin.OkAsync(admin.PutAsync<TaskTemplateDetail>($"{T}/{big.Template.Id}", new
        {
            templateName = cur.Template.TemplateName, description = "v2", isActive = false, items = new[] { Item("a", null, "Một việc", 0, 0) }, rowVersion = cur.Template.RowVersion,
        }));
        Assert.Single(upd.Items);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsync<TaskTemplateDetail>($"{T}/{big.Template.Id}", new
        {
            templateName = cur.Template.TemplateName, description = "v3", isActive = true, items = new[] { Item("a", null, "x", 0, 0) }, rowVersion = cur.Template.RowVersion,
        })).Status);
        var inactive = await admin.PostAsync<ApplyTemplateResult>($"{T}/{big.Template.Id}/apply", new { projectId = project.Id, startDate = "2027-04-01" });
        Assert.Equal("TEMPLATE_INACTIVE", inactive.Error!.Code);
        Assert.DoesNotContain(await pm.OkAsync(pm.GetAsync<List<TaskTemplateListItem>>($"{T}?includeInactive=true")), t => t.Id == big.Template.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await pm.GetAsync<TaskTemplateDetail>($"{T}/{big.Template.Id}")).Status);
        // a broken tree is refused (child before its parent)
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<TaskTemplateDetail>(T, Template("Sai " + TestData.Unique("M"),
            Item("b", "a", "Con", 0, 1), Item("a", null, "Cha", 0, 1)))).Status);
    }

    [Fact]
    public async Task Recurring_rule_generates_each_occurrence_once_on_reruns_parallel_runs_and_after_a_crash()
    {
        var (admin, _, project) = await SetupAsync();
        var engUser = await TestData.CreateUserAsync(f, admin, "wtr", [("SITE_ENGINEER", "PROJECT", project.Id)]);
        var title = "Nhật ký ca " + TestData.Unique("N");
        var tpl = await admin.OkAsync(admin.PostAsync<TaskTemplateDetail>(T, Template("Lặp " + TestData.Unique("M"),
            Item("a", null, title, 0, 0, "Ghi thời tiết"), Item("b", "a", title + " – ảnh", 0, 0))));
        var rule = await admin.OkAsync(admin.PostAsync<TaskRecurrenceDetail>(R, Rule(project.Id, tpl.Template.Id, "Hằng ngày", engUser.Id, lead: 2)));
        Assert.Equal((TemplateValues.Active, Today), (rule.Rule.Status, rule.Rule.NextOccurrence!.Value));
        Assert.Equal([Today, Today.AddDays(1), Today.AddDays(2), Today.AddDays(3), Today.AddDays(4)], rule.Upcoming);
        // a past start is refused; weekly needs week days
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<TaskRecurrenceDetail>(R, Rule(project.Id, tpl.Template.Id, "Quá khứ", null, start: Today.AddDays(-1)))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<TaskRecurrenceDetail>(R, Rule(project.Id, tpl.Template.Id, "Tuần", null, frequency: "WEEKLY"))).Status);

        var job = Job();
        await job.RunOnceAsync(CancellationToken.None);
        await job.RunOnceAsync(CancellationToken.None);
        // two generators at the same time (two API instances): the rule lock + unique key keep one copy
        await System.Threading.Tasks.Task.WhenAll(Job().RunOnceAsync(CancellationToken.None), Job().RunOnceAsync(CancellationToken.None));

        using var db = f.OpenDb();
        const string occ = "SELECT OccurrenceDate FROM prj.TaskRecurrenceOccurrence WHERE RecurrenceId = @Id ORDER BY OccurrenceDate";
        Assert.Equal([Today, Today.AddDays(1), Today.AddDays(2)], (await db.QueryAsync<DateTime>(occ, new { rule.Rule.Id })).Select(DateOnly.FromDateTime));
        // the next occurrence shown is the first one not created yet
        Assert.Equal(Today.AddDays(3), (await admin.OkAsync(admin.GetAsync<TaskRecurrenceDetail>($"{R}/{rule.Rule.Id}"))).Rule.NextOccurrence);
        const string tasksOfRule = """
            SELECT COUNT(*) FROM prj.ProjectTask t JOIN prj.TaskRecurrenceOccurrence o ON o.Id = t.RecurrenceOccurrenceId WHERE o.RecurrenceId = @Id
            """;
        Assert.Equal(6, await db.ExecuteScalarAsync<int>(tasksOfRule, new { rule.Rule.Id }));
        // each occurrence: root due on its own date, sub-task under it, checklist copied; one notification per created task
        var roots = (await db.QueryAsync<(long Id, DateTime Due)>("""
            SELECT t.Id, t.DueDate FROM prj.ProjectTask t JOIN prj.TaskRecurrenceOccurrence o ON o.Id = t.RecurrenceOccurrenceId
            WHERE o.RecurrenceId = @Id AND t.ParentTaskId IS NULL ORDER BY t.DueDate
            """, new { rule.Rule.Id })).ToList();
        Assert.Equal([Today, Today.AddDays(1), Today.AddDays(2)], roots.Select(r => DateOnly.FromDateTime(r.Due)));
        Assert.Equal(3, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM prj.TaskChecklistItem WHERE TaskId IN @ids", new { ids = roots.Select(r => r.Id) }));
        Assert.Equal(6, await db.ExecuteScalarAsync<int>("""
            SELECT COUNT(*) FROM core.Notification n JOIN prj.ProjectTask t ON t.Id = n.EntityId AND n.EntityName = N'prj.ProjectTask'
            JOIN prj.TaskRecurrenceOccurrence o ON o.Id = t.RecurrenceOccurrenceId WHERE o.RecurrenceId = @Id AND n.UserId = @u
            """, new { rule.Rule.Id, u = engUser.Id }));
        Assert.True(await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AuditLog WHERE EntityName = N'prj.TaskRecurrence' AND EntityId = @Id AND Action = N'GENERATE'", new { rule.Rule.Id }) == 3);

        // crash part-way through a rule: a failure on the notification of its second task rolls the whole run of that rule back
        var crashTitle = "Ca đêm " + TestData.Unique("C");
        var tpl2 = await admin.OkAsync(admin.PostAsync<TaskTemplateDetail>(T, Template("Sập " + TestData.Unique("M"),
            Item("a", null, crashTitle, 0, 0), Item("b", null, crashTitle + " – B", 0, 0))));
        var rule2 = await admin.OkAsync(admin.PostAsync<TaskRecurrenceDetail>(R, Rule(project.Id, tpl2.Template.Id, "Sập giữa chừng", engUser.Id, lead: 1)));
        await db.ExecuteAsync($"""
            CREATE TRIGGER core.TR_test_crash ON core.Notification AFTER INSERT AS
            IF EXISTS (SELECT 1 FROM inserted WHERE Body = N'{crashTitle} – B') THROW 50998, N'simulated crash', 1;
            """);
        try { await job.RunOnceAsync(CancellationToken.None); }
        finally { await db.ExecuteAsync("DROP TRIGGER core.TR_test_crash"); }
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM prj.TaskRecurrenceOccurrence WHERE RecurrenceId = @Id", new { rule2.Rule.Id }));
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM prj.ProjectTask WHERE Title LIKE @t", new { t = crashTitle + "%" }));
        await job.RunOnceAsync(CancellationToken.None);
        await job.RunOnceAsync(CancellationToken.None);
        Assert.Equal(2, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM prj.TaskRecurrenceOccurrence WHERE RecurrenceId = @Id", new { rule2.Rule.Id }));
        Assert.Equal(4, await db.ExecuteScalarAsync<int>(tasksOfRule, new { rule2.Rule.Id }));
        Assert.Equal(6, await db.ExecuteScalarAsync<int>(tasksOfRule, new { rule.Rule.Id }));

        // pause: nothing new even when the horizon grows; resume continues; a stale rowVersion is refused
        var cur = await admin.OkAsync(admin.GetAsync<TaskRecurrenceDetail>($"{R}/{rule.Rule.Id}"));
        var paused = await admin.OkAsync(admin.PostAsync<TaskRecurrenceDetail>($"{R}/{rule.Rule.Id}/pause", new { rowVersion = cur.Rule.RowVersion }));
        Assert.Equal(TemplateValues.Paused, paused.Rule.Status);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync<TaskRecurrenceDetail>($"{R}/{rule.Rule.Id}/resume", new { rowVersion = cur.Rule.RowVersion })).Status);
        await db.ExecuteAsync("UPDATE prj.TaskRecurrence SET LeadDays = 5 WHERE Id = @Id", new { rule.Rule.Id });
        await job.RunOnceAsync(CancellationToken.None);
        Assert.Equal(6, await db.ExecuteScalarAsync<int>(tasksOfRule, new { rule.Rule.Id }));
        var resumed = await admin.OkAsync(admin.PostAsync<TaskRecurrenceDetail>($"{R}/{rule.Rule.Id}/resume",
            new { rowVersion = (await admin.OkAsync(admin.GetAsync<TaskRecurrenceDetail>($"{R}/{rule.Rule.Id}"))).Rule.RowVersion }));
        Assert.Equal(TemplateValues.Active, resumed.Rule.Status);
        await job.RunOnceAsync(CancellationToken.None);
        Assert.Equal(12, await db.ExecuteScalarAsync<int>(tasksOfRule, new { rule.Rule.Id }));
        // "Tạo ngay" goes through the same generator: one more day in the horizon creates one occurrence, a second click nothing
        await db.ExecuteAsync("UPDATE prj.TaskRecurrence SET LeadDays = 6 WHERE Id = @Id", new { rule.Rule.Id });
        var now1 = await admin.OkAsync(admin.PostAsync<TaskRecurrenceRunResult>($"{R}/{rule.Rule.Id}/run", new { }));
        var now2 = await admin.OkAsync(admin.PostAsync<TaskRecurrenceRunResult>($"{R}/{rule.Rule.Id}/run", new { }));
        Assert.Equal((2, 0, 7), (now1.CreatedCount, now2.CreatedCount, now2.Detail.Rule.GeneratedCount));
        await job.RunOnceAsync(CancellationToken.None);
        Assert.Equal(14, await db.ExecuteScalarAsync<int>(tasksOfRule, new { rule.Rule.Id }));

        // a project that is no longer open is skipped (and says so); nothing created
        await db.ExecuteAsync("UPDATE prj.Project SET Status = N'ON_HOLD' WHERE Id = @Id", new { project.Id });
        await db.ExecuteAsync("UPDATE prj.TaskRecurrence SET LeadDays = 8 WHERE Id = @Id", new { rule.Rule.Id });
        await job.RunOnceAsync(CancellationToken.None);
        Assert.Equal(14, await db.ExecuteScalarAsync<int>(tasksOfRule, new { rule.Rule.Id }));
        Assert.Contains("dự án", (await admin.OkAsync(admin.GetAsync<TaskRecurrenceDetail>($"{R}/{rule.Rule.Id}"))).Rule.LastRunNote);
        await db.ExecuteAsync("UPDATE prj.Project SET Status = N'ACTIVE' WHERE Id = @Id", new { project.Id });

        // count limit: a rule for at most 2 occurrences ends by itself
        var limited = await admin.OkAsync(admin.PostAsync<TaskRecurrenceDetail>(R, Rule(project.Id, tpl2.Template.Id, "Hai lần", null, max: 2, lead: 10)));
        await job.RunOnceAsync(CancellationToken.None);
        var after = await admin.OkAsync(admin.GetAsync<TaskRecurrenceDetail>($"{R}/{limited.Rule.Id}"));
        Assert.Equal((2, TemplateValues.Ended), (after.Rule.GeneratedCount, after.Rule.Status));
        Assert.Equal("RECURRENCE_ENDED", (await admin.PutAsync<TaskRecurrenceDetail>($"{R}/{limited.Rule.Id}",
            Rule(project.Id, tpl2.Template.Id, "Hai lần", null, max: 3, rowVersion: after.Rule.RowVersion))).Error!.Code);
        // a template used by an active rule cannot be deactivated
        var t2 = await admin.OkAsync(admin.GetAsync<TaskTemplateDetail>($"{T}/{tpl2.Template.Id}"));
        var deact = await admin.PutAsync<TaskTemplateDetail>($"{T}/{tpl2.Template.Id}", new
        {
            templateName = t2.Template.TemplateName, description = (string?)null, isActive = false, items = new[] { Item("a", null, "x", 0, 0) }, rowVersion = t2.Template.RowVersion,
        });
        Assert.Equal("TEMPLATE_IN_USE", deact.Error!.Code);
    }

    [Fact]
    public async Task Templates_rules_and_task_reports_never_cross_tenants_and_follow_the_viewers_rights()
    {
        var (admin, director, project) = await SetupAsync();
        var other = await Fin.ActiveProjectAsync(f, admin, director);
        var tpl = await admin.OkAsync(admin.PostAsync<TaskTemplateDetail>(T, Template("Riêng A " + TestData.Unique("M"), Item("a", null, "Việc A", 0, 1))));
        var rule = await admin.OkAsync(admin.PostAsync<TaskRecurrenceDetail>(R, Rule(project.Id, tpl.Template.Id, "Lặp A", null, start: Today.AddDays(30), lead: 0)));

        var (adminB, _, _) = await IdentityKit.NewTenantAsync(f);
        Assert.DoesNotContain(await adminB.OkAsync(adminB.GetAsync<List<TaskTemplateListItem>>($"{T}?includeInactive=true")), t => t.Id == tpl.Template.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await adminB.GetAsync<TaskTemplateDetail>($"{T}/{tpl.Template.Id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await adminB.PostAsync<ApplyTemplateResult>($"{T}/{tpl.Template.Id}/apply", new { projectId = project.Id, startDate = "2027-01-01" })).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await adminB.GetAsync<TaskRecurrenceDetail>($"{R}/{rule.Rule.Id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await adminB.PostAsync<TaskRecurrenceRunResult>($"{R}/{rule.Rule.Id}/run", new { })).Status);
        Assert.DoesNotContain(await adminB.OkAsync(adminB.GetAsync<List<TaskRecurrenceDto>>(R)), r => r.Id == rule.Rule.Id);
        // tenant B cannot point its own rule at tenant A's template
        Assert.Equal(HttpStatusCode.NotFound, (await adminB.PostAsync<TaskRecurrenceDetail>(R, Rule(project.Id, tpl.Template.Id, "Lấn", null))).Status);

        // ---- Report Studio sources: tasks of A and B with a status change, a completion and a violated dependency in A
        var a1 = await admin.OkAsync(admin.PostAsync<TaskDetail>("/api/work/tasks", Task(project.Id, "Đào móng", start: "2026-02-02", due: "2026-02-04")));
        var a2 = await admin.OkAsync(admin.PostAsync<TaskDetail>("/api/work/tasks", Task(project.Id, "Đổ bê tông", start: "2026-02-05", due: "2026-02-06")));
        var b1 = await admin.OkAsync(admin.PostAsync<TaskDetail>("/api/work/tasks", Task(other.Id, "Việc dự án khác")));
        await admin.OkAsync(admin.PostAsync<GanttView>("/api/work/gantt/dependencies", new
        {
            projectId = project.Id, predecessorTaskId = a1.Task.Id, successorTaskId = a2.Task.Id, dependencyType = "FS", lagDays = 0, shifts = Array.Empty<object>(),
        }));
        var started = await admin.OkAsync(admin.PostAsync<TaskDetail>($"/api/work/tasks/{a1.Task.Id}/status", new { statusCode = "IN_PROGRESS", rowVersion = a1.Task.RowVersion }));
        await admin.OkAsync(admin.PostAsync<TaskDetail>($"/api/work/tasks/{a1.Task.Id}/status", new { statusCode = "DONE", rowVersion = started.Task.RowVersion }));
        using var db = f.OpenDb();
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM rpt.vw_TaskDependency WHERE SuccessorNo = @TaskNo AND IsViolated = 1", new { a2.Task.TaskNo }));
        // the successor's planned start moves before the predecessor's finish (set directly: the Gantt API refuses it)
        await db.ExecuteAsync("UPDATE prj.ProjectTask SET StartDate = '2026-02-03' WHERE Id = @Id", new { a2.Task.Id });
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM rpt.vw_TaskDependency WHERE SuccessorNo = @TaskNo AND IsViolated = 1", new { a2.Task.TaskNo }));

        // permission: report designer without prj.task.view → 403 on the task sources; with it (scoped to project A) → rows of A only
        var plain = await UserWithAsync(admin, "TENANT", null, Conbase.Domain.Permissions.Report.Manage);
        foreach (var src in new[] { "TASK", "TASK_FLOW", "TASK_DEPENDENCY" })
            Assert.Equal(HttpStatusCode.Forbidden, (await plain.PostAsync<QueryResult>("/api/analytics/query", new { sourceCode = src, query = new { columns = new[] { new { field = "projectCode" } } } })).Status);
        var scoped = await UserWithAsync(admin, "PROJECT", project.Id, Conbase.Domain.Permissions.Report.Manage, Conbase.Domain.Permissions.WorkTask.View);
        var flow = await scoped.OkAsync(scoped.PostAsync<QueryResult>("/api/analytics/query", new
        {
            sourceCode = "TASK_FLOW", query = new { columns = new object[] { new { field = "projectCode" }, new { field = "taskNo" }, new { field = "isCompletion" }, new { field = "toStatusName" } }, limit = 1000 },
        }));
        Assert.All(flow.Rows, r => Assert.Equal(project.ProjectCode, r[0]?.ToString()));
        Assert.Equal(4, flow.Rows.Count(r => r[1]?.ToString() is { } no && (no == a1.Task.TaskNo || no == a2.Task.TaskNo)));
        Assert.Single(flow.Rows, r => r[1]?.ToString() == a1.Task.TaskNo && r[2]?.ToString() is "True" or "true");
        var all = await admin.OkAsync(admin.PostAsync<QueryResult>("/api/analytics/query", new
        {
            sourceCode = "TASK", query = new { columns = new object[] { new { field = "taskNo" } }, filters = new[] { new { field = "taskNo", op = "EQ", value = b1.Task.TaskNo } } },
        }));
        Assert.Single(all.Rows);
        var scopedTask = await scoped.OkAsync(scoped.PostAsync<QueryResult>("/api/analytics/query", new
        {
            sourceCode = "TASK", query = new { columns = new object[] { new { field = "taskNo" } }, filters = new[] { new { field = "taskNo", op = "EQ", value = b1.Task.TaskNo } } },
        }));
        Assert.Empty(scopedTask.Rows);
        var deps = await scoped.OkAsync(scoped.PostAsync<QueryResult>("/api/analytics/query", new
        {
            sourceCode = "TASK_DEPENDENCY", query = new { columns = new object[] { new { field = "successorNo" }, new { field = "isViolated" } } },
        }));
        Assert.Contains(deps.Rows, r => r[0]?.ToString() == a2.Task.TaskNo);
        // tenant B's admin sees none of A's task rows
        var bRows = await adminB.OkAsync(adminB.PostAsync<QueryResult>("/api/analytics/query", new
        {
            sourceCode = "TASK_FLOW", query = new { columns = new object[] { new { field = "taskNo" } }, filters = new[] { new { field = "taskNo", op = "EQ", value = a1.Task.TaskNo } } },
        }));
        Assert.Empty(bRows.Rows);

        // ---- dashboard templates: every widget is available, and WORK_OVERVIEW run on project A matches the tasks
        const string Dash = "/api/studio/dashboards";
        var templates = await admin.OkAsync(admin.GetAsync<List<DashboardTemplateDto>>($"{Dash}/templates"));
        foreach (var code in new[] { "WORK_OVERVIEW", "WORK_TEAM", "WORK_SCHEDULE" })
            Assert.All(Assert.Single(templates, t => t.Code == code).Widgets, x => Assert.True(x.Available, code + ": " + x.Reason));
        var made = await admin.OkAsync(admin.PostAsync<DashboardFromTemplateResult>($"{Dash}/from-template",
            new { templateCode = "WORK_OVERVIEW", dashboardName = "Công việc " + TestData.Unique("D") }));
        Assert.Empty(made.Omitted);
        var run = await admin.OkAsync(admin.PostAsync<StudioDashboardRun>($"{Dash}/{made.Dashboard.Id}/run",
            new { filters = new Dictionary<string, object> { ["PROJECT"] = new { values = new[] { project.ProjectCode } } } }));
        Assert.All(run.Widgets, x => Assert.True(x.Error is null, x.Id + ": " + x.Error));
        var expected = await db.QuerySingleAsync<(int Open, int Overdue, int Done)>("""
            SELECT SUM(CASE WHEN Status IN (N'TODO', N'IN_PROGRESS') THEN 1 ELSE 0 END),
                   SUM(CASE WHEN Status IN (N'TODO', N'IN_PROGRESS') AND DueDate < CAST(DATEADD(HOUR, 7, SYSUTCDATETIME()) AS date) THEN 1 ELSE 0 END),
                   SUM(CASE WHEN Status = N'DONE' THEN 1 ELSE 0 END)
            FROM prj.ProjectTask WHERE ProjectId = @Id AND IsDeleted = 0
            """, new { project.Id });
        var kpi = run.Widgets.Single(x => x.Id == "kpi").Result!;
        object? K(string key) => SemanticLayerTests.Cell(kpi, kpi.Rows.Single(), key);
        Assert.Equal((decimal)expected.Open, K("TASK_OPEN"));
        Assert.Equal((decimal)expected.Overdue, K("TASK_OVERDUE"));
        Assert.Equal((decimal)expected.Done, K("TASK_DONE"));
        var age = run.Widgets.Single(x => x.Id == "overdue-age").Result!;
        Assert.Equal((decimal)expected.Overdue, age.Rows.Sum(r => (decimal)(SemanticLayerTests.Cell(age, r, "TASK_OVERDUE") ?? 0m)));
        var throughput = run.Widgets.Single(x => x.Id == "throughput").Result!;
        Assert.Equal(1m, throughput.Rows.Sum(r => (decimal)(SemanticLayerTests.Cell(throughput, r, "TASK_COMPLETIONS") ?? 0m)));
        await admin.OkAsync(admin.DeleteAsync<bool>($"{Dash}/{made.Dashboard.Id}"));
    }

    /// <summary>An internal user holding exactly these permissions at the given scope (TENANT or PROJECT).</summary>
    private async Task<ApiClient> UserWithAsync(ApiClient admin, string scope, long? projectId, params string[] permissions)
    {
        var role = await admin.OkAsync(admin.PostAsync<RoleDetail>("/api/admin/roles", new
        {
            roleCode = TestData.Unique("WT"), roleName = "Vai trò kiểm thử công việc", description = (string?)null, permissions,
        }));
        var user = await TestData.CreateUserAsync(f, admin, "wtu", []);
        await admin.OkAsync(admin.PostAsync<RoleAssignmentDto>($"/api/admin/users/{user.Id}/roles", new { roleId = role.Id, scopeType = scope, companyId = (long?)null, projectId }));
        return await f.LoginAsync(user.UserName, TestData.Password);
    }
}

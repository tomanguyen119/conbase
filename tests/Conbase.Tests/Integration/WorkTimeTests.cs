using System.Net;
using Conbase.Application.Work;
using Conbase.Application.Workflow;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;
using WfTask = Conbase.Application.Workflow.TaskListItem;

namespace Conbase.Tests.Integration;

/// <summary>
/// Work Management phase 3 (V086): calendar (scope, "my work", milestones, rescheduling only through the Gantt preview/apply), workload (estimates
/// spread over working days, capacity setting, HrOnline data joined in place, scope), timesheet (hour rules, week boundaries, four-eyes multi-step
/// approval through the workflow engine, lock after approval, reopen path, 409, notifications once, tenant isolation).
/// </summary>
[Collection("api")]
public class WorkTimeTests(ConbaseFactory f)
{
    private static object NewTask(long projectId, string title, string? start, string? due, long? assignee = null, decimal? hours = null, long? parent = null,
        bool milestone = false) => new
    {
        projectId, parentTaskId = parent, title, description = (string?)null, priority = "MEDIUM", assigneeUserId = assignee, wbsItemId = (long?)null,
        startDate = start, dueDate = due, estimatedHours = hours, reminderAt = (DateTime?)null, requiresApproval = false, isMilestone = milestone,
        rowVersion = (string?)null,
    };

    private static object Entry(long taskId, string day, decimal hours, string? note = null) => new { taskId, workDate = day, hours, note };

    private async Task<(ApiClient Admin, ApiClient Director, long ProjectId, long OtherProjectId)> SetupAsync()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var p = await Fin.ActiveProjectAsync(f, admin, director);
        var q = await Fin.ActiveProjectAsync(f, admin, director);
        return (admin, director, p.Id, q.Id);
    }

    private static async Task<TaskDetail> Create(ApiClient admin, object task) => await admin.OkAsync(admin.PostAsync<TaskDetail>("/api/work/tasks", task));

    [Fact]
    public void Role_templates_give_logging_to_engineers_and_reopening_only_to_administrators()
    {
        var t = Conbase.Infrastructure.Bootstrap.RoleTemplates.All.ToDictionary(x => x.Code, x => x.Includes);
        Assert.True(t["SITE_ENGINEER"](Conbase.Domain.Permissions.WorkTime.Log));
        Assert.True(t["PROJECT_MANAGER"](Conbase.Domain.Permissions.WorkTime.Log));
        Assert.True(t["PROJECT_MANAGER"](Conbase.Domain.Permissions.WorkTime.View));
        Assert.All(t, x => Assert.False(x.Value(Conbase.Domain.Permissions.WorkTime.Manage), x.Key));
        Assert.True(t["DIRECTOR"](Conbase.Domain.Permissions.WorkTime.View));
        Assert.False(t["DIRECTOR"](Conbase.Domain.Permissions.WorkTime.Log));
        Assert.Contains(Conbase.Domain.DocumentTypes.Timesheet, Conbase.Domain.DocumentTypes.All);
    }

    // ---- calendar ------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Calendar_shows_dated_tasks_in_scope_my_work_and_milestones_and_reschedules_only_through_the_gantt_apply()
    {
        var (admin, _, pid, other) = await SetupAsync();
        var engUser = await TestData.CreateUserAsync(f, admin, "wtc", [("SITE_ENGINEER", "PROJECT", pid)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);
        var a = await Create(admin, NewTask(pid, "Lắp cốp pha", "2026-02-02", "2026-02-06", engUser.Id, 24));
        var b = await Create(admin, NewTask(pid, "Tháng sau", "2026-03-02", "2026-03-04"));
        var c = await Create(admin, NewTask(pid, "Chỉ có hạn", null, "2026-02-10"));
        var m = await Create(admin, NewTask(pid, "Mốc nghiệm thu", null, "2026-02-20", milestone: true));
        await Create(admin, NewTask(pid, "Không ngày", null, null));
        var mineElsewhere = await Create(admin, NewTask(other, "Được giao ở dự án khác", "2026-02-03", "2026-02-04", engUser.Id));
        var hidden = await Create(admin, NewTask(other, "Không thấy", "2026-02-03", "2026-02-04"));
        using (var db = f.OpenDb())
            await db.ExecuteAsync("""
                INSERT prj.Milestone (TenantId, ProjectId, MilestoneName, MilestoneType, PlannedDate, Status)
                SELECT TenantId, Id, N'Bàn giao móng', N'HANDOVER', '2026-02-27', N'PLANNED' FROM prj.Project WHERE Id = @pid
                """, new { pid });

        var view = await eng.OkAsync(eng.GetAsync<CalendarView>($"/api/work/calendar?from=2026-02-01&to=2026-02-28&projectId={pid}"));
        Assert.Equal([a.Task.Id, c.Task.Id, m.Task.Id], view.Tasks.Select(t => t.Id).Order().ToArray());
        Assert.True(view.Tasks.Single(t => t.Id == m.Task.Id).IsMilestone);
        Assert.Equal("Bàn giao móng", Assert.Single(view.Milestones).MilestoneName);
        Assert.All(view.Tasks, t => Assert.False(t.CanReschedule)); // the engineer may look, not reschedule
        Assert.DoesNotContain(view.Tasks, t => t.Id == b.Task.Id);

        // "my work": tasks the engineer takes part in, on any project; a project outside scope is hidden
        var mine = await eng.OkAsync(eng.GetAsync<CalendarView>("/api/work/calendar?from=2026-02-01&to=2026-02-28&mine=true"));
        Assert.Equal([a.Task.Id, mineElsewhere.Task.Id], mine.Tasks.Select(t => t.Id).Order().ToArray());
        Assert.Empty(mine.Milestones);
        Assert.Equal(HttpStatusCode.NotFound, (await eng.GetAsync<CalendarView>($"/api/work/calendar?from=2026-02-01&to=2026-02-28&projectId={other}")).Status);
        var all = await eng.OkAsync(eng.GetAsync<CalendarView>("/api/work/calendar?from=2026-02-01&to=2026-02-28"));
        Assert.DoesNotContain(all.Tasks, t => t.Id == hidden.Task.Id);
        Assert.Contains(all.Tasks, t => t.Id == mineElsewhere.Task.Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await eng.GetAsync<CalendarView>("/api/work/calendar?from=2026-01-01&to=2026-12-31")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await eng.GetAsync<CalendarView>("/api/work/calendar?from=2026-02-10&to=2026-02-01")).Status);

        // the manager may reschedule: the calendar sends the Gantt preview (nothing saved) and then the Gantt apply
        var adminView = await admin.OkAsync(admin.GetAsync<CalendarView>($"/api/work/calendar?from=2026-02-01&to=2026-02-28&projectId={pid}"));
        var at = adminView.Tasks.Single(t => t.Id == a.Task.Id);
        Assert.True(at.CanReschedule);
        var preview = await admin.OkAsync(admin.PostAsync<GanttPreview>("/api/work/gantt/preview", new
        {
            projectId = pid, changes = new[] { new { taskId = at.Id, startDate = "2026-02-09", dueDate = "2026-02-13", rowVersion = at.RowVersion } },
        }));
        Assert.Equal(new DateOnly(2026, 2, 2), (await admin.OkAsync(admin.GetAsync<TaskDetail>($"/api/work/tasks/{a.Task.Id}"))).Task.StartDate);
        await admin.OkAsync(admin.PostAsync<GanttView>("/api/work/gantt/apply", new
        {
            projectId = pid, changes = preview.Changes.Select(x => new { taskId = x.TaskId, startDate = x.NewStart, dueDate = x.NewDue, rowVersion = x.RowVersion }),
        }));
        var moved = await admin.OkAsync(admin.GetAsync<CalendarView>($"/api/work/calendar?from=2026-02-01&to=2026-02-28&projectId={pid}"));
        Assert.Equal(new DateOnly(2026, 2, 9), moved.Tasks.Single(t => t.Id == a.Task.Id).StartDate);
        // the old row version is now stale: 409
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync<GanttView>("/api/work/gantt/apply", new
        {
            projectId = pid, changes = new[] { new { taskId = at.Id, startDate = "2026-02-16", dueDate = "2026-02-20", rowVersion = at.RowVersion } },
        })).Status);

        // another tenant sees nothing of it
        var (adminB, _, _) = await IdentityKit.NewTenantAsync(f);
        Assert.Equal(HttpStatusCode.NotFound, (await adminB.GetAsync<CalendarView>($"/api/work/calendar?from=2026-02-01&to=2026-02-28&projectId={pid}")).Status);
        Assert.Empty((await adminB.OkAsync(adminB.GetAsync<CalendarView>("/api/work/calendar?from=2026-02-01&to=2026-02-28"))).Tasks);
    }

    // ---- workload ------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Workload_spreads_estimates_over_working_days_against_the_capacity_setting_with_hr_data_joined_in_place()
    {
        var (admin, _, pid, other) = await SetupAsync();
        var engUser = await TestData.CreateUserAsync(f, admin, "wtw", [("SITE_ENGINEER", "PROJECT", pid)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);

        // capacity: tenant setting (prj.task.config), optimistic concurrency, validated
        var cap0 = await admin.OkAsync(admin.GetAsync<CapacitySettingsDto>("/api/work/capacity"));
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PutAsync<CapacitySettingsDto>("/api/work/capacity", new { hoursPerDay = 8m, workingDays = new[] { 1, 2, 3, 4, 5 }, rowVersion = cap0.RowVersion })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync<CapacitySettingsDto>("/api/work/capacity", new { hoursPerDay = 8.1m, workingDays = new[] { 1 }, rowVersion = cap0.RowVersion })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync<CapacitySettingsDto>("/api/work/capacity", new { hoursPerDay = 8m, workingDays = Array.Empty<int>(), rowVersion = cap0.RowVersion })).Status);
        var cap = await admin.OkAsync(admin.PutAsync<CapacitySettingsDto>("/api/work/capacity", new { hoursPerDay = 8m, workingDays = new[] { 5, 4, 3, 2, 1 }, rowVersion = cap0.RowVersion }));
        Assert.True(cap.Configured);
        Assert.Equal([1, 2, 3, 4, 5], cap.WorkingDays);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsync<CapacitySettingsDto>("/api/work/capacity", new { hoursPerDay = 7m, workingDays = new[] { 1 }, rowVersion = cap0.RowVersion })).Status);

        // Mon 5 – Fri 9 Jan: 40 h → 8 h/day; Thu 8 – Fri 9: 16 h → 8 h/day more → Thu and Fri overloaded
        await Create(admin, NewTask(pid, "Cốt thép dầm", "2026-01-05", "2026-01-09", engUser.Id, 40));
        await Create(admin, NewTask(pid, "Kiểm tra cốt thép", "2026-01-08", "2026-01-09", engUser.Id, 16));
        await Create(admin, NewTask(pid, "Chưa ước tính", "2026-01-06", "2026-01-06", engUser.Id));
        var parent = await Create(admin, NewTask(pid, "Việc cha", "2026-01-05", "2026-01-09", engUser.Id, 100));
        await Create(admin, NewTask(pid, "Việc con", "2026-01-05", "2026-01-05", engUser.Id, 2, parent.Task.Id));
        await Create(admin, NewTask(other, "Dự án khác", "2026-01-05", "2026-01-05", engUser.Id, 8));

        WorkloadPerson Person(WorkloadView v) => v.People.Single(p => p.UserId == engUser.Id);
        var days = await eng.OkAsync(eng.GetAsync<WorkloadView>($"/api/work/workload?from=2026-01-05&to=2026-01-11&granularity=day&projectId={pid}"));
        var me = Person(days);
        Assert.Equal([10m, 8m, 8m, 16m, 16m, 0m, 0m], me.Cells.Select(c => c.LoadHours).ToArray()); // the parent's 100 h are not counted twice
        Assert.Equal([8m, 8m, 8m, 8m, 8m, 0m, 0m], me.Cells.Select(c => c.CapacityHours).ToArray());
        Assert.Equal([true, false, false, true, true, false, false], me.Cells.Select(c => c.Overloaded).ToArray());
        Assert.Equal((4, 1, 3), (me.TaskCount, me.UnestimatedTasks, me.OverloadedPeriods));

        // the engineer's scope is project P only: the other project's 8 h are invisible to them, counted for the administrator
        var mineAll = Person(await eng.OkAsync(eng.GetAsync<WorkloadView>("/api/work/workload?from=2026-01-05&to=2026-01-11&granularity=week")));
        Assert.Equal(58m, mineAll.TotalLoad);
        var adminWeek = Person(await admin.OkAsync(admin.GetAsync<WorkloadView>("/api/work/workload?from=2026-01-05&to=2026-01-11&granularity=week")));
        Assert.Equal((66m, 40m, true), (adminWeek.TotalLoad, adminWeek.TotalCapacity, Assert.Single(adminWeek.Cells).Overloaded));
        Assert.Equal(HttpStatusCode.NotFound, (await eng.GetAsync<WorkloadView>($"/api/work/workload?from=2026-01-05&to=2026-01-11&projectId={other}")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await eng.GetAsync<WorkloadView>("/api/work/workload?from=2026-01-01&to=2026-12-31&granularity=day")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await eng.GetAsync<WorkloadView>("/api/work/workload?from=2026-01-01&to=2026-01-31&granularity=month")).Status);

        // HrOnline mirror joined in place: code, title and the termination date (capacity stops after it); nothing is copied
        using (var db = f.OpenDb())
            await db.ExecuteAsync("""
                INSERT core.HrEmployee (TenantId, EmployeeRef, EmployeeCode, FullName, JobTitle, Status, TerminationDate, UserId)
                SELECT TenantId, @ref, N'NV-0042', FullName, N'Kỹ sư kết cấu', N'TERMINATED', '2026-01-07', Id FROM core.AppUser WHERE Id = @id
                """, new { id = engUser.Id, @ref = TestData.Unique("HR") });
        var hr = Person(await eng.OkAsync(eng.GetAsync<WorkloadView>($"/api/work/workload?from=2026-01-05&to=2026-01-11&granularity=day&projectId={pid}")));
        Assert.Equal(("NV-0042", "Kỹ sư kết cấu", "TERMINATED"), (hr.EmployeeCode, hr.JobTitle, hr.HrStatus));
        Assert.Equal([8m, 8m, 8m, 0m, 0m, 0m, 0m], hr.Cells.Select(c => c.CapacityHours).ToArray());
        var (adminB, _, _) = await IdentityKit.NewTenantAsync(f);
        Assert.Empty((await adminB.OkAsync(adminB.GetAsync<WorkloadView>("/api/work/workload?from=2026-01-05&to=2026-01-11"))).People);
        Assert.False((await adminB.OkAsync(adminB.GetAsync<CapacitySettingsDto>("/api/work/capacity"))).Configured);
    }

    // ---- timesheet -----------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Entries_follow_the_hour_rules_week_boundaries_task_access_and_row_versions()
    {
        var (admin, _, pid, other) = await SetupAsync();
        var engUser = await TestData.CreateUserAsync(f, admin, "wte", [("SITE_ENGINEER", "PROJECT", pid)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);
        var mine = await Create(admin, NewTask(pid, "Đổ bê tông sàn", "2026-01-05", "2026-01-16", engUser.Id));
        var notMine = await Create(admin, NewTask(pid, "Việc của người khác", "2026-01-05", "2026-01-16"));
        var watched = await Create(admin, NewTask(pid, "Chỉ theo dõi", "2026-01-05", "2026-01-16"));
        await admin.OkAsync(admin.PostAsync<TaskDetail>($"/api/work/tasks/{watched.Task.Id}/members", new { userId = engUser.Id, memberRole = "WATCHER" }));
        var collab = await Create(admin, NewTask(pid, "Phối hợp", "2026-01-05", "2026-01-16"));
        await admin.OkAsync(admin.PostAsync<TaskDetail>($"/api/work/tasks/{collab.Task.Id}/members", new { userId = engUser.Id, memberRole = "COLLABORATOR" }));
        var hidden = await Create(admin, NewTask(other, "Ngoài phạm vi", "2026-01-05", "2026-01-16"));
        var cancelled = await Create(admin, NewTask(pid, "Sẽ hủy", "2026-01-05", "2026-01-16", engUser.Id));
        await admin.OkAsync(admin.PostAsync<TaskDetail>($"/api/work/tasks/{cancelled.Task.Id}/status", new { statusCode = "CANCELLED", rowVersion = cancelled.Task.RowVersion }));

        var picker = await eng.OkAsync(eng.GetAsync<List<LoggableTask>>("/api/work/time/tasks?search=" + Uri.EscapeDataString("")));
        Assert.Contains(picker, t => t.Id == mine.Task.Id);
        Assert.Contains(picker, t => t.Id == collab.Task.Id);
        Assert.DoesNotContain(picker, t => t.Id == watched.Task.Id || t.Id == notMine.Task.Id || t.Id == cancelled.Task.Id);

        const string url = "/api/work/time/entries";
        foreach (var bad in new[] { 0m, 0.1m, 1.3m, 24.25m })
            Assert.Equal(HttpStatusCode.BadRequest, (await eng.PostAsync<TimesheetView>(url, Entry(mine.Task.Id, "2026-01-05", bad))).Status);
        var future = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(3)).ToString("yyyy-MM-dd");
        Assert.Equal(HttpStatusCode.BadRequest, (await eng.PostAsync<TimesheetView>(url, Entry(mine.Task.Id, future, 1))).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<TimesheetView>(url, Entry(notMine.Task.Id, "2026-01-05", 1))).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<TimesheetView>(url, Entry(watched.Task.Id, "2026-01-05", 1))).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await eng.PostAsync<TimesheetView>(url, Entry(hidden.Task.Id, "2026-01-05", 1))).Status);
        Assert.Equal("TASK_CANCELLED", (await eng.PostAsync<TimesheetView>(url, Entry(cancelled.Task.Id, "2026-01-05", 1))).Error!.Code);

        // Sunday 11 Jan belongs to the week of Monday 5 Jan; Monday 12 Jan starts a new sheet
        var w1 = await eng.OkAsync(eng.PostAsync<TimesheetView>(url, Entry(mine.Task.Id, "2026-01-11", 2.5m, "Làm thêm chủ nhật")));
        Assert.Equal((new DateOnly(2026, 1, 5), new DateOnly(2026, 1, 11), 2.5m), (w1.WeekStart, w1.WeekEnd, w1.Total));
        w1 = await eng.OkAsync(eng.PostAsync<TimesheetView>(url, Entry(collab.Task.Id, "2026-01-05", 8)));
        w1 = await eng.OkAsync(eng.PostAsync<TimesheetView>(url, Entry(mine.Task.Id, "2026-01-05", 7.75m)));
        Assert.Equal((18.25m, 15.75m), (w1.Total, w1.DayTotals[0]));
        Assert.Equal(2, w1.Rows.Count);
        var w2 = await eng.OkAsync(eng.PostAsync<TimesheetView>(url, Entry(mine.Task.Id, "2026-01-12", 4)));
        Assert.Equal(new DateOnly(2026, 1, 12), w2.WeekStart);
        Assert.NotEqual(w1.Sheet!.Id, w2.Sheet!.Id);

        // one entry per task and day; at most 24 h a day over every sheet
        Assert.Equal("ENTRY_EXISTS", (await eng.PostAsync<TimesheetView>(url, Entry(mine.Task.Id, "2026-01-05", 1))).Error!.Code);
        Assert.Equal("DAY_OVER_24", (await eng.PostAsync<TimesheetView>(url, Entry(collab.Task.Id, "2026-01-12", 20.25m))).Error!.Code);
        var e = w1.Rows.Single(r => r.TaskId == mine.Task.Id).Entries.Single(x => x.WorkDate == new DateOnly(2026, 1, 5));
        Assert.Equal("DAY_OVER_24", (await eng.PutAsync<TimesheetView>($"{url}/{e.Id}", new { hours = 16.25m, note = (string?)null, rowVersion = e.RowVersion })).Error!.Code);
        var upd = await eng.OkAsync(eng.PutAsync<TimesheetView>($"{url}/{e.Id}", new { hours = 16m, note = "Đổ liên tục", rowVersion = e.RowVersion }));
        Assert.Equal(26.5m, upd.Total);
        Assert.Equal(HttpStatusCode.Conflict, (await eng.PutAsync<TimesheetView>($"{url}/{e.Id}", new { hours = 6m, note = (string?)null, rowVersion = e.RowVersion })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await eng.PutAsync<TimesheetView>($"{url}/{e.Id}", new { hours = 6m, note = (string?)null, rowVersion = (string?)null })).Status);
        // someone else's entry does not exist for me
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsync<TimesheetView>($"{url}/{e.Id}", new { hours = 1m, note = (string?)null, rowVersion = e.RowVersion })).Status);
        var sunday = upd.Rows.Single(r => r.TaskId == mine.Task.Id).Entries.Single(x => x.WorkDate == new DateOnly(2026, 1, 11));
        var del = await eng.OkAsync(eng.DeleteAsync<TimesheetView>($"{url}/{sunday.Id}?rowVersion={Uri.EscapeDataString(sunday.RowVersion)}"));
        Assert.Equal(24m, del.Total);
        Assert.Equal(HttpStatusCode.NotFound, (await eng.DeleteAsync<TimesheetView>($"{url}/{sunday.Id}?rowVersion={Uri.EscapeDataString(sunday.RowVersion)}")).Status);

        var week = await eng.OkAsync(eng.GetAsync<TimesheetView>("/api/work/time/week?week=2026-01-08"));
        Assert.Equal((w1.Sheet.Id, 24m, 40m), (week.Sheet!.Id, week.Total, week.WeekCapacity));
        using var db = f.OpenDb();
        Assert.True(await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AuditLog WHERE EntityName = N'prj.TimeEntry' AND EntityId = @Id", new { e.Id }) >= 2);
        Assert.Equal(24m, await db.ExecuteScalarAsync<decimal>("SELECT TotalHours FROM prj.Timesheet WHERE Id = @Id", new { w1.Sheet.Id }));
    }

    [Fact]
    public async Task Weekly_sheet_goes_through_a_multi_level_chain_is_locked_once_approved_and_reopened_only_by_someone_else()
    {
        var (admin, director, pid, other) = await SetupAsync();
        // org: Khối (head H2) ⊃ Phòng (head H1) ∋ engineer
        var block = await admin.OkAsync(admin.PostAsync<Conbase.Application.Admin.DepartmentDto>("/api/admin/departments",
            new { departmentCode = TestData.Unique("KT"), departmentName = "Khối thi công", status = "ACTIVE" }));
        var dept = await admin.OkAsync(admin.PostAsync<Conbase.Application.Admin.DepartmentDto>("/api/admin/departments",
            new { departmentCode = TestData.Unique("DT"), departmentName = "Đội thi công 1", parentDepartmentId = block.Id, status = "ACTIVE" }));
        var engUser = await TestData.CreateUserAsync(f, admin, "wts", [("SITE_ENGINEER", "PROJECT", pid)]);
        var h1User = await TestData.CreateUserAsync(f, admin, "wth1", [("SITE_ENGINEER", "PROJECT", pid)]);
        var h2User = await TestData.CreateUserAsync(f, admin, "wth2", [("VIEWER", "PROJECT", pid)]);
        var outsiderUser = await TestData.CreateUserAsync(f, admin, "wto", [("SITE_ENGINEER", "PROJECT", pid)]);
        using (var db = f.OpenDb())
        {
            await db.ExecuteAsync("UPDATE core.Department SET HeadUserId = @h WHERE Id = @d", new { h = h2User.Id, d = block.Id });
            await db.ExecuteAsync("UPDATE core.Department SET HeadUserId = @h WHERE Id = @d", new { h = h1User.Id, d = dept.Id });
            await db.ExecuteAsync("UPDATE core.AppUser SET DepartmentId = @d WHERE Id IN @ids", new { d = dept.Id, ids = new[] { engUser.Id, h1User.Id } });
        }
        // the chain for this project's sheets: line manager, then the head of the parent department
        await admin.OkAsync(admin.PostAsync<DefinitionDto>("/api/workflow/definitions", new
        {
            workflowCode = TestData.Unique("TS"), workflowName = "Bảng giờ công – 2 cấp", documentType = "TIMESHEET", projectId = pid, priority = 0, isActive = true,
            steps = new object[]
            {
                new { stepNo = 1, stepName = "Quản lý trực tiếp", approvalMode = "ANY", approverType = "REQUESTER_MANAGER", slaHours = 24, allowDelegate = true },
                new { stepNo = 2, stepName = "Trưởng khối", approvalMode = "ANY", approverType = "PARENT_DEPARTMENT_HEAD", slaHours = 24, allowDelegate = true },
            },
        }));
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);
        var h1 = await f.LoginAsync(h1User.UserName, TestData.Password);
        var h2 = await f.LoginAsync(h2User.UserName, TestData.Password);
        var outsider = await f.LoginAsync(outsiderUser.UserName, TestData.Password);
        var task = await Create(admin, NewTask(pid, "Lắp dựng giàn giáo", "2026-01-19", "2026-01-30", engUser.Id));
        var view = await eng.OkAsync(eng.PostAsync<TimesheetView>("/api/work/time/entries", Entry(task.Task.Id, "2026-01-19", 8)));
        var stale = view.Sheet!.RowVersion;
        view = await eng.OkAsync(eng.PostAsync<TimesheetView>("/api/work/time/entries", Entry(task.Task.Id, "2026-01-20", 6.5m)));
        var sheetId = view.Sheet!.Id;
        Assert.True(view.Can.Submit);

        // submit: a stale view is refused, nothing starts
        Assert.Equal(HttpStatusCode.Conflict, (await eng.PostAsync<TimesheetView>($"/api/work/time/sheets/{sheetId}/submit", new { rowVersion = stale, note = (string?)null })).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await h1.PostAsync<TimesheetView>($"/api/work/time/sheets/{sheetId}/submit", new { rowVersion = view.Sheet.RowVersion, note = (string?)null })).Status);
        var sent = await eng.OkAsync(eng.PostAsync<TimesheetView>($"/api/work/time/sheets/{sheetId}/submit", new { rowVersion = view.Sheet.RowVersion, note = "Tuần 4" }));
        Assert.Equal("SUBMITTED", sent.Sheet!.Status);
        var instanceId = sent.Sheet.WorkflowInstanceId!.Value;
        Assert.True(sent.Can.Withdraw);
        Assert.False(sent.Can.Edit);
        var entry = sent.Rows[0].Entries[0];
        Assert.Equal("TIMESHEET_SUBMITTED", (await eng.PutAsync<TimesheetView>($"/api/work/time/entries/{entry.Id}", new { hours = 1m, note = (string?)null, rowVersion = entry.RowVersion })).Error!.Code);
        Assert.Equal("TIMESHEET_SUBMITTED", (await eng.PostAsync<TimesheetView>("/api/work/time/entries", Entry(task.Task.Id, "2026-01-21", 1))).Error!.Code);

        // four-eyes: the owner has no approval task; approvers see the sheet, a colleague does not
        async Task<List<WfTask>> Inbox(ApiClient api) => (await api.OkAsync(api.GetAsync<PagedResult<WfTask>>("/api/workflow/tasks?pageSize=200"))).Items.ToList();
        Assert.DoesNotContain(await Inbox(eng), t => t.InstanceId == instanceId);
        Assert.DoesNotContain(await Inbox(h2), t => t.InstanceId == instanceId);
        Assert.Equal(14.5m, (await h1.OkAsync(h1.GetAsync<TimesheetView>($"/api/work/time/sheets/{sheetId}"))).Total);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync<TimesheetView>($"/api/work/time/sheets/{sheetId}")).Status);
        Assert.Equal(HttpStatusCode.OK, (await eng.GetAsync<InstanceDetail>($"/api/workflow/documents/TIMESHEET/{sheetId}")).Status);

        await Commercial.ApproveAsync(h1, instanceId);
        Assert.Equal("SUBMITTED", (await eng.OkAsync(eng.GetAsync<TimesheetView>($"/api/work/time/sheets/{sheetId}"))).Sheet!.Status);
        await Commercial.ApproveAsync(h2, instanceId);
        var approved = await eng.OkAsync(eng.GetAsync<TimesheetView>($"/api/work/time/sheets/{sheetId}"));
        Assert.Equal(("APPROVED", h2User.Id), (approved.Sheet!.Status, (await QuerySheet(sheetId)).DecidedBy));
        Assert.False(approved.Can.Edit || approved.Can.Submit || approved.Can.Withdraw || approved.Can.Reopen);

        // locked: no change of any kind for the week
        entry = approved.Rows[0].Entries[0];
        Assert.Equal("TIMESHEET_LOCKED", (await eng.PutAsync<TimesheetView>($"/api/work/time/entries/{entry.Id}", new { hours = 1m, note = (string?)null, rowVersion = entry.RowVersion })).Error!.Code);
        Assert.Equal("TIMESHEET_LOCKED", (await eng.DeleteAsync<TimesheetView>($"/api/work/time/entries/{entry.Id}?rowVersion={Uri.EscapeDataString(entry.RowVersion)}")).Error!.Code);
        Assert.Equal("TIMESHEET_LOCKED", (await eng.PostAsync<TimesheetView>("/api/work/time/entries", Entry(task.Task.Id, "2026-01-22", 1))).Error!.Code);

        // notifications: exactly once each
        using (var db = f.OpenDb())
        {
            Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.Notification WHERE UserId = @u AND EntityName = N'TIMESHEET' AND EntityId = @sheetId AND Title LIKE N'Đã phê duyệt%'",
                new { u = engUser.Id, sheetId }));
            Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.Notification WHERE UserId = @u AND EntityName = N'wf.WorkflowInstance' AND EntityId = @instanceId",
                new { u = h1User.Id, instanceId }));
            Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.Notification WHERE UserId = @u AND EntityName = N'wf.WorkflowInstance' AND EntityId = @instanceId",
                new { u = h2User.Id, instanceId }));
        }

        // reopen: never by the owner nor without prj.time.manage; reason and row version required; notifies the owner once
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<TimesheetView>($"/api/work/time/sheets/{sheetId}/reopen", new { rowVersion = approved.Sheet.RowVersion, reason = "Sai giờ" })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await h1.PostAsync<TimesheetView>($"/api/work/time/sheets/{sheetId}/reopen", new { rowVersion = approved.Sheet.RowVersion, reason = "Sai giờ" })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<TimesheetView>($"/api/work/time/sheets/{sheetId}/reopen", new { rowVersion = approved.Sheet.RowVersion, reason = "" })).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync<TimesheetView>($"/api/work/time/sheets/{sheetId}/reopen", new { rowVersion = sent.Sheet.RowVersion, reason = "Sai giờ ngày 20" })).Status);
        var adminSeen = await admin.OkAsync(admin.GetAsync<TimesheetView>($"/api/work/time/sheets/{sheetId}"));
        Assert.True(adminSeen.Can.Reopen);
        var reopened = await admin.OkAsync(admin.PostAsync<TimesheetView>($"/api/work/time/sheets/{sheetId}/reopen", new { rowVersion = approved.Sheet.RowVersion, reason = "Sai giờ ngày 20" }));
        Assert.Equal(("DRAFT", 1, "Sai giờ ngày 20"), (reopened.Sheet!.Status, reopened.Sheet.ReopenCount, reopened.Sheet.ReopenReason));
        Assert.Equal("TIMESHEET_NOT_APPROVED", (await admin.PostAsync<TimesheetView>($"/api/work/time/sheets/{sheetId}/reopen", new { rowVersion = reopened.Sheet.RowVersion, reason = "Lần nữa" })).Error!.Code);
        var all = await admin.OkAsync(admin.GetAsync<PagedResult<TimesheetListItem>>("/api/work/time/sheets?box=all&pageSize=200"));
        Assert.Contains(all.Items, s => s.Id == sheetId && s.ReopenCount == 1);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.GetAsync<PagedResult<TimesheetListItem>>("/api/work/time/sheets?box=all")).Status);
        Assert.Contains((await eng.OkAsync(eng.GetAsync<PagedResult<TimesheetListItem>>("/api/work/time/sheets"))).Items, s => s.Id == sheetId);

        // the owner corrects and resubmits; a rejection makes it editable again; withdrawing brings it back to draft
        var mine = await eng.OkAsync(eng.GetAsync<TimesheetView>($"/api/work/time/sheets/{sheetId}"));
        entry = mine.Rows[0].Entries.Single(x => x.WorkDate == new DateOnly(2026, 1, 20));
        mine = await eng.OkAsync(eng.PutAsync<TimesheetView>($"/api/work/time/entries/{entry.Id}", new { hours = 7m, note = "Đã sửa", rowVersion = entry.RowVersion }));
        var again = await eng.OkAsync(eng.PostAsync<TimesheetView>($"/api/work/time/sheets/{sheetId}/submit", new { rowVersion = mine.Sheet!.RowVersion, note = (string?)null }));
        var instance2 = again.Sheet!.WorkflowInstanceId!.Value;
        Assert.NotEqual(instanceId, instance2);
        var rejectTask = (await Inbox(h1)).Single(t => t.InstanceId == instance2);
        Assert.Equal(HttpStatusCode.BadRequest, (await h1.PostAsync<InstanceDetail>($"/api/workflow/tasks/{rejectTask.TaskId}/act", new { action = "REJECT", comment = "" })).Status);
        await h1.OkAsync(h1.PostAsync<InstanceDetail>($"/api/workflow/tasks/{rejectTask.TaskId}/act", new { action = "REJECT", comment = "Thiếu ghi chú ngày 19" }));
        var rejected = await eng.OkAsync(eng.GetAsync<TimesheetView>($"/api/work/time/sheets/{sheetId}"));
        Assert.Equal("REJECTED", rejected.Sheet!.Status);
        Assert.True(rejected.Can.Edit && rejected.Can.Submit);
        var third = await eng.OkAsync(eng.PostAsync<TimesheetView>($"/api/work/time/sheets/{sheetId}/submit", new { rowVersion = rejected.Sheet.RowVersion, note = (string?)null }));
        Assert.Equal(HttpStatusCode.Forbidden, (await h1.PostAsync<bool>($"/api/workflow/instances/{third.Sheet!.WorkflowInstanceId}/cancel", new { comment = "x" })).Status);
        await eng.OkAsync(eng.PostAsync<bool>($"/api/workflow/instances/{third.Sheet.WorkflowInstanceId}/cancel", new { comment = "Rút lại để bổ sung" }));
        Assert.Equal("DRAFT", (await eng.OkAsync(eng.GetAsync<TimesheetView>($"/api/work/time/sheets/{sheetId}"))).Sheet!.Status);

        using (var db = f.OpenDb())
        {
            Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.Notification WHERE UserId = @u AND EntityName = N'prj.Timesheet' AND EntityId = @sheetId",
                new { u = engUser.Id, sheetId }));
            var actions = (await db.QueryAsync<string>("SELECT Action FROM core.AuditLog WHERE EntityName = N'prj.Timesheet' AND EntityId = @sheetId", new { sheetId })).ToList();
            Assert.Contains("SUBMIT", actions);
            Assert.Contains("APPROVE", actions);
            Assert.Contains("REOPEN", actions);
            Assert.Contains("REJECT", actions);
            Assert.Contains("WORKFLOW_CANCELLED", actions);
        }

        // nobody reopens their own approved week: the administrator's sheet on another project goes through the default chain (Ban lãnh đạo)
        var adminTask = await Create(admin, NewTask(other, "Họp điều phối", "2026-01-19", "2026-01-23", (await admin.OkAsync(admin.GetAsync<Conbase.Application.Auth.MeResponse>("/api/auth/me"))).UserId));
        var adminSheet = await admin.OkAsync(admin.PostAsync<TimesheetView>("/api/work/time/entries", Entry(adminTask.Task.Id, "2026-01-19", 2)));
        var adminSent = await admin.OkAsync(admin.PostAsync<TimesheetView>($"/api/work/time/sheets/{adminSheet.Sheet!.Id}/submit", new { rowVersion = adminSheet.Sheet.RowVersion, note = (string?)null }));
        await Commercial.ApproveAsync(director, adminSent.Sheet!.WorkflowInstanceId!.Value);
        var adminApproved = await admin.OkAsync(admin.GetAsync<TimesheetView>($"/api/work/time/sheets/{adminSheet.Sheet.Id}"));
        Assert.Equal("APPROVED", adminApproved.Sheet!.Status);
        Assert.False(adminApproved.Can.Reopen);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsync<TimesheetView>($"/api/work/time/sheets/{adminSheet.Sheet.Id}/reopen",
            new { rowVersion = adminApproved.Sheet.RowVersion, reason = "Tự mở lại" })).Status);

        // another tenant cannot see or touch any of it
        var (adminB, _, _) = await IdentityKit.NewTenantAsync(f);
        Assert.Equal(HttpStatusCode.NotFound, (await adminB.GetAsync<TimesheetView>($"/api/work/time/sheets/{sheetId}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await adminB.PostAsync<TimesheetView>($"/api/work/time/sheets/{adminSheet.Sheet.Id}/reopen",
            new { rowVersion = adminApproved.Sheet.RowVersion, reason = "Tenant khác" })).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await adminB.PostAsync<TimesheetView>("/api/work/time/entries", Entry(task.Task.Id, "2026-01-21", 1))).Status);
        Assert.Empty((await adminB.OkAsync(adminB.GetAsync<PagedResult<TimesheetListItem>>("/api/work/time/sheets?box=all"))).Items);
        Assert.Empty((await adminB.OkAsync(adminB.GetAsync<TimeEntryList>("/api/work/time/entries"))).Page.Items);
    }

    private async Task<(string Status, long? DecidedBy)> QuerySheet(long id)
    {
        using var db = f.OpenDb();
        return await db.QuerySingleAsync<(string, long?)>("SELECT Status, DecidedBy FROM prj.Timesheet WHERE Id = @id", new { id });
    }

    [Fact]
    public async Task Hours_of_others_are_listed_only_on_projects_in_scope_and_shown_next_to_the_workload()
    {
        var (admin, _, pid, other) = await SetupAsync();
        var engUser = await TestData.CreateUserAsync(f, admin, "wtl", [("SITE_ENGINEER", "PROJECT", pid), ("SITE_ENGINEER", "PROJECT", other)]);
        var pmUser = await TestData.CreateUserAsync(f, admin, "wtp", [("PROJECT_MANAGER", "PROJECT", pid)]);
        var peerUser = await TestData.CreateUserAsync(f, admin, "wtq", [("SITE_ENGINEER", "PROJECT", pid)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);
        var pm = await f.LoginAsync(pmUser.UserName, TestData.Password);
        var peer = await f.LoginAsync(peerUser.UserName, TestData.Password);
        var tp = await Create(admin, NewTask(pid, "Việc dự án P", "2026-01-26", "2026-01-30", engUser.Id, 10));
        var tq = await Create(admin, NewTask(other, "Việc dự án Q", "2026-01-26", "2026-01-30", engUser.Id, 10));
        await eng.OkAsync(eng.PostAsync<TimesheetView>("/api/work/time/entries", Entry(tp.Task.Id, "2026-01-26", 3)));
        await eng.OkAsync(eng.PostAsync<TimesheetView>("/api/work/time/entries", Entry(tq.Task.Id, "2026-01-26", 5)));

        var pmList = await pm.OkAsync(pm.GetAsync<TimeEntryList>($"/api/work/time/entries?userId={engUser.Id}&from=2026-01-26&to=2026-02-01"));
        Assert.Equal((3m, tp.Task.Id), (pmList.TotalHours, Assert.Single(pmList.Page.Items).TaskId));
        Assert.Equal(HttpStatusCode.NotFound, (await pm.GetAsync<TimeEntryList>($"/api/work/time/entries?projectId={other}")).Status);
        // without prj.time.view only one's own hours
        Assert.Empty((await peer.OkAsync(peer.GetAsync<TimeEntryList>($"/api/work/time/entries?userId={engUser.Id}"))).Page.Items);
        Assert.Equal(8m, (await eng.OkAsync(eng.GetAsync<TimeEntryList>("/api/work/time/entries?from=2026-01-26&to=2026-01-26"))).TotalHours);
        // the engineer's own sheet is not visible to the project manager (not an approver, no prj.time.manage)
        var sheet = await eng.OkAsync(eng.GetAsync<TimesheetView>("/api/work/time/week?week=2026-01-26"));
        Assert.Equal(HttpStatusCode.NotFound, (await pm.GetAsync<TimesheetView>($"/api/work/time/sheets/{sheet.Sheet!.Id}")).Status);

        // workload shows the hours typed next to the estimate, on the projects of the viewer's scope only
        var wl = await pm.OkAsync(pm.GetAsync<WorkloadView>($"/api/work/workload?from=2026-01-26&to=2026-02-01&granularity=week"));
        var row = wl.People.Single(p => p.UserId == engUser.Id);
        Assert.Equal((10m, 3m), (row.TotalLoad, row.TotalLogged));
    }
}

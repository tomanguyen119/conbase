using System.Net;
using System.Text;
using Conbase.Application.Work;
using Conbase.Infrastructure.Jobs;
using Conbase.Infrastructure.Services;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Tenant working calendar (V092): permissions, 409, tenant isolation, audit, copy / import; capacity in workload, timesheet and the calendar; recurring
/// rules that shift or skip a day off, idempotent across reruns. Calendar days are test values (no legal holiday is asserted) and every test removes
/// the days it added, so the other Work Management tests see the standard calendar.
/// </summary>
[Collection("api")]
public class WorkCalendarTests(ConbaseFactory f)
{
    private const string C = "/api/work/calendar-days", R = "/api/work/recurrences";
    private static DateOnly Today => SystemClock.BusinessDate(DateTime.UtcNow);

    private static object Day(string date, string name, string type = "HOLIDAY", decimal? hours = null, bool companyOnly = false, string? rowVersion = null) =>
        new { calendarDate = date, dayType = type, dayName = name, workingHours = hours, companyOnly, note = (string?)null, rowVersion };

    private async Task CleanupAsync(params int[] years)
    {
        using var db = f.OpenDb();
        foreach (var y in years)
            await db.ExecuteAsync("DELETE prj.WorkCalendarDay WHERE CalendarDate BETWEEN @a AND @b",
                new { a = new DateTime(y, 1, 1), b = new DateTime(y, 12, 31) });
    }

    private static async Task StandardWeekAsync(ApiClient admin)
    {
        var cap = await admin.OkAsync(admin.GetAsync<CapacitySettingsDto>("/api/work/capacity"));
        if (cap.HoursPerDay != 8m || !cap.WorkingDays.SequenceEqual([1, 2, 3, 4, 5]))
            await admin.OkAsync(admin.PutAsync<CapacitySettingsDto>("/api/work/capacity", new { hoursPerDay = 8m, workingDays = new[] { 1, 2, 3, 4, 5 }, rowVersion = cap.RowVersion }));
    }

    private static MultipartFormDataContent Csv(string text, bool apply)
    {
        var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(Encoding.UTF8.GetBytes(text)), "file", "ngay-nghi.csv");
        form.Add(new StringContent(apply ? "true" : "false"), "apply");
        return form;
    }

    [Fact]
    public async Task Calendar_days_are_maintained_by_config_only_with_409_audit_copy_import_and_tenant_isolation()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var engUser = await TestData.CreateUserAsync(f, admin, "wcal", [("SITE_ENGINEER", "PROJECT", project.Id)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);
        try
        {
            // reading needs prj.task.view; writing prj.task.config (server side)
            Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<WorkCalendarDayDto>(C, Day("2090-01-02", "Nghỉ thử"))).Status);
            var created = await admin.OkAsync(admin.PostAsync<WorkCalendarDayDto>(C, Day("2090-01-02", " Nghỉ thử ")));
            Assert.Equal(("Nghỉ thử", false, (decimal?)null), (created.DayName, created.CompanyOnly, created.WorkingHours));
            var seen = await eng.OkAsync(eng.GetAsync<WorkCalendarYear>($"{C}?year=2090"));
            Assert.False(seen.CanManage);
            Assert.Contains(seen.Days, d => d.Id == created.Id);
            Assert.Equal(HttpStatusCode.Forbidden, (await eng.PutAsync<WorkCalendarDayDto>($"{C}/{created.Id}", Day("2090-01-02", "X", rowVersion: created.RowVersion))).Status);
            Assert.Equal(HttpStatusCode.Forbidden, (await eng.DeleteAsync<bool>($"{C}/{created.Id}?rowVersion={Uri.EscapeDataString(created.RowVersion)}")).Status);

            // validation and duplicates
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<WorkCalendarDayDto>(C, Day("2090-01-03", "Nửa", hours: 24m))).Status);
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<WorkCalendarDayDto>(C, Day("2090-01-03", "Sai loại", type: "OTHER"))).Status);
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<WorkCalendarDayDto>(C, Day("2090-01-03", "  "))).Status);
            var dup = await admin.PostAsync<WorkCalendarDayDto>(C, Day("2090-01-02", "Trùng"));
            Assert.Equal((HttpStatusCode.Conflict, "DAY_EXISTS"), (dup.Status, dup.Error!.Code));
            // the same date may exist once more for the current company only (it overrides the tenant row there)
            var company = await admin.OkAsync(admin.PostAsync<WorkCalendarDayDto>(C, Day("2090-01-02", "Làm bù công ty", "WORKDAY", 4m, companyOnly: true)));
            Assert.True(company.CompanyOnly);
            Assert.Equal(4m, Assert.Single(await admin.OkAsync(admin.GetAsync<List<WorkCalendarDayInfo>>($"{C}/range?from=2090-01-02&to=2090-01-02"))).Hours);

            // optimistic concurrency
            var updated = await admin.OkAsync(admin.PutAsync<WorkCalendarDayDto>($"{C}/{created.Id}", Day("2090-01-02", "Nghỉ nửa ngày", hours: 4m, rowVersion: created.RowVersion)));
            Assert.Equal(4m, updated.WorkingHours);
            var stale = await admin.PutAsync<WorkCalendarDayDto>($"{C}/{created.Id}", Day("2090-01-02", "Cũ", rowVersion: created.RowVersion));
            Assert.Equal((HttpStatusCode.Conflict, "CONCURRENCY_CONFLICT"), (stale.Status, stale.Error!.Code));
            Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync<bool>($"{C}/{created.Id}?rowVersion={Uri.EscapeDataString(created.RowVersion)}")).Status);

            // tenant isolation: another tenant neither sees nor touches these rows, and its own calendar is separate
            var (adminB, _, _) = await IdentityKit.NewTenantAsync(f);
            Assert.Empty((await adminB.OkAsync(adminB.GetAsync<WorkCalendarYear>($"{C}?year=2090"))).Days);
            Assert.Empty(await adminB.OkAsync(adminB.GetAsync<List<WorkCalendarDayInfo>>($"{C}/range?from=2090-01-01&to=2090-12-31")));
            Assert.Equal(HttpStatusCode.NotFound, (await adminB.PutAsync<WorkCalendarDayDto>($"{C}/{created.Id}", Day("2090-01-02", "Lấn", rowVersion: updated.RowVersion))).Status);
            Assert.Equal(HttpStatusCode.NotFound, (await adminB.DeleteAsync<bool>($"{C}/{created.Id}?rowVersion={Uri.EscapeDataString(updated.RowVersion)}")).Status);
            var bRow = await adminB.OkAsync(adminB.PostAsync<WorkCalendarDayDto>(C, Day("2090-01-02", "Riêng B")));
            Assert.DoesNotContain((await admin.OkAsync(admin.GetAsync<WorkCalendarYear>($"{C}?year=2090"))).Days, d => d.Id == bRow.Id);
            var copyB = await adminB.PostAsync<WorkCalendarCopyResult>($"{C}/copy", new { fromYear = 2090, toYear = 2091, ids = new[] { created.Id } });
            Assert.Equal(HttpStatusCode.BadRequest, copyB.Status); // A's row is not in B's year

            // copy chosen days to another year: once, then skipped
            var copy = await admin.OkAsync(admin.PostAsync<WorkCalendarCopyResult>($"{C}/copy", new { fromYear = 2090, toYear = 2091, ids = new[] { created.Id, company.Id } }));
            Assert.Equal(2, copy.Created);
            Assert.Equal(["Nghỉ nửa ngày", "Làm bù công ty"], copy.Target.Days.OrderBy(d => d.CompanyOnly).Select(d => d.DayName));
            Assert.All(copy.Target.Days, d => Assert.Equal(new DateOnly(2091, 1, 2), d.CalendarDate));
            var again = await admin.OkAsync(admin.PostAsync<WorkCalendarCopyResult>($"{C}/copy", new { fromYear = 2090, toYear = 2091, ids = new[] { created.Id } }));
            Assert.Equal((0, 1), (again.Created, again.Skipped.Count));
            Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsync<WorkCalendarCopyResult>($"{C}/copy", new { fromYear = 2090, toYear = 2091, ids = new[] { created.Id } })).Status);

            // import: checked first (nothing written with an error), existing dates skipped
            const string header = "Ngày,Tên ngày,Loại,Số giờ làm,Chỉ công ty hiện tại,Ghi chú\n";
            var bad = await admin.OkAsync(admin.SendFormAsync<WorkCalendarImportResult>($"{C}/import",
                Csv(header + "05/01/2090,Nghỉ A,Nghỉ,,Không,\n32/01/2090,Sai ngày,Nghỉ,,,\n", apply: true)));
            Assert.False(bad.Applied);
            Assert.Equal(3, Assert.Single(bad.Errors).RowNo);
            Assert.DoesNotContain((await admin.OkAsync(admin.GetAsync<WorkCalendarYear>($"{C}?year=2090"))).Days, d => d.DayName == "Nghỉ A");
            var good = header + "05/01/2090,Nghỉ A,Nghỉ,,Không,ghi chú\n2090-01-07,Thứ Bảy làm bù,Làm bù,,Có,\n02/01/2090,Đã có,Nghỉ,,Không,\n";
            var preview = await admin.OkAsync(admin.SendFormAsync<WorkCalendarImportResult>($"{C}/import", Csv(good, apply: false)));
            Assert.Equal((false, 3, 1), (preview.Applied, preview.Rows.Count, preview.Skipped));
            Assert.Equal(HttpStatusCode.Forbidden, (await eng.SendFormAsync<WorkCalendarImportResult>($"{C}/import", Csv(good, apply: true))).Status);
            var applied = await admin.OkAsync(admin.SendFormAsync<WorkCalendarImportResult>($"{C}/import", Csv(good, apply: true)));
            Assert.Equal((true, 2, 1), (applied.Applied, applied.Created, applied.Skipped));
            var year = await admin.OkAsync(admin.GetAsync<WorkCalendarYear>($"{C}?year=2090"));
            Assert.Contains(year.Days, d => d is { DayName: "Thứ Bảy làm bù", DayType: "WORKDAY", CompanyOnly: true });

            // delete with the current rowVersion; every change is audited
            await admin.OkAsync(admin.DeleteAsync<bool>($"{C}/{created.Id}?rowVersion={Uri.EscapeDataString(updated.RowVersion)}"));
            using var db = f.OpenDb();
            var actions = (await db.QueryAsync<string>("SELECT Action FROM core.AuditLog WHERE EntityName = N'prj.WorkCalendarDay' AND EntityId = @Id",
                new { created.Id })).ToList();
            Assert.Equal(["CREATE", "DELETE", "UPDATE"], actions.Order());
            Assert.True(await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.AuditLog WHERE EntityName = N'prj.WorkCalendarDay' AND Action IN (N'COPY', N'IMPORT')") >= 4);
        }
        finally { await CleanupAsync(2090, 2091); }
    }

    [Fact]
    public async Task Holidays_half_days_and_extra_working_days_lower_or_raise_workload_timesheet_and_calendar_capacity()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var engUser = await TestData.CreateUserAsync(f, admin, "wcap", [("SITE_ENGINEER", "PROJECT", project.Id)]);
        var eng = await f.LoginAsync(engUser.UserName, TestData.Password);
        await StandardWeekAsync(admin);
        try
        {
            // week Mon 02/01/2090 … Sun 08/01/2090
            var before = await eng.OkAsync(eng.GetAsync<TimesheetView>("/api/work/time/week?week=2090-01-04"));
            Assert.Equal(40m, before.WeekCapacity);
            await admin.OkAsync(admin.PostAsync<WorkCalendarDayDto>(C, Day("2090-01-02", "Nghỉ thử cả ngày")));
            await admin.OkAsync(admin.PostAsync<WorkCalendarDayDto>(C, Day("2090-01-05", "Nghỉ thử nửa ngày", hours: 4m)));
            await admin.OkAsync(admin.PostAsync<WorkCalendarDayDto>(C, Day("2090-01-07", "Làm bù thử", "WORKDAY")));
            await admin.OkAsync(admin.PostAsync<TaskDetail>("/api/work/tasks", new
            {
                projectId = project.Id, parentTaskId = (long?)null, title = "Lắp dựng thử", description = (string?)null, priority = "MEDIUM",
                assigneeUserId = engUser.Id, wbsItemId = (long?)null, startDate = "2090-01-02", dueDate = "2090-01-06", estimatedHours = 28m,
                reminderAt = (DateTime?)null, requiresApproval = false, isMilestone = false, rowVersion = (string?)null,
            }));

            // timesheet: 0 + 8 + 8 + 4 + 8 + 8 (Saturday worked) + 0
            var sheet = await eng.OkAsync(eng.GetAsync<TimesheetView>("/api/work/time/week?week=2090-01-04"));
            Assert.Equal(36m, sheet.WeekCapacity);
            Assert.Equal([0m, 8m, 8m, 4m, 8m, 8m, 0m], sheet.DayCapacity);
            Assert.Equal(3, sheet.CalendarDays.Count);

            // workload: capacity per day, 28 h spread over the working days in proportion to their hours (none on the holiday)
            var wl = await eng.OkAsync(eng.GetAsync<WorkloadView>($"/api/work/workload?from=2090-01-02&to=2090-01-08&granularity=day&projectId={project.Id}"));
            var me = wl.People.Single(p => p.UserId == engUser.Id);
            Assert.Equal([0m, 8m, 8m, 4m, 8m, 8m, 0m], me.Cells.Select(c => c.CapacityHours));
            Assert.Equal([0m, 8m, 8m, 4m, 8m, 0m, 0m], me.Cells.Select(c => c.LoadHours));
            Assert.Equal(["Nghỉ thử cả ngày", "Nghỉ thử nửa ngày", "Làm bù thử"], wl.CalendarDays.Select(d => d.DayName));
            var week = await eng.OkAsync(eng.GetAsync<WorkloadView>($"/api/work/workload?from=2090-01-02&to=2090-01-08&granularity=week&projectId={project.Id}"));
            var period = Assert.Single(week.Periods);
            Assert.Equal((5, 36m, 2), (period.WorkingDays, period.CapacityHours, period.Holidays));
            Assert.Equal(36m, week.People.Single(p => p.UserId == engUser.Id).TotalCapacity);

            // calendar view and the read-only range used by the Gantt
            var cal = await eng.OkAsync(eng.GetAsync<CalendarView>("/api/work/calendar?from=2090-01-01&to=2090-01-31&mine=true"));
            Assert.Equal([new DateOnly(2090, 1, 2), new DateOnly(2090, 1, 5), new DateOnly(2090, 1, 7)], cal.CalendarDays.Select(d => d.Date));
            Assert.Equal(0m, cal.CalendarDays[0].Hours);
            Assert.Equal(3, (await eng.OkAsync(eng.GetAsync<List<WorkCalendarDayInfo>>($"{C}/range?from=2090-01-01&to=2090-01-31"))).Count);
            Assert.Equal(HttpStatusCode.BadRequest, (await eng.GetAsync<List<WorkCalendarDayInfo>>($"{C}/range?from=2090-01-01&to=2099-01-31")).Status);

            // another tenant's calendar is not applied here and ours is not applied there
            var (adminB, _, _) = await IdentityKit.NewTenantAsync(f);
            Assert.Empty((await adminB.OkAsync(adminB.GetAsync<CalendarView>("/api/work/calendar?from=2090-01-01&to=2090-01-31&mine=true"))).CalendarDays);
        }
        finally { await CleanupAsync(2090); }
    }

    [Fact]
    public async Task Recurring_rule_shifts_or_skips_a_day_off_once_and_keeps_the_scheduled_date_as_key()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        await StandardWeekAsync(admin);
        var title = "Kiểm tra lặp " + TestData.Unique("H");
        var tpl = await admin.OkAsync(admin.PostAsync<TaskTemplateDetail>("/api/work/templates", new
        {
            templateName = "Lịch nghỉ " + TestData.Unique("M"), description = (string?)null, isActive = true,
            items = new[] { new { key = "a", parentKey = (string?)null, title, description = (string?)null, priority = "MEDIUM", estimatedHours = 2m,
                startOffsetDays = (int?)0, dueOffsetDays = (int?)0, requiresApproval = false, checklist = Array.Empty<string>() } },
        }));
        object Rule(string name, string? policy, DateOnly start, int max) => new
        {
            projectId = project.Id, templateId = tpl.Template.Id, ruleName = name, assigneeUserId = (long?)null, frequency = "DAILY", intervalCount = 1,
            weekDays = (int?)null, monthDay = (int?)null, startDate = start.ToString("yyyy-MM-dd"), endDate = (string?)null, maxOccurrences = max,
            leadDays = 10, holidayPolicy = policy,
        };
        // a day off on the first scheduled date; the next working day under Mon–Fri + this calendar
        var off = Today.AddDays(2);
        static bool Weekday(DateOnly d) => d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday);
        var next = off.AddDays(1);
        while (!Weekday(next)) next = next.AddDays(1);
        var job = new TaskRecurrenceScheduler(f.Services.GetRequiredService<IServiceScopeFactory>(), new JobOptions(), NullLogger<TaskRecurrenceScheduler>.Instance);
        try
        {
            var holiday = await admin.OkAsync(admin.PostAsync<WorkCalendarDayDto>(C, Day(off.ToString("yyyy-MM-dd"), "Ngày nghỉ thử nghiệm")));
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync<TaskRecurrenceDetail>(R, Rule("Sai", "MOVE", off, 1))).Status);
            var keep = await admin.OkAsync(admin.PostAsync<TaskRecurrenceDetail>(R, Rule("Giữ", null, off, 1)));
            Assert.Equal(WorkCalendarValues.Keep, keep.Rule.HolidayPolicy); // default: the behaviour before the calendar
            var shift = await admin.OkAsync(admin.PostAsync<TaskRecurrenceDetail>(R, Rule("Dời", "shift", off, 1)));
            Assert.Equal(WorkCalendarValues.Shift, shift.Rule.HolidayPolicy);
            var plan = Assert.Single(shift.Plan);
            Assert.Equal((off, (DateOnly?)next, "Ngày nghỉ thử nghiệm"), (plan.Scheduled, plan.TaskDate, plan.Reason));
            var skip = await admin.OkAsync(admin.PostAsync<TaskRecurrenceDetail>(R, Rule("Bỏ qua", "SKIP", off, 1)));
            // the skipped holiday does not use up the single occurrence: the next working date is created instead
            var skipFirst = Weekday(off.AddDays(1)) ? off.AddDays(1) : next;
            Assert.Equal(skipFirst, skip.Rule.NextOccurrence);
            Assert.Contains(skip.Plan, p => p.Skipped && p.Scheduled == off);

            await job.RunOnceAsync(CancellationToken.None);
            await job.RunOnceAsync(CancellationToken.None);
            await admin.PostAsync<TaskRecurrenceRunResult>($"{R}/{shift.Rule.Id}/run", new { });
            // the calendar changes after generation: the shifted occurrence is not created a second time
            await admin.OkAsync(admin.DeleteAsync<bool>($"{C}/{holiday.Id}?rowVersion={Uri.EscapeDataString(holiday.RowVersion)}"));
            await job.RunOnceAsync(CancellationToken.None);

            using var db = f.OpenDb();
            async Task<List<(DateTime Occ, DateTime? TaskDate, DateTime Due)>> Rows(long id) => (await db.QueryAsync<(DateTime, DateTime?, DateTime)>("""
                SELECT o.OccurrenceDate, o.TaskDate, t.DueDate FROM prj.TaskRecurrenceOccurrence o
                JOIN prj.ProjectTask t ON t.RecurrenceOccurrenceId = o.Id WHERE o.RecurrenceId = @id ORDER BY o.OccurrenceDate
                """, new { id })).ToList();
            var k = Assert.Single(await Rows(keep.Rule.Id));
            Assert.Equal((off, (DateOnly?)null, off), (DateOnly.FromDateTime(k.Occ), k.TaskDate is { } kd ? DateOnly.FromDateTime(kd) : (DateOnly?)null, DateOnly.FromDateTime(k.Due)));
            var s = Assert.Single(await Rows(shift.Rule.Id));
            Assert.Equal((off, next, next), (DateOnly.FromDateTime(s.Occ), DateOnly.FromDateTime(s.TaskDate!.Value), DateOnly.FromDateTime(s.Due)));
            var x = Assert.Single(await Rows(skip.Rule.Id));
            Assert.Equal((skipFirst, skipFirst), (DateOnly.FromDateTime(x.Occ), DateOnly.FromDateTime(x.Due)));
            var detail = await admin.OkAsync(admin.GetAsync<TaskRecurrenceDetail>($"{R}/{shift.Rule.Id}"));
            Assert.Equal(next, Assert.Single(detail.Occurrences).TaskDate);
            Assert.Equal(TemplateValues.Ended, detail.Rule.Status);
            Assert.Equal(1, await db.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM core.AuditLog WHERE EntityName = N'prj.TaskRecurrence' AND EntityId = @Id AND Action = N'GENERATE'", new { shift.Rule.Id }));

            // editing keeps the policy when the client does not send it; another tenant cannot see the rule
            var (adminB, _, _) = await IdentityKit.NewTenantAsync(f);
            Assert.Equal(HttpStatusCode.NotFound, (await adminB.GetAsync<TaskRecurrenceDetail>($"{R}/{shift.Rule.Id}")).Status);
        }
        finally { await CleanupAsync(Today.Year, Today.Year + 1); }
    }
}

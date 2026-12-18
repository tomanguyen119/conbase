using System.Text.Json;
using Conbase.Application.Abstractions;
using Conbase.Application.Construction;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Work;

// ---- pure helpers (unit tested) ----------------------------------------------------------------------------------------------------------

/// <summary>Weeks start on Monday; a business date is the date in Asia/Ho_Chi_Minh (the same zone as <see cref="IClock.Today"/>).</summary>
public static class WorkWeek
{
    private static readonly TimeZoneInfo Vn = FindZone();

    private static TimeZoneInfo FindZone()
    {
        foreach (var id in new[] { "Asia/Ho_Chi_Minh", "SE Asia Standard Time" })
            if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out var tz)) return tz;
        return TimeZoneInfo.CreateCustomTimeZone("ICT", TimeSpan.FromHours(7), "ICT", "ICT");
    }

    /// <summary>The business date of an instant (UTC) in Vietnam.</summary>
    public static DateOnly LocalDate(DateTime utc) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Vn));

    /// <summary>The Monday of the week that contains <paramref name="d"/>.</summary>
    public static DateOnly Monday(DateOnly d) => d.AddDays(-(((int)d.DayOfWeek + 6) % 7));

    /// <summary>ISO day number: Monday = 1 … Sunday = 7.</summary>
    public static int IsoDay(DateOnly d) => d.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)d.DayOfWeek;
}

/// <summary>Standard working time of the tenant (no leave / attendance data exists in Conbase, so leave is never deducted). Holidays and extra working
/// days of the tenant working calendar (V092) are applied on top by <see cref="WorkCalendar"/>.</summary>
public sealed record CapacityRule(decimal HoursPerDay, IReadOnlyList<int> WorkingDays)
{
    public static readonly CapacityRule Default = new(8m, [1, 2, 3, 4, 5]);
    public bool IsWorkingDay(DateOnly d) => WorkingDays.Contains(WorkWeek.IsoDay(d));
}

/// <summary>
/// Workload maths: a task's estimated hours are spread over the working days of its planned span [start, due] (only the due date when it has no
/// start) in proportion to each day's capacity hours (equal shares when no half day is involved); a span without any working day is spread evenly
/// over its calendar days. Capacity = the day's hours on the working calendar (standard hours, 0 on a holiday or day off, the half-day hours, the
/// hours of an extra working day), nothing after the HrOnline termination date. A period is overloaded when its load exceeds its capacity.
/// </summary>
public static class WorkloadEngine
{
    public sealed record TaskLoad(long TaskId, DateOnly? Start, DateOnly Due, decimal Hours);

    /// <summary>Hours per day of one task inside [from, to] (days outside the window are dropped, not moved).</summary>
    public static Dictionary<DateOnly, decimal> Spread(TaskLoad t, CapacityRule rule, DateOnly from, DateOnly to) =>
        Spread(t, WorkCalendar.Standard(rule), from, to);

    public static Dictionary<DateOnly, decimal> Spread(TaskLoad t, WorkCalendar calendar, DateOnly from, DateOnly to)
    {
        var start = t.Start is { } s && s <= t.Due ? s : t.Due;
        var days = new List<DateOnly>();
        for (var d = start; d <= t.Due; d = d.AddDays(1)) days.Add(d);
        var working = days.Select(d => (Day: d, Hours: calendar.Hours(d))).Where(x => x.Hours > 0).ToList();
        if (working.Count == 0)
        {
            var per = t.Hours / days.Count;
            return days.Where(d => d >= from && d <= to).ToDictionary(d => d, _ => per);
        }
        var total = working.Sum(x => x.Hours);
        return working.Where(x => x.Day >= from && x.Day <= to).ToDictionary(x => x.Day, x => t.Hours * x.Hours / total);
    }

    public static decimal Capacity(DateOnly day, CapacityRule rule, DateOnly? terminationDate) =>
        Capacity(day, WorkCalendar.Standard(rule), terminationDate);

    public static decimal Capacity(DateOnly day, WorkCalendar calendar, DateOnly? terminationDate) =>
        terminationDate is null || day <= terminationDate ? calendar.Hours(day) : 0m;

    /// <summary>Periods covering [from, to]: single days, or Monday–Sunday weeks clipped to the window.</summary>
    public static IReadOnlyList<(DateOnly Start, DateOnly End)> Periods(DateOnly from, DateOnly to, string granularity)
    {
        var list = new List<(DateOnly, DateOnly)>();
        if (granularity == "day")
            for (var d = from; d <= to; d = d.AddDays(1)) list.Add((d, d));
        else
            for (var w = WorkWeek.Monday(from); w <= to; w = w.AddDays(7))
                list.Add((w < from ? from : w, w.AddDays(6) > to ? to : w.AddDays(6)));
        return list;
    }

    public static bool Overloaded(decimal load, decimal capacity) => Math.Round(load, 2) > Math.Round(capacity, 2);
}

// ---- DTOs --------------------------------------------------------------------------------------------------------------------------------

public sealed record CapacitySettingsDto(decimal HoursPerDay, IReadOnlyList<int> WorkingDays, bool Configured, string? RowVersion);
public sealed record CapacitySettingsInput(decimal HoursPerDay, IReadOnlyList<int>? WorkingDays, string? RowVersion);
public sealed record CapacitySettingRow(long Id, string? SettingValue, string RowVersion);

public sealed record CalendarTask(long Id, string? TaskNo, string Title, long ProjectId, string ProjectCode, string StatusName, string Category, string Priority,
    long? AssigneeUserId, string? AssigneeName, DateOnly? StartDate, DateOnly? DueDate, bool IsMilestone, bool Overdue, string RowVersion)
{
    public bool CanReschedule { get; init; }
}
public sealed record CalendarMilestone(long Id, long ProjectId, string MilestoneName, DateOnly PlannedDate, DateOnly? ActualDate, string Status);
public sealed record CalendarView(DateOnly From, DateOnly To, DateOnly Today, long? ProjectId, string? ProjectLabel, bool Mine, IReadOnlyList<CalendarTask> Tasks,
    IReadOnlyList<CalendarMilestone> Milestones, bool Truncated, IReadOnlyList<WorkCalendarDayInfo> CalendarDays);
public sealed class CalendarQuery
{
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
    public long? ProjectId { get; set; }
    public bool Mine { get; set; }
}

/// <summary>A column of the workload; <see cref="CapacityHours"/> = standard capacity of one person in it (working calendar applied).</summary>
public sealed record WorkloadPeriod(DateOnly Start, DateOnly End, int WorkingDays, decimal CapacityHours, int Holidays);
public sealed record WorkloadCell(DateOnly Start, decimal LoadHours, decimal CapacityHours, decimal LoggedHours, bool Overloaded);
public sealed record WorkloadPerson(long UserId, string FullName, string? EmployeeCode, string? DepartmentName, string? JobTitle, string? HrStatus,
    DateOnly? TerminationDate, IReadOnlyList<WorkloadCell> Cells, decimal TotalLoad, decimal TotalCapacity, decimal TotalLogged, int TaskCount,
    int UnestimatedTasks, int OverloadedPeriods);
public sealed record WorkloadView(DateOnly From, DateOnly To, string Granularity, DateOnly Today, CapacitySettingsDto Capacity, IReadOnlyList<WorkloadPeriod> Periods,
    IReadOnlyList<WorkloadPerson> People, bool HrDataLinked, bool Truncated, IReadOnlyList<WorkCalendarDayInfo> CalendarDays);
public sealed class WorkloadQuery
{
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
    /// <summary>day | week</summary>
    public string? Granularity { get; set; }
    public long? ProjectId { get; set; }
    public long? DepartmentId { get; set; }
}

public sealed record WorkloadTaskRow(long TaskId, long AssigneeUserId, DateOnly? StartDate, DateOnly DueDate, decimal? EstimatedHours);
/// <summary>A person of the workload: the Conbase account joined in place with its HrOnline mirror row and department (nothing copied).</summary>
public sealed record WorkloadPersonRow(long UserId, string FullName, string? EmployeeCode, string? DepartmentName, string? JobTitle, string? HrStatus,
    DateOnly? TerminationDate);
public sealed record LoggedRow(long UserId, DateOnly WorkDate, decimal Hours);

public interface IWorkPlanRepository
{
    Task<CapacitySettingRow?> CapacityAsync(long tenantId);
    Task<bool> SaveCapacityAsync(long tenantId, string value, byte[]? rowVersion, long userId);

    Task<IReadOnlyList<CalendarTask>> CalendarTasksAsync(long tenantId, long companyId, CalendarQuery q, ProjectScope scope, long userId, DateOnly today, int max);
    Task<IReadOnlyList<CalendarMilestone>> MilestonesAsync(long projectId, DateOnly from, DateOnly to);
    Task<string?> ProjectLabelAsync(long tenantId, long projectId);

    Task<IReadOnlyList<WorkloadTaskRow>> WorkloadTasksAsync(long tenantId, long companyId, WorkloadQuery q, ProjectScope scope, long userId);
    Task<IReadOnlyList<long>> ProjectMemberIdsAsync(long projectId);
    Task<IReadOnlyList<WorkloadPersonRow>> PeopleAsync(long tenantId, IReadOnlyCollection<long> userIds, long? departmentId);
    Task<IReadOnlyList<LoggedRow>> LoggedAsync(long tenantId, long companyId, IReadOnlyCollection<long> userIds, DateOnly from, DateOnly to, long? projectId,
        ProjectScope scope, long userId);
    Task<bool> HrLinkedAsync(long tenantId);
}

// ---- service -----------------------------------------------------------------------------------------------------------------------------

/// <summary>
/// Calendar and workload of Work Management (V086) – read-only views over the tasks the caller may see. Rescheduling from the calendar goes through
/// the Gantt preview → confirm → apply endpoints (<see cref="GanttService"/>): there is no second scheduling path. Workload capacity is the tenant's
/// standard working time (core.Setting work.capacity); people are joined in place with the HrOnline mirror (core.HrEmployee) – never copied.
/// </summary>
public sealed class WorkPlanService(IWorkPlanRepository repo, IConstructionRepository projects, ICurrentUser me, IAuthorizationService authz, IDbSession db,
    IAuditService audit, IClock clock, WorkCalendarService calendars)
{
    public const string CapacityKey = "work.capacity";
    private static readonly string[] OpenProject = [ProjectStatus.Planning, ProjectStatus.Active];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record CapacityJson(decimal HoursPerDay, int[] WorkingDays);

    // ---- capacity setting --------------------------------------------------------------------------------------------------------------

    public static CapacityRule Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return CapacityRule.Default;
        try
        {
            var c = JsonSerializer.Deserialize<CapacityJson>(value, Json);
            if (c is null || c.HoursPerDay is <= 0 or > 24 || c.WorkingDays is not { Length: > 0 } || c.WorkingDays.Any(d => d is < 1 or > 7))
                return CapacityRule.Default;
            return new CapacityRule(c.HoursPerDay, c.WorkingDays.Distinct().Order().ToList());
        }
        catch (JsonException) { return CapacityRule.Default; }
    }

    private async Task<(CapacityRule Rule, CapacitySettingsDto Dto)> CapacityRuleAsync()
    {
        var row = await repo.CapacityAsync(me.TenantId);
        var rule = Parse(row?.SettingValue);
        return (rule, new CapacitySettingsDto(rule.HoursPerDay, rule.WorkingDays, row is not null, row?.RowVersion));
    }

    /// <summary>The tenant's standard working time without a permission check (used inside services that already checked theirs).</summary>
    public async Task<CapacitySettingsDto> CurrentCapacityAsync() => (await CapacityRuleAsync()).Dto;

    public async Task<CapacitySettingsDto> CapacityAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTask.View);
        return (await CapacityRuleAsync()).Dto;
    }

    public async Task<CapacitySettingsDto> SaveCapacityAsync(CapacitySettingsInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTask.Config);
        if (input.HoursPerDay is < 0.5m or > 24m || input.HoursPerDay * 4 != Math.Floor(input.HoursPerDay * 4))
            throw ValidationException.For("hoursPerDay", "Số giờ chuẩn mỗi ngày từ 0,5 đến 24, bước 0,25 giờ.");
        var days = (input.WorkingDays ?? []).Distinct().Order().ToArray();
        if (days.Length == 0 || days.Any(d => d is < 1 or > 7)) throw ValidationException.For("workingDays", "Chọn ít nhất một ngày làm việc trong tuần.");
        var before = await CapacityRuleAsync();
        var value = JsonSerializer.Serialize(new CapacityJson(input.HoursPerDay, days), Json);
        await db.InTransactionAsync(async () =>
        {
            var rv = string.IsNullOrWhiteSpace(input.RowVersion) ? null : Convert.FromBase64String(input.RowVersion);
            if (!await repo.SaveCapacityAsync(me.TenantId, value, rv, me.UserId))
                throw new ConflictException("Cấu hình vừa được người khác cập nhật. Tải lại rồi thử lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("CONFIGURE", "core.Setting", null, new { Key = CapacityKey, before.Dto.HoursPerDay, before.Dto.WorkingDays },
                new { Key = CapacityKey, input.HoursPerDay, WorkingDays = days });
        });
        return (await CapacityRuleAsync()).Dto;
    }

    // ---- calendar ----------------------------------------------------------------------------------------------------------------------

    private static void Window(DateOnly from, DateOnly to, int maxDays)
    {
        if (from == default || to == default) throw ValidationException.For("from", "Chọn khoảng ngày.");
        if (to < from) throw ValidationException.For("to", "Ngày kết thúc phải sau ngày bắt đầu.");
        if (from.Year < 2000 || to.Year > 2100) throw ValidationException.For("from", "Ngày không hợp lệ.");
        if (to.DayNumber - from.DayNumber + 1 > maxDays) throw ValidationException.For("to", $"Tối đa {maxDays} ngày một lần xem.");
    }

    private async Task<bool> ManagesAsync(long projectId)
    {
        try { await authz.EnsureProjectAccessAsync(projectId, Permissions.WorkTask.Manage); return true; }
        catch (NotFoundException) { return false; }
        catch (ForbiddenException) { return false; }
    }

    /// <summary>
    /// Tasks with a date in [from, to] that the caller may see (projects in scope, or tasks they take part in – the same rule as the task list),
    /// optionally one project or only "my work"; contract milestones (prj.Milestone) of the chosen project. CanReschedule mirrors what the Gantt apply
    /// endpoint accepts (task manager of an open project, task still open) – the server checks again when the change is applied.
    /// </summary>
    public async Task<CalendarView> CalendarAsync(CalendarQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTask.View);
        Window(q.From, q.To, 93);
        string? label = null;
        if (q.ProjectId is { } pid)
        {
            if (await projects.ProjectAsync(me.TenantId, me.CompanyId, pid) is null) throw new NotFoundException("Dự án", pid);
            if (!q.Mine) await authz.EnsureProjectAccessAsync(pid, Permissions.WorkTask.View);
        }
        const int max = 1000;
        var scope = await authz.GetProjectScopeAsync(Permissions.WorkTask.View);
        var rows = await repo.CalendarTasksAsync(me.TenantId, me.CompanyId, q, scope, me.UserId, clock.Today, max + 1);
        var canManage = await authz.HasPermissionAsync(Permissions.WorkTask.Manage);
        var manages = new Dictionary<long, bool>();
        var tasks = new List<CalendarTask>();
        foreach (var t in rows.Take(max))
        {
            var can = false;
            if (canManage && TaskValues.Open.Contains(t.Category))
            {
                if (!manages.TryGetValue(t.ProjectId, out can))
                {
                    var p = await projects.ProjectAsync(me.TenantId, me.CompanyId, t.ProjectId);
                    can = p is { } pr && OpenProject.Contains(pr.Status) && await ManagesAsync(t.ProjectId);
                    manages[t.ProjectId] = can;
                }
            }
            tasks.Add(t with { CanReschedule = can });
        }
        IReadOnlyList<CalendarMilestone> milestones = [];
        if (q.ProjectId is { } p2 && !q.Mine)
        {
            milestones = await repo.MilestonesAsync(p2, q.From, q.To);
            label = await repo.ProjectLabelAsync(me.TenantId, p2);
        }
        var cal = await calendars.LoadAsync(me.TenantId, me.CompanyId, q.From, q.To);
        return new CalendarView(q.From, q.To, clock.Today, q.ProjectId, label, q.Mine, tasks, milestones, rows.Count > max, cal.Between(q.From, q.To));
    }

    // ---- workload ----------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Load per person and day / week from the estimated hours of their non-cancelled tasks on the projects in the caller's prj.task.view scope (people's
    /// work on other projects is not visible here and not counted), against the tenant's standard capacity. Hours typed in timesheets on the same
    /// projects are shown next to it. Read only.
    /// </summary>
    public async Task<WorkloadView> WorkloadAsync(WorkloadQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTask.View);
        var granularity = (q.Granularity ?? "week").Trim().ToLowerInvariant();
        if (granularity is not ("day" or "week")) throw ValidationException.For("granularity", "Chọn xem theo ngày hoặc theo tuần.");
        Window(q.From, q.To, granularity == "day" ? 62 : 186);
        if (q.ProjectId is { } pid)
        {
            if (await projects.ProjectAsync(me.TenantId, me.CompanyId, pid) is null) throw new NotFoundException("Dự án", pid);
            await authz.EnsureProjectAccessAsync(pid, Permissions.WorkTask.View);
        }
        var scope = await authz.GetProjectScopeAsync(Permissions.WorkTask.View);
        var (_, capacityDto) = await CapacityRuleAsync();
        var tasks = await repo.WorkloadTasksAsync(me.TenantId, me.CompanyId, q, scope, me.UserId);
        // a task's span can reach outside the window: its hours are spread over the calendar of its whole span
        var calFrom = tasks.Select(t => t.StartDate is { } s && s <= t.DueDate ? s : t.DueDate).Append(q.From).Min();
        var calTo = tasks.Select(t => t.DueDate).Append(q.To).Max();
        var calendar = await calendars.LoadAsync(me.TenantId, me.CompanyId, calFrom, calTo);
        var userIds = tasks.Select(t => t.AssigneeUserId).ToHashSet();
        if (q.ProjectId is { } p) foreach (var m in await repo.ProjectMemberIdsAsync(p)) userIds.Add(m);
        const int maxPeople = 300;
        var people = (await repo.PeopleAsync(me.TenantId, userIds, q.DepartmentId)).OrderBy(x => x.FullName).ThenBy(x => x.UserId).ToList();
        var truncated = people.Count > maxPeople;
        people = people.Take(maxPeople).ToList();
        var shownIds = people.Select(x => x.UserId).ToList();
        var logged = await repo.LoggedAsync(me.TenantId, me.CompanyId, shownIds, q.From, q.To, q.ProjectId, scope, me.UserId);
        var periods = WorkloadEngine.Periods(q.From, q.To, granularity);

        var result = new List<WorkloadPerson>();
        foreach (var person in people)
        {
            var mine = tasks.Where(t => t.AssigneeUserId == person.UserId).ToList();
            var perDay = new Dictionary<DateOnly, decimal>();
            foreach (var t in mine.Where(t => t.EstimatedHours is > 0))
                foreach (var (day, h) in WorkloadEngine.Spread(new(t.TaskId, t.StartDate, t.DueDate, t.EstimatedHours!.Value), calendar, q.From, q.To))
                    perDay[day] = perDay.GetValueOrDefault(day) + h;
            var loggedDays = logged.Where(l => l.UserId == person.UserId).GroupBy(l => l.WorkDate).ToDictionary(g => g.Key, g => g.Sum(x => x.Hours));
            var cells = periods.Select(per =>
            {
                decimal load = 0, cap = 0, log = 0;
                for (var d = per.Start; d <= per.End; d = d.AddDays(1))
                {
                    load += perDay.GetValueOrDefault(d);
                    cap += WorkloadEngine.Capacity(d, calendar, person.TerminationDate);
                    log += loggedDays.GetValueOrDefault(d);
                }
                return new WorkloadCell(per.Start, Math.Round(load, 2), cap, log, WorkloadEngine.Overloaded(load, cap));
            }).ToList();
            result.Add(new WorkloadPerson(person.UserId, person.FullName, person.EmployeeCode, person.DepartmentName, person.JobTitle, person.HrStatus,
                person.TerminationDate, cells, cells.Sum(c => c.LoadHours), cells.Sum(c => c.CapacityHours), cells.Sum(c => c.LoggedHours), mine.Count,
                mine.Count(t => t.EstimatedHours is null or 0), cells.Count(c => c.Overloaded)));
        }
        var periodDtos = periods.Select(per =>
        {
            int n = 0, off = 0;
            decimal hours = 0;
            for (var d = per.Start; d <= per.End; d = d.AddDays(1))
            {
                if (calendar.IsWorkingDay(d)) n++;
                if (calendar.Entry(d) is { DayType: WorkCalendarValues.Holiday }) off++;
                hours += calendar.Hours(d);
            }
            return new WorkloadPeriod(per.Start, per.End, n, hours, off);
        }).ToList();
        return new WorkloadView(q.From, q.To, granularity, clock.Today, capacityDto, periodDtos, result, await repo.HrLinkedAsync(me.TenantId), truncated,
            calendar.Between(q.From, q.To));
    }
}

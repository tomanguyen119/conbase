using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Construction;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Work;

// Work Management phase 4 (V087): task templates and recurring tasks. A template is a tree of tasks with relative day offsets; applying it – by a
// person or by the recurrence generator – creates REAL rows in prj.ProjectTask (same numbering, history, audit and notifications as a task created
// by hand). Templates are tenant-wide (managed with prj.task.config, used with prj.task.manage); recurrence rules belong to one project.

// ---- values ------------------------------------------------------------------------------------------------------------------------------

public static class TemplateValues
{
    public const int MaxItems = 200, MaxChecklist = 50, MaxOffset = 3650;
    public const string EntityName = "prj.TaskTemplate", RuleEntity = "prj.TaskRecurrence";
    public const string Daily = "DAILY", Weekly = "WEEKLY", Monthly = "MONTHLY";
    public static readonly string[] Frequencies = [Daily, Weekly, Monthly];
    public const string Active = "ACTIVE", Paused = "PAUSED", Ended = "ENDED";
    /// <summary>Occurrences one generator run may create for one rule (the horizon is at most 60 days).</summary>
    public const int MaxPerRun = 62;
}

// ---- DTOs --------------------------------------------------------------------------------------------------------------------------------

public sealed record TaskTemplateListItem(long Id, string TemplateName, string? Description, bool IsActive, int ItemCount, int ActiveRuleCount,
    string? CreatedByName, DateTime CreatedAt, string RowVersion);

public sealed record TaskTemplateHead(long Id, long TenantId, string TemplateName, string? Description, bool IsActive, long? SourceTaskId,
    string? CreatedByName, DateTime CreatedAt, string RowVersion);

/// <summary>A row of prj.TaskTemplateItem (column order = constructor).</summary>
public sealed record TaskTemplateItemRow(long Id, long? ParentItemId, string Title, string? Description, string Priority, decimal? EstimatedHours,
    int? StartOffsetDays, int? DueOffsetDays, bool RequiresApproval, int SortOrder);

public sealed record TaskTemplateItemDto(long Id, long? ParentItemId, string Title, string? Description, string Priority, decimal? EstimatedHours,
    int? StartOffsetDays, int? DueOffsetDays, bool RequiresApproval, int SortOrder, int Depth, IReadOnlyList<string> Checklist);

public sealed record TaskTemplateDetail(TaskTemplateHead Template, IReadOnlyList<TaskTemplateItemDto> Items, int ActiveRuleCount);

/// <summary>One task of the template. <c>Key</c> / <c>ParentKey</c> are the client's identifiers of the tree; a parent comes before its children.</summary>
public sealed record TaskTemplateItemInput(string Key, string? ParentKey, string Title, string? Description, string Priority, decimal? EstimatedHours,
    int? StartOffsetDays, int? DueOffsetDays, bool RequiresApproval, IReadOnlyList<string>? Checklist);

public sealed record TaskTemplateInput(string TemplateName, string? Description, bool IsActive, IReadOnlyList<TaskTemplateItemInput> Items,
    string? RowVersion = null);

public sealed record SaveTaskAsTemplateInput(string TemplateName, string? Description, bool IncludeSubtasks = true);

public sealed record TaskRecurrenceRunResult(int CreatedCount, TaskRecurrenceDetail Detail);

public sealed record ApplyTemplateInput(long ProjectId, DateOnly StartDate, long? AssigneeUserId);
public sealed record ApplyTemplateResult(long TemplateId, long ProjectId, int CreatedCount, IReadOnlyList<long> RootTaskIds, IReadOnlyList<string> TaskNos);

/// <summary>A task of an existing tree read for "save as template" (column order = constructor).</summary>
public sealed record TaskTreeRow(long Id, long? ParentTaskId, string Title, string? Description, string Priority, decimal? EstimatedHours,
    DateOnly? StartDate, DateOnly? DueDate, bool RequiresApproval, int SortOrder);

public sealed record TaskRecurrenceDto(long Id, long ProjectId, string ProjectCode, string ProjectName, long TemplateId, string TemplateName,
    bool TemplateActive, string RuleName, long? AssigneeUserId, string? AssigneeName, string Frequency, int IntervalCount, int? WeekDays, int? MonthDay,
    DateOnly StartDate, DateOnly? EndDate, int? MaxOccurrences, int LeadDays, string Status, int GeneratedCount, DateOnly? LastOccurrenceDate,
    DateTime? LastRunAt, string? LastRunNote, string? CreatedByName, DateTime CreatedAt, string RowVersion, string HolidayPolicy)
{
    /// <summary>The next date the rule would create (null when it has ended); filled by the service.</summary>
    public DateOnly? NextOccurrence { get; init; }
}

public sealed record TaskRecurrenceInput(long ProjectId, long TemplateId, string RuleName, long? AssigneeUserId, string Frequency, int IntervalCount,
    int? WeekDays, int? MonthDay, DateOnly StartDate, DateOnly? EndDate, int? MaxOccurrences, int LeadDays, string? RowVersion = null,
    string? HolidayPolicy = null);

public sealed record TaskRecurrenceStatusInput(string? RowVersion);

/// <summary>An occurrence created; <see cref="TaskDate"/> = the date its tasks were created for when the holiday policy shifted it (V092).</summary>
public sealed record TaskOccurrenceDto(DateOnly OccurrenceDate, int TaskCount, DateTime CreatedAt, long? FirstTaskId, string? FirstTaskNo, DateOnly? TaskDate);
/// <summary><see cref="Upcoming"/>: the next scheduled dates that will create tasks; <see cref="Plan"/>: the next scheduled dates resolved against the
/// working calendar (shifted / skipped, with the reason).</summary>
public sealed record TaskRecurrenceDetail(TaskRecurrenceDto Rule, IReadOnlyList<TaskOccurrenceDto> Occurrences, IReadOnlyList<DateOnly> Upcoming,
    IReadOnlyList<RecurrencePlanDay> Plan);

/// <summary>What the generator needs of a rule, read under an update lock (column order = constructor).</summary>
public sealed record RecurrenceRunRow(long Id, long TenantId, long CompanyId, long ProjectId, long TemplateId, string RuleName, long? AssigneeUserId,
    string Frequency, int IntervalCount, int? WeekDays, int? MonthDay, DateOnly StartDate, DateOnly? EndDate, int? MaxOccurrences, int LeadDays,
    string Status, long? CreatedBy, long? UpdatedBy, string HolidayPolicy);

// ---- recurrence date maths ---------------------------------------------------------------------------------------------------------------

/// <summary>
/// Dates of a recurrence rule, on the business calendar (dates, no clock time – "today" is <see cref="IClock.Today"/>, Asia/Ho_Chi_Minh).
/// DAILY: start + k·N days. WEEKLY: the chosen week days of every N-th week, weeks counted from the Monday of the start's week.
/// MONTHLY: day D of every N-th month from the start's month; a month without day D uses its last day (31 → 30 April, 28/29 February).
/// Nothing before the start date, nothing after the end date.
/// </summary>
public static class RecurrenceMath
{
    public sealed record Rule(string Frequency, int Interval, int? WeekDays, int? MonthDay, DateOnly Start, DateOnly? End);

    public const int Monday = 1, Tuesday = 2, Wednesday = 4, Thursday = 8, Friday = 16, Saturday = 32, Sunday = 64;

    public static int Bit(DayOfWeek d) => d == DayOfWeek.Sunday ? Sunday : 1 << ((int)d - 1);

    /// <summary>The rule's dates in [from, to], in order.</summary>
    public static IEnumerable<DateOnly> Between(Rule r, DateOnly from, DateOnly to)
    {
        if (r.Interval < 1) throw new ArgumentOutOfRangeException(nameof(r), "Interval must be at least 1.");
        var last = r.End is { } e && e < to ? e : to;
        var first = from > r.Start ? from : r.Start;
        if (first > last) yield break;
        switch (r.Frequency)
        {
            case TemplateValues.Daily:
            {
                // first k with start + k·N ≥ first
                var gap = first.DayNumber - r.Start.DayNumber;
                var k = (gap + r.Interval - 1) / r.Interval;
                for (var d = r.Start.AddDays(k * r.Interval); d <= last; d = d.AddDays(r.Interval)) yield return d;
                break;
            }
            case TemplateValues.Weekly:
            {
                var mask = r.WeekDays ?? 0;
                if (mask is < 1 or > 127) yield break;
                var monday0 = r.Start.AddDays(-(((int)r.Start.DayOfWeek + 6) % 7));
                var weeks = (first.DayNumber - monday0.DayNumber) / 7;
                var w = weeks / r.Interval * r.Interval;
                for (var monday = monday0.AddDays(7 * w); monday <= last; monday = monday.AddDays(7 * r.Interval))
                    for (var i = 0; i < 7; i++)
                    {
                        var d = monday.AddDays(i);
                        if (d < first || d > last) continue;
                        if ((mask & Bit(d.DayOfWeek)) != 0) yield return d;
                    }
                break;
            }
            case TemplateValues.Monthly:
            {
                var day = r.MonthDay ?? 0;
                if (day is < 1 or > 31) yield break;
                var months = (first.Year - r.Start.Year) * 12 + first.Month - r.Start.Month;
                var k = Math.Max(0, months / r.Interval * r.Interval);
                for (; ; k += r.Interval)
                {
                    var m = new DateOnly(r.Start.Year, r.Start.Month, 1).AddMonths(k);
                    if (m > last) yield break;
                    var d = new DateOnly(m.Year, m.Month, Math.Min(day, DateTime.DaysInMonth(m.Year, m.Month)));
                    if (d > last) yield break;
                    if (d >= first) yield return d;
                }
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(r), $"Unknown frequency {r.Frequency}.");
        }
    }

    /// <summary>
    /// The dates one generator run must create: from today (missed past dates are never created afterwards) up to today + lead days, at most
    /// <paramref name="remaining"/> of them (MaxOccurrences − occurrences already created; null = no limit) and at most <see cref="TemplateValues.MaxPerRun"/>.
    /// </summary>
    public static IReadOnlyList<DateOnly> DueDates(Rule r, DateOnly today, int leadDays, int? remaining) =>
        DuePlan(r, today, leadDays, remaining, WorkCalendarValues.Keep, null).Select(p => p.Scheduled).ToList();

    /// <summary>
    /// <see cref="DueDates(Rule, DateOnly, int, int?)"/> resolved with the rule's holiday policy (V092): skipped dates are left out before the count
    /// is applied (a skipped day is not an occurrence); a shifted date keeps its scheduled date as the idempotency key and carries the task date.
    /// </summary>
    public static IReadOnlyList<RecurrencePlanDay> DuePlan(Rule r, DateOnly today, int leadDays, int? remaining, string? policy, WorkCalendar? calendar)
    {
        if (remaining is <= 0) return [];
        var take = Math.Min(remaining ?? int.MaxValue, TemplateValues.MaxPerRun);
        return Between(r, today, today.AddDays(Math.Clamp(leadDays, 0, 60)))
            .Select(d => HolidayPolicy.Resolve(d, policy, calendar)).Where(p => !p.Skipped).Take(take).ToList();
    }

    /// <summary>The next <paramref name="count"/> dates on or after <paramref name="from"/> (for the screen), searching at most 3 years ahead.</summary>
    public static IReadOnlyList<DateOnly> Upcoming(Rule r, DateOnly from, int count) => Between(r, from, from.AddYears(3)).Take(count).ToList();

    /// <summary>The next <paramref name="count"/> scheduled dates resolved against the calendar (skipped ones included, marked).</summary>
    public static IReadOnlyList<RecurrencePlanDay> Plan(Rule r, DateOnly from, int count, string? policy, WorkCalendar? calendar) =>
        Between(r, from, from.AddYears(3)).Take(count).Select(d => HolidayPolicy.Resolve(d, policy, calendar)).ToList();
}

// ---- repository --------------------------------------------------------------------------------------------------------------------------

public interface ITaskTemplateRepository
{
    Task<IReadOnlyList<TaskTemplateListItem>> ListAsync(long tenantId, bool includeInactive, string? search);
    Task<TaskTemplateHead?> HeadAsync(long tenantId, long id);
    Task<IReadOnlyList<TaskTemplateItemRow>> ItemsAsync(long templateId);
    Task<IReadOnlyList<(long ItemId, string Title)>> ChecklistAsync(long templateId);
    Task<bool> NameTakenAsync(long tenantId, string name, long? exceptId);
    Task<int> ActiveRuleCountAsync(long templateId);
    Task<long> InsertTemplateAsync(long tenantId, string name, string? description, bool isActive, long? sourceTaskId, long userId);
    Task<bool> UpdateTemplateAsync(long id, string name, string? description, bool isActive, byte[]? rowVersion, long userId);
    /// <summary>Replaces the template's items: <paramref name="items"/> in order, each with the index of its parent in the same list.</summary>
    Task ReplaceItemsAsync(long tenantId, long templateId, IReadOnlyList<(TaskTemplateItemInput Item, int? ParentIndex)> items);
    Task<IReadOnlyList<TaskTreeRow>> TaskTreeAsync(long tenantId, long rootTaskId, bool includeSubtasks);
    Task<IReadOnlyList<(long TaskId, string Title)>> TaskChecklistsAsync(IReadOnlyCollection<long> taskIds);
    Task SetTaskOriginAsync(long taskId, long templateId, long? occurrenceId);

    Task<IReadOnlyList<TaskRecurrenceDto>> RulesAsync(long tenantId, long companyId, long? projectId, ProjectScope scope, long userId);
    Task<TaskRecurrenceDto?> RuleAsync(long tenantId, long companyId, long id);
    Task<long> InsertRuleAsync(long tenantId, long companyId, TaskRecurrenceInput i, long userId);
    Task<bool> UpdateRuleAsync(long id, TaskRecurrenceInput i, byte[]? rowVersion, long userId);
    Task<bool> SetRuleStatusAsync(long id, string status, byte[]? rowVersion, long userId);
    Task<IReadOnlyList<TaskOccurrenceDto>> OccurrencesAsync(long ruleId, int max);

    Task<IReadOnlyList<(long TenantId, long CompanyId)>> CompaniesWithActiveRulesAsync();
    Task<IReadOnlyList<long>> ActiveRuleIdsAsync(long tenantId, long companyId);
    /// <summary>Reads the rule with an update lock (inside the generator's transaction): two generators never work on one rule at once.</summary>
    Task<RecurrenceRunRow?> LockRuleAsync(long tenantId, long companyId, long id);
    Task<int> OccurrenceCountAsync(long ruleId);
    /// <summary>Records the occurrence (the idempotency key); null when it already exists.</summary>
    Task<long?> TryInsertOccurrenceAsync(long tenantId, long ruleId, DateOnly date, DateOnly? taskDate = null);
    Task SetOccurrenceTaskCountAsync(long occurrenceId, int count);
    Task MarkRunAsync(long ruleId, string status, string? note, DateTime runAt);
}

// ---- templates ---------------------------------------------------------------------------------------------------------------------------

public sealed class TaskTemplateService(ITaskTemplateRepository repo, IWorkTaskRepository tasks, IConstructionRepository projects, ICurrentUser me,
    IAuthorizationService authz, IDbSession db, IAuditService audit, INumberingService numbering, INotificationService notifications)
{
    private static readonly string[] OpenProject = [ProjectStatus.Planning, ProjectStatus.Active];
    private const string Conflict = "Mẫu công việc vừa được người khác cập nhật. Tải lại rồi thử lại.";

    internal static byte[]? Rv(string? rowVersion) => string.IsNullOrWhiteSpace(rowVersion) ? null : Convert.FromBase64String(rowVersion);

    /// <summary>Templates are tenant-wide: listing needs the right to create tasks (or to configure).</summary>
    private async Task EnsureUseAsync()
    {
        if (await authz.HasPermissionAsync(Permissions.WorkTask.Config)) return;
        await authz.EnsurePermissionAsync(Permissions.WorkTask.Manage);
    }

    public async Task<IReadOnlyList<TaskTemplateListItem>> ListAsync(bool includeInactive, string? search)
    {
        await EnsureUseAsync();
        // inactive templates are only for the people who maintain them
        var all = includeInactive && await authz.HasPermissionAsync(Permissions.WorkTask.Config);
        return await repo.ListAsync(me.TenantId, all, string.IsNullOrWhiteSpace(search) ? null : search.Trim());
    }

    public async Task<TaskTemplateDetail> GetAsync(long id)
    {
        await EnsureUseAsync();
        var h = await repo.HeadAsync(me.TenantId, id) ?? throw new NotFoundException("Mẫu công việc", id);
        if (!h.IsActive && !await authz.HasPermissionAsync(Permissions.WorkTask.Config)) throw new NotFoundException("Mẫu công việc", id);
        return await DetailAsync(h);
    }

    private async Task<TaskTemplateDetail> DetailAsync(TaskTemplateHead h)
    {
        var rows = await repo.ItemsAsync(h.Id);
        var checks = (await repo.ChecklistAsync(h.Id)).ToLookup(c => c.ItemId, c => c.Title);
        return new TaskTemplateDetail(h, Ordered(rows).Select(x => new TaskTemplateItemDto(x.Row.Id, x.Row.ParentItemId, x.Row.Title, x.Row.Description,
            x.Row.Priority, x.Row.EstimatedHours, x.Row.StartOffsetDays, x.Row.DueOffsetDays, x.Row.RequiresApproval, x.Row.SortOrder, x.Depth,
            checks[x.Row.Id].ToList())).ToList(), await repo.ActiveRuleCountAsync(h.Id));
    }

    /// <summary>Items in tree order (parent before children, siblings by sort order) with their depth (0 = top level).</summary>
    public static IReadOnlyList<(TaskTemplateItemRow Row, int Depth)> Ordered(IReadOnlyList<TaskTemplateItemRow> rows)
    {
        var children = rows.ToLookup(r => r.ParentItemId);
        var list = new List<(TaskTemplateItemRow, int)>();
        void Walk(long? parent, int depth)
        {
            foreach (var r in children[parent].OrderBy(r => r.SortOrder).ThenBy(r => r.Id))
            {
                list.Add((r, depth));
                Walk(r.Id, depth + 1);
            }
        }
        Walk(null, 0);
        return list;
    }

    /// <summary>Checks the tree and returns each item with the index of its parent; titles and texts trimmed.</summary>
    public static IReadOnlyList<(TaskTemplateItemInput Item, int? ParentIndex)> CleanItems(IReadOnlyList<TaskTemplateItemInput>? items)
    {
        if (items is not { Count: > 0 }) throw ValidationException.For("items", "Mẫu cần ít nhất một công việc.");
        if (items.Count > TemplateValues.MaxItems) throw ValidationException.For("items", $"Tối đa {TemplateValues.MaxItems} công việc trong một mẫu.");
        var index = new Dictionary<string, int>();
        var depth = new List<int>();
        var result = new List<(TaskTemplateItemInput, int?)>();
        for (var n = 0; n < items.Count; n++)
        {
            var i = items[n];
            var key = (i.Key ?? "").Trim();
            if (key.Length is 0 or > 64) throw ValidationException.For("items", $"Công việc thứ {n + 1}: thiếu mã dòng.");
            if (index.ContainsKey(key)) throw ValidationException.For("items", $"Mã dòng '{key}' bị trùng.");
            int? parent = null;
            if (!string.IsNullOrWhiteSpace(i.ParentKey))
            {
                if (!index.TryGetValue(i.ParentKey.Trim(), out var p))
                    throw ValidationException.For("items", $"Công việc '{i.Title}': công việc cha phải đứng trước công việc con.");
                parent = p;
            }
            var d = parent is { } pi ? depth[pi] + 1 : 0;
            if (d >= TaskValues.MaxDepth) throw ValidationException.For("items", $"Tối đa {TaskValues.MaxDepth} cấp công việc con.");
            if (!TaskValues.Priorities.Contains(i.Priority)) throw ValidationException.For("items", $"Công việc '{i.Title}': mức ưu tiên không hợp lệ.");
            if (i.EstimatedHours is < 0 or > 100000) throw ValidationException.For("items", $"Công việc '{i.Title}': giờ ước tính không hợp lệ.");
            foreach (var o in new[] { i.StartOffsetDays, i.DueOffsetDays })
                if (o is < 0 or > TemplateValues.MaxOffset)
                    throw ValidationException.For("items", $"Công việc '{i.Title}': số ngày phải từ 0 đến {TemplateValues.MaxOffset}.");
            if (i.StartOffsetDays is { } s && i.DueOffsetDays is { } du && s > du)
                throw ValidationException.For("items", $"Công việc '{i.Title}': ngày hạn phải sau ngày bắt đầu.");
            var checklist = (i.Checklist ?? []).Select(c => (c ?? "").Trim()).Where(c => c.Length > 0).ToList();
            if (checklist.Count > TemplateValues.MaxChecklist) throw ValidationException.For("items", $"Tối đa {TemplateValues.MaxChecklist} mục kiểm tra cho một công việc.");
            if (checklist.Any(c => c.Length > 500)) throw ValidationException.For("items", "Mục kiểm tra tối đa 500 ký tự.");
            index[key] = n;
            depth.Add(d);
            result.Add((i with
            {
                Key = key,
                Title = AdminService.Required(i.Title, "items", 255),
                Description = AdminService.Optional(i.Description, "items", 20000),
                Checklist = checklist,
            }, parent));
        }
        return result;
    }

    private async Task<(string Name, string? Description)> CleanHeadAsync(string name, string? description, long? selfId)
    {
        var n = AdminService.Required(name, "templateName", 200);
        if (await repo.NameTakenAsync(me.TenantId, n, selfId)) throw ValidationException.For("templateName", "Đã có mẫu công việc cùng tên.");
        return (n, AdminService.Optional(description, "description", 2000));
    }

    public async Task<TaskTemplateDetail> CreateAsync(TaskTemplateInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTask.Config);
        var (name, description) = await CleanHeadAsync(input.TemplateName, input.Description, null);
        var items = CleanItems(input.Items);
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertTemplateAsync(me.TenantId, name, description, input.IsActive, null, me.UserId);
            await repo.ReplaceItemsAsync(me.TenantId, newId, items);
            await audit.WriteAsync("CREATE", TemplateValues.EntityName, newId, null, new { name, description, input.IsActive, items = items.Select(x => x.Item) });
            return newId;
        });
        return await DetailAsync((await repo.HeadAsync(me.TenantId, id))!);
    }

    public async Task<TaskTemplateDetail> UpdateAsync(long id, TaskTemplateInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTask.Config);
        var h = await repo.HeadAsync(me.TenantId, id) ?? throw new NotFoundException("Mẫu công việc", id);
        var (name, description) = await CleanHeadAsync(input.TemplateName, input.Description, id);
        var items = CleanItems(input.Items);
        if (h.IsActive && !input.IsActive && await repo.ActiveRuleCountAsync(id) is > 0 and var n)
            throw new BusinessRuleException("TEMPLATE_IN_USE", $"Mẫu đang được dùng bởi {n} quy tắc lặp đang chạy – tạm dừng hoặc kết thúc các quy tắc đó trước.");
        var before = await DetailAsync(h);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.UpdateTemplateAsync(id, name, description, input.IsActive, Rv(input.RowVersion), me.UserId))
                throw new ConflictException(Conflict, "CONCURRENCY_CONFLICT");
            // tasks already created keep their own copy; only future applications use the new items
            await repo.ReplaceItemsAsync(me.TenantId, id, items);
            await audit.WriteAsync("UPDATE", TemplateValues.EntityName, id, before, new { name, description, input.IsActive, items = items.Select(x => x.Item) });
        });
        return await DetailAsync((await repo.HeadAsync(me.TenantId, id))!);
    }

    /// <summary>"Lưu thành mẫu": copies a task (and its open or finished sub-tasks, never cancelled ones) with dates made relative to its start.</summary>
    public async Task<TaskTemplateDetail> SaveFromTaskAsync(long taskId, SaveTaskAsTemplateInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTask.Config);
        await authz.EnsurePermissionAsync(Permissions.WorkTask.View);
        var h = await tasks.HeadAsync(me.TenantId, me.CompanyId, taskId, me.UserId) ?? throw new NotFoundException("Công việc", taskId);
        if (h.AssigneeUserId != me.UserId && h.MyRoles.Count == 0) await authz.EnsureProjectAccessAsync(h.ProjectId, Permissions.WorkTask.View);
        var (name, description) = await CleanHeadAsync(input.TemplateName, input.Description, null);
        var tree = await repo.TaskTreeAsync(me.TenantId, taskId, input.IncludeSubtasks);
        if (tree.Count == 0) throw new NotFoundException("Công việc", taskId);
        if (tree.Count > TemplateValues.MaxItems) throw ValidationException.For("includeSubtasks", $"Công việc có hơn {TemplateValues.MaxItems} việc con – không lưu thành mẫu được.");
        // the base date: the earliest start (or due) date of the tree; tasks without dates stay without dates
        var dated = tree.SelectMany(t => new[] { t.StartDate, t.DueDate }).Where(d => d is not null).Select(d => d!.Value).ToList();
        var base0 = dated.Count > 0 ? dated.Min() : (DateOnly?)null;
        int? Off(DateOnly? d) => d is { } v && base0 is { } b ? Math.Min(v.DayNumber - b.DayNumber, TemplateValues.MaxOffset) : null;
        var checks = (await repo.TaskChecklistsAsync(tree.Select(t => t.Id).ToList())).ToLookup(c => c.TaskId, c => c.Title);
        var inputs = new List<TaskTemplateItemInput>();
        void Walk(long? parent, bool root)
        {
            foreach (var t in tree.Where(t => root ? t.Id == taskId : t.ParentTaskId == parent).OrderBy(t => t.SortOrder).ThenBy(t => t.Id))
            {
                inputs.Add(new TaskTemplateItemInput($"t{t.Id}", root ? null : $"t{parent}", t.Title, t.Description, t.Priority, t.EstimatedHours,
                    Off(t.StartDate), Off(t.DueDate), t.RequiresApproval, checks[t.Id].Take(TemplateValues.MaxChecklist).ToList()));
                Walk(t.Id, false);
            }
        }
        Walk(null, true);
        var items = CleanItems(inputs);
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertTemplateAsync(me.TenantId, name, description, true, taskId, me.UserId);
            await repo.ReplaceItemsAsync(me.TenantId, newId, items);
            await audit.WriteAsync("CREATE_FROM_TASK", TemplateValues.EntityName, newId, null, new { name, sourceTaskId = taskId, h.TaskNo, count = items.Count });
            return newId;
        });
        return await DetailAsync((await repo.HeadAsync(me.TenantId, id))!);
    }

    /// <summary>
    /// Creates the template's tasks in a project, all or nothing (one transaction): dates = <c>StartDate</c> + offsets. The caller needs
    /// prj.task.manage in the project's scope and the project must be open – the same rules as creating a task by hand.
    /// </summary>
    public async Task<ApplyTemplateResult> ApplyAsync(long templateId, ApplyTemplateInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTask.Manage);
        var h = await repo.HeadAsync(me.TenantId, templateId) ?? throw new NotFoundException("Mẫu công việc", templateId);
        if (!h.IsActive) throw new BusinessRuleException("TEMPLATE_INACTIVE", "Mẫu công việc đã ngừng sử dụng.");
        var p = await projects.ProjectAsync(me.TenantId, me.CompanyId, input.ProjectId) ?? throw new NotFoundException("Dự án", input.ProjectId);
        await authz.EnsureProjectAccessAsync(input.ProjectId, Permissions.WorkTask.Manage);
        if (!OpenProject.Contains(p.Status)) throw new BusinessRuleException("PROJECT_NOT_OPEN", "Dự án không ở trạng thái đang thực hiện.");
        if (input.StartDate.Year is < 2000 or > 2100) throw ValidationException.For("startDate", "Ngày bắt đầu không hợp lệ.");
        if (input.AssigneeUserId is { } a && !await projects.InternalUserAsync(me.TenantId, a)) throw ValidationException.For("assigneeUserId", "Người thực hiện không hợp lệ.");
        var rows = await repo.ItemsAsync(templateId);
        if (rows.Count == 0) throw new BusinessRuleException("TEMPLATE_EMPTY", "Mẫu công việc không có công việc nào.");
        var created = await db.InTransactionAsync(async () =>
        {
            var list = await MaterializeAsync(templateId, rows, input.ProjectId, input.StartDate, input.AssigneeUserId, me.UserId, null, notifySelf: false);
            await audit.WriteAsync("APPLY", TemplateValues.EntityName, templateId, null,
                new { input.ProjectId, input.StartDate, input.AssigneeUserId, taskIds = list.Select(c => c.Id) });
            return list;
        });
        return new ApplyTemplateResult(templateId, input.ProjectId, created.Count, created.Where(c => c.Root).Select(c => c.Id).ToList(),
            created.Select(c => c.TaskNo).ToList());
    }

    /// <summary>
    /// Creates the tasks of a template (inside the caller's transaction) under the current identity's tenant/company: numbering, first status of
    /// the workflow, history, checklist, origin, audit, and one notification per created task to its assignee.
    /// </summary>
    internal async Task<IReadOnlyList<(long Id, string TaskNo, bool Root)>> MaterializeAsync(long templateId, IReadOnlyList<TaskTemplateItemRow> rows,
        long projectId, DateOnly baseDate, long? assignee, long actorUserId, long? occurrenceId, bool notifySelf)
    {
        if (db.Transaction is null) throw new InvalidOperationException("Templates are applied inside a transaction.");
        var statuses = await tasks.StatusesAsync(me.TenantId);
        if (statuses.Count == 0)
        {
            await tasks.SeedDefaultStatusesAsync(me.TenantId, actorUserId);
            statuses = await tasks.StatusesAsync(me.TenantId);
        }
        var start = statuses.Single(s => s.IsDefault);
        var checks = (await repo.ChecklistAsync(templateId)).ToLookup(c => c.ItemId, c => c.Title);
        var ids = new Dictionary<long, long>();
        var created = new List<(long, string, bool)>();
        foreach (var (row, _) in Ordered(rows))
        {
            DateOnly? Day(int? off) => off is { } o ? baseDate.AddDays(o) : null;
            var input = new TaskInput(projectId, row.ParentItemId is { } pi ? ids[pi] : null, row.Title, row.Description, row.Priority, assignee, null,
                Day(row.StartOffsetDays), Day(row.DueOffsetDays), row.EstimatedHours, null, row.RequiresApproval);
            var no = await numbering.NextAsync("PROJECT_TASK", "CV");
            var id = await tasks.InsertAsync(me.TenantId, me.CompanyId, no, input, start.StatusCode, start.Category, actorUserId);
            ids[row.Id] = id;
            await repo.SetTaskOriginAsync(id, templateId, occurrenceId);
            await tasks.InsertHistoryAsync(me.TenantId, id, null, start.StatusCode, occurrenceId is null ? "Tạo từ mẫu" : "Tạo tự động theo lịch lặp", actorUserId);
            var n = 0;
            foreach (var c in checks[row.Id]) await tasks.InsertChecklistAsync(me.TenantId, id, c, (++n) * 10, actorUserId);
            await audit.WriteAsync("CREATE", TaskValues.EntityName, id, null, new { input, templateId, occurrenceId });
            if (assignee is { } a && (notifySelf || a != actorUserId))
                await notifications.NotifyOnceAsync(me.TenantId, [a], $"task:{id}:assigned:{a}", "TASK", $"Bạn được giao công việc {no}", row.Title,
                    TaskValues.EntityName, id);
            created.Add((id, no, row.ParentItemId is null));
        }
        return created;
    }
}

// ---- recurring tasks ---------------------------------------------------------------------------------------------------------------------

/// <summary>
/// Recurring tasks: a rule (template + project + assignee + schedule) and a generator run by <c>TaskRecurrenceScheduler</c> under the system
/// identity. The generator is idempotent: each occurrence is recorded under the unique key (rule, date) in the same transaction as its tasks, and
/// the rule row is locked while it runs – a rerun, a second instance or a crash part-way can never create an occurrence twice.
/// </summary>
public sealed class TaskRecurrenceService(ITaskTemplateRepository repo, TaskTemplateService templates, IConstructionRepository projects,
    ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit, IClock clock, SystemActor system, WorkCalendarService calendars)
{
    private static readonly string[] OpenProject = [ProjectStatus.Planning, ProjectStatus.Active];
    private const string Conflict = "Lịch lặp vừa được người khác cập nhật. Tải lại rồi thử lại.";

    private static RecurrenceMath.Rule Math0(TaskRecurrenceDto r) =>
        new(r.Frequency, r.IntervalCount, r.WeekDays, r.MonthDay, r.StartDate, r.EndDate);

    /// <summary>First date not created yet: never before today (no backfill), the start, or the day after the last occurrence created.</summary>
    private DateOnly NextFrom(TaskRecurrenceDto r)
    {
        var from = clock.Today > r.StartDate ? clock.Today : r.StartDate;
        return r.LastOccurrenceDate is { } last && last >= from ? last.AddDays(1) : from;
    }

    /// <summary>The working calendar of the caller's company over the whole horizon the screens look at (3 years of dates + a year to shift).</summary>
    private Task<WorkCalendar> ScreenCalendarAsync() => calendars.LoadAsync(me.TenantId, me.CompanyId, clock.Today, clock.Today.AddYears(4));

    /// <summary>Next scheduled date that creates tasks (a date the SKIP policy drops is not "next").</summary>
    private TaskRecurrenceDto WithNext(TaskRecurrenceDto r, WorkCalendar calendar) => r with
    {
        NextOccurrence = r.Status == TemplateValues.Ended || r.MaxOccurrences is { } m && r.GeneratedCount >= m ? null
            : RecurrenceMath.Between(Math0(r), NextFrom(r), NextFrom(r).AddYears(3))
                .Where(d => !HolidayPolicy.Resolve(d, r.HolidayPolicy, calendar).Skipped).Take(1).Cast<DateOnly?>().FirstOrDefault(),
    };

    public async Task<IReadOnlyList<TaskRecurrenceDto>> ListAsync(long? projectId)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTask.View);
        if (projectId is { } pid) await authz.EnsureProjectAccessAsync(pid, Permissions.WorkTask.View);
        var scope = await authz.GetProjectScopeAsync(Permissions.WorkTask.View);
        var rules = await repo.RulesAsync(me.TenantId, me.CompanyId, projectId, scope, me.UserId);
        var calendar = await ScreenCalendarAsync();
        return rules.Select(r => WithNext(r, calendar)).ToList();
    }

    private async Task<TaskRecurrenceDto> RuleAsync(long id, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var r = await repo.RuleAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Lịch lặp", id);
        await authz.EnsureProjectAccessAsync(r.ProjectId, permission);
        return r;
    }

    public async Task<TaskRecurrenceDetail> GetAsync(long id)
    {
        var r = await RuleAsync(id, Permissions.WorkTask.View);
        return await DetailAsync(r);
    }

    private async Task<TaskRecurrenceDetail> DetailAsync(TaskRecurrenceDto r)
    {
        var calendar = await ScreenCalendarAsync();
        r = WithNext(r, calendar);
        var left = r.MaxOccurrences is { } m ? Math.Max(0, m - r.GeneratedCount) : 5;
        var plan = r.NextOccurrence is null ? [] : RecurrenceMath.Plan(Math0(r), NextFrom(r), 12, r.HolidayPolicy, calendar);
        // the plan stops where the count runs out: skipped dates do not count
        var shown = new List<RecurrencePlanDay>();
        var kept = 0;
        foreach (var p in plan)
        {
            if (shown.Count >= 5 || kept >= left) break;
            shown.Add(p);
            if (!p.Skipped) kept++;
        }
        var upcoming = shown.Where(p => !p.Skipped).Select(p => p.Scheduled).ToList();
        return new TaskRecurrenceDetail(r, await repo.OccurrencesAsync(r.Id, 50), upcoming, shown);
    }

    private async Task<TaskRecurrenceInput> ValidateAsync(TaskRecurrenceInput i, TaskRecurrenceDto? current)
    {
        var name = AdminService.Required(i.RuleName, "ruleName", 200);
        var freq = (i.Frequency ?? "").Trim().ToUpperInvariant();
        if (!TemplateValues.Frequencies.Contains(freq)) throw ValidationException.For("frequency", "Tần suất phải là hằng ngày, hằng tuần hoặc hằng tháng.");
        var maxInterval = freq switch { TemplateValues.Daily => 365, TemplateValues.Weekly => 52, _ => 12 };
        if (i.IntervalCount < 1 || i.IntervalCount > maxInterval) throw ValidationException.For("intervalCount", $"Chu kỳ lặp phải từ 1 đến {maxInterval}.");
        int? week = null, day = null;
        if (freq == TemplateValues.Weekly)
        {
            if (i.WeekDays is not (>= 1 and <= 127)) throw ValidationException.For("weekDays", "Chọn ít nhất một ngày trong tuần.");
            week = i.WeekDays;
        }
        if (freq == TemplateValues.Monthly)
        {
            if (i.MonthDay is not (>= 1 and <= 31)) throw ValidationException.For("monthDay", "Ngày trong tháng phải từ 1 đến 31.");
            day = i.MonthDay;
        }
        if (i.StartDate.Year is < 2000 or > 2100) throw ValidationException.For("startDate", "Ngày bắt đầu không hợp lệ.");
        // a new rule (or a changed start) never begins in the past: past occurrences are never created
        if ((current is null || current.StartDate != i.StartDate) && i.StartDate < clock.Today)
            throw ValidationException.For("startDate", "Ngày bắt đầu không được ở quá khứ.");
        if (i.EndDate is { } e && e < i.StartDate) throw ValidationException.For("endDate", "Ngày kết thúc phải sau ngày bắt đầu.");
        if (i.EndDate is { } e2 && e2.Year > 2100) throw ValidationException.For("endDate", "Ngày kết thúc không hợp lệ.");
        if (i.MaxOccurrences is < 1 or > 1000) throw ValidationException.For("maxOccurrences", "Số lần lặp tối đa phải từ 1 đến 1000.");
        if (current is not null && i.MaxOccurrences is { } m && m < current.GeneratedCount)
            throw ValidationException.For("maxOccurrences", $"Đã tạo {current.GeneratedCount} lần – số lần tối đa không được nhỏ hơn.");
        if (i.LeadDays is < 0 or > 60) throw ValidationException.For("leadDays", "Số ngày tạo trước phải từ 0 đến 60.");
        if (i.AssigneeUserId is { } a && !await projects.InternalUserAsync(me.TenantId, a)) throw ValidationException.For("assigneeUserId", "Người thực hiện không hợp lệ.");
        var t = await repo.HeadAsync(me.TenantId, i.TemplateId) ?? throw ValidationException.For("templateId", "Mẫu công việc không tồn tại.");
        if (!t.IsActive) throw ValidationException.For("templateId", "Mẫu công việc đã ngừng sử dụng.");
        if ((await repo.ItemsAsync(t.Id)).Count == 0) throw ValidationException.For("templateId", "Mẫu công việc không có công việc nào.");
        var policy = (i.HolidayPolicy ?? current?.HolidayPolicy ?? WorkCalendarValues.Keep).Trim().ToUpperInvariant();
        if (!WorkCalendarValues.Policies.Contains(policy))
            throw ValidationException.For("holidayPolicy", "Khi rơi vào ngày nghỉ: chọn giữ nguyên, dời sang ngày làm việc kế tiếp hoặc bỏ qua.");
        var clean = i with { RuleName = name, Frequency = freq, WeekDays = week, MonthDay = day, HolidayPolicy = policy };
        if (!RecurrenceMath.Between(new RecurrenceMath.Rule(freq, clean.IntervalCount, week, day, clean.StartDate, clean.EndDate), clean.StartDate,
                clean.EndDate ?? clean.StartDate.AddYears(3)).Any())
            throw ValidationException.For("endDate", "Lịch lặp không có ngày nào trong khoảng đã chọn.");
        return clean;
    }

    public async Task<TaskRecurrenceDetail> CreateAsync(TaskRecurrenceInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTask.Manage);
        var p = await projects.ProjectAsync(me.TenantId, me.CompanyId, input.ProjectId) ?? throw new NotFoundException("Dự án", input.ProjectId);
        await authz.EnsureProjectAccessAsync(input.ProjectId, Permissions.WorkTask.Manage);
        if (!OpenProject.Contains(p.Status)) throw new BusinessRuleException("PROJECT_NOT_OPEN", "Dự án không ở trạng thái đang thực hiện.");
        var clean = await ValidateAsync(input, null);
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertRuleAsync(me.TenantId, me.CompanyId, clean, me.UserId);
            await audit.WriteAsync("CREATE", TemplateValues.RuleEntity, newId, null, clean);
            return newId;
        });
        return await DetailAsync((await repo.RuleAsync(me.TenantId, me.CompanyId, id))!);
    }

    public async Task<TaskRecurrenceDetail> UpdateAsync(long id, TaskRecurrenceInput input)
    {
        var r = await RuleAsync(id, Permissions.WorkTask.Manage);
        if (r.Status == TemplateValues.Ended) throw new BusinessRuleException("RECURRENCE_ENDED", "Lịch lặp đã kết thúc – không sửa được.");
        if (input.ProjectId != r.ProjectId) throw ValidationException.For("projectId", "Không chuyển lịch lặp sang dự án khác.");
        var clean = await ValidateAsync(input, r);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.UpdateRuleAsync(id, clean, TaskTemplateService.Rv(input.RowVersion), me.UserId)) throw new ConflictException(Conflict, "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("UPDATE", TemplateValues.RuleEntity, id, r, clean);
        });
        return await DetailAsync((await repo.RuleAsync(me.TenantId, me.CompanyId, id))!);
    }

    /// <summary>PAUSE (ACTIVE → PAUSED), RESUME (PAUSED → ACTIVE), END (ACTIVE / PAUSED → ENDED, final). Occurrences already created stay.</summary>
    public async Task<TaskRecurrenceDetail> SetStatusAsync(long id, string action, TaskRecurrenceStatusInput input)
    {
        var r = await RuleAsync(id, Permissions.WorkTask.Manage);
        var to = action switch
        {
            "pause" when r.Status == TemplateValues.Active => TemplateValues.Paused,
            "resume" when r.Status == TemplateValues.Paused => TemplateValues.Active,
            "end" when r.Status != TemplateValues.Ended => TemplateValues.Ended,
            "pause" or "resume" or "end" => throw new BusinessRuleException("RECURRENCE_STATUS", "Lịch lặp không ở trạng thái cho phép thao tác này."),
            _ => throw new NotFoundException("Thao tác", action),
        };
        if (to == TemplateValues.Active && !r.TemplateActive)
            throw new BusinessRuleException("TEMPLATE_INACTIVE", "Mẫu công việc đã ngừng sử dụng – không tiếp tục lịch lặp được.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetRuleStatusAsync(id, to, TaskTemplateService.Rv(input.RowVersion), me.UserId)) throw new ConflictException(Conflict, "CONCURRENCY_CONFLICT");
            await audit.WriteAsync(action.ToUpperInvariant(), TemplateValues.RuleEntity, id, new { r.Status }, new { Status = to });
        });
        return await DetailAsync((await repo.RuleAsync(me.TenantId, me.CompanyId, id))!);
    }

    /// <summary>
    /// "Tạo ngay": checks that the caller may manage the rule (prj.task.manage + project scope) and that it is ACTIVE. The run itself goes through
    /// the same idempotent generator as the scheduled job (system identity, own scope) – a later job pass creates nothing twice.
    /// </summary>
    public async Task<(long TenantId, long CompanyId)> AuthorizeRunNowAsync(long id)
    {
        var r = await RuleAsync(id, Permissions.WorkTask.Manage);
        if (r.Status != TemplateValues.Active) throw new BusinessRuleException("RECURRENCE_STATUS", "Chỉ lịch lặp đang chạy mới tạo ngay được.");
        return (me.TenantId, me.CompanyId);
    }

    // ---- generator (system job) --------------------------------------------------------------------------------------------------------

    public Task<IReadOnlyList<(long TenantId, long CompanyId)>> GeneratorCompaniesAsync()
    {
        if (!system.Active || system.UserId != 0) throw new ForbiddenException("Chỉ tác vụ hệ thống được tạo công việc lặp lại.");
        return repo.CompaniesWithActiveRulesAsync();
    }

    public async Task<IReadOnlyList<long>> GeneratorRulesAsync()
    {
        if (!system.Active || system.UserId != 0) throw new ForbiddenException("Chỉ tác vụ hệ thống được tạo công việc lặp lại.");
        return await repo.ActiveRuleIdsAsync(system.TenantId, system.CompanyId);
    }

    /// <summary>
    /// Generates the due occurrences of one rule in ONE transaction (the rule row is locked first). Skips – and records why – a rule whose project
    /// is not open or whose template is inactive; ends a rule that has reached its end date or its count. Returns the number of tasks created.
    /// </summary>
    public async Task<int> GenerateRuleAsync(long ruleId)
    {
        if (!system.Active || system.UserId != 0) throw new ForbiddenException("Chỉ tác vụ hệ thống được tạo công việc lặp lại.");
        return await db.InTransactionAsync(async () =>
        {
            var r = await repo.LockRuleAsync(system.TenantId, system.CompanyId, ruleId);
            if (r is null || r.Status != TemplateValues.Active) return 0;
            var today = clock.Today;
            var now = clock.UtcNow;
            var rule = new RecurrenceMath.Rule(r.Frequency, r.IntervalCount, r.WeekDays, r.MonthDay, r.StartDate, r.EndDate);
            var done = await repo.OccurrenceCountAsync(r.Id);
            if (r.MaxOccurrences is { } max && done >= max || r.EndDate is { } end && end < today)
            {
                await repo.MarkRunAsync(r.Id, TemplateValues.Ended, "Đã đủ số lần hoặc đã qua ngày kết thúc.", now);
                await audit.WriteAsync("END", TemplateValues.RuleEntity, r.Id, null, new { reason = "COMPLETED", done });
                return 0;
            }
            var p = await projects.ProjectAsync(r.TenantId, r.CompanyId, r.ProjectId);
            if (p is null || !OpenProject.Contains(p.Value.Status))
            {
                await repo.MarkRunAsync(r.Id, r.Status, "Bỏ qua: dự án không ở trạng thái đang thực hiện.", now);
                return 0;
            }
            var t = await repo.HeadAsync(r.TenantId, r.TemplateId);
            var rows = t is { IsActive: true } ? await repo.ItemsAsync(t.Id) : [];
            if (rows.Count == 0)
            {
                await repo.MarkRunAsync(r.Id, r.Status, "Bỏ qua: mẫu công việc đã ngừng sử dụng hoặc không có công việc.", now);
                return 0;
            }
            var actor = r.CreatedBy ?? r.UpdatedBy ?? throw new InvalidOperationException("A recurrence rule without its author.");
            long? assignee = r.AssigneeUserId is { } a && await projects.InternalUserAsync(r.TenantId, a) ? a : null;
            var note = r.AssigneeUserId is not null && assignee is null ? "Người thực hiện không còn hiệu lực – công việc được tạo không có người thực hiện." : null;
            var created = 0;
            // the working calendar of the rule's company (V092); KEEP never looks at it
            var calendar = r.HolidayPolicy == WorkCalendarValues.Keep ? null
                : await calendars.LoadAsync(r.TenantId, r.CompanyId, today, today.AddDays(r.LeadDays + 400));
            if (calendar is not null)
            {
                var skipped = RecurrenceMath.Between(rule, today, today.AddDays(Math.Clamp(r.LeadDays, 0, 60)))
                    .Select(d => HolidayPolicy.Resolve(d, r.HolidayPolicy, calendar)).Where(p => p.Skipped).Take(3)
                    .Select(p => $"{p.Scheduled:dd/MM/yyyy} ({p.Reason})").ToList();
                if (skipped.Count > 0) note = (note is null ? "" : note + " ") + "Bỏ qua ngày nghỉ: " + string.Join(", ", skipped) + ".";
            }
            foreach (var plan in RecurrenceMath.DuePlan(rule, today, r.LeadDays, r.MaxOccurrences is { } m2 ? m2 - done : null, r.HolidayPolicy, calendar))
            {
                var date = plan.Scheduled;
                var taskDate = plan.TaskDate ?? date;
                // the idempotency key stays the scheduled date: a shifted occurrence is never created a second time, even if the calendar changes
                var occ = await repo.TryInsertOccurrenceAsync(r.TenantId, r.Id, date, taskDate != date ? taskDate : null);
                if (occ is null) continue; // already generated (rerun / other instance): never twice
                var tasks = await templates.MaterializeAsync(t!.Id, rows, r.ProjectId, taskDate, assignee, actor, occ, notifySelf: true);
                await repo.SetOccurrenceTaskCountAsync(occ.Value, tasks.Count);
                await audit.WriteAsync("GENERATE", TemplateValues.RuleEntity, r.Id, null,
                    new { date, taskDate, plan.Reason, occurrenceId = occ, taskIds = tasks.Select(x => x.Id) });
                created += tasks.Count;
            }
            var after = await repo.OccurrenceCountAsync(r.Id);
            var finished = r.MaxOccurrences is { } m3 && after >= m3 || r.EndDate is { } e3 && e3 <= today.AddDays(r.LeadDays);
            await repo.MarkRunAsync(r.Id, finished ? TemplateValues.Ended : r.Status, note is { Length: > 300 } ? note[..299] + "…" : note, now);
            return created;
        });
    }
}

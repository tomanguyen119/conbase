using System.Text.RegularExpressions;
using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Construction;
using Conbase.Application.Documents;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Work;

// ---- values ------------------------------------------------------------------------------------------------------------------------------

public static class TaskValues
{
    public const string Todo = "TODO", InProgress = "IN_PROGRESS", Done = "DONE", Cancelled = "CANCELLED";
    public static readonly string[] Categories = [Todo, InProgress, Done, Cancelled];
    public static readonly string[] Open = [Todo, InProgress];
    public static readonly string[] Priorities = ["LOW", "MEDIUM", "HIGH", "URGENT"];
    public const string Collaborator = "COLLABORATOR", Watcher = "WATCHER", Approver = "APPROVER";
    public static readonly string[] MemberRoles = [Collaborator, Watcher, Approver];
    public const string EntityName = "prj.ProjectTask";
    public const int MaxDepth = 5;
    /// <summary>Attachments of a task: office documents, PDF, images, drawings, archives.</summary>
    public static readonly string[] AttachmentExtensions =
        [".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".txt", ".csv", ".jpg", ".jpeg", ".png", ".webp", ".dwg", ".dxf", ".zip"];

    /// <summary>The workflow a tenant starts with (also created by V084 for existing tenants).</summary>
    public static readonly (string Code, string Name, string Category, int Sort, bool IsDefault)[] DefaultStatuses =
    [
        ("TODO", "Cần làm", Todo, 10, true), ("IN_PROGRESS", "Đang làm", InProgress, 20, false), ("REVIEW", "Chờ kiểm tra", InProgress, 30, false),
        ("DONE", "Hoàn thành", Done, 40, false), ("CANCELLED", "Đã hủy", Cancelled, 50, false),
    ];
}

// ---- DTOs --------------------------------------------------------------------------------------------------------------------------------

public sealed record TaskStatusDto(long Id, string StatusCode, string StatusName, string Category, int SortOrder, int? WipLimit, bool IsDefault, bool IsActive);
public sealed record TaskTransitionDto(string FromStatusCode, string ToStatusCode);
public sealed record TaskWorkflowDto(IReadOnlyList<TaskStatusDto> Statuses, IReadOnlyList<TaskTransitionDto> Transitions);
public sealed record TaskStatusInput(string StatusCode, string StatusName, string Category, int SortOrder, int? WipLimit, bool IsDefault, bool IsActive);
public sealed record TaskWorkflowInput(IReadOnlyList<TaskStatusInput> Statuses, IReadOnlyList<TaskTransitionDto>? Transitions);

public sealed record TaskListItem(long Id, string? TaskNo, long ProjectId, string ProjectCode, string ProjectName, long? ParentTaskId, string Title,
    string Priority, string StatusCode, string StatusName, string Category, long? AssigneeUserId, string? AssigneeName, DateOnly? StartDate,
    DateOnly? DueDate, decimal ProgressPercent, decimal? EstimatedHours, int SubtaskCount, int SubtaskDone, int ChecklistTotal, int ChecklistDone,
    int CommentCount, bool Overdue, int SortOrder, bool RequiresApproval, string? MyRole, string RowVersion);

public sealed record TaskMemberDto(long Id, long UserId, string FullName, string MemberRole);
public sealed record TaskChecklistItemDto(long Id, string Title, bool IsDone, string? DoneByName, DateTime? DoneAt, int SortOrder, string RowVersion);
public sealed record TaskHistoryDto(long Id, string? FromStatusCode, string ToStatusCode, string? Note, string ChangedByName, DateTime ChangedAt);
public sealed record TaskCommentDto(long Id, string Body, long CreatedBy, string CreatedByName, DateTime CreatedAt, DateTime? EditedAt);
public sealed record TaskAttachmentDto(long DocumentId, string DocumentNo, string Title, string FileName, long FileSize, string? CreatedByName, DateTime CreatedAt);

public sealed record TaskCore(long Id, string? TaskNo, long ProjectId, string ProjectCode, string ProjectName, long? ParentTaskId, string? ParentTitle,
    string Title, string? Description, string Priority, string StatusCode, string StatusName, string Category, long? AssigneeUserId, string? AssigneeName,
    long? WbsItemId, string? WbsCode, string? WbsName, DateOnly? StartDate, DateOnly? DueDate, DateOnly? ActualStart, DateTime? CompletedAt,
    decimal ProgressPercent, decimal? EstimatedHours, DateTime? ReminderAt, bool RequiresApproval, bool IsMilestone, long? CreatedBy, string? CreatedByName,
    DateTime CreatedAt, bool Overdue, string RowVersion);

/// <summary>What the caller may do with this task – the server enforces the same rules; the screen only hides what would be refused.</summary>
public sealed record TaskAbilities(bool CanEdit, bool CanWork, bool CanComment, bool CanApprove);

public sealed record TaskDetail(TaskCore Task, TaskAbilities Can, IReadOnlyList<TaskMemberDto> Members, IReadOnlyList<TaskChecklistItemDto> Checklist,
    IReadOnlyList<TaskListItem> Subtasks, IReadOnlyList<TaskHistoryDto> History, IReadOnlyList<TaskCommentDto> Comments,
    IReadOnlyList<TaskAttachmentDto> Attachments, IReadOnlyList<string> AllowedStatusCodes);

public sealed record TaskBoardColumn(TaskStatusDto Status, int Count, bool OverLimit);
public sealed record TaskBoard(long ProjectId, string? ProjectLabel, IReadOnlyList<TaskBoardColumn> Columns, IReadOnlyList<TaskListItem> Items, bool Truncated);

public sealed record MyWorkSummary(int Open, int Overdue, int DueToday, int DueThisWeek, int NoDueDate, int Watching);
public sealed record MyWork(MyWorkSummary Summary, IReadOnlyList<TaskListItem> Items);

public sealed record TaskInput(long ProjectId, long? ParentTaskId, string Title, string? Description, string Priority, long? AssigneeUserId,
    long? WbsItemId, DateOnly? StartDate, DateOnly? DueDate, decimal? EstimatedHours, DateTime? ReminderAt, bool RequiresApproval,
    string? StatusCode = null, string? RowVersion = null, bool IsMilestone = false);
public sealed record TaskStatusChangeInput(string StatusCode, string? Note, string? RowVersion, int? SortOrder = null);
public sealed record TaskProgressInput(decimal ProgressPercent, string? RowVersion);
public sealed record TaskMemberInput(long UserId, string MemberRole);
public sealed record TaskChecklistInput(string Title, bool? IsDone, string? RowVersion);
public sealed record TaskCommentInput(string Body, IReadOnlyList<long>? MentionUserIds, string? ClientRequestId);
public sealed record TaskDeleteInput(string? RowVersion);

public sealed class TaskQuery : ListQuery
{
    public long? ProjectId { get; set; }
    public long? AssigneeUserId { get; set; }
    /// <summary>Only tasks the caller is assigned to or a member of.</summary>
    public bool Mine { get; set; }
    public string? StatusCode { get; set; }
    public string? Category { get; set; }
    public string? Priority { get; set; }
    public bool Overdue { get; set; }
    public bool OpenOnly { get; set; }
    public bool TopLevelOnly { get; set; }
    public long? ParentTaskId { get; set; }
    public DateOnly? DueFrom { get; set; }
    public DateOnly? DueTo { get; set; }
}

/// <summary>The few fields every access decision needs, plus the caller's own roles on the task.</summary>
public sealed record TaskHead(long Id, long TenantId, long CompanyId, long ProjectId, string? TaskNo, string Title, long? ParentTaskId, string StatusCode,
    string Category, long? AssigneeUserId, bool RequiresApproval, DateOnly? DueDate, DateTime? ReminderAt, long? CreatedBy, string RowVersion)
{
    public IReadOnlyList<string> MyRoles { get; init; } = [];
    public bool Involved(long userId) => AssigneeUserId == userId || MyRoles.Any(r => r != TaskValues.Watcher);
    public bool Watching => MyRoles.Contains(TaskValues.Watcher);
}

public sealed record TaskReminderRow(long TaskId, long TenantId, long CompanyId, string? TaskNo, string Title, long? AssigneeUserId, DateOnly? DueDate,
    DateTime? ReminderAt);

// ---- repository --------------------------------------------------------------------------------------------------------------------------

public interface IWorkTaskRepository
{
    Task<IReadOnlyList<TaskStatusDto>> StatusesAsync(long tenantId);
    Task<IReadOnlyList<TaskTransitionDto>> TransitionsAsync(long tenantId);
    Task SeedDefaultStatusesAsync(long tenantId, long userId);
    Task UpsertStatusAsync(long tenantId, TaskStatusInput s, long userId);
    Task ReplaceTransitionsAsync(long tenantId, IReadOnlyList<TaskTransitionDto> transitions);
    Task<int> OpenTasksInStatusAsync(long tenantId, string statusCode);

    Task<TaskHead?> HeadAsync(long tenantId, long companyId, long id, long userId);
    Task<PagedResult<TaskListItem>> ListAsync(long tenantId, long companyId, TaskQuery q, ProjectScope scope, long userId, DateOnly today);
    Task<IReadOnlyList<TaskListItem>> MyOpenAsync(long tenantId, long companyId, long userId, DateOnly today, int max);
    Task<int> WatchingCountAsync(long tenantId, long companyId, long userId);
    Task<IReadOnlyList<TaskListItem>> BoardAsync(long tenantId, long projectId, long userId, DateOnly today, int max);
    Task<TaskCore?> CoreAsync(long tenantId, long id, DateOnly today);
    Task<IReadOnlyList<TaskMemberDto>> MembersAsync(long taskId);
    Task<IReadOnlyList<TaskChecklistItemDto>> ChecklistAsync(long taskId);
    Task<IReadOnlyList<TaskHistoryDto>> HistoryAsync(long taskId);
    Task<IReadOnlyList<TaskCommentDto>> CommentsAsync(long taskId);
    Task<IReadOnlyList<TaskAttachmentDto>> AttachmentsAsync(long tenantId, long taskId);
    Task<bool> AttachmentOfTaskAsync(long tenantId, long taskId, long documentId);

    Task<bool> WbsInProjectAsync(long projectId, long wbsItemId);
    /// <summary>W2-08 (D5): copies the WBS item's progress / actual dates onto the task and clears its hand-update mark.</summary>
    Task<bool> ResyncWbsAsync(long id, long userId);
    Task<int> DepthAsync(long taskId);
    Task<bool> IsDescendantAsync(long ancestorId, long candidateId);
    Task<int> OpenSubtasksAsync(long taskId);
    Task<int> SubtaskCountAsync(long taskId);
    Task<bool> HasApproverAsync(long taskId);
    Task<int> CountInStatusAsync(long projectId, string statusCode, long exceptTaskId);
    Task<string?> ProjectLabelAsync(long tenantId, long projectId);

    Task<long> InsertAsync(long tenantId, long companyId, string taskNo, TaskInput i, string statusCode, string category, long userId);
    Task<bool> UpdateAsync(long id, TaskInput i, bool reminderChanged, byte[]? rowVersion, long userId);
    Task<bool> SetStatusAsync(long id, string statusCode, string category, int? sortOrder, byte[]? rowVersion, long userId);
    Task<bool> SetProgressAsync(long id, decimal progress, byte[]? rowVersion, long userId);
    Task<bool> SoftDeleteAsync(long id, byte[]? rowVersion, long userId);
    Task<long> InsertHistoryAsync(long tenantId, long taskId, string? from, string to, string? note, long userId);

    Task<long?> MemberIdAsync(long taskId, long userId, string role);
    Task<long> InsertMemberAsync(long tenantId, long taskId, long userId, string role, long by);
    Task<TaskMemberDto?> MemberAsync(long taskId, long memberId);
    Task DeleteMemberAsync(long memberId);
    Task<IReadOnlyList<(long UserId, string Role)>> MemberRolesAsync(long taskId);

    Task<int> ChecklistCountAsync(long taskId);
    Task<long> InsertChecklistAsync(long tenantId, long taskId, string title, int sortOrder, long userId);
    Task<bool> ChecklistInTaskAsync(long taskId, long itemId);
    Task<bool> UpdateChecklistAsync(long itemId, string title, bool isDone, byte[]? rowVersion, long userId);
    Task DeleteChecklistAsync(long itemId);

    Task<long?> CommentByClientRequestAsync(long tenantId, string clientRequestId);
    Task<(long TaskId, long CreatedBy)?> CommentOwnerAsync(long commentId);
    Task<long> InsertCommentAsync(long tenantId, long taskId, string body, string? clientRequestId, long userId);
    Task<bool> InternalUsersAsync(long tenantId, IReadOnlyCollection<long> userIds);

    Task<IReadOnlyList<TaskReminderRow>> DueRemindersAsync(long tenantId, long companyId, DateTime now, int max);
    Task MarkReminderSentAsync(long taskId, DateTime sentAt);
    Task<IReadOnlyList<TaskReminderRow>> NewlyOverdueAsync(long tenantId, long companyId, DateOnly today, int max);
    Task MarkOverdueNotifiedAsync(long taskId, DateOnly today);
    Task<IReadOnlyList<(long TenantId, long CompanyId)>> CompaniesWithOpenTasksAsync();
}

// ---- service -----------------------------------------------------------------------------------------------------------------------------

/// <summary>
/// Work Management – tasks of projects (V084). Tasks live in the existing prj.ProjectTask; the status workflow is the tenant's own (statuses in
/// four fixed categories, optional allowed transitions, WIP limits). Every rule is enforced here, whatever the screen shows: project scope,
/// who may work on a task (assignee, collaborators, approvers, task managers), approval before DONE when the task requires it (never by the
/// assignee), no completion over open sub-tasks, optimistic concurrency on every change, audit, notifications that are never sent twice.
/// </summary>
public sealed class WorkTaskService(IWorkTaskRepository repo, IConstructionRepository projects, ICurrentUser me, IAuthorizationService authz,
    IDbSession db, IAuditService audit, INumberingService numbering, INotificationService notifications, IClock clock, DocumentService documents,
    SystemActor system)
{
    private static readonly string[] OpenProject = [ProjectStatus.Planning, ProjectStatus.Active];
    private static readonly Regex StatusCodeRx = new("^[A-Z][A-Z0-9_]{1,29}$", RegexOptions.Compiled);
    private static readonly Regex ClientRx = new("^[A-Za-z0-9_-]{8,64}$", RegexOptions.Compiled);
    private static readonly Regex MentionRx = new(@"@\[(\d{1,18})\]", RegexOptions.Compiled);
    private const string Conflict = "Công việc vừa được người khác cập nhật. Tải lại rồi thử lại.";

    private static byte[]? Rv(string? rowVersion) => string.IsNullOrWhiteSpace(rowVersion) ? null : Convert.FromBase64String(rowVersion);

    // ---- workflow configuration ------------------------------------------------------------------------------------------------------

    private async Task<IReadOnlyList<TaskStatusDto>> StatusesAsync()
    {
        var list = await repo.StatusesAsync(me.TenantId);
        if (list.Count > 0) return list;
        // a tenant created after V084: its default workflow is created on first use
        await db.InTransactionAsync(() => repo.SeedDefaultStatusesAsync(me.TenantId, me.UserId));
        return await repo.StatusesAsync(me.TenantId);
    }

    public async Task<TaskWorkflowDto> WorkflowAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTask.View);
        return new TaskWorkflowDto(await StatusesAsync(), await repo.TransitionsAsync(me.TenantId));
    }

    public async Task<TaskWorkflowDto> SaveWorkflowAsync(TaskWorkflowInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTask.Config);
        var current = await StatusesAsync();
        if (input.Statuses is not { Count: > 0 }) throw ValidationException.For("statuses", "Cần ít nhất một trạng thái.");
        if (input.Statuses.Count > 30) throw ValidationException.For("statuses", "Tối đa 30 trạng thái.");
        var clean = new List<TaskStatusInput>();
        foreach (var s in input.Statuses)
        {
            var code = (s.StatusCode ?? "").Trim().ToUpperInvariant();
            if (!StatusCodeRx.IsMatch(code)) throw ValidationException.For("statuses", $"Mã trạng thái '{s.StatusCode}' không hợp lệ (chữ in hoa, số, gạch dưới; 2–30 ký tự).");
            if (!TaskValues.Categories.Contains(s.Category)) throw ValidationException.For("statuses", $"Nhóm trạng thái của {code} không hợp lệ.");
            if (s.WipLimit is < 1 or > 1000) throw ValidationException.For("statuses", $"Giới hạn WIP của {code} phải từ 1 đến 1000.");
            clean.Add(s with { StatusCode = code, StatusName = AdminService.Required(s.StatusName, "statuses", 100) });
        }
        if (clean.Select(s => s.StatusCode).Distinct().Count() != clean.Count) throw ValidationException.For("statuses", "Mã trạng thái bị trùng.");
        // statuses are never deleted (tasks and history keep their codes): one left out of the list must be kept, deactivated if wanted
        var missing = current.Select(c => c.StatusCode).Except(clean.Select(s => s.StatusCode)).ToList();
        if (missing.Count > 0) throw ValidationException.For("statuses", $"Không xóa được trạng thái đã có ({string.Join(", ", missing)}); hãy ngừng sử dụng.");
        var active = clean.Where(s => s.IsActive).ToList();
        foreach (var cat in new[] { TaskValues.Todo, TaskValues.Done })
            if (!active.Any(s => s.Category == cat)) throw ValidationException.For("statuses", $"Cần ít nhất một trạng thái đang dùng thuộc nhóm {cat}.");
        var defaults = clean.Where(s => s.IsDefault).ToList();
        if (defaults.Count != 1 || !defaults[0].IsActive || defaults[0].Category != TaskValues.Todo)
            throw ValidationException.For("statuses", "Cần đúng một trạng thái bắt đầu, đang dùng, thuộc nhóm Cần làm (TODO).");
        foreach (var s in clean.Where(s => !s.IsActive))
        {
            var old = current.FirstOrDefault(c => c.StatusCode == s.StatusCode);
            if (old is { IsActive: true } && await repo.OpenTasksInStatusAsync(me.TenantId, s.StatusCode) > 0)
                throw new BusinessRuleException("STATUS_IN_USE", $"Trạng thái {s.StatusCode} còn công việc đang mở – chuyển các công việc đó trước khi ngừng sử dụng.");
        }
        var codes = clean.Select(s => s.StatusCode).ToHashSet();
        var transitions = (input.Transitions ?? []).Select(t => new TaskTransitionDto(t.FromStatusCode.Trim().ToUpperInvariant(), t.ToStatusCode.Trim().ToUpperInvariant()))
            .Distinct().ToList();
        foreach (var t in transitions)
        {
            if (!codes.Contains(t.FromStatusCode) || !codes.Contains(t.ToStatusCode)) throw ValidationException.For("transitions", "Bước chuyển dùng trạng thái không có.");
            if (t.FromStatusCode == t.ToStatusCode) throw ValidationException.For("transitions", "Bước chuyển phải đến trạng thái khác.");
        }
        if (transitions.Count > 0)
        {
            // every active status must stay reachable from the start, or tasks could never get there
            var reach = new HashSet<string> { defaults[0].StatusCode };
            var queue = new Queue<string>(reach);
            while (queue.Count > 0)
            {
                var from = queue.Dequeue();
                foreach (var t in transitions.Where(t => t.FromStatusCode == from && reach.Add(t.ToStatusCode))) queue.Enqueue(t.ToStatusCode);
            }
            var unreachable = active.Where(s => !reach.Contains(s.StatusCode)).Select(s => s.StatusCode).ToList();
            if (unreachable.Count > 0) throw ValidationException.For("transitions", $"Không có bước chuyển nào dẫn tới: {string.Join(", ", unreachable)}.");
        }
        await db.InTransactionAsync(async () =>
        {
            foreach (var s in clean.Where(s => !s.IsDefault)) await repo.UpsertStatusAsync(me.TenantId, s with { IsDefault = false }, me.UserId);
            await repo.UpsertStatusAsync(me.TenantId, defaults[0], me.UserId);
            await repo.ReplaceTransitionsAsync(me.TenantId, transitions);
            await audit.WriteAsync("CONFIGURE", "prj.TaskStatus", null, current, new { clean, transitions });
        });
        return new TaskWorkflowDto(await repo.StatusesAsync(me.TenantId), await repo.TransitionsAsync(me.TenantId));
    }

    // ---- access ------------------------------------------------------------------------------------------------------------------------

    /// <summary>Loads a task the caller may see: tasks of projects in scope, or tasks the caller is assigned to / a member of. Otherwise 404.</summary>
    private async Task<TaskHead> HeadAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTask.View);
        var h = await repo.HeadAsync(me.TenantId, me.CompanyId, id, me.UserId) ?? throw new NotFoundException("Công việc", id);
        if (h.AssigneeUserId != me.UserId && h.MyRoles.Count == 0) await authz.EnsureProjectAccessAsync(h.ProjectId, Permissions.WorkTask.View);
        return h;
    }

    private async Task<bool> ManagesAsync(long projectId)
    {
        if (!await authz.HasPermissionAsync(Permissions.WorkTask.Manage)) return false;
        try { await authz.EnsureProjectAccessAsync(projectId, Permissions.WorkTask.Manage); return true; }
        catch (NotFoundException) { return false; }
    }

    private async Task<TaskAbilities> AbilitiesAsync(TaskHead h)
    {
        var manages = await ManagesAsync(h.ProjectId);
        var approver = h.MyRoles.Contains(TaskValues.Approver);
        return new TaskAbilities(manages, manages || h.Involved(me.UserId), true,
            h.AssigneeUserId != me.UserId && (approver || manages && !await repo.HasApproverAsync(h.Id)));
    }

    private async Task EnsureWorkAsync(TaskHead h)
    {
        if (!h.Involved(me.UserId) && !await ManagesAsync(h.ProjectId))
            throw new ForbiddenException("Chỉ người thực hiện, người phối hợp, người duyệt hoặc người quản lý công việc mới thao tác được.");
    }

    private async Task EnsureManageAsync(long projectId)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTask.Manage);
        await authz.EnsureProjectAccessAsync(projectId, Permissions.WorkTask.Manage);
    }

    // ---- queries -----------------------------------------------------------------------------------------------------------------------

    public async Task<PagedResult<TaskListItem>> ListAsync(TaskQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTask.View);
        if (q.Category is not null && !TaskValues.Categories.Contains(q.Category)) throw ValidationException.For("category", "Nhóm trạng thái không hợp lệ.");
        if (q.Priority is not null && !TaskValues.Priorities.Contains(q.Priority)) throw ValidationException.For("priority", "Mức ưu tiên không hợp lệ.");
        if (q.ProjectId is { } pid && !q.Mine) await authz.EnsureProjectAccessAsync(pid, Permissions.WorkTask.View);
        var scope = await authz.GetProjectScopeAsync(Permissions.WorkTask.View);
        return await repo.ListAsync(me.TenantId, me.CompanyId, q, scope, me.UserId, clock.Today);
    }

    public async Task<MyWork> MyWorkAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTask.View);
        var today = clock.Today;
        var items = await repo.MyOpenAsync(me.TenantId, me.CompanyId, me.UserId, today, 500);
        var weekEnd = today.AddDays(7 - ((int)today.DayOfWeek + 6) % 7 - 1);
        var mine = items.Where(i => i.MyRole != TaskValues.Watcher).ToList();
        return new MyWork(new MyWorkSummary(mine.Count, mine.Count(i => i.Overdue), mine.Count(i => i.DueDate == today),
            mine.Count(i => i.DueDate > today && i.DueDate <= weekEnd), mine.Count(i => i.DueDate is null),
            await repo.WatchingCountAsync(me.TenantId, me.CompanyId, me.UserId)), items);
    }

    public async Task<TaskBoard> BoardAsync(long projectId)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTask.View);
        await ProjectAsync(projectId, Permissions.WorkTask.View);
        const int max = 1000;
        var statuses = (await StatusesAsync()).Where(s => s.IsActive).OrderBy(s => s.SortOrder).ToList();
        var items = await repo.BoardAsync(me.TenantId, projectId, me.UserId, clock.Today, max + 1);
        var shown = items.Take(max).ToList();
        var columns = statuses.Select(s =>
        {
            var count = shown.Count(i => i.StatusCode == s.StatusCode);
            return new TaskBoardColumn(s, count, s.WipLimit is { } lim && count > lim);
        }).ToList();
        return new TaskBoard(projectId, await repo.ProjectLabelAsync(me.TenantId, projectId), columns, shown, items.Count > max);
    }

    public async Task<TaskDetail> GetAsync(long id)
    {
        var h = await HeadAsync(id);
        return await DetailAsync(h);
    }

    private async Task<TaskDetail> DetailAsync(TaskHead h)
    {
        var core = (await repo.CoreAsync(me.TenantId, h.Id, clock.Today))!;
        var can = await AbilitiesAsync(h);
        var allowed = can.CanWork ? await AllowedTargetsAsync(h.StatusCode) : [];
        var subtasks = await repo.ListAsync(me.TenantId, me.CompanyId, new TaskQuery { ParentTaskId = h.Id, PageSize = 200 }, ProjectScope.Everything,
            me.UserId, clock.Today);
        return new TaskDetail(core, can, await repo.MembersAsync(h.Id), await repo.ChecklistAsync(h.Id), subtasks.Items, await repo.HistoryAsync(h.Id),
            await repo.CommentsAsync(h.Id), await repo.AttachmentsAsync(me.TenantId, h.Id), allowed);
    }

    private async Task<IReadOnlyList<string>> AllowedTargetsAsync(string from)
    {
        var statuses = (await StatusesAsync()).Where(s => s.IsActive && s.StatusCode != from).Select(s => s.StatusCode).ToList();
        var transitions = await repo.TransitionsAsync(me.TenantId);
        return transitions.Count == 0 ? statuses : statuses.Where(s => transitions.Any(t => t.FromStatusCode == from && t.ToStatusCode == s)).ToList();
    }

    // ---- create / edit -----------------------------------------------------------------------------------------------------------------

    private async Task ProjectAsync(long projectId, string permission, bool requireOpen = false)
    {
        var p = await projects.ProjectAsync(me.TenantId, me.CompanyId, projectId) ?? throw new NotFoundException("Dự án", projectId);
        await authz.EnsureProjectAccessAsync(projectId, permission);
        if (requireOpen && !OpenProject.Contains(p.Status)) throw new BusinessRuleException("PROJECT_NOT_OPEN", "Dự án không ở trạng thái đang thực hiện.");
    }

    private async Task<TaskInput> ValidateAsync(TaskInput i, long? selfId)
    {
        if (!TaskValues.Priorities.Contains(i.Priority)) throw ValidationException.For("priority", "Mức ưu tiên không hợp lệ.");
        // a milestone is one point in time: its date is the due date (start = due)
        if (i.IsMilestone)
        {
            if (i.DueDate is null) throw ValidationException.For("dueDate", "Mốc cần có ngày.");
            i = i with { StartDate = i.DueDate };
        }
        if (i.StartDate is { } s && i.DueDate is { } d && s > d) throw ValidationException.For("dueDate", "Hạn hoàn thành phải sau ngày bắt đầu.");
        if (i.DueDate is { } due && (due.Year < 2000 || due.Year > 2100)) throw ValidationException.For("dueDate", "Hạn hoàn thành không hợp lệ.");
        if (i.EstimatedHours is < 0 or > 100000) throw ValidationException.For("estimatedHours", "Giờ ước tính không hợp lệ.");
        if (i.ReminderAt is { } r && selfId is null && r < clock.UtcNow.AddMinutes(-1)) throw ValidationException.For("reminderAt", "Thời điểm nhắc phải ở tương lai.");
        if (i.WbsItemId is { } w && !await repo.WbsInProjectAsync(i.ProjectId, w))
            throw ValidationException.For("wbsItemId", "Hạng mục WBS không thuộc dự án hoặc đang ngừng sử dụng.");
        if (i.AssigneeUserId is { } a && !await projects.InternalUserAsync(me.TenantId, a)) throw ValidationException.For("assigneeUserId", "Người thực hiện không hợp lệ.");
        if (i.ParentTaskId is { } parentId)
        {
            var parent = await repo.HeadAsync(me.TenantId, me.CompanyId, parentId, me.UserId) ?? throw ValidationException.For("parentTaskId", "Công việc cha không tồn tại.");
            if (parent.ProjectId != i.ProjectId) throw ValidationException.For("parentTaskId", "Công việc cha phải cùng dự án.");
            if (!TaskValues.Open.Contains(parent.Category)) throw ValidationException.For("parentTaskId", "Công việc cha đã hoàn thành hoặc đã hủy.");
            if (selfId is { } self && (parentId == self || await repo.IsDescendantAsync(self, parentId)))
                throw ValidationException.For("parentTaskId", "Không thể đặt một công việc con của chính nó làm công việc cha.");
            if (await repo.DepthAsync(parentId) >= TaskValues.MaxDepth) throw ValidationException.For("parentTaskId", $"Tối đa {TaskValues.MaxDepth} cấp công việc con.");
        }
        return i with
        {
            Title = AdminService.Required(i.Title, "title", 255),
            Description = AdminService.Optional(i.Description, "description", 20000),
        };
    }

    public async Task<TaskDetail> CreateAsync(TaskInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTask.Manage);
        await ProjectAsync(input.ProjectId, Permissions.WorkTask.Manage, requireOpen: true);
        var clean = await ValidateAsync(input, null);
        var statuses = await StatusesAsync();
        var status = input.StatusCode is null ? statuses.Single(s => s.IsDefault)
            : statuses.FirstOrDefault(s => s.StatusCode == input.StatusCode && s.IsActive && TaskValues.Open.Contains(s.Category))
              ?? throw ValidationException.For("statusCode", "Trạng thái ban đầu phải là trạng thái đang dùng thuộc nhóm Cần làm / Đang làm.");
        var id = await db.InTransactionAsync(async () =>
        {
            var no = await numbering.NextAsync("PROJECT_TASK", "CV");
            var newId = await repo.InsertAsync(me.TenantId, me.CompanyId, no, clean, status.StatusCode, status.Category, me.UserId);
            await repo.InsertHistoryAsync(me.TenantId, newId, null, status.StatusCode, null, me.UserId);
            await audit.WriteAsync("CREATE", TaskValues.EntityName, newId, null, clean);
            if (clean.AssigneeUserId is { } a && a != me.UserId)
                await notifications.NotifyOnceAsync(me.TenantId, [a], $"task:{newId}:assigned:{a}", "TASK", $"Bạn được giao công việc {no}", clean.Title,
                    TaskValues.EntityName, newId);
            return newId;
        });
        return await GetAsync(id);
    }

    public async Task<TaskDetail> UpdateAsync(long id, TaskInput input)
    {
        var h = await HeadAsync(id);
        await EnsureManageAsync(h.ProjectId);
        if (input.ProjectId != h.ProjectId) throw ValidationException.For("projectId", "Không chuyển công việc sang dự án khác.");
        if (!TaskValues.Open.Contains(h.Category)) throw new BusinessRuleException("TASK_CLOSED", "Công việc đã hoàn thành hoặc đã hủy – mở lại trước khi sửa.");
        var clean = await ValidateAsync(input, id);
        var reminderChanged = clean.ReminderAt != h.ReminderAt;
        if (reminderChanged && clean.ReminderAt is { } r && r < clock.UtcNow.AddMinutes(-1)) throw ValidationException.For("reminderAt", "Thời điểm nhắc phải ở tương lai.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.UpdateAsync(id, clean, reminderChanged, Rv(input.RowVersion), me.UserId)) throw new ConflictException(Conflict, "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("UPDATE", TaskValues.EntityName, id, h, clean);
            if (clean.AssigneeUserId is { } a && a != h.AssigneeUserId && a != me.UserId)
                await notifications.NotifyOnceAsync(me.TenantId, [a], $"task:{id}:assigned:{a}:{clock.UtcNow:yyyyMMddHHmmss}", "TASK",
                    $"Bạn được giao công việc {h.TaskNo}", clean.Title, TaskValues.EntityName, id);
        });
        return await GetAsync(id);
    }

    public async Task DeleteAsync(long id, TaskDeleteInput input)
    {
        var h = await HeadAsync(id);
        await EnsureManageAsync(h.ProjectId);
        if (await repo.SubtaskCountAsync(id) > 0)
            throw new BusinessRuleException("TASK_HAS_SUBTASKS", "Công việc còn công việc con – xóa hoặc chuyển các công việc con trước.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SoftDeleteAsync(id, Rv(input.RowVersion), me.UserId)) throw new ConflictException(Conflict, "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("DELETE", TaskValues.EntityName, id, h, null);
        });
    }

    // ---- status / progress -------------------------------------------------------------------------------------------------------------

    public async Task<TaskDetail> ChangeStatusAsync(long id, TaskStatusChangeInput input)
    {
        var h = await HeadAsync(id);
        await EnsureWorkAsync(h);
        var code = (input.StatusCode ?? "").Trim().ToUpperInvariant();
        var statuses = await StatusesAsync();
        var target = statuses.FirstOrDefault(s => s.StatusCode == code && s.IsActive) ?? throw ValidationException.For("statusCode", "Trạng thái không hợp lệ hoặc đã ngừng sử dụng.");
        var note = AdminService.Optional(input.Note, "note", 1000);
        if (input.SortOrder is < 0 or > 1_000_000) throw ValidationException.For("sortOrder", "Thứ tự không hợp lệ.");
        if (target.StatusCode == h.StatusCode)
        {
            // a move inside the same column only re-orders
            if (input.SortOrder is { } so)
                await db.InTransactionAsync(async () =>
                {
                    if (!await repo.SetStatusAsync(id, h.StatusCode, h.Category, so, Rv(input.RowVersion), me.UserId)) throw new ConflictException(Conflict, "CONCURRENCY_CONFLICT");
                });
            return await DetailAsync((await repo.HeadAsync(me.TenantId, me.CompanyId, id, me.UserId))!);
        }
        if (!(await AllowedTargetsAsync(h.StatusCode)).Contains(target.StatusCode))
            throw new BusinessRuleException("TRANSITION_NOT_ALLOWED", $"Quy trình không cho chuyển từ {h.StatusCode} sang {target.StatusCode}.");
        if (target.WipLimit is { } limit && await repo.CountInStatusAsync(h.ProjectId, target.StatusCode, id) >= limit)
            throw new BusinessRuleException("WIP_LIMIT", $"Cột {target.StatusName} đã đủ giới hạn {limit} công việc của dự án.");
        if (target.Category == TaskValues.Done)
        {
            if (await repo.OpenSubtasksAsync(id) > 0) throw new BusinessRuleException("OPEN_SUBTASKS", "Còn công việc con chưa hoàn thành.");
            if (h.RequiresApproval)
            {
                if (!(await AbilitiesAsync(h)).CanApprove)
                    throw new ForbiddenException(h.AssigneeUserId == me.UserId
                        ? "Công việc cần duyệt: người thực hiện không tự duyệt hoàn thành – chuyển sang bước kiểm tra để người duyệt xác nhận."
                        : "Công việc cần duyệt: chỉ người duyệt của công việc mới xác nhận hoàn thành.");
            }
        }
        if (target.Category == TaskValues.Cancelled && !await ManagesAsync(h.ProjectId))
            throw new ForbiddenException("Chỉ người quản lý công việc mới hủy được công việc.");
        long historyId = 0;
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetStatusAsync(id, target.StatusCode, target.Category, input.SortOrder, Rv(input.RowVersion), me.UserId))
                throw new ConflictException(Conflict, "CONCURRENCY_CONFLICT");
            historyId = await repo.InsertHistoryAsync(me.TenantId, id, h.StatusCode, target.StatusCode, note, me.UserId);
            await audit.WriteAsync("STATUS", TaskValues.EntityName, id, new { h.StatusCode }, new { target.StatusCode, note });
            var to = (await repo.MemberRolesAsync(id)).Select(m => m.UserId).Append(h.AssigneeUserId ?? 0).Append(h.CreatedBy ?? 0)
                .Where(u => u != 0 && u != me.UserId).Distinct().ToList();
            if (to.Count > 0)
                await notifications.NotifyOnceAsync(me.TenantId, to, $"task:{id}:status:{historyId}", "TASK",
                    $"{h.TaskNo ?? "Công việc"}: {target.StatusName}", h.Title + (note is null ? "" : " – " + note), TaskValues.EntityName, id);
        });
        return await GetAsync(id);
    }

    public async Task<TaskDetail> SetProgressAsync(long id, TaskProgressInput input)
    {
        var h = await HeadAsync(id);
        await EnsureWorkAsync(h);
        if (input.ProgressPercent is < 0 or > 100) throw ValidationException.For("progressPercent", "Tiến độ phải từ 0 đến 100%.");
        if (!TaskValues.Open.Contains(h.Category)) throw new BusinessRuleException("TASK_CLOSED", "Công việc đã đóng – không cập nhật tiến độ.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetProgressAsync(id, Math.Round(input.ProgressPercent, 2), Rv(input.RowVersion), me.UserId))
                throw new ConflictException(Conflict, "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("PROGRESS", TaskValues.EntityName, id, null, new { input.ProgressPercent });
        });
        return await GetAsync(id);
    }

    /// <summary>
    /// W2-08 (D5): verified WBS progress flows one way into the open leaf tasks linked to the WBS item; a hand update made after the last sync is kept.
    /// This puts a hand-updated task back under its WBS item (progress, actual start / end taken from the WBS item now). Gantt → WBS never.
    /// </summary>
    public async Task<TaskDetail> SyncFromWbsAsync(long id)
    {
        var h = await HeadAsync(id);
        await EnsureWorkAsync(h);
        if (!TaskValues.Open.Contains(h.Category)) throw new BusinessRuleException("TASK_CLOSED", "Công việc đã đóng – không cập nhật tiến độ.");
        var core = await repo.CoreAsync(me.TenantId, id, clock.Today) ?? throw new NotFoundException("Công việc", id);
        if (core.WbsItemId is null) throw new BusinessRuleException("TASK_NOT_LINKED_WBS", "Công việc chưa gắn hạng mục WBS.");
        if (await repo.SubtaskCountAsync(id) > 0)
            throw new BusinessRuleException("TASK_NOT_LEAF", "Chỉ công việc không có công việc con mới đồng bộ tiến độ từ WBS.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.ResyncWbsAsync(id, me.UserId)) throw new ConflictException(Conflict, "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("WBS_SYNC", TaskValues.EntityName, id, new { core.ProgressPercent }, new { core.WbsItemId, manual = false });
        });
        return await GetAsync(id);
    }

    // ---- members -----------------------------------------------------------------------------------------------------------------------

    public async Task<TaskDetail> AddMemberAsync(long id, TaskMemberInput input)
    {
        var h = await HeadAsync(id);
        await EnsureManageAsync(h.ProjectId);
        if (!TaskValues.MemberRoles.Contains(input.MemberRole)) throw ValidationException.For("memberRole", "Vai trò không hợp lệ.");
        if (!await projects.InternalUserAsync(me.TenantId, input.UserId)) throw ValidationException.For("userId", "Người dùng không hợp lệ.");
        if (input.MemberRole == TaskValues.Approver && input.UserId == h.AssigneeUserId)
            throw ValidationException.For("userId", "Người thực hiện không làm người duyệt công việc của chính mình.");
        if (await repo.MemberIdAsync(id, input.UserId, input.MemberRole) is not null) return await GetAsync(id);
        await db.InTransactionAsync(async () =>
        {
            var mid = await repo.InsertMemberAsync(me.TenantId, id, input.UserId, input.MemberRole, me.UserId);
            await audit.WriteAsync("ADD_MEMBER", TaskValues.EntityName, id, null, new { mid, input.UserId, input.MemberRole });
            if (input.UserId != me.UserId)
                await notifications.NotifyOnceAsync(me.TenantId, [input.UserId], $"task:{id}:member:{mid}", "TASK",
                    $"Bạn được thêm vào công việc {h.TaskNo} ({RoleName(input.MemberRole)})", h.Title, TaskValues.EntityName, id);
        });
        return await GetAsync(id);
    }

    public async Task<TaskDetail> RemoveMemberAsync(long id, long memberId)
    {
        var h = await HeadAsync(id);
        var m = await repo.MemberAsync(id, memberId) ?? throw new NotFoundException("Thành viên công việc", memberId);
        // anyone may stop watching; everything else is a management decision
        if (!(m.UserId == me.UserId && m.MemberRole == TaskValues.Watcher)) await EnsureManageAsync(h.ProjectId);
        await db.InTransactionAsync(async () =>
        {
            await repo.DeleteMemberAsync(memberId);
            await audit.WriteAsync("REMOVE_MEMBER", TaskValues.EntityName, id, m, null);
        });
        return await GetAsync(id);
    }

    /// <summary>Follow a task one can see (adds the caller as watcher).</summary>
    public async Task<TaskDetail> WatchAsync(long id)
    {
        var h = await HeadAsync(id);
        if (await repo.MemberIdAsync(id, me.UserId, TaskValues.Watcher) is null)
            await db.InTransactionAsync(() => repo.InsertMemberAsync(me.TenantId, id, me.UserId, TaskValues.Watcher, me.UserId));
        return await DetailAsync((await repo.HeadAsync(me.TenantId, me.CompanyId, h.Id, me.UserId))!);
    }

    private static string RoleName(string role) => role switch
    {
        TaskValues.Collaborator => "phối hợp", TaskValues.Watcher => "theo dõi", TaskValues.Approver => "duyệt", _ => role,
    };

    // ---- checklist ---------------------------------------------------------------------------------------------------------------------

    public async Task<TaskDetail> AddChecklistAsync(long id, TaskChecklistInput input)
    {
        var h = await HeadAsync(id);
        await EnsureWorkAsync(h);
        var title = AdminService.Required(input.Title, "title", 500);
        var count = await repo.ChecklistCountAsync(id);
        if (count >= 200) throw new BusinessRuleException("CHECKLIST_FULL", "Tối đa 200 mục kiểm tra mỗi công việc.");
        await db.InTransactionAsync(async () =>
        {
            var itemId = await repo.InsertChecklistAsync(me.TenantId, id, title, (count + 1) * 10, me.UserId);
            await audit.WriteAsync("ADD_CHECK", TaskValues.EntityName, id, null, new { itemId, title });
        });
        return await GetAsync(id);
    }

    public async Task<TaskDetail> UpdateChecklistAsync(long id, long itemId, TaskChecklistInput input)
    {
        var h = await HeadAsync(id);
        await EnsureWorkAsync(h);
        if (!await repo.ChecklistInTaskAsync(id, itemId)) throw new NotFoundException("Mục kiểm tra", itemId);
        var title = AdminService.Required(input.Title, "title", 500);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.UpdateChecklistAsync(itemId, title, input.IsDone ?? false, Rv(input.RowVersion), me.UserId))
                throw new ConflictException("Mục kiểm tra vừa được người khác cập nhật. Tải lại rồi thử lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("UPDATE_CHECK", TaskValues.EntityName, id, null, new { itemId, title, input.IsDone });
        });
        return await GetAsync(id);
    }

    public async Task<TaskDetail> DeleteChecklistAsync(long id, long itemId)
    {
        var h = await HeadAsync(id);
        await EnsureWorkAsync(h);
        if (!await repo.ChecklistInTaskAsync(id, itemId)) throw new NotFoundException("Mục kiểm tra", itemId);
        await db.InTransactionAsync(async () =>
        {
            await repo.DeleteChecklistAsync(itemId);
            await audit.WriteAsync("DELETE_CHECK", TaskValues.EntityName, id, new { itemId }, null);
        });
        return await GetAsync(id);
    }

    // ---- comments & attachments --------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Adds a comment. Mentions are written <c>@[userId]</c>; only users who can work on or already see the task are notified (a mention never
    /// grants access). A comment re-sent with the same clientRequestId is stored and notified once.
    /// </summary>
    public async Task<TaskDetail> CommentAsync(long id, TaskCommentInput input)
    {
        var h = await HeadAsync(id);
        var body = AdminService.Required(input.Body, "body", 4000);
        var client = AdminService.Optional(input.ClientRequestId, "clientRequestId", 64);
        if (client is not null && !ClientRx.IsMatch(client)) throw ValidationException.For("clientRequestId", "Mã yêu cầu không hợp lệ.");
        if (client is not null && await repo.CommentByClientRequestAsync(me.TenantId, client) is { } existing)
        {
            var owner = await repo.CommentOwnerAsync(existing);
            if (owner is null || owner.Value.TaskId != id || owner.Value.CreatedBy != me.UserId)
                throw new ConflictException("Mã yêu cầu đã được dùng cho bình luận khác.", "CLIENT_REQUEST_REUSED");
            return await GetAsync(id);
        }
        var mentioned = MentionRx.Matches(body).Select(m => long.Parse(m.Groups[1].Value)).Concat(input.MentionUserIds ?? []).Distinct().ToList();
        if (mentioned.Count > 20) throw ValidationException.For("body", "Tối đa 20 người được nhắc tên trong một bình luận.");
        var members = await repo.MemberRolesAsync(id);
        var involved = members.Select(m => m.UserId).Append(h.AssigneeUserId ?? 0).Append(h.CreatedBy ?? 0).Where(u => u != 0).ToHashSet();
        // mention someone outside the task: allowed only for task managers, and the person becomes a watcher (they then see this task)
        var outsiders = mentioned.Where(u => !involved.Contains(u)).ToList();
        if (outsiders.Count > 0)
        {
            if (!await ManagesAsync(h.ProjectId)) throw new ForbiddenException("Chỉ nhắc tên được người đã tham gia công việc này.");
            if (!await repo.InternalUsersAsync(me.TenantId, outsiders)) throw ValidationException.For("mentionUserIds", "Người được nhắc tên không hợp lệ.");
        }
        long commentId = 0;
        try
        {
            await db.InTransactionAsync(async () =>
            {
                commentId = await repo.InsertCommentAsync(me.TenantId, id, body, client, me.UserId);
                foreach (var u in outsiders) await repo.InsertMemberAsync(me.TenantId, id, u, TaskValues.Watcher, me.UserId);
                await audit.WriteAsync("COMMENT", TaskValues.EntityName, id, null, new { commentId, mentioned });
                var preview = body.Length > 300 ? body[..300] + "…" : body;
                var mentionTo = mentioned.Where(u => u != me.UserId).ToList();
                if (mentionTo.Count > 0)
                    await notifications.NotifyOnceAsync(me.TenantId, mentionTo, $"task:{id}:comment:{commentId}", "TASK",
                        $"Bạn được nhắc tên trong công việc {h.TaskNo}", preview, TaskValues.EntityName, id);
                var others = involved.Where(u => u != me.UserId && !mentionTo.Contains(u)).ToList();
                if (others.Count > 0)
                    await notifications.NotifyOnceAsync(me.TenantId, others, $"task:{id}:comment:{commentId}", "TASK",
                        $"Bình luận mới – {h.TaskNo}", preview, TaskValues.EntityName, id);
            });
        }
        catch (ConflictException) when (client is not null)
        {
            // a concurrent retry of the same comment won the race
            if (await repo.CommentByClientRequestAsync(me.TenantId, client) is null) throw;
        }
        return await GetAsync(id);
    }

    public async Task<TaskDetail> AddAttachmentAsync(long id, IncomingFile file)
    {
        var h = await HeadAsync(id);
        await EnsureWorkAsync(h);
        await db.InTransactionAsync(async () =>
        {
            var docId = await documents.StoreAttachmentAsync(
                new UploadMeta($"{h.TaskNo ?? "Công việc"} – {Path.GetFileName(file.FileName)}", "PROJECT", h.ProjectId, null, "INTERNAL", "task-attachment", null,
                    TaskValues.EntityName, id), file, TaskValues.AttachmentExtensions);
            await audit.WriteAsync("ATTACH", TaskValues.EntityName, id, null, new { docId });
        });
        return await GetAsync(id);
    }

    public async Task<FileDownload> AttachmentFileAsync(long id, long documentId)
    {
        var h = await HeadAsync(id);
        if (!await repo.AttachmentOfTaskAsync(me.TenantId, h.Id, documentId)) throw new NotFoundException("Tệp đính kèm", documentId);
        return await documents.OpenAttachmentAsync(documentId);
    }

    // ---- reminders (system job) ----------------------------------------------------------------------------------------------------------

    public Task<IReadOnlyList<(long TenantId, long CompanyId)>> ReminderCompaniesAsync()
    {
        if (!system.Active || system.UserId != 0) throw new ForbiddenException("Chỉ tác vụ hệ thống được quét nhắc việc.");
        return repo.CompaniesWithOpenTasksAsync();
    }

    /// <summary>
    /// Sends due reminders and the first overdue notice of each task, under the system identity of one tenant/company. Each notice carries a
    /// de-duplication key derived from the task and the date it is about, so a job that runs twice (or crashes between notify and mark) never
    /// sends the same notice twice. Returns the number of notifications created.
    /// </summary>
    public async Task<int> RunRemindersAsync()
    {
        if (!system.Active || system.UserId != 0) throw new ForbiddenException("Chỉ tác vụ hệ thống được gửi nhắc việc.");
        var sent = 0;
        foreach (var r in await repo.DueRemindersAsync(system.TenantId, system.CompanyId, clock.UtcNow, 500))
        {
            var to = await RecipientsAsync(r);
            if (to.Count > 0)
                sent += await notifications.NotifyOnceAsync(r.TenantId, to, $"task:{r.TaskId}:reminder:{r.ReminderAt:yyyyMMddHHmm}", "TASK",
                    $"Nhắc việc {r.TaskNo}" + (r.DueDate is { } d ? $" – hạn {d:dd/MM/yyyy}" : ""), r.Title, TaskValues.EntityName, r.TaskId);
            await repo.MarkReminderSentAsync(r.TaskId, clock.UtcNow);
        }
        foreach (var r in await repo.NewlyOverdueAsync(system.TenantId, system.CompanyId, clock.Today, 500))
        {
            var to = await RecipientsAsync(r);
            if (to.Count > 0)
                sent += await notifications.NotifyOnceAsync(r.TenantId, to, $"task:{r.TaskId}:overdue:{r.DueDate:yyyyMMdd}", "TASK",
                    $"Công việc {r.TaskNo} đã quá hạn ({r.DueDate:dd/MM/yyyy})", r.Title, TaskValues.EntityName, r.TaskId);
            await repo.MarkOverdueNotifiedAsync(r.TaskId, clock.Today);
        }
        return sent;
    }

    private async Task<List<long>> RecipientsAsync(TaskReminderRow r) =>
        (await repo.MemberRolesAsync(r.TaskId)).Where(m => m.Role == TaskValues.Collaborator).Select(m => m.UserId)
            .Append(r.AssigneeUserId ?? 0).Where(u => u != 0).Distinct().ToList();
}

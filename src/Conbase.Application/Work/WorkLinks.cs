using System.Text.RegularExpressions;
using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Construction;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Work;

// Work Management phase 6 (V089) – construction integration: tasks linked to existing business records, "Tạo công việc" from a record,
// rule-based progress proposals for a WBS item that go through the existing progress verification flow, status-change notices.

// ---- what may be linked ------------------------------------------------------------------------------------------------------------------

/// <summary>
/// One kind of business record a task may be linked to. <see cref="ViewPermission"/> is the record module's own view permission (checked with the
/// record's project scope); <see cref="FollowUpStatuses"/> lists the statuses in which "Tạo công việc" is offered (empty = link only);
/// <see cref="NoticeStatuses"/> the statuses whose arrival is announced to the people of the linked open tasks.
/// </summary>
public sealed record TaskLinkTarget(string EntityName, string Label, string ViewPermission, string[] FollowUpStatuses, string[] NoticeStatuses,
    IReadOnlyDictionary<string, string> StatusLabels)
{
    public bool CanCreateFrom => FollowUpStatuses.Length > 0;
    public string StatusLabel(string? status) => status is null ? "—" : StatusLabels.TryGetValue(status, out var l) ? l : status;
}

public static class TaskLinkValues
{
    public const string Related = "RELATED", Source = "SOURCE", Progress = "PROGRESS";
    public const string Deleted = "DELETED";
    /// <summary>The only proposal rule: every (not cancelled) task attached to the WBS item is done → propose a 100% progress report draft.</summary>
    public const string RuleAllTasksDone = "ALL_LINKED_TASKS_DONE";
    public const int MaxLinksPerTask = 50;

    private static Dictionary<string, string> L(params (string K, string V)[] x) => x.ToDictionary(p => p.K, p => p.V);

    public static readonly IReadOnlyList<TaskLinkTarget> Targets =
    [
        new("ops.FieldIssue", "Vấn đề hiện trường", Permissions.Project.View, ["OPEN", "IN_PROGRESS"], ["RESOLVED", "VERIFIED", "CANCELLED", Deleted],
            L(("OPEN", "Mới"), ("IN_PROGRESS", "Đang xử lý"), ("RESOLVED", "Đã xử lý – chờ xác nhận"), ("VERIFIED", "Đã xác nhận"), ("CANCELLED", "Đã hủy"))),
        new("ops.NonConformance", "Báo cáo không phù hợp (NCR)", Permissions.Project.View, ["OPEN", "IN_PROGRESS"], ["CLOSED", Deleted],
            L(("OPEN", "Mở"), ("IN_PROGRESS", "Đang khắc phục"), ("CLOSED", "Đã đóng"))),
        new("ops.QualityInspection", "Kiểm tra chất lượng", Permissions.Project.View, [], ["PASS", "FAIL", "CONDITIONAL", Deleted],
            L(("DRAFT", "Chưa có kết quả"), ("PASS", "Đạt"), ("FAIL", "Không đạt"), ("CONDITIONAL", "Đạt có điều kiện"))),
        new("ops.SafetyRecord", "Hồ sơ an toàn", Permissions.Project.View, ["OPEN"], ["CLOSED", Deleted], L(("OPEN", "Mở"), ("CLOSED", "Đã đóng"))),
        new("ops.SiteDiary", "Nhật ký công trường", Permissions.Project.View, [], ["CONFIRMED", Deleted],
            L(("DRAFT", "Nháp"), ("SUBMITTED", "Chờ xác nhận"), ("CONFIRMED", "Đã xác nhận"))),
        new("ops.ProgressEntry", "Báo cáo tiến độ", Permissions.Project.View, [], ["VERIFIED", "REJECTED", Deleted],
            L(("DRAFT", "Nháp"), ("SUBMITTED", "Chờ xác nhận"), ("VERIFIED", "Đã xác nhận"), ("REJECTED", "Bị từ chối"))),
        new("ctr.Contract", "Hợp đồng", Permissions.Contract.View, [], ["ACTIVE", "SUSPENDED", "COMPLETED", "TERMINATED", "CANCELLED", Deleted],
            L(("DRAFT", "Nháp"), ("PENDING_APPROVAL", "Chờ duyệt"), ("ACTIVE", "Đang hiệu lực"), ("SUSPENDED", "Tạm dừng"), ("COMPLETED", "Hoàn thành"),
              ("LIQUIDATED", "Đã thanh lý"), ("TERMINATED", "Chấm dứt"), ("CANCELLED", "Đã hủy"))),
        new("ctr.Obligation", "Nghĩa vụ hợp đồng", Permissions.Contract.View, ["OPEN"], ["DONE", "WAIVED", Deleted],
            L(("OPEN", "Đang mở"), ("DONE", "Đã thực hiện"), ("WAIVED", "Miễn thực hiện"))),
        new("est.BoqItem", "Hạng mục BOQ", Permissions.Estimate.BoqView, [], [Deleted],
            L(("DRAFT", "BOQ nháp"), ("APPROVED", "BOQ đã duyệt"), ("LOCKED", "BOQ đã khóa"), ("SUPERSEDED", "BOQ đã thay thế"))),
        new("pur.PurchaseRequest", "Đề nghị mua", Permissions.Purchase.RequestView, ["APPROVED", "PARTIALLY_ORDERED", "ORDERED"],
            ["APPROVED", "REJECTED", "ORDERED", "CANCELLED", "CLOSED", Deleted],
            L(("DRAFT", "Nháp"), ("PENDING_APPROVAL", "Chờ duyệt"), ("APPROVED", "Đã duyệt"), ("REJECTED", "Bị từ chối"), ("PARTIALLY_ORDERED", "Đã đặt một phần"),
              ("ORDERED", "Đã đặt hàng"), ("CANCELLED", "Đã hủy"), ("CLOSED", "Đã đóng"))),
        new("pur.PurchaseOrder", "Đơn mua hàng", Permissions.Purchase.OrderView, ["APPROVED", "SENT", "PARTIALLY_RECEIVED"],
            ["APPROVED", "PARTIALLY_RECEIVED", "RECEIVED", "CANCELLED", "CLOSED", Deleted],
            L(("DRAFT", "Nháp"), ("PENDING_APPROVAL", "Chờ duyệt"), ("APPROVED", "Đã duyệt"), ("SENT", "Đã gửi NCC"), ("PARTIALLY_RECEIVED", "Đã nhận một phần"),
              ("RECEIVED", "Đã nhận đủ"), ("CLOSED", "Đã đóng"), ("CANCELLED", "Đã hủy"))),
        new("acp.Acceptance", "Biên bản nghiệm thu", Permissions.Acceptance.View, ["DRAFT", "PENDING_APPROVAL", "REJECTED"],
            ["APPROVED", "REJECTED", "CANCELLED", Deleted],
            L(("DRAFT", "Nháp"), ("PENDING_APPROVAL", "Chờ duyệt"), ("APPROVED", "Đã duyệt"), ("REJECTED", "Bị từ chối"), ("CANCELLED", "Đã hủy"))),
    ];

    public static readonly IReadOnlyDictionary<string, TaskLinkTarget> ByName = Targets.ToDictionary(t => t.EntityName);

    public static TaskLinkTarget Target(string? entityName) =>
        entityName is not null && ByName.TryGetValue(entityName, out var t) ? t : throw ValidationException.For("entityName", "Loại bản ghi không được liên kết với công việc.");

    /// <summary>Priority a follow-up task starts with, from the record's own severity (the user can change it before saving).</summary>
    public static string PriorityFor(string? severity) => severity switch
    {
        "CRITICAL" => "URGENT",
        "HIGH" or "MAJOR" => "HIGH",
        _ => "MEDIUM",
    };
}

// ---- DTOs --------------------------------------------------------------------------------------------------------------------------------

/// <summary>A business record as the link screens need it – read from the record's own table, never copied.</summary>
public sealed record LinkedRecord(long EntityId, long TenantId, long CompanyId, long? ProjectId, string? Code, string? Title, string Status,
    DateOnly? DueDate, long? WbsItemId, long? AssigneeUserId, string? Severity, bool IsDeleted);

public sealed record TaskLinkRow(long Id, long TaskId, string EntityName, long EntityId, string LinkKind, string? LastSeenStatus, long CreatedBy,
    string? CreatedByName, DateTime CreatedAt);

/// <summary>
/// One link of a task. A record the caller may not view (other permission or scope) shows only its kind (<see cref="Visible"/> false, no code,
/// title or status); a deleted record shows <see cref="Exists"/> false.
/// </summary>
public sealed record TaskLinkDto(long Id, string EntityName, string EntityLabel, long EntityId, string LinkKind, bool Visible, bool Exists, string? Code,
    string? Title, string? Status, string? StatusLabel, DateOnly? DueDate, string? CreatedByName, DateTime CreatedAt);

public sealed record WbsProposalDto(long WbsItemId, string WbsCode, string WbsName, bool IsLeaf, int TaskCount, int DoneCount, decimal VerifiedPercent,
    bool HasPendingEntry, bool Ready, string? Reason, bool CanPropose, string Rule);

public sealed record TaskLinksView(long TaskId, long ProjectId, bool CanEdit, IReadOnlyList<TaskLinkDto> Links, WbsProposalDto? Proposal);

public sealed record TaskLinkInput(string EntityName, long EntityId);

public sealed record LinkTypeDto(string EntityName, string Label, bool CanView, bool CanCreateFrom, IReadOnlyList<string> FollowUpStatuses,
    IReadOnlyDictionary<string, string> StatusLabels);

public sealed record LinkCandidateDto(long EntityId, string? Code, string? Title, string Status, string StatusLabel, DateOnly? DueDate, bool Linked);

public sealed record RecordTaskDto(long TaskId, string? TaskNo, string Title, string StatusCode, string StatusName, string Category, string? AssigneeName,
    DateOnly? DueDate, decimal ProgressPercent, bool Overdue, string LinkKind);

/// <summary>Values a "Tạo công việc" form starts with; the user reviews them before saving.</summary>
public sealed record FollowUpDraft(long ProjectId, string Title, string? Description, string Priority, long? AssigneeUserId, long? WbsItemId,
    DateOnly? DueDate);

public sealed record RecordTasksView(string EntityName, string EntityLabel, long EntityId, long ProjectId, string? Code, string? Title, string Status,
    string StatusLabel, bool CanCreate, string? CreateBlockedReason, FollowUpDraft? Draft, IReadOnlyList<RecordTaskDto> Tasks);

public sealed record FollowUpTaskInput(string ClientRequestId, string Title, string? Description, string Priority, long? AssigneeUserId, long? WbsItemId,
    DateOnly? StartDate, DateOnly? DueDate, decimal? EstimatedHours, DateTime? ReminderAt, bool RequiresApproval);

public sealed record ProgressProposalInput(long ProjectId, long WbsItemId, DateOnly? EntryDate, decimal ProgressPercent, string? Note, bool Submit = false);

public sealed record ProgressProposalResult(ProgressEntryDto Entry, IReadOnlyList<long> LinkedTaskIds);

public sealed record WbsTaskRollup(long WbsItemId, string WbsCode, string WbsName, bool IsLeaf, string WbsStatus, int TaskCount, int DoneCount);

public sealed record LinkWatchRow(long LinkId, long TenantId, long TaskId, string? TaskNo, string TaskTitle, string EntityName, long EntityId,
    string? LastSeenStatus, int SeenChanges, long? AssigneeUserId);

// ---- repository --------------------------------------------------------------------------------------------------------------------------

public interface IWorkLinkRepository
{
    Task<IReadOnlyList<LinkedRecord>> RecordsAsync(long tenantId, string entityName, IReadOnlyCollection<long> ids);
    Task<IReadOnlyList<LinkedRecord>> SearchAsync(long tenantId, long companyId, string entityName, long projectId, string? search, int max);

    Task<IReadOnlyList<TaskLinkRow>> LinksAsync(long taskId);
    Task<int> LinkCountAsync(long taskId);
    Task<long?> LinkIdAsync(long taskId, string entityName, long entityId);
    Task<long> InsertAsync(long tenantId, long companyId, long projectId, long taskId, string entityName, long entityId, string kind, string? clientRequestId,
        string? status, long userId);
    Task DeleteAsync(long linkId);
    Task<(long TaskId, string EntityName, long EntityId, long CreatedBy)?> ByClientRequestAsync(long tenantId, string clientRequestId);

    Task<IReadOnlyList<RecordTaskDto>> TasksOfRecordAsync(long tenantId, long companyId, string entityName, long entityId, ProjectScope scope, long userId,
        DateOnly today);

    Task<IReadOnlyList<WbsTaskRollup>> WbsRollupAsync(long tenantId, long projectId, long? wbsItemId);
    Task<IReadOnlyList<long>> WbsTaskIdsAsync(long tenantId, long projectId, long wbsItemId);

    Task<IReadOnlyList<(long TenantId, long CompanyId)>> CompaniesWithWatchedLinksAsync();
    Task<IReadOnlyList<LinkWatchRow>> WatchRowsAsync(long tenantId, long companyId, int max);
    Task MarkSeenAsync(long linkId, string status, DateTime at);
}

// ---- service -----------------------------------------------------------------------------------------------------------------------------

/// <summary>
/// Tasks ↔ construction records (V089). Every link is checked on the server: the record exists and is not deleted, belongs to the caller's tenant
/// and company AND to the task's project, and the caller may view it (the record module's own view permission with the project scope – otherwise
/// 404, nothing about the record is revealed). A task created from a record is created by <see cref="WorkTaskService.CreateAsync"/> (same rules)
/// together with its link in one transaction, once per client request id. Physical progress is never derived from task %: a WBS item whose
/// tasks are all done only gets a PROPOSAL, which creates a draft progress report through the existing flow (submit → verify by another person).
/// </summary>
public sealed class WorkLinkService(IWorkLinkRepository repo, IWorkTaskRepository tasks, WorkTaskService taskService, ConstructionService construction,
    IConstructionRepository projects, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit, INotificationService notifications,
    IClock clock, SystemActor system)
{
    private static readonly Regex ClientRx = new("^[A-Za-z0-9_-]{8,64}$", RegexOptions.Compiled);
    private static readonly string[] OpenProject = [ProjectStatus.Planning, ProjectStatus.Active];

    // ---- access helpers ------------------------------------------------------------------------------------------------------------------

    /// <summary>Same visibility as the task screens: tasks of projects in scope, or tasks the caller takes part in. Otherwise 404.</summary>
    private async Task<TaskHead> TaskAsync(long taskId)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTask.View);
        var h = await tasks.HeadAsync(me.TenantId, me.CompanyId, taskId, me.UserId) ?? throw new NotFoundException("Công việc", taskId);
        if (h.AssigneeUserId != me.UserId && h.MyRoles.Count == 0) await authz.EnsureProjectAccessAsync(h.ProjectId, Permissions.WorkTask.View);
        return h;
    }

    private async Task<bool> ManagesAsync(long projectId)
    {
        if (!await authz.HasPermissionAsync(Permissions.WorkTask.Manage)) return false;
        try { await authz.EnsureProjectAccessAsync(projectId, Permissions.WorkTask.Manage); return true; }
        catch (NotFoundException) { return false; }
    }

    /// <summary>Links are edited by the people who work on the task (assignee, collaborators, approvers) and task managers.</summary>
    private async Task<bool> CanEditLinksAsync(TaskHead h) => h.Involved(me.UserId) || await ManagesAsync(h.ProjectId);

    private async Task<bool> CanViewAsync(TaskLinkTarget t, long? projectId)
    {
        if (projectId is not { } pid || !await authz.HasPermissionAsync(t.ViewPermission)) return false;
        try { await authz.EnsureProjectAccessAsync(pid, t.ViewPermission); return true; }
        catch (NotFoundException) { return false; }
    }

    /// <summary>The record if it exists in the caller's tenant + company, is not deleted and may be viewed; otherwise 404 (no existence leak).</summary>
    private async Task<(TaskLinkTarget Target, LinkedRecord Record)> RecordAsync(string? entityName, long entityId)
    {
        var t = TaskLinkValues.Target(entityName);
        var r = (await repo.RecordsAsync(me.TenantId, t.EntityName, [entityId])).FirstOrDefault();
        if (r is null || r.IsDeleted || r.CompanyId != me.CompanyId || !await CanViewAsync(t, r.ProjectId)) throw new NotFoundException(t.Label, entityId);
        return (t, r);
    }

    // ---- link types & candidates ---------------------------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<LinkTypeDto>> TypesAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTask.View);
        var list = new List<LinkTypeDto>();
        foreach (var t in TaskLinkValues.Targets)
            list.Add(new LinkTypeDto(t.EntityName, t.Label, await authz.HasPermissionAsync(t.ViewPermission), t.CanCreateFrom, t.FollowUpStatuses, t.StatusLabels));
        return list;
    }

    /// <summary>Records of the task's project the caller may view, to pick one to link (code / title search, 20 at most).</summary>
    public async Task<IReadOnlyList<LinkCandidateDto>> CandidatesAsync(long taskId, string entityName, string? search)
    {
        var h = await TaskAsync(taskId);
        var t = TaskLinkValues.Target(entityName);
        if (!await CanViewAsync(t, h.ProjectId)) throw new ForbiddenException($"Bạn không có quyền xem {t.Label.ToLowerInvariant()} của dự án này.");
        var term = AdminService.Optional(search, "search", 100);
        var linked = (await repo.LinksAsync(taskId)).Where(l => l.EntityName == t.EntityName).Select(l => l.EntityId).ToHashSet();
        return (await repo.SearchAsync(me.TenantId, me.CompanyId, t.EntityName, h.ProjectId, term, 20))
            .Select(r => new LinkCandidateDto(r.EntityId, r.Code, r.Title, r.Status, t.StatusLabel(r.Status), r.DueDate, linked.Contains(r.EntityId))).ToList();
    }

    // ---- links of a task -----------------------------------------------------------------------------------------------------------------

    public async Task<TaskLinksView> LinksAsync(long taskId)
    {
        var h = await TaskAsync(taskId);
        return await ViewAsync(h);
    }

    private async Task<TaskLinksView> ViewAsync(TaskHead h)
    {
        var rows = await repo.LinksAsync(h.Id);
        var dtos = new List<TaskLinkDto>();
        foreach (var g in rows.GroupBy(r => r.EntityName))
        {
            var t = TaskLinkValues.ByName[g.Key];
            var records = (await repo.RecordsAsync(me.TenantId, t.EntityName, g.Select(x => x.EntityId).ToList())).ToDictionary(r => r.EntityId);
            foreach (var l in g)
            {
                records.TryGetValue(l.EntityId, out var r);
                var exists = r is { IsDeleted: false } && r.CompanyId == me.CompanyId;
                var visible = exists && await CanViewAsync(t, r!.ProjectId);
                dtos.Add(visible
                    ? new TaskLinkDto(l.Id, t.EntityName, t.Label, l.EntityId, l.LinkKind, true, true, r!.Code, r.Title, r.Status, t.StatusLabel(r.Status), r.DueDate,
                        l.CreatedByName, l.CreatedAt)
                    : new TaskLinkDto(l.Id, t.EntityName, t.Label, l.EntityId, l.LinkKind, false, exists, null, null, null, null, null, l.CreatedByName, l.CreatedAt));
            }
        }
        var ordered = dtos.OrderBy(d => d.CreatedAt).ThenBy(d => d.Id).ToList();
        var core = await tasks.CoreAsync(me.TenantId, h.Id, clock.Today);
        WbsProposalDto? proposal = null;
        // the proposal is part of the project's view: a task participant outside the project scope simply does not see it
        if (core?.WbsItemId is { } w)
            try { proposal = (await ProposalsAsync(h.ProjectId, w)).FirstOrDefault(); }
            catch (NotFoundException) { proposal = null; }
        return new TaskLinksView(h.Id, h.ProjectId, TaskValues.Open.Contains(h.Category) && await CanEditLinksAsync(h), ordered, proposal);
    }

    public async Task<TaskLinksView> AddLinkAsync(long taskId, TaskLinkInput input)
    {
        var h = await TaskAsync(taskId);
        if (!await CanEditLinksAsync(h)) throw new ForbiddenException("Chỉ người thực hiện, người phối hợp, người duyệt hoặc người quản lý công việc mới liên kết được.");
        if (!TaskValues.Open.Contains(h.Category)) throw new BusinessRuleException("TASK_CLOSED", "Công việc đã hoàn thành hoặc đã hủy – mở lại trước khi liên kết.");
        if (input.EntityId <= 0) throw ValidationException.For("entityId", "Chưa chọn bản ghi.");
        var (t, r) = await RecordAsync(input.EntityName, input.EntityId);
        if (r.ProjectId != h.ProjectId) throw ValidationException.For("entityId", $"{t.Label} không thuộc dự án của công việc.");
        if (await repo.LinkIdAsync(h.Id, t.EntityName, r.EntityId) is not null) return await ViewAsync(h);
        if (await repo.LinkCountAsync(h.Id) >= TaskLinkValues.MaxLinksPerTask)
            throw new BusinessRuleException("TOO_MANY_LINKS", $"Một công việc liên kết tối đa {TaskLinkValues.MaxLinksPerTask} bản ghi.");
        try
        {
            await db.InTransactionAsync(async () =>
            {
                var id = await repo.InsertAsync(me.TenantId, me.CompanyId, h.ProjectId, h.Id, t.EntityName, r.EntityId, TaskLinkValues.Related, null, r.Status, me.UserId);
                await audit.WriteAsync("LINK", TaskValues.EntityName, h.Id, null, new { linkId = id, t.EntityName, r.EntityId });
            });
        }
        catch (ConflictException)
        {
            // the same link added concurrently is already there; anything else is a real conflict
            if (await repo.LinkIdAsync(h.Id, t.EntityName, r.EntityId) is null) throw;
        }
        return await ViewAsync(h);
    }

    public async Task<TaskLinksView> RemoveLinkAsync(long taskId, long linkId)
    {
        var h = await TaskAsync(taskId);
        if (!await CanEditLinksAsync(h)) throw new ForbiddenException("Chỉ người thực hiện, người phối hợp, người duyệt hoặc người quản lý công việc mới bỏ liên kết được.");
        if (!TaskValues.Open.Contains(h.Category)) throw new BusinessRuleException("TASK_CLOSED", "Công việc đã hoàn thành hoặc đã hủy – mở lại trước khi bỏ liên kết.");
        var link = (await repo.LinksAsync(h.Id)).FirstOrDefault(l => l.Id == linkId) ?? throw new NotFoundException("Liên kết", linkId);
        if (link.LinkKind == TaskLinkValues.Progress)
            throw new BusinessRuleException("LINK_PROTECTED", "Liên kết với báo cáo tiến độ đề xuất là dấu vết kiểm soát – không bỏ được.");
        await db.InTransactionAsync(async () =>
        {
            await repo.DeleteAsync(link.Id);
            await audit.WriteAsync("UNLINK", TaskValues.EntityName, h.Id, new { linkId = link.Id, link.EntityName, link.EntityId, link.LinkKind }, null);
        });
        return await ViewAsync(h);
    }

    // ---- a record's own screen: its tasks + "Tạo công việc" ------------------------------------------------------------------------------

    public async Task<RecordTasksView> RecordTasksAsync(string entityName, long entityId)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTask.View);
        var (t, r) = await RecordAsync(entityName, entityId);
        var scope = await authz.GetProjectScopeAsync(Permissions.WorkTask.View);
        var list = await repo.TasksOfRecordAsync(me.TenantId, me.CompanyId, t.EntityName, r.EntityId, scope, me.UserId, clock.Today);
        var blocked = await CreateBlockedAsync(t, r);
        return new RecordTasksView(t.EntityName, t.Label, r.EntityId, r.ProjectId!.Value, r.Code, r.Title, r.Status, t.StatusLabel(r.Status), blocked is null,
            blocked, blocked is null ? Draft(t, r) : null, list);
    }

    private async Task<string?> CreateBlockedAsync(TaskLinkTarget t, LinkedRecord r)
    {
        if (!t.CanCreateFrom) return "Loại bản ghi này chỉ liên kết được, không tạo công việc trực tiếp.";
        if (!t.FollowUpStatuses.Contains(r.Status)) return $"{t.Label} ở trạng thái “{t.StatusLabel(r.Status)}” – không cần tạo công việc tiếp theo.";
        if (!await ManagesAsync(r.ProjectId!.Value)) return "Bạn không có quyền tạo công việc trong dự án này.";
        var p = await projects.ProjectAsync(me.TenantId, me.CompanyId, r.ProjectId.Value);
        if (p is null || !OpenProject.Contains(p.Value.Status)) return "Dự án không ở trạng thái đang thực hiện.";
        return null;
    }

    private FollowUpDraft Draft(TaskLinkTarget t, LinkedRecord r)
    {
        var verb = t.EntityName switch
        {
            "ops.FieldIssue" or "ops.NonConformance" or "ops.SafetyRecord" => "Khắc phục",
            "ctr.Obligation" => "Thực hiện nghĩa vụ",
            "pur.PurchaseRequest" or "pur.PurchaseOrder" => "Theo dõi giao hàng",
            "acp.Acceptance" => r.Status == "REJECTED" ? "Xử lý nghiệm thu bị từ chối" : "Hoàn tất nghiệm thu",
            _ => "Xử lý",
        };
        var title = $"{verb} {r.Code} – {r.Title}".Trim(' ', '–');
        if (title.Length > 255) title = title[..254] + "…";
        return new FollowUpDraft(r.ProjectId!.Value, title, $"Theo dõi từ {t.Label.ToLowerInvariant()} {r.Code}.", TaskLinkValues.PriorityFor(r.Severity),
            r.AssigneeUserId, r.WbsItemId, r.DueDate is { } d && d >= clock.Today ? d : null);
    }

    /// <summary>
    /// Creates a task from a record and links it (kind SOURCE) in one transaction. The same clientRequestId always returns the task it created
    /// first (double click, retry after a network error, two tabs): never a second task. The task itself goes through every rule of
    /// <see cref="WorkTaskService.CreateAsync"/> (prj.task.manage + project scope, open project, assignee, WBS of the project, dates).
    /// </summary>
    public async Task<TaskDetail> CreateFromRecordAsync(string entityName, long entityId, FollowUpTaskInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTask.Manage);
        var client = (input.ClientRequestId ?? "").Trim();
        if (!ClientRx.IsMatch(client)) throw ValidationException.For("clientRequestId", "Mã yêu cầu không hợp lệ.");
        var (t, r) = await RecordAsync(entityName, entityId);
        if (await ExistingAsync(client, t.EntityName, r.EntityId) is { } done) return done;
        if (await CreateBlockedAsync(t, r) is { } why) throw new BusinessRuleException("FOLLOW_UP_NOT_ALLOWED", why);
        var task = new TaskInput(r.ProjectId!.Value, null, input.Title, input.Description, input.Priority, input.AssigneeUserId, input.WbsItemId, input.StartDate,
            input.DueDate, input.EstimatedHours, input.ReminderAt, input.RequiresApproval);
        try
        {
            return await db.InTransactionAsync(async () =>
            {
                var created = await taskService.CreateAsync(task);
                await repo.InsertAsync(me.TenantId, me.CompanyId, r.ProjectId.Value, created.Task.Id, t.EntityName, r.EntityId, TaskLinkValues.Source, client,
                    r.Status, me.UserId);
                await audit.WriteAsync("CREATE_FROM", TaskValues.EntityName, created.Task.Id, null, new { t.EntityName, r.EntityId, r.Code });
                return created;
            });
        }
        catch (ConflictException)
        {
            // a concurrent request with the same id won the race; ours was rolled back as a whole (task included)
            if (await ExistingAsync(client, t.EntityName, r.EntityId) is { } raced) return raced;
            throw;
        }
    }

    private async Task<TaskDetail?> ExistingAsync(string client, string entityName, long entityId)
    {
        if (await repo.ByClientRequestAsync(me.TenantId, client) is not { } x) return null;
        if (x.EntityName != entityName || x.EntityId != entityId || x.CreatedBy != me.UserId)
            throw new ConflictException("Mã yêu cầu đã được dùng cho một yêu cầu khác.", "CLIENT_REQUEST_REUSED");
        return await taskService.GetAsync(x.TaskId);
    }

    // ---- WBS progress proposals ----------------------------------------------------------------------------------------------------------

    /// <summary>
    /// WBS items of a project that have tasks attached, with the proposal rule evaluated: <c>ALL_LINKED_TASKS_DONE</c> – at least one task, every
    /// task that is not cancelled is done. A ready item may get a DRAFT progress report (never a verified one) through <see cref="ProposeAsync"/>.
    /// </summary>
    public async Task<IReadOnlyList<WbsProposalDto>> ProposalsAsync(long projectId, long? wbsItemId = null)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTask.View);
        await authz.EnsureProjectAccessAsync(projectId, Permissions.WorkTask.View);
        var rollup = await repo.WbsRollupAsync(me.TenantId, projectId, wbsItemId);
        if (rollup.Count == 0) return [];
        var verified = (await projects.LatestVerifiedAsync(projectId)).ToDictionary(v => v.WbsItemId, v => v.ProgressPercent);
        var canPropose = await authz.HasPermissionAsync(Permissions.Construction.DiaryManage);
        if (canPropose)
            try { await authz.EnsureProjectAccessAsync(projectId, Permissions.Construction.DiaryManage); }
            catch (NotFoundException) { canPropose = false; }
        var list = new List<WbsProposalDto>();
        foreach (var w in rollup)
        {
            var pct = verified.GetValueOrDefault(w.WbsItemId);
            var pending = await projects.PendingProgressCountAsync(w.WbsItemId, null) > 0;
            var reason = !w.IsLeaf ? "Chỉ báo cáo tiến độ cho hạng mục WBS cấp cuối."
                : w.WbsStatus != "ACTIVE" ? "Hạng mục WBS đang ngừng sử dụng."
                : w.DoneCount < w.TaskCount || w.TaskCount == 0 ? $"Còn {w.TaskCount - w.DoneCount} công việc chưa hoàn thành."
                : pct >= 100 ? "Tiến độ đã xác nhận đạt 100%."
                : pending ? "Hạng mục đang có báo cáo tiến độ chưa xác nhận."
                : null;
            list.Add(new WbsProposalDto(w.WbsItemId, w.WbsCode, w.WbsName, w.IsLeaf, w.TaskCount, w.DoneCount, pct, pending, reason is null, reason, canPropose,
                TaskLinkValues.RuleAllTasksDone));
        }
        return list;
    }

    /// <summary>
    /// Turns a ready proposal into a DRAFT progress report of the existing flow (ConstructionService – ops.diary.manage, open project, leaf WBS,
    /// no regression, no pending report), optionally submitted for verification, and links the tasks to it (kind PROGRESS). Verification – the
    /// only step that changes physical progress – stays with another person holding ops.progress.verify.
    /// </summary>
    public async Task<ProgressProposalResult> ProposeAsync(ProgressProposalInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTask.View);
        var p = (await ProposalsAsync(input.ProjectId, input.WbsItemId)).FirstOrDefault()
                ?? throw ValidationException.For("wbsItemId", "Hạng mục WBS không có công việc gắn kèm trong dự án.");
        if (!p.Ready) throw new BusinessRuleException("PROPOSAL_NOT_READY", p.Reason ?? "Chưa đủ điều kiện đề xuất.");
        if (input.ProgressPercent is <= 0 or > 100) throw ValidationException.For("progressPercent", "Tiến độ đề xuất phải lớn hơn 0 và không quá 100%.");
        var taskIds = await repo.WbsTaskIdsAsync(me.TenantId, input.ProjectId, input.WbsItemId);
        var note = AdminService.Optional(input.Note, "note", 1500);
        var codes = new List<string>();
        foreach (var id in taskIds.Take(20)) if ((await tasks.CoreAsync(me.TenantId, id, clock.Today))?.TaskNo is { } no) codes.Add(no);
        var fullNote = $"Đề xuất từ công việc đã hoàn thành ({TaskLinkValues.RuleAllTasksDone}): {string.Join(", ", codes)}{(taskIds.Count > 20 ? "…" : "")}"
                       + (note is null ? "" : $". {note}");
        var entry = await db.InTransactionAsync(async () =>
        {
            var e = await construction.CreateProgressAsync(input.ProjectId,
                new ProgressInput(input.WbsItemId, null, input.EntryDate, null, Math.Round(input.ProgressPercent, 2), null, fullNote.Length > 2000 ? fullNote[..2000] : fullNote));
            foreach (var id in taskIds)
                await repo.InsertAsync(me.TenantId, me.CompanyId, input.ProjectId, id, "ops.ProgressEntry", e.Id, TaskLinkValues.Progress, null, e.Status, me.UserId);
            await audit.WriteAsync("PROPOSE_PROGRESS", "ops.ProgressEntry", e.Id, null, new { input.WbsItemId, taskIds, input.ProgressPercent, rule = TaskLinkValues.RuleAllTasksDone });
            return e;
        });
        if (input.Submit) entry = await construction.SubmitProgressAsync(entry.Id);
        return new ProgressProposalResult(entry, taskIds);
    }

    // ---- status watch (system job) -------------------------------------------------------------------------------------------------------

    public Task<IReadOnlyList<(long TenantId, long CompanyId)>> WatchCompaniesAsync()
    {
        if (!system.Active || system.UserId != 0) throw new ForbiddenException("Chỉ tác vụ hệ thống được quét liên kết công việc.");
        return repo.CompaniesWithWatchedLinksAsync();
    }

    /// <summary>
    /// Compares the status of every record linked to an OPEN task with the status last seen; a change into one of the record kind's notice statuses
    /// is announced once to the task's assignee and members (de-duplication key per link and transition). The notice names the record kind and its
    /// new status only – not its code or content, which a task member might not be allowed to see. Returns the number of notifications created.
    /// </summary>
    public async Task<int> RunStatusWatchAsync()
    {
        if (!system.Active || system.UserId != 0) throw new ForbiddenException("Chỉ tác vụ hệ thống được quét liên kết công việc.");
        var sent = 0;
        var rows = await repo.WatchRowsAsync(system.TenantId, system.CompanyId, 1000);
        foreach (var g in rows.GroupBy(r => r.EntityName))
        {
            var t = TaskLinkValues.ByName[g.Key];
            var records = (await repo.RecordsAsync(system.TenantId, t.EntityName, g.Select(x => x.EntityId).Distinct().ToList())).ToDictionary(r => r.EntityId);
            foreach (var l in g)
            {
                var status = records.TryGetValue(l.EntityId, out var r) && !r.IsDeleted ? r.Status : TaskLinkValues.Deleted;
                if (status == l.LastSeenStatus) continue;
                if (l.LastSeenStatus is not null && t.NoticeStatuses.Contains(status))
                {
                    var to = (await tasks.MemberRolesAsync(l.TaskId)).Select(m => m.UserId).Append(l.AssigneeUserId ?? 0).Where(u => u != 0).Distinct().ToList();
                    var label = status == TaskLinkValues.Deleted ? "đã bị xóa" : $"chuyển sang “{t.StatusLabel(status)}”";
                    if (to.Count > 0)
                        sent += await notifications.NotifyOnceAsync(l.TenantId, to,
                            $"tasklink:{l.LinkId}:{l.SeenChanges + 1}:{status}", "TASK",
                            $"{l.TaskNo ?? "Công việc"}: {t.Label} liên kết {label}", l.TaskTitle, TaskValues.EntityName, l.TaskId);
                }
                await repo.MarkSeenAsync(l.LinkId, status, clock.UtcNow);
            }
        }
        return sent;
    }
}

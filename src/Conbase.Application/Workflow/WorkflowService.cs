using System.Data;
using System.Globalization;
using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Workflow;

/// <summary>
/// Shared approval engine (Module 17), aligned with the shared workflow-engine design (HrOnline v2 WORKFLOW_ARCHITECTURE.md, V093):
/// line manager of level n, quorum steps, whitelisted step conditions, per-step return / comment options, a side-effect-free simulation,
/// bulk decisions and conditional (PENDING + row version) task updates.
/// Sequential steps, parallel approvers inside a step (ANY / ALL / QUORUM),
/// amount thresholds, delegation, return-for-revision, rejection, SLA due dates and full history.
/// Approvers per step: a role (in the document's company / branch / project scope), a named person, the project manager, the head of the submitter's
/// department, the submitter's line manager (the head of their department, or above it when they head it themselves) or the head of the parent department.
/// A step can be passed automatically when its approver already approved an earlier step of the same request (SkipIfApproved, history AUTO_APPROVE).
/// Segregation of duties: the submitter can never approve their own document.
/// </summary>
public sealed class WorkflowService(
    IWorkflowRepository repo, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit, IClock clock,
    INotificationService notifications, IEnumerable<IWorkflowDocumentHandler> handlers)
{
    private static readonly string[] ApproverTypes = ["ROLE", "USER", "PROJECT_MANAGER", "DEPARTMENT_HEAD", "REQUESTER_MANAGER", "PARENT_DEPARTMENT_HEAD", "LINE_MANAGER"];

    // ------------------------------------------------------------ definitions
    public async Task<IReadOnlyList<DefinitionDto>> ListDefinitionsAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Workflow.DefinitionManage);
        return await repo.ListDefinitionsAsync(me.TenantId);
    }

    /// <summary>Definitions are versioned: saving creates a new version and deactivates the previous one (running instances keep theirs).</summary>
    public async Task<DefinitionDto> SaveDefinitionAsync(DefinitionInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Workflow.DefinitionManage);
        var (code, name, steps, graph) = await ValidateDefinitionAsync(input);

        return await db.InTransactionAsync(async () =>
        {
            var version = await repo.NextVersionAsync(me.TenantId, code);
            foreach (var old in (await repo.ListDefinitionsAsync(me.TenantId)).Where(d => d.WorkflowCode == code && d.IsActive))
                await repo.DeactivateDefinitionAsync(me.TenantId, old.Id, me.UserId);
            var id = await repo.InsertDefinitionAsync(me.TenantId, input with { WorkflowCode = code, WorkflowName = name, Graph = graph }, version, me.UserId);
            foreach (var s in steps.OrderBy(s => s.Step.StepNo))
                await repo.InsertStepAsync(me.TenantId, id, s.Step, WorkflowConditions.Serialize(s.Conditions), s.ConditionText, me.UserId, s.NodeId);
            var created = (await repo.GetDefinitionAsync(me.TenantId, id))!;
            await audit.WriteAsync("CREATE", "wf.WorkflowDefinition", id, null, created);
            return created;
        });
    }

    private sealed record ValidStep(StepInput Step, IReadOnlyList<StepCondition> Conditions, string? ConditionText, string? NodeId = null);

    /// <summary>
    /// All checks of a definition (used by save and by the simulation of an unsaved draft). Normalises step options.
    /// A definition is either linear (<see cref="DefinitionInput.Steps"/>) or a diagram (<see cref="DefinitionInput.Graph"/>, V094): for a diagram the
    /// steps are its approval nodes, numbered in diagram order, and the returned graph carries the readable text of every branch.
    /// </summary>
    private async Task<(string Code, string Name, IReadOnlyList<ValidStep> Steps, WorkflowGraph? Graph)> ValidateDefinitionAsync(DefinitionInput input)
    {
        var code = AdminService.NormalizeCode(input.WorkflowCode, "workflowCode");
        var name = AdminService.Required(input.WorkflowName, "workflowName");
        if (!DocumentTypes.All.Contains(input.DocumentType)) throw ValidationException.For("documentType", "Loại chứng từ không hợp lệ.");
        if (input.MinAmount is { } mi && input.MaxAmount is { } ma && ma < mi) throw ValidationException.For("maxAmount", "Giá trị tối đa phải ≥ tối thiểu.");
        if (input.Priority is < 0 or > 1000) throw ValidationException.For("priority", "Độ ưu tiên từ 0 đến 1000.");
        if (!await repo.ScopeExistsAsync(me.TenantId, input.CompanyId, input.BranchId, input.ProjectId))
            throw ValidationException.For("companyId", "Phạm vi áp dụng (công ty/chi nhánh/dự án) không hợp lệ.");
        var fields = ConditionFieldsFor(input.DocumentType);
        var result = new List<ValidStep>();

        if (input.Graph is not null)
        {
            var (graph, order) = GraphRules.Validate(input.Graph, fields);
            for (var i = 0; i < order.Count; i++)
                result.Add(await ValidateStepAsync(order[i].Step! with { StepNo = i + 1 }, fields) with { NodeId = order[i].Id });
            var nodes = new List<GraphNode>();
            foreach (var n in graph.Nodes!)
            {
                if (n.Type == GraphRules.Condition)
                {
                    var branches = new List<GraphBranch>();
                    foreach (var b in n.Branches!)
                        branches.Add(b with { ConditionText = WorkflowConditions.Describe(b.Conditions!, fields, await ConditionNamesAsync(b.Conditions!, fields, true)) });
                    nodes.Add(n with { Branches = branches });
                    continue;
                }
                if (n.Type == GraphRules.Approval)
                {
                    nodes.Add(n with { Step = result.First(r => r.NodeId == n.Id).Step });
                    continue;
                }
                if (n.Notify is { } nt)
                {
                    if (nt.RoleId is { } role && !await repo.RoleExistsAsync(me.TenantId, role))
                        throw ValidationException.For("graph.nodes", $"Vai trò nhận thông báo của “{GraphRules.Label(n)}” không tồn tại.");
                    if (nt.UserId is { } u && !await repo.IsActiveInternalUserAsync(me.TenantId, u))
                        throw ValidationException.For("graph.nodes", $"Người nhận thông báo của “{GraphRules.Label(n)}” phải là người dùng nội bộ đang hoạt động.");
                }
                nodes.Add(n);
            }
            return (code, name, result, graph with { Nodes = nodes });
        }

        var steps = input.Steps ?? [];
        if (steps.Count == 0) throw ValidationException.For("steps", "Quy trình cần ít nhất một bước.");
        if (steps.Select(s => s.StepNo).Distinct().Count() != steps.Count || steps.Any(s => s.StepNo < 1))
            throw ValidationException.For("steps", "Số thứ tự bước phải duy nhất và ≥ 1.");
        foreach (var s in steps) result.Add(await ValidateStepAsync(s, fields));
        return (code, name, result, null);
    }

    /// <summary>Checks of one approval step (linear step or approval node of a diagram).</summary>
    private async Task<ValidStep> ValidateStepAsync(StepInput s, IReadOnlyList<ConditionField> fields)
    {
        {
            AdminService.Required(s.StepName, "steps.stepName");
            if (!WorkflowRules.ApprovalModes.Contains(s.ApprovalMode)) throw ValidationException.For("steps.approvalMode", "Chế độ phê duyệt không hợp lệ.");
            if (!ApproverTypes.Contains(s.ApproverType)) throw ValidationException.For("steps.approverType", "Loại người duyệt không hợp lệ.");
            if (s.ApproverType == "ROLE" && s.ApproverRoleId is null) throw ValidationException.For("steps.approverRoleId", "Chọn vai trò phê duyệt.");
            if (s.ApproverType == "USER" && s.ApproverUserId is null) throw ValidationException.For("steps.approverUserId", "Chọn người phê duyệt.");
            if (s.ApproverType == "LINE_MANAGER" && s.ManagerLevel is not (>= 1 and <= WorkflowRules.MaxManagerLevel))
                throw ValidationException.For("steps.managerLevel", $"Cấp quản lý từ 1 đến {WorkflowRules.MaxManagerLevel}.");
            if (s.ApprovalMode == "QUORUM")
            {
                if (s.ApproverType != "ROLE") throw ValidationException.For("steps.approvalMode", "Duyệt theo số lượng (n người) chỉ dùng cho bước theo vai trò.");
                if (s.QuorumCount is not (>= 1 and <= 50)) throw ValidationException.For("steps.quorumCount", "Số người cần duyệt từ 1 đến 50.");
            }
            if (s.SlaHours is < 1) throw ValidationException.For("steps.slaHours", "SLA phải ≥ 1 giờ.");
            if (s.MinAmount is < 0) throw ValidationException.For("steps.minAmount", "Ngưỡng giá trị không được âm.");
            // every referenced role/user must belong to this tenant (ids from another tenant are refused, not silently stored)
            if (s.ApproverType == "ROLE" && !await repo.RoleExistsAsync(me.TenantId, s.ApproverRoleId!.Value))
                throw ValidationException.For("steps.approverRoleId", "Vai trò phê duyệt không tồn tại.");
            if (s.ApproverType == "USER" && !await repo.IsActiveInternalUserAsync(me.TenantId, s.ApproverUserId!.Value))
                throw ValidationException.For("steps.approverUserId", "Người phê duyệt phải là người dùng nội bộ đang hoạt động.");
            if (s.EscalateToRoleId is { } esc && !await repo.RoleExistsAsync(me.TenantId, esc))
                throw ValidationException.For("steps.escalateToRoleId", "Vai trò nhận leo thang không tồn tại.");
            if (s.EscalateToRoleId is not null && s.SlaHours is null)
                throw ValidationException.For("steps.slaHours", "Leo thang cần SLA.");
            var conditions = WorkflowConditions.Validate(s.Conditions, fields);
            var names = await ConditionNamesAsync(conditions, fields, true);
            var normalized = s with
            {
                ManagerLevel = s.ApproverType == "LINE_MANAGER" ? s.ManagerLevel : null,
                QuorumCount = s.ApprovalMode == "QUORUM" ? s.QuorumCount : null,
                Conditions = conditions,
            };
            return new ValidStep(normalized, conditions, WorkflowConditions.Describe(conditions, fields, names));
        }
    }

    /// <summary>Fields a step condition may use for a document type: amount, project, requester's department + what the handler declares.</summary>
    public IReadOnlyList<ConditionField> ConditionFieldsFor(string documentType) =>
        [.. WorkflowConditions.BuiltIn, .. (Handler(documentType)?.ConditionFields ?? []).Where(f => WorkflowConditions.BuiltIn.All(b => b.Field != f.Field))];

    public async Task<IReadOnlyList<ConditionField>> ConditionFieldsAsync(string documentType)
    {
        await authz.EnsurePermissionAsync(Permissions.Workflow.DefinitionManage);
        if (!DocumentTypes.All.Contains(documentType)) throw ValidationException.For("documentType", "Loại chứng từ không hợp lệ.");
        return ConditionFieldsFor(documentType);
    }

    /// <summary>Names of the projects / departments a condition refers to; with <paramref name="mustExist"/> an unknown id (or one of another tenant) is refused.</summary>
    private async Task<Func<string, string, string?>> ConditionNamesAsync(IReadOnlyList<StepCondition> conditions, IReadOnlyList<ConditionField> fields, bool mustExist)
    {
        var lookup = new Dictionary<string, IReadOnlyDictionary<long, string>>();
        foreach (var (field, kind) in new[] { ("project", "project"), ("department", "department") })
        {
            var ids = conditions.Where(c => fields.Any(f => f.Field == c.Field && f.Type == field)).SelectMany(c => c.Values).Select(long.Parse).Distinct().ToList();
            if (ids.Count == 0) continue;
            var names = await repo.NamesAsync(me.TenantId, kind, ids);
            if (mustExist && ids.Any(i => !names.ContainsKey(i)))
                throw ValidationException.For("steps.conditions", field == "project" ? "Dự án trong điều kiện không tồn tại." : "Phòng ban trong điều kiện không tồn tại.");
            lookup[field] = names;
        }
        return (f, v) =>
        {
            var type = fields.FirstOrDefault(x => x.Field == f)?.Type;
            return type is not null && lookup.TryGetValue(type, out var m) && m.TryGetValue(long.Parse(v, CultureInfo.InvariantCulture), out var n) ? n : null;
        };
    }

    /// <summary>Stops a definition from being used for new submissions; running instances keep their steps.</summary>
    public async Task<DefinitionDto> DeactivateDefinitionAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Workflow.DefinitionManage);
        return await db.InTransactionAsync(async () =>
        {
            var before = await repo.GetDefinitionAsync(me.TenantId, id) ?? throw new NotFoundException("Quy trình", id);
            if (!before.IsActive) throw new ConflictException("Quy trình đã ngừng áp dụng.", "DEFINITION_INACTIVE");
            await repo.DeactivateDefinitionAsync(me.TenantId, id, me.UserId);
            var after = (await repo.GetDefinitionAsync(me.TenantId, id))!;
            await audit.WriteAsync("DEACTIVATE", "wf.WorkflowDefinition", id, new { before.IsActive }, new { after.IsActive });
            return after;
        });
    }

    // ------------------------------------------------------------ delegations (vắng mặt → ủy quyền)
    /// <summary>Colleagues an internal user may delegate to (same company). Portal users get 403.</summary>
    public async Task<IReadOnlyList<UserPick>> DelegateCandidatesAsync(string? search)
    {
        if (!await repo.IsActiveInternalUserAsync(me.TenantId, me.UserId)) throw new ForbiddenException();
        return await repo.DelegateCandidatesAsync(me.TenantId, me.CompanyId, me.UserId, string.IsNullOrWhiteSpace(search) ? null : search.Trim());
    }

    /// <summary>Active internal colleagues of the current company (the caller included) for "responsible / assignee" pickers.
    /// Same lookup as delegations; portal (supplier / client) accounts cannot list staff.</summary>
    public async Task<IReadOnlyList<UserPick>> StaffAsync(string? search)
    {
        if (!await repo.IsActiveInternalUserAsync(me.TenantId, me.UserId)) throw new ForbiddenException();
        var s = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        if (s is { Length: > 100 }) throw ValidationException.For("search", "Tối đa 100 ký tự.");
        return await repo.DelegateCandidatesAsync(me.TenantId, me.CompanyId, 0, s);
    }

    public async Task<PagedResult<DelegationDto>> ListDelegationsAsync(DelegationQuery q)
    {
        var all = string.Equals(q.Box, "all", StringComparison.OrdinalIgnoreCase);
        if (all) await authz.EnsurePermissionAsync(Permissions.Workflow.DelegationManage);
        return await repo.ListDelegationsAsync(me.TenantId, all ? null : me.UserId, q.ActiveOnly ?? false, q, clock.Today);
    }

    /// <summary>
    /// From the start date, new approval tasks for the delegator go to the delegate (tasks already assigned stay where they are
    /// and can be handed over with the task's own "Ủy quyền" action). Periods of one user may not overlap for the same document type.
    /// </summary>
    public async Task<DelegationDto> CreateDelegationAsync(DelegationInput input)
    {
        var from = input.FromUserId ?? me.UserId;
        if (from != me.UserId) await authz.EnsurePermissionAsync(Permissions.Workflow.DelegationManage);
        if (!await repo.IsActiveInternalUserAsync(me.TenantId, from)) throw ValidationException.For("fromUserId", "Người ủy quyền không hợp lệ.");
        if (input.ToUserId == from) throw ValidationException.For("toUserId", "Không thể ủy quyền cho chính mình.");
        if (!await repo.IsActiveInternalUserAsync(me.TenantId, input.ToUserId)) throw ValidationException.For("toUserId", "Người nhận phải là người dùng nội bộ đang hoạt động.");
        if (!await repo.UsersShareCompanyAsync(me.TenantId, from, input.ToUserId)) throw ValidationException.For("toUserId", "Người nhận phải cùng công ty với người ủy quyền.");
        if (input.DocumentType is { } dt && !DocumentTypes.All.Contains(dt)) throw ValidationException.For("documentType", "Loại chứng từ không hợp lệ.");
        if (input.EndDate < input.StartDate) throw ValidationException.For("endDate", "Ngày kết thúc phải sau ngày bắt đầu.");
        if (input.EndDate < clock.Today) throw ValidationException.For("endDate", "Thời gian ủy quyền đã qua.");
        if (input.EndDate.DayNumber - input.StartDate.DayNumber > 366) throw ValidationException.For("endDate", "Mỗi lần ủy quyền tối đa 1 năm.");
        return await db.InTransactionAsync(async () =>
        {
            if (await repo.DelegationOverlapsAsync(me.TenantId, from, input.DocumentType, input.StartDate, input.EndDate))
                throw new ConflictException("Đã có ủy quyền trùng thời gian cho loại chứng từ này.", "DELEGATION_OVERLAP");
            var id = await repo.InsertDelegationAsync(me.TenantId, from, input, me.UserId);
            var created = (await repo.GetDelegationAsync(me.TenantId, id))!;
            await audit.WriteAsync("CREATE", "wf.ApprovalDelegation", id, null, created);
            await notifications.NotifyAsync(me.TenantId, [input.ToUserId], "APPROVAL", $"Bạn được ủy quyền phê duyệt thay {created.FromUserName}",
                $"Từ {input.StartDate:dd/MM/yyyy} đến {input.EndDate:dd/MM/yyyy}", "wf.ApprovalDelegation", id);
            return created;
        });
    }

    public async Task<DelegationDto> CancelDelegationAsync(long id)
    {
        var d = await repo.GetDelegationAsync(me.TenantId, id) ?? throw new NotFoundException("Ủy quyền", id);
        if (d.FromUserId != me.UserId && !await authz.HasPermissionAsync(Permissions.Workflow.DelegationManage))
            throw new NotFoundException("Ủy quyền", id);
        return await db.InTransactionAsync(async () =>
        {
            if (!await repo.CancelDelegationAsync(me.TenantId, id, me.UserId)) throw new ConflictException("Ủy quyền đã hủy.", "DELEGATION_INACTIVE");
            var after = (await repo.GetDelegationAsync(me.TenantId, id))!;
            await audit.WriteAsync("CANCEL", "wf.ApprovalDelegation", id, d, after);
            return after;
        });
    }

    public static IReadOnlyList<string> DocumentTypeList => DocumentTypes.All;

    // ------------------------------------------------------------ engine
    /// <summary>The definition a submission uses: most specific scope (project → branch → company → all), then priority.</summary>
    private static DefinitionCandidate? SelectDefinition(IEnumerable<DefinitionCandidate> candidates, long companyId, long? branchId, long? projectId) =>
        candidates
            .Where(c => (c.CompanyId is null || c.CompanyId == companyId)
                        && (c.BranchId is null || c.BranchId == branchId)
                        && (c.ProjectId is null || c.ProjectId == projectId))
            .OrderByDescending(c => c.ProjectId is not null).ThenByDescending(c => c.BranchId is not null)
            .ThenByDescending(c => c.CompanyId is not null).ThenByDescending(c => c.Priority)
            .FirstOrDefault();

    /// <summary>Starts approval for a document. Must be called inside the caller's transaction.</summary>
    public async Task<long> SubmitAsync(SubmitRequest req)
    {
        if (db.Transaction is null) throw new InvalidOperationException("SubmitAsync must run inside a transaction.");
        if (await repo.HasPendingAsync(me.TenantId, req.DocumentType, req.DocumentId))
            throw new ConflictException("Chứng từ đang trong quá trình phê duyệt.", "WORKFLOW_PENDING");

        var def = SelectDefinition(await repo.FindCandidatesAsync(me.TenantId, req.DocumentType, req.Amount), me.CompanyId, req.BranchId, req.ProjectId)
            ?? throw new BusinessRuleException("NO_WORKFLOW", $"Chưa cấu hình quy trình phê duyệt cho loại chứng từ {req.DocumentType}.");

        // the instance pins this definition version (DefinitionId): later edits create a new version and never change running requests
        var steps = await repo.GetStepsAsync(def.Id);
        var now = clock.UtcNow;
        var graph = await repo.GetGraphAsync(def.Id);
        var instanceId = await repo.InsertInstanceAsync(me.TenantId, me.CompanyId, def.Id, req, 0, me.UserId, now);
        if (graph is not null)
        {
            // a diagram: the path is fixed now from the condition branches, on the values as they are at submission
            var subject = await SubjectValuesAsync(req.DocumentType, req.DocumentId, req.Amount, req.ProjectId, me.UserId, null);
            await repo.SetSubjectSnapshotAsync(instanceId, WorkflowConditions.SerializeSubject(subject));
            var route = GraphRules.Route(graph, subject);
            if (route.Outcome == "NO_BRANCH")
                throw new BusinessRuleException("NO_BRANCH", $"Quy trình không có nhánh phù hợp tại “{route.StoppedAt}” cho chứng từ này.");
            if (route.Outcome == "REJECTED")
                throw new BusinessRuleException("ROUTE_REJECTED", $"Theo quy trình phê duyệt, chứng từ này đi tới “{route.StoppedAt}” – không thể trình duyệt.");
            await repo.SetRouteAsync(instanceId, GraphRules.SerializeRoute(route.Steps.Select(r => r.NodeId).ToList()));
        }
        else if (steps.Any(s => s.Conditions.Count > 0))
        {
            // conditions read the values as they were at submission (later edits of the document do not re-route a running request)
            var subject = await SubjectValuesAsync(req.DocumentType, req.DocumentId, req.Amount, req.ProjectId, me.UserId, null);
            await repo.SetSubjectSnapshotAsync(instanceId, WorkflowConditions.SerializeSubject(subject));
        }
        await repo.InsertHistoryAsync(me.TenantId, instanceId, null, WorkflowActions.Submit, me.UserId, null);
        var instance = (await repo.GetInstanceAsync(me.TenantId, instanceId))!;
        var started = await ActivateNextStepAsync(instance, steps, 0, req.BranchId);
        if (!started) throw new BusinessRuleException("NO_APPLICABLE_STEP", "Không có bước phê duyệt áp dụng cho giá trị chứng từ này.");
        await audit.WriteAsync("SUBMIT", "wf.WorkflowInstance", instanceId, null, req);
        return instanceId;
    }

    public async Task<InstanceDetail> ActAsync(long taskId, ActRequest req)
    {
        var instanceId = await ActCoreAsync(taskId, req);
        return (await repo.GetInstanceDetailAsync(me.TenantId, instanceId))!;
    }

    /// <summary>
    /// One decision in its own transaction. Locks the instance first, then the task (the same order for every approver of the document, so two
    /// approvers acting at once queue instead of deadlocking); the task is closed with a conditional update on PENDING + its row version –
    /// the second of two concurrent decisions gets 409 TASK_CLOSED.
    /// </summary>
    private async Task<long> ActCoreAsync(long taskId, ActRequest req)
    {
        var action = (req.Action ?? "").ToUpperInvariant();
        if (action is not (WorkflowActions.Approve or WorkflowActions.Reject or WorkflowActions.Return or WorkflowActions.Delegate))
            throw ValidationException.For("action", "Hành động không hợp lệ.");
        var comment = AdminService.Optional(req.Comment, "comment", 2000);
        if (action is WorkflowActions.Return && comment is null)
            throw ValidationException.For("comment", "Vui lòng nhập lý do.");

        return await db.InTransactionAsync(async () =>
        {
            var peek = await repo.GetTaskAsync(me.TenantId, taskId) ?? throw new NotFoundException("Nhiệm vụ phê duyệt", taskId);
            if (peek.AssigneeUserId != me.UserId) throw new NotFoundException("Nhiệm vụ phê duyệt", taskId);
            var instance = await repo.GetInstanceForUpdateAsync(me.TenantId, peek.InstanceId) ?? throw new NotFoundException("Quy trình", peek.InstanceId);
            var task = await repo.GetTaskForUpdateAsync(me.TenantId, taskId) ?? throw new NotFoundException("Nhiệm vụ phê duyệt", taskId);
            if (task.AssigneeUserId != me.UserId) throw new NotFoundException("Nhiệm vụ phê duyệt", taskId);
            if (task.Status != WorkflowStatus.Pending || instance.Status != WorkflowStatus.Pending)
                throw new ConflictException("Nhiệm vụ đã được xử lý.", "TASK_CLOSED");
            if (instance.SubmittedBy == me.UserId)
                throw new ForbiddenException("Người trình không được tự phê duyệt chứng từ của mình.");

            var now = clock.UtcNow;
            var steps = await repo.GetStepsAsync(instance.DefinitionId);
            var step = steps.First(s => s.Id == task.StepId);
            if (action == WorkflowActions.Reject && step.RequireCommentOnReject && comment is null)
                throw ValidationException.For("comment", "Vui lòng nhập lý do.");
            if (action == WorkflowActions.Return && !step.AllowReturn)
                throw new BusinessRuleException("RETURN_NOT_ALLOWED", "Bước này không cho phép trả lại người trình.");

            async Task Close(string status)
            {
                if (!await repo.CloseTaskAsync(task.Id, task.RowVersion, status, comment, now, me.UserId))
                    throw new ConflictException("Nhiệm vụ đã được xử lý.", "TASK_CLOSED");
            }

            switch (action)
            {
                case WorkflowActions.Delegate:
                    if (!step.AllowDelegate) throw new BusinessRuleException("DELEGATE_NOT_ALLOWED", "Bước này không cho phép ủy quyền.");
                    if (req.DelegateToUserId is not { } to || to == me.UserId || to == instance.SubmittedBy || !await repo.IsActiveInternalUserAsync(me.TenantId, to)
                        || !await repo.UserInCompanyAsync(me.TenantId, to, instance.CompanyId))
                        throw ValidationException.For("delegateToUserId", "Người nhận ủy quyền không hợp lệ.");
                    await Close(WorkflowStatus.Skipped);
                    var newTask = await repo.InsertTaskAsync(me.TenantId, instance.Id, task.StepId, task.StepNo, to, me.UserId, task.DueAt, me.UserId);
                    await repo.InsertHistoryAsync(me.TenantId, instance.Id, task.Id, WorkflowActions.Delegate, me.UserId, comment);
                    await notifications.NotifyAsync(me.TenantId, [to], "APPROVAL", $"Được ủy quyền phê duyệt: {instance.Title}", comment, "wf.WorkflowTask", newTask);
                    break;

                case WorkflowActions.Approve:
                    await Close(WorkflowStatus.Approved);
                    await repo.InsertHistoryAsync(me.TenantId, instance.Id, task.Id, WorkflowActions.Approve, me.UserId, comment);
                    var stepTasks = (await repo.GetTasksAsync(instance.Id)).Where(t => t.StepNo == task.StepNo).ToList();
                    var siblings = stepTasks.Where(t => t.Id != task.Id && t.Status == WorkflowStatus.Pending).ToList();
                    var approved = stepTasks.Count(t => t.Status == WorkflowStatus.Approved);
                    if (!WorkflowRules.StepComplete(step.ApprovalMode, step.QuorumCount, approved, siblings.Count)) break; // wait for the other approvers
                    foreach (var s in siblings) await repo.UpdateTaskAsync(s.Id, WorkflowStatus.Skipped, null, now, me.UserId);
                    if (!await ActivateNextStepAsync(instance, steps, task.StepNo, null))
                    {
                        await repo.UpdateInstanceAsync(instance.Id, task.StepNo, WorkflowStatus.Approved, now, me.UserId);
                        if (Handler(instance.DocumentType) is { } approvedHandler)
                            await approvedHandler.OnApprovedAsync(instance with { Status = WorkflowStatus.Approved });
                        await notifications.NotifyAsync(me.TenantId, [instance.SubmittedBy], "APPROVAL", $"Đã phê duyệt: {instance.Title}", comment, instance.DocumentType, instance.DocumentId);
                    }
                    break;

                case WorkflowActions.Reject:
                case WorkflowActions.Return:
                    var final = action == WorkflowActions.Reject ? WorkflowStatus.Rejected : WorkflowStatus.Returned;
                    await Close(final);
                    await repo.CancelPendingTasksAsync(instance.Id, WorkflowStatus.Cancelled, me.UserId);
                    await repo.UpdateInstanceAsync(instance.Id, task.StepNo, final, now, me.UserId);
                    await repo.InsertHistoryAsync(me.TenantId, instance.Id, task.Id, action, me.UserId, comment);
                    var h = Handler(instance.DocumentType);
                    if (h is not null)
                    {
                        if (final == WorkflowStatus.Rejected) await h.OnRejectedAsync(instance with { Status = final });
                        else await h.OnReturnedAsync(instance with { Status = final });
                    }
                    await notifications.NotifyAsync(me.TenantId, [instance.SubmittedBy], "APPROVAL",
                        final == WorkflowStatus.Rejected ? $"Bị từ chối: {instance.Title}" : $"Yêu cầu bổ sung: {instance.Title}", comment, instance.DocumentType, instance.DocumentId);
                    break;
            }
            await audit.WriteAsync(action, "wf.WorkflowTask", task.Id, task with { RowVersion = [] }, new { action, comment, req.DelegateToUserId });
            return instance.Id;
        }, IsolationLevel.ReadCommitted);
    }

    public const int MaxBulk = 50;

    /// <summary>
    /// Bulk approve / reject from the inbox. Every task goes through <see cref="ActCoreAsync"/> in its own transaction – the same assignee check,
    /// segregation of duties, step options and document-handler rules as a single decision; a failure is reported for that task and the others
    /// continue. REJECT always needs a comment here (even where the step would accept a rejection without one).
    /// </summary>
    public async Task<BulkActResult> BulkActAsync(BulkActRequest req)
    {
        var action = (req.Action ?? "").ToUpperInvariant();
        if (action is not (WorkflowActions.Approve or WorkflowActions.Reject))
            throw ValidationException.For("action", "Duyệt hàng loạt chỉ hỗ trợ Phê duyệt hoặc Từ chối.");
        var ids = (req.TaskIds ?? []).Distinct().ToList();
        if (ids.Count == 0) throw ValidationException.For("taskIds", "Chọn ít nhất một chứng từ.");
        if (ids.Count > MaxBulk) throw ValidationException.For("taskIds", $"Tối đa {MaxBulk} chứng từ mỗi lần.");
        var comment = AdminService.Optional(req.Comment, "comment", 2000);
        if (action == WorkflowActions.Reject && comment is null) throw ValidationException.For("comment", "Từ chối hàng loạt cần nhập lý do.");

        var items = new List<BulkActItem>();
        foreach (var id in ids)
        {
            try
            {
                var instanceId = await ActCoreAsync(id, new ActRequest(action, comment, null));
                var status = (await repo.GetInstanceAsync(me.TenantId, instanceId))?.Status;
                items.Add(new BulkActItem(id, true, null, action == WorkflowActions.Approve ? "Đã phê duyệt." : "Đã từ chối.", status));
            }
            catch (AppException ex)
            {
                items.Add(new BulkActItem(id, false, ex.Code, ex.Message, null));
            }
        }
        return new BulkActResult(items.Count(i => i.Ok), items.Count(i => !i.Ok), items);
    }

    /// <summary>Submitter withdraws a pending request.</summary>
    public async Task CancelAsync(long instanceId, string? comment)
    {
        await db.InTransactionAsync(async () =>
        {
            var instance = await repo.GetInstanceForUpdateAsync(me.TenantId, instanceId) ?? throw new NotFoundException("Quy trình", instanceId);
            if (instance.SubmittedBy != me.UserId) throw new ForbiddenException("Chỉ người trình mới được hủy yêu cầu phê duyệt.");
            if (instance.Status != WorkflowStatus.Pending) throw new ConflictException("Quy trình đã kết thúc.", "INSTANCE_CLOSED");
            await repo.CancelPendingTasksAsync(instanceId, WorkflowStatus.Cancelled, me.UserId);
            await repo.UpdateInstanceAsync(instanceId, instance.CurrentStepNo, WorkflowStatus.Cancelled, clock.UtcNow, me.UserId);
            await repo.InsertHistoryAsync(me.TenantId, instanceId, null, WorkflowActions.Cancel, me.UserId, comment);
            var h = Handler(instance.DocumentType);
            if (h is not null) await h.OnCancelledAsync(instance with { Status = WorkflowStatus.Cancelled });
            await audit.WriteAsync("CANCEL", "wf.WorkflowInstance", instanceId, instance, null);
        });
    }

    public Task<PagedResult<TaskListItem>> MyTasksAsync(TaskQuery q)
    {
        if (q.DocumentType is { Length: > 0 } dt && !DocumentTypes.All.Contains(dt)) throw ValidationException.For("documentType", "Loại chứng từ không hợp lệ.");
        return repo.ListTasksAsync(me.TenantId, me.UserId, q, clock.UtcNow);
    }

    public async Task<InstanceDetail> GetInstanceAsync(long instanceId)
    {
        var detail = await repo.GetInstanceDetailAsync(me.TenantId, instanceId) ?? throw new NotFoundException("Quy trình", instanceId);
        if (!await repo.UserParticipatesAsync(instanceId, me.UserId) && !await authz.HasPermissionAsync(Permissions.Workflow.InstanceView))
            throw new NotFoundException("Quy trình", instanceId);
        return detail;
    }

    public async Task<InstanceDetail?> GetLatestForDocumentAsync(string documentType, long documentId)
    {
        // Readable by participants, holders of wf.instance.view, or users who can view the source document.
        // Anyone else gets null, exactly like a document that was never submitted (no existence leak).
        var id = await repo.FindLatestInstanceIdAsync(me.TenantId, documentType, documentId);
        if (id is null) return null;
        var allowed = await repo.UserParticipatesAsync(id.Value, me.UserId)
            || await authz.HasPermissionAsync(Permissions.Workflow.InstanceView)
            || (Handler(documentType) is { } h && await h.CanViewDocumentAsync(documentId));
        return allowed ? await repo.GetInstanceDetailAsync(me.TenantId, id.Value) : null;
    }

    private IWorkflowDocumentHandler? Handler(string documentType) => handlers.FirstOrDefault(h => h.DocumentType == documentType);

    /// <summary>Values step conditions read: amount, project, the requester's department and the fields the document handler declares.</summary>
    private async Task<Dictionary<string, string?>> SubjectValuesAsync(string documentType, long? documentId, decimal? amount, long? projectId, long requesterId,
        IReadOnlyDictionary<string, string?>? sample)
    {
        var values = new Dictionary<string, string?>
        {
            [WorkflowConditions.Amount] = (amount ?? 0).ToString(CultureInfo.InvariantCulture),
            [WorkflowConditions.ProjectId] = projectId?.ToString(CultureInfo.InvariantCulture),
            [WorkflowConditions.RequesterDepartmentId] = (await repo.UserDepartmentAsync(me.TenantId, requesterId))?.ToString(CultureInfo.InvariantCulture),
        };
        if (Handler(documentType) is not { } h) return values;
        var declared = h.ConditionFields.Select(f => f.Field).Where(f => !values.ContainsKey(f)).ToHashSet();
        if (documentId is { } id)
            foreach (var (k, v) in await h.ConditionValuesAsync(id))
                if (declared.Contains(k)) values[k] = v;
        if (sample is not null)
            foreach (var (k, v) in sample)
                if (declared.Contains(k)) values[k] = string.IsNullOrWhiteSpace(v) ? null : v.Trim();
        return values;
    }

    /// <summary>Approvers of a step for a request (the submitter is never one of them – segregation of duties).</summary>
    private async Task<HashSet<long>> ResolveApproversAsync(StepDto step, long companyId, long? branchId, long? projectId, long requester)
    {
        var approvers = new HashSet<long>();
        switch (step.ApproverType)
        {
            case "ROLE":
                foreach (var u in await repo.UsersInRoleForContextAsync(me.TenantId, step.ApproverRoleId!.Value, companyId, branchId, projectId, clock.Today))
                    approvers.Add(u);
                break;
            case "USER":
                if (await repo.IsActiveInternalUserAsync(me.TenantId, step.ApproverUserId!.Value)) approvers.Add(step.ApproverUserId.Value);
                break;
            case "PROJECT_MANAGER":
                if (projectId is { } p && await repo.ProjectManagerAsync(me.TenantId, p) is { } pm) approvers.Add(pm);
                break;
            case "REQUESTER_MANAGER":
                if (await repo.ManagerAboveAsync(me.TenantId, requester, false) is { } manager) approvers.Add(manager);
                break;
            case "PARENT_DEPARTMENT_HEAD":
                if (await repo.ManagerAboveAsync(me.TenantId, requester, true) is { } upper) approvers.Add(upper);
                break;
            case "LINE_MANAGER":
                if (WorkflowRules.LineManagerAt(await repo.DepartmentHeadsUpAsync(me.TenantId, requester), requester, step.ManagerLevel ?? 1) is { } lm) approvers.Add(lm);
                break;
            default: // DEPARTMENT_HEAD
                if (await repo.DepartmentHeadOfUserAsync(me.TenantId, requester) is { } head) approvers.Add(head);
                break;
        }
        approvers.Remove(requester);
        return approvers;
    }

    /// <summary>Finds the next step (after <paramref name="afterStepNo"/>) whose amount threshold and condition apply and creates its tasks.</summary>
    /// <remarks>For a diagram (V094) the candidates are the nodes of the route fixed at submission after the current step: notify nodes send their
    /// notification on the way, approval nodes are activated like linear steps.</remarks>
    private async Task<bool> ActivateNextStepAsync(InstanceRow instance, IReadOnlyList<StepDto> steps, int afterStepNo, long? branchId)
    {
        var today = clock.Today;
        IReadOnlyDictionary<string, string?>? subject = null;
        var route = GraphRules.ParseRoute(await repo.GetRouteAsync(instance.Id));
        IEnumerable<(StepDto? Step, GraphNode? Node)> items;
        if (route.Count > 0)
        {
            var graph = await repo.GetGraphAsync(instance.DefinitionId) ?? throw new InvalidOperationException("Routed instance without a diagram.");
            var nodes = graph.Nodes!.ToDictionary(n => n.Id);
            var stepOfNode = steps.Where(s => s.NodeId is not null).ToDictionary(s => s.NodeId!);
            var from = afterStepNo == 0 ? 0 : route.ToList().IndexOf(steps.First(s => s.StepNo == afterStepNo).NodeId!) + 1;
            items = route.Skip(from).Select(id => nodes[id]).Where(n => n.Type is GraphRules.Approval or GraphRules.Notify)
                .Select(n => n.Type == GraphRules.Approval ? ((StepDto?)stepOfNode[n.Id], (GraphNode?)null) : (null, n)).ToList();
        }
        else items = steps.Where(s => s.StepNo > afterStepNo).OrderBy(s => s.StepNo).Select(s => ((StepDto?)s, (GraphNode?)null)).ToList();

        foreach (var (candidate, notifyNode) in items)
        {
            if (notifyNode is not null)
            {
                await SendNodeNotificationAsync(instance, notifyNode, branchId);
                continue;
            }
            var step = candidate!;
            if (step.MinAmount is { } min && (instance.Amount ?? 0) < min) continue;
            if (step.Conditions.Count > 0)
            {
                subject ??= await repo.GetSubjectSnapshotAsync(instance.Id) is { } json
                    ? WorkflowConditions.ParseSubject(json)
                    : await SubjectValuesAsync(instance.DocumentType, null, instance.Amount, instance.ProjectId, instance.SubmittedBy, null);
                if (!WorkflowConditions.Evaluate(step.Conditions, subject).Ok)
                {
                    await repo.InsertHistoryAsync(me.TenantId, instance.Id, null, WorkflowActions.Skip, null,
                        $"Bước {step.StepNo} – {step.StepName}: bỏ qua vì không thỏa điều kiện ({step.ConditionText}).");
                    continue;
                }
            }

            var approvers = await ResolveApproversAsync(step, instance.CompanyId, branchId, instance.ProjectId, instance.SubmittedBy);
            if (approvers.Count == 0)
                throw new BusinessRuleException("NO_APPROVER", $"Bước '{step.StepName}' không xác định được người phê duyệt hợp lệ.");
            if (step.ApprovalMode == "QUORUM" && approvers.Count < (step.QuorumCount ?? 1))
                throw new BusinessRuleException("QUORUM_UNREACHABLE",
                    $"Bước '{step.StepName}' cần {step.QuorumCount} người duyệt nhưng chỉ có {approvers.Count} người phù hợp.");

            if (step.SkipIfApproved)
            {
                // who already approved this request (the delegate and the person they acted for both count)
                var done = new HashSet<long>();
                foreach (var t in (await repo.GetTasksAsync(instance.Id)).Where(t => t.Status == WorkflowStatus.Approved))
                {
                    done.Add(t.AssigneeUserId);
                    if (t.DelegatedFromUserId is { } f) done.Add(f);
                }
                if (approvers.Count(done.Contains) >= WorkflowRules.Required(step.ApprovalMode, step.QuorumCount, approvers.Count))
                {
                    await repo.InsertHistoryAsync(me.TenantId, instance.Id, null, WorkflowActions.AutoApprove, null,
                        $"Bước {step.StepNo} – {step.StepName}: người duyệt đã duyệt ở bước trước.");
                    continue;
                }
            }

            var due = step.SlaHours is { } sla ? clock.UtcNow.AddHours(sla) : (DateTime?)null;
            var notify = new List<long>();
            foreach (var original in approvers)
            {
                var assignee = await repo.ActiveDelegateAsync(me.TenantId, original, instance.DocumentType, today) ?? original;
                if (assignee == instance.SubmittedBy) assignee = original;
                await repo.InsertTaskAsync(me.TenantId, instance.Id, step.Id, step.StepNo, assignee, assignee == original ? null : original, due, me.UserId);
                notify.Add(assignee);
            }
            await repo.UpdateInstanceAsync(instance.Id, step.StepNo, WorkflowStatus.Pending, null, me.UserId);
            await notifications.NotifyAsync(me.TenantId, notify, "APPROVAL", $"Chờ phê duyệt: {instance.Title}", step.StepName, "wf.WorkflowInstance", instance.Id);
            return true;
        }
        return false;
    }

    /// <summary>Recipients of a notify node: the submitter, the holders of a role in the document's scope, one person (V094).</summary>
    private async Task<HashSet<long>> NotifyRecipientsAsync(GraphNotify n, long companyId, long? branchId, long? projectId, long requester)
    {
        var users = new HashSet<long>();
        if (n.ToRequester) users.Add(requester);
        if (n.RoleId is { } role)
            foreach (var u in await repo.UsersInRoleForContextAsync(me.TenantId, role, companyId, branchId, projectId, clock.Today)) users.Add(u);
        if (n.UserId is { } user && await repo.IsActiveInternalUserAsync(me.TenantId, user)) users.Add(user);
        return users;
    }

    private async Task SendNodeNotificationAsync(InstanceRow instance, GraphNode node, long? branchId)
    {
        var users = await NotifyRecipientsAsync(node.Notify!, instance.CompanyId, branchId, instance.ProjectId, instance.SubmittedBy);
        var title = $"{node.Notify!.Message ?? GraphRules.Label(node)}: {instance.Title}";
        if (users.Count > 0)
            await notifications.NotifyAsync(me.TenantId, users, "APPROVAL", title.Length > 250 ? title[..250] : title, null, "wf.WorkflowInstance", instance.Id);
        await repo.InsertHistoryAsync(me.TenantId, instance.Id, null, WorkflowActions.Notify, null, $"{GraphRules.Label(node)}: gửi thông báo tới {users.Count} người.");
    }

    // ------------------------------------------------------------ simulation (read only)
    /// <summary>Documents of a type that went through approval at least once (for "simulate from an existing document").</summary>
    public async Task<IReadOnlyList<SimulationDocument>> SimulationDocumentsAsync(string documentType, string? search)
    {
        await authz.EnsurePermissionAsync(Permissions.Workflow.DefinitionManage);
        if (!DocumentTypes.All.Contains(documentType)) throw ValidationException.For("documentType", "Loại chứng từ không hợp lệ.");
        var s = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        if (s is { Length: > 100 }) throw ValidationException.For("search", "Tối đa 100 ký tự.");
        return await repo.SimulationDocumentsAsync(me.TenantId, documentType, s);
    }

    /// <summary>
    /// Resolves the path a submission would take – definition, each step (skipped and why), expected approvers after delegation, SLA – with the
    /// same rules as <see cref="SubmitAsync"/>, without writing anything (no instance, task, history, notification or audit row).
    /// </summary>
    public async Task<SimulationResult> SimulateAsync(SimulationRequest req)
    {
        await authz.EnsurePermissionAsync(Permissions.Workflow.DefinitionManage);
        if (req is null || !DocumentTypes.All.Contains(req.DocumentType)) throw ValidationException.For("documentType", "Loại chứng từ không hợp lệ.");
        var type = req.DocumentType;
        var companyId = me.CompanyId;
        long requester;
        decimal? amount;
        long? projectId, branchId = null;
        if (req.DocumentId is { } docId)
        {
            var lastId = await repo.FindLatestInstanceIdAsync(me.TenantId, type, docId) ?? throw new NotFoundException("Chứng từ đã trình duyệt", docId);
            var canView = await authz.HasPermissionAsync(Permissions.Workflow.InstanceView)
                || (Handler(type) is { } vh && await vh.CanViewDocumentAsync(docId));
            if (!canView) throw new NotFoundException("Chứng từ đã trình duyệt", docId);
            var inst = (await repo.GetInstanceAsync(me.TenantId, lastId))!;
            (requester, amount, projectId, companyId) = (inst.SubmittedBy, inst.Amount, inst.ProjectId, inst.CompanyId);
        }
        else
        {
            requester = req.RequesterUserId ?? me.UserId;
            if (!await repo.IsActiveInternalUserAsync(me.TenantId, requester)) throw ValidationException.For("requesterUserId", "Người trình phải là người dùng nội bộ đang hoạt động.");
            if (req.Amount is < 0) throw ValidationException.For("amount", "Giá trị không được âm.");
            (amount, projectId, branchId) = (req.Amount, req.ProjectId, req.BranchId);
            if (!await repo.ScopeExistsAsync(me.TenantId, companyId, branchId, projectId))
                throw ValidationException.For("projectId", "Dự án / chi nhánh không hợp lệ.");
        }
        var subject = await SubjectValuesAsync(type, req.DocumentId, amount, projectId, requester, req.DocumentId is null ? req.Values : null);
        var warnings = new List<string>();

        // definition: unsaved draft, a chosen version, or the one a submission would pick
        long? defId = null; string code, name; int? version = null; var draft = false;
        IReadOnlyList<StepDto> steps;
        WorkflowGraph? graph;
        if (req.Draft is { } d)
        {
            if (d.DocumentType != type) throw ValidationException.For("draft.documentType", "Bản nháp khác loại chứng từ đang mô phỏng.");
            var (c, n, valid, g) = await ValidateDefinitionAsync(d);
            (code, name, draft, graph) = (c, n, true, g);
            steps = valid.Select((v, i) => new StepDto(-(i + 1), v.Step.StepNo, v.Step.StepName, v.Step.ApprovalMode, v.Step.ApproverType, v.Step.ApproverRoleId, null,
                v.Step.ApproverUserId, null, v.Step.MinAmount, v.Step.SlaHours, v.Step.AllowDelegate, v.Step.EscalateToRoleId, v.Step.SkipIfApproved,
                v.Step.ManagerLevel, v.Step.QuorumCount, v.Conditions, v.ConditionText, v.Step.AllowReturn, v.Step.RequireCommentOnReject, v.NodeId)).OrderBy(x => x.StepNo).ToList();
            if ((d.MinAmount is { } mi && (amount ?? 0) < mi) || (d.MaxAmount is { } ma && (amount ?? 0) > ma))
                warnings.Add("Giá trị mẫu nằm ngoài khoảng giá trị áp dụng của quy trình này – khi trình thật, hệ thống sẽ chọn quy trình khác.");
        }
        else
        {
            DefinitionDto? def;
            if (req.DefinitionId is { } id)
            {
                def = await repo.GetDefinitionAsync(me.TenantId, id) ?? throw new NotFoundException("Quy trình", id);
                if (def.DocumentType != type) throw ValidationException.For("definitionId", "Quy trình khác loại chứng từ đang mô phỏng.");
                if (!def.IsActive) warnings.Add("Phiên bản này đã ngừng áp dụng – chứng từ mới không dùng nó.");
            }
            else
            {
                var pick = SelectDefinition(await repo.FindCandidatesAsync(me.TenantId, type, amount), companyId, branchId, projectId);
                def = pick is null ? null : await repo.GetDefinitionAsync(me.TenantId, pick.Id);
            }
            if (def is null)
            {
                var requesterName0 = (await repo.NamesAsync(me.TenantId, "user", [requester])).GetValueOrDefault(requester, "");
                return new SimulationResult(null, "", "", null, false, requester, requesterName0, amount, projectId, subject, false,
                    [$"Chưa cấu hình quy trình phê duyệt phù hợp cho loại chứng từ này (phạm vi / giá trị) – trình duyệt sẽ bị từ chối (NO_WORKFLOW)."], []);
            }
            (defId, code, name, version, steps, graph) = (def.Id, def.WorkflowCode, def.WorkflowName, def.VersionNo, def.Steps, def.Graph);
        }

        // a diagram: only the approval nodes on the route this subject takes, in route order (V094)
        GraphRoute? route = null;
        if (graph is not null)
        {
            route = GraphRules.Route(graph, subject);
            var onRoute = route.Steps.Select(r => r.NodeId).ToList();
            steps = steps.Where(s => s.NodeId is not null && onRoute.Contains(s.NodeId)).OrderBy(s => onRoute.IndexOf(s.NodeId!)).ToList();
            if (route.Outcome == "NO_BRANCH")
                warnings.Add($"“{route.StoppedAt}”: không có nhánh phù hợp và chưa nối “Trường hợp khác” – trình duyệt sẽ bị từ chối (NO_BRANCH).");
            if (route.Outcome == "REJECTED")
                warnings.Add($"Theo sơ đồ, chứng từ này đi tới “{route.StoppedAt}” – trình duyệt sẽ bị từ chối (ROUTE_REJECTED).");
        }

        var result = new List<SimulatedStep>();
        var raw = new List<(StepDto Step, string Status, string? Reason, List<(long User, long? OnBehalfOf)> Approvers, int Required)>();
        var earlier = new HashSet<long>();
        foreach (var step in steps)
        {
            if (step.MinAmount is { } min && (amount ?? 0) < min)
            {
                raw.Add((step, "SKIPPED_AMOUNT", $"Giá trị {WorkflowConditions.FormatNumber(amount ?? 0)} nhỏ hơn ngưỡng {WorkflowConditions.FormatNumber(min)} của bước.", [], 0));
                continue;
            }
            if (step.Conditions.Count > 0 && WorkflowConditions.Evaluate(step.Conditions, subject) is { Ok: false, Failed: { } failed })
            {
                var fields = ConditionFieldsFor(type);
                var names = await ConditionNamesAsync([failed], fields, false);
                raw.Add((step, "SKIPPED_CONDITION", $"Không thỏa điều kiện: {WorkflowConditions.Describe([failed], fields, names)}.", [], 0));
                continue;
            }
            var approvers = await ResolveApproversAsync(step, companyId, branchId, projectId, requester);
            var required = WorkflowRules.Required(step.ApprovalMode, step.QuorumCount, approvers.Count);
            if (approvers.Count == 0)
            {
                raw.Add((step, "NO_APPROVER", "Không xác định được người duyệt hợp lệ (người trình bị loại khỏi danh sách) – trình duyệt sẽ bị từ chối khi tới bước này.", [], 0));
                continue;
            }
            var list = new List<(long, long?)>();
            foreach (var original in approvers.Order())
            {
                var assignee = await repo.ActiveDelegateAsync(me.TenantId, original, type, clock.Today) ?? original;
                if (assignee == requester) assignee = original;
                list.Add((assignee, assignee == original ? null : original));
            }
            if (step.ApprovalMode == "QUORUM" && approvers.Count < (step.QuorumCount ?? 1))
            {
                raw.Add((step, "QUORUM_UNREACHABLE", $"Cần {step.QuorumCount} người duyệt nhưng chỉ có {approvers.Count} người phù hợp.", list, required));
                continue;
            }
            if (step.SkipIfApproved && approvers.Count(earlier.Contains) >= required)
            {
                raw.Add((step, "MAY_AUTO_APPROVE", "Người duyệt của bước này cũng là người duyệt ở bước trước – bước tự duyệt nếu họ đã duyệt ở đó.", list, required));
                foreach (var a in approvers) earlier.Add(a);
                continue;
            }
            raw.Add((step, "ACTIVE", null, list, required));
            foreach (var a in approvers) earlier.Add(a);
        }

        var userIds = raw.SelectMany(r => r.Approvers.SelectMany(a => a.OnBehalfOf is { } o ? new[] { a.User, o } : [a.User])).Append(requester).Distinct().ToList();
        var userNames = await repo.NamesAsync(me.TenantId, "user", userIds);
        foreach (var r in raw)
            result.Add(new SimulatedStep(r.Step.StepNo, r.Step.StepName, r.Status, r.Reason, r.Step.ApproverType, r.Step.ApprovalMode, r.Required, r.Step.SlaHours,
                r.Step.ConditionText, r.Approvers.Select(a => new SimulatedApprover(a.User, userNames.GetValueOrDefault(a.User, $"#{a.User}"), a.OnBehalfOf,
                    a.OnBehalfOf is { } o ? userNames.GetValueOrDefault(o, $"#{o}") : null)).ToList()));

        var blocking = result.FirstOrDefault(r => r.Status is "NO_APPROVER" or "QUORUM_UNREACHABLE");
        if (blocking is not null) warnings.Add($"Bước {blocking.StepNo} – {blocking.StepName}: {blocking.Reason}");
        if (route is null && result.All(r => r.Status is "SKIPPED_AMOUNT" or "SKIPPED_CONDITION"))
            warnings.Add("Mọi bước đều bị bỏ qua – trình duyệt sẽ bị từ chối (NO_APPLICABLE_STEP).");
        if (route is { Outcome: "APPROVED" } && result.Count == 0)
            warnings.Add("Đường đi không qua bước duyệt nào – trình duyệt sẽ bị từ chối (NO_APPLICABLE_STEP).");
        var canSubmit = blocking is null && result.Any(r => r.Status == "ACTIVE") && route is null or { Outcome: "APPROVED" };
        return new SimulationResult(defId, code, name, version, draft, requester, userNames.GetValueOrDefault(requester, $"#{requester}"), amount, projectId, subject,
            canSubmit, warnings, result, route?.Steps, route?.Outcome);
    }
}

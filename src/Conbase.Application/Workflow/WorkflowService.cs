using System.Data;
using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Workflow;

/// <summary>
/// Shared approval engine (Module 17): sequential steps, parallel approvers inside a step (ANY / ALL),
/// amount thresholds, delegation, return-for-revision, rejection, SLA due dates and full history.
/// Segregation of duties: the submitter can never approve their own document.
/// </summary>
public sealed class WorkflowService(
    IWorkflowRepository repo, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit, IClock clock,
    INotificationService notifications, IEnumerable<IWorkflowDocumentHandler> handlers)
{
    private static readonly string[] ApprovalModes = ["ANY", "ALL"];
    private static readonly string[] ApproverTypes = ["ROLE", "USER", "PROJECT_MANAGER", "DEPARTMENT_HEAD", "REQUESTER_MANAGER"];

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
        var code = AdminService.NormalizeCode(input.WorkflowCode, "workflowCode");
        var name = AdminService.Required(input.WorkflowName, "workflowName");
        if (!DocumentTypes.All.Contains(input.DocumentType)) throw ValidationException.For("documentType", "Loại chứng từ không hợp lệ.");
        if (input.MinAmount is { } mi && input.MaxAmount is { } ma && ma < mi) throw ValidationException.For("maxAmount", "Giá trị tối đa phải ≥ tối thiểu.");
        var steps = input.Steps ?? [];
        if (steps.Count == 0) throw ValidationException.For("steps", "Quy trình cần ít nhất một bước.");
        if (steps.Select(s => s.StepNo).Distinct().Count() != steps.Count || steps.Any(s => s.StepNo < 1))
            throw ValidationException.For("steps", "Số thứ tự bước phải duy nhất và ≥ 1.");
        foreach (var s in steps)
        {
            AdminService.Required(s.StepName, "steps.stepName");
            if (!ApprovalModes.Contains(s.ApprovalMode)) throw ValidationException.For("steps.approvalMode", "Chế độ phê duyệt không hợp lệ.");
            if (!ApproverTypes.Contains(s.ApproverType)) throw ValidationException.For("steps.approverType", "Loại người duyệt không hợp lệ.");
            if (s.ApproverType == "ROLE" && s.ApproverRoleId is null) throw ValidationException.For("steps.approverRoleId", "Chọn vai trò phê duyệt.");
            if (s.ApproverType == "USER" && s.ApproverUserId is null) throw ValidationException.For("steps.approverUserId", "Chọn người phê duyệt.");
            if (s.SlaHours is < 1) throw ValidationException.For("steps.slaHours", "SLA phải ≥ 1 giờ.");
        }

        return await db.InTransactionAsync(async () =>
        {
            var version = await repo.NextVersionAsync(me.TenantId, code);
            foreach (var old in (await repo.ListDefinitionsAsync(me.TenantId)).Where(d => d.WorkflowCode == code && d.IsActive))
                await repo.DeactivateDefinitionAsync(me.TenantId, old.Id, me.UserId);
            var id = await repo.InsertDefinitionAsync(me.TenantId, input with { WorkflowCode = code, WorkflowName = name }, version, me.UserId);
            foreach (var s in steps.OrderBy(s => s.StepNo)) await repo.InsertStepAsync(me.TenantId, id, s, me.UserId);
            var created = (await repo.GetDefinitionAsync(me.TenantId, id))!;
            await audit.WriteAsync("CREATE", "wf.WorkflowDefinition", id, null, created);
            return created;
        });
    }

    // ------------------------------------------------------------ engine
    /// <summary>Starts approval for a document. Must be called inside the caller's transaction.</summary>
    public async Task<long> SubmitAsync(SubmitRequest req)
    {
        if (db.Transaction is null) throw new InvalidOperationException("SubmitAsync must run inside a transaction.");
        if (await repo.HasPendingAsync(me.TenantId, req.DocumentType, req.DocumentId))
            throw new ConflictException("Chứng từ đang trong quá trình phê duyệt.", "WORKFLOW_PENDING");

        var candidates = await repo.FindCandidatesAsync(me.TenantId, req.DocumentType, req.Amount);
        var def = candidates
            .Where(c => (c.CompanyId is null || c.CompanyId == me.CompanyId)
                        && (c.BranchId is null || c.BranchId == req.BranchId)
                        && (c.ProjectId is null || c.ProjectId == req.ProjectId))
            .OrderByDescending(c => c.ProjectId is not null).ThenByDescending(c => c.BranchId is not null)
            .ThenByDescending(c => c.CompanyId is not null).ThenByDescending(c => c.Priority)
            .FirstOrDefault()
            ?? throw new BusinessRuleException("NO_WORKFLOW", $"Chưa cấu hình quy trình phê duyệt cho loại chứng từ {req.DocumentType}.");

        var steps = await repo.GetStepsAsync(def.Id);
        var now = clock.UtcNow;
        var instanceId = await repo.InsertInstanceAsync(me.TenantId, me.CompanyId, def.Id, req, 0, me.UserId, now);
        await repo.InsertHistoryAsync(me.TenantId, instanceId, null, WorkflowActions.Submit, me.UserId, null);
        var instance = (await repo.GetInstanceAsync(me.TenantId, instanceId))!;
        var started = await ActivateNextStepAsync(instance, steps, 0, req.BranchId);
        if (!started) throw new BusinessRuleException("NO_APPLICABLE_STEP", "Không có bước phê duyệt áp dụng cho giá trị chứng từ này.");
        await audit.WriteAsync("SUBMIT", "wf.WorkflowInstance", instanceId, null, req);
        return instanceId;
    }

    public async Task<InstanceDetail> ActAsync(long taskId, ActRequest req)
    {
        var action = (req.Action ?? "").ToUpperInvariant();
        if (action is not (WorkflowActions.Approve or WorkflowActions.Reject or WorkflowActions.Return or WorkflowActions.Delegate))
            throw ValidationException.For("action", "Hành động không hợp lệ.");
        var comment = AdminService.Optional(req.Comment, "comment", 2000);
        if (action is WorkflowActions.Reject or WorkflowActions.Return && comment is null)
            throw ValidationException.For("comment", "Vui lòng nhập lý do.");

        var instanceId = await db.InTransactionAsync(async () =>
        {
            var task = await repo.GetTaskForUpdateAsync(me.TenantId, taskId) ?? throw new NotFoundException("Nhiệm vụ phê duyệt", taskId);
            if (task.AssigneeUserId != me.UserId) throw new NotFoundException("Nhiệm vụ phê duyệt", taskId);
            var instance = await repo.GetInstanceForUpdateAsync(me.TenantId, task.InstanceId) ?? throw new NotFoundException("Quy trình", task.InstanceId);
            if (task.Status != WorkflowStatus.Pending || instance.Status != WorkflowStatus.Pending)
                throw new ConflictException("Nhiệm vụ đã được xử lý.", "TASK_CLOSED");
            if (instance.SubmittedBy == me.UserId)
                throw new ForbiddenException("Người trình không được tự phê duyệt chứng từ của mình.");

            var now = clock.UtcNow;
            var steps = await repo.GetStepsAsync(instance.DefinitionId);
            var step = steps.First(s => s.Id == task.StepId);
            switch (action)
            {
                case WorkflowActions.Delegate:
                    if (!step.AllowDelegate) throw new BusinessRuleException("DELEGATE_NOT_ALLOWED", "Bước này không cho phép ủy quyền.");
                    if (req.DelegateToUserId is not { } to || to == me.UserId || to == instance.SubmittedBy || !await repo.IsActiveInternalUserAsync(me.TenantId, to))
                        throw ValidationException.For("delegateToUserId", "Người nhận ủy quyền không hợp lệ.");
                    await repo.UpdateTaskAsync(task.Id, WorkflowStatus.Skipped, comment, now, me.UserId);
                    var newTask = await repo.InsertTaskAsync(me.TenantId, instance.Id, task.StepId, task.StepNo, to, me.UserId, task.DueAt, me.UserId);
                    await repo.InsertHistoryAsync(me.TenantId, instance.Id, task.Id, WorkflowActions.Delegate, me.UserId, comment);
                    await notifications.NotifyAsync(me.TenantId, [to], "APPROVAL", $"Được ủy quyền phê duyệt: {instance.Title}", comment, "wf.WorkflowTask", newTask);
                    break;

                case WorkflowActions.Approve:
                    await repo.UpdateTaskAsync(task.Id, WorkflowStatus.Approved, comment, now, me.UserId);
                    await repo.InsertHistoryAsync(me.TenantId, instance.Id, task.Id, WorkflowActions.Approve, me.UserId, comment);
                    var siblings = (await repo.GetTasksAsync(instance.Id)).Where(t => t.StepNo == task.StepNo && t.Id != task.Id && t.Status == WorkflowStatus.Pending).ToList();
                    if (step.ApprovalMode == "ALL" && siblings.Count > 0) break; // wait for the other parallel approvers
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
                    await repo.UpdateTaskAsync(task.Id, final, comment, now, me.UserId);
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
            await audit.WriteAsync(action, "wf.WorkflowTask", task.Id, task, new { action, comment, req.DelegateToUserId });
            return instance.Id;
        }, IsolationLevel.ReadCommitted);

        return (await repo.GetInstanceDetailAsync(me.TenantId, instanceId))!;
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

    public Task<PagedResult<TaskListItem>> MyTasksAsync(TaskQuery q) => repo.ListTasksAsync(me.TenantId, me.UserId, q, clock.UtcNow);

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

    /// <summary>Finds the next step (after <paramref name="afterStepNo"/>) whose amount threshold applies and creates its tasks.</summary>
    private async Task<bool> ActivateNextStepAsync(InstanceRow instance, IReadOnlyList<StepDto> steps, int afterStepNo, long? branchId)
    {
        var today = clock.Today;
        foreach (var step in steps.Where(s => s.StepNo > afterStepNo).OrderBy(s => s.StepNo))
        {
            if (step.MinAmount is { } min && (instance.Amount ?? 0) < min) continue;

            var approvers = new HashSet<long>();
            switch (step.ApproverType)
            {
                case "ROLE":
                    foreach (var u in await repo.UsersInRoleForContextAsync(me.TenantId, step.ApproverRoleId!.Value, instance.CompanyId, branchId, instance.ProjectId, today))
                        approvers.Add(u);
                    break;
                case "USER":
                    if (await repo.IsActiveInternalUserAsync(me.TenantId, step.ApproverUserId!.Value)) approvers.Add(step.ApproverUserId.Value);
                    break;
                case "PROJECT_MANAGER":
                    if (instance.ProjectId is { } p && await repo.ProjectManagerAsync(me.TenantId, p) is { } pm) approvers.Add(pm);
                    break;
                default: // DEPARTMENT_HEAD, REQUESTER_MANAGER
                    if (await repo.DepartmentHeadOfUserAsync(me.TenantId, instance.SubmittedBy) is { } head) approvers.Add(head);
                    break;
            }
            approvers.Remove(instance.SubmittedBy); // segregation of duties
            if (approvers.Count == 0)
                throw new BusinessRuleException("NO_APPROVER", $"Bước '{step.StepName}' không xác định được người phê duyệt hợp lệ.");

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
}

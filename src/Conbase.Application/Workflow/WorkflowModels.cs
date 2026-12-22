using Conbase.Shared;

namespace Conbase.Application.Workflow;

/// <param name="SkipIfApproved">Pass the step automatically when its approver already approved an earlier step of the same request (V081).</param>
/// <param name="ManagerLevel">LINE_MANAGER only: 1..5 (1 = the submitter's line manager, 2 = that person's manager, …) (V093).</param>
/// <param name="QuorumCount">QUORUM only: how many of the step's approvers must approve (V093).</param>
/// <param name="Conditions">Whitelisted conditions (AND); the step is skipped when one is false (V093).</param>
/// <param name="AllowReturn">The approver may return the document to the submitter (default true = behaviour before V093).</param>
/// <param name="RequireCommentOnReject">A rejection needs a reason (default true = behaviour before V093).</param>
public sealed record StepInput(int StepNo, string StepName, string ApprovalMode, string ApproverType, long? ApproverRoleId, long? ApproverUserId,
    decimal? MinAmount, int? SlaHours, bool AllowDelegate, long? EscalateToRoleId, bool SkipIfApproved = false,
    int? ManagerLevel = null, int? QuorumCount = null, IReadOnlyList<StepCondition>? Conditions = null, bool AllowReturn = true, bool RequireCommentOnReject = true);
public sealed record DefinitionInput(string WorkflowCode, string WorkflowName, string DocumentType, long? CompanyId, long? BranchId, long? ProjectId,
    decimal? MinAmount, decimal? MaxAmount, int Priority, bool IsActive, IReadOnlyList<StepInput> Steps, WorkflowGraph? Graph = null);

public sealed record StepDto(long Id, int StepNo, string StepName, string ApprovalMode, string ApproverType, long? ApproverRoleId, string? ApproverRoleName,
    long? ApproverUserId, string? ApproverUserName, decimal? MinAmount, int? SlaHours, bool AllowDelegate, long? EscalateToRoleId, bool SkipIfApproved,
    int? ManagerLevel, int? QuorumCount, IReadOnlyList<StepCondition> Conditions, string? ConditionText, bool AllowReturn, bool RequireCommentOnReject,
    string? NodeId = null);
/// <param name="ScopeLabel">Project "code – name" or branch name of the scope (null = whole company).</param>
/// <param name="Graph">V094: the diagram of a definition drawn in the workflow designer (null = a linear definition saved before V094 or by the API).</param>
public sealed record DefinitionDto(long Id, string WorkflowCode, string WorkflowName, string DocumentType, long? CompanyId, long? BranchId, long? ProjectId,
    decimal? MinAmount, decimal? MaxAmount, int Priority, int VersionNo, bool IsActive, IReadOnlyList<StepDto> Steps, WorkflowGraph? Graph = null,
    string? ScopeLabel = null);

public sealed record DefinitionCandidate(long Id, long? CompanyId, long? BranchId, long? ProjectId, int Priority);

public sealed record InstanceRow(long Id, long CompanyId, long DefinitionId, string DocumentType, long DocumentId, string? DocumentNo, string? Title,
    decimal? Amount, long? ProjectId, int CurrentStepNo, long SubmittedBy, DateTime SubmittedAt, DateTime? CompletedAt, string Status, long? BranchId = null);
public sealed record TaskRow(long Id, long InstanceId, long StepId, int StepNo, long AssigneeUserId, long? DelegatedFromUserId, DateTime? DueAt,
    DateTime? ActedAt, string? Comment, string Status, byte[] RowVersion, bool IsSuperseded = false);

/// <summary>
/// <c>BranchId</c>: leave null – BAD-029 (V122): <see cref="WorkflowService.SubmitAsync"/> takes the document's own branch (the warehouse of a stock count)
/// or else the project's. A value given here wins (project activation passes the project's branch itself).
/// </summary>
public sealed record SubmitRequest(string DocumentType, long DocumentId, string? DocumentNo, string Title, decimal? Amount, long? ProjectId, long? BranchId);

public sealed record ActRequest(string Action, string? Comment, long? DelegateToUserId);

public sealed record TaskListItem(long TaskId, long InstanceId, string DocumentType, long DocumentId, string? DocumentNo, string? Title, decimal? Amount,
    long? ProjectId, string? ProjectName, int StepNo, string StepName, string SubmittedByName, DateTime SubmittedAt, DateTime? DueAt, bool IsOverdue,
    string Status, long? DelegatedFromUserId, bool AllowReturn, bool AllowDelegate, bool RequireCommentOnReject);
public sealed class TaskQuery : ListQuery
{
    /// <summary>pending (default) | done</summary>
    public string? Box { get; set; }
    /// <summary>Only tasks of this document type.</summary>
    public string? DocumentType { get; set; }
    /// <summary>true: only pending tasks past their SLA due date.</summary>
    public bool? Overdue { get; set; }
}

/// <summary>Bulk decision from the approval inbox: APPROVE or REJECT (REJECT always needs a comment). At most 50 tasks.</summary>
public sealed record BulkActRequest(IReadOnlyList<long>? TaskIds, string Action, string? Comment);
/// <summary>Outcome of one task: processed independently with the same rules as a single decision.</summary>
public sealed record BulkActItem(long TaskId, bool Ok, string? Code, string Message, string? InstanceStatus);
public sealed record BulkActResult(int Succeeded, int Failed, IReadOnlyList<BulkActItem> Items);

// ------------------------------------------------------------ simulation (no side effects)
/// <summary>
/// What-if for a document type: sample values (amount, project, branch, requester, document-specific fields) or an existing document
/// (<see cref="DocumentId"/>: its last submission gives amount / project / requester). The definition is the one a submission would pick,
/// or <see cref="DefinitionId"/> (any version), or an unsaved <see cref="Draft"/>.
/// </summary>
public sealed record SimulationRequest(string DocumentType, decimal? Amount, long? ProjectId, long? BranchId, long? RequesterUserId, long? DocumentId,
    IReadOnlyDictionary<string, string?>? Values, long? DefinitionId, DefinitionInput? Draft);
public sealed record SimulatedApprover(long UserId, string FullName, long? OnBehalfOfUserId, string? OnBehalfOfName);
/// <summary>Status: ACTIVE | SKIPPED_AMOUNT | SKIPPED_CONDITION | MAY_AUTO_APPROVE | NO_APPROVER | QUORUM_UNREACHABLE.</summary>
public sealed record SimulatedStep(int StepNo, string StepName, string Status, string? Reason, string ApproverType, string ApprovalMode, int RequiredApprovals,
    int? SlaHours, string? ConditionText, IReadOnlyList<SimulatedApprover> Approvers);
public sealed record SimulationResult(long? DefinitionId, string WorkflowCode, string WorkflowName, int? VersionNo, bool IsDraft, long RequesterUserId,
    string RequesterName, decimal? Amount, long? ProjectId, IReadOnlyDictionary<string, string?> Subject, bool CanSubmit, IReadOnlyList<string> Warnings,
    IReadOnlyList<SimulatedStep> Steps, IReadOnlyList<RouteStep>? Route = null, string? Outcome = null);
/// <summary>A document that has been submitted at least once, for "simulate from an existing document".</summary>
public sealed record SimulationDocument(long DocumentId, string? DocumentNo, string? Title, decimal? Amount, string Status, DateTime SubmittedAt);

public sealed record HistoryItem(long Id, DateTime CreatedAt, string Action, long? ActorUserId, string? ActorName, string? Comment, int? StepNo);
public sealed record InstanceDetail(long Id, string DocumentType, long DocumentId, string? DocumentNo, string? Title, decimal? Amount, long? ProjectId,
    int CurrentStepNo, string Status, long SubmittedBy, string SubmittedByName, DateTime SubmittedAt, DateTime? CompletedAt,
    IReadOnlyList<TaskDetailItem> Tasks, IReadOnlyList<HistoryItem> History);
/// <param name="IsSuperseded">V095: the step was sent back to a previous step afterwards – kept for the history, no longer counted.</param>
public sealed record TaskDetailItem(long Id, int StepNo, string StepName, long AssigneeUserId, string AssigneeName, string Status, DateTime? DueAt,
    DateTime? ActedAt, string? Comment, bool IsSuperseded = false);

/// <summary>Minimal colleague card for picking a delegate (no e-mail/phone: visible to every internal user).</summary>
public sealed record UserPick(long Id, string FullName, string UserName);
public sealed record DelegationDto(long Id, long FromUserId, string FromUserName, long ToUserId, string ToUserName, string? DocumentType,
    DateOnly StartDate, DateOnly EndDate, bool IsActive, DateTime CreatedAt);
/// <summary>FromUserId is only honoured for holders of wf.delegation.manage; everyone else delegates their own approvals.</summary>
public sealed record DelegationInput(long? FromUserId, long ToUserId, string? DocumentType, DateOnly StartDate, DateOnly EndDate);
public sealed class DelegationQuery : ListQuery
{
    /// <summary>mine (default) | all (needs wf.delegation.manage)</summary>
    public string? Box { get; set; }
    public bool? ActiveOnly { get; set; }
}

public interface IWorkflowRepository
{
    Task<bool> RoleExistsAsync(long tenantId, long roleId);
    Task<IReadOnlyList<UserPick>> DelegateCandidatesAsync(long tenantId, long companyId, long exceptUserId, string? search);
    Task<bool> ScopeExistsAsync(long tenantId, long? companyId, long? branchId, long? projectId);
    /// <summary>BAD-029: the branch a submission belongs to – the document's own branch where it has one (STOCK_COUNT: its warehouse), else the project's.</summary>
    Task<long?> SubmissionBranchAsync(long tenantId, string documentType, long documentId, long? projectId);
    Task<PagedResult<DelegationDto>> ListDelegationsAsync(long tenantId, long? userId, bool activeOnly, ListQuery q, DateOnly today);
    Task<DelegationDto?> GetDelegationAsync(long tenantId, long id);
    Task<bool> DelegationOverlapsAsync(long tenantId, long fromUserId, string? documentType, DateOnly start, DateOnly end);
    Task<long> InsertDelegationAsync(long tenantId, long fromUserId, DelegationInput input, long userId);
    Task<bool> CancelDelegationAsync(long tenantId, long id, long userId);
    Task<IReadOnlyList<DefinitionDto>> ListDefinitionsAsync(long tenantId);
    Task<DefinitionDto?> GetDefinitionAsync(long tenantId, long id);
    Task<int> NextVersionAsync(long tenantId, string workflowCode);
    Task<long> InsertDefinitionAsync(long tenantId, DefinitionInput input, int version, long userId);
    Task DeactivateDefinitionAsync(long tenantId, long id, long userId);
    Task InsertStepAsync(long tenantId, long definitionId, StepInput step, string? conditionJson, string? conditionText, long userId, string? nodeId = null);
    Task<IReadOnlyList<DefinitionCandidate>> FindCandidatesAsync(long tenantId, string documentType, decimal? amount);
    Task<IReadOnlyList<StepDto>> GetStepsAsync(long definitionId);
    Task<bool> HasPendingAsync(long tenantId, string documentType, long documentId);
    Task<long> InsertInstanceAsync(long tenantId, long companyId, long definitionId, SubmitRequest req, int stepNo, long userId, DateTime now);
    Task<InstanceRow?> GetInstanceForUpdateAsync(long tenantId, long instanceId);
    Task<InstanceRow?> GetInstanceAsync(long tenantId, long instanceId);
    Task<long?> FindLatestInstanceIdAsync(long tenantId, string documentType, long documentId);
    Task UpdateInstanceAsync(long instanceId, int stepNo, string status, DateTime? completedAt, long userId);
    Task<long> InsertTaskAsync(long tenantId, long instanceId, long stepId, int stepNo, long assignee, long? delegatedFrom, DateTime? dueAt, long userId);
    Task<TaskRow?> GetTaskForUpdateAsync(long tenantId, long taskId);
    /// <summary>Unlocked read (to find the instance to lock first).</summary>
    Task<TaskRow?> GetTaskAsync(long tenantId, long taskId);
    /// <summary>Conditional close: only while the task is still PENDING with the row version read (V093). False = someone else acted first.</summary>
    Task<bool> CloseTaskAsync(long taskId, byte[] rowVersion, string status, string? comment, DateTime actedAt, long userId);
    Task<IReadOnlyList<TaskRow>> GetTasksAsync(long instanceId);
    Task UpdateTaskAsync(long taskId, string status, string? comment, DateTime? actedAt, long userId);
    Task CancelPendingTasksAsync(long instanceId, string newStatus, long userId);
    /// <summary>V095 return to the previous step: the tasks of these steps no longer count (kept for the history).</summary>
    Task SupersedeStepTasksAsync(long instanceId, IReadOnlyCollection<long> stepIds, long userId);
    Task InsertHistoryAsync(long tenantId, long instanceId, long? taskId, string action, long? actorId, string? comment);
    // approver resolution
    Task<IReadOnlyList<long>> UsersInRoleForContextAsync(long tenantId, long roleId, long companyId, long? branchId, long? projectId, DateOnly today);
    /// <summary>Whether a user holds a permission through a role assignment valid today whose scope covers the document's company / branch / project
    /// (same scope rules as <see cref="UsersInRoleForContextAsync"/>; the tenant-admin flag does not count).</summary>
    Task<bool> UserHasPermissionForContextAsync(long tenantId, long userId, string permission, long companyId, long? branchId, long? projectId, DateOnly today);
    Task<long?> ProjectManagerAsync(long tenantId, long projectId);
    Task<long?> DepartmentHeadOfUserAsync(long tenantId, long userId);
    /// <summary>Line manager: the head of the user's department, or – when the user heads it (or it has no head) – the head of the nearest parent
    /// department headed by someone else. With <paramref name="skipOwnDepartment"/> the search starts at the parent department.</summary>
    Task<long?> ManagerAboveAsync(long tenantId, long userId, bool skipOwnDepartment);
    /// <summary>Active department heads from the user's own department upwards (closest first, may repeat; V093 line manager level n).</summary>
    Task<IReadOnlyList<long>> DepartmentHeadsUpAsync(long tenantId, long userId);
    Task<long?> UserDepartmentAsync(long tenantId, long userId);
    Task SetSubjectSnapshotAsync(long instanceId, string json);
    /// <summary>V094: the node ids a submission of a diagram definition passes, fixed at submission.</summary>
    Task SetRouteAsync(long instanceId, string json);
    Task<string?> GetRouteAsync(long instanceId);
    Task<WorkflowGraph?> GetGraphAsync(long definitionId);
    Task<string?> GetSubjectSnapshotAsync(long instanceId);
    /// <summary>Names by id for kind user | project | department, limited to the tenant (unknown ids are missing from the result).</summary>
    Task<IReadOnlyDictionary<long, string>> NamesAsync(long tenantId, string kind, IReadOnlyCollection<long> ids);
    Task<IReadOnlyList<SimulationDocument>> SimulationDocumentsAsync(long tenantId, string documentType, string? search);
    Task<long?> ActiveDelegateAsync(long tenantId, long fromUserId, string documentType, DateOnly today);
    Task<bool> IsActiveInternalUserAsync(long tenantId, long userId);
    /// <summary>True when the user works in the company (core.UserCompany).</summary>
    Task<bool> UserInCompanyAsync(long tenantId, long userId, long companyId);
    /// <summary>True when both users work in at least one common company.</summary>
    Task<bool> UsersShareCompanyAsync(long tenantId, long a, long b);
    // inbox
    Task<PagedResult<TaskListItem>> ListTasksAsync(long tenantId, long userId, TaskQuery q, DateTime now);
    Task<InstanceDetail?> GetInstanceDetailAsync(long tenantId, long instanceId);
    Task<bool> UserParticipatesAsync(long instanceId, long userId);
}

/// <summary>Implemented by each module whose documents go through approval. Runs inside the workflow transaction.</summary>
public interface IWorkflowDocumentHandler
{
    string DocumentType { get; }
    /// <summary>Whether the current user may read the source document (and therefore its approval history).</summary>
    Task<bool> CanViewDocumentAsync(long documentId);
    Task OnApprovedAsync(InstanceRow instance);
    Task OnRejectedAsync(InstanceRow instance);
    Task OnReturnedAsync(InstanceRow instance);
    Task OnCancelledAsync(InstanceRow instance);

    /// <summary>Document-specific fields a step condition may read (V093). Declared explicitly; nothing else of the document is exposed.</summary>
    IReadOnlyList<ConditionField> ConditionFields => [];
    /// <summary>Current values of <see cref="ConditionFields"/> for a document (captured at submission, read by the simulation).</summary>
    Task<IReadOnlyDictionary<string, string?>> ConditionValuesAsync(long documentId) =>
        Task.FromResult<IReadOnlyDictionary<string, string?>>(new Dictionary<string, string?>());
}

/// <summary>22/12/2026 (chủ sản phẩm): người lập / người trình được tự duyệt chứng từ của mình khi được gán wf.approval.self qua vai trò,
/// với phạm vi (công ty / chi nhánh / dự án) bao trùm chứng từ. Quản trị viên tenant cũng phải được gán qua vai trò.</summary>
public sealed class SelfApprovalPolicy(IWorkflowRepository repo, Conbase.Application.Abstractions.ICurrentUser me, Conbase.Application.Abstractions.IClock clock)
{
    public Task<bool> AllowedAsync(long userId, long companyId, long? branchId, long? projectId) =>
        repo.UserHasPermissionForContextAsync(me.TenantId, userId, Conbase.Domain.Permissions.Workflow.SelfApprove, companyId, branchId, projectId, clock.Today);

    /// <summary>The current user approving a document they made themselves, within the workflow instance's scope.</summary>
    public Task<bool> AllowedAsync(InstanceRow instance) => AllowedAsync(me.UserId, instance.CompanyId, instance.BranchId, instance.ProjectId);
}

using Conbase.Shared;

namespace Conbase.Application.Workflow;

/// <param name="SkipIfApproved">Pass the step automatically when its approver already approved an earlier step of the same request (V081).</param>
public sealed record StepInput(int StepNo, string StepName, string ApprovalMode, string ApproverType, long? ApproverRoleId, long? ApproverUserId,
    decimal? MinAmount, int? SlaHours, bool AllowDelegate, long? EscalateToRoleId, bool SkipIfApproved = false);
public sealed record DefinitionInput(string WorkflowCode, string WorkflowName, string DocumentType, long? CompanyId, long? BranchId, long? ProjectId,
    decimal? MinAmount, decimal? MaxAmount, int Priority, bool IsActive, IReadOnlyList<StepInput> Steps);

public sealed record StepDto(long Id, int StepNo, string StepName, string ApprovalMode, string ApproverType, long? ApproverRoleId, string? ApproverRoleName,
    long? ApproverUserId, string? ApproverUserName, decimal? MinAmount, int? SlaHours, bool AllowDelegate, long? EscalateToRoleId, bool SkipIfApproved);
public sealed record DefinitionDto(long Id, string WorkflowCode, string WorkflowName, string DocumentType, long? CompanyId, long? BranchId, long? ProjectId,
    decimal? MinAmount, decimal? MaxAmount, int Priority, int VersionNo, bool IsActive, IReadOnlyList<StepDto> Steps);

public sealed record DefinitionCandidate(long Id, long? CompanyId, long? BranchId, long? ProjectId, int Priority);

public sealed record InstanceRow(long Id, long CompanyId, long DefinitionId, string DocumentType, long DocumentId, string? DocumentNo, string? Title,
    decimal? Amount, long? ProjectId, int CurrentStepNo, long SubmittedBy, DateTime SubmittedAt, DateTime? CompletedAt, string Status);
public sealed record TaskRow(long Id, long InstanceId, long StepId, int StepNo, long AssigneeUserId, long? DelegatedFromUserId, DateTime? DueAt,
    DateTime? ActedAt, string? Comment, string Status);

public sealed record SubmitRequest(string DocumentType, long DocumentId, string? DocumentNo, string Title, decimal? Amount, long? ProjectId, long? BranchId);

public sealed record ActRequest(string Action, string? Comment, long? DelegateToUserId);

public sealed record TaskListItem(long TaskId, long InstanceId, string DocumentType, long DocumentId, string? DocumentNo, string? Title, decimal? Amount,
    long? ProjectId, string? ProjectName, int StepNo, string StepName, string SubmittedByName, DateTime SubmittedAt, DateTime? DueAt, bool IsOverdue,
    string Status, long? DelegatedFromUserId);
public sealed class TaskQuery : ListQuery
{
    /// <summary>pending (default) | done</summary>
    public string? Box { get; set; }
}

public sealed record HistoryItem(long Id, DateTime CreatedAt, string Action, long? ActorUserId, string? ActorName, string? Comment, int? StepNo);
public sealed record InstanceDetail(long Id, string DocumentType, long DocumentId, string? DocumentNo, string? Title, decimal? Amount, long? ProjectId,
    int CurrentStepNo, string Status, long SubmittedBy, string SubmittedByName, DateTime SubmittedAt, DateTime? CompletedAt,
    IReadOnlyList<TaskDetailItem> Tasks, IReadOnlyList<HistoryItem> History);
public sealed record TaskDetailItem(long Id, int StepNo, string StepName, long AssigneeUserId, string AssigneeName, string Status, DateTime? DueAt,
    DateTime? ActedAt, string? Comment);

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
    Task InsertStepAsync(long tenantId, long definitionId, StepInput step, long userId);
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
    Task<IReadOnlyList<TaskRow>> GetTasksAsync(long instanceId);
    Task UpdateTaskAsync(long taskId, string status, string? comment, DateTime? actedAt, long userId);
    Task CancelPendingTasksAsync(long instanceId, string newStatus, long userId);
    Task InsertHistoryAsync(long tenantId, long instanceId, long? taskId, string action, long? actorId, string? comment);
    // approver resolution
    Task<IReadOnlyList<long>> UsersInRoleForContextAsync(long tenantId, long roleId, long companyId, long? branchId, long? projectId, DateOnly today);
    Task<long?> ProjectManagerAsync(long tenantId, long projectId);
    Task<long?> DepartmentHeadOfUserAsync(long tenantId, long userId);
    /// <summary>Line manager: the head of the user's department, or – when the user heads it (or it has no head) – the head of the nearest parent
    /// department headed by someone else. With <paramref name="skipOwnDepartment"/> the search starts at the parent department.</summary>
    Task<long?> ManagerAboveAsync(long tenantId, long userId, bool skipOwnDepartment);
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
}

using Conbase.Application.Admin;
using Conbase.Shared;

namespace Conbase.Application.AiOs;

public sealed record ShortageSample(long WarehouseId, string WarehouseCode, long MaterialId, string MaterialCode, long? ProjectId);
public sealed record ProjectSample(long Id, string ProjectCode, string ProjectName);
public sealed record MaterialSample(long Id, string MaterialCode, string MaterialName);
public sealed record PrSample(long Id, string PrNo, long ProjectId);
public sealed record PilotSamples(IReadOnlyList<ShortageSample> Shortages, IReadOnlyList<ProjectSample> Projects, IReadOnlyList<MaterialSample> Materials,
    IReadOnlyList<PrSample> Requests);

public sealed record RunCounts(int Running, int Queued, int Waiting, int Failed24h, int Succeeded24h);

/// <summary>Persistence of the AI OS (schema ai.*). Parameterised Dapper SQL only.</summary>
public interface IAiOsRepository
{
    // ------------------------------------------------------------------ settings / kill switch
    Task<SettingRow> SettingAsync(long tenantId);
    Task SetKillSwitchAsync(long tenantId, bool enabled, string? reason, long userId);
    Task CancelActiveRunsAsync(long tenantId, string reason, DateTime now);

    // ------------------------------------------------------------------ tool registry
    Task SyncToolsAsync(IEnumerable<ToolDefinition> tools);
    Task<ToolSettingRow?> ToolSettingAsync(long tenantId, string toolCode);
    Task<IReadOnlyList<ToolSettingRow>> ToolSettingsAsync(long tenantId);
    Task UpsertToolSettingAsync(long tenantId, string toolCode, ToolSettingInput input, long userId);
    Task<int> ToolCallsSinceAsync(long tenantId, string toolCode, DateTime since);
    Task<IReadOnlyDictionary<string, (int Calls, int Failures)>> ToolStatsAsync(long tenantId, DateTime since);
    Task<IReadOnlyDictionary<string, int>> ToolUsageByAgentsAsync(long tenantId);
    Task<ToolExecRow?> ToolExecByKeyAsync(long tenantId, string key);
    Task InsertToolExecAsync(ToolExecRecord r);
    Task<long> InsertAgentProposalAsync(long tenantId, long? runId, long? stepId, long? agentId, long userId, string toolCode, string? title, string? rationale,
        string payloadJson, string requiredPermission, string targetEntity, string risk, string? policyReason);
    Task<long> InsertGateProposalAsync(long tenantId, long runId, long stepId, string title, string? body, string requiredPermission);

    // ------------------------------------------------------------------ gateway: usage & cache
    Task<(long Tokens, decimal Cost)> AgentUsageAsync(long agentId, DateTime since);
    Task<(long Tokens, decimal Cost)> TenantUsageAsync(long tenantId, DateTime since);
    Task AddUsageAsync(UsageEntry e);
    Task<string?> CacheGetAsync(long tenantId, string key, DateTime now);
    Task CachePutAsync(long tenantId, string key, string json, DateTime expiresAt);
    Task<IReadOnlyList<CostRow>> CostAsync(long tenantId, DateTime from, DateTime to, string groupBy);

    // ------------------------------------------------------------------ knowledge & memory
    Task<IReadOnlyList<KnowledgeHit>> SearchKnowledgeAsync(long tenantId, IReadOnlyList<string> terms, string? domain, int take);
    Task<IReadOnlyList<KnowledgeListItem>> KnowledgeListAsync(long tenantId);
    Task<KnowledgeDetail?> KnowledgeAsync(long tenantId, long id);
    Task<long> InsertKnowledgeAsync(long tenantId, string title, string domain, string content, string? tags, bool isActive, long userId);
    Task<bool> UpdateKnowledgeAsync(long id, string title, string domain, string content, string? tags, bool isActive, byte[] rowVersion, long userId);
    Task ReplaceChunksAsync(long tenantId, long documentId, IReadOnlyList<string> chunks);
    Task DeleteKnowledgeAsync(long id, long userId);
    Task<IReadOnlyList<MemoryDto>> RecallMemoryAsync(long agentId, string scope, string scopeKey, string? key, DateTime now);
    Task SaveMemoryAsync(long tenantId, long agentId, string scope, string scopeKey, string key, string content, long? runId, DateTime expiresAt);
    Task<IReadOnlyList<MemoryDto>> MemoryOfAgentAsync(long agentId, DateTime now);
    Task<bool> DeleteMemoryAsync(long agentId, long memoryId);

    // ------------------------------------------------------------------ agents
    Task<AgentRow?> AgentAsync(long tenantId, long id);
    Task<AgentRow?> AgentByCodeAsync(long tenantId, string code);
    Task<AgentVersionRow?> VersionAsync(long tenantId, long versionId);
    Task<IReadOnlyList<AgentVersionSummary>> VersionsAsync(long agentId, long? currentVersionId);
    Task<PagedResult<AgentListItem>> ListAgentsAsync(long tenantId, AgentQuery q, DateTime dayStart, DateTime monthStart, DateTime since24h);
    Task<long> InsertIdentityUserAsync(long tenantId, long companyId, string userName, string fullName, string email, string passwordHash, long createdBy);
    Task<long> InsertAgentAsync(long tenantId, string code, string name, string? description, string domain, long identityUserId, long? departmentId, long userId);
    Task<long> InsertVersionAsync(long tenantId, long agentId, AgentVersionInput v, string toolsJson, string? delegatesJson, string? rulesJson, long userId);
    Task SetCurrentVersionAsync(long agentId, long versionId, long userId);
    Task<bool> UpdateAgentAsync(long id, string name, string? description, long? departmentId, byte[] rowVersion, long userId);
    Task SetExecutionLevelAsync(long id, string level, long userId);
    Task SetAgentStatusAsync(long id, string status, string? reason, long userId);
    Task CancelAgentRunsAsync(long agentId, string reason, DateTime now);
    Task SetIdentityLockedAsync(long userId, bool locked, long updatedBy);
    Task<(string UserName, bool IsLocked)> IdentityInfoAsync(long userId);
    Task<IReadOnlyList<RoleAssignmentDto>> IdentityRolesAsync(long tenantId, long userId);
    Task<IReadOnlyList<string>> RolePermissionsAsync(long roleId);
    Task<long?> RoleByCodeAsync(long tenantId, string roleCode);
    Task<string?> DepartmentNameAsync(long tenantId, long departmentId);
    Task<long?> IdentityCompanyAsync(long userId);
    Task<long> DefaultCompanyAsync(long tenantId);
    Task<int> RunsSinceAsync(long agentId, DateTime since);
    Task<AgentMetrics> AgentMetricsAsync(long agentId, string agentCode, int days, DateTime since);
    Task<IReadOnlyList<long>> UsersWithRoleAsync(long tenantId, string roleCode);
    Task<IReadOnlyList<long>> UsersWithRoleIdAsync(long tenantId, long roleId);
    Task<IReadOnlyList<long>> UsersWithPermissionAsync(long tenantId, string permission);

    // ------------------------------------------------------------------ subscriptions & events
    Task<IReadOnlyList<SubscriptionDto>> SubscriptionsAsync(long tenantId, long? agentId);
    Task<SubscriptionRow?> SubscriptionAsync(long tenantId, long id);
    Task<long> InsertSubscriptionAsync(long tenantId, long? agentId, long? workflowId, string eventType, string? conditionJson, string? instruction, bool isActive, long userId);
    Task UpdateSubscriptionAsync(long id, string eventType, string? conditionJson, string? instruction, bool isActive, long userId);
    Task DeleteSubscriptionAsync(long id, long userId);
    Task<IReadOnlyList<SubscriptionRow>> SubscriptionsForEventAsync(long tenantId, string eventType);
    Task<bool> InsertEventAsync(long tenantId, long? companyId, string eventType, string entityType, long? entityId, long? projectId, string payloadJson,
        string idempotencyKey, long? producedBy, string source, string? correlationId = null);
    Task<IReadOnlyList<BusinessEventRow>> PendingEventsAsync(int take);
    /// <summary>Records a failed dispatch: back to PENDING with back-off, or DEAD_LETTER after maxAttempts. Returns the new status.</summary>
    Task<string> FailEventAsync(long id, string error, int maxAttempts);
    Task<bool> RequeueEventAsync(long tenantId, long id);
    Task MarkEventAsync(long id, string status, int runsCreated, string? error);
    Task<int> PendingEventCountAsync(long tenantId);
    Task<PagedResult<BusinessEventDto>> ListEventsAsync(long tenantId, EventQuery q);
    Task<BusinessEventDto?> EventAsync(long tenantId, long id);
    Task<BusinessEventDto?> EventByKeyAsync(long tenantId, string key);
    Task<IReadOnlyDictionary<string, (int Subscribers, int Last30)>> EventStatsAsync(long tenantId, DateTime since);
    Task<IReadOnlyList<long>> TenantsSubscribedAsync(string eventType);
    Task<IReadOnlyList<ScannedEvent>> ScanEventsAsync(string eventType, IReadOnlyList<long> tenantIds, DateTime now, DateOnly today);

    // ------------------------------------------------------------------ workflows
    Task<IReadOnlyList<WorkflowRow>> WorkflowsAsync(long tenantId);
    Task<WorkflowRow?> WorkflowAsync(long tenantId, long id);
    Task<WorkflowRow?> WorkflowByCodeAsync(long tenantId, string code);
    Task<IReadOnlyList<WorkflowRow>> ActiveWorkflowsForEventAsync(long tenantId, string eventType);
    Task<IReadOnlyList<WorkflowRow>> DueScheduledWorkflowsAsync(DateTime now);
    Task MarkScheduledAsync(long id, DateTime at);
    Task<long> InsertWorkflowAsync(long tenantId, WorkflowInput w, string? conditionsJson, string stepsJson, string? completionJson, long userId);
    Task<bool> UpdateWorkflowAsync(long id, WorkflowInput w, string? conditionsJson, string stepsJson, string? completionJson, byte[] rowVersion, long userId);
    Task SetWorkflowStatusAsync(long id, string status, long userId);
    Task<IReadOnlyDictionary<long, (int Runs, decimal Rate)>> WorkflowStatsAsync(long tenantId, DateTime since);

    // ------------------------------------------------------------------ runs
    Task<long?> InsertRunAsync(NewRun r);
    Task<long?> ClaimNextRunAsync(DateTime now, DateTime lockUntil);
    Task RecoverStaleRunsAsync(DateTime now);
    Task<IReadOnlyList<(long Id, long TenantId)>> WaitingRunsAsync();
    Task<RunRow?> RunAsync(long tenantId, long id);
    Task<RunRow?> RunByIdAsync(long id);
    Task<RunListItem?> RunItemAsync(long tenantId, long id);
    /// <summary>Runs of the caller's company whose project (if any) is inside the caller's project scope.</summary>
    Task<PagedResult<RunListItem>> ListRunsAsync(long tenantId, long companyId, Abstractions.ProjectScope scope, long userId, RunQuery q);
    Task<IReadOnlyList<RunListItem>> ChildRunsAsync(long runId);
    Task<RunCounts> RunCountsAsync(long tenantId, DateTime since);
    Task<decimal?> AutomationRateAsync(long tenantId, DateTime since);
    Task SaveProgressAsync(long runId, int currentStepNo, string contextJson, long addTokensIn, long addTokensOut, decimal addCost, int addCalls, int addFailures,
        bool injection, bool humanIntervention);
    Task FinishRunAsync(long id, string status, string? outcome, string? summary, string? error, DateTime now);
    /// <summary>Back to the queue. <paramref name="countsAsAttempt"/> false = the next claim is not counted as a new attempt (resume after approval).</summary>
    Task RequeueAsync(long id, DateTime? nextAttemptAt, string? error, bool countsAsAttempt);
    Task SetWaitingAsync(long id);
    Task<bool> CancelRunAsync(long id, string reason, DateTime now);
    Task RetryRunAsync(long id, DateTime deadline);
    Task SetFeedbackAsync(long id, string feedback, string? note, long userId);
    Task<IReadOnlyList<RunProposalDto>> RunProposalsAsync(long runId);
    Task RejectRunProposalsAsync(long runId, long userId, string reason);
    Task<long> InsertStepAsync(long tenantId, long runId, int stepNo, string key, string type, long? agentId, long? versionId, string? inputJson, int attempt);
    Task FinishStepAsync(long stepId, string status, string? outputJson, string? error, string? model, int llmCalls, int cacheHits, long tokensIn, long tokensOut, decimal cost);
    Task<IReadOnlyList<RunStepDto>> StepsAsync(long runId);
    Task<IReadOnlyList<ToolExecutionDto>> ToolExecsAsync(long runId);

    // ------------------------------------------------------------------ evaluation
    Task<IReadOnlyList<EvalSuiteRow>> EvalSuitesAsync(long tenantId, long? agentId);
    Task<EvalSuiteRow?> EvalSuiteAsync(long tenantId, long id);
    Task<long> InsertEvalSuiteAsync(long tenantId, long agentId, string name, string? description, long userId);
    Task<IReadOnlyList<EvalCaseRow>> EvalCasesAsync(long suiteId);
    Task<long> InsertEvalCaseAsync(long tenantId, long suiteId, string name, string inputJson, string expectedJson, bool isActive, long userId);
    Task UpdateEvalCaseAsync(long caseId, string name, string inputJson, string expectedJson, bool isActive);
    Task DeleteEvalCaseAsync(long caseId);
    Task<bool> RunningEvalAsync(long suiteId);
    Task<long> InsertEvalRunAsync(long tenantId, long suiteId, long agentId, long versionId, int cases, long userId);
    Task<EvalRunDto?> EvalRunAsync(long tenantId, long id);
    Task<IReadOnlyList<EvalRunDto>> EvalRunsAsync(long suiteId, int take);
    Task<EvalRunDto?> LatestEvalAsync(long agentId, long versionId);
    Task InsertEvalResultAsync(long tenantId, long evalRunId, long caseId, long runId, bool passed, bool completed, bool hallucination, bool isException,
        int toolCalls, int toolFailures, long tokensIn, long tokensOut, decimal cost, int durationMs, string? detailsJson);
    Task FinalizeEvalRunIfDoneAsync(long evalRunId);

    // ------------------------------------------------------------------ pilot
    /// <summary>Real records of the company used to build evaluation cases (never invented ids).</summary>
    Task<PilotSamples> PilotSamplesAsync(long tenantId, long companyId);
}

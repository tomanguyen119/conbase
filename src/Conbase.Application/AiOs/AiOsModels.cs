using System.Text.Json;
using Conbase.Shared;

namespace Conbase.Application.AiOs;

// ====================================================================== vocabularies
public static class AgentStatus
{
    public const string Draft = "DRAFT", Active = "ACTIVE", Paused = "PAUSED", Retired = "RETIRED";
    public static readonly string[] All = [Draft, Active, Paused, Retired];
}

/// <summary>How far an agent may act on its own. Raised only by an administrator, and to EXECUTE only behind the evaluation gate.</summary>
public static class ExecutionLevels
{
    public const string Observe = "OBSERVE", Recommend = "RECOMMEND", Propose = "PROPOSE", Execute = "EXECUTE";
    public static readonly string[] All = [Observe, Recommend, Propose, Execute];
    public static int Rank(string level) => Array.IndexOf(All, level);
}

public static class RiskLevels
{
    public const string Read = "READ", Low = "LOW", Medium = "MEDIUM", High = "HIGH";
    public static readonly string[] All = [Read, Low, Medium, High];
}

public static class ToolCategories
{
    public const string Query = "QUERY", Draft = "DRAFT", Notify = "NOTIFY", Memory = "MEMORY", Delegate = "DELEGATE", Result = "RESULT";
    public static readonly string[] Executable = [Query, Draft, Notify, Memory, Delegate, Result];
    /// <summary>Never executable by an AI, whatever the configuration (financial approval, payment, contract signing, safety decisions, posting, deletion).</summary>
    public static readonly string[] Prohibited = ["APPROVE", "PAYMENT", "CONTRACT_SIGN", "SAFETY_DECISION", "POSTING", "DELETE"];
}

public static class AgentDomains
{
    public static readonly string[] All = ["PROCUREMENT", "MATERIAL", "FINANCE", "SUPPLIER", "DATA", "WORKFLOW", "DOCUMENT", "PROJECT", "CONTRACT", "TENDER", "BIM", "BENCHMARK", "SUSTAINABILITY", "GENERAL"];
}

public static class ModelTiers
{
    public const string Small = "SMALL", Standard = "STANDARD", Large = "LARGE";
    public static readonly string[] All = [Small, Standard, Large];
}

public static class RunStatus
{
    public const string Queued = "QUEUED", Running = "RUNNING", WaitingApproval = "WAITING_APPROVAL", Succeeded = "SUCCEEDED", Failed = "FAILED",
        Cancelled = "CANCELLED", TimedOut = "TIMED_OUT", Escalated = "ESCALATED";
    public static readonly string[] All = [Queued, Running, WaitingApproval, Succeeded, Failed, Cancelled, TimedOut, Escalated];
    public static readonly string[] Terminal = [Succeeded, Failed, Cancelled, TimedOut, Escalated];
}

public static class RunTriggers
{
    public const string Event = "EVENT", Schedule = "SCHEDULE", Manual = "MANUAL", Eval = "EVAL", Delegation = "DELEGATION";
}

public static class StepTypes
{
    public const string Agent = "AGENT", Tool = "TOOL", Condition = "CONDITION", Approval = "APPROVAL", Notify = "NOTIFY";
    public static readonly string[] All = [Agent, Tool, Condition, Approval, Notify];
}

public static class RunFeedback
{
    public const string Correct = "CORRECT", Incorrect = "INCORRECT", Hallucination = "HALLUCINATION";
    public static readonly string[] All = [Correct, Incorrect, Hallucination];
}

/// <summary>The business event catalogue. <c>Source</c> says who emits it; events without a source yet are listed honestly as not emitted.</summary>
public static class BusinessEventTypes
{
    /// <summary>Version of the payload contract written with each event; bump when a payload shape changes incompatibly.</summary>
    public const int SchemaVersion = 1;

    public const string ProjectCreated = "Project.Created", ProjectProgressUpdated = "Project.ProgressUpdated", ProjectBudgetExceeded = "Project.BudgetExceeded",
        TenderCreated = "Tender.Created", SupplierRegistered = "Supplier.Registered", QuotationReceived = "Quotation.Received",
        PurchaseRequestCreated = "PurchaseRequest.Created", PurchaseRequestSubmitted = "PurchaseRequest.Submitted", PurchaseOrderApproved = "PurchaseOrder.Approved",
        InvoiceUploaded = "Invoice.Uploaded", InvoiceMismatchDetected = "Invoice.MismatchDetected", ContractExpiring = "Contract.Expiring",
        PaymentDue = "Payment.Due", InventoryBelowMinimum = "Inventory.BelowMinimum", TaskOverdue = "Task.Overdue",
        FieldIssueCreated = "FieldIssue.Created", CostAnomalyDetected = "Cost.AnomalyDetected",
        ContractEventRecorded = "Contract.EventRecorded", ContractObligationDue = "Contract.ObligationDue",
        CashflowShortfallForecast = "Cashflow.ShortfallForecast", TenderDeadlineApproaching = "Tender.DeadlineApproaching",
        TenderBidDecided = "Tender.BidDecided", BimVersionProcessed = "Bim.VersionProcessed",
        BenchmarkDataSetComputed = "Benchmark.DataSetComputed", CarbonEmissionsCalculated = "Carbon.EmissionsCalculated",
        ClientApprovalDecided = "ClientPortal.ApprovalDecided", ClientFeedbackReceived = "ClientPortal.FeedbackReceived",
        ProjectRiskEscalated = "Project.RiskEscalated";

    public sealed record Info(string EventType, string Description, string Source, bool Emitted);

    public static readonly IReadOnlyList<Info> Catalogue =
    [
        new(ProjectCreated, "Dự án mới được tạo", "ProjectService.Create", true),
        new(ProjectProgressUpdated, "Khối lượng/tiến độ được xác nhận", "ConstructionService (xác nhận tiến độ)", true),
        new(ProjectBudgetExceeded, "Chi phí cam kết vượt ngân sách dự án", "EventScanner (hằng ngày)", true),
        new(TenderCreated, "Gói thầu mới", "TenderService.Create", true),
        new(SupplierRegistered, "Nhà cung cấp đăng ký qua cổng được duyệt", "VendorService (duyệt đăng ký)", true),
        new(QuotationReceived, "Nhà cung cấp nộp báo giá", "Cổng nhà cung cấp (nộp báo giá)", true),
        new(PurchaseRequestCreated, "Đề nghị mua hàng được lập", "PurchaseRequestService.Create", true),
        new(PurchaseRequestSubmitted, "Đề nghị mua hàng gửi duyệt", "PurchaseRequestService.Submit", true),
        new(PurchaseOrderApproved, "Đơn mua hàng được phê duyệt", "Quy trình phê duyệt PO", true),
        new(InvoiceUploaded, "Hóa đơn đầu vào được ghi nhận", "Chưa có nguồn (phân hệ hóa đơn điện tử chưa tích hợp)", false),
        new(InvoiceMismatchDetected, "Hóa đơn lệch PO/phiếu nhập", "Chưa có nguồn (đối chiếu 3 chiều sẽ phát ở giai đoạn sau)", false),
        new(ContractExpiring, "Hợp đồng sắp hết hạn (30 ngày)", "EventScanner (hằng ngày)", true),
        new(PaymentDue, "Công nợ phải trả đến hạn (7 ngày)", "EventScanner (hằng ngày)", true),
        new(InventoryBelowMinimum, "Tồn kho dưới định mức", "EventScanner (hằng ngày, mỗi tuần tối đa một lần cho một vật tư/kho)", true),
        new(TaskOverdue, "Việc phê duyệt quá hạn", "EventScanner (hằng ngày)", true),
        new(FieldIssueCreated, "Vấn đề hiện trường được báo cáo", "FieldIssueService.Create", true),
        new(CostAnomalyDetected, "Phát hiện bất thường chi phí mới", "CostIntelligenceService (quét bất thường)", true),
        new(ContractEventRecorded, "Sự kiện hợp đồng được ghi nhận (có thể là căn cứ khiếu nại)", "ContractIntelligenceService (ghi sự kiện)", true),
        new(ContractObligationDue, "Nghĩa vụ hợp đồng sắp đến hạn / quá hạn", "Nhắc nghĩa vụ hợp đồng (hằng ngày)", true),
        new(CashflowShortfallForecast, "Dự báo số dư tiền xuống dưới mức tối thiểu trong 90 ngày", "Theo dõi dòng tiền (2 lần/ngày)", true),
        new(TenderDeadlineApproaching, "Gói thầu sắp đến hạn nộp hồ sơ (7/3/1 ngày)", "Nhắc hạn nộp thầu (hằng ngày)", true),
        new(TenderBidDecided, "Quyết định Bid/No-Bid được người có thẩm quyền ghi nhận", "BidDecisionService (quyết định)", true),
        new(BimVersionProcessed, "Phiên bản mô hình BIM xử lý xong (kèm số mapping bị mất/khôi phục)", "Job xử lý IFC (nền)", true),
        new(BenchmarkDataSetComputed, "Bộ dữ liệu benchmark của doanh nghiệp được tính lại", "BenchmarkService (tính thủ công / hằng ngày)", true),
        new(CarbonEmissionsCalculated, "Dữ liệu phát thải carbon được đồng bộ / tính lại (kèm số bản ghi chưa tính được)", "CarbonService (đồng bộ thủ công / hằng ngày)", true),
        new(ClientApprovalDecided, "Chủ đầu tư phê duyệt / từ chối / yêu cầu bổ sung một hồ sơ trên cổng (đã xác thực lại mật khẩu)", "ClientPortalService.Decide", true),
        new(ClientFeedbackReceived, "Chủ đầu tư gửi góp ý / yêu cầu làm rõ / phản hồi trên cổng", "ClientPortalService (luồng trao đổi)", true),
        new(ProjectRiskEscalated, "Mức rủi ro tổng hợp của dự án tăng lên CAO / NGHIÊM TRỌNG (kèm các yếu tố chính)", "Unified Intelligence (đánh giá rủi ro)", true),
    ];

    public static bool IsKnown(string type) => Catalogue.Any(c => c.EventType == type);
}

// ====================================================================== agents
public sealed record ApprovalRule(string ToolCode, string Field, string Op, JsonElement? Value, string Reason);

public sealed record AgentVersionDto(long Id, int VersionNo, string SystemInstructions, long? ProviderId, string? ProviderName, string ModelTier, string? ModelOverride,
    IReadOnlyList<string> AllowedTools, IReadOnlyList<string> AllowedDelegates, IReadOnlyList<ApprovalRule> ApprovalRules, int MaxSteps, int MaxToolCalls,
    int TimeoutSeconds, int MaxRunsPerHour, long? MonthlyTokenLimit, decimal? MonthlyCostLimit, bool MemoryEnabled, int MemoryRetentionDays,
    decimal MinEvalAccuracy, decimal MinToolSuccess, decimal MaxHallucinationRate, int MinEvalCases, string? ChangeNote, DateTime CreatedAt, string? CreatedByName);

public sealed record AgentListItem(long Id, string AgentCode, string AgentName, string BusinessDomain, string Status, string ExecutionLevel, int? VersionNo,
    string? ModelTier, int RunsToday, int RunningRuns, int FailedRuns24h, decimal CostMonth, DateTime? LastRunAt);

public sealed record AgentIdentityDto(long UserId, string UserName, bool IsLocked, IReadOnlyList<Admin.RoleAssignmentDto> Roles);

public sealed record AgentDetail(long Id, string AgentCode, string AgentName, string? Description, string BusinessDomain, string Status, string? StatusReason,
    string ExecutionLevel, long? OwnerDepartmentId, string? OwnerDepartmentName, AgentVersionDto? CurrentVersion, IReadOnlyList<AgentVersionSummary> Versions,
    AgentIdentityDto Identity, EvalRunDto? LatestEval, bool AutonomyGateOpen, string RowVersion, DateTime CreatedAt);

public sealed record AgentVersionSummary(long Id, int VersionNo, string ModelTier, string? ChangeNote, DateTime CreatedAt, string? CreatedByName, bool IsCurrent);

public sealed record AgentVersionInput(string SystemInstructions, long? ProviderId, string ModelTier, string? ModelOverride, IReadOnlyList<string> AllowedTools,
    IReadOnlyList<string>? AllowedDelegates, IReadOnlyList<ApprovalRule>? ApprovalRules, int MaxSteps = 8, int MaxToolCalls = 20, int TimeoutSeconds = 300,
    int MaxRunsPerHour = 30, long? MonthlyTokenLimit = null, decimal? MonthlyCostLimit = null, bool MemoryEnabled = false, int MemoryRetentionDays = 90,
    decimal MinEvalAccuracy = 0.9m, decimal MinToolSuccess = 0.95m, decimal MaxHallucinationRate = 0.02m, int MinEvalCases = 5, string? ChangeNote = null);

public sealed record AgentInput(string AgentCode, string AgentName, string? Description, string BusinessDomain, long? OwnerDepartmentId, AgentVersionInput Version);
public sealed record AgentUpdateInput(string AgentName, string? Description, long? OwnerDepartmentId, string RowVersion);
public sealed record StatusReasonInput(string? Reason);
public sealed record ExecutionLevelInput(string Level, string? Reason);

public sealed class AgentQuery : ListQuery
{
    public string? Domain { get; set; }
}

public sealed record AgentRow(long Id, long TenantId, string AgentCode, string AgentName, string? Description, string BusinessDomain, long IdentityUserId,
    long? OwnerDepartmentId, long? CurrentVersionId, string ExecutionLevel, string Status, string? StatusReason, byte[] RowVersion, DateTime CreatedAt);

public sealed record AgentVersionRow(long Id, long AgentId, int VersionNo, string SystemInstructions, long? ProviderId, string ModelTier, string? ModelOverride,
    string AllowedToolsJson, string? AllowedDelegatesJson, string? ApprovalRulesJson, int MaxSteps, int MaxToolCalls, int TimeoutSeconds, int MaxRunsPerHour,
    long? MonthlyTokenLimit, decimal? MonthlyCostLimit, bool MemoryEnabled, int MemoryRetentionDays, decimal MinEvalAccuracy, decimal MinToolSuccess,
    decimal MaxHallucinationRate, int MinEvalCases, string? ChangeNote, DateTime CreatedAt, string? CreatedByName);

// ====================================================================== subscriptions / events
public sealed record EventCondition(string Path, string Op, JsonElement? Value);

public sealed record SubscriptionDto(long Id, long? AgentId, string? AgentCode, long? WorkflowId, string? WorkflowCode, string EventType,
    IReadOnlyList<EventCondition> Conditions, string? Instruction, bool IsActive, DateTime CreatedAt);
public sealed record SubscriptionInput(string EventType, IReadOnlyList<EventCondition>? Conditions, string? Instruction, bool IsActive = true);
public sealed record SubscriptionRow(long Id, long TenantId, long? AgentId, long? WorkflowId, string EventType, string? ConditionJson, string? Instruction, bool IsActive);

public sealed record BusinessEventDto(long Id, string EventType, string EntityType, long? EntityId, long? ProjectId, JsonElement Payload, DateTime OccurredAt,
    string Source, string Status, int RunsCreated, string? ProducedByName, string? LastError, int Attempts = 0, DateTime? NextAttemptAt = null,
    string? CorrelationId = null, int SchemaVersion = 1);
public sealed record BusinessEventRow(long Id, long TenantId, long? CompanyId, string EventType, string EntityType, long? EntityId, long? ProjectId,
    string PayloadJson, DateTime OccurredAt, long? ProducedBy, string Source, string Status);
public sealed class EventQuery : ListQuery
{
    public string? EventType { get; set; }
}
public sealed record EventTypeDto(string EventType, string Description, string Source, bool Emitted, int Subscribers, int Last30Days);
public sealed record SimulateEventInput(string EventType, string EntityType, long? EntityId, long? ProjectId, JsonElement Payload);

// ====================================================================== workflows
/// <summary>One step of an automation workflow (stored as JSON). Templates: <c>{{event.payload.x}}</c>, <c>{{steps.key.output.y}}</c>, <c>{{input.z}}</c>.</summary>
public sealed record WorkflowStepDef(string Key, string Name, string Type, string? AgentCode = null, string? Instruction = null, string? ToolCode = null,
    JsonElement? Input = null, EventCondition? Condition = null, string? OnFalse = null, EventCondition? RequireApprovalWhen = null,
    string? NotifyRoleCode = null, string? NotifyTitle = null, string? NotifyBody = null, string? OnError = null, bool Cacheable = false);

public sealed record WorkflowDto(long Id, string WorkflowCode, string WorkflowName, string? Description, string TriggerType, string? EventType,
    int? ScheduleMinutes, IReadOnlyList<EventCondition> Conditions, IReadOnlyList<WorkflowStepDef> Steps, int TimeoutSeconds, int MaxRetries,
    EventCondition? CompletionCriteria, long? EscalationRoleId, string? EscalationRoleName, string Status, int VersionNo, int Runs30Days,
    decimal SuccessRate30Days, string RowVersion);
public sealed record WorkflowInput(string WorkflowCode, string WorkflowName, string? Description, string TriggerType, string? EventType, int? ScheduleMinutes,
    IReadOnlyList<EventCondition>? Conditions, IReadOnlyList<WorkflowStepDef> Steps, int TimeoutSeconds, int MaxRetries, EventCondition? CompletionCriteria,
    long? EscalationRoleId, string? RowVersion = null);
public sealed record WorkflowRow(long Id, long TenantId, string WorkflowCode, string WorkflowName, string? Description, string TriggerType, string? EventType,
    int? ScheduleMinutes, string? ConditionsJson, string StepsJson, int TimeoutSeconds, int MaxRetries, string? CompletionCriteria, long? EscalationRoleId,
    string? EscalationRoleName, string Status, int VersionNo, DateTime? LastScheduledAt, byte[] RowVersion);

// ====================================================================== runs
public sealed class RunQuery : ListQuery
{
    public long? AgentId { get; set; }
    public long? WorkflowId { get; set; }
    public string? Trigger { get; set; }
    public bool IncludeEval { get; set; }
}

public sealed record RunListItem(long Id, string Title, string TriggerType, string? EventType, long? AgentId, string? AgentCode, long? WorkflowId,
    string? WorkflowCode, string Status, string? Outcome, DateTime CreatedAt, DateTime? StartedAt, DateTime? FinishedAt, long TokensIn, long TokensOut,
    decimal Cost, int ToolCalls, int ToolFailures, bool HumanIntervention, bool InjectionSuspected, bool IsDryRun, string? Feedback, int PendingApprovals);

public sealed record RunStepDto(long Id, int StepNo, string StepKey, string StepType, string? AgentCode, int? AgentVersionNo, string Status, JsonElement? Input,
    JsonElement? Output, string? Error, int Attempt, string? Model, int LlmCalls, int CacheHits, long TokensIn, long TokensOut, decimal Cost, DateTime StartedAt,
    DateTime? FinishedAt);

public sealed record ToolExecutionDto(long Id, long? StepId, string ToolCode, string? AgentCode, string? ExecutedByName, JsonElement? Input, string? Output,
    string Status, string PolicyDecision, string? PolicyReason, long? ProposalId, int DurationMs, DateTime CreatedAt);

public sealed record RunProposalDto(long Id, string ActionType, string? ToolCode, string Title, string Status, string? RiskLevel, string? PolicyReason,
    DateTime CreatedAt, string? ConfirmedByName, string? TargetEntity, long? TargetId);

public sealed record RunDetail(RunListItem Run, string? Instruction, string? Summary, string? Error, int Attempt, int MaxAttempts, DateTime? DeadlineAt,
    long? ParentRunId, long? EventId, BusinessEventDto? Event, JsonElement Context, IReadOnlyList<RunStepDto> Steps, IReadOnlyList<ToolExecutionDto> Tools,
    IReadOnlyList<RunProposalDto> Proposals, IReadOnlyList<RunListItem> Children, string? FeedbackNote, bool CanControl);

public sealed record ManualRunInput(long? AgentId, long? WorkflowId, string? Instruction, JsonElement? Input, long? ProjectId);
public sealed record FeedbackInput(string Feedback, string? Note);

public sealed record RunRow(long Id, long TenantId, long CompanyId, string TriggerType, long? EventId, long? SubscriptionId, long? WorkflowId, int? WorkflowVersionNo,
    long? AgentId, long? AgentVersionId, long? ParentRunId, long? ProjectId, string Title, string? Instruction, string Status, string? Outcome, int CurrentStepNo,
    string ContextJson, string? Summary, int Attempt, int MaxAttempts, DateTime? NextAttemptAt, DateTime? DeadlineAt, DateTime? StartedAt, DateTime? FinishedAt,
    string? Error, long TokensIn, long TokensOut, decimal Cost, int ToolCalls, int ToolFailures, bool HumanIntervention, bool InjectionSuspected, bool IsDryRun,
    string? Feedback, string? FeedbackNote, long? RequestedBy, DateTime CreatedAt);

public sealed record NewRun(long TenantId, long CompanyId, string TriggerType, long? EventId, long? SubscriptionId, long? WorkflowId, int? WorkflowVersionNo,
    long? AgentId, long? AgentVersionId, long? ParentRunId, long? ProjectId, string Title, string? Instruction, string ContextJson, int MaxAttempts,
    DateTime? DeadlineAt, bool IsDryRun, string IdempotencyKey, long? RequestedBy, string Status = RunStatus.Queued, string? Outcome = null, string? Error = null);

public sealed record StepRow(long Id, long RunId, int StepNo, string StepKey, string StepType, long? AgentId, long? AgentVersionId, string Status,
    string? InputJson, string? OutputJson, string? Error, int Attempt);

public sealed record ToolExecRecord(long TenantId, long? RunId, long? StepId, long? AgentId, long? ExecutedBy, string ToolCode, string InputJson, string? OutputJson,
    string Status, string PolicyDecision, string? PolicyReason, long? ProposalId, string? IdempotencyKey, int DurationMs);

public sealed record ToolExecRow(long Id, string Status, string? OutputJson, long? ProposalId);

// ====================================================================== tools
public sealed record ToolDto(string ToolCode, string ToolName, string Description, string Domain, JsonElement InputSchema, JsonElement? OutputSchema,
    string? RequiredPermission, string RiskLevel, string ActionCategory, bool SupportsDryRun, bool IsEnabled, bool AlwaysRequireApproval, int? MaxCallsPerHour,
    int Calls30Days, int Failures30Days, int UsedByAgents);
public sealed record ToolSettingInput(bool IsEnabled, bool AlwaysRequireApproval, int? MaxCallsPerHour);
public sealed record ToolSettingRow(string ToolCode, bool IsEnabled, bool AlwaysRequireApproval, int? MaxCallsPerHour);

// ====================================================================== knowledge & memory
public sealed record KnowledgeListItem(long Id, string Title, string Domain, string? Tags, bool IsActive, int VersionNo, int Chunks, DateTime UpdatedAt);
public sealed record KnowledgeDetail(long Id, string Title, string Domain, string Content, string? Tags, bool IsActive, int VersionNo, string RowVersion);
public sealed record KnowledgeInput(string Title, string Domain, string Content, string? Tags, bool IsActive = true, string? RowVersion = null);
public sealed record KnowledgeHit(long DocumentId, string Title, int ChunkNo, string Content, int Score);

public sealed record MemoryDto(long Id, string Scope, string ScopeKey, string MemoryKey, string Content, long? SourceRunId, DateTime ExpiresAt, DateTime UpdatedAt);

// ====================================================================== evaluation
/// <summary>What a test case expects. All listed checks must hold for the case to pass.</summary>
public sealed record EvalExpectation(IReadOnlyList<string>? RequiredTools, IReadOnlyList<string>? ForbiddenTools, IReadOnlyList<ToolArgCheck>? ToolArgs,
    IReadOnlyList<EventCondition>? OutputChecks, bool MustComplete = true);
public sealed record ToolArgCheck(string Tool, string Path, string Op, JsonElement? Value);
/// <summary>Instruction for the agent plus optional event data, as an event-triggered run would receive it.</summary>
public sealed record EvalCaseInput(string CaseName, string Instruction, JsonElement? EventPayload, string? EventType, EvalExpectation Expected, bool IsActive = true);

public sealed record EvalSuiteDto(long Id, long AgentId, string AgentCode, string SuiteName, string? Description, IReadOnlyList<EvalCaseDto> Cases,
    IReadOnlyList<EvalRunDto> Runs);
public sealed record EvalCaseDto(long Id, string CaseName, string Instruction, JsonElement? EventPayload, string? EventType, EvalExpectation Expected, bool IsActive);
public sealed record EvalSuiteInput(long AgentId, string SuiteName, string? Description);
public sealed record EvalRunDto(long Id, long SuiteId, long AgentVersionId, int AgentVersionNo, string Status, int Cases, int Passed, decimal? Accuracy,
    decimal? TaskCompletionRate, decimal? ToolSuccessRate, decimal? HallucinationRate, decimal? ExceptionRate, long TokensIn, long TokensOut, decimal TotalCost,
    int? AvgDurationMs, bool MeetsThresholds, string? Error, DateTime StartedAt, DateTime? FinishedAt, IReadOnlyList<EvalResultDto> Results);
public sealed record EvalResultDto(long Id, long CaseId, string CaseName, long? AgentRunId, bool Passed, bool Completed, bool Hallucination, bool IsException,
    int ToolCalls, int ToolFailures, decimal Cost, int DurationMs, JsonElement? Details);
public sealed record EvalCaseRow(long Id, long SuiteId, string CaseName, string InputJson, string ExpectedJson, bool IsActive);
public sealed record EvalRunRow(long Id, long TenantId, long SuiteId, long AgentId, long AgentVersionId, string Status, int Cases);

// ====================================================================== monitoring & cost
public sealed record AgentMetrics(long AgentId, string AgentCode, int Days, int Runs, int Completed, int Failed, int Escalated, decimal? TaskCompletionRate,
    decimal? ToolSuccessRate, decimal? ExceptionRate, decimal? HumanInterventionRate, decimal? HallucinationRate, decimal? Accuracy, int FeedbackCount,
    decimal? CostPerTask, int? AvgProcessingMs, long TokensIn, long TokensOut, decimal Cost, decimal? AutomationRate);

public sealed record CommandCenterOverview(bool KillSwitch, string? KillSwitchReason, DateTime? KillSwitchAt, string? KillSwitchByName, bool GlobalKillSwitch,
    int ActiveAgents, int PausedAgents, int RunningRuns, int QueuedRuns, int WaitingApproval, int Failed24h, int Succeeded24h, int PendingEvents,
    decimal? AutomationRate30d, decimal CostMonth, long TokensMonth, decimal? TenantCostLimit, IReadOnlyList<AgentListItem> Agents,
    IReadOnlyList<RunListItem> RecentRuns);

public sealed record KillSwitchInput(bool Enabled, string? Reason);

public sealed record CostRow(string Key, string? Label, int Calls, long TokensIn, long TokensOut, decimal Cost, int CacheHits);
public sealed record CostReport(DateOnly From, DateOnly To, string GroupBy, decimal TotalCost, long TotalTokens, IReadOnlyList<CostRow> Rows);

public sealed record SettingRow(bool KillSwitch, string? KillSwitchReason, DateTime? KillSwitchAt, string? KillSwitchByName);

public sealed record PilotInstallResult(IReadOnlyList<string> Agents, string Workflow, IReadOnlyList<long> SuiteIds, int EvalCases, string Note);

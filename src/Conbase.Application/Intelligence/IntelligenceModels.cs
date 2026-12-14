using Conbase.Application.Abstractions;
using Conbase.Application.Construction;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Intelligence;

// ====================================================================== vocabulary
public static class RiskBands
{
    public const string Ok = "OK", Watch = "WATCH", High = "HIGH", Critical = "CRITICAL", Insufficient = "INSUFFICIENT";
    // overall project level
    public const string Low = "LOW", Unknown = "UNKNOWN";
    public static readonly string[] Overall = [Low, Watch, High, Critical, Unknown];

    public static int ScoreOf(string band) => band switch { Ok => 10, Watch => 40, High => 70, Critical => 90, _ => 0 };
    public static int Rank(string band) => band switch { Ok => 1, Watch => 2, High => 3, Critical => 4, _ => 0 };
}

/// <summary>What a number is (spec XIII): never present a forecast as a fact.</summary>
public static class DataKinds
{
    public const string Actual = "ACTUAL", Forecast = "FORECAST", Inferred = "INFERRED", Confirmed = "CONFIRMED", Plan = "PLAN";
}

public static class RiskDomains
{
    public const string Schedule = "SCHEDULE", Cost = "COST", Cash = "CASH", Contract = "CONTRACT", Field = "FIELD", Client = "CLIENT";
    public static readonly string[] All = [Schedule, Cost, Cash, Contract, Field, Client];

    /// <summary>The module permission a reader needs (on the project, within its scope) to see factors of a domain.</summary>
    public static string Permission(string domain) => domain switch
    {
        Cost => Permissions.Finance.ProfitView,
        Cash => Permissions.Finance.CashflowView,
        Contract => Permissions.Contract.View,
        Client => Permissions.ClientPortal.View,
        _ => Permissions.Project.View,
    };

    public static string Label(string domain) => domain switch
    {
        Schedule => "Tiến độ", Cost => "Chi phí & lợi nhuận", Cash => "Dòng tiền", Contract => "Hợp đồng", Field => "Hiện trường", Client => "Chủ đầu tư",
        _ => domain,
    };
}

// ====================================================================== signals (gathered from the owning modules, never copied)
public sealed record RiskProject(long Id, long TenantId, long CompanyId, string ProjectCode, string ProjectName, string Status, DateOnly? StartDate,
    DateOnly? PlannedEndDate, decimal ProgressPercent, decimal? ContractValue, long? ProjectManagerUserId, string CurrencyCode);

public sealed record CostSignals(decimal? RevenueAtCompletion, decimal CurrentBudget, decimal EstimateAtCompletion, decimal? ProjectedProfit, decimal? MarginPct,
    decimal? BudgetedMarginPct, int OpenAnomalies, int HighAnomalies, IReadOnlyList<MarginPoint> Trend, IReadOnlyList<string> Warnings, DateTime AsOf);
public sealed record MarginPoint(DateOnly Date, decimal? MarginPct);

public sealed record CashSignals(decimal Received, decimal Paid, decimal? Position, decimal ReceivablesOpen, decimal ReceivablesOverdue, decimal PayablesOverdue,
    DateTime AsOf);

public sealed record ContractSignals(int Contracts, int OverdueObligations, int ObligationsDueSoon, int NoticesOverdue, int NoticesDueSoon, DateOnly? NextNoticeDue,
    int OpenImpactEvents, int ImpactEventsWithoutClaim, int OpenClaims, DateTime AsOf);

public sealed record ClientSignals(bool PortalEnabled, int Pending, int Overdue, int NeedsInfo, int MaxDaysOverdue, DateTime AsOf);

public sealed record ProjectSignals(RiskProject Project, DateOnly Today, DateTime Now, IReadOnlyList<WbsItemDto>? Wbs, CostSignals? Cost, CashSignals? Cash,
    ContractSignals? Contract, FieldSummary? Field, ClientSignals? Client, IReadOnlyDictionary<string, string> Errors);

// ====================================================================== assessment
public sealed record RiskSource(string Label, string? Route);

public sealed record RiskFactor(string Code, string Domain, string Title, string Level, int Score, string? Value, string? Threshold, string Explanation,
    string DataKind, DateTime AsOf, RiskSource Source, IReadOnlyList<string> Missing);

public sealed record RiskAssessment(long ProjectId, DateTime ComputedAt, int OverallScore, string OverallLevel, int Assessed, int Insufficient,
    IReadOnlyList<RiskFactor> Factors);

public sealed record RecommendationDraft(string RuleCode, string Fingerprint, string Severity, string Title, string Explanation, string ActionText, string? ActionRoute,
    IReadOnlyList<string> Domains, IReadOnlyList<RecommendationEvidence> Evidence);
public sealed record RecommendationEvidence(string FactorCode, string Domain, string Title, string Level, string? Value, string DataKind, DateTime AsOf,
    string SourceLabel, string? Route);

// ====================================================================== DTOs
public sealed record VisibleAssessment(long ProjectId, string ProjectCode, string ProjectName, string ProjectStatus, DateTime? ComputedAt, DateOnly? SnapshotDate,
    string? Source, int OverallScore, string OverallLevel, int Assessed, int Insufficient, IReadOnlyList<RiskFactor> Factors, IReadOnlyList<string> HiddenDomains,
    bool Stale);

public sealed record RecommendationDto(long Id, long ProjectId, string ProjectCode, string ProjectName, string RuleCode, string Severity, string Title,
    string Explanation, string ActionText, string? ActionRoute, IReadOnlyList<string> Domains, IReadOnlyList<RecommendationEvidence> Evidence, string Status,
    DateTime FirstDetectedAt, DateTime LastDetectedAt, DateTime? DecidedAt, string? DecidedByName, string? DecisionNote, DateTime? ResolvedAt, string RowVersion);
public sealed record RecommendationDecisionInput(string Status, string? Note, string? RowVersion);
public sealed class RecommendationQuery : ListQuery
{
    public long? ProjectId { get; set; }
    public string? Severity { get; set; }
}

public sealed record Project360Section(string Domain, string Title, bool Visible, string? HiddenReason, string? Level, IReadOnlyList<Project360Fact> Facts,
    string? Route);
public sealed record Project360Fact(string Label, string? Value, string DataKind, DateTime? AsOf, string SourceLabel, string? Note);

/// <summary>The orchestrated answer for one project: every section comes from the module that owns the data, with its kind and time.</summary>
public sealed record Project360Dto(long ProjectId, string ProjectCode, string ProjectName, string ProjectStatus, decimal ProgressPercent, DateTime AsOf,
    VisibleAssessment Risk, IReadOnlyList<Project360Section> Sections, IReadOnlyList<RecommendationDto> Recommendations, IReadOnlyList<string> Summary,
    IReadOnlyList<RiskTrendPoint> Trend);
public sealed record RiskTrendPoint(DateOnly Date, int Score, string Level);

public sealed record PortfolioRiskItem(long ProjectId, string ProjectCode, string ProjectName, string ProjectStatus, decimal ProgressPercent, string? ManagerName,
    bool IsMine, DateOnly? SnapshotDate, int OverallScore, string OverallLevel, IReadOnlyList<string> TopIssues, int Insufficient, int OpenRecommendations);
public sealed record PortfolioRiskDto(DateTime AsOf, int Projects, IReadOnlyList<LevelCount> ByLevel, IReadOnlyList<PortfolioRiskItem> Items, int NotAssessed);
public sealed record LevelCount(string Level, int Count);
public sealed class PortfolioQuery
{
    public bool Mine { get; set; }
    public string? Level { get; set; }
    public string? Search { get; set; }
}

// ---- CEO 360
public sealed record CeoSection(string Key, string Title, bool Visible, string? HiddenReason, string? DataKind, DateTime? AsOf, string? Route);
public sealed record CeoPortfolio(int Projects, int Active, int Planning, int Completed, decimal ContractValue, decimal AvgProgress, int Delayed);
public sealed record CeoProfitProject(long ProjectId, string ProjectCode, string ProjectName, decimal? MarginPct, decimal? BudgetedMarginPct, decimal? MarginChange30d,
    decimal? ProjectedProfit, DateOnly? SnapshotDate);
public sealed record CeoProfit(decimal RevenueAtCompletion, decimal ProjectedProfit, decimal? MarginPct, int ProjectsWithForecast, int ProjectsWithoutForecast,
    int NegativeMargin, IReadOnlyList<CeoProfitProject> Erosion, IReadOnlyList<CeoProfitProject> Weakest);
public sealed record CeoCash(decimal? CashOnHand, decimal? CashAvailable, decimal MinimumCash, DateOnly? FirstShortfallDate, decimal? FundingGap30, decimal? FundingGap90,
    decimal ReceivablesOverdue, decimal PayablesOverdue, int NegativeProjects, IReadOnlyList<string> Alerts, IReadOnlyList<string> DataGaps);
public sealed record CeoPerformance(int Assessed, int Behind, decimal? AvgScheduleGapPts, IReadOnlyList<PortfolioRiskItem> Behindmost);
public sealed record Ceo360Dto(DateTime AsOf, string CurrencyCode, IReadOnlyList<CeoSection> Sections, CeoPortfolio? Portfolio, CeoProfit? Profit, CeoCash? Cash,
    PortfolioRiskDto? Risk, CeoPerformance? Performance, IReadOnlyList<RecommendationDto> Recommendations);

// ---- global command
public sealed record CommandInput(string Text, long? ProjectId);
public sealed record CommandCandidate(long ProjectId, string ProjectCode, string ProjectName);
public sealed record CommandAnswerLine(string Text, string DataKind, DateTime? AsOf, string SourceLabel, string? Route);
public sealed record CommandResult(string Intent, string IntentLabel, string Outcome, string Message, long? ProjectId, string? ProjectCode, string? Route,
    IReadOnlyList<CommandAnswerLine> Lines, IReadOnlyList<CommandCandidate> Candidates, IReadOnlyList<string> Suggestions);
public sealed record CommandLogItem(long Id, string CommandText, string Intent, long? ProjectId, string? ProjectCode, string? Route, string Outcome, DateTime CreatedAt);

// ---- refresh queue admin
public sealed record RiskRefreshItem(long Id, long ProjectId, string ProjectCode, string Reason, long? LastEventId, int EventCount, string? CorrelationId,
    DateTime RequestedAt, string Status, int Attempts, DateTime? NextAttemptAt, string? LastError);
public sealed record RiskQueueDto(int Pending, int DeadLetter, long? Checkpoint, IReadOnlyList<RiskRefreshItem> Items);
public sealed record RiskRunResult(int EventsRead, int Queued, int Processed, int Failed, int DeadLettered);

// ====================================================================== repository
public sealed record RefreshDue(long Id, long TenantId, long CompanyId, long ProjectId, string Reason, string? CorrelationId, int Attempts);
public sealed record EventTouch(long EventId, long TenantId, long? CompanyId, long ProjectId, string EventType, string? CorrelationId);
public sealed record SnapshotRow(long ProjectId, DateOnly SnapshotDate, DateTime ComputedAt, string Source, int OverallScore, string OverallLevel, int AssessedFactors,
    int InsufficientFactors, string FactorsJson);
public sealed record PortfolioRow(long ProjectId, string ProjectCode, string ProjectName, string Status, decimal ProgressPercent, string? ManagerName,
    long? ProjectManagerUserId, DateOnly? SnapshotDate, string? FactorsJson, int OpenRecommendations);
public sealed record RecommendationRow(long Id, long TenantId, long CompanyId, long ProjectId, string ProjectCode, string ProjectName, string RuleCode,
    string Fingerprint, string Severity, string Title, string Explanation, string ActionText, string? ActionRoute, string Domains, string EvidenceJson, string Status,
    DateTime FirstDetectedAt, DateTime LastDetectedAt, DateTime? DecidedAt, string? DecidedByName, string? DecisionNote, DateTime? ResolvedAt, string RowVersion);
public sealed record CeoPortfolioRow(int Projects, int Active, int Planning, int Completed, decimal ContractValue, decimal AvgProgress, int Delayed);
public sealed record ProfitSnapshotLite(long ProjectId, string ProjectCode, string ProjectName, DateOnly SnapshotDate, decimal? RevenueAtCompletion,
    decimal? ProjectedProfit, decimal? MarginPct, decimal? BudgetedMarginPct, decimal? MarginPct30dAgo);

public interface IIntelligenceRepository
{
    // signals
    Task<RiskProject?> ProjectAsync(long tenantId, long companyId, long projectId);
    Task<ContractSignals> ContractSignalsAsync(long projectId, DateOnly today, DateTime now);
    Task<ClientSignals> ClientSignalsAsync(long projectId, DateOnly today, DateTime now);
    Task<IReadOnlyList<RiskProject>> ActiveProjectsAsync(long? tenantId, long? companyId);
    Task<IReadOnlyList<(long TenantId, long CompanyId)>> ActiveCompaniesAsync();

    // scope
    Task<HashSet<long>> ProjectIdsInScopeAsync(long tenantId, long companyId, ProjectScope scope, long userId, IReadOnlyCollection<long>? among = null);

    // snapshots
    Task UpsertSnapshotAsync(long tenantId, long companyId, long projectId, DateOnly date, string source, RiskAssessment a, string factorsJson, string? correlationId);
    Task<SnapshotRow?> LatestSnapshotAsync(long projectId);
    Task<IReadOnlyList<SnapshotRow>> SnapshotsAsync(long projectId, int take);
    Task<IReadOnlyList<PortfolioRow>> PortfolioAsync(long tenantId, long companyId, IReadOnlyCollection<long> projectIds);

    // refresh queue (event consumer)
    Task<long> CheckpointAsync(string consumer);
    Task<IReadOnlyList<EventTouch>> EventsAfterAsync(long afterId, IReadOnlyCollection<string> eventTypes, DateTime occurredBefore, int take);
    Task<long> MaxEventIdAsync();
    Task SaveCheckpointAsync(string consumer, long lastEventId, DateTime now);
    Task EnqueueAsync(long tenantId, long companyId, long projectId, string reason, long? eventId, string? correlationId, DateTime now);
    Task<IReadOnlyList<RefreshDue>> DueRefreshesAsync(DateTime now, int take);
    Task CompleteRefreshAsync(long id);
    Task FailRefreshAsync(long id, string error, DateTime? nextAttemptAt, bool deadLetter, DateTime now);
    Task<RiskQueueDto> QueueAsync(long tenantId, long companyId, IReadOnlyCollection<long> projectIds);
    Task<bool> RequeueDeadLetterAsync(long tenantId, long companyId, long id, DateTime now);

    // recommendations
    Task<(long Id, bool Created)> UpsertRecommendationAsync(long tenantId, long companyId, long projectId, RecommendationDraft d, string evidenceJson, DateTime now);
    Task<int> ResolveMissingRecommendationsAsync(long projectId, IReadOnlyCollection<string> fingerprints, DateTime now);
    Task<PagedResult<RecommendationRow>> RecommendationsAsync(long tenantId, long companyId, IReadOnlyCollection<long> projectIds, RecommendationQuery q);
    Task<RecommendationRow?> RecommendationAsync(long tenantId, long companyId, long id);
    Task<bool> DecideRecommendationAsync(long id, string from, string to, string? note, long userId, DateTime now, byte[]? rowVersion);

    // CEO
    Task<CeoPortfolioRow> CeoPortfolioAsync(long tenantId, long companyId, IReadOnlyCollection<long> projectIds, DateOnly today);
    Task<IReadOnlyList<ProfitSnapshotLite>> LatestProfitSnapshotsAsync(long tenantId, long companyId, IReadOnlyCollection<long> projectIds, DateOnly today);

    // command
    Task<IReadOnlyList<CommandCandidate>> ProjectCandidatesAsync(long tenantId, long companyId, IReadOnlyCollection<long> projectIds);
    Task<long> InsertCommandAsync(long tenantId, long companyId, long userId, string text, string intent, long? projectId, string? route, string outcome);
    Task<IReadOnlyList<CommandLogItem>> CommandHistoryAsync(long tenantId, long userId, int take);
}

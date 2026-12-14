using Conbase.Shared;

namespace Conbase.Application.ClientPortal;

/// <summary>S8 catalogue values. The client portal reads only what the contractor published (publications, reports, decisions it asked for)
/// and the live sections the project's portal setting turns on (confirmed progress, milestones, investor acceptances, revenue-side finance).</summary>
public static class ClientPortalValues
{
    public const string UserType = "CLIENT";
    public const string Viewer = "VIEWER", Reviewer = "REVIEWER", Approver = "APPROVER";
    public static readonly IReadOnlyDictionary<string, string> Roles = new Dictionary<string, string>
    {
        [Viewer] = "Xem", [Reviewer] = "Xem + góp ý, gửi tài liệu", [Approver] = "Xem + góp ý + phê duyệt",
    };

    public const string Document = "DOCUMENT", Photo = "PHOTO", FieldIssue = "FIELD_ISSUE", BimModel = "BIM_MODEL";
    public static readonly string[] ItemTypes = [Document, Photo, FieldIssue, BimModel];

    /// <summary>Document categories of the document portal (design, drawings, acceptance, minutes, quality, payment, handover).</summary>
    public static readonly IReadOnlyDictionary<string, string> DocumentCategories = new Dictionary<string, string>
    {
        ["DESIGN"] = "Hồ sơ thiết kế", ["DRAWING"] = "Bản vẽ", ["ACCEPTANCE"] = "Hồ sơ nghiệm thu", ["MINUTES"] = "Biên bản",
        ["QUALITY"] = "Hồ sơ chất lượng", ["PAYMENT"] = "Hồ sơ thanh toán", ["HANDOVER"] = "Tài liệu bàn giao", ["OTHER"] = "Khác",
    };

    public static readonly IReadOnlyDictionary<string, string> RequestTypes = new Dictionary<string, string>
    {
        ["DESIGN"] = "Phê duyệt thiết kế", ["SUBMITTAL"] = "Phê duyệt vật liệu / mẫu", ["ACCEPTANCE"] = "Hồ sơ nghiệm thu", ["PAYMENT"] = "Hồ sơ thanh toán",
        ["MILESTONE"] = "Xác nhận mốc", ["HANDOVER"] = "Hồ sơ bàn giao", ["OTHER"] = "Khác",
    };

    public const string Pending = "PENDING", Approved = "APPROVED", Rejected = "REJECTED", NeedsInfo = "NEEDS_INFO", Cancelled = "CANCELLED";
    public const string Approve = "APPROVE", Reject = "REJECT", RequestInfo = "REQUEST_INFO";

    public static readonly IReadOnlyDictionary<string, string> ThreadKinds = new Dictionary<string, string>
    {
        ["COMMENT"] = "Bình luận", ["CLARIFICATION"] = "Yêu cầu làm rõ", ["FEEDBACK"] = "Phản hồi",
    };
    public static readonly string[] ThreadTargets = ["PROJECT", "PUBLICATION", "REPORT", "APPROVAL", "MILESTONE", "WBS"];

    public const string Client = "CLIENT", Contractor = "CONTRACTOR";

    /// <summary>A WBS item is "delayed" when its confirmed progress trails the plan by more than this many percentage points.</summary>
    public const decimal DelayTolerancePoints = 5m;

    public const string Disclaimer = "Thông tin do nhà thầu công bố. Tiến độ thực tế chỉ tính khối lượng đã được nhà thầu xác nhận; tiến độ kế hoạch nội suy " +
        "tuyến tính theo ngày bắt đầu/kết thúc kế hoạch và trọng số hạng mục.";
}

// ------------------------------------------------------------------ identity / access
public sealed record ClientIdentity(long UserId, long TenantId, long PartnerId, string PartnerName, string FullName, string UserName);

/// <summary>One project the client account may open, with the portal setting of that project.</summary>
public sealed record ClientAccess(long AccessId, long ProjectId, long CompanyId, string ProjectCode, string ProjectName, string? Location, string ProjectStatus,
    DateOnly? StartDate, DateOnly? PlannedEndDate, DateOnly? ActualEndDate, string AccessRole, bool CanViewFinance, bool ShowProgress, bool ShowMilestones,
    bool ShowAcceptances, bool ShowFinance, string? WelcomeNote)
{
    public bool CanComment => AccessRole is ClientPortalValues.Reviewer or ClientPortalValues.Approver;
    public bool CanApprove => AccessRole == ClientPortalValues.Approver;
    public bool FinanceVisible => ShowFinance && CanViewFinance;
}

// ------------------------------------------------------------------ read model rows (explicit columns only – no cost, budget, margin, supplier data)
public sealed record PortalProjectRow(long Id, long CompanyId, string ProjectCode, string ProjectName, string? Location, string Status, DateOnly? StartDate,
    DateOnly? PlannedEndDate, DateOnly? ActualEndDate, long? InvestorPartnerId, string? InvestorName, decimal ProgressPercent);

public sealed record WbsPlanRow(long Id, long? ParentId, string WbsCode, string WbsName, short Level, int SortOrder, DateOnly? PlannedStart, DateOnly? PlannedEnd,
    DateOnly? ActualStart, DateOnly? ActualEnd, decimal Weight, decimal ProgressPercent, bool IsMilestone);

public sealed record MilestoneRow(long Id, string MilestoneName, string MilestoneType, DateOnly? PlannedDate, DateOnly? ActualDate, string Status, string? WbsName,
    string? ConfirmationStatus, string? ConfirmationNo, DateTime? ConfirmedAt);

public sealed record AcceptanceRow(long Id, string AcceptanceNo, DateOnly? AcceptanceDate, DateOnly? PeriodFrom, DateOnly? PeriodTo, string Status,
    string? MilestoneName, string? ContractNo, decimal? TotalAmount);

public sealed record ContractRow(long Id, string ContractNo, string ContractName, DateOnly? SignedDate, DateOnly? EffectiveDate, DateOnly? ExpiryDate,
    decimal OriginalValue, decimal ApprovedVariationValue, decimal CurrentValue, string Status);

public sealed record PaymentClaimRow(long Id, string ClaimNo, string? ContractNo, int PeriodNo, DateOnly ClaimDate, decimal GrossAmount, decimal AdvanceRecovery,
    decimal RetentionAmount, decimal Deductions, decimal VatAmount, decimal? CertifiedAmount, DateOnly? CertifiedDate, decimal NetAmount, string Status,
    decimal Invoiced, decimal Received);

// ------------------------------------------------------------------ client DTOs
public sealed record ClientProjectItem(long ProjectId, string ProjectCode, string ProjectName, string? Location, string Status, DateOnly? StartDate,
    DateOnly? PlannedEndDate, DateOnly? ActualEndDate, string AccessRole, bool CanViewFinance, decimal? ActualPercent, int PendingApprovals, int OpenThreads);

public sealed record ClientMe(long UserId, string FullName, string PartnerName, IReadOnlyList<ClientProjectItem> Projects);

public sealed record Sections(bool Progress, bool Milestones, bool Acceptances, bool Finance, bool CanComment, bool CanApprove, bool CanUpload);

public sealed record ProgressSummary(decimal ActualPercent, decimal? PlannedPercent, decimal? Variance, int DelayedItems, DateOnly AsOf);

public sealed record WbsProgressDto(long Id, long? ParentId, string WbsCode, string WbsName, int Level, DateOnly? PlannedStart, DateOnly? PlannedEnd,
    DateOnly? ActualStart, DateOnly? ActualEnd, decimal ActualPercent, decimal? PlannedPercent, string State, bool IsMilestone);

public sealed record ProgressDto(ProgressSummary Summary, IReadOnlyList<WbsProgressDto> Items, IReadOnlyList<WbsProgressDto> Delayed, string Note);

public sealed record MilestoneDto(long Id, string Name, string Type, DateOnly? PlannedDate, DateOnly? ActualDate, string Status, string? WbsName,
    string? ConfirmationStatus, string? ConfirmationNo, DateTime? ConfirmedAt);

public sealed record AcceptanceDto(long Id, string AcceptanceNo, DateOnly? AcceptanceDate, DateOnly? PeriodFrom, DateOnly? PeriodTo, string Status,
    string? MilestoneName, string? ContractNo, decimal? Amount);

public sealed record FinanceDto(IReadOnlyList<ContractRow> Contracts, IReadOnlyList<PaymentClaimRow> Claims, decimal ContractValue, decimal CertifiedTotal,
    decimal InvoicedTotal, decimal ReceivedTotal, decimal OutstandingTotal);

public sealed record PhotoDto(long PublicationId, string Title, string? Caption, DateTime? TakenAt, string? WbsName, string? Stage, DateTime PublishedAt);

public sealed record IssueDto(long PublicationId, string IssueNo, string Title, string IssueType, string Severity, string Status, string? Location,
    DateTime ObservedAt, DateOnly? DueDate, DateTime? ResolvedAt, string? Note, DateTime PublishedAt);

public sealed record PublishedVersionDto(int VersionNo, string FileName, string ContentType, long FileSize, string? ChangeNote, string? Note, DateTime PublishedAt);

public sealed record ClientDocumentDto(long PublicationId, string DocumentNo, string Title, string Category, string Origin, string? Note, DateTime PublishedAt,
    string? PublishedByName, IReadOnlyList<PublishedVersionDto> Versions);

public sealed record BimPublicationDto(long PublicationId, string Title, string ModelName, string? Discipline, int VersionNo, string FileName, long FileSize,
    string? IfcSchema, int ElementCount, DateTime PublishedAt);

public sealed record ReportListItem(long Id, string ReportNo, string ReportType, DateOnly PeriodFrom, DateOnly PeriodTo, string Title, string Status,
    DateTime? PublishedAt, string? PublishedByName, DateTime CreatedAt, string? CreatedByName);

public sealed record ReportDto(ReportListItem Header, string Summary, string? NextSteps, ReportSnapshot Snapshot);

public sealed record ReportSnapshot(DateOnly AsOf, decimal ActualPercent, decimal? PlannedPercent, IReadOnlyList<WbsProgressDto> TopItems,
    IReadOnlyList<WbsProgressDto> Delayed, IReadOnlyList<MilestoneDto> Milestones, int AcceptancesApproved, int IssuesOpen, int IssuesResolved,
    IReadOnlyList<long> PhotoPublicationIds, int ApprovalsDecided);

public sealed record ThreadListItem(long Id, long ProjectId, string Kind, string Subject, string TargetType, long? TargetId, string? TargetLabel, string Status,
    string CreatedSide, string? CreatedByName, DateTime CreatedAt, DateTime LastMessageAt, int Messages);

public sealed record MessageDto(long Id, string AuthorSide, string? AuthorName, string Body, DateTime CreatedAt);

public sealed record ThreadDto(ThreadListItem Header, IReadOnlyList<MessageDto> Messages);

public sealed record ApprovalListItem(long Id, long ProjectId, string ApprovalNo, string RequestType, string Title, string Status, int Round, DateOnly? DueDate,
    DateTime SubmittedAt, string? SubmittedByName, DateTime? DecidedAt, string? DecidedByName, string? MilestoneName, int Documents);

public sealed record ApprovalItemDto(long PublicationId, string Title, string? DocumentNo, int? VersionNo, string? FileName, int Round);

public sealed record ApprovalHistoryDto(long Id, string Action, int Round, string ActorSide, string? ActorName, string? Comment, bool Reauthenticated, DateTime CreatedAt);

public sealed record ApprovalDto(ApprovalListItem Header, string? Description, string? DecisionComment, long? MilestoneId, IReadOnlyList<ApprovalItemDto> Items,
    IReadOnlyList<ApprovalHistoryDto> History);

public sealed record ActivityDto(long Id, string Side, string? UserName, string Action, string? TargetType, long? TargetId, string? Detail, DateTime CreatedAt);

public sealed record ClientOverview(ClientProjectItem Project, string? InvestorName, string? WelcomeNote, Sections Sections, ProgressSummary? Progress,
    IReadOnlyList<MilestoneDto> UpcomingMilestones, int AcceptancesApproved, int AcceptancesPending, IReadOnlyList<PhotoDto> LatestPhotos,
    IReadOnlyList<IssueDto> OpenIssues, IReadOnlyList<ApprovalListItem> PendingApprovals, FinanceSummary? Finance, ReportListItem? LatestReport,
    int OpenThreads, string Disclaimer);

public sealed record FinanceSummary(decimal ContractValue, decimal CertifiedTotal, decimal ReceivedTotal, decimal OutstandingTotal, string? ContractStatus);

// ------------------------------------------------------------------ client inputs
public sealed record ThreadInput(string? Kind, string? Subject, string? Body, string? TargetType, long? TargetId);
public sealed record MessageInput(string? Body);
public sealed record DecisionInput(string? Action, string? Comment, string? Password);
public sealed record AskInput(string? Question);
/// <summary>Assistant answer: computed only from the same publication-layer data the client's portal pages show (no LLM, no internal tables).</summary>
public sealed record AskResult(string Question, string Intent, string Answer, IReadOnlyList<string> Facts, IReadOnlyList<string> Sources, DateOnly AsOf);

// ------------------------------------------------------------------ contractor-side DTOs / inputs
public sealed record PortalSettingDto(bool IsEnabled, bool ShowProgress, bool ShowMilestones, bool ShowAcceptances, bool ShowFinance, string? WelcomeNote,
    DateTime? UpdatedAt, string? UpdatedByName);

public sealed record AccessDto(long Id, long UserId, string UserName, string FullName, string Email, string AccessRole, bool CanViewFinance, DateOnly? ValidFrom,
    DateOnly? ValidTo, string Status, string UserStatus, DateTime? LastLoginAt, DateTime GrantedAt, string? GrantedByName, DateTime? RevokedAt, string? RevokeReason);

public sealed record ClientUserDto(long Id, string UserName, string FullName, string Email, string Status, DateTime? LastLoginAt, int Projects);

public sealed record PortalAdminDto(long ProjectId, string ProjectCode, string ProjectName, long? InvestorPartnerId, string? InvestorName, PortalSettingDto Setting,
    IReadOnlyList<AccessDto> Accesses, IReadOnlyList<ClientUserDto> OrganizationUsers, int Publications, int PendingApprovals, int OpenThreads);

public sealed record SettingInput(bool IsEnabled, bool ShowProgress, bool ShowMilestones, bool ShowAcceptances, bool ShowFinance, string? WelcomeNote);
public sealed record CreateClientUserInput(string? UserName, string? FullName, string? Email, string? Phone, string? AccessRole, bool CanViewFinance, DateOnly? ValidTo);
public sealed record ClientUserCreated(long UserId, string UserName, string TemporaryPassword, AccessDto Access);
public sealed record GrantAccessInput(long? UserId, string? AccessRole, bool CanViewFinance, DateOnly? ValidFrom, DateOnly? ValidTo);
public sealed record UpdateAccessInput(string? AccessRole, bool CanViewFinance, DateOnly? ValidFrom, DateOnly? ValidTo);
public sealed record PortalReasonInput(string? Reason);
public sealed record PasswordResetResult(long UserId, string UserName, string TemporaryPassword);

public sealed record PublicationListItem(long Id, string ItemType, string Origin, string Category, string Title, string? Note, string Status, long SourceId,
    string? SourceNo, int? LatestVersionNo, int? SourceCurrentVersion, DateTime PublishedAt, string? PublishedByName, DateTime? WithdrawnAt, string? WithdrawReason);

public sealed record PublishInput(string? ItemType, long? SourceId, string? Category, string? Title, string? Note);
public sealed record PublishVersionInput(string? Note);
public sealed record CandidateDto(long SourceId, string ItemType, string Label, string? Detail, DateTime? Date, int? CurrentVersion);

public sealed class PublicationQuery : ListQuery
{
    public string? ItemType { get; set; }
}

public sealed record ReportInput(string? ReportType, DateOnly? PeriodFrom, DateOnly? PeriodTo, string? Title, string? Summary, string? NextSteps);
public sealed record ApprovalInput(string? RequestType, string? Title, string? Description, long? MilestoneId, DateOnly? DueDate, IReadOnlyList<long>? PublicationIds);
public sealed record ResubmitInput(string? Comment, IReadOnlyList<long>? PublicationIds);

// ------------------------------------------------------------------ repository
public interface IClientPortalRepository
{
    // identity & access
    Task<ClientIdentity?> ClientIdentityAsync(long tenantId, long userId);
    Task<IReadOnlyList<ClientAccess>> ClientAccessesAsync(long tenantId, long userId, long partnerId, DateOnly today);
    Task<IReadOnlyList<(long ProjectId, int PendingApprovals, int OpenThreads)>> ClientCountsAsync(long tenantId, IReadOnlyList<long> projectIds);

    // project read model
    Task<PortalProjectRow?> ProjectAsync(long tenantId, long projectId);
    Task<IReadOnlyList<WbsPlanRow>> WbsAsync(long projectId);
    Task<IReadOnlyList<MilestoneRow>> MilestonesAsync(long projectId);
    Task<IReadOnlyList<AcceptanceRow>> InvestorAcceptancesAsync(long projectId, long investorPartnerId);
    Task<IReadOnlyList<ContractRow>> RevenueContractsAsync(long projectId, long investorPartnerId);
    Task<IReadOnlyList<PaymentClaimRow>> ReceivableClaimsAsync(long projectId, long investorPartnerId);
    Task<(decimal Invoiced, decimal Received, decimal Open)> ReceivableTotalsAsync(long projectId, long investorPartnerId);

    // publications
    Task<IReadOnlyList<PhotoDto>> PublishedPhotosAsync(long projectId, DateOnly? from, DateOnly? to);
    Task<IReadOnlyList<IssueDto>> PublishedIssuesAsync(long projectId);
    Task<IReadOnlyList<ClientDocumentDto>> PublishedDocumentsAsync(long projectId, string? category, string? search);
    Task<ClientDocumentDto?> PublishedDocumentAsync(long projectId, long publicationId);
    Task<IReadOnlyList<BimPublicationDto>> PublishedModelsAsync(long projectId);
    Task<(long DocumentId, string FileName, string ContentType, string StorageKey)?> PublishedFileAsync(long projectId, long publicationId, int? versionNo);
    Task<PagedResult<PublicationListItem>> PublicationsAsync(long projectId, PublicationQuery q);
    Task<PublicationListItem?> PublicationAsync(long projectId, long id);
    Task<(long Id, string Status, string ItemType, long? DocumentId)?> PublicationForUpdateAsync(long projectId, long id);
    Task<IReadOnlyList<CandidateDto>> CandidatesAsync(long tenantId, long projectId, string itemType, string? search);
    Task<(string Title, int? CurrentVersion, long? BimVersionId, bool Exists)> SourceAsync(long tenantId, long projectId, string itemType, long sourceId);
    Task<bool> SourcePublishedAsync(long projectId, string itemType, long sourceId);
    Task<long> InsertPublicationAsync(long tenantId, long companyId, long projectId, string itemType, string origin, long sourceId, long? bimVersionId,
        string category, string title, string? note, long userId);
    Task InsertPublicationVersionAsync(long tenantId, long publicationId, int versionNo, string? note, long userId);
    Task<int?> LatestPublishedVersionAsync(long publicationId);
    Task WithdrawPublicationAsync(long id, string reason, long userId);

    // reports
    Task<IReadOnlyList<ReportListItem>> ReportsAsync(long projectId, bool publishedOnly);
    Task<(ReportListItem Header, string Summary, string? NextSteps, string Snapshot)?> ReportAsync(long projectId, long id);
    Task<long> InsertReportAsync(long tenantId, long companyId, long projectId, string reportNo, ReportInput i, string snapshot, long userId);
    Task UpdateReportAsync(long id, ReportInput i, string snapshot, long userId);
    Task PublishReportAsync(long id, long userId);
    Task WithdrawReportAsync(long id, string reason, long userId);

    // threads
    Task<IReadOnlyList<ThreadListItem>> ThreadsAsync(long projectId, string? status);
    Task<ThreadDto?> ThreadAsync(long projectId, long id);
    Task<bool> TargetExistsAsync(long projectId, string targetType, long targetId, bool clientVisibleOnly);
    Task<long> InsertThreadAsync(long tenantId, long companyId, long projectId, string kind, string subject, string targetType, long? targetId, string side, long userId);
    Task InsertMessageAsync(long tenantId, long threadId, long userId, string side, string body);
    Task SetThreadStatusAsync(long id, string status, long? closedBy);

    // approvals
    Task<IReadOnlyList<ApprovalListItem>> ApprovalsAsync(long projectId, string? status);
    Task<ApprovalDto?> ApprovalAsync(long projectId, long id);
    Task<(long Id, string Status, int Round, string RequestType, long? MilestoneId, string Title)?> ApprovalForUpdateAsync(long projectId, long id);
    Task<long> InsertApprovalAsync(long tenantId, long companyId, long projectId, string approvalNo, ApprovalInput i, string requestType, long userId);
    Task InsertApprovalItemAsync(long tenantId, long approvalId, long publicationId, int? versionNo, int round);
    Task InsertApprovalHistoryAsync(long tenantId, long approvalId, string action, int round, long userId, string side, string? comment, bool reauth, string? ip);
    Task DecideApprovalAsync(long id, string status, long userId, string? comment);
    Task ResubmitApprovalAsync(long id, int round);
    Task CancelApprovalAsync(long id, long userId);
    Task<bool> MilestoneBelongsAsync(long projectId, long milestoneId);
    Task<bool> OpenMilestoneApprovalExistsAsync(long milestoneId);

    // settings & access (contractor side)
    Task<PortalSettingDto?> SettingAsync(long projectId);
    Task UpsertSettingAsync(long tenantId, long companyId, long projectId, SettingInput i, long userId);
    Task<IReadOnlyList<AccessDto>> AccessesAsync(long projectId);
    Task<AccessDto?> AccessAsync(long projectId, long accessId);
    Task<IReadOnlyList<ClientUserDto>> OrganizationUsersAsync(long tenantId, long partnerId);
    Task<(long Id, long? PartnerId, string UserType, string Status, string UserName)?> UserAsync(long tenantId, long userId);
    Task<bool> HasActiveAccessAsync(long projectId, long userId);
    Task<long> InsertAccessAsync(long tenantId, long companyId, long projectId, long userId, long partnerId, string role, bool finance, DateOnly? from, DateOnly? to,
        long grantedBy);
    Task UpdateAccessAsync(long accessId, string role, bool finance, DateOnly? from, DateOnly? to);
    Task RevokeAccessAsync(long accessId, string reason, long userId);
    Task RevokeAllAccessAsync(long tenantId, long userId, string reason, long by);
    Task EnsureUserCompanyAsync(long userId, long companyId);
    Task SetUserStatusAsync(long tenantId, long userId, string status, long by);
    Task<IReadOnlyList<long>> ProjectUserIdsAsync(long projectId, string? role);
    Task<IReadOnlyList<long>> ContractorRecipientsAsync(long projectId);

    // activity
    Task LogAsync(long tenantId, long projectId, long userId, string side, string action, string? targetType, long? targetId, string? detail, string? ip);
    Task<PagedResult<ActivityDto>> ActivityAsync(long projectId, long? userId, ListQuery q);
}

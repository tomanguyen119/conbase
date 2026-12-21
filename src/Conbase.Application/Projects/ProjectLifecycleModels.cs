using Conbase.Shared;

namespace Conbase.Application.Projects;

// ---- D6-03 – vòng đời dự án (thiết kế docs/conbase-audit/06_PROJECT_RESOURCES.md §2, BAD-030) ---------------------------------------------------
// Change Request phạm vi / tiến độ (prj.ChangeRequest, wf PROJECT_CHANGE_REQUEST), baseline có duyệt (prj.WbsBaseline + wf WBS_BASELINE), kế hoạch tuần
// (báo cáo từ prj.ProjectTask), điều kiện đóng dự án theo cài đặt công ty, checklist hồ sơ hoàn công và biên bản bàn giao (V123, V124).

/// <summary>Company settings of the project lifecycle (core.Setting, company row over tenant row). Nothing is pre-set: no row = default.</summary>
public static class ProjectLifecycleSettings
{
    /// <summary>"true": once a project has a current APPROVED baseline, the dates of the WBS items in it change only through an approved Change Request.
    /// Default off (BAD-030 point 4).</summary>
    public const string ScheduleChangeRequired = "project.schedule.changeRequired";
    public const string ClosePrefix = "project.close.";
    public static string CloseKey(string kind) => ClosePrefix + kind;

    /// <summary>
    /// Checks before COMPLETED / CLOSED. The first five are always on (BAD-001, BAD-018 – Core, not configurable: <c>Locked</c>); the others are
    /// switched on by the company (default off – behaviour of companies that configure nothing is unchanged).
    /// </summary>
    public static readonly IReadOnlyList<(string Kind, string Title, bool Locked)> CloseChecks =
    [
        ("acceptances", "Biên bản nghiệm thu chưa duyệt", true),
        ("paymentClaims", "Hồ sơ thanh toán chưa hoàn tất", true),
        ("ncrs", "NCR chưa đóng", true),
        ("finalSettlements", "Quyết toán hợp đồng chưa duyệt", true),
        ("equipment", "Thiết bị đang điều động (chưa thu hồi)", true),
        ("incidents", "Sự cố chưa đóng", false),
        ("costSettlements", "Quyết toán chi phí WBS chưa duyệt", false),
        ("closeout", "Hồ sơ hoàn công chưa đủ", false),
    ];

    public static IReadOnlyList<string> ConfigurableKinds => CloseChecks.Where(c => !c.Locked).Select(c => c.Kind).ToList();
    public static string TitleOf(string kind) => CloseChecks.FirstOrDefault(c => c.Kind == kind).Title ?? kind;
}

public static class LifecycleStatus
{
    // change request and baseline (same three steps; a change request can also be cancelled while it is a draft)
    public const string Draft = "DRAFT";
    public const string Pending = "PENDING";
    public const string Approved = "APPROVED";
    public const string Cancelled = "CANCELLED";

    // closeout checklist items
    public const string NotSubmitted = "NOT_SUBMITTED";
    public const string Submitted = "SUBMITTED";
    public static readonly string[] ItemStatuses = [NotSubmitted, Submitted, Approved];
    public static bool ItemCanMove(string from, string to) => (from, to) switch
    {
        (NotSubmitted, Submitted) or (Submitted, Approved) or (Submitted, NotSubmitted) or (Approved, Submitted) => true,
        _ => false,
    };

    // handover
    public const string Confirmed = "CONFIRMED";
}

/// <summary>A project as the lifecycle services need it (company, status, branch for the workflow, manager for reminders).</summary>
public sealed record LifecycleProject(long Id, long CompanyId, string ProjectCode, string ProjectName, string Status, long? BranchId, long? ProjectManagerUserId);

public sealed record LifecycleWbs(long Id, long? ParentId, string WbsCode, string WbsName, DateOnly? PlannedStart, DateOnly? PlannedEnd, decimal Weight, string Status);

// ---- settings ------------------------------------------------------------------------------------------------------------------------
public sealed record CloseCheckSetting(string Kind, string Title, bool Enabled, bool Locked);
public sealed record ProjectLifecycleSettingsDto(bool ScheduleChangeRequired, IReadOnlyList<CloseCheckSetting> CloseChecks);
public sealed record ProjectLifecycleSettingsInput(bool ScheduleChangeRequired, IReadOnlyDictionary<string, bool>? CloseChecks);

// ---- close check ---------------------------------------------------------------------------------------------------------------------
public sealed record ProjectCloseBlocker(string Kind, string Title, int Count, bool Configurable, IReadOnlyList<ProjectOpenItem> Items);
/// <summary>What would stop COMPLETED / CLOSED now (read only – the system never resolves anything for the user).</summary>
public sealed record ProjectCloseCheck(long ProjectId, string Status, bool CanClose, IReadOnlyList<ProjectCloseBlocker> Blockers);

/// <summary>
/// PROJECT_CLOSE_BLOCKED (422): a check the company switched on (incidents, WBS cost settlements, closeout documents) stops completion / closing.
/// The details list every blocking document of every kind ("id|số|trạng thái"), the always-on kinds included. When only always-on kinds block, the
/// refusal stays PROJECT_HAS_OPEN_ITEMS (BAD-001, unchanged).
/// </summary>
public sealed class ProjectCloseBlockedException(string message, IReadOnlyDictionary<string, string[]> details)
    : AppException("PROJECT_CLOSE_BLOCKED", message, 422, details);

// ---- change requests -----------------------------------------------------------------------------------------------------------------
public sealed record ChangeRequestItemDto(long Id, long WbsItemId, string WbsCode, string WbsName, int SortOrder, DateOnly? OldStart, DateOnly? OldEnd,
    decimal OldWeight, DateOnly? NewStart, DateOnly? NewEnd, decimal? NewWeight, string? Unit, decimal? OldQuantity, decimal? NewQuantity,
    decimal? EstimatedCost, string? Note);

public sealed record ChangeRequestDto(long Id, long ProjectId, string RequestNo, string Title, string? Reason, long? VariationId, string? VariationNo,
    string? VariationStatus, string Status, long? WorkflowInstanceId, DateTime? SubmittedAt, DateTime? ApprovedAt, DateTime CreatedAt, string? CreatedByName,
    int ItemCount, decimal EstimatedCostTotal, string RowVersion)
{
    public IReadOnlyList<ChangeRequestItemDto> Items { get; init; } = [];
}

public sealed record ChangeRequestItemInput(long WbsItemId, DateOnly? NewStart, DateOnly? NewEnd, decimal? NewWeight, string? Unit, decimal? OldQuantity,
    decimal? NewQuantity, decimal? EstimatedCost, string? Note);
public sealed record ChangeRequestInput(string Title, string? Reason, long? VariationId, IReadOnlyList<ChangeRequestItemInput>? Items, string? RowVersion = null);
public sealed record RowVersionInput(string? RowVersion);

/// <summary>A cleaned item ready to store: old values read from the live WBS.</summary>
public sealed record ChangeRequestItemRow(long WbsItemId, int SortOrder, DateOnly? OldStart, DateOnly? OldEnd, decimal OldWeight, DateOnly? NewStart,
    DateOnly? NewEnd, decimal? NewWeight, string? Unit, decimal? OldQuantity, decimal? NewQuantity, decimal? EstimatedCost, string? Note);

// ---- baselines -----------------------------------------------------------------------------------------------------------------------
public sealed record BaselineHead(long Id, long ProjectId, int BaselineNo, string BaselineName, string Status, bool IsCurrent, long? WorkflowInstanceId);
/// <summary>A WBS item: its dates in the current approved baseline against the live plan and the actual dates. Slip = days later than the baseline.</summary>
public sealed record ScheduleVarianceLine(long WbsItemId, string WbsCode, string WbsName, DateOnly? BaselineStart, DateOnly? BaselineEnd, DateOnly? PlannedStart,
    DateOnly? PlannedEnd, DateOnly? ActualStart, DateOnly? ActualEnd, decimal ProgressPercent, int? StartSlipDays, int? FinishSlipDays, bool Late);
public sealed record ScheduleVariance(long ProjectId, Construction.WbsBaselineDto? Baseline, DateOnly Today, int LateCount, IReadOnlyList<ScheduleVarianceLine> Lines);
public sealed record VarianceRow(long WbsItemId, string WbsCode, string WbsName, DateOnly? BaselineStart, DateOnly? BaselineEnd, DateOnly? PlannedStart,
    DateOnly? PlannedEnd, DateOnly? ActualStart, DateOnly? ActualEnd, decimal ProgressPercent, bool InBaseline, bool IsLeaf);

// ---- weekly plan ---------------------------------------------------------------------------------------------------------------------
public sealed record WeeklyPlanTask(long Id, string? TaskNo, string Title, long? WbsItemId, string? WbsCode, long? AssigneeUserId, string? AssigneeName,
    DateOnly? StartDate, DateOnly? DueDate, string Status, string StatusCode, string? StatusName, decimal ProgressPercent, bool IsMilestone, bool Overdue);
public sealed record WeeklyPlan(long ProjectId, DateOnly WeekStart, DateOnly WeekEnd, int Total, int Done, int Overdue, IReadOnlyList<WeeklyPlanTask> Tasks);

// ---- closeout checklists -------------------------------------------------------------------------------------------------------------
public sealed record CloseoutItemDto(long Id, long ChecklistId, string ItemName, string? Description, bool IsRequired, int SortOrder, long? WbsItemId,
    string? WbsCode, long? DocumentId, string? DocumentNo, string? DocumentTitle, string Status, string? StatusNote, DateTime? SubmittedAt, DateTime? ApprovedAt,
    string RowVersion);
public sealed record CloseoutChecklistDto(long Id, long? ProjectId, long? SourceChecklistId, string ChecklistName, string? Description, DateTime CreatedAt,
    string? CreatedByName, string RowVersion)
{
    public IReadOnlyList<CloseoutItemDto> Items { get; init; } = [];
    public int RequiredCount => Items.Count(i => i.IsRequired);
    public int ApprovedRequiredCount => Items.Count(i => i.IsRequired && i.Status == LifecycleStatus.Approved);
}
public sealed record CloseoutTemplateItemInput(string ItemName, string? Description, bool IsRequired, int? SortOrder);
public sealed record CloseoutTemplateInput(string ChecklistName, string? Description, IReadOnlyList<CloseoutTemplateItemInput>? Items);
/// <summary>A project checklist: from a company template (its items are copied) or empty with a name.</summary>
public sealed record CloseoutChecklistInput(long? TemplateId, string? ChecklistName, string? Description);
public sealed record CloseoutItemInput(string ItemName, string? Description, bool IsRequired, int? SortOrder, long? WbsItemId, string? RowVersion = null);
public sealed record CloseoutItemStatusInput(string Status, long? DocumentId, string? Note, string? RowVersion);
public sealed record CloseoutDocument(long Id, long CompanyId, long? ProjectId, string Category, string DocumentNo, string Title);

// ---- handover ------------------------------------------------------------------------------------------------------------------------
public sealed record HandoverDto(long Id, long ProjectId, string HandoverNo, string Title, long? WbsItemId, string? WbsCode, string? WbsName, DateOnly HandoverDate,
    string ReceiverName, long? ReceiverPartnerId, string? ReceiverPartnerName, int? WarrantyMonths, DateOnly? WarrantyEndDate, long? MilestoneId,
    string? MilestoneName, string? MilestoneStatus, long? PortalApprovalId, string? PortalApprovalNo, string? PortalApprovalStatus, string Status,
    string? Note, DateTime? ConfirmedAt, DateOnly? WarrantyRemindedOn, DateTime CreatedAt, string? CreatedByName, string RowVersion);
public sealed record WarrantyGuaranteeDto(long Id, long ContractId, string ContractNo, string Direction, string GuaranteeNo, string IssuingBank, decimal Amount,
    DateOnly ExpiryDate, string Status);
public sealed record HandoverDetail(HandoverDto Handover, IReadOnlyList<WarrantyGuaranteeDto> WarrantyGuarantees, bool WarrantyEnded);
public sealed record HandoverInput(string Title, long? WbsItemId, DateOnly HandoverDate, string ReceiverName, long? ReceiverPartnerId, int? WarrantyMonths,
    long? MilestoneId, long? PortalApprovalId, string? Note, string? RowVersion = null);
public sealed record HandoverLink(long ProjectId, string Kind, string Status, string Label);
public sealed record WarrantyDueRow(long Id, long TenantId, long ProjectId, string ProjectCode, string HandoverNo, string Title, DateOnly WarrantyEndDate,
    long? ProjectManagerUserId, long? CreatedBy);

public interface IProjectLifecycleRepository
{
    Task<LifecycleProject?> ProjectAsync(long tenantId, long projectId);
    Task<IReadOnlyList<LifecycleWbs>> WbsAsync(long projectId);

    // close checks (company-configured kinds; the always-on kinds stay in IProjectRepository.OpenItemsAsync)
    Task<IReadOnlyList<(string Kind, int Count)>> ConfiguredOpenCountsAsync(long projectId, IReadOnlyCollection<string> kinds);
    Task<IReadOnlyList<ProjectOpenItem>> ConfiguredOpenItemsAsync(long projectId, IReadOnlyCollection<string> kinds);

    // change requests
    Task<IReadOnlyList<ChangeRequestDto>> ChangeRequestsAsync(long projectId);
    Task<ChangeRequestDto?> ChangeRequestAsync(long tenantId, long id);
    Task<IReadOnlyList<ChangeRequestItemDto>> ChangeRequestItemsAsync(long changeRequestId);
    Task<(long ProjectId, string VariationNo, string Status)?> VariationAsync(long tenantId, long id);
    Task<long> InsertChangeRequestAsync(long tenantId, long companyId, long projectId, string requestNo, string title, string? reason, long? variationId, long userId);
    Task<bool> UpdateChangeRequestAsync(long id, string title, string? reason, long? variationId, byte[] rowVersion, long userId);
    Task ReplaceChangeRequestItemsAsync(long id, IReadOnlyList<ChangeRequestItemRow> items);
    /// <summary>DRAFT → PENDING with the workflow instance (rowversion checked).</summary>
    Task<bool> SubmitChangeRequestAsync(long id, byte[] rowVersion, long workflowInstanceId, long userId);
    Task<bool> CancelChangeRequestAsync(long id, byte[] rowVersion, long userId);
    /// <summary>Moves the request only while it is in <paramref name="from"/>; APPROVED stamps ApprovedAt.</summary>
    Task<bool> SetChangeRequestStatusAsync(long id, string from, string to, long userId);
    /// <summary>WBS items already in another PENDING request of the project (read with an update lock).</summary>
    Task<IReadOnlyList<(long WbsItemId, string RequestNo)>> PendingWbsItemsAsync(long projectId, long excludeId);
    Task ApplyToWbsAsync(long wbsItemId, DateOnly? start, DateOnly? end, decimal weight, long userId);

    // baselines
    Task<BaselineHead?> BaselineAsync(long tenantId, long id);
    Task<bool> SubmitBaselineAsync(long id, long workflowInstanceId, long userId);
    Task<bool> SetBaselineStatusAsync(long id, string from, string to, long userId);
    /// <summary>PENDING → APPROVED and current; the previous current baseline of the project stops being current.</summary>
    Task<bool> ApproveBaselineAsync(long projectId, long id, long userId);
    Task<Construction.WbsBaselineDto?> CurrentBaselineAsync(long projectId);
    Task<IReadOnlyList<VarianceRow>> VarianceRowsAsync(long projectId, long baselineId);

    // weekly plan
    Task<IReadOnlyList<WeeklyPlanTask>> WeeklyTasksAsync(long tenantId, long projectId, DateOnly from, DateOnly to, DateOnly today);

    // closeout
    Task<IReadOnlyList<CloseoutChecklistDto>> TemplatesAsync(long tenantId, long companyId);
    Task<IReadOnlyList<CloseoutChecklistDto>> ProjectChecklistsAsync(long projectId);
    Task<CloseoutChecklistDto?> ChecklistAsync(long tenantId, long id);
    Task<long?> ChecklistCompanyAsync(long id);
    Task<IReadOnlyList<CloseoutItemDto>> ChecklistItemsAsync(IReadOnlyCollection<long> checklistIds);
    Task<CloseoutItemDto?> ChecklistItemAsync(long checklistId, long itemId);
    Task<long> InsertChecklistAsync(long tenantId, long companyId, long? projectId, long? sourceId, string name, string? description, long userId);
    Task<bool> UpdateChecklistAsync(long id, string name, string? description, byte[] rowVersion, long userId);
    Task SoftDeleteChecklistAsync(long id, long userId);
    Task<long> InsertChecklistItemAsync(long checklistId, CloseoutItemInput i, int sortOrder, long userId);
    Task SoftDeleteChecklistItemsAsync(long checklistId, long userId);
    Task CopyChecklistItemsAsync(long fromChecklistId, long toChecklistId, long userId);
    Task<bool> UpdateChecklistItemAsync(long itemId, CloseoutItemInput i, int sortOrder, byte[] rowVersion, long userId);
    Task<bool> SetChecklistItemStatusAsync(long itemId, string from, string to, long? documentId, string? note, byte[] rowVersion, long userId);
    Task<bool> DeleteChecklistItemAsync(long itemId, byte[] rowVersion, long userId);
    Task<CloseoutDocument?> DocumentAsync(long tenantId, long id);

    // handover
    Task<IReadOnlyList<HandoverDto>> HandoversAsync(long projectId);
    Task<HandoverDto?> HandoverAsync(long tenantId, long id);
    Task<HandoverLink?> MilestoneAsync(long tenantId, long id);
    Task<HandoverLink?> PortalApprovalAsync(long tenantId, long id);
    Task<bool> PartnerExistsAsync(long tenantId, long id);
    Task<long> InsertHandoverAsync(long tenantId, long companyId, long projectId, string no, HandoverInput i, DateOnly? warrantyEnd, long userId);
    Task<bool> UpdateHandoverAsync(long id, HandoverInput i, DateOnly? warrantyEnd, byte[] rowVersion, long userId);
    Task<bool> SetHandoverStatusAsync(long id, string from, string to, byte[] rowVersion, long userId);
    Task<IReadOnlyList<WarrantyGuaranteeDto>> WarrantyGuaranteesAsync(long projectId);
    Task<IReadOnlyList<WarrantyDueRow>> DueWarrantyHandoversAsync(long tenantId, long companyId, DateOnly today);
    Task MarkWarrantyRemindedAsync(long id, DateOnly today);
}

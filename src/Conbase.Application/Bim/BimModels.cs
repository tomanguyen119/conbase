using Conbase.Application.Abstractions;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Bim;

// ====================================================================== S5 – Project Digital Twin: values, shapes, repository contracts

public static class BimValues
{
    /// <summary>Largest IFC file accepted by the upload endpoint (streamed to the file store; parsed only by the background job).</summary>
    public const long MaxUploadBytes = 2L * 1024 * 1024 * 1024;
    public static readonly string[] Extensions = [".ifc"];

    public static readonly IReadOnlyDictionary<string, string> Disciplines = new Dictionary<string, string>
    {
        ["ARCHITECTURE"] = "Kiến trúc", ["STRUCTURE"] = "Kết cấu", ["MEP"] = "Cơ điện (MEP)", ["CIVIL"] = "Hạ tầng", ["COORDINATION"] = "Mô hình tổng hợp",
        ["OTHER"] = "Khác",
    };

    public const string Pending = "PENDING", Processing = "PROCESSING", Ready = "READY", Failed = "FAILED";
    public const string Queued = "QUEUED", Running = "RUNNING", Succeeded = "SUCCEEDED";
    public const string Active = "ACTIVE", Orphaned = "ORPHANED", Removed = "REMOVED";

    /// <summary>ERP records an element can be linked to, with the permission needed to SEE the linked record's details.</summary>
    public static readonly IReadOnlyDictionary<string, (string Label, string ViewPermission)> Targets = new Dictionary<string, (string, string)>
    {
        ["WBS"] = ("Hạng mục WBS / công việc tiến độ", Permissions.Project.View),
        ["BOQ_ITEM"] = ("Dòng BOQ", Permissions.Estimate.BoqView),
        ["COST_CODE"] = ("Mã chi phí", Permissions.Project.View),
        ["MATERIAL"] = ("Vật tư", Permissions.Material.View),
        ["PO"] = ("Đơn mua hàng", Permissions.Purchase.OrderView),
        ["CONTRACT"] = ("Hợp đồng / thầu phụ", Permissions.Contract.View),
        ["DOCUMENT"] = ("Tài liệu", Permissions.Document.View),
        ["ISSUE"] = ("Vấn đề hiện trường", Permissions.Project.View),
        ["QUALITY"] = ("Kiểm tra chất lượng", Permissions.Project.View),
        ["ACCEPTANCE"] = ("Nghiệm thu", Permissions.Acceptance.View),
        ["VARIATION"] = ("Phát sinh / thay đổi", Permissions.Contract.View),
    };

    /// <summary>4D status of an element at a date – from the schedule and CONFIRMED (verified) field progress only, never from the model geometry.</summary>
    public const string NoSchedule = "NO_SCHEDULE", NotStarted = "NOT_STARTED", PlannedActive = "PLANNED_ACTIVE", InProgress = "IN_PROGRESS",
        Delayed = "DELAYED", Completed = "COMPLETED", Unmapped = "UNMAPPED";
    public static readonly string[] FourDStatuses = [Delayed, InProgress, PlannedActive, NotStarted, Completed, NoSchedule];

    public static readonly string[] GroupBy = ["ELEMENT", "STOREY", "IFC_TYPE", "WBS"];
    public static readonly string[] DependencyTypes = ["FS", "SS", "FF", "SF"];
}

public sealed class BimOptions
{
    public int MaxPropertyRows { get; set; } = 5_000_000;
    public int MaxMalformedRecords { get; set; } = 100;
    public int MaxAttempts { get; set; } = 3;
    public int WorkerIntervalSeconds { get; set; } = 5;
    /// <summary>A RUNNING job whose lock expired (process crashed) is picked up again.</summary>
    public int LockMinutes { get; set; } = 120;
}

// ---- models & versions -----------------------------------------------------------------------------------------------------------------
public sealed record BimModelDto(long Id, long ProjectId, string ProjectCode, string ProjectName, string ModelCode, string ModelName, string Discipline,
    string? Description, string Status, long? CurrentVersionId, int? CurrentVersionNo, int ElementCount, int VersionCount, string? LatestVersionStatus,
    DateTime CreatedAt, string RowVersion);

public sealed record ModelVersionDto(long Id, long ModelId, int VersionNo, long DocumentId, string FileName, long FileSize, string? IfcSchema, string? LengthUnit,
    string Status, long EntityCount, int ElementCount, int StoreyCount, long PropertyCount, IReadOnlyList<string> Warnings, string? Error, string? ChangeNote,
    DateTime? ProcessedAt, DateTime CreatedAt, string? CreatedByName, string? JobStatus, int JobAttempts, string? JobStage, bool IsCurrent);

public sealed record StoreyDto(long Id, int ExpressId, string GlobalId, string? Name, decimal? Elevation, int SortOrder, int ElementCount);
public sealed record TypeCountDto(string IfcType, int Count);
public sealed record MappingStatDto(string TargetType, string Status, int Count);

public sealed record BimModelDetail(BimModelDto Model, IReadOnlyList<ModelVersionDto> Versions, IReadOnlyList<StoreyDto> Storeys,
    IReadOnlyList<TypeCountDto> Types, IReadOnlyList<MappingStatDto> Mappings, int MappedElements);

public sealed record BimModelInput(string ModelCode, string ModelName, string Discipline, string? Description);
public sealed class BimModelQuery : ListQuery { }

// ---- elements --------------------------------------------------------------------------------------------------------------------------
public sealed record ElementDto(long Id, int ExpressId, string GlobalId, string IfcType, string? Name, string? ObjectType, string? Tag, long? StoreyId,
    string? StoreyName, string? TypeName, string? Material, decimal? Length, decimal? Area, decimal? Volume, decimal? Weight, decimal? Quantity, int MappingCount);

public sealed class ElementQuery : ListQuery
{
    public long? VersionId { get; set; }
    public string? IfcType { get; set; }
    public long? StoreyId { get; set; }
    public bool? Mapped { get; set; }
}

public sealed record ElementPropertyDto(string SetName, string Name, string? Value, decimal? NumericValue, string Kind);

public sealed record MappingDto(long Id, long ModelId, string GlobalId, string TargetType, long TargetId, string? TargetCode, string? TargetName,
    string? TargetStatus, bool Hidden, string Status, string? Note, int ValidFromVersionNo, int LastSeenVersionNo, DateTime CreatedAt, string? CreatedByName,
    string? ElementName, string? IfcType);

public sealed record MappingChangeDto(long Id, long MappingId, int? VersionNo, string Action, string? OldGlobalId, string? NewGlobalId, string? Note,
    DateTime CreatedAt, string? CreatedByName);

public sealed record ElementWbsStatus(long WbsItemId, string WbsCode, string WbsName, DateOnly? PlannedStart, DateOnly? PlannedEnd, decimal ActualPct,
    string Status);

public sealed record ElementCostDto(decimal? BoqValue, decimal? Budget, decimal? Committed, decimal? Actual, decimal? Forecast, string Basis);

public sealed record ElementDetailDto(ElementDto Element, long ModelId, long VersionId, int VersionNo, IReadOnlyList<ElementPropertyDto> Properties,
    IReadOnlyList<MappingDto> Mappings, IReadOnlyList<ElementWbsStatus> Schedule, string FourDStatus, ElementCostDto? Cost,
    IReadOnlyList<MappingChangeDto> History, bool PropertiesTruncated);

// ---- mapping ---------------------------------------------------------------------------------------------------------------------------
public sealed record MappingInput(long ModelId, IReadOnlyList<string> GlobalIds, string TargetType, long TargetId, string? Note);
public sealed record MappingCreateResult(int Created, int AlreadyMapped, IReadOnlyList<MappingDto> Mappings);
public sealed record RemapInput(string NewGlobalId, string? Note);
public sealed record RemoveMappingInput(string Reason);
public sealed class MappingQuery : ListQuery
{
    public long? ModelId { get; set; }
    public string? TargetType { get; set; }
    public long? TargetId { get; set; }
}
public sealed record TargetOptionDto(long Id, string Code, string Name, string? Extra);

public sealed record OrphanDto(MappingDto Mapping, ElementDto? LastSeen, IReadOnlyList<ElementDto> Suggestions);

// ---- compare ---------------------------------------------------------------------------------------------------------------------------
public sealed record CompareItemDto(string GlobalId, string Change, string IfcType, string? Name, string? Tag, string? StoreyName, int ActiveMappings);
public sealed record VersionCompareDto(long FromVersionId, int FromVersionNo, long ToVersionId, int ToVersionNo, int Added, int Removed, int Changed,
    int Unchanged, int MappingsOnRemoved, IReadOnlyList<CompareItemDto> Items, bool Truncated);

// ---- viewpoints ------------------------------------------------------------------------------------------------------------------------
public sealed record ViewpointDto(long Id, long ModelId, long VersionId, int VersionNo, string Name, string Camera, string? State, DateTime CreatedAt,
    long CreatedBy, string? CreatedByName);
public sealed record ViewpointInput(long VersionId, string Name, string Camera, string? State);

// ---- 4D --------------------------------------------------------------------------------------------------------------------------------
public sealed record WbsProgressDto(long Id, string WbsCode, string WbsName, DateOnly? PlannedStart, DateOnly? PlannedEnd, DateOnly? ActualStart,
    DateOnly? ActualEnd, decimal PlannedPct, decimal ActualPct, int VerifiedEntries, string Status, bool Critical, int? TotalFloatDays, int ElementCount);

public sealed record FourDDto(long ProjectId, long ModelId, long VersionId, DateOnly Date, IReadOnlyDictionary<string, int> Summary,
    IReadOnlyDictionary<string, IReadOnlyList<string>> Elements, IReadOnlyList<WbsProgressDto> Wbs, int UnmappedElements, IReadOnlyList<long> CriticalPath,
    string? ScheduleMessage, DateOnly? ScheduleStart, DateOnly? ScheduleEnd, IReadOnlyList<string> Notes);

public sealed record WbsDependencyDto(long Id, long PredecessorId, string PredecessorCode, long SuccessorId, string SuccessorCode, string DependencyType,
    int LagDays);
public sealed record WbsDependencyInput(long PredecessorId, long SuccessorId, string DependencyType, int LagDays);

// ---- 5D --------------------------------------------------------------------------------------------------------------------------------
public sealed record CostRowDto(string Key, string Label, int ElementCount, decimal? BoqValue, decimal? Budget, decimal? Committed, decimal? Actual,
    decimal? Forecast, decimal? Variance);

public sealed record FiveDDto(long ProjectId, long ModelId, long VersionId, string GroupBy, IReadOnlyList<CostRowDto> Rows, CostRowDto Allocated,
    CostRowDto Unallocated, CostRowDto ProjectTotal, int MappedElements, bool RowsTruncated, IReadOnlyList<string> Notes);

public sealed record QuantityCheckLineDto(long BoqItemId, string BoqNo, string ItemNo, string Description, string? Uom, decimal BoqQuantity,
    decimal? ModelQuantity, string Basis, decimal? DifferencePct, string Flag, int ElementCount);
public sealed record QuantityCheckDto(long ModelId, long VersionId, IReadOnlyList<QuantityCheckLineDto> Lines, IReadOnlyList<string> Notes);

// ---- repository rows -------------------------------------------------------------------------------------------------------------------
public sealed record BimModelRow(long Id, long TenantId, long CompanyId, long ProjectId, string ModelCode, string ModelName, string Discipline, string Status,
    long? CurrentVersionId);
public sealed record VersionRow(long Id, long ModelId, int VersionNo, long DocumentId, string FileName, long FileSize, string Status, string? IfcSchema,
    int ElementCount, long CreatedBy);
public sealed record JobClaim(long JobId, long TenantId, long CompanyId, long VersionId, int Attempts);
public sealed record JobContext(long JobId, long VersionId, long ModelId, long ProjectId, int VersionNo, string StorageKey, string FileName, long CreatedBy,
    long? CurrentVersionId, int? CurrentVersionNo, string ModelCode, string ModelName);
public sealed record CarryOverResult(int Carried, int Orphaned, int Restored);
public sealed record TargetRef(string Code, string Name, string? Status, long? ProjectId, string? Confidentiality);

/// <summary>Element facts used by 4D/5D/quantity computations (one row per element of a version).</summary>
public sealed record ElementFact(string GlobalId, string IfcType, string? Name, long? StoreyId, string? StoreyName, decimal? Length, decimal? Area,
    decimal? Volume, decimal? Weight);
public sealed record MappingLink(string GlobalId, string TargetType, long TargetId);
public sealed record WbsScheduleRow(long Id, long? ParentId, string WbsCode, string WbsName, DateOnly? PlannedStart, DateOnly? PlannedEnd, DateOnly? ActualStart,
    DateOnly? ActualEnd, decimal ProgressPercent, decimal Weight = 0);
public sealed record VerifiedProgressRow(long WbsItemId, DateOnly EntryDate, decimal ProgressPercent);
public sealed record DependencyRow(long Id, long PredecessorId, long SuccessorId, string DependencyType, int LagDays);
public sealed record BoqLineRow(long Id, long BoqId, string BoqNo, string ItemNo, string Description, string? UomCode, decimal Quantity, decimal Amount,
    long? WbsItemId, long? CostCodeId);
public sealed record BudgetLineRow(long Id, long CostCodeId, long? WbsItemId, decimal Amount);
public sealed record LedgerSumRow(long? WbsItemId, long? CostCodeId, string Stage, decimal Amount);

public interface IBimRepository
{
    // models & versions
    Task<PagedResult<BimModelDto>> ListModelsAsync(long tenantId, long companyId, long? projectId, BimModelQuery q, ProjectScope scope, long userId);
    Task<BimModelRow?> ModelAsync(long tenantId, long companyId, long modelId);
    Task<BimModelDto?> ModelDtoAsync(long tenantId, long modelId);
    Task<bool> ModelCodeExistsAsync(long projectId, string code, long? excludeId);
    Task<long> InsertModelAsync(long tenantId, long companyId, long projectId, BimModelInput i, long userId);
    Task<bool> UpdateModelAsync(long modelId, BimModelInput i, string? status, long userId);
    Task<IReadOnlyList<ModelVersionDto>> VersionsAsync(long tenantId, long modelId, long? currentVersionId);
    Task<VersionRow?> VersionAsync(long tenantId, long versionId);
    Task<int> NextVersionNoAsync(long modelId);
    Task<long> InsertVersionAsync(long tenantId, long modelId, int versionNo, long documentId, string fileName, long fileSize, string? note, long userId);
    Task<long> InsertJobAsync(long tenantId, long companyId, long versionId, long userId);
    Task<bool> RequeueAsync(long tenantId, long versionId);
    Task<IReadOnlyList<StoreyDto>> StoreysAsync(long versionId);
    Task<IReadOnlyList<TypeCountDto>> TypeCountsAsync(long versionId);
    Task<IReadOnlyList<MappingStatDto>> MappingStatsAsync(long modelId);
    Task<int> MappedElementsAsync(long modelId, long versionId);

    // processing queue (system)
    Task<JobClaim?> ClaimNextJobAsync(int lockMinutes, int maxAttempts);
    Task<JobContext?> JobContextAsync(long tenantId, long jobId);
    Task SetStageAsync(long jobId, string stage);
    Task MarkProcessingAsync(long versionId);
    Task<IReadOnlyDictionary<int, long>> InsertStoreysAsync(long tenantId, long versionId, IReadOnlyList<IfcStoreyRow> storeys);
    Task MarkReadyAsync(long jobId, long versionId, IfcReadResult r, long propertyRows, string? warningsJson);
    Task MarkFailedAsync(long jobId, long versionId, string error, bool final);
    Task SetCurrentVersionAsync(long modelId, long versionId);
    Task<CarryOverResult> CarryOverMappingsAsync(long tenantId, long modelId, long versionId);

    // elements
    Task<PagedResult<ElementDto>> ElementsAsync(long modelId, long versionId, ElementQuery q);
    Task<ElementDto?> ElementAsync(long modelId, long versionId, string globalId);
    Task<IReadOnlyList<ElementPropertyDto>> PropertiesAsync(long versionId, int expressId);
    Task<IReadOnlyList<string>> ExistingGlobalIdsAsync(long versionId, IReadOnlyCollection<string> globalIds);
    Task<IReadOnlyList<ElementFact>> ElementFactsAsync(long versionId);
    Task<IReadOnlyList<ElementDto>> SuggestionsAsync(long modelId, long versionId, ElementDto old, int max);
    Task<(int Added, int Removed, int Changed, int Unchanged, int MappingsOnRemoved)> CompareCountsAsync(long modelId, long fromVersionId, long toVersionId);
    Task<IReadOnlyList<CompareItemDto>> CompareItemsAsync(long modelId, long fromVersionId, long toVersionId, string? change, int max);

    // mappings
    Task<TargetRef?> TargetAsync(long tenantId, long companyId, string targetType, long targetId);
    Task<PagedResult<TargetOptionDto>> TargetOptionsAsync(long tenantId, long companyId, long projectId, string targetType, string? search, int pageSize);
    Task<IReadOnlyList<MappingDto>> MappingsForElementAsync(long modelId, string globalId, long versionId);
    Task<PagedResult<MappingDto>> MappingsAsync(long tenantId, long projectId, MappingQuery q, long currentVersionId);
    Task<MappingDto?> MappingAsync(long tenantId, long companyId, long mappingId);
    Task<(long ModelId, long ProjectId, string GlobalId, string Status, long LastSeenVersionId)?> MappingHeadAsync(long tenantId, long companyId, long mappingId);
    Task<IReadOnlyList<(string GlobalId, long MappingId)>> LiveMappingsAsync(long modelId, string targetType, long targetId, IReadOnlyCollection<string> globalIds);
    Task<long> InsertMappingAsync(long tenantId, long companyId, long projectId, long modelId, string globalId, string targetType, long targetId, string? note,
        long versionId, long userId);
    Task InsertChangeAsync(long tenantId, long mappingId, long? versionId, string action, string? oldGlobalId, string? newGlobalId, string? note, long? userId);
    Task<bool> RemapAsync(long mappingId, string newGlobalId, long versionId, long userId);
    Task<bool> RemoveMappingAsync(long mappingId, long userId);
    Task<IReadOnlyList<MappingChangeDto>> HistoryForElementAsync(long modelId, string globalId);
    Task<IReadOnlyList<MappingChangeDto>> HistoryAsync(long mappingId);
    Task<IReadOnlyList<MappingLink>> ActiveLinksAsync(long modelId);

    // viewpoints
    Task<IReadOnlyList<ViewpointDto>> ViewpointsAsync(long modelId);
    Task<long> InsertViewpointAsync(long tenantId, long modelId, ViewpointInput i, long userId);
    Task<ViewpointDto?> ViewpointAsync(long tenantId, long id);
    Task<bool> DeleteViewpointAsync(long id);

    // schedule (4D)
    Task<IReadOnlyList<WbsScheduleRow>> WbsAsync(long projectId);
    Task<IReadOnlyList<VerifiedProgressRow>> VerifiedProgressAsync(long projectId);
    Task<IReadOnlyList<DependencyRow>> DependenciesAsync(long projectId);
    Task<IReadOnlyList<WbsDependencyDto>> DependencyDtosAsync(long projectId);
    Task<long> InsertDependencyAsync(long tenantId, WbsDependencyInput i, long userId);
    Task<(long ProjectId, long Id)?> DependencyAsync(long tenantId, long id);
    Task<bool> DeleteDependencyAsync(long id);
    Task<bool> DependencyExistsAsync(long predecessorId, long successorId);

    // cost (5D)
    /// <summary>Lines of the project's BOQs: approved/locked ones only, or (for the quantity check) the lines with the given ids in any live BOQ.</summary>
    Task<IReadOnlyList<BoqLineRow>> BoqLinesAsync(long tenantId, long companyId, long projectId, IReadOnlyCollection<long>? onlyIds = null);
    Task<IReadOnlyList<BudgetLineRow>> BudgetLinesAsync(long tenantId, long projectId);
    Task<IReadOnlyList<LedgerSumRow>> LedgerSumsAsync(long tenantId, long projectId);
    Task<IReadOnlyList<(long Id, string Code, string Name)>> CostCodesAsync(long tenantId, IReadOnlyCollection<long> ids);
}

/// <summary>Writes the (possibly millions of) element and property rows of a version with SqlBulkCopy, outside the request transaction.</summary>
public interface IBimBulkWriter
{
    Task PurgeVersionAsync(long versionId, CancellationToken ct);
    Task WriteElementsAsync(long tenantId, long versionId, IEnumerable<IfcElementRow> rows, IReadOnlyDictionary<int, long> storeyIds, CancellationToken ct);
    Task<long> WritePropertiesAsync(long tenantId, long versionId, IEnumerable<IfcPropertyRow> rows, CancellationToken ct);
}

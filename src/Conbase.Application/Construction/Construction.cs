using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Rfqs;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Construction;

// ---- WBS & progress ----------------------------------------------------------------------------------------------------------

public sealed record WbsItemDto(long Id, long? ParentId, string WbsCode, string WbsName, int Level, int SortOrder, DateOnly? PlannedStart, DateOnly? PlannedEnd,
    DateOnly? ActualStart, DateOnly? ActualEnd, decimal Weight, decimal ProgressPercent, long? ResponsibleUserId, string? ResponsibleName, bool IsMilestone,
    bool IsLeaf, int PendingEntries, int VerifiedEntries, string? NodeType = null, string Status = "ACTIVE", string? Description = null,
    bool IsCostBearing = true);
/// <summary>
/// Project schedule progress. Leaf WBS items take the percentage of their latest verified progress entry; parents and the project are the
/// weight-weighted average of their children. <see cref="Reconciled"/> proves the stored figures equal that computation (phase-4 condition).
/// </summary>
public sealed record ProjectProgress(long ProjectId, decimal ProgressPercent, decimal ComputedPercent, bool Reconciled, int LeafCount, int VerifiedEntries,
    IReadOnlyList<WbsItemDto> Items);
/// <summary>WBS item input. NodeType (free label: Giai đoạn / Hạng mục / Công việc…) and Description come with V062 and are optional.</summary>
public sealed record WbsInput(long? ParentId, string WbsCode, string WbsName, int? SortOrder, DateOnly? PlannedStart, DateOnly? PlannedEnd, decimal Weight,
    long? ResponsibleUserId, bool IsMilestone, string? NodeType = null, string? Description = null);
public sealed record WbsRow(long Id, long ProjectId, long? ParentId, string WbsCode, int Level, decimal Weight, decimal ProgressPercent, DateOnly? ActualStart,
    DateOnly? ActualEnd, bool IsLeaf, string Status = "ACTIVE");
public sealed record LatestProgress(long WbsItemId, decimal ProgressPercent, int Entries);

public sealed class ProgressQuery : ListQuery
{
    public long? WbsItemId { get; set; }
}

/// <summary>D6-04: <c>ContractId</c> / <c>ContractNo</c> – the subcontract the quantity was executed under (ops.ProgressEntry.ContractId, null = none).</summary>
public sealed record ProgressEntryDto(long Id, DateOnly EntryDate, long WbsItemId, string WbsCode, string WbsName, long? BoqItemId, string? BoqItemNo,
    string? UomCode, decimal Quantity, decimal ProgressPercent, long? SiteDiaryId, long ReportedBy, string ReportedByName, long? VerifiedBy, string? VerifiedByName,
    string? Note, string Status, DateTime CreatedAt, long? ContractId = null, string? ContractNo = null);
/// <summary>D6-04 (BAD-P28): <c>ContractId</c> – optional subcontract of the same project with a line on the BOQ item (requires the BOQ item).</summary>
public sealed record ProgressInput(long WbsItemId, long? BoqItemId, DateOnly? EntryDate, decimal? Quantity, decimal ProgressPercent, long? SiteDiaryId, string? Note,
    long? ContractId = null);
/// <summary>D6-04: a contract a progress report may name – <c>HasLine</c>: the contract has a line on the BOQ item reported.</summary>
public sealed record ProgressContractRef(long Id, string ContractNo, string ContractType, string Direction, string Status, bool HasLine);
/// <summary>D6-04: a subcontract the site may name on a progress report of the BOQ item (active / completed, with a line on the item).</summary>
public sealed record ProgressContractOption(long Id, string ContractNo, string? ContractName, string? PartnerName, decimal ContractQuantity, decimal Verified);
public sealed record ProgressRow(long Id, long ProjectId, long WbsItemId, long? BoqItemId, DateOnly EntryDate, decimal Quantity, decimal ProgressPercent,
    long ReportedBy, string Status);
/// <summary><c>WbsItemId</c>: the WBS item the BOQ line is mapped to (null = not mapped, usable on any WBS item).</summary>
public sealed record BoqQuantity(long Id, string ItemNo, decimal Quantity, decimal Reported, long? WbsItemId = null);

// ---- site diary --------------------------------------------------------------------------------------------------------------

public sealed record DiaryListItem(long Id, DateOnly DiaryDate, string? WeatherMorning, string? WeatherAfternoon, int ManpowerCount, string? WorkSummary,
    string Status, string? CreatedByName, string? ConfirmedByName);
public sealed record ManpowerDto(long Id, long? PartnerId, string? PartnerName, string TradeName, int HeadCount);
/// <summary>W2-08 (D8): <see cref="Equipment"/> = structured equipment on site (optional; <see cref="EquipmentSummary"/> free text stays);
/// <see cref="Warnings"/> = equipment recorded without an assignment to the project on the diary date.</summary>
public sealed record DiaryDetail(long Id, long ProjectId, string ProjectCode, string ProjectName, DateOnly DiaryDate, string? WeatherMorning,
    string? WeatherAfternoon, decimal? TemperatureC, int ManpowerCount, string? EquipmentSummary, string? WorkSummary, string? Issues, string? Instructions,
    long? CreatedBy, string? CreatedByName, long? ConfirmedBy, string? ConfirmedByName, DateTime? ConfirmedAt, string Status, string RowVersion,
    IReadOnlyList<ManpowerDto> Manpower, IReadOnlyList<ProgressEntryDto> Progress, IReadOnlyList<DiaryEquipmentDto>? Equipment = null,
    IReadOnlyList<string>? Warnings = null);
public sealed record ManpowerInput(long? PartnerId, string TradeName, int HeadCount);
/// <summary><c>Equipment</c>: null = keep the diary's equipment list as it is (older clients); an empty list clears it.</summary>
public sealed record DiaryInput(DateOnly DiaryDate, string? WeatherMorning, string? WeatherAfternoon, decimal? TemperatureC, string? EquipmentSummary,
    string? WorkSummary, string? Issues, string? Instructions, IReadOnlyList<ManpowerInput>? Manpower, string? RowVersion = null,
    IReadOnlyList<DiaryEquipmentInput>? Equipment = null);
/// <summary>
/// W2-08 (D8): one piece of equipment on site that day. <c>Assigned</c> = an assignment of the equipment to the project covers the diary date (read live);
/// <c>AssignmentId</c> = that assignment. Machine hours are not kept here: <c>UsageHours</c>/<c>FuelLiters</c> come from the day's eqp.UsageLog.
/// </summary>
public sealed record DiaryEquipmentDto(long Id, long EquipmentId, string EquipmentCode, string EquipmentName, long? AssignmentId, bool Assigned,
    decimal? UsageHours, decimal? FuelLiters, string? Note);
/// <summary><c>CreateUsageLog</c>: also record the day's machine hours (eqp.UsageLog) – only for equipment assigned that day, once per day.</summary>
public sealed record DiaryEquipmentInput(long EquipmentId, string? Note, bool CreateUsageLog = false, decimal? Hours = null, decimal? FuelLiters = null,
    string? OperatorName = null);
/// <summary>Equipment assigned to the project on a day (diary picker).</summary>
public sealed record SiteEquipmentDto(long EquipmentId, string EquipmentCode, string EquipmentName, long AssignmentId, DateOnly FromDate, DateOnly? ToDate,
    string AssignmentStatus, decimal? UsageHours);
public sealed record EquipmentRef(long Id, string EquipmentCode, string EquipmentName);
public sealed record DiaryHead(long Id, long ProjectId, DateOnly DiaryDate, long? CreatedBy, string Status);

// ---- quality, safety, incidents ----------------------------------------------------------------------------------------------

public sealed record InspectionDto(long Id, string InspectionNo, string InspectionType, long? WbsItemId, string? WbsCode, long? StockDocumentId, string? StockDocNo,
    DateOnly InspectionDate, long InspectorUserId, string InspectorName, string? Findings, string Result, string Status, int OpenNcrs);
/// <param name="ItpItemId">D6-05 (V127): the ITP step this inspection records (optional; plan ACTIVE and applying to the WBS item).</param>
public sealed record InspectionInput(string InspectionType, long? WbsItemId, long? StockDocumentId, DateOnly? InspectionDate, long? InspectorUserId, string? Findings,
    long? ItpItemId = null);
public sealed record InspectionResultInput(string Result, string? Findings);
public sealed record InspectionHead(long Id, long ProjectId, string InspectionNo, string InspectionType, long? StockDocumentId, string Status, long? WbsItemId);

/// <summary>BAD-019 (V117): <c>WbsItemId</c> / <c>WbsCode</c> – the NCR's WBS item, or (NCR from before V117) that of its inspection; null = none.</summary>
public sealed record NcrDto(long Id, string NcrNo, long? InspectionId, string? InspectionNo, string Description, string Severity, long? ResponsiblePartnerId,
    string? ResponsiblePartnerName, DateOnly? DueDate, DateTime? ClosedAt, string Status, DateTime CreatedAt, bool Overdue, long? WbsItemId, string? WbsCode);
/// <summary>BAD-019: optional WBS item of the project (in use); an NCR raised from an inspection takes the inspection's WBS when none is given.</summary>
public sealed record NcrInput(long? InspectionId, string Description, string Severity, long? ResponsiblePartnerId, DateOnly? DueDate, long? WbsItemId = null);
public sealed record StatusInput(string Status, string? Note);
public sealed record OpsHead(long Id, long ProjectId, string Status);

public sealed record SafetyDto(long Id, string RecordType, DateOnly RecordDate, string Description, string? Severity, long? ResponsiblePartnerId,
    string? ResponsiblePartnerName, string? CorrectiveAction, string Status, string? CreatedByName, DateTime CreatedAt);
public sealed record SafetyInput(string RecordType, DateOnly? RecordDate, string Description, string? Severity, long? ResponsiblePartnerId, string? CorrectiveAction);
public sealed record CloseSafetyInput(string? CorrectiveAction);

public sealed record IncidentDto(long Id, string IncidentNo, DateTime IncidentAt, string IncidentType, string Severity, string? Location, string Description,
    int InjuredCount, string? RootCause, string? CorrectiveAction, long ReportedBy, string ReportedByName, string Status, DateTime CreatedAt);
public sealed record IncidentInput(DateTime IncidentAt, string IncidentType, string Severity, string? Location, string Description, int InjuredCount);
public sealed record IncidentStatusInput(string Status, string? RootCause, string? CorrectiveAction);
public sealed record IncidentHead(long Id, long ProjectId, string IncidentNo, string Severity, string? RootCause, string? CorrectiveAction, string Status);

public sealed class OpsQuery : ListQuery
{
    public string? Type { get; set; }
}

public static class OpsValues
{
    public static readonly string[] InspectionTypes = ["MATERIAL_INCOMING", "WORK", "HOLD_POINT", "FINAL"];
    public static readonly string[] InspectionResults = ["PASS", "FAIL", "CONDITIONAL"];
    public static readonly string[] NcrSeverities = ["MINOR", "MAJOR", "CRITICAL"];
    public static readonly string[] SafetyTypes = ["INSPECTION", "TOOLBOX_TALK", "VIOLATION", "TRAINING", "PERMIT"];
    public static readonly string[] SafetySeverities = ["LOW", "MEDIUM", "HIGH"];
    public static readonly string[] IncidentTypes = ["ACCIDENT", "NEAR_MISS", "DAMAGE", "ENVIRONMENT", "QUALITY", "OTHER"];
    public static readonly string[] IncidentSeverities = ["LOW", "MEDIUM", "HIGH", "CRITICAL"];

    public static bool IncidentCanMove(string from, string to) => (from, to) switch
    {
        ("REPORTED", "INVESTIGATING") or ("INVESTIGATING", "RESOLVED") or ("REPORTED", "RESOLVED") or ("RESOLVED", "CLOSED") or ("RESOLVED", "INVESTIGATING") => true,
        _ => false,
    };

    public static bool NcrCanMove(string from, string to) => (from, to) switch
    {
        ("OPEN", "IN_PROGRESS") or ("OPEN", "CLOSED") or ("IN_PROGRESS", "CLOSED") => true,
        _ => false,
    };
}

public interface IConstructionRepository
{
    Task<(string Status, long? ManagerUserId)?> ProjectAsync(long tenantId, long companyId, long projectId);
    Task<bool> InternalUserAsync(long tenantId, long userId);
    Task<bool> PartnerExistsAsync(long tenantId, long partnerId);
    // WBS
    Task<IReadOnlyList<WbsItemDto>> WbsAsync(long projectId);
    Task<WbsRow?> WbsItemAsync(long projectId, long id);
    Task<IReadOnlyList<WbsRow>> WbsRowsAsync(long projectId, bool forUpdate = false);
    Task<IReadOnlyList<LatestProgress>> LatestVerifiedAsync(long projectId);
    Task<bool> WbsCodeExistsAsync(long projectId, string code, long? excludeId);
    /// <summary>Progress entries kept on the item (not deleted; rejected ones included) – an item with any of them cannot be removed.</summary>
    Task<int> WbsEntryCountAsync(long wbsItemId);
    /// <summary>BUG-07: entries that make the item a reported leaf (draft, submitted or verified; not deleted) – such an item gets no child.</summary>
    Task<int> WbsLiveEntryCountAsync(long wbsItemId);
    /// <summary>BUG-07: physically removes the deleted drafts of an item that is being deleted.</summary>
    Task PurgeDeletedProgressAsync(long wbsItemId);
    Task<long> InsertWbsAsync(long tenantId, long projectId, int level, WbsInput i, long userId);
    Task UpdateWbsAsync(long id, int level, WbsInput i, long userId);
    Task DeleteWbsAsync(long id);
    /// <summary>Recomputes Level of every item of the project from its ParentId chain (after a branch moved).</summary>
    Task RelevelWbsAsync(long projectId);
    Task<IReadOnlyList<ReferenceCount>> WbsReferencesAsync(long wbsItemId);
    Task SetWbsProgressAsync(long id, decimal percent);
    Task SetWbsActualsAsync(long id, DateOnly? actualStart, DateOnly? actualEnd);
    Task SetProjectProgressAsync(long projectId, decimal percent, long userId);
    Task<decimal> ProjectProgressAsync(long projectId);
    // progress entries
    Task<PagedResult<ProgressEntryDto>> ListProgressAsync(long projectId, ProgressQuery q);
    Task<ProgressEntryDto?> ProgressAsync(long id);
    Task<ProgressRow?> ProgressRowAsync(long tenantId, long companyId, long id, bool forUpdate = false);
    Task<int> PendingProgressCountAsync(long wbsItemId, long? excludeId);
    Task<DateOnly?> LastVerifiedDateAsync(long wbsItemId);
    Task<BoqQuantity?> BoqQuantityAsync(long tenantId, long projectId, long boqItemId, long? excludeEntryId);
    /// <summary>D6-04: the contract of the project (same tenant / company) and whether it has a line on the BOQ item.</summary>
    Task<ProgressContractRef?> ProgressContractAsync(long tenantId, long companyId, long projectId, long contractId, long boqItemId);
    Task<IReadOnlyList<ProgressContractOption>> ProgressContractsAsync(long tenantId, long companyId, long projectId, long boqItemId);
    /// <summary>D6-04: manpower of a day from crew attendance (APPROVED / PENDING_APPROVAL): one line per crew, distinct members.</summary>
    Task<IReadOnlyList<ManpowerInput>> AttendanceManpowerAsync(long projectId, DateOnly date);
    Task<long> InsertProgressAsync(long tenantId, long companyId, long projectId, ProgressInput i, DateOnly date, decimal qty, long userId);
    Task<bool> UpdateProgressAsync(long id, ProgressInput i, DateOnly date, decimal qty, long userId);
    Task<bool> SetProgressStatusAsync(long id, string from, string to, long userId, long? verifiedBy = null, string? note = null);
    Task<bool> DeleteProgressAsync(long id, long userId);
    // diaries
    Task<PagedResult<DiaryListItem>> ListDiariesAsync(long projectId, ListQuery q);
    Task<DiaryDetail?> DiaryAsync(long tenantId, long id);
    Task<DiaryHead?> DiaryHeadAsync(long tenantId, long companyId, long id, bool forUpdate = false);
    Task<bool> DiaryDateExistsAsync(long projectId, DateOnly date, long? excludeId);
    Task<long> InsertDiaryAsync(long tenantId, long companyId, long projectId, DiaryInput i, int manpower, long userId);
    Task<bool> UpdateDiaryAsync(long id, DiaryInput i, int manpower, byte[] rowVersion, long userId);
    Task ReplaceManpowerAsync(long tenantId, long diaryId, IReadOnlyList<ManpowerInput> lines, long userId);
    Task<bool> SetDiaryStatusAsync(long id, string from, string to, long userId, bool confirm = false);
    // W2-08 (D8): structured equipment of a diary
    Task<IReadOnlyList<SiteEquipmentDto>> SiteEquipmentAsync(long projectId, DateOnly date);
    Task<EquipmentRef?> EquipmentAsync(long tenantId, long companyId, long equipmentId);
    /// <summary>The assignment (ACTIVE or RETURNED, not PLANNED) of the equipment to the project that covers the date.</summary>
    Task<long?> AssignmentOnAsync(long equipmentId, long projectId, DateOnly date);
    Task ReplaceDiaryEquipmentAsync(long tenantId, long diaryId, IReadOnlyList<(DiaryEquipmentInput Line, long? AssignmentId)> lines, long userId);
    Task<bool> UsageExistsAsync(long equipmentId, long projectId, DateOnly date);
    Task<long> InsertUsageAsync(long tenantId, long equipmentId, long projectId, DateOnly date, DiaryEquipmentInput i, long userId);
    // W2-08 (D5): one-way WBS → task sync
    /// <summary>
    /// Copies the WBS item's progress and actual start / end onto the tasks linked to it that are open leaf tasks (no live subtask) and not updated by
    /// hand since their last sync (ProgressManualAt ≥ WbsSyncedAt, or set by hand and never synced). Returns the ids of the tasks updated.
    /// </summary>
    Task<IReadOnlyList<long>> SyncWbsTasksAsync(long wbsItemId, long userId);
    // quality
    Task<PagedResult<InspectionDto>> ListInspectionsAsync(long projectId, OpsQuery q);
    Task<InspectionDto?> InspectionAsync(long id);
    Task<InspectionHead?> InspectionHeadAsync(long tenantId, long companyId, long id);
    Task<(string DocType, string Status, long? ProjectId, long? WarehouseProjectId)?> StockDocAsync(long tenantId, long companyId, long id);
    Task<long> InsertInspectionAsync(long tenantId, long companyId, long projectId, string no, InspectionInput i, DateOnly date, long inspector, long userId);
    Task<bool> CompleteInspectionAsync(long id, string result, string? findings, long userId);
    Task<int> SetReceiptQcAsync(long stockDocumentId, string qcStatus, long userId);
    Task<PagedResult<NcrDto>> ListNcrsAsync(long projectId, OpsQuery q, DateOnly today);
    Task<NcrDto?> NcrAsync(long id, DateOnly today);
    Task<OpsHead?> NcrHeadAsync(long tenantId, long companyId, long id);
    Task<long> InsertNcrAsync(long tenantId, long companyId, long projectId, string no, NcrInput i, long userId);
    Task<bool> SetNcrStatusAsync(long id, string from, string to, long userId);
    // safety
    Task<PagedResult<SafetyDto>> ListSafetyAsync(long projectId, OpsQuery q);
    Task<SafetyDto?> SafetyAsync(long id);
    Task<OpsHead?> SafetyHeadAsync(long tenantId, long companyId, long id);
    Task<long> InsertSafetyAsync(long tenantId, long companyId, long projectId, SafetyInput i, DateOnly date, string status, long userId);
    Task<bool> CloseSafetyAsync(long id, string? correctiveAction, long userId);
    // incidents
    Task<PagedResult<IncidentDto>> ListIncidentsAsync(long projectId, OpsQuery q);
    Task<IncidentDto?> IncidentAsync(long id);
    Task<IncidentHead?> IncidentHeadAsync(long tenantId, long companyId, long id);
    Task<long> InsertIncidentAsync(long tenantId, long companyId, long projectId, string no, IncidentInput i, long userId);
    Task<bool> SetIncidentStatusAsync(long id, string from, string to, string? rootCause, string? correctiveAction, long userId);
}

/// <summary>
/// Construction execution: WBS, site diaries, progress entries (the only source of schedule progress), quality inspections and NCRs,
/// safety records and incidents. Reporting and confirming are separated (four-eyes): a diary is confirmed and a progress entry verified
/// by another person holding the corresponding permission.
/// </summary>
public sealed class ConstructionService(IConstructionRepository repo, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit,
    INumberingService numbering, INotificationService notifications, IClock clock, IBusinessEvents events, Quality.HoldPointGate holdPoints,
    Projects.ProjectScheduleGuard scheduleGuard)
{
    private static readonly string[] Open = [ProjectStatus.Planning, ProjectStatus.Active];

    internal async Task<(string Status, long? ManagerUserId)> ProjectAccessAsync(long projectId, string permission, bool requireOpen = false)
    {
        await authz.EnsurePermissionAsync(permission);
        var p = await repo.ProjectAsync(me.TenantId, me.CompanyId, projectId) ?? throw new NotFoundException("Dự án", projectId);
        await authz.EnsureProjectAccessAsync(projectId, permission);
        if (requireOpen && !Open.Contains(p.Status)) throw new BusinessRuleException("PROJECT_NOT_OPEN", "Dự án không ở trạng thái đang thực hiện.");
        return p;
    }

    private DateOnly NotFuture(DateOnly? d, string field)
    {
        var v = d ?? clock.Today;
        if (v > clock.Today) throw ValidationException.For(field, "Ngày không được ở tương lai.");
        return v;
    }

    // ---- WBS -----------------------------------------------------------------------------------------------------------------

    public async Task<ProjectProgress> GetProgressAsync(long projectId)
    {
        await ProjectAccessAsync(projectId, Permissions.Project.View);
        return await BuildProgressAsync(projectId);
    }

    internal async Task<ProjectProgress> BuildProgressAsync(long projectId)
    {
        var items = await repo.WbsAsync(projectId);
        var (computed, leafPct) = Compute(items.Select(x => new WbsRow(x.Id, projectId, x.ParentId, x.WbsCode, x.Level, x.Weight, x.ProgressPercent, x.ActualStart,
            x.ActualEnd, x.IsLeaf, x.Status)).ToList(), await repo.LatestVerifiedAsync(projectId));
        var stored = await repo.ProjectProgressAsync(projectId);
        var reconciled = stored == computed.Project && items.All(i => computed.Items.GetValueOrDefault(i.Id) == i.ProgressPercent);
        return new ProjectProgress(projectId, stored, computed.Project, reconciled, items.Count(i => i.IsLeaf), items.Sum(i => i.VerifiedEntries), items);
    }

    private sealed record Computed(decimal Project, Dictionary<long, decimal> Items);

    /// <summary>
    /// Leaf = latest verified entry; parent = Σ(weight × child) / Σ weight (equal weights when all are zero). Rounded to 2 decimals.
    /// M-10: a stopped (INACTIVE) item keeps its own figure but is left out of its parent's weighting – a branch stopped before it was done no longer
    /// keeps the project below 100%. When every child of an item is stopped, all of them are weighted (the item shows the progress they reached).
    /// </summary>
    private static (Computed, Dictionary<long, decimal>) Compute(IReadOnlyList<WbsRow> rows, IReadOnlyList<LatestProgress> latest)
    {
        Dictionary<long, decimal> leaf = latest.ToDictionary(x => x.WbsItemId, x => x.ProgressPercent);
        var children = rows.ToLookup(r => r.ParentId);
        Dictionary<long, decimal> result = [];
        decimal Of(WbsRow r)
        {
            var kids = children[r.Id].ToList();
            var v = kids.Count == 0 ? leaf.GetValueOrDefault(r.Id) : Weighted(kids);
            result[r.Id] = v;
            return v;
        }
        decimal Weighted(IReadOnlyList<WbsRow> list)
        {
            if (list.Count == 0) return 0;
            var all = list.Select(k => (k.Weight, Value: Of(k), Active: k.Status == "ACTIVE")).ToList();
            var values = all.Any(x => x.Active) ? all.Where(x => x.Active).ToList() : all;
            var total = values.Sum(x => x.Weight);
            var v = total == 0 ? values.Average(x => x.Value) : values.Sum(x => x.Weight * x.Value) / total;
            return Math.Round(v, 2, MidpointRounding.AwayFromZero);
        }
        var project = Weighted(children[null].ToList());
        return (new Computed(project, result), leaf);
    }

    internal async Task RecomputeAsync(long projectId)
    {
        var rows = await repo.WbsRowsAsync(projectId, forUpdate: true);
        var (computed, _) = Compute(rows, await repo.LatestVerifiedAsync(projectId));
        foreach (var r in rows)
            if (computed.Items.GetValueOrDefault(r.Id) != r.ProgressPercent) await repo.SetWbsProgressAsync(r.Id, computed.Items.GetValueOrDefault(r.Id));
        await repo.SetProjectProgressAsync(projectId, computed.Project, me.UserId);
    }

    public async Task<ProjectProgress> CreateWbsAsync(long projectId, WbsInput input)
    {
        await ProjectAccessAsync(projectId, Permissions.Construction.WbsManage, requireOpen: true);
        var (clean, level) = await ValidateWbsAsync(projectId, input, null);
        await db.InTransactionAsync(async () =>
        {
            if (await repo.WbsCodeExistsAsync(projectId, clean.WbsCode, null)) throw new ConflictException($"Mã WBS {clean.WbsCode} đã tồn tại.", "DUPLICATE_CODE");
            var id = await repo.InsertWbsAsync(me.TenantId, projectId, level, clean, me.UserId);
            await RecomputeAsync(projectId);
            await audit.WriteAsync("CREATE", "prj.WbsItem", id, null, clean);
        });
        return await BuildProgressAsync(projectId);
    }

    public async Task<ProjectProgress> UpdateWbsAsync(long projectId, long id, WbsInput input)
    {
        await ProjectAccessAsync(projectId, Permissions.Construction.WbsManage, requireOpen: true);
        var current = await repo.WbsItemAsync(projectId, id) ?? throw new NotFoundException("Hạng mục WBS", id);
        var (clean, level) = await ValidateWbsAsync(projectId, input, current);
        // D6-03: with project.schedule.changeRequired on, dates frozen in the approved baseline change only through a Change Request
        await scheduleGuard.EnsureDatesMayChangeAsync(projectId, [(id, clean.PlannedStart, clean.PlannedEnd)]);
        await db.InTransactionAsync(async () =>
        {
            if (await repo.WbsCodeExistsAsync(projectId, clean.WbsCode, id)) throw new ConflictException($"Mã WBS {clean.WbsCode} đã tồn tại.", "DUPLICATE_CODE");
            await repo.UpdateWbsAsync(id, level, clean, me.UserId);
            if (current.ParentId != clean.ParentId) await repo.RelevelWbsAsync(projectId);
            await RecomputeAsync(projectId);
            await audit.WriteAsync("UPDATE", "prj.WbsItem", id, current, clean);
        });
        return await BuildProgressAsync(projectId);
    }

    /// <summary>
    /// Only an item without children that nothing refers to can be removed – reported progress is never lost, and an item used by an acceptance,
    /// budget line, stock document, BOQ line, task… is refused with the list of uses (stop using it instead: <see cref="WbsBuilderService"/>).
    /// </summary>
    public async Task<ProjectProgress> DeleteWbsAsync(long projectId, long id)
    {
        await ProjectAccessAsync(projectId, Permissions.Construction.WbsManage, requireOpen: true);
        var current = await repo.WbsItemAsync(projectId, id) ?? throw new NotFoundException("Hạng mục WBS", id);
        if (!current.IsLeaf) throw new BusinessRuleException("WBS_HAS_CHILDREN", "Hạng mục còn hạng mục con.");
        await db.InTransactionAsync(async () =>
        {
            // BUG-07: deleted drafts are not progress; they go with the item (their creation / deletion stays in the audit log)
            if (await repo.WbsEntryCountAsync(id) > 0) throw new BusinessRuleException("WBS_HAS_PROGRESS", "Hạng mục đã có báo cáo tiến độ – không xóa được.");
            await repo.PurgeDeletedProgressAsync(id);
            var refs = await repo.WbsReferencesAsync(id);
            if (refs.Count > 0)
                throw new BusinessRuleException("WBS_IN_USE",
                    $"Không xóa được {current.WbsCode} vì đã dùng trong {Estimates.EstimateService.DescribeReferences(refs)}. Có thể chuyển sang ngừng sử dụng.");
            await repo.DeleteWbsAsync(id);
            await RecomputeAsync(projectId);
            await audit.WriteAsync("DELETE", "prj.WbsItem", id, current, null);
        });
        return await BuildProgressAsync(projectId);
    }

    private async Task<(WbsInput, int)> ValidateWbsAsync(long projectId, WbsInput i, WbsRow? current)
    {
        var code = AdminService.Required(i.WbsCode, "wbsCode", 50).ToUpperInvariant();
        var name = AdminService.Required(i.WbsName, "wbsName");
        if (name.Length > 255) throw ValidationException.For("wbsName", "Tên hạng mục tối đa 255 ký tự.");
        var nodeType = string.IsNullOrWhiteSpace(i.NodeType) ? null : i.NodeType.Trim();
        if (nodeType is { Length: > 30 }) throw ValidationException.For("nodeType", "Loại nút tối đa 30 ký tự.");
        var description = string.IsNullOrWhiteSpace(i.Description) ? null : i.Description.Trim();
        if (description is { Length: > 1000 }) throw ValidationException.For("description", "Mô tả tối đa 1000 ký tự.");
        if (i.Weight is < 0 or > 100000) throw ValidationException.For("weight", "Trọng số phải từ 0 đến 100.000.");
        if (i.PlannedStart is { } s && i.PlannedEnd is { } e && e < s) throw ValidationException.For("plannedEnd", "Ngày kết thúc phải sau ngày bắt đầu.");
        if (i.ResponsibleUserId is { } u && !await repo.InternalUserAsync(me.TenantId, u)) throw ValidationException.For("responsibleUserId", "Người phụ trách không hợp lệ.");
        var level = 1;
        if (i.ParentId is { } pid)
        {
            var parent = await repo.WbsItemAsync(projectId, pid) ?? throw ValidationException.For("parentId", "Hạng mục cha không thuộc dự án.");
            if (parent.Status != "ACTIVE" && (current is null || current.ParentId != pid))
                throw ValidationException.For("parentId", "Hạng mục cha đang ngừng sử dụng.");
            if (current is not null)
            {
                // no cycles: the new parent must not be the item itself or one of its descendants
                var rows = (await repo.WbsRowsAsync(projectId)).ToDictionary(r => r.Id);
                for (long? x = pid; x is { } xv; x = rows.GetValueOrDefault(xv)?.ParentId)
                    if (xv == current.Id) throw ValidationException.For("parentId", "Không chọn chính hạng mục hoặc hạng mục con làm cha.");
            }
            if (await repo.WbsLiveEntryCountAsync(pid) > 0) throw ValidationException.For("parentId", "Hạng mục cha đã có báo cáo tiến độ – chỉ hạng mục lá được báo cáo.");
            level = parent.Level + 1;
            if (level > 10) throw ValidationException.For("parentId", "WBS tối đa 10 cấp.");
        }
        // moving a branch: the deepest descendant must stay within 10 levels
        if (current is not null && current.ParentId != i.ParentId && !current.IsLeaf)
        {
            var rows = await repo.WbsRowsAsync(projectId);
            if (level + WbsBuilderService.SubtreeDepth(rows, current.Id) > 10) throw ValidationException.For("parentId", "WBS tối đa 10 cấp (tính cả các hạng mục con).");
        }
        return (i with { WbsCode = code, WbsName = name, SortOrder = i.SortOrder ?? 0, NodeType = nodeType, Description = description }, level);
    }

    // ---- progress entries ----------------------------------------------------------------------------------------------------

    public async Task<PagedResult<ProgressEntryDto>> ListProgressAsync(long projectId, ProgressQuery q)
    {
        await ProjectAccessAsync(projectId, Permissions.Project.View);
        return await repo.ListProgressAsync(projectId, q);
    }

    /// <summary>D6-04 (BAD-P28): subcontracts the quantity of a BOQ item may be reported for (choice on the progress report).</summary>
    public async Task<IReadOnlyList<ProgressContractOption>> ProgressContractsAsync(long projectId, long boqItemId)
    {
        await ProjectAccessAsync(projectId, Permissions.Project.View);
        return await repo.ProgressContractsAsync(me.TenantId, me.CompanyId, projectId, boqItemId);
    }

    public async Task<ProgressEntryDto> CreateProgressAsync(long projectId, ProgressInput input)
    {
        await ProjectAccessAsync(projectId, Permissions.Construction.DiaryManage, requireOpen: true);
        var id = await db.InTransactionAsync(async () =>
        {
            var (date, qty) = await ValidateProgressAsync(projectId, input, null);
            // D6-05: hold points of the item not passed – BLOCK refuses (WARN: the screen shows them from /api/quality/itp/check-progress)
            await holdPoints.EnsureProgressAsync(me.TenantId, me.CompanyId, projectId, input.WbsItemId, input.ProgressPercent, null);
            var newId = await repo.InsertProgressAsync(me.TenantId, me.CompanyId, projectId, input, date, qty, me.UserId);
            await audit.WriteAsync("CREATE", "ops.ProgressEntry", newId, null, input);
            return newId;
        });
        return (await repo.ProgressAsync(id))!;
    }

    public async Task<ProgressEntryDto> UpdateProgressAsync(long id, ProgressInput input)
    {
        var row = await ProgressAccessAsync(id, Permissions.Construction.DiaryManage, requireOpen: true);
        if (row.Status != ProgressStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ sửa báo cáo tiến độ ở trạng thái Nháp.");
        if (row.ReportedBy != me.UserId) throw new ForbiddenException("Chỉ người lập được sửa báo cáo tiến độ nháp.");
        await db.InTransactionAsync(async () =>
        {
            var (date, qty) = await ValidateProgressAsync(row.ProjectId, input, row);
            await holdPoints.EnsureProgressAsync(me.TenantId, me.CompanyId, row.ProjectId, input.WbsItemId, input.ProgressPercent,
                await holdPoints.ProgressCreatedAtAsync(id));
            if (!await repo.UpdateProgressAsync(id, input, date, qty, me.UserId)) throw new ConflictException("Báo cáo vừa thay đổi trạng thái.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("UPDATE", "ops.ProgressEntry", id, row, input);
        });
        return (await repo.ProgressAsync(id))!;
    }

    public async Task<ProgressEntryDto> SubmitProgressAsync(long id)
    {
        var row = await ProgressAccessAsync(id, Permissions.Construction.DiaryManage, requireOpen: true);
        if (row.Status != ProgressStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Báo cáo không ở trạng thái Nháp.");
        await holdPoints.EnsureProgressAsync(me.TenantId, me.CompanyId, row.ProjectId, row.WbsItemId, row.ProgressPercent, await holdPoints.ProgressCreatedAtAsync(id));
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetProgressStatusAsync(id, ProgressStatus.Draft, ProgressStatus.Submitted, me.UserId))
                throw new ConflictException("Báo cáo vừa thay đổi trạng thái.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("SUBMIT", "ops.ProgressEntry", id, new { row.Status }, new { Status = ProgressStatus.Submitted });
        });
        var project = await repo.ProjectAsync(me.TenantId, me.CompanyId, row.ProjectId);
        if (project?.ManagerUserId is { } pm && pm != me.UserId)
            await notifications.NotifyAsync(me.TenantId, [pm], "PROGRESS", "Có báo cáo tiến độ chờ xác nhận", null, "ops.ProgressEntry", id);
        return (await repo.ProgressAsync(id))!;
    }

    /// <summary>Verification by someone other than the reporter; the WBS item, its parents and the project progress are recomputed.</summary>
    public async Task<ProgressEntryDto> VerifyProgressAsync(long id)
    {
        var row = await ProgressAccessAsync(id, Permissions.Construction.ProgressVerify, requireOpen: true);
        if (row.Status != ProgressStatus.Submitted) throw new BusinessRuleException("INVALID_STATUS", "Báo cáo chưa được gửi xác nhận.");
        if (row.ReportedBy == me.UserId) throw new BusinessRuleException("FOUR_EYES", "Người báo cáo không tự xác nhận tiến độ của mình.");
        await db.InTransactionAsync(async () =>
        {
            var locked = (await repo.ProgressRowAsync(me.TenantId, me.CompanyId, id, forUpdate: true))!;
            if (locked.Status != ProgressStatus.Submitted) throw new ConflictException("Báo cáo vừa thay đổi trạng thái.", "CONCURRENCY_CONFLICT");
            await holdPoints.EnsureProgressAsync(me.TenantId, me.CompanyId, row.ProjectId, row.WbsItemId, row.ProgressPercent, await holdPoints.ProgressCreatedAtAsync(id));
            await repo.WbsRowsAsync(row.ProjectId, forUpdate: true);
            var wbs = (await repo.WbsItemAsync(row.ProjectId, row.WbsItemId))!;
            var current = (await repo.LatestVerifiedAsync(row.ProjectId)).FirstOrDefault(x => x.WbsItemId == row.WbsItemId)?.ProgressPercent ?? 0;
            if (row.ProgressPercent < current)
                throw new BusinessRuleException("PROGRESS_REGRESSION", $"Tiến độ {row.ProgressPercent:0.##}% thấp hơn tiến độ đã xác nhận {current:0.##}%.");
            var last = await repo.LastVerifiedDateAsync(row.WbsItemId);
            if (last is { } l && row.EntryDate < l) throw new BusinessRuleException("PROGRESS_OUT_OF_ORDER", "Đã có báo cáo xác nhận với ngày sau ngày của báo cáo này.");
            if (!await repo.SetProgressStatusAsync(id, ProgressStatus.Submitted, ProgressStatus.Verified, me.UserId, verifiedBy: me.UserId))
                throw new ConflictException("Báo cáo vừa thay đổi trạng thái.", "CONCURRENCY_CONFLICT");
            // BUG-10: a 0% report does not start the item
            await repo.SetWbsActualsAsync(wbs.Id, wbs.ActualStart ?? (row.ProgressPercent > 0 ? row.EntryDate : null), row.ProgressPercent >= 100 ? row.EntryDate : null);
            await RecomputeAsync(row.ProjectId);
            // W2-08 (D5): one way WBS → Gantt tasks linked to this item (never task → WBS)
            foreach (var taskId in await repo.SyncWbsTasksAsync(wbs.Id, me.UserId))
                await audit.WriteAsync("WBS_SYNC", "prj.ProjectTask", taskId, null, new { wbsItemId = wbs.Id, progressEntryId = id, row.ProgressPercent });
            await audit.WriteAsync("VERIFY", "ops.ProgressEntry", id, new { row.Status }, new { Status = ProgressStatus.Verified });
            await events.PublishAsync(AiOs.BusinessEventTypes.ProjectProgressUpdated, "ops.ProgressEntry", id,
                new { progressEntryId = id, projectId = row.ProjectId, wbsItemId = row.WbsItemId, progressPercent = row.ProgressPercent, entryDate = row.EntryDate },
                row.ProjectId, $"progress:{id}:verified");
        });
        await notifications.NotifyAsync(me.TenantId, [row.ReportedBy], "PROGRESS", "Báo cáo tiến độ đã được xác nhận", null, "ops.ProgressEntry", id);
        return (await repo.ProgressAsync(id))!;
    }

    public async Task<ProgressEntryDto> RejectProgressAsync(long id, ReasonInput input)
    {
        var row = await ProgressAccessAsync(id, Permissions.Construction.ProgressVerify);
        var reason = AdminService.Required(input.Reason, "reason", 1000);
        if (row.Status != ProgressStatus.Submitted) throw new BusinessRuleException("INVALID_STATUS", "Báo cáo chưa được gửi xác nhận.");
        if (row.ReportedBy == me.UserId) throw new BusinessRuleException("FOUR_EYES", "Người báo cáo không tự xử lý báo cáo của mình.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetProgressStatusAsync(id, ProgressStatus.Submitted, ProgressStatus.Rejected, me.UserId, verifiedBy: me.UserId, note: reason))
                throw new ConflictException("Báo cáo vừa thay đổi trạng thái.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("REJECT", "ops.ProgressEntry", id, new { row.Status }, new { Status = ProgressStatus.Rejected, reason });
        });
        await notifications.NotifyAsync(me.TenantId, [row.ReportedBy], "PROGRESS", "Báo cáo tiến độ bị từ chối", reason, "ops.ProgressEntry", id);
        return (await repo.ProgressAsync(id))!;
    }

    public async Task DeleteProgressAsync(long id)
    {
        var row = await ProgressAccessAsync(id, Permissions.Construction.DiaryManage);
        if (row.Status != ProgressStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ xóa báo cáo tiến độ nháp.");
        if (row.ReportedBy != me.UserId) throw new ForbiddenException("Chỉ người lập được xóa báo cáo nháp.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.DeleteProgressAsync(id, me.UserId)) throw new ConflictException("Báo cáo vừa thay đổi trạng thái.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("DELETE", "ops.ProgressEntry", id, row, null);
        });
    }

    private async Task<(DateOnly, decimal)> ValidateProgressAsync(long projectId, ProgressInput i, ProgressRow? current)
    {
        var wbs = await repo.WbsItemAsync(projectId, i.WbsItemId) ?? throw ValidationException.For("wbsItemId", "Hạng mục WBS không thuộc dự án.");
        if (!wbs.IsLeaf) throw ValidationException.For("wbsItemId", "Chỉ báo cáo tiến độ cho hạng mục WBS cấp cuối.");
        if (wbs.Status != "ACTIVE" && current is null) throw ValidationException.For("wbsItemId", "Hạng mục WBS đang ngừng sử dụng.");
        if (current is not null && current.WbsItemId != i.WbsItemId) throw ValidationException.For("wbsItemId", "Không đổi hạng mục của báo cáo.");
        if (i.ProgressPercent is < 0 or > 100) throw ValidationException.For("progressPercent", "Tiến độ lũy kế phải từ 0 đến 100%.");
        var date = NotFuture(i.EntryDate, "entryDate");
        var verified = (await repo.LatestVerifiedAsync(projectId)).FirstOrDefault(x => x.WbsItemId == i.WbsItemId)?.ProgressPercent ?? 0;
        if (i.ProgressPercent < verified)
            throw ValidationException.For("progressPercent", $"Tiến độ lũy kế không được thấp hơn tiến độ đã xác nhận ({verified:0.##}%).");
        if (await repo.LastVerifiedDateAsync(i.WbsItemId) is { } last && date < last)
            throw ValidationException.For("entryDate", $"Ngày báo cáo phải từ {last:dd/MM/yyyy} (ngày xác nhận gần nhất).");
        if (await repo.PendingProgressCountAsync(i.WbsItemId, current?.Id) > 0)
            throw new BusinessRuleException("PROGRESS_PENDING", "Hạng mục đang có báo cáo chưa xác nhận – xử lý báo cáo đó trước.");
        if (i.SiteDiaryId is { } did)
        {
            var d = await repo.DiaryHeadAsync(me.TenantId, me.CompanyId, did);
            if (d is null || d.ProjectId != projectId) throw ValidationException.For("siteDiaryId", "Nhật ký không thuộc dự án.");
        }
        var qty = i.Quantity ?? 0;
        if (qty < 0) throw ValidationException.For("quantity", "Khối lượng không được âm.");
        if (i.BoqItemId is { } bid)
        {
            var boq = await repo.BoqQuantityAsync(me.TenantId, projectId, bid, current?.Id)
                ?? throw ValidationException.For("boqItemId", "Hạng mục BOQ phải thuộc BOQ đã duyệt của dự án.");
            // M-11: a BOQ line mapped to a WBS item is reported on that item only; an unmapped line stays usable on any item (as before)
            if (boq.WbsItemId is { } bw && bw != i.WbsItemId)
                throw ValidationException.For("boqItemId", $"Hạng mục BOQ {boq.ItemNo} thuộc hạng mục WBS khác – chọn đúng hạng mục WBS của dòng BOQ.");
            if (boq.Reported + qty > boq.Quantity)
                throw ValidationException.For("quantity", $"Khối lượng lũy kế {boq.Reported + qty:0.###} vượt khối lượng BOQ {boq.Quantity:0.###} của hạng mục {boq.ItemNo}.");
        }
        else if (qty != 0) throw ValidationException.For("boqItemId", "Chọn hạng mục BOQ khi nhập khối lượng.");
        // D6-04 (BAD-P28): the quantity executed by a subcontractor – only a subcontract of this project that has a line on the BOQ item
        if (i.ContractId is { } cid)
        {
            if (i.BoqItemId is not { } boqItem) throw ValidationException.For("contractId", "Chọn công tác BOQ khi ghi khối lượng theo hợp đồng thầu phụ.");
            var c = await repo.ProgressContractAsync(me.TenantId, me.CompanyId, projectId, cid, boqItem)
                ?? throw ValidationException.For("contractId", "Hợp đồng không thuộc dự án.");
            if (c.ContractType != "SUBCONTRACT" || c.Direction != "COST")
                throw ValidationException.For("contractId", $"Hợp đồng {c.ContractNo} không phải hợp đồng thầu phụ – chỉ ghi khối lượng theo hợp đồng thầu phụ của dự án.");
            if (c.Status is not (ContractStatus.Active or ContractStatus.Completed))
                throw ValidationException.For("contractId", $"Hợp đồng {c.ContractNo} chưa có hiệu lực hoặc đã kết thúc.");
            if (!c.HasLine)
                throw ValidationException.For("contractId", $"Hợp đồng {c.ContractNo} không có dòng cho công tác BOQ đã chọn.");
        }
        AdminService.Optional(i.Note, "note", 2000);
        return (date, qty);
    }

    /// <summary>BUG-08: <paramref name="requireOpen"/> – progress of a project on hold, completed, closed or cancelled cannot change.</summary>
    private async Task<ProgressRow> ProgressAccessAsync(long id, string permission, bool requireOpen = false)
    {
        await authz.EnsurePermissionAsync(permission);
        var row = await repo.ProgressRowAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Báo cáo tiến độ", id);
        await authz.EnsureProjectAccessAsync(row.ProjectId, permission);
        if (requireOpen)
        {
            var p = await repo.ProjectAsync(me.TenantId, me.CompanyId, row.ProjectId) ?? throw new NotFoundException("Dự án", row.ProjectId);
            if (!Open.Contains(p.Status)) throw new BusinessRuleException("PROJECT_NOT_OPEN", "Dự án không ở trạng thái đang thực hiện.");
        }
        return row;
    }

    // ---- site diaries --------------------------------------------------------------------------------------------------------

    public async Task<PagedResult<DiaryListItem>> ListDiariesAsync(long projectId, ListQuery q)
    {
        await ProjectAccessAsync(projectId, Permissions.Project.View);
        return await repo.ListDiariesAsync(projectId, q);
    }

    public async Task<DiaryDetail> GetDiaryAsync(long id)
    {
        var d = await DiaryAccessAsync(id, Permissions.Project.View);
        return await LoadDiaryAsync(d.Id);
    }

    public async Task<DiaryDetail> CreateDiaryAsync(long projectId, DiaryInput input)
    {
        await ProjectAccessAsync(projectId, Permissions.Construction.DiaryManage, requireOpen: true);
        var (clean, lines) = await ValidateDiaryAsync(input);
        // D6-04 (§3.3): no manpower sent → the day's crew attendance (approved or waiting for approval) gives the manpower lines; manual entry stays possible
        if (input.Manpower is null) lines = await repo.AttendanceManpowerAsync(projectId, clean.DiaryDate);
        var equipment = await ValidateDiaryEquipmentAsync(projectId, clean.DiaryDate, clean.Equipment);
        var id = await db.InTransactionAsync(async () =>
        {
            if (await repo.DiaryDateExistsAsync(projectId, clean.DiaryDate, null))
                throw new ConflictException($"Đã có nhật ký ngày {clean.DiaryDate:dd/MM/yyyy}.", "DUPLICATE_DIARY");
            var newId = await repo.InsertDiaryAsync(me.TenantId, me.CompanyId, projectId, clean, lines.Sum(l => l.HeadCount), me.UserId);
            await repo.ReplaceManpowerAsync(me.TenantId, newId, lines, me.UserId);
            await SaveDiaryEquipmentAsync(newId, projectId, clean.DiaryDate, equipment);
            await audit.WriteAsync("CREATE", "ops.SiteDiary", newId, null, clean);
            return newId;
        });
        return await LoadDiaryAsync(id);
    }

    public async Task<DiaryDetail> UpdateDiaryAsync(long id, DiaryInput input)
    {
        var d = await DiaryAccessAsync(id, Permissions.Construction.DiaryManage);
        if (d.Status != DiaryStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ sửa nhật ký ở trạng thái Nháp.");
        var (clean, lines) = await ValidateDiaryAsync(input);
        var equipment = await ValidateDiaryEquipmentAsync(d.ProjectId, clean.DiaryDate, clean.Equipment);
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            if (await repo.DiaryDateExistsAsync(d.ProjectId, clean.DiaryDate, id))
                throw new ConflictException($"Đã có nhật ký ngày {clean.DiaryDate:dd/MM/yyyy}.", "DUPLICATE_DIARY");
            if (!await repo.UpdateDiaryAsync(id, clean, lines.Sum(l => l.HeadCount), rv, me.UserId))
                throw new ConflictException("Nhật ký đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await repo.ReplaceManpowerAsync(me.TenantId, id, lines, me.UserId);
            await SaveDiaryEquipmentAsync(id, d.ProjectId, clean.DiaryDate, equipment);
            await audit.WriteAsync("UPDATE", "ops.SiteDiary", id, d, clean);
        });
        return await LoadDiaryAsync(id);
    }

    public async Task<DiaryDetail> SubmitDiaryAsync(long id)
    {
        var d = await DiaryAccessAsync(id, Permissions.Construction.DiaryManage);
        if (d.Status != DiaryStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Nhật ký không ở trạng thái Nháp.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetDiaryStatusAsync(id, DiaryStatus.Draft, DiaryStatus.Submitted, me.UserId))
                throw new ConflictException("Nhật ký vừa thay đổi trạng thái.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("SUBMIT", "ops.SiteDiary", id, new { d.Status }, new { Status = DiaryStatus.Submitted });
        });
        var project = await repo.ProjectAsync(me.TenantId, me.CompanyId, d.ProjectId);
        if (project?.ManagerUserId is { } pm && pm != me.UserId)
            await notifications.NotifyAsync(me.TenantId, [pm], "DIARY", $"Nhật ký ngày {d.DiaryDate:dd/MM/yyyy} chờ xác nhận", null, "ops.SiteDiary", id);
        return await LoadDiaryAsync(id);
    }

    public async Task<DiaryDetail> ConfirmDiaryAsync(long id)
    {
        var d = await DiaryAccessAsync(id, Permissions.Construction.DiaryConfirm);
        if (d.Status != DiaryStatus.Submitted) throw new BusinessRuleException("INVALID_STATUS", "Nhật ký chưa được gửi xác nhận.");
        if (d.CreatedBy == me.UserId) throw new BusinessRuleException("FOUR_EYES", "Người lập không tự xác nhận nhật ký của mình.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetDiaryStatusAsync(id, DiaryStatus.Submitted, DiaryStatus.Confirmed, me.UserId, confirm: true))
                throw new ConflictException("Nhật ký vừa thay đổi trạng thái.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("CONFIRM", "ops.SiteDiary", id, new { d.Status }, new { Status = DiaryStatus.Confirmed });
        });
        return await LoadDiaryAsync(id);
    }

    public async Task<DiaryDetail> ReturnDiaryAsync(long id, ReasonInput input)
    {
        var d = await DiaryAccessAsync(id, Permissions.Construction.DiaryConfirm);
        var reason = AdminService.Required(input.Reason, "reason", 1000);
        if (d.Status != DiaryStatus.Submitted) throw new BusinessRuleException("INVALID_STATUS", "Nhật ký chưa được gửi xác nhận.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetDiaryStatusAsync(id, DiaryStatus.Submitted, DiaryStatus.Draft, me.UserId))
                throw new ConflictException("Nhật ký vừa thay đổi trạng thái.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("RETURN", "ops.SiteDiary", id, new { d.Status }, new { Status = DiaryStatus.Draft, reason });
        });
        if (d.CreatedBy is { } c)
            await notifications.NotifyAsync(me.TenantId, [c], "DIARY", $"Nhật ký ngày {d.DiaryDate:dd/MM/yyyy} được trả lại", reason, "ops.SiteDiary", id);
        return await LoadDiaryAsync(id);
    }

    /// <summary>W2-08 (D8): equipment assigned to the project on <paramref name="date"/> (default today) – the diary's equipment picker.</summary>
    public async Task<IReadOnlyList<SiteEquipmentDto>> SiteEquipmentAsync(long projectId, DateOnly? date)
    {
        await ProjectAccessAsync(projectId, Permissions.Project.View);
        return await repo.SiteEquipmentAsync(projectId, date ?? clock.Today);
    }

    private async Task<DiaryDetail> LoadDiaryAsync(long id)
    {
        var d = (await repo.DiaryAsync(me.TenantId, id))!;
        var warnings = (d.Equipment ?? []).Where(e => !e.Assigned)
            .Select(e => $"Thiết bị {e.EquipmentCode} – {e.EquipmentName} không có điều động vào dự án ngày {d.DiaryDate:dd/MM/yyyy}.").ToList();
        return d with { Warnings = warnings };
    }

    private sealed record DiaryEquipmentLine(DiaryEquipmentInput Line, EquipmentRef Equipment, long? AssignmentId);

    /// <summary>
    /// W2-08 (D8): structured equipment of a diary (null = unchanged). Equipment without an assignment to the project that day is accepted with a warning;
    /// the day's machine hours (eqp.UsageLog) can only be created for assigned equipment, by someone who manages equipment on the project.
    /// </summary>
    private async Task<IReadOnlyList<DiaryEquipmentLine>?> ValidateDiaryEquipmentAsync(long projectId, DateOnly date, IReadOnlyList<DiaryEquipmentInput>? list)
    {
        if (list is null) return null;
        if (list.Count > 100) throw ValidationException.For("equipment", "Tối đa 100 thiết bị mỗi nhật ký.");
        if (list.Select(l => l.EquipmentId).Distinct().Count() != list.Count) throw ValidationException.For("equipment", "Một thiết bị chỉ ghi một lần trong nhật ký.");
        var result = new List<DiaryEquipmentLine>();
        var canLogUsage = (bool?)null;
        for (var n = 0; n < list.Count; n++)
        {
            var l = list[n];
            var eq = await repo.EquipmentAsync(me.TenantId, me.CompanyId, l.EquipmentId)
                ?? throw ValidationException.For($"equipment[{n}].equipmentId", "Thiết bị không tồn tại.");
            var assignment = await repo.AssignmentOnAsync(eq.Id, projectId, date);
            var clean = l with { Note = AdminService.Optional(l.Note, $"equipment[{n}].note", 500), OperatorName = AdminService.Optional(l.OperatorName, $"equipment[{n}].operatorName", 150) };
            if (l.CreateUsageLog)
            {
                if (assignment is null)
                    throw ValidationException.For($"equipment[{n}].createUsageLog",
                        $"Thiết bị {eq.EquipmentCode} không có điều động vào dự án ngày {date:dd/MM/yyyy} – không ghi được giờ máy.");
                if (l.Hours is not { } h || h < 0 || h > 24) throw ValidationException.For($"equipment[{n}].hours", "Số giờ máy phải từ 0 đến 24.");
                if (l.FuelLiters is < 0 or > 100000) throw ValidationException.For($"equipment[{n}].fuelLiters", "Nhiên liệu không hợp lệ.");
                canLogUsage ??= await authz.HasPermissionAsync(Permissions.Equipment.Manage) && await ProjectScopeAsync(projectId, Permissions.Equipment.Manage);
                if (canLogUsage != true) throw new ForbiddenException("Cần quyền quản lý thiết bị của dự án để ghi giờ máy từ nhật ký.");
            }
            result.Add(new DiaryEquipmentLine(clean, eq, assignment));
        }
        return result;
    }

    private async Task<bool> ProjectScopeAsync(long projectId, string permission)
    {
        try { await authz.EnsureProjectAccessAsync(projectId, permission); return true; }
        catch (ForbiddenException) { return false; }
        catch (NotFoundException) { return false; }
    }

    private async Task SaveDiaryEquipmentAsync(long diaryId, long projectId, DateOnly date, IReadOnlyList<DiaryEquipmentLine>? lines)
    {
        if (lines is null) return;
        await repo.ReplaceDiaryEquipmentAsync(me.TenantId, diaryId, lines.Select(l => (l.Line, l.AssignmentId)).ToList(), me.UserId);
        foreach (var l in lines.Where(l => l.Line.CreateUsageLog))
        {
            // one machine-hours log per equipment, project and day (UX_eqp_UsageLog_1): an existing one is kept, never duplicated
            if (await repo.UsageExistsAsync(l.Equipment.Id, projectId, date)) continue;
            var usageId = await repo.InsertUsageAsync(me.TenantId, l.Equipment.Id, projectId, date, l.Line, me.UserId);
            await audit.WriteAsync("USAGE", "eqp.Equipment", l.Equipment.Id, null,
                new { usageId, UsageDate = date, l.Line.Hours, l.Line.FuelLiters, l.Line.OperatorName, l.Line.Note, siteDiaryId = diaryId });
        }
    }

    private async Task<(DiaryInput, IReadOnlyList<ManpowerInput>)> ValidateDiaryAsync(DiaryInput i)
    {
        NotFuture(i.DiaryDate, "diaryDate");
        if (i.TemperatureC is < -30 or > 60) throw ValidationException.For("temperatureC", "Nhiệt độ không hợp lệ.");
        var lines = new List<ManpowerInput>();
        var list = i.Manpower ?? [];
        if (list.Count > 100) throw ValidationException.For("manpower", "Tối đa 100 dòng nhân lực.");
        for (var n = 0; n < list.Count; n++)
        {
            var m = list[n];
            if (m.HeadCount is < 0 or > 100000) throw ValidationException.For($"manpower[{n}].headCount", "Số người không hợp lệ.");
            if (m.PartnerId is { } p && !await repo.PartnerExistsAsync(me.TenantId, p)) throw ValidationException.For($"manpower[{n}].partnerId", "Đối tác không tồn tại.");
            lines.Add(m with { TradeName = AdminService.Required(m.TradeName, $"manpower[{n}].tradeName", 100) });
        }
        return (i with
        {
            WeatherMorning = AdminService.Optional(i.WeatherMorning, "weatherMorning", 50), WeatherAfternoon = AdminService.Optional(i.WeatherAfternoon, "weatherAfternoon", 50),
            EquipmentSummary = AdminService.Optional(i.EquipmentSummary, "equipmentSummary", 2000), WorkSummary = AdminService.Optional(i.WorkSummary, "workSummary", 20000),
            Issues = AdminService.Optional(i.Issues, "issues", 20000), Instructions = AdminService.Optional(i.Instructions, "instructions", 20000),
        }, lines);
    }

    private async Task<DiaryHead> DiaryAccessAsync(long id, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var d = await repo.DiaryHeadAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Nhật ký công trường", id);
        await authz.EnsureProjectAccessAsync(d.ProjectId, permission);
        return d;
    }

    // ---- quality -------------------------------------------------------------------------------------------------------------

    public async Task<PagedResult<InspectionDto>> ListInspectionsAsync(long projectId, OpsQuery q)
    {
        await ProjectAccessAsync(projectId, Permissions.Project.View);
        return await repo.ListInspectionsAsync(projectId, q);
    }

    public async Task<InspectionDto> CreateInspectionAsync(long projectId, InspectionInput input)
    {
        await ProjectAccessAsync(projectId, Permissions.Construction.QualityManage, requireOpen: true);
        if (!OpsValues.InspectionTypes.Contains(input.InspectionType)) throw ValidationException.For("inspectionType", "Loại kiểm tra không hợp lệ.");
        var date = NotFuture(input.InspectionDate, "inspectionDate");
        var inspector = input.InspectorUserId ?? me.UserId;
        if (!await repo.InternalUserAsync(me.TenantId, inspector)) throw ValidationException.For("inspectorUserId", "Người kiểm tra không hợp lệ.");
        if (input.WbsItemId is { } w && await repo.WbsItemAsync(projectId, w) is not { Status: "ACTIVE" }) throw ValidationException.For("wbsItemId", "Hạng mục WBS không thuộc dự án hoặc đang ngừng sử dụng.");
        if (input.StockDocumentId is { } sd)
        {
            if (input.InspectionType != "MATERIAL_INCOMING") throw ValidationException.For("stockDocumentId", "Chỉ kiểm tra vật liệu đầu vào gắn phiếu nhập.");
            var doc = await repo.StockDocAsync(me.TenantId, me.CompanyId, sd);
            if (doc is null || doc.Value.DocType != StockDocType.Receipt || doc.Value.Status != StockDocStatus.Posted
                || (doc.Value.ProjectId != projectId && doc.Value.WarehouseProjectId != projectId))
                throw ValidationException.For("stockDocumentId", "Phiếu nhập kho đã ghi sổ của dự án không tồn tại.");
        }
        var clean = input with { Findings = AdminService.Optional(input.Findings, "findings", 20000) };
        if (clean.ItpItemId is { } step)
            await holdPoints.ValidateInspectionStepAsync(me.TenantId, me.CompanyId, projectId, clean.InspectionType, clean.WbsItemId, step);
        var id = await db.InTransactionAsync(async () =>
        {
            var no = await numbering.NextAsync("QA_INSPECTION", "KT");
            var newId = await repo.InsertInspectionAsync(me.TenantId, me.CompanyId, projectId, no, clean, date, inspector, me.UserId);
            if (clean.ItpItemId is { } itp) await holdPoints.LinkInspectionAsync(newId, itp); // D6-05 (V127)
            await audit.WriteAsync("CREATE", "ops.QualityInspection", newId, null, clean);
            return newId;
        });
        return (await repo.InspectionAsync(id))!;
    }

    /// <summary>
    /// Records the result; for an incoming-material inspection the receipt's pending QC lines take the outcome (PASSED / CONDITIONAL / FAILED), and a
    /// FAILED receipt's quantity still in the receiving warehouse is put on QC hold (V105).
    /// </summary>
    public async Task<InspectionDto> CompleteInspectionAsync(long id, InspectionResultInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Construction.QualityManage);
        var h = await repo.InspectionHeadAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Phiếu kiểm tra", id);
        await authz.EnsureProjectAccessAsync(h.ProjectId, Permissions.Construction.QualityManage);
        if (h.Status != "DRAFT") throw new BusinessRuleException("INVALID_STATUS", "Phiếu kiểm tra đã hoàn tất.");
        if (!OpsValues.InspectionResults.Contains(input.Result)) throw ValidationException.For("result", "Kết quả không hợp lệ.");
        var findings = AdminService.Optional(input.Findings, "findings", 20000);
        if (input.Result != "PASS" && findings is null) throw ValidationException.For("findings", "Ghi nhận nội dung không đạt / điều kiện.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.CompleteInspectionAsync(id, input.Result, findings, me.UserId)) throw new ConflictException("Phiếu vừa thay đổi trạng thái.", "CONCURRENCY_CONFLICT");
            // Q3: FAIL holds the received quantity still in stock (not issuable); CONDITIONAL is issuable and kept as its own status – the condition is
            // the inspection's findings (required above)
            if (h.StockDocumentId is { } sd)
                await repo.SetReceiptQcAsync(sd, input.Result switch { "FAIL" => Inventory.StockQc.Failed, "CONDITIONAL" => Inventory.StockQc.Conditional, _ => Inventory.StockQc.Passed },
                    me.UserId);
            await audit.WriteAsync("COMPLETE", "ops.QualityInspection", id, new { h.Status }, new { input.Result, findings });
        });
        return (await repo.InspectionAsync(id))!;
    }

    public async Task<PagedResult<NcrDto>> ListNcrsAsync(long projectId, OpsQuery q)
    {
        await ProjectAccessAsync(projectId, Permissions.Project.View);
        return await repo.ListNcrsAsync(projectId, q, clock.Today);
    }

    public async Task<NcrDto> CreateNcrAsync(long projectId, NcrInput input)
    {
        await ProjectAccessAsync(projectId, Permissions.Construction.QualityManage, requireOpen: true);
        if (!OpsValues.NcrSeverities.Contains(input.Severity)) throw ValidationException.For("severity", "Mức độ không hợp lệ.");
        var desc = AdminService.Required(input.Description, "description", 20000);
        long? inspectionWbs = null;
        if (input.InspectionId is { } iid)
        {
            var h = await repo.InspectionHeadAsync(me.TenantId, me.CompanyId, iid);
            if (h is null || h.ProjectId != projectId) throw ValidationException.For("inspectionId", "Phiếu kiểm tra không thuộc dự án.");
            inspectionWbs = h.WbsItemId;
        }
        // BAD-019: the NCR's WBS (of the project, in use); none given → the inspection's (kept even if that item was stopped since)
        if (input.WbsItemId is { } w && await repo.WbsItemAsync(projectId, w) is not { Status: "ACTIVE" })
            throw ValidationException.For("wbsItemId", "Hạng mục WBS không thuộc dự án hoặc đang ngừng sử dụng.");
        input = input with { WbsItemId = input.WbsItemId ?? inspectionWbs };
        if (input.ResponsiblePartnerId is { } p && !await repo.PartnerExistsAsync(me.TenantId, p)) throw ValidationException.For("responsiblePartnerId", "Đối tác không tồn tại.");
        if (input.DueDate is { } due && due < clock.Today) throw ValidationException.For("dueDate", "Hạn khắc phục không được ở quá khứ.");
        var id = await db.InTransactionAsync(async () =>
        {
            var no = await numbering.NextAsync("QA_NCR", "NCR");
            var newId = await repo.InsertNcrAsync(me.TenantId, me.CompanyId, projectId, no, input with { Description = desc }, me.UserId);
            await audit.WriteAsync("CREATE", "ops.NonConformance", newId, null, input);
            return newId;
        });
        return (await repo.NcrAsync(id, clock.Today))!;
    }

    public async Task<NcrDto> SetNcrStatusAsync(long id, StatusInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Construction.QualityManage);
        var h = await repo.NcrHeadAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Báo cáo không phù hợp", id);
        await authz.EnsureProjectAccessAsync(h.ProjectId, Permissions.Construction.QualityManage);
        if (!OpsValues.NcrCanMove(h.Status, input.Status)) throw new BusinessRuleException("INVALID_TRANSITION", "Không chuyển được sang trạng thái này.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetNcrStatusAsync(id, h.Status, input.Status, me.UserId)) throw new ConflictException("NCR vừa thay đổi trạng thái.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("STATUS", "ops.NonConformance", id, new { h.Status }, new { input.Status, input.Note });
        });
        return (await repo.NcrAsync(id, clock.Today))!;
    }

    // ---- safety --------------------------------------------------------------------------------------------------------------

    public async Task<PagedResult<SafetyDto>> ListSafetyAsync(long projectId, OpsQuery q)
    {
        await ProjectAccessAsync(projectId, Permissions.Project.View);
        return await repo.ListSafetyAsync(projectId, q);
    }

    public async Task<SafetyDto> CreateSafetyAsync(long projectId, SafetyInput input)
    {
        await ProjectAccessAsync(projectId, Permissions.Construction.SafetyManage, requireOpen: true);
        if (!OpsValues.SafetyTypes.Contains(input.RecordType)) throw ValidationException.For("recordType", "Loại hồ sơ không hợp lệ.");
        if (input.Severity is not null && !OpsValues.SafetySeverities.Contains(input.Severity)) throw ValidationException.For("severity", "Mức độ không hợp lệ.");
        if (input.RecordType == "VIOLATION" && input.Severity is null) throw ValidationException.For("severity", "Vi phạm phải có mức độ.");
        if (input.ResponsiblePartnerId is { } p && !await repo.PartnerExistsAsync(me.TenantId, p)) throw ValidationException.For("responsiblePartnerId", "Đối tác không tồn tại.");
        var date = NotFuture(input.RecordDate, "recordDate");
        var clean = input with
        {
            Description = AdminService.Required(input.Description, "description", 20000), CorrectiveAction = AdminService.Optional(input.CorrectiveAction, "correctiveAction", 20000),
        };
        // trainings, toolbox talks and permits are records; inspections and violations stay open until their corrective action is closed
        var status = input.RecordType is "VIOLATION" or "INSPECTION" ? "OPEN" : "CLOSED";
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertSafetyAsync(me.TenantId, me.CompanyId, projectId, clean, date, status, me.UserId);
            await audit.WriteAsync("CREATE", "ops.SafetyRecord", newId, null, clean);
            return newId;
        });
        return (await repo.SafetyAsync(id))!;
    }

    public async Task<SafetyDto> CloseSafetyAsync(long id, CloseSafetyInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Construction.SafetyManage);
        var h = await repo.SafetyHeadAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Hồ sơ an toàn", id);
        await authz.EnsureProjectAccessAsync(h.ProjectId, Permissions.Construction.SafetyManage);
        if (h.Status != "OPEN") throw new BusinessRuleException("INVALID_STATUS", "Hồ sơ đã đóng.");
        var action = AdminService.Required(input.CorrectiveAction, "correctiveAction", 20000);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.CloseSafetyAsync(id, action, me.UserId)) throw new ConflictException("Hồ sơ vừa thay đổi trạng thái.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("CLOSE", "ops.SafetyRecord", id, new { h.Status }, new { Status = "CLOSED", action });
        });
        return (await repo.SafetyAsync(id))!;
    }

    // ---- incidents -----------------------------------------------------------------------------------------------------------

    public async Task<PagedResult<IncidentDto>> ListIncidentsAsync(long projectId, OpsQuery q)
    {
        await ProjectAccessAsync(projectId, Permissions.Project.View);
        return await repo.ListIncidentsAsync(projectId, q);
    }

    public async Task<IncidentDto> ReportIncidentAsync(long projectId, IncidentInput input)
    {
        var project = await ProjectAccessAsync(projectId, Permissions.Construction.IncidentReport);
        if (!OpsValues.IncidentTypes.Contains(input.IncidentType)) throw ValidationException.For("incidentType", "Loại sự cố không hợp lệ.");
        if (!OpsValues.IncidentSeverities.Contains(input.Severity)) throw ValidationException.For("severity", "Mức độ không hợp lệ.");
        if (input.IncidentAt > clock.UtcNow.AddMinutes(5)) throw ValidationException.For("incidentAt", "Thời điểm sự cố không được ở tương lai.");
        if (input.InjuredCount is < 0 or > 10000) throw ValidationException.For("injuredCount", "Số người bị thương không hợp lệ.");
        var clean = input with { Description = AdminService.Required(input.Description, "description", 20000), Location = AdminService.Optional(input.Location, "location", 255) };
        var id = await db.InTransactionAsync(async () =>
        {
            var no = await numbering.NextAsync("INCIDENT", "SC");
            var newId = await repo.InsertIncidentAsync(me.TenantId, me.CompanyId, projectId, no, clean, me.UserId);
            await audit.WriteAsync("REPORT", "ops.Incident", newId, null, clean);
            return newId;
        });
        var dto = (await repo.IncidentAsync(id))!;
        if ((input.Severity is "HIGH" or "CRITICAL" || input.InjuredCount > 0) && project.ManagerUserId is { } pm && pm != me.UserId)
            await notifications.NotifyAsync(me.TenantId, [pm], "INCIDENT", $"Sự cố {dto.IncidentNo} mức {input.Severity}", clean.Description, "ops.Incident", id);
        return dto;
    }

    public async Task<IncidentDto> SetIncidentStatusAsync(long id, IncidentStatusInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Construction.SafetyManage);
        var h = await repo.IncidentHeadAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Sự cố", id);
        await authz.EnsureProjectAccessAsync(h.ProjectId, Permissions.Construction.SafetyManage);
        if (!OpsValues.IncidentCanMove(h.Status, input.Status)) throw new BusinessRuleException("INVALID_TRANSITION", "Không chuyển được sang trạng thái này.");
        var root = AdminService.Optional(input.RootCause, "rootCause", 20000) ?? h.RootCause;
        var action = AdminService.Optional(input.CorrectiveAction, "correctiveAction", 20000) ?? h.CorrectiveAction;
        if (input.Status == "RESOLVED" && (root is null || action is null))
            throw ValidationException.For("rootCause", "Ghi nguyên nhân và biện pháp khắc phục trước khi chuyển Đã xử lý.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetIncidentStatusAsync(id, h.Status, input.Status, root, action, me.UserId))
                throw new ConflictException("Sự cố vừa thay đổi trạng thái.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("STATUS", "ops.Incident", id, new { h.Status }, new { input.Status, root, action });
        });
        return (await repo.IncidentAsync(id))!;
    }
}

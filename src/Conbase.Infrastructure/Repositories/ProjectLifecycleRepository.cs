using Conbase.Application.Abstractions;
using Conbase.Application.Construction;
using Conbase.Application.Projects;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Repositories;

/// <summary>
/// D6-03 (V123, V124): change requests, baseline approval, weekly plan, configurable close checks, closeout checklists and handovers.
/// The WBS is written only when an approved change request is applied (under the WBS lock taken by the caller). SQL Server 2014 compatible.
/// </summary>
public sealed class ProjectLifecycleRepository(IDbSession db) : RepositoryBase(db), IProjectLifecycleRepository
{
    public Task<LifecycleProject?> ProjectAsync(long tenantId, long projectId) => FirstAsync<LifecycleProject?>("""
        SELECT Id, CompanyId, ProjectCode, ProjectName, Status, BranchId, ProjectManagerUserId FROM prj.Project
        WHERE TenantId = @tenantId AND Id = @projectId AND IsDeleted = 0
        """, new { tenantId, projectId });

    public async Task<IReadOnlyList<LifecycleWbs>> WbsAsync(long projectId) => (await QueryAsync<LifecycleWbs>("""
        SELECT Id, ParentId, WbsCode, WbsName, PlannedStart, PlannedEnd, Weight, Status FROM prj.WbsItem WHERE ProjectId = @projectId ORDER BY WbsCode
        """, new { projectId })).ToList();

    // ---------------------------------------------------------------------------------------------------------------------- close checks
    private sealed record ConfiguredCounts(int Incidents, int CostSettlements, int CloseoutOpen, int CloseoutItems);

    private const string CloseoutOpenWhere = """
        c.ProjectId = @projectId AND c.IsDeleted = 0 AND i.IsDeleted = 0 AND i.IsRequired = 1 AND i.Status <> N'APPROVED'
        """;

    public async Task<IReadOnlyList<(string Kind, int Count)>> ConfiguredOpenCountsAsync(long projectId, IReadOnlyCollection<string> kinds)
    {
        var c = await FirstAsync<ConfiguredCounts>($"""
            SELECT
                (SELECT COUNT(*) FROM ops.Incident WHERE ProjectId = @projectId AND IsDeleted = 0 AND Status <> N'CLOSED') AS Incidents,
                (SELECT COUNT(*) FROM fin.CostSettlement WHERE ProjectId = @projectId AND Status IN (N'DRAFT', N'PENDING_APPROVAL', N'REOPEN_PENDING')) AS CostSettlements,
                (SELECT COUNT(*) FROM prj.CloseoutChecklistItem i JOIN prj.CloseoutChecklist c ON c.Id = i.ChecklistId WHERE {CloseoutOpenWhere}) AS CloseoutOpen,
                (SELECT COUNT(*) FROM prj.CloseoutChecklistItem i JOIN prj.CloseoutChecklist c ON c.Id = i.ChecklistId
                  WHERE c.ProjectId = @projectId AND c.IsDeleted = 0 AND i.IsDeleted = 0) AS CloseoutItems
            """, new { projectId }) ?? new ConfiguredCounts(0, 0, 0, 0);
        var all = new Dictionary<string, int>
        {
            ["incidents"] = c.Incidents, ["costSettlements"] = c.CostSettlements,
            // no project checklist (or an empty one) counts as "closeout documents not complete"
            ["closeout"] = c.CloseoutItems == 0 ? 1 : c.CloseoutOpen,
        };
        return kinds.Where(all.ContainsKey).Select(k => (k, all[k])).ToList();
    }

    public async Task<IReadOnlyList<ProjectOpenItem>> ConfiguredOpenItemsAsync(long projectId, IReadOnlyCollection<string> kinds)
    {
        // the first 20 of each kind; "|" is the separator of the error details, never part of a number / name
        using var g = await MultiAsync($"""
            SELECT TOP 20 N'incidents' AS Kind, Id, REPLACE(IncidentNo, N'|', N'/') AS DocNo, Status FROM ops.Incident
            WHERE ProjectId = @projectId AND IsDeleted = 0 AND Status <> N'CLOSED' ORDER BY Id;
            SELECT TOP 20 N'costSettlements' AS Kind, Id, REPLACE(SettlementNo, N'|', N'/') AS DocNo, Status FROM fin.CostSettlement
            WHERE ProjectId = @projectId AND Status IN (N'DRAFT', N'PENDING_APPROVAL', N'REOPEN_PENDING') ORDER BY Id;
            SELECT TOP 20 N'closeout' AS Kind, i.Id, REPLACE(LEFT(c.ChecklistName + N' – ' + i.ItemName, 300), N'|', N'/') AS DocNo, i.Status
            FROM prj.CloseoutChecklistItem i JOIN prj.CloseoutChecklist c ON c.Id = i.ChecklistId
            WHERE {CloseoutOpenWhere} ORDER BY c.Id, i.SortOrder, i.Id;
            """, new { projectId });
        var list = new List<ProjectOpenItem>();
        list.AddRange(await g.ReadAsync<ProjectOpenItem>());
        list.AddRange(await g.ReadAsync<ProjectOpenItem>());
        var closeout = (await g.ReadAsync<ProjectOpenItem>()).ToList();
        if (kinds.Contains("closeout") && closeout.Count == 0)
            closeout.Add(new ProjectOpenItem("closeout", 0, "Chưa lập checklist hồ sơ hoàn công", "MISSING"));
        list.AddRange(closeout);
        return list.Where(i => kinds.Contains(i.Kind)).ToList();
    }

    // ---------------------------------------------------------------------------------------------------------------------- change requests
    private static readonly string CrSelect = $"""
        SELECT r.Id, r.ProjectId, r.RequestNo, r.Title, r.Reason, r.VariationId, v.VariationNo, v.Status AS VariationStatus, r.Status, r.WorkflowInstanceId,
               r.SubmittedAt, r.ApprovedAt, r.CreatedAt, u.FullName AS CreatedByName,
               (SELECT COUNT(*) FROM prj.ChangeRequestItem i WHERE i.ChangeRequestId = r.Id) AS ItemCount,
               ISNULL((SELECT SUM(i.EstimatedCost) FROM prj.ChangeRequestItem i WHERE i.ChangeRequestId = r.Id), 0) AS EstimatedCostTotal,
               {RowVersionB64("r.RowVersion")} AS RowVersion
        FROM prj.ChangeRequest r LEFT JOIN ctr.Variation v ON v.Id = r.VariationId LEFT JOIN core.AppUser u ON u.Id = r.CreatedBy
        """;

    public async Task<IReadOnlyList<ChangeRequestDto>> ChangeRequestsAsync(long projectId) =>
        (await QueryAsync<ChangeRequestDto>(CrSelect + " WHERE r.ProjectId = @projectId ORDER BY r.Id DESC", new { projectId })).ToList();

    public Task<ChangeRequestDto?> ChangeRequestAsync(long tenantId, long id) =>
        FirstAsync<ChangeRequestDto?>(CrSelect + " WHERE r.TenantId = @tenantId AND r.Id = @id", new { tenantId, id });

    public async Task<IReadOnlyList<ChangeRequestItemDto>> ChangeRequestItemsAsync(long changeRequestId) => (await QueryAsync<ChangeRequestItemDto>("""
        SELECT i.Id, i.WbsItemId, w.WbsCode, w.WbsName, i.SortOrder, i.OldStart, i.OldEnd, i.OldWeight, i.NewStart, i.NewEnd, i.NewWeight, i.Unit,
               i.OldQuantity, i.NewQuantity, i.EstimatedCost, i.Note
        FROM prj.ChangeRequestItem i JOIN prj.WbsItem w ON w.Id = i.WbsItemId
        WHERE i.ChangeRequestId = @changeRequestId ORDER BY i.SortOrder, i.Id
        """, new { changeRequestId })).ToList();

    private sealed record VariationRow(long ProjectId, string VariationNo, string Status);

    public async Task<(long ProjectId, string VariationNo, string Status)?> VariationAsync(long tenantId, long id) =>
        await FirstAsync<VariationRow?>("SELECT ProjectId, VariationNo, Status FROM ctr.Variation WHERE TenantId = @tenantId AND Id = @id AND IsDeleted = 0",
            new { tenantId, id }) is { } v ? (v.ProjectId, v.VariationNo, v.Status) : null;

    public Task<long> InsertChangeRequestAsync(long tenantId, long companyId, long projectId, string requestNo, string title, string? reason, long? variationId,
        long userId) => ScalarAsync<long>("""
        INSERT prj.ChangeRequest(TenantId, CompanyId, ProjectId, RequestNo, Title, Reason, VariationId, CreatedBy)
        OUTPUT inserted.Id VALUES (@tenantId, @companyId, @projectId, @requestNo, @title, @reason, @variationId, @userId)
        """, new { tenantId, companyId, projectId, requestNo, title, reason, variationId, userId });

    public async Task<bool> UpdateChangeRequestAsync(long id, string title, string? reason, long? variationId, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE prj.ChangeRequest SET Title = @title, Reason = @reason, VariationId = @variationId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'DRAFT' AND RowVersion = @rowVersion
            """, new { id, title, reason, variationId, rowVersion, userId }) == 1;

    public async Task ReplaceChangeRequestItemsAsync(long id, IReadOnlyList<ChangeRequestItemRow> items)
    {
        await ExecAsync("DELETE prj.ChangeRequestItem WHERE ChangeRequestId = @id", new { id });
        if (items.Count == 0) return;
        await ExecAsync("""
            INSERT prj.ChangeRequestItem(ChangeRequestId, WbsItemId, SortOrder, OldStart, OldEnd, OldWeight, NewStart, NewEnd, NewWeight, Unit, OldQuantity,
                NewQuantity, EstimatedCost, Note)
            VALUES (@ChangeRequestId, @WbsItemId, @SortOrder, @OldStart, @OldEnd, @OldWeight, @NewStart, @NewEnd, @NewWeight, @Unit, @OldQuantity,
                @NewQuantity, @EstimatedCost, @Note)
            """, items.Select(i => new
        {
            ChangeRequestId = id, i.WbsItemId, i.SortOrder, i.OldStart, i.OldEnd, i.OldWeight, i.NewStart, i.NewEnd, i.NewWeight, i.Unit, i.OldQuantity,
            i.NewQuantity, i.EstimatedCost, i.Note,
        }).ToList());
    }

    public async Task<bool> SubmitChangeRequestAsync(long id, byte[] rowVersion, long workflowInstanceId, long userId) => await ExecAsync("""
        UPDATE prj.ChangeRequest SET Status = N'PENDING', WorkflowInstanceId = @workflowInstanceId, SubmittedAt = SYSUTCDATETIME(),
            UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @id AND Status = N'DRAFT' AND RowVersion = @rowVersion
        """, new { id, rowVersion, workflowInstanceId, userId }) == 1;

    public async Task<bool> CancelChangeRequestAsync(long id, byte[] rowVersion, long userId) => await ExecAsync("""
        UPDATE prj.ChangeRequest SET Status = N'CANCELLED', CancelledAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @id AND Status = N'DRAFT' AND RowVersion = @rowVersion
        """, new { id, rowVersion, userId }) == 1;

    public async Task<bool> SetChangeRequestStatusAsync(long id, string from, string to, long userId) => await ExecAsync("""
        UPDATE prj.ChangeRequest SET Status = @to, ApprovedAt = CASE WHEN @to = N'APPROVED' THEN SYSUTCDATETIME() ELSE ApprovedAt END,
            UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @id AND Status = @from
        """, new { id, from, to, userId = NullIfZero(userId) }) == 1;

    public async Task<IReadOnlyList<(long WbsItemId, string RequestNo)>> PendingWbsItemsAsync(long projectId, long excludeId) =>
        (await QueryAsync<(long, string)>("""
            SELECT i.WbsItemId, r.RequestNo FROM prj.ChangeRequest r WITH (UPDLOCK, HOLDLOCK)
            JOIN prj.ChangeRequestItem i ON i.ChangeRequestId = r.Id
            WHERE r.ProjectId = @projectId AND r.Status = N'PENDING' AND r.Id <> @excludeId
            """, new { projectId, excludeId })).ToList();

    public Task ApplyToWbsAsync(long wbsItemId, DateOnly? start, DateOnly? end, decimal weight, long userId) => ExecAsync("""
        UPDATE prj.WbsItem SET PlannedStart = @start, PlannedEnd = @end, Weight = @weight, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @wbsItemId
        """, new { wbsItemId, start, end, weight, userId = NullIfZero(userId) });

    // ---------------------------------------------------------------------------------------------------------------------- baselines
    public Task<BaselineHead?> BaselineAsync(long tenantId, long id) => FirstAsync<BaselineHead?>("""
        SELECT Id, ProjectId, BaselineNo, BaselineName, Status, IsCurrent, WorkflowInstanceId FROM prj.WbsBaseline WHERE TenantId = @tenantId AND Id = @id
        """, new { tenantId, id });

    public async Task<bool> SubmitBaselineAsync(long id, long workflowInstanceId, long userId) => await ExecAsync("""
        UPDATE prj.WbsBaseline SET Status = N'PENDING', WorkflowInstanceId = @workflowInstanceId, SubmittedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(),
            UpdatedBy = @userId
        WHERE Id = @id AND Status = N'DRAFT'
        """, new { id, workflowInstanceId, userId }) == 1;

    public async Task<bool> SetBaselineStatusAsync(long id, string from, string to, long userId) => await ExecAsync("""
        UPDATE prj.WbsBaseline SET Status = @to, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @id AND Status = @from
        """, new { id, from, to, userId = NullIfZero(userId) }) == 1;

    public async Task<bool> ApproveBaselineAsync(long projectId, long id, long userId) => await ScalarAsync<int>("""
        IF EXISTS (SELECT 1 FROM prj.WbsBaseline WITH (UPDLOCK, HOLDLOCK) WHERE Id = @id AND ProjectId = @projectId AND Status = N'PENDING')
        BEGIN
            UPDATE prj.WbsBaseline SET IsCurrent = 0, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE ProjectId = @projectId AND IsCurrent = 1;
            UPDATE prj.WbsBaseline SET Status = N'APPROVED', IsCurrent = 1, ApprovedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id;
            SELECT 1;
        END
        ELSE SELECT 0;
        """, new { projectId, id, userId = NullIfZero(userId) }) == 1;

    public Task<WbsBaselineDto?> CurrentBaselineAsync(long projectId) =>
        FirstAsync<WbsBaselineDto?>(WbsBuilderRepository.BaselineSelect + " AND b.IsCurrent = 1", new { projectId });

    public async Task<IReadOnlyList<VarianceRow>> VarianceRowsAsync(long projectId, long baselineId) => (await QueryAsync<VarianceRow>("""
        SELECT w.Id AS WbsItemId, w.WbsCode, w.WbsName, bi.PlannedStart AS BaselineStart, bi.PlannedEnd AS BaselineEnd, w.PlannedStart, w.PlannedEnd,
               w.ActualStart, w.ActualEnd, w.ProgressPercent,
               CAST(CASE WHEN bi.Id IS NULL THEN 0 ELSE 1 END AS bit) AS InBaseline,
               CAST(CASE WHEN EXISTS (SELECT 1 FROM prj.WbsItem c WHERE c.ParentId = w.Id) THEN 0 ELSE 1 END AS bit) AS IsLeaf
        FROM prj.WbsItem w
        LEFT JOIN prj.WbsBaselineItem bi ON bi.BaselineId = @baselineId AND bi.WbsItemId = w.Id
        WHERE w.ProjectId = @projectId
        ORDER BY w.WbsCode
        """, new { projectId, baselineId })).ToList();

    // ---------------------------------------------------------------------------------------------------------------------- weekly plan
    public async Task<IReadOnlyList<WeeklyPlanTask>> WeeklyTasksAsync(long tenantId, long projectId, DateOnly from, DateOnly to, DateOnly today) =>
        (await QueryAsync<WeeklyPlanTask>("""
            SELECT t.Id, t.TaskNo, t.Title, t.WbsItemId, w.WbsCode, t.AssigneeUserId, u.FullName AS AssigneeName, t.StartDate, t.DueDate, t.Status, t.StatusCode,
                   s.StatusName, CAST(t.ProgressPercent AS decimal(9,4)) AS ProgressPercent, t.IsMilestone,
                   CAST(CASE WHEN t.DueDate < @today AND t.Status NOT IN (N'DONE', N'CANCELLED') THEN 1 ELSE 0 END AS bit) AS Overdue
            FROM prj.ProjectTask t
            LEFT JOIN prj.WbsItem w ON w.Id = t.WbsItemId
            LEFT JOIN core.AppUser u ON u.Id = t.AssigneeUserId
            LEFT JOIN prj.TaskStatus s ON s.TenantId = t.TenantId AND s.StatusCode = t.StatusCode
            WHERE t.TenantId = @tenantId AND t.ProjectId = @projectId AND t.IsDeleted = 0 AND t.Status <> N'CANCELLED'
              AND ((t.StartDate IS NOT NULL AND t.StartDate <= @to AND ISNULL(t.DueDate, t.StartDate) >= @from)
                   OR (t.StartDate IS NULL AND t.DueDate BETWEEN @from AND @to))
            ORDER BY ISNULL(t.StartDate, t.DueDate), t.DueDate, t.Id
            """, new { tenantId, projectId, from, to, today })).ToList();

    // ---------------------------------------------------------------------------------------------------------------------- closeout
    private static readonly string ChecklistSelect = $"""
        SELECT c.Id, c.ProjectId, c.SourceChecklistId, c.ChecklistName, c.Description, c.CreatedAt, u.FullName AS CreatedByName,
               {RowVersionB64("c.RowVersion")} AS RowVersion
        FROM prj.CloseoutChecklist c LEFT JOIN core.AppUser u ON u.Id = c.CreatedBy
        WHERE c.IsDeleted = 0
        """;

    public async Task<IReadOnlyList<CloseoutChecklistDto>> TemplatesAsync(long tenantId, long companyId) => (await QueryAsync<CloseoutChecklistDto>(
        ChecklistSelect + " AND c.TenantId = @tenantId AND c.CompanyId = @companyId AND c.ProjectId IS NULL ORDER BY c.ChecklistName, c.Id",
        new { tenantId, companyId })).ToList();

    public async Task<IReadOnlyList<CloseoutChecklistDto>> ProjectChecklistsAsync(long projectId) => (await QueryAsync<CloseoutChecklistDto>(
        ChecklistSelect + " AND c.ProjectId = @projectId ORDER BY c.Id", new { projectId })).ToList();

    public Task<CloseoutChecklistDto?> ChecklistAsync(long tenantId, long id) =>
        FirstAsync<CloseoutChecklistDto?>(ChecklistSelect + " AND c.TenantId = @tenantId AND c.Id = @id", new { tenantId, id });

    public Task<long?> ChecklistCompanyAsync(long id) => FirstAsync<long?>("SELECT CompanyId FROM prj.CloseoutChecklist WHERE Id = @id", new { id });

    public async Task<IReadOnlyList<CloseoutItemDto>> ChecklistItemsAsync(IReadOnlyCollection<long> checklistIds)
    {
        if (checklistIds.Count == 0) return [];
        return (await QueryAsync<CloseoutItemDto>($"""
            SELECT i.Id, i.ChecklistId, i.ItemName, i.Description, i.IsRequired, i.SortOrder, i.WbsItemId, w.WbsCode, i.DocumentId, d.DocumentNo,
                   d.Title AS DocumentTitle, i.Status, i.StatusNote, i.SubmittedAt, i.ApprovedAt, {RowVersionB64("i.RowVersion")} AS RowVersion
            FROM prj.CloseoutChecklistItem i
            LEFT JOIN prj.WbsItem w ON w.Id = i.WbsItemId
            LEFT JOIN doc.Document d ON d.Id = i.DocumentId
            WHERE i.ChecklistId IN @checklistIds AND i.IsDeleted = 0
            ORDER BY i.ChecklistId, i.SortOrder, i.Id
            """, new { checklistIds })).ToList();
    }

    public async Task<CloseoutItemDto?> ChecklistItemAsync(long checklistId, long itemId) =>
        (await ChecklistItemsAsync([checklistId])).FirstOrDefault(i => i.Id == itemId);

    public Task<long> InsertChecklistAsync(long tenantId, long companyId, long? projectId, long? sourceId, string name, string? description, long userId) =>
        ScalarAsync<long>("""
            INSERT prj.CloseoutChecklist(TenantId, CompanyId, ProjectId, SourceChecklistId, ChecklistName, Description, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @companyId, @projectId, @sourceId, @name, @description, @userId)
            """, new { tenantId, companyId, projectId, sourceId, name, description, userId });

    public async Task<bool> UpdateChecklistAsync(long id, string name, string? description, byte[] rowVersion, long userId) => await ExecAsync("""
        UPDATE prj.CloseoutChecklist SET ChecklistName = @name, Description = @description, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @id AND IsDeleted = 0 AND RowVersion = @rowVersion
        """, new { id, name, description, rowVersion, userId }) == 1;

    public Task SoftDeleteChecklistAsync(long id, long userId) => ExecAsync("""
        UPDATE prj.CloseoutChecklist SET IsDeleted = 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @id AND IsDeleted = 0
        """, new { id, userId });

    public Task<long> InsertChecklistItemAsync(long checklistId, CloseoutItemInput i, int sortOrder, long userId) => ScalarAsync<long>("""
        INSERT prj.CloseoutChecklistItem(ChecklistId, ItemName, Description, IsRequired, SortOrder, WbsItemId, CreatedBy)
        OUTPUT inserted.Id VALUES (@checklistId, @ItemName, @Description, @IsRequired, @sortOrder, @WbsItemId, @userId)
        """, new { checklistId, i.ItemName, i.Description, i.IsRequired, sortOrder, i.WbsItemId, userId });

    public Task SoftDeleteChecklistItemsAsync(long checklistId, long userId) => ExecAsync("""
        UPDATE prj.CloseoutChecklistItem SET IsDeleted = 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE ChecklistId = @checklistId AND IsDeleted = 0
        """, new { checklistId, userId });

    public Task CopyChecklistItemsAsync(long fromChecklistId, long toChecklistId, long userId) => ExecAsync("""
        INSERT prj.CloseoutChecklistItem(ChecklistId, ItemName, Description, IsRequired, SortOrder, CreatedBy)
        SELECT @toChecklistId, ItemName, Description, IsRequired, SortOrder, @userId FROM prj.CloseoutChecklistItem
        WHERE ChecklistId = @fromChecklistId AND IsDeleted = 0 ORDER BY SortOrder, Id
        """, new { fromChecklistId, toChecklistId, userId });

    public async Task<bool> UpdateChecklistItemAsync(long itemId, CloseoutItemInput i, int sortOrder, byte[] rowVersion, long userId) => await ExecAsync("""
        UPDATE prj.CloseoutChecklistItem SET ItemName = @ItemName, Description = @Description, IsRequired = @IsRequired, SortOrder = @sortOrder,
            WbsItemId = @WbsItemId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @itemId AND IsDeleted = 0 AND RowVersion = @rowVersion
        """, new { itemId, i.ItemName, i.Description, i.IsRequired, sortOrder, i.WbsItemId, rowVersion, userId }) == 1;

    public async Task<bool> SetChecklistItemStatusAsync(long itemId, string from, string to, long? documentId, string? note, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE prj.CloseoutChecklistItem SET Status = @to, DocumentId = @documentId, StatusNote = @note,
                SubmittedAt = CASE WHEN @to = N'SUBMITTED' AND @from = N'NOT_SUBMITTED' THEN SYSUTCDATETIME() WHEN @to = N'NOT_SUBMITTED' THEN NULL ELSE SubmittedAt END,
                ApprovedAt = CASE WHEN @to = N'APPROVED' THEN SYSUTCDATETIME() ELSE NULL END,
                UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @itemId AND IsDeleted = 0 AND Status = @from AND RowVersion = @rowVersion
            """, new { itemId, from, to, documentId, note, rowVersion, userId }) == 1;

    public async Task<bool> DeleteChecklistItemAsync(long itemId, byte[] rowVersion, long userId) => await ExecAsync("""
        UPDATE prj.CloseoutChecklistItem SET IsDeleted = 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @itemId AND IsDeleted = 0 AND Status = N'NOT_SUBMITTED' AND RowVersion = @rowVersion
        """, new { itemId, rowVersion, userId }) == 1;

    public Task<CloseoutDocument?> DocumentAsync(long tenantId, long id) => FirstAsync<CloseoutDocument?>("""
        SELECT Id, CompanyId, ProjectId, Category, DocumentNo, Title FROM doc.Document WHERE TenantId = @tenantId AND Id = @id AND IsDeleted = 0
        """, new { tenantId, id });

    // ---------------------------------------------------------------------------------------------------------------------- handover
    private static readonly string HandoverSelect = $"""
        SELECT h.Id, h.ProjectId, h.HandoverNo, h.Title, h.WbsItemId, w.WbsCode, w.WbsName, h.HandoverDate, h.ReceiverName, h.ReceiverPartnerId,
               pt.PartnerName AS ReceiverPartnerName, h.WarrantyMonths, h.WarrantyEndDate, h.MilestoneId, m.MilestoneName, m.Status AS MilestoneStatus,
               h.PortalApprovalId, a.ApprovalNo AS PortalApprovalNo, a.Status AS PortalApprovalStatus, h.Status, h.Note, h.ConfirmedAt, h.WarrantyRemindedOn,
               h.CreatedAt, u.FullName AS CreatedByName, {RowVersionB64("h.RowVersion")} AS RowVersion
        FROM prj.Handover h
        LEFT JOIN prj.WbsItem w ON w.Id = h.WbsItemId
        LEFT JOIN core.Partner pt ON pt.Id = h.ReceiverPartnerId
        LEFT JOIN prj.Milestone m ON m.Id = h.MilestoneId
        LEFT JOIN cpt.Approval a ON a.Id = h.PortalApprovalId
        LEFT JOIN core.AppUser u ON u.Id = h.CreatedBy
        """;

    public async Task<IReadOnlyList<HandoverDto>> HandoversAsync(long projectId) =>
        (await QueryAsync<HandoverDto>(HandoverSelect + " WHERE h.ProjectId = @projectId ORDER BY h.HandoverDate DESC, h.Id DESC", new { projectId })).ToList();

    public Task<HandoverDto?> HandoverAsync(long tenantId, long id) =>
        FirstAsync<HandoverDto?>(HandoverSelect + " WHERE h.TenantId = @tenantId AND h.Id = @id", new { tenantId, id });

    public Task<HandoverLink?> MilestoneAsync(long tenantId, long id) => FirstAsync<HandoverLink?>("""
        SELECT ProjectId, MilestoneType AS Kind, Status, MilestoneName AS Label FROM prj.Milestone WHERE TenantId = @tenantId AND Id = @id
        """, new { tenantId, id });

    public Task<HandoverLink?> PortalApprovalAsync(long tenantId, long id) => FirstAsync<HandoverLink?>("""
        SELECT ProjectId, RequestType AS Kind, Status, ApprovalNo AS Label FROM cpt.Approval WHERE TenantId = @tenantId AND Id = @id
        """, new { tenantId, id });

    public async Task<bool> PartnerExistsAsync(long tenantId, long id) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM core.Partner WHERE TenantId = @tenantId AND Id = @id AND IsDeleted = 0", new { tenantId, id }) > 0;

    public Task<long> InsertHandoverAsync(long tenantId, long companyId, long projectId, string no, HandoverInput i, DateOnly? warrantyEnd, long userId) =>
        ScalarAsync<long>("""
            INSERT prj.Handover(TenantId, CompanyId, ProjectId, HandoverNo, Title, WbsItemId, HandoverDate, ReceiverName, ReceiverPartnerId, WarrantyMonths,
                WarrantyEndDate, MilestoneId, PortalApprovalId, Note, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @projectId, @no, @Title, @WbsItemId, @HandoverDate, @ReceiverName, @ReceiverPartnerId, @WarrantyMonths,
                @warrantyEnd, @MilestoneId, @PortalApprovalId, @Note, @userId)
            """, new
        {
            tenantId, companyId, projectId, no, i.Title, i.WbsItemId, i.HandoverDate, i.ReceiverName, i.ReceiverPartnerId, i.WarrantyMonths, warrantyEnd,
            i.MilestoneId, i.PortalApprovalId, i.Note, userId,
        });

    public async Task<bool> UpdateHandoverAsync(long id, HandoverInput i, DateOnly? warrantyEnd, byte[] rowVersion, long userId) => await ExecAsync("""
        UPDATE prj.Handover SET Title = @Title, WbsItemId = @WbsItemId, HandoverDate = @HandoverDate, ReceiverName = @ReceiverName,
            ReceiverPartnerId = @ReceiverPartnerId, WarrantyMonths = @WarrantyMonths, WarrantyEndDate = @warrantyEnd, MilestoneId = @MilestoneId,
            PortalApprovalId = @PortalApprovalId, Note = @Note, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @id AND Status = N'DRAFT' AND RowVersion = @rowVersion
        """, new
    {
        id, i.Title, i.WbsItemId, i.HandoverDate, i.ReceiverName, i.ReceiverPartnerId, i.WarrantyMonths, warrantyEnd, i.MilestoneId, i.PortalApprovalId,
        i.Note, rowVersion, userId,
    }) == 1;

    public async Task<bool> SetHandoverStatusAsync(long id, string from, string to, byte[] rowVersion, long userId) => await ExecAsync("""
        UPDATE prj.Handover SET Status = @to,
            ConfirmedAt = CASE WHEN @to = N'CONFIRMED' THEN SYSUTCDATETIME() ELSE ConfirmedAt END,
            CancelledAt = CASE WHEN @to = N'CANCELLED' THEN SYSUTCDATETIME() ELSE CancelledAt END,
            UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE Id = @id AND Status = @from AND RowVersion = @rowVersion
        """, new { id, from, to, rowVersion, userId }) == 1;

    public async Task<IReadOnlyList<WarrantyGuaranteeDto>> WarrantyGuaranteesAsync(long projectId) => (await QueryAsync<WarrantyGuaranteeDto>("""
        SELECT g.Id, g.ContractId, c.ContractNo, c.Direction, g.GuaranteeNo, g.IssuingBank, g.Amount, g.ExpiryDate, g.Status
        FROM ctr.Guarantee g JOIN ctr.Contract c ON c.Id = g.ContractId
        WHERE c.ProjectId = @projectId AND c.IsDeleted = 0 AND g.GuaranteeType = N'WARRANTY'
        ORDER BY g.ExpiryDate, g.Id
        """, new { projectId })).ToList();

    public async Task<IReadOnlyList<WarrantyDueRow>> DueWarrantyHandoversAsync(long tenantId, long companyId, DateOnly today) =>
        (await QueryAsync<WarrantyDueRow>("""
            SELECT h.Id, h.TenantId, h.ProjectId, p.ProjectCode, h.HandoverNo, h.Title, h.WarrantyEndDate, p.ProjectManagerUserId, h.CreatedBy
            FROM prj.Handover h JOIN prj.Project p ON p.Id = h.ProjectId
            WHERE h.TenantId = @tenantId AND h.CompanyId = @companyId AND h.Status = N'CONFIRMED' AND h.WarrantyEndDate IS NOT NULL
              AND h.WarrantyRemindedOn IS NULL AND h.WarrantyEndDate <= @today AND p.IsDeleted = 0
            ORDER BY h.WarrantyEndDate, h.Id
            """, new { tenantId, companyId, today })).ToList();

    public Task MarkWarrantyRemindedAsync(long id, DateOnly today) =>
        ExecAsync("UPDATE prj.Handover SET WarrantyRemindedOn = @today WHERE Id = @id AND WarrantyRemindedOn IS NULL", new { id, today });

    private static long? NullIfZero(long v) => v == 0 ? null : v;
}

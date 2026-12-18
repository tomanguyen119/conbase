using Conbase.Application.Abstractions;
using Conbase.Application.Estimates;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Repositories;

public sealed class BoqMappingRepository(IDbSession db) : RepositoryBase(db), IBoqMappingRepository
{
    public Task<MappingProjectRef?> ProjectAsync(long tenantId, long projectId) =>
        FirstAsync<MappingProjectRef?>("""
            SELECT p.CompanyId, cu.CurrencyCode, CAST(cu.DecimalPlaces AS int) AS Decimals
            FROM prj.Project p JOIN core.Currency cu ON cu.Id = p.CurrencyId
            WHERE p.TenantId = @tenantId AND p.Id = @projectId AND p.IsDeleted = 0
            """, new { tenantId, projectId });

    /// <summary>
    /// Commercial BOQs of the project: project BOQs of type CONTRACT, and the BOQ of each revenue contract (not cancelled), approved or locked.
    /// The revenue contract of a line is the contract that points to its BOQ (or to an earlier version of it).
    /// </summary>
    public async Task<IReadOnlyList<CommercialItemRow>> CommercialItemsAsync(long tenantId, long projectId, IReadOnlyCollection<long> alsoIds) =>
        (await QueryAsync<CommercialItemRow>("""
            WITH rc AS (
                SELECT c.Id, c.ContractNo, c.BoqId FROM ctr.Contract c
                WHERE c.TenantId = @tenantId AND c.ProjectId = @projectId AND c.Direction = N'REVENUE' AND c.IsDeleted = 0 AND c.Status <> N'CANCELLED'
                  AND c.BoqId IS NOT NULL),
            com AS (
                SELECT b.Id FROM est.Boq b
                WHERE b.TenantId = @tenantId AND b.ProjectId = @projectId AND b.IsDeleted = 0 AND b.Status IN (N'APPROVED', N'LOCKED')
                  AND (b.BoqType = N'CONTRACT' OR EXISTS (SELECT 1 FROM rc WHERE rc.BoqId = b.Id)
                       OR EXISTS (SELECT 1 FROM rc JOIN est.Boq o ON o.Id = rc.BoqId WHERE o.BoqNo = b.BoqNo AND o.CompanyId = b.CompanyId)))
            SELECT i.Id, b.Id AS BoqId, b.BoqNo, b.VersionNo AS BoqVersion, b.Status AS BoqStatus, rc.Id AS ContractId, rc.ContractNo, i.ItemNo, i.Description,
                   u.UomCode, i.Quantity, i.UnitPrice, i.Amount
            FROM est.BoqItem i JOIN est.Boq b ON b.Id = i.BoqId LEFT JOIN mat.Uom u ON u.Id = i.UomId
            OUTER APPLY (SELECT TOP 1 rc.Id, rc.ContractNo FROM rc JOIN est.Boq o ON o.Id = rc.BoqId
                         WHERE o.BoqNo = b.BoqNo AND o.CompanyId = b.CompanyId ORDER BY CASE WHEN rc.BoqId = b.Id THEN 0 ELSE 1 END, rc.Id) rc
            WHERE i.TenantId = @tenantId AND i.ItemType <> N'SECTION' AND b.ProjectId = @projectId AND b.IsDeleted = 0
              AND (b.Id IN (SELECT Id FROM com) OR i.Id IN @alsoIds)
            ORDER BY b.BoqNo, b.VersionNo, i.SortOrder, i.ItemNo
            """, new { tenantId, projectId, alsoIds = alsoIds.Count == 0 ? [0L] : alsoIds.ToArray() })).ToList();

    public async Task<IReadOnlyList<ConstructionItemRow>> ConstructionItemsAsync(long tenantId, long projectId, IReadOnlyCollection<long> alsoIds) =>
        (await QueryAsync<ConstructionItemRow>("""
            SELECT i.Id, b.Id AS BoqId, b.BoqNo, b.VersionNo AS BoqVersion, b.Status AS BoqStatus, i.ItemNo, i.Description, u.UomCode, i.Quantity, i.Amount,
                   i.WbsItemId, w.WbsCode, w.WbsName, i.CostCodeId, cc.CostCode
            FROM est.BoqItem i JOIN est.Boq b ON b.Id = i.BoqId LEFT JOIN mat.Uom u ON u.Id = i.UomId
            LEFT JOIN prj.WbsItem w ON w.Id = i.WbsItemId LEFT JOIN est.CostCode cc ON cc.Id = i.CostCodeId
            WHERE i.TenantId = @tenantId AND i.ItemType <> N'SECTION' AND b.ProjectId = @projectId AND b.IsDeleted = 0 AND b.BoqType = N'CONSTRUCTION'
              AND (b.Status IN (N'APPROVED', N'LOCKED') OR i.Id IN @alsoIds)
            ORDER BY b.BoqNo, b.VersionNo, i.SortOrder, i.ItemNo
            """, new { tenantId, projectId, alsoIds = alsoIds.Count == 0 ? [0L] : alsoIds.ToArray() })).ToList();

    private static readonly string HeadSelect = $"""
        SELECT m.Id, m.ProjectId, m.VersionNo, m.Status, m.EffectiveDate, m.Reason, m.WorkflowInstanceId, m.ApprovedAt, m.CreatedAt, m.CreatedBy,
               u.FullName AS CreatedByName, (SELECT COUNT(*) FROM est.BoqMappingLine l WHERE l.MappingId = m.Id) AS Lines,
               {RowVersionB64("m.RowVersion")} AS RowVersion
        FROM est.BoqMapping m LEFT JOIN core.AppUser u ON u.Id = m.CreatedBy
        """;

    private sealed record HeadRow(long Id, long ProjectId, int VersionNo, string Status, DateTime? EffectiveDate, string? Reason, long? WorkflowInstanceId,
        DateTime? ApprovedAt, DateTime CreatedAt, long? CreatedBy, string? CreatedByName, int Lines, string RowVersion)
    {
        public BoqMappingHead ToHead() => new(Id, ProjectId, VersionNo, Status, EffectiveDate is { } d ? DateOnly.FromDateTime(d) : null, Reason, WorkflowInstanceId,
            ApprovedAt, CreatedAt, CreatedBy, CreatedByName, Lines, RowVersion);
    }

    public async Task<IReadOnlyList<BoqMappingHead>> HeadsAsync(long tenantId, long projectId) =>
        (await QueryAsync<HeadRow>($"{HeadSelect} WHERE m.TenantId = @tenantId AND m.ProjectId = @projectId ORDER BY m.VersionNo DESC", new { tenantId, projectId }))
            .Select(r => r.ToHead()).ToList();

    public async Task<BoqMappingHead?> HeadAsync(long tenantId, long id) =>
        (await FirstAsync<HeadRow?>($"{HeadSelect} WHERE m.TenantId = @tenantId AND m.Id = @id", new { tenantId, id }))?.ToHead();

    public async Task<IReadOnlyList<BoqMappingLineRow>> LinesAsync(long mappingId) =>
        (await QueryAsync<BoqMappingLineRow>("""
            SELECT Id, CommercialBoqItemId, ConstructionBoqItemId, WbsItemId, Method, Rate, Value, Quantity, Note, SortOrder
            FROM est.BoqMappingLine WHERE MappingId = @mappingId ORDER BY SortOrder, Id
            """, new { mappingId })).ToList();

    public Task<long> InsertAsync(long tenantId, long companyId, long projectId, string? reason, long userId) =>
        ScalarAsync<long>("""
            DECLARE @v int = ISNULL((SELECT MAX(VersionNo) FROM est.BoqMapping WITH (UPDLOCK, HOLDLOCK) WHERE ProjectId = @projectId), 0) + 1;
            INSERT est.BoqMapping(TenantId, CompanyId, ProjectId, VersionNo, Reason, CreatedBy) OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @projectId, @v, @reason, @userId);
            """, new { tenantId, companyId, projectId, reason, userId });

    public async Task<bool> ReplaceLinesAsync(long tenantId, long id, DateOnly? effectiveDate, string? reason, IReadOnlyList<BoqMappingLineInput> lines,
        byte[] rowVersion, long userId)
    {
        var n = await ExecAsync("""
            UPDATE est.BoqMapping SET EffectiveDate = @effectiveDate, Reason = @reason, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND RowVersion = @rowVersion
            """, new { id, effectiveDate = effectiveDate?.ToDateTime(TimeOnly.MinValue), reason, rowVersion, userId });
        if (n == 0) return false;
        await ExecAsync("DELETE FROM est.BoqMappingLine WHERE MappingId = @id", new { id });
        var order = 0;
        foreach (var l in lines)
            await ExecAsync("""
                INSERT est.BoqMappingLine(TenantId, MappingId, CommercialBoqItemId, ConstructionBoqItemId, WbsItemId, Method, Rate, Value, Quantity, Note, SortOrder)
                VALUES (@tenantId, @id, @CommercialBoqItemId, @ConstructionBoqItemId, @WbsItemId, @Method, @Rate, @Value, @Quantity, @Note, @order)
                """, new { tenantId, id, l.CommercialBoqItemId, l.ConstructionBoqItemId, l.WbsItemId, l.Method, l.Rate, l.Value, l.Quantity, l.Note, order = ++order });
        return true;
    }

    public Task SetStatusAsync(long id, string status, long userId) =>
        ExecAsync("UPDATE est.BoqMapping SET Status = @status, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id", new { id, status, userId });

    public Task SetWorkflowAsync(long id, long instanceId, long userId) =>
        ExecAsync("""
            UPDATE est.BoqMapping SET Status = N'PENDING_APPROVAL', WorkflowInstanceId = @instanceId, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id
            """, new { id, instanceId, userId });

    public async Task ApproveAsync(long projectId, long id, long userId)
    {
        await ExecAsync("""
            UPDATE est.BoqMapping SET Status = N'SUPERSEDED', UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE ProjectId = @projectId AND Status = N'APPROVED' AND Id <> @id
            """, new { projectId, id, userId });
        await ExecAsync("""
            UPDATE est.BoqMapping SET Status = N'APPROVED', ApprovedAt = sysutcdatetime(), UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id
            """, new { id, userId });
    }

    public async Task<IReadOnlyDictionary<long, long>> LatestItemIdsAsync(IReadOnlyCollection<long> itemIds)
    {
        if (itemIds.Count == 0) return new Dictionary<long, long>();
        // follow the copies (SourceItemId) forward to the newest version; stop at a line whose BOQ is not superseded
        var rows = await QueryAsync<(long FromId, long ToId)>("""
            WITH chain AS (
                SELECT i.Id AS FromId, i.Id AS ToId, 0 AS Depth FROM est.BoqItem i WHERE i.Id IN @ids
                UNION ALL
                SELECT c.FromId, n.Id, c.Depth + 1 FROM chain c JOIN est.BoqItem n ON n.SourceItemId = c.ToId JOIN est.Boq nb ON nb.Id = n.BoqId AND nb.IsDeleted = 0
                WHERE c.Depth < 50)
            SELECT FromId, ToId FROM (
                SELECT FromId, ToId, ROW_NUMBER() OVER (PARTITION BY FromId ORDER BY Depth DESC) AS rn FROM chain) x WHERE rn = 1
            OPTION (MAXRECURSION 60)
            """, new { ids = itemIds.ToArray() });
        return rows.ToDictionary(r => r.FromId, r => r.ToId);
    }

    private const string RevenueVariations = """
        FROM ctr.Variation v JOIN ctr.Contract c ON c.Id = v.ContractId LEFT JOIN wf.WorkflowInstance wi ON wi.Id = v.WorkflowInstanceId
        WHERE v.TenantId = @tenantId AND v.ProjectId = @projectId AND v.IsDeleted = 0 AND v.Status = N'APPROVED' AND c.Direction = N'REVENUE' AND c.IsDeleted = 0
        """;

    public async Task<IReadOnlyList<RevenueVariationRow>> RevenueVariationsAsync(long tenantId, long projectId) =>
        (await QueryAsync<RevenueVariationRow>($"""
            SELECT v.Id, v.VariationNo, v.Title, c.ContractNo, ISNULL(v.ApprovedAmount, v.ProposedAmount) AS Amount,
                   COALESCE(wi.CompletedAt, v.UpdatedAt, v.CreatedAt) AS DecidedAt
            {RevenueVariations} ORDER BY DecidedAt
            """, new { tenantId, projectId })).ToList();

    public async Task<IReadOnlyList<RevenueVariationLineRow>> RevenueVariationLinesAsync(long tenantId, long projectId) =>
        (await QueryAsync<RevenueVariationLineRow>($"""
            SELECT l.VariationId, l.BoqItemId, l.Amount FROM ctr.VariationLine l JOIN ctr.Variation v ON v.Id = l.VariationId
            JOIN ctr.Contract c ON c.Id = v.ContractId LEFT JOIN wf.WorkflowInstance wi ON wi.Id = v.WorkflowInstanceId
            WHERE v.TenantId = @tenantId AND v.ProjectId = @projectId AND v.IsDeleted = 0 AND v.Status = N'APPROVED' AND c.Direction = N'REVENUE' AND c.IsDeleted = 0
            """, new { tenantId, projectId })).ToList();

    public async Task<IReadOnlyList<WbsNodeRow>> WbsAsync(long tenantId, long projectId) =>
        (await QueryAsync<WbsNodeRow>("""
            SELECT Id, ParentId, WbsCode, WbsName, CAST(Level AS int) AS Level, Status FROM prj.WbsItem
            WHERE TenantId = @tenantId AND ProjectId = @projectId ORDER BY WbsCode
            """, new { tenantId, projectId })).ToList();

    public Task<LedgerRevenue> LedgerRevenueAsync(long tenantId, long projectId) =>
        FirstAsync<LedgerRevenue>("""
            SELECT ISNULL(SUM(CASE WHEN SourceType = N'CONTRACT' THEN Amount ELSE 0 END), 0) AS Contract,
                   ISNULL(SUM(CASE WHEN SourceType = N'VARIATION' THEN Amount ELSE 0 END), 0) AS Variation,
                   ISNULL(SUM(CASE WHEN SourceType NOT IN (N'CONTRACT', N'VARIATION') THEN Amount ELSE 0 END), 0) AS Other
            FROM fin.ProjectLedger WHERE TenantId = @tenantId AND ProjectId = @projectId AND Category = N'REVENUE' AND Stage = N'COMMITTED'
            """, new { tenantId, projectId })!;

    public Task<DateTime?> LatestConstructionEstimateAsync(long tenantId, long projectId) =>
        FirstAsync<DateTime?>("""
            SELECT MAX(COALESCE(e.ApprovedAt, e.UpdatedAt)) FROM est.Estimate e JOIN est.Boq b ON b.Id = e.BoqId
            WHERE e.TenantId = @tenantId AND e.ProjectId = @projectId AND e.IsDeleted = 0 AND e.Status = N'APPROVED' AND b.BoqType = N'CONSTRUCTION'
            """, new { tenantId, projectId });

    public Task<DateTime?> CurrentBudgetApprovedAtAsync(long tenantId, long projectId) =>
        FirstAsync<DateTime?>("""
            SELECT TOP 1 ApprovedAt FROM fin.Budget WHERE TenantId = @tenantId AND ProjectId = @projectId AND IsCurrent = 1 AND IsDeleted = 0
            """, new { tenantId, projectId });

    public async Task<IReadOnlyList<ChangeOrderRow>> ChangeOrdersAsync(long tenantId, long projectId, bool variations, bool budgets) =>
        (await QueryAsync<ChangeOrderRow>("""
            SELECT x.Kind, x.Id, x.DocumentNo, x.Title, x.Status, x.Amount, x.Date, x.Reference FROM (
                SELECT CASE WHEN c.Direction = N'REVENUE' THEN N'VARIATION_REVENUE' ELSE N'VARIATION_COST' END AS Kind, v.Id, v.VariationNo AS DocumentNo, v.Title,
                       v.Status, ISNULL(v.ApprovedAmount, v.ProposedAmount) AS Amount, COALESCE(v.UpdatedAt, v.CreatedAt) AS Date, c.ContractNo AS Reference
                FROM ctr.Variation v JOIN ctr.Contract c ON c.Id = v.ContractId
                WHERE @variations = 1 AND v.TenantId = @tenantId AND v.ProjectId = @projectId AND v.IsDeleted = 0
                UNION ALL
                SELECT CASE WHEN b.BoqType = N'CONSTRUCTION' THEN N'BOQ_CONSTRUCTION' ELSE N'BOQ_COMMERCIAL' END, b.Id, b.BoqNo, b.BoqName, b.Status, b.TotalAmount,
                       COALESCE(b.UpdatedAt, b.CreatedAt), CONCAT(N'v', b.VersionNo)
                FROM est.Boq b WHERE b.TenantId = @tenantId AND b.ProjectId = @projectId AND b.IsDeleted = 0
                  AND b.BoqType IN (N'CONTRACT', N'BASELINE', N'VARIATION', N'CONSTRUCTION')
                UNION ALL
                SELECT N'ESTIMATE', e.Id, e.EstimateNo, CONCAT(e.EstimateType, N' – ', b.BoqNo), e.Status, e.TotalAmount, COALESCE(e.ApprovedAt, e.UpdatedAt, e.CreatedAt),
                       CONCAT(N'v', e.VersionNo)
                FROM est.Estimate e JOIN est.Boq b ON b.Id = e.BoqId WHERE e.TenantId = @tenantId AND e.ProjectId = @projectId AND e.IsDeleted = 0
                UNION ALL
                SELECT N'BUDGET', g.Id, g.BudgetNo, g.BudgetType, g.Status, g.TotalAmount, COALESCE(g.ApprovedAt, g.UpdatedAt, g.CreatedAt), CONCAT(N'v', g.VersionNo)
                FROM fin.Budget g WHERE @budgets = 1 AND g.TenantId = @tenantId AND g.ProjectId = @projectId AND g.IsDeleted = 0
                UNION ALL
                SELECT N'MAPPING', m.Id, CONCAT(N'LK-', m.VersionNo), ISNULL(m.Reason, N''), m.Status, NULL, COALESCE(m.ApprovedAt, m.UpdatedAt, m.CreatedAt), NULL
                FROM est.BoqMapping m WHERE m.TenantId = @tenantId AND m.ProjectId = @projectId
            ) x ORDER BY x.Date DESC, x.Kind, x.Id DESC
            """, new { tenantId, projectId, variations, budgets })).ToList();
}

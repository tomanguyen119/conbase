using Conbase.Application.Abstractions;
using Conbase.Application.Finance;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Repositories;

/// <summary>Cost allocation to WBS / CBS (V063). The split itself is read through fin.fn_ProjectCostAllocated – the ledger is never rewritten.</summary>
public sealed class CostAllocationRepository(IDbSession db) : RepositoryBase(db), ICostAllocationRepository
{
    /// <summary>Decimal places of the project currency: the precision of the shares (the last line of a split takes the rounding remainder).</summary>
    internal const string Decimals = """
        DECLARE @dec int = ISNULL((SELECT CAST(cu.DecimalPlaces AS int) FROM prj.Project p JOIN core.Currency cu ON cu.Id = p.CurrencyId
                                   WHERE p.TenantId = @tenantId AND p.Id = @projectId), 0);
        """;

    /// <summary>
    /// Documents of the project not yet posted that will post cost (allocated in advance): purchase orders and cost contracts / variations / acceptances
    /// waiting for approval, invoices without an order or a claim, expense requests and project stock documents still in draft.
    /// </summary>
    private const string Candidates = """
        SELECT N'PO' AS SourceType, po.Id AS SourceId, po.SupplierPartnerId AS PartnerId, CAST(NULL AS nvarchar(500)) AS Description,
               po.SubtotalAmount AS DocumentAmount, CAST(NULL AS bigint) AS WbsItemId, CAST(NULL AS bigint) AS ContractId
        FROM pur.PurchaseOrder po
        WHERE po.TenantId = @tenantId AND po.ProjectId = @projectId AND po.IsDeleted = 0 AND po.Status IN (N'DRAFT', N'PENDING_APPROVAL')
        UNION ALL
        SELECT N'CONTRACT', c.Id, c.PartnerId, c.ContractName, c.OriginalValue, NULL, NULL
        FROM ctr.Contract c
        WHERE c.TenantId = @tenantId AND c.ProjectId = @projectId AND c.IsDeleted = 0 AND c.Direction = N'COST' AND c.Status IN (N'DRAFT', N'PENDING_APPROVAL')
        UNION ALL
        SELECT N'VARIATION', v.Id, c.PartnerId, v.Title, v.ProposedAmount, NULL, v.ContractId
        FROM ctr.Variation v JOIN ctr.Contract c ON c.Id = v.ContractId AND c.Direction = N'COST'
        WHERE v.TenantId = @tenantId AND v.ProjectId = @projectId AND v.IsDeleted = 0 AND v.Status IN (N'DRAFT', N'PENDING_APPROVAL')
        UNION ALL
        SELECT N'ACCEPTANCE', a.Id, a.PartnerId, NULL, a.TotalAmount, a.WbsItemId, a.ContractId
        FROM acp.Acceptance a JOIN ctr.Contract c ON c.Id = a.ContractId AND c.Direction = N'COST'
        WHERE a.TenantId = @tenantId AND a.ProjectId = @projectId AND a.IsDeleted = 0 AND a.Status IN (N'DRAFT', N'PENDING_APPROVAL')
        UNION ALL
        SELECT N'AP_INVOICE', i.Id, i.PartnerId, i.Description, i.SubtotalAmount, NULL, NULL
        FROM fin.ApInvoice i
        WHERE i.TenantId = @tenantId AND i.ProjectId = @projectId AND i.IsDeleted = 0 AND i.Status = N'DRAFT' AND i.PoId IS NULL AND i.PaymentClaimId IS NULL
        UNION ALL
        SELECT N'EXPENSE', x.Id, x.PartnerId, x.Description, x.SubtotalAmount, NULL, NULL
        FROM fin.ExpenseRequest x
        WHERE x.TenantId = @tenantId AND x.ProjectId = @projectId AND x.IsDeleted = 0 AND x.Status IN (N'DRAFT', N'PENDING_APPROVAL')
        UNION ALL
        SELECT N'STOCK', d.Id, d.PartnerId, d.Reason, 0, d.WbsItemId, NULL
        FROM inv.StockDocument d
        WHERE d.TenantId = @tenantId AND d.ProjectId = @projectId AND d.IsDeleted = 0 AND d.Status = N'DRAFT'
          AND d.DocType IN (N'ISSUE', N'RETURN_FROM_SITE', N'DAMAGE', N'ADJUSTMENT')
        """;

    private static string SourcesSql(string extraWhere) => $"""
        {Decimals}
        WITH led AS (
            SELECT l.SourceType, l.SourceId, MIN(l.SourceLineId) AS SourceLineId, MAX(l.PartnerId) AS PartnerId, MIN(l.Description) AS Description,
                   SUM(CASE WHEN l.Stage = N'COMMITTED' THEN l.Amount ELSE 0 END) AS Committed,
                   SUM(CASE WHEN l.Stage = N'INCURRED' THEN l.Amount ELSE 0 END) AS Incurred
            FROM fin.ProjectLedger l
            WHERE l.TenantId = @tenantId AND l.ProjectId = @projectId AND l.Category = N'COST' AND l.Stage IN (N'COMMITTED', N'INCURRED')
              AND l.SourceType IN @types
            GROUP BY l.SourceType, l.SourceId
        ), fa AS (
            SELECT f.SourceType, f.SourceId,
                   SUM(CASE WHEN f.WbsItemId IS NULL AND f.Stage = N'COMMITTED' THEN f.Amount ELSE 0 END) AS UnCommitted,
                   SUM(CASE WHEN f.WbsItemId IS NULL AND f.Stage = N'INCURRED' THEN f.Amount ELSE 0 END) AS UnIncurred,
                   MIN(f.Basis) AS MinBasis, MAX(f.Basis) AS MaxBasis
            FROM fin.fn_ProjectCostAllocated(@tenantId, @projectId, @dec) f
            GROUP BY f.SourceType, f.SourceId
        ), cand AS (
            {Candidates}
        ), src AS (
            SELECT SourceType, SourceId FROM led UNION SELECT SourceType, SourceId FROM cand
        ), r AS (
            SELECT s.SourceType, s.SourceId, ISNULL(led.SourceLineId, 0) AS SourceLineId, COALESCE(led.PartnerId, cand.PartnerId) AS PartnerId,
                   COALESCE(cand.Description, led.Description) AS Description, CAST(CASE WHEN led.SourceId IS NULL THEN 0 ELSE 1 END AS bit) AS Posted,
                   ISNULL(led.Committed, 0) AS Committed, ISNULL(led.Incurred, 0) AS Incurred,
                   ISNULL(fa.UnCommitted, 0) AS UnallocatedCommitted, ISNULL(fa.UnIncurred, 0) AS UnallocatedIncurred,
                   CASE WHEN fa.SourceId IS NOT NULL THEN CASE WHEN fa.MinBasis = fa.MaxBasis THEN fa.MinBasis ELSE N'MIXED' END
                        WHEN act.VersionNo IS NOT NULL THEN N'OWN'
                        WHEN cand.WbsItemId IS NOT NULL THEN N'DOCUMENT'
                        WHEN inh.Id IS NOT NULL THEN N'CONTRACT'
                        ELSE N'NONE' END AS Basis,
                   act.VersionNo AS ActiveVersionNo, ISNULL(cand.DocumentAmount, 0) AS DocumentAmount
            FROM src s
            LEFT JOIN led ON led.SourceType = s.SourceType AND led.SourceId = s.SourceId
            LEFT JOIN fa ON fa.SourceType = s.SourceType AND fa.SourceId = s.SourceId
            LEFT JOIN cand ON cand.SourceType = s.SourceType AND cand.SourceId = s.SourceId
            LEFT JOIN fin.CostAllocation act ON act.ProjectId = @projectId AND act.SourceType = s.SourceType AND act.SourceId = s.SourceId AND act.Status = N'ACTIVE'
                                              AND act.SourceLineId IS NULL
            LEFT JOIN fin.CostAllocation inh ON inh.ProjectId = @projectId AND inh.SourceType = N'CONTRACT' AND inh.SourceId = cand.ContractId AND inh.Status = N'ACTIVE'
                                              AND inh.SourceLineId IS NULL
            WHERE led.SourceId IS NULL OR led.Committed <> 0 OR led.Incurred <> 0 OR act.Id IS NOT NULL
        )
        SELECT e.SourceType, e.SourceId, {LedgerRepository.SourceNo} AS SourceNo, e.Description, pa.PartnerName, e.Posted, e.Committed, e.Incurred,
               e.UnallocatedCommitted, e.UnallocatedIncurred, e.Basis, e.ActiveVersionNo, e.DocumentAmount
        FROM r e LEFT JOIN core.Partner pa ON pa.Id = e.PartnerId
        WHERE {extraWhere}
        ORDER BY CASE WHEN e.UnallocatedCommitted <> 0 OR e.UnallocatedIncurred <> 0 THEN 0 ELSE 1 END, e.SourceType, e.SourceId DESC
        """;

    public async Task<IReadOnlyList<CostSourceDto>> SourcesAsync(long tenantId, long projectId, CostSourceQuery q)
    {
        const string where = """
            (@sourceType IS NULL OR e.SourceType = @sourceType)
            AND (@unallocated = 0 OR e.UnallocatedCommitted <> 0 OR e.UnallocatedIncurred <> 0 OR (e.Posted = 0 AND e.Basis = N'NONE'))
            AND (@search IS NULL OR e.Description LIKE @search OR pa.PartnerName LIKE @search OR {0} LIKE @search)
            """;
        var sql = SourcesSql(string.Format(where, LedgerRepository.SourceNo));
        return (await QueryAsync<CostSourceDto>(sql, new
        {
            tenantId, projectId, types = CostAllocationRules.SourceTypes, sourceType = q.SourceType, unallocated = q.Unallocated, search = Like(q.Search),
        })).ToList();
    }

    public Task<CostSourceDto?> SourceAsync(long tenantId, long projectId, string sourceType, long sourceId) =>
        FirstAsync<CostSourceDto?>(SourcesSql("e.SourceType = @sourceType AND e.SourceId = @sourceId"),
            new { tenantId, projectId, types = CostAllocationRules.SourceTypes, sourceType, sourceId });

    private sealed record VersionRow(long Id, int VersionNo, string Method, string Status, string? Reason, DateTime CreatedAt, string? CreatedByName,
        DateTime? ClosedAt, string? ClosedByName, long? SourceLineId);
    private sealed record LineRow(long AllocationId, long Id, long? WbsItemId, string? WbsCode, string? WbsName, long? CostCodeId, string? CostCode,
        string? CostName, decimal BasisValue, string? Note, int SortOrder);

    public async Task<IReadOnlyList<CostAllocationDto>> VersionsAsync(long projectId, string sourceType, long sourceId)
    {
        using var grid = await MultiAsync("""
            SELECT a.Id, a.VersionNo, a.Method, a.Status, a.Reason, a.CreatedAt, cu.FullName AS CreatedByName, a.ClosedAt, xu.FullName AS ClosedByName,
                   a.SourceLineId
            FROM fin.CostAllocation a LEFT JOIN core.AppUser cu ON cu.Id = a.CreatedBy LEFT JOIN core.AppUser xu ON xu.Id = a.ClosedBy
            WHERE a.ProjectId = @projectId AND a.SourceType = @sourceType AND a.SourceId = @sourceId
            ORDER BY CASE WHEN a.SourceLineId IS NULL THEN 0 ELSE 1 END, a.SourceLineId, a.VersionNo DESC;
            SELECT l.AllocationId, l.Id, l.WbsItemId, w.WbsCode, w.WbsName, l.CostCodeId, cc.CostCode, cc.CostName, l.BasisValue, l.Note, l.SortOrder
            FROM fin.CostAllocationLine l JOIN fin.CostAllocation a ON a.Id = l.AllocationId
            LEFT JOIN prj.WbsItem w ON w.Id = l.WbsItemId LEFT JOIN est.CostCode cc ON cc.Id = l.CostCodeId
            WHERE a.ProjectId = @projectId AND a.SourceType = @sourceType AND a.SourceId = @sourceId
            ORDER BY l.SortOrder, l.Id;
            """, new { projectId, sourceType, sourceId });
        var versions = (await grid.ReadAsync<VersionRow>()).ToList();
        var lines = (await grid.ReadAsync<LineRow>()).ToLookup(l => l.AllocationId);
        return versions.Select(v => new CostAllocationDto(v.Id, v.VersionNo, v.Method, v.Status, v.Reason, v.CreatedAt, v.CreatedByName, v.ClosedAt, v.ClosedByName)
        {
            Lines = lines[v.Id].Select(l => new CostAllocationLineDto(l.Id, l.WbsItemId, l.WbsCode, l.WbsName, l.CostCodeId, l.CostCode, l.CostName,
                l.BasisValue, l.Note, l.SortOrder)).ToList(),
            SourceLineId = v.SourceLineId,
        }).ToList();
    }

    public async Task<IReadOnlyList<CostSplitRow>> SplitAsync(long tenantId, long projectId, string sourceType, long sourceId) =>
        (await QueryAsync<CostSplitRow>($"""
            {Decimals}
            SELECT f.Stage, f.WbsItemId, w.WbsCode, w.WbsName, f.CostCodeId, cc.CostCode, cc.CostName, f.Basis, SUM(f.Amount) AS Amount
            FROM fin.fn_ProjectCostAllocated(@tenantId, @projectId, @dec) f
            LEFT JOIN prj.WbsItem w ON w.Id = f.WbsItemId LEFT JOIN est.CostCode cc ON cc.Id = f.CostCodeId
            WHERE f.SourceType = @sourceType AND f.SourceId = @sourceId
            GROUP BY f.Stage, f.WbsItemId, w.WbsCode, w.WbsName, f.CostCodeId, cc.CostCode, cc.CostName, f.Basis
            HAVING SUM(f.Amount) <> 0
            ORDER BY f.Stage, w.WbsCode, cc.CostCode
            """, new { tenantId, projectId, sourceType, sourceId })).ToList();

    public Task<ActiveAllocation?> ActiveAsync(long projectId, string sourceType, long sourceId, long? sourceLineId, bool forUpdate) =>
        FirstAsync<ActiveAllocation?>($"""
            SELECT a.Id, a.VersionNo, a.Method FROM fin.CostAllocation a {(forUpdate ? "WITH (UPDLOCK, HOLDLOCK)" : "")}
            WHERE a.ProjectId = @projectId AND a.SourceType = @sourceType AND a.SourceId = @sourceId AND a.Status = N'ACTIVE'
              AND EXISTS (SELECT a.SourceLineId INTERSECT SELECT @sourceLineId)
            """, new { projectId, sourceType, sourceId, sourceLineId });

    public Task<int> MaxVersionAsync(long projectId, string sourceType, long sourceId, long? sourceLineId) =>
        ScalarAsync<int>("""
            SELECT ISNULL(MAX(VersionNo), 0) FROM fin.CostAllocation WITH (UPDLOCK, HOLDLOCK)
            WHERE ProjectId = @projectId AND SourceType = @sourceType AND SourceId = @sourceId
              AND EXISTS (SELECT SourceLineId INTERSECT SELECT @sourceLineId)
            """, new { projectId, sourceType, sourceId, sourceLineId });

    public async Task<IReadOnlyList<CostSourceLineDto>> SourceLinesAsync(long tenantId, long projectId, string sourceType, long sourceId) =>
        (await QueryAsync<CostSourceLineDto>("""
            SELECT l.SourceLineId, MIN(l.Description) AS Description, MIN(cc.CostCode) AS CostCode,
                   SUM(CASE WHEN l.Stage = N'COMMITTED' THEN l.Amount ELSE 0 END) AS Committed,
                   SUM(CASE WHEN l.Stage = N'INCURRED' THEN l.Amount ELSE 0 END) AS Incurred,
                   (SELECT a.VersionNo FROM fin.CostAllocation a WHERE a.ProjectId = @projectId AND a.SourceType = @sourceType AND a.SourceId = @sourceId
                      AND a.SourceLineId = l.SourceLineId AND a.Status = N'ACTIVE') AS ActiveVersionNo
            FROM fin.ProjectLedger l LEFT JOIN est.CostCode cc ON cc.Id = l.CostCodeId
            WHERE l.TenantId = @tenantId AND l.ProjectId = @projectId AND l.SourceType = @sourceType AND l.SourceId = @sourceId
              AND l.Category = N'COST' AND l.Stage IN (N'COMMITTED', N'INCURRED') AND l.SourceLineId IS NOT NULL
            GROUP BY l.SourceLineId
            HAVING SUM(l.Amount) <> 0
            ORDER BY l.SourceLineId
            """, new { tenantId, projectId, sourceType, sourceId })).ToList();

    public async Task<IReadOnlyList<UnallocatedSource>> UnallocatedSourcesAsync(long tenantId, long projectId) =>
        (await QueryAsync<UnallocatedSource>($"""
            {Decimals}
            WITH f AS (
                SELECT f.SourceType, f.SourceId, MIN(f.SourceLineId) AS SourceLineId, SUM(f.Amount) AS Amount, MAX(f.EntryDate) AS LastEntryDate,
                       SUM(CASE WHEN f.WbsItemId IS NULL THEN f.Amount ELSE 0 END) AS Unallocated,
                       MIN(CASE WHEN cc.CostBehavior = N'INDIRECT' THEN 1 ELSE 0 END) AS AllIndirect,
                       SUM(CASE WHEN f.Basis = N'NONE' THEN 0 ELSE 1 END) AS Split
                FROM fin.fn_ProjectCostAllocated(@tenantId, @projectId, @dec) f LEFT JOIN est.CostCode cc ON cc.Id = f.CostCodeId
                WHERE f.SourceType IN @types
                GROUP BY f.SourceType, f.SourceId)
            SELECT e.SourceType, e.SourceId, {LedgerRepository.SourceNo} AS SourceNo,
                   (SELECT TOP 1 l.Description FROM fin.ProjectLedger l WHERE l.ProjectId = @projectId AND l.SourceType = e.SourceType AND l.SourceId = e.SourceId
                    ORDER BY l.Id) AS Description,
                   e.Amount, CAST(e.AllIndirect AS bit) AS AllIndirect, e.LastEntryDate
            FROM f e
            WHERE e.Split = 0 AND e.Amount <> 0 AND e.Unallocated = e.Amount
            ORDER BY e.LastEntryDate, e.SourceType, e.SourceId
            """, new { tenantId, projectId, types = CostAllocationRules.SourceTypes })).ToList();

    public async Task<IReadOnlyList<CostSpreadTarget>> SpreadWeightsAsync(long tenantId, long projectId, string basis) =>
        (await QueryAsync<CostSpreadTarget>(basis == CostSpreadBases.Budget ? """
            SELECT w.Id AS WbsItemId, w.WbsCode, w.WbsName, SUM(l.Amount) AS Weight, CAST(0 AS decimal(9,2)) AS [Percent]
            FROM fin.BudgetLine l JOIN fin.Budget b ON b.Id = l.BudgetId JOIN prj.WbsItem w ON w.Id = l.WbsItemId
            WHERE b.TenantId = @tenantId AND b.ProjectId = @projectId AND b.IsCurrent = 1 AND b.IsDeleted = 0
              AND w.ProjectId = @projectId AND w.Status = N'ACTIVE' AND w.IsCostBearing = 1
            GROUP BY w.Id, w.WbsCode, w.WbsName
            HAVING SUM(l.Amount) > 0
            """ : $"""
            {Decimals}
            SELECT w.Id AS WbsItemId, w.WbsCode, w.WbsName, SUM(f.Amount) AS Weight, CAST(0 AS decimal(9,2)) AS [Percent]
            FROM fin.fn_ProjectCostAllocated(@tenantId, @projectId, @dec) f JOIN prj.WbsItem w ON w.Id = f.WbsItemId
            LEFT JOIN est.CostCode cc ON cc.Id = f.CostCodeId
            WHERE f.Stage = N'INCURRED' AND ISNULL(cc.CostBehavior, N'DIRECT') <> N'INDIRECT' AND w.Status = N'ACTIVE' AND w.IsCostBearing = 1
            GROUP BY w.Id, w.WbsCode, w.WbsName
            HAVING SUM(f.Amount) > 0
            """, new { tenantId, projectId })).ToList();

    public async Task<IReadOnlyList<(long Id, string WbsCode)>> NonCostBearingAsync(IReadOnlyCollection<long> ids) =>
        ids.Count == 0 ? [] : (await QueryAsync<(long Id, string WbsCode)>("SELECT Id, WbsCode FROM prj.WbsItem WHERE IsCostBearing = 0 AND Id IN @ids",
            new { ids })).ToList();

    public Task<long> InsertAsync(long tenantId, long companyId, long projectId, CostAllocationInput input, int versionNo, long userId) =>
        ScalarAsync<long>("""
            INSERT fin.CostAllocation(TenantId, CompanyId, ProjectId, SourceType, SourceId, SourceLineId, VersionNo, Method, Reason, CreatedBy)
            OUTPUT INSERTED.Id
            VALUES (@tenantId, @companyId, @projectId, @SourceType, @SourceId, @SourceLineId, @versionNo, @Method, @Reason, @userId)
            """, new { tenantId, companyId, projectId, input.SourceType, input.SourceId, input.SourceLineId, versionNo, input.Method, input.Reason, userId });

    public Task InsertLineAsync(long allocationId, CostAllocationLineInput line, int sortOrder) =>
        ExecAsync("""
            INSERT fin.CostAllocationLine(AllocationId, WbsItemId, CostCodeId, BasisValue, SortOrder, Note)
            VALUES (@allocationId, @WbsItemId, @CostCodeId, @BasisValue, @sortOrder, @Note)
            """, new { allocationId, line.WbsItemId, line.CostCodeId, line.BasisValue, sortOrder, line.Note });

    public Task CloseAsync(long allocationId, string status, long userId) =>
        ExecAsync("""
            UPDATE fin.CostAllocation SET Status = @status, ClosedAt = SYSUTCDATETIME(), ClosedBy = @userId WHERE Id = @allocationId AND Status = N'ACTIVE'
            """, new { allocationId, status, userId });

    public async Task<IReadOnlyList<long>> ActiveWbsOfProjectAsync(long projectId, IReadOnlyCollection<long> ids) =>
        ids.Count == 0 ? [] : (await QueryAsync<long>("SELECT Id FROM prj.WbsItem WHERE ProjectId = @projectId AND Status = N'ACTIVE' AND IsCostBearing = 1 AND Id IN @ids",
            new { projectId, ids })).ToList();

    public async Task<IReadOnlyList<long>> ActiveCostCodesAsync(long tenantId, IReadOnlyCollection<long> ids) =>
        ids.Count == 0 ? [] : (await QueryAsync<long>("SELECT Id FROM est.CostCode WHERE TenantId = @tenantId AND IsDeleted = 0 AND IsActive = 1 AND Id IN @ids",
            new { tenantId, ids })).ToList();

    private sealed record BreakdownHead(string CurrencyCode, string MissingWbsRule);

    public async Task<CostBreakdown> BreakdownAsync(long tenantId, long projectId)
    {
        using var grid = await MultiAsync($"""
            {Decimals}
            SELECT cu.CurrencyCode, ISNULL(pol.MissingWbsRule, N'WARN') AS MissingWbsRule
            FROM prj.Project p JOIN core.Currency cu ON cu.Id = p.CurrencyId LEFT JOIN fin.ProjectCostPolicy pol ON pol.ProjectId = p.Id
            WHERE p.TenantId = @tenantId AND p.Id = @projectId;
            SELECT f.WbsItemId, w.WbsCode, w.WbsName, f.CostCodeId, cc.CostCode, cc.CostName,
                   SUM(CASE WHEN f.Stage = N'COMMITTED' THEN f.Amount ELSE 0 END) AS Committed,
                   SUM(CASE WHEN f.Stage = N'INCURRED' THEN f.Amount ELSE 0 END) AS Incurred
            FROM fin.fn_ProjectCostAllocated(@tenantId, @projectId, @dec) f
            LEFT JOIN prj.WbsItem w ON w.Id = f.WbsItemId LEFT JOIN est.CostCode cc ON cc.Id = f.CostCodeId
            GROUP BY f.WbsItemId, w.WbsCode, w.WbsName, f.CostCodeId, cc.CostCode, cc.CostName
            ORDER BY CASE WHEN f.WbsItemId IS NULL THEN 1 ELSE 0 END, w.WbsCode, cc.CostCode;
            SELECT COUNT(*) FROM (
                SELECT f.SourceType, f.SourceId FROM fin.fn_ProjectCostAllocated(@tenantId, @projectId, @dec) f WHERE f.WbsItemId IS NULL
                GROUP BY f.SourceType, f.SourceId HAVING SUM(f.Amount) <> 0) x;
            """, new { tenantId, projectId });
        var head = await grid.ReadFirstAsync<BreakdownHead>();
        var rows = (await grid.ReadAsync<CostBreakdownRow>()).Where(r => r.Committed != 0 || r.Incurred != 0).ToList();
        var unallocatedSources = await grid.ReadFirstAsync<int>();
        var un = rows.Where(r => r.WbsItemId is null).ToList();
        return new CostBreakdown(projectId, head.CurrencyCode, head.MissingWbsRule, rows.Sum(r => r.Committed), rows.Sum(r => r.Incurred),
            un.Sum(r => r.Committed), un.Sum(r => r.Incurred), unallocatedSources, rows);
    }

    public async Task<ProjectCostPolicyDto> PolicyAsync(long projectId) =>
        await FirstAsync<ProjectCostPolicyDto?>($"""
            SELECT pol.ProjectId, pol.MissingWbsRule, pol.UpdatedAt, u.FullName AS UpdatedByName, {RowVersionB64("pol.RowVersion")} AS RowVersion,
                   pol.BudgetOverrunRule, pol.EacMethod
            FROM fin.ProjectCostPolicy pol LEFT JOIN core.AppUser u ON u.Id = pol.UpdatedBy WHERE pol.ProjectId = @projectId
            """, new { projectId })
        ?? new ProjectCostPolicyDto(projectId, CostAllocationRules.Warn, null, null, null);

    /// <summary>Creates the policy row on first save (no row version yet) or updates it when the row version still matches.</summary>
    public async Task<bool> SavePolicyAsync(long tenantId, long projectId, string rule, string overrunRule, string eacMethod, byte[]? rowVersion, long userId)
    {
        if (rowVersion is null)
            return await ExecAsync("""
                INSERT fin.ProjectCostPolicy(TenantId, ProjectId, MissingWbsRule, BudgetOverrunRule, EacMethod, UpdatedBy)
                SELECT @tenantId, @projectId, @rule, @overrunRule, @eacMethod, @userId
                WHERE NOT EXISTS (SELECT 1 FROM fin.ProjectCostPolicy WITH (UPDLOCK, HOLDLOCK) WHERE ProjectId = @projectId)
                """, new { tenantId, projectId, rule, overrunRule, eacMethod, userId }) == 1;
        return await ExecAsync("""
            UPDATE fin.ProjectCostPolicy SET MissingWbsRule = @rule, BudgetOverrunRule = @overrunRule, EacMethod = @eacMethod, UpdatedAt = SYSUTCDATETIME(),
                   UpdatedBy = @userId
            WHERE ProjectId = @projectId AND TenantId = @tenantId AND RowVersion = @rowVersion
            """, new { tenantId, projectId, rule, overrunRule, eacMethod, userId, rowVersion }) == 1;
    }

    public async Task<string> MissingWbsRuleAsync(long projectId) =>
        await ScalarAsync<string?>("SELECT MissingWbsRule FROM fin.ProjectCostPolicy WHERE ProjectId = @projectId", new { projectId }) ?? CostAllocationRules.Warn;

    public async Task<string> BudgetOverrunRuleAsync(long projectId) =>
        await ScalarAsync<string?>("SELECT BudgetOverrunRule FROM fin.ProjectCostPolicy WHERE ProjectId = @projectId", new { projectId }) ?? BudgetOverrunRules.None;

    private sealed record HeadroomRow(long? CostCodeId, string? CostCode, decimal Budget, decimal Committed);

    public async Task<BudgetHeadroom?> BudgetHeadroomAsync(long projectId)
    {
        if (!await HasCurrentBudgetAsync(projectId)) return null;
        var rows = (await QueryAsync<HeadroomRow>("""
            DECLARE @tenantId bigint = (SELECT TenantId FROM prj.Project WHERE Id = @projectId);
            DECLARE @dec int = ISNULL((SELECT CAST(cu.DecimalPlaces AS int) FROM prj.Project p JOIN core.Currency cu ON cu.Id = p.CurrencyId
                                       WHERE p.Id = @projectId), 0);
            WITH bud AS (
                SELECT l.CostCodeId, SUM(l.Amount) AS Amount FROM fin.BudgetLine l JOIN fin.Budget b ON b.Id = l.BudgetId
                WHERE b.ProjectId = @projectId AND b.IsCurrent = 1 AND b.IsDeleted = 0 GROUP BY l.CostCodeId),
            com AS (
                SELECT f.CostCodeId, SUM(f.Amount) AS Amount FROM fin.fn_ProjectCostAllocated(@tenantId, @projectId, @dec) f
                WHERE f.Stage = N'COMMITTED' GROUP BY f.CostCodeId),
            k AS (SELECT CostCodeId FROM bud UNION SELECT CostCodeId FROM com)
            SELECT k.CostCodeId, cc.CostCode, ISNULL(bud.Amount, 0) AS Budget, ISNULL(com.Amount, 0) AS Committed
            FROM k LEFT JOIN est.CostCode cc ON cc.Id = k.CostCodeId
            LEFT JOIN bud ON EXISTS (SELECT bud.CostCodeId INTERSECT SELECT k.CostCodeId)
            LEFT JOIN com ON EXISTS (SELECT com.CostCodeId INTERSECT SELECT k.CostCodeId);
            """, new { projectId })).ToList();
        return new BudgetHeadroom(rows.Sum(r => r.Budget), rows.Sum(r => r.Committed),
            rows.Where(r => r.CostCodeId is not null).ToDictionary(r => r.CostCodeId!.Value, r => (r.CostCode ?? "", r.Budget, r.Committed)));
    }

    private async Task<bool> HasCurrentBudgetAsync(long projectId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM fin.Budget WHERE ProjectId = @projectId AND IsCurrent = 1 AND IsDeleted = 0", new { projectId }) > 0;

    public Task<string?> CostCodeNameAsync(long costCodeId) =>
        ScalarAsync<string?>("SELECT CostCode FROM est.CostCode WHERE Id = @costCodeId", new { costCodeId });

    public async Task<bool> HasWbsAllocationAsync(long projectId, string sourceType, long sourceId) =>
        await ScalarAsync<int>("""
            DECLARE @contractId bigint = CASE @sourceType
                WHEN N'ACCEPTANCE' THEN (SELECT ContractId FROM acp.Acceptance WHERE Id = @sourceId)
                WHEN N'VARIATION' THEN (SELECT ContractId FROM ctr.Variation WHERE Id = @sourceId)
                WHEN N'SETTLEMENT' THEN (SELECT ContractId FROM acp.FinalSettlement WHERE Id = @sourceId) END;
            DECLARE @own bigint = (SELECT Id FROM fin.CostAllocation WHERE ProjectId = @projectId AND SourceType = @sourceType AND SourceId = @sourceId
                                    AND Status = N'ACTIVE' AND SourceLineId IS NULL);
            DECLARE @use bigint = ISNULL(@own, (SELECT Id FROM fin.CostAllocation WHERE @contractId IS NOT NULL AND ProjectId = @projectId
                                                  AND SourceType = N'CONTRACT' AND SourceId = @contractId AND Status = N'ACTIVE' AND SourceLineId IS NULL));
            SELECT CASE WHEN @use IS NOT NULL AND NOT EXISTS (SELECT 1 FROM fin.CostAllocationLine WHERE AllocationId = @use AND WbsItemId IS NULL)
                        THEN 1 ELSE 0 END;
            """, new { projectId, sourceType, sourceId }) == 1;

    public Task<long> ProjectCompanyAsync(long tenantId, long projectId) =>
        ScalarAsync<long>("SELECT CompanyId FROM prj.Project WHERE TenantId = @tenantId AND Id = @projectId", new { tenantId, projectId });

    public async Task<IReadOnlyList<SettledScope>> SettledScopesAsync(long projectId) =>
        (await QueryAsync<SettledScope>("""
            WITH s AS (
                SELECT cs.Id, cs.SettlementNo, cs.WbsItemId FROM fin.CostSettlement cs
                WHERE cs.ProjectId = @projectId AND cs.Status IN (N'APPROVED', N'REOPEN_PENDING')),
            t AS (
                SELECT s.Id, s.WbsItemId AS RootId, w.Id AS WbsItemId FROM s JOIN prj.WbsItem w ON w.Id = s.WbsItemId
                UNION ALL
                SELECT t.Id, t.RootId, c.Id FROM t JOIN prj.WbsItem c ON c.ParentId = t.WbsItemId)
            SELECT s.Id AS SettlementId, s.SettlementNo, s.WbsItemId AS ScopeWbsItemId, rw.WbsCode AS ScopeWbsCode, t.WbsItemId AS CoveredWbsItemId
            FROM s LEFT JOIN t ON t.Id = s.Id LEFT JOIN prj.WbsItem rw ON rw.Id = s.WbsItemId
            OPTION (MAXRECURSION 100);
            """, new { projectId })).ToList();

    public async Task<IReadOnlyList<AllocationTarget>> AllocationTargetsAsync(long projectId, string sourceType, long sourceId) =>
        (await QueryAsync<AllocationTarget>("""
            DECLARE @contractId bigint = CASE @sourceType
                WHEN N'ACCEPTANCE' THEN (SELECT ContractId FROM acp.Acceptance WHERE Id = @sourceId)
                WHEN N'VARIATION' THEN (SELECT ContractId FROM ctr.Variation WHERE Id = @sourceId)
                WHEN N'SETTLEMENT' THEN (SELECT ContractId FROM acp.FinalSettlement WHERE Id = @sourceId) END;
            -- BAD-028: a purchase-order settlement / drop-ship confirmation follows its order's split (as fin.fn_ProjectCostAllocated, V110 / V118)
            DECLARE @poId bigint = CASE @sourceType
                WHEN N'PO_SETTLEMENT' THEN @sourceId
                WHEN N'PO_DELIVERY' THEN (SELECT PoId FROM pur.Delivery WHERE Id = @sourceId) END;
            SELECT CASE WHEN a.SourceLineId IS NULL THEN N'OWN' ELSE N'LINE' END AS Kind, l.WbsItemId, a.SourceLineId
            FROM fin.CostAllocation a JOIN fin.CostAllocationLine l ON l.AllocationId = a.Id
            WHERE a.ProjectId = @projectId AND a.SourceType = @sourceType AND a.SourceId = @sourceId AND a.Status = N'ACTIVE'
            UNION ALL
            SELECT N'CONTRACT', l.WbsItemId, NULL FROM fin.CostAllocation a JOIN fin.CostAllocationLine l ON l.AllocationId = a.Id
            WHERE @contractId IS NOT NULL AND a.ProjectId = @projectId AND a.SourceType = N'CONTRACT' AND a.SourceId = @contractId AND a.Status = N'ACTIVE'
              AND a.SourceLineId IS NULL
            UNION ALL
            SELECT N'PO', l.WbsItemId, a.SourceLineId FROM fin.CostAllocation a JOIN fin.CostAllocationLine l ON l.AllocationId = a.Id
            WHERE @poId IS NOT NULL AND a.ProjectId = @projectId AND a.SourceType = N'PO' AND a.SourceId = @poId AND a.Status = N'ACTIVE';
            """, new { projectId, sourceType, sourceId })).ToList();

    public async Task<IReadOnlyList<CommitmentSplitRow>> CommitmentSplitsAsync(long projectId, string sourceType, long sourceId) =>
        (await QueryAsync<CommitmentSplitRow>("""
            DECLARE @contractId bigint = CASE @sourceType
                WHEN N'ACCEPTANCE' THEN (SELECT ContractId FROM acp.Acceptance WHERE Id = @sourceId)
                WHEN N'VARIATION' THEN (SELECT ContractId FROM ctr.Variation WHERE Id = @sourceId)
                WHEN N'SETTLEMENT' THEN (SELECT ContractId FROM acp.FinalSettlement WHERE Id = @sourceId) END;
            SELECT CASE WHEN a.SourceLineId IS NULL THEN N'OWN' ELSE N'LINE' END AS Kind, a.SourceLineId, l.CostCodeId, l.BasisValue
            FROM fin.CostAllocation a JOIN fin.CostAllocationLine l ON l.AllocationId = a.Id
            WHERE a.ProjectId = @projectId AND a.SourceType = @sourceType AND a.SourceId = @sourceId AND a.Status = N'ACTIVE'
            UNION ALL
            SELECT N'CONTRACT', NULL, l.CostCodeId, l.BasisValue FROM fin.CostAllocation a JOIN fin.CostAllocationLine l ON l.AllocationId = a.Id
            WHERE @contractId IS NOT NULL AND a.ProjectId = @projectId AND a.SourceType = N'CONTRACT' AND a.SourceId = @contractId AND a.Status = N'ACTIVE'
              AND a.SourceLineId IS NULL;
            """, new { projectId, sourceType, sourceId })).ToList();

    public async Task<IReadOnlyList<ContractLineCostCode>> ContractLineCostCodesAsync(long contractId) =>
        (await QueryAsync<ContractLineCostCode>("""
            SELECT cl.Id AS ContractLineId, b.CostCodeId
            FROM ctr.ContractLine cl JOIN est.BoqItem b ON b.Id = cl.BoqItemId
            WHERE cl.ContractId = @contractId
            ORDER BY cl.Id
            """, new { contractId })).ToList();
}

using Conbase.Application.Abstractions;
using Conbase.Application.Finance;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Repositories;

/// <summary>
/// Cost control by WBS × CBS (V064 / V065): current budget lines and their monthly phasing, committed / incurred cost after allocation
/// (fin.fn_ProjectCostAllocated), payments by the WBS / code of the ledger entry, and the latest forecast of each (cost code, WBS item).
/// </summary>
public sealed class CostControlRepository(IDbSession db) : RepositoryBase(db), ICostControlRepository
{
    private sealed record Head(string CurrencyCode, int Decimals, long? BudgetId, string? BudgetNo, string EacMethod, string BudgetOverrunRule,
        decimal RevenueCommitted, decimal RevenueIncurred, decimal RevenueSettled);

    public async Task<CostControlData?> DataAsync(long tenantId, long projectId)
    {
        using var g = await MultiAsync($"""
            {CostAllocationRepository.Decimals}
            SELECT cu.CurrencyCode, @dec AS Decimals, b.Id AS BudgetId, b.BudgetNo,
                   ISNULL(pol.EacMethod, N'COMMITTED') AS EacMethod, ISNULL(pol.BudgetOverrunRule, N'NONE') AS BudgetOverrunRule,
                   ISNULL(rev.Committed, 0) AS RevenueCommitted, ISNULL(rev.Incurred, 0) AS RevenueIncurred, ISNULL(rev.Settled, 0) AS RevenueSettled
            FROM prj.Project p JOIN core.Currency cu ON cu.Id = p.CurrencyId
            LEFT JOIN fin.Budget b ON b.ProjectId = p.Id AND b.IsCurrent = 1 AND b.IsDeleted = 0
            LEFT JOIN fin.ProjectCostPolicy pol ON pol.ProjectId = p.Id
            OUTER APPLY (SELECT SUM(CASE WHEN e.Stage = N'COMMITTED' THEN e.Amount ELSE 0 END) AS Committed,
                                SUM(CASE WHEN e.Stage = N'INCURRED' THEN e.Amount ELSE 0 END) AS Incurred,
                                SUM(CASE WHEN e.Stage = N'SETTLED' THEN e.Amount ELSE 0 END) AS Settled
                         FROM fin.ProjectLedger e WHERE e.TenantId = @tenantId AND e.ProjectId = p.Id AND e.Category = N'REVENUE') rev
            WHERE p.TenantId = @tenantId AND p.Id = @projectId;

            WITH bud AS (
                SELECT l.CostCodeId, l.WbsItemId, SUM(l.Amount) AS Amount FROM fin.BudgetLine l JOIN fin.Budget b ON b.Id = l.BudgetId
                WHERE b.TenantId = @tenantId AND b.ProjectId = @projectId AND b.IsCurrent = 1 AND b.IsDeleted = 0 GROUP BY l.CostCodeId, l.WbsItemId),
            alloc AS (
                SELECT f.CostCodeId, f.WbsItemId, SUM(CASE WHEN f.Stage = N'COMMITTED' THEN f.Amount ELSE 0 END) AS Committed,
                       SUM(CASE WHEN f.Stage = N'INCURRED' THEN f.Amount ELSE 0 END) AS Incurred
                FROM fin.fn_ProjectCostAllocated(@tenantId, @projectId, @dec) f GROUP BY f.CostCodeId, f.WbsItemId),
            st AS (
                SELECT e.CostCodeId, e.WbsItemId, SUM(e.Amount) AS Settled FROM fin.ProjectLedger e
                WHERE e.TenantId = @tenantId AND e.ProjectId = @projectId AND e.Category = N'COST' AND e.Stage = N'SETTLED' GROUP BY e.CostCodeId, e.WbsItemId),
            fc AS (
                SELECT f.CostCodeId, f.WbsItemId, f.EstimateToComplete, f.ForecastDate, f.Method,
                       ROW_NUMBER() OVER (PARTITION BY f.CostCodeId, f.WbsItemId ORDER BY f.ForecastDate DESC, f.Id DESC) AS rn
                FROM fin.CostForecast f WHERE f.TenantId = @tenantId AND f.ProjectId = @projectId),
            k AS (SELECT CostCodeId, WbsItemId FROM bud UNION SELECT CostCodeId, WbsItemId FROM alloc UNION SELECT CostCodeId, WbsItemId FROM st
                  UNION SELECT CostCodeId, WbsItemId FROM fc WHERE rn = 1)
            SELECT k.WbsItemId, w.WbsCode, w.WbsName, w.ProgressPercent, k.CostCodeId, cc.CostCode, cc.CostName, ISNULL(bud.Amount, 0) AS Budget,
                   ISNULL(alloc.Committed, 0) AS Committed, ISNULL(alloc.Incurred, 0) AS Incurred, ISNULL(st.Settled, 0) AS Settled,
                   fc.EstimateToComplete AS ForecastEtc, fc.ForecastDate, fc.Method AS ForecastMethod
            FROM k LEFT JOIN prj.WbsItem w ON w.Id = k.WbsItemId LEFT JOIN est.CostCode cc ON cc.Id = k.CostCodeId
            LEFT JOIN bud ON EXISTS (SELECT bud.CostCodeId, bud.WbsItemId INTERSECT SELECT k.CostCodeId, k.WbsItemId)
            LEFT JOIN alloc ON EXISTS (SELECT alloc.CostCodeId, alloc.WbsItemId INTERSECT SELECT k.CostCodeId, k.WbsItemId)
            LEFT JOIN st ON EXISTS (SELECT st.CostCodeId, st.WbsItemId INTERSECT SELECT k.CostCodeId, k.WbsItemId)
            LEFT JOIN fc ON fc.rn = 1 AND EXISTS (SELECT fc.CostCodeId, fc.WbsItemId INTERSECT SELECT k.CostCodeId, k.WbsItemId);

            SELECT m.Month, SUM(m.Planned) AS Planned, SUM(m.Incurred) AS Incurred FROM (
                SELECT bp.PeriodMonth AS Month, bp.Amount AS Planned, CAST(0 AS decimal(19,4)) AS Incurred
                FROM fin.BudgetLinePeriod bp JOIN fin.BudgetLine l ON l.Id = bp.BudgetLineId JOIN fin.Budget b ON b.Id = l.BudgetId
                WHERE b.TenantId = @tenantId AND b.ProjectId = @projectId AND b.IsCurrent = 1 AND b.IsDeleted = 0
                UNION ALL
                SELECT DATEFROMPARTS(YEAR(f.EntryDate), MONTH(f.EntryDate), 1), 0, f.Amount
                FROM fin.fn_ProjectCostAllocated(@tenantId, @projectId, @dec) f WHERE f.Stage = N'INCURRED') m
            GROUP BY m.Month HAVING SUM(m.Planned) <> 0 OR SUM(m.Incurred) <> 0 ORDER BY m.Month;

            {CommitmentPools}
            """, new { tenantId, projectId });
        var h = await g.ReadFirstOrDefaultAsync<Head>();
        if (h is null) return null;
        var rows = (await g.ReadAsync<CostControlRawRow>()).ToList();
        var months = (await g.ReadAsync<CostControlMonthRaw>()).ToList();
        var pools = (await g.ReadAsync<CostControlCommitRaw>()).ToList();
        return new CostControlData(h.CurrencyCode, h.Decimals, h.BudgetId, h.BudgetNo, h.EacMethod, h.BudgetOverrunRule, h.RevenueCommitted, h.RevenueIncurred,
            h.RevenueSettled, rows, months, pools);
    }

    /// <summary>
    /// H-02: committed / incurred cost by (cell, commitment pool) – see CostControl.cs. C:{contract} = the contract, its variations, settlement
    /// adjustments and acceptances; M:{material} = order lines, their settlement rows (V104), drop-ship confirmations (V118) and issues / returns;
    /// P:{order} = an order's adjustment lines and its settlement rows that belong to no order line;
    /// S:{type}:{id} = any other commitment (never relieved). Actual cost of other sources is in no pool (it relieves no commitment).
    /// </summary>
    private const string CommitmentPools = """
        SELECT f.WbsItemId, f.CostCodeId, k.PoolKey,
               SUM(CASE WHEN f.Stage = N'COMMITTED' THEN f.Amount ELSE 0 END) AS Committed,
               SUM(CASE WHEN f.Stage = N'INCURRED' THEN f.Amount ELSE 0 END) AS Incurred
        FROM fin.fn_ProjectCostAllocated(@tenantId, @projectId, @dec) f
        LEFT JOIN pur.PurchaseOrderLine pl ON pl.Id = f.SourceLineId
             AND (f.SourceType IN (N'PO', N'PO_SETTLEMENT') AND pl.PoId = f.SourceId
                  OR f.SourceType = N'PO_DELIVERY' AND pl.PoId = (SELECT x.PoId FROM pur.Delivery x WHERE x.Id = f.SourceId))
        LEFT JOIN inv.StockDocumentLine sl ON f.SourceType = N'STOCK' AND sl.Id = f.SourceLineId AND sl.DocumentId = f.SourceId
        CROSS APPLY (SELECT CASE
            WHEN f.SourceType = N'CONTRACT' THEN N'C:' + CAST(f.SourceId AS nvarchar(20))
            WHEN f.SourceType = N'VARIATION' THEN N'C:' + CAST((SELECT x.ContractId FROM ctr.Variation x WHERE x.Id = f.SourceId) AS nvarchar(20))
            WHEN f.SourceType = N'SETTLEMENT' THEN N'C:' + CAST((SELECT x.ContractId FROM acp.FinalSettlement x WHERE x.Id = f.SourceId) AS nvarchar(20))
            WHEN f.SourceType = N'ACCEPTANCE' THEN N'C:' + CAST((SELECT x.ContractId FROM acp.Acceptance x WHERE x.Id = f.SourceId) AS nvarchar(20))
            WHEN pl.Id IS NOT NULL THEN N'M:' + CAST(pl.MaterialId AS nvarchar(20))
            WHEN f.SourceType IN (N'PO', N'PO_SETTLEMENT') THEN N'P:' + CAST(f.SourceId AS nvarchar(20))
            WHEN sl.Id IS NOT NULL THEN N'M:' + CAST(sl.MaterialId AS nvarchar(20))
            WHEN f.Stage = N'COMMITTED' THEN N'S:' + f.SourceType + N':' + CAST(f.SourceId AS nvarchar(20)) END AS PoolKey) k
        WHERE k.PoolKey IS NOT NULL
        GROUP BY f.WbsItemId, f.CostCodeId, k.PoolKey;
        """;

    private sealed record DelayHead(DateTime? StartDate, DateTime? PlannedEndDate);

    public async Task<DelayScenarioData> DelayDataAsync(long tenantId, long projectId, DateOnly monthStart)
    {
        using var g = await MultiAsync($"""
            {CostAllocationRepository.Decimals}
            SELECT p.StartDate, p.PlannedEndDate FROM prj.Project p WHERE p.TenantId = @tenantId AND p.Id = @projectId;

            WITH bud AS (
                SELECT l.CostCodeId, SUM(l.Amount) AS Amount FROM fin.BudgetLine l JOIN fin.Budget b ON b.Id = l.BudgetId
                WHERE b.TenantId = @tenantId AND b.ProjectId = @projectId AND b.IsCurrent = 1 AND b.IsDeleted = 0 GROUP BY l.CostCodeId),
            inc AS (
                SELECT f.CostCodeId, SUM(f.Amount) AS Incurred,
                       SUM(CASE WHEN f.EntryDate >= DATEADD(month, -3, @monthStart) AND f.EntryDate < @monthStart THEN f.Amount ELSE 0 END) AS Recent
                FROM fin.fn_ProjectCostAllocated(@tenantId, @projectId, @dec) f WHERE f.Stage = N'INCURRED' GROUP BY f.CostCodeId)
            SELECT cc.Id AS CostCodeId, cc.CostCode, cc.CostName, ISNULL(bud.Amount, 0) AS Budget, ISNULL(inc.Incurred, 0) AS Incurred,
                   ISNULL(inc.Recent, 0) AS IncurredRecent
            FROM est.CostCode cc LEFT JOIN bud ON bud.CostCodeId = cc.Id LEFT JOIN inc ON inc.CostCodeId = cc.Id
            WHERE cc.TenantId = @tenantId AND cc.IsTimeRelated = 1 AND (bud.CostCodeId IS NOT NULL OR inc.CostCodeId IS NOT NULL)
            ORDER BY cc.CostCode;
            """, new { tenantId, projectId, monthStart = monthStart.ToDateTime(TimeOnly.MinValue) });
        var h = await g.ReadFirstOrDefaultAsync<DelayHead>();
        var codes = (await g.ReadAsync<DelayCostRaw>()).ToList();
        return new DelayScenarioData(h?.StartDate is { } s ? DateOnly.FromDateTime(s) : null,
            h?.PlannedEndDate is { } e ? DateOnly.FromDateTime(e) : null, codes);
    }

    public async Task<IReadOnlyList<CostControlEntry>> EntriesAsync(long tenantId, long projectId, long? wbsItemId, long? costCodeId, int max) =>
        (await QueryAsync<CostControlEntry>($"""
            {CostAllocationRepository.Decimals}
            SELECT TOP (@max) e.EntryId, e.EntryDate, e.Stage, e.SourceType, e.SourceId, {LedgerRepository.SourceNo} AS SourceNo, pt.PartnerName, e.Basis,
                   e.Amount, l.Description
            FROM fin.fn_ProjectCostAllocated(@tenantId, @projectId, @dec) e
            JOIN fin.ProjectLedger l ON l.Id = e.EntryId
            LEFT JOIN core.Partner pt ON pt.Id = e.PartnerId
            WHERE EXISTS (SELECT e.WbsItemId, e.CostCodeId INTERSECT SELECT @wbsItemId, @costCodeId) AND e.Amount <> 0
            ORDER BY e.EntryDate DESC, e.EntryId DESC
            """, new { tenantId, projectId, wbsItemId, costCodeId, max })).ToList();
}

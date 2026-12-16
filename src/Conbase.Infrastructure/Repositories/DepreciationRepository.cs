using Conbase.Application.Abstractions;
using Conbase.Application.Equipment;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Repositories;

public sealed class DepreciationRepository(IDbSession db) : RepositoryBase(db), IDepreciationRepository
{
    public Task LockAsync(long companyId) =>
        ScalarAsync<int>("SELECT COUNT(*) FROM eqp.DepreciationRun WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @companyId", new { companyId });

    public Task<long?> PostedRunAsync(long companyId, long fiscalPeriodId) =>
        FirstAsync<long?>("SELECT Id FROM eqp.DepreciationRun WHERE CompanyId = @companyId AND FiscalPeriodId = @fiscalPeriodId AND Status = N'POSTED'",
            new { companyId, fiscalPeriodId });

    public Task<string?> LaterPostedRunAsync(long companyId, DateOnly after) =>
        FirstAsync<string?>("""
            SELECT TOP 1 fp.PeriodCode FROM eqp.DepreciationRun r JOIN core.FiscalPeriod fp ON fp.Id = r.FiscalPeriodId
            WHERE r.CompanyId = @companyId AND r.Status = N'POSTED' AND fp.StartDate > @after ORDER BY fp.StartDate DESC
            """, new { companyId, after });

    public async Task<IReadOnlyList<DepreciationAsset>> AssetsAsync(long tenantId, long companyId, DateOnly start, DateOnly end) =>
        (await QueryAsync<DepreciationAsset>("""
            SELECT e.Id AS EquipmentId, e.EquipmentCode, e.EquipmentName, e.PurchaseDate, e.PurchaseCost, e.ResidualValue, e.UsefulLifeMonths,
                   d.DisposalDate,
                   ISNULL((SELECT SUM(x.Amount) FROM eqp.Depreciation x JOIN eqp.DepreciationRun r ON r.Id = x.RunId
                           JOIN core.FiscalPeriod fp ON fp.Id = r.FiscalPeriodId
                           WHERE x.EquipmentId = e.Id AND r.Status = N'POSTED' AND fp.StartDate < @start), 0) AS OpeningAccumulated,
                   e.DepreciationMethod, e.TotalUnits,
                   ISNULL((SELECT SUM(u.Hours) FROM eqp.UsageLog u WHERE u.EquipmentId = e.Id AND u.UsageDate <= ISNULL(d.DisposalDate, @end)), 0) AS UsedUnits
            FROM eqp.Equipment e LEFT JOIN eqp.Disposal d ON d.EquipmentId = e.Id
            WHERE e.TenantId = @tenantId AND e.CompanyId = @companyId AND e.IsDeleted = 0 AND e.OwnershipType = N'OWNED'
              AND e.PurchaseDate IS NOT NULL AND e.PurchaseDate <= @end AND e.UsefulLifeMonths > 0 AND e.PurchaseCost > e.ResidualValue
              AND (e.Status = N'ACTIVE' OR d.DisposalDate >= @start)
            ORDER BY e.EquipmentCode
            """, new { tenantId, companyId, start, end })).ToList();

    public async Task<IReadOnlyList<AssignmentSpan>> SpansAsync(IReadOnlyList<long> equipmentIds, DateOnly start, DateOnly end)
    {
        var all = new List<AssignmentSpan>();
        foreach (var chunk in equipmentIds.Chunk(500))
            all.AddRange(await QueryAsync<AssignmentSpan>("""
                SELECT a.EquipmentId, a.ProjectId, p.ProjectCode, p.ProjectName, a.FromDate, a.ToDate
                FROM eqp.Assignment a JOIN prj.Project p ON p.Id = a.ProjectId
                WHERE a.EquipmentId IN @ids AND a.Status IN (N'ACTIVE', N'RETURNED') AND a.FromDate <= @end AND (a.ToDate IS NULL OR a.ToDate >= @start)
                """, new { ids = chunk, start, end }));
        return all;
    }

    public Task<long> InsertRunAsync(long tenantId, long companyId, long fiscalPeriodId, bool postToProjects, int assetCount, decimal total,
        decimal projectAmount, string? note, long userId) =>
        ScalarAsync<long>("""
            INSERT eqp.DepreciationRun(TenantId, CompanyId, FiscalPeriodId, PostToProjects, AssetCount, TotalAmount, ProjectAmount, Status, Note, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @companyId, @fiscalPeriodId, @postToProjects, @assetCount, @total, @projectAmount, N'POSTED', @note, @userId)
            """, new { tenantId, companyId, fiscalPeriodId, postToProjects, assetCount, total, projectAmount, note, userId });

    public Task<long> InsertLineAsync(long tenantId, long runId, long equipmentId, long fiscalPeriodId, decimal amount, decimal accumulated, long userId) =>
        ScalarAsync<long>("""
            INSERT eqp.Depreciation(TenantId, EquipmentId, FiscalPeriodId, Amount, AccumulatedAmount, CreatedBy, RunId)
            OUTPUT inserted.Id VALUES (@tenantId, @equipmentId, @fiscalPeriodId, @amount, @accumulated, @userId, @runId)
            """, new { tenantId, runId, equipmentId, fiscalPeriodId, amount, accumulated, userId });

    public Task<long> InsertShareAsync(long depreciationId, long projectId, int days, decimal amount) =>
        ScalarAsync<long>("""
            INSERT eqp.DepreciationAllocation(DepreciationId, ProjectId, Days, Amount) OUTPUT inserted.Id VALUES (@depreciationId, @projectId, @days, @amount)
            """, new { depreciationId, projectId, days, amount });

    private const string RunSelect = """
        SELECT r.Id, r.FiscalPeriodId, fp.PeriodCode, fp.StartDate, fp.EndDate, r.PostToProjects, r.AssetCount, r.TotalAmount, r.ProjectAmount, r.Status,
               r.Note, r.CancelReason, r.CancelledAt, cu.FullName AS CancelledByName, r.CreatedAt, u.FullName AS CreatedByName
        FROM eqp.DepreciationRun r JOIN core.FiscalPeriod fp ON fp.Id = r.FiscalPeriodId
             LEFT JOIN core.AppUser u ON u.Id = r.CreatedBy LEFT JOIN core.AppUser cu ON cu.Id = r.CancelledBy
        """;

    public async Task<IReadOnlyList<DepreciationRunListItem>> ListAsync(long tenantId, long companyId, int? year) =>
        (await QueryAsync<DepreciationRunListItem>($"""
            {RunSelect}
            WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND (@year IS NULL OR YEAR(fp.StartDate) = @year OR YEAR(fp.EndDate) = @year)
            ORDER BY fp.StartDate DESC, r.Id DESC
            """, new { tenantId, companyId, year })).ToList();

    public Task<DepreciationRunListItem?> GetAsync(long tenantId, long companyId, long id) =>
        FirstAsync<DepreciationRunListItem?>($"{RunSelect} WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.Id = @id",
            new { tenantId, companyId, id });

    private sealed record LineRow(long Id, long EquipmentId, string EquipmentCode, string EquipmentName, decimal PurchaseCost, decimal ResidualValue,
        int UsefulLifeMonths, decimal Amount, decimal AccumulatedAmount);
    private sealed record ShareRow(long DepreciationId, long ProjectId, string ProjectCode, string? ProjectName, int Days, decimal Amount);

    public async Task<IReadOnlyList<DepreciationLineDto>> LinesAsync(long runId)
    {
        using var g = await MultiAsync("""
            SELECT d.Id, d.EquipmentId, e.EquipmentCode, e.EquipmentName, e.PurchaseCost, e.ResidualValue, ISNULL(e.UsefulLifeMonths, 0) AS UsefulLifeMonths,
                   d.Amount, d.AccumulatedAmount
            FROM eqp.Depreciation d JOIN eqp.Equipment e ON e.Id = d.EquipmentId WHERE d.RunId = @runId ORDER BY e.EquipmentCode;

            SELECT a.DepreciationId, a.ProjectId, p.ProjectCode, p.ProjectName, a.Days, a.Amount
            FROM eqp.DepreciationAllocation a JOIN eqp.Depreciation d ON d.Id = a.DepreciationId JOIN prj.Project p ON p.Id = a.ProjectId
            WHERE d.RunId = @runId ORDER BY p.ProjectCode;
            """, new { runId });
        var lines = (await g.ReadAsync<LineRow>()).ToList();
        var shares = (await g.ReadAsync<ShareRow>()).ToLookup(s => s.DepreciationId);
        return lines.Select(l => new DepreciationLineDto(l.EquipmentId, l.EquipmentCode, l.EquipmentName, l.PurchaseCost, l.ResidualValue, l.UsefulLifeMonths,
            l.AccumulatedAmount - l.Amount, l.Amount, l.AccumulatedAmount,
            shares[l.Id].Select(s => new DepreciationShareDto(s.ProjectId, s.ProjectCode, s.ProjectName, s.Days, s.Amount)).ToList())).ToList();
    }

    public Task<DepreciationRunRow?> RowAsync(long tenantId, long companyId, long id) =>
        FirstAsync<DepreciationRunRow?>("""
            SELECT r.Id, r.CompanyId, r.FiscalPeriodId, r.Status, fp.StartDate, fp.EndDate, r.PostToProjects
            FROM eqp.DepreciationRun r JOIN core.FiscalPeriod fp ON fp.Id = r.FiscalPeriodId
            WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.Id = @id
            """, new { tenantId, companyId, id });

    public async Task<bool> CancelAsync(long id, string reason, long userId) =>
        await ExecAsync("""
            UPDATE eqp.DepreciationRun SET Status = N'CANCELLED', CancelReason = @reason, CancelledAt = SYSUTCDATETIME(), CancelledBy = @userId
            WHERE Id = @id AND Status = N'POSTED'
            """, new { id, reason, userId }) == 1;
}

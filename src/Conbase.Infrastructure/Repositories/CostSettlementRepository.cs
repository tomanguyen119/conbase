using Conbase.Application.Abstractions;
using Conbase.Application.Finance;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Repositories;

/// <summary>Cost settlement by WBS / project (V067). The lines are a snapshot; ledger, allocations and budgets are only read.</summary>
public sealed class CostSettlementRepository(IDbSession db) : RepositoryBase(db), ICostSettlementRepository
{
    public Task<CostSettlementProject?> ProjectAsync(long tenantId, long projectId) =>
        FirstAsync<CostSettlementProject?>("""
            SELECT p.CompanyId, p.ProjectCode, p.ProjectName, cu.CurrencyCode, CAST(cu.DecimalPlaces AS int) AS Decimals
            FROM prj.Project p JOIN core.Currency cu ON cu.Id = p.CurrencyId
            WHERE p.TenantId = @tenantId AND p.Id = @projectId AND p.IsDeleted = 0
            """, new { tenantId, projectId });

    public async Task<IReadOnlyList<CostSettlementWbs>> WbsAsync(long tenantId, long projectId) =>
        (await QueryAsync<CostSettlementWbs>("""
            SELECT Id, ParentId, WbsCode, WbsName, Status FROM prj.WbsItem WHERE TenantId = @tenantId AND ProjectId = @projectId ORDER BY WbsCode
            """, new { tenantId, projectId })).ToList();

    private static readonly string HeadSelect = $"""
        SELECT s.Id, s.ProjectId, s.WbsItemId, w.WbsCode, w.WbsName, s.SettlementNo, s.AsOfDate, s.Status, s.Note, s.Budget, s.Committed, s.Incurred, s.Settled,
               s.EstimateAtCompletion, s.WorkflowInstanceId, s.SubmittedAt, s.ApprovedAt, s.ReopenReason, s.ReopenRequestedAt, s.ReopenedAt, s.CreatedAt,
               u.FullName AS CreatedByName, {RowVersionB64("s.RowVersion")} AS RowVersion
        FROM fin.CostSettlement s LEFT JOIN prj.WbsItem w ON w.Id = s.WbsItemId LEFT JOIN core.AppUser u ON u.Id = s.CreatedBy
        """;

    private sealed record HeadRow(long Id, long ProjectId, long? WbsItemId, string? WbsCode, string? WbsName, string SettlementNo, DateTime AsOfDate,
        string Status, string? Note, decimal Budget, decimal Committed, decimal Incurred, decimal Settled, decimal EstimateAtCompletion, long? WorkflowInstanceId,
        DateTime? SubmittedAt, DateTime? ApprovedAt, string? ReopenReason, DateTime? ReopenRequestedAt, DateTime? ReopenedAt, DateTime CreatedAt,
        string? CreatedByName, string RowVersion)
    {
        public CostSettlementHead ToHead() => new(Id, ProjectId, WbsItemId, WbsCode, WbsName, SettlementNo, DateOnly.FromDateTime(AsOfDate), Status, Note, Budget,
            Committed, Incurred, Settled, EstimateAtCompletion, WorkflowInstanceId, SubmittedAt, ApprovedAt, ReopenReason, ReopenRequestedAt, ReopenedAt,
            CreatedAt, CreatedByName, RowVersion);
    }

    public async Task<IReadOnlyList<CostSettlementHead>> HeadsAsync(long tenantId, long projectId) =>
        (await QueryAsync<HeadRow>($"{HeadSelect} WHERE s.TenantId = @tenantId AND s.ProjectId = @projectId ORDER BY s.CreatedAt DESC, s.Id DESC",
            new { tenantId, projectId })).Select(r => r.ToHead()).ToList();

    public async Task<CostSettlementHead?> HeadAsync(long tenantId, long id) =>
        (await FirstAsync<HeadRow?>($"{HeadSelect} WHERE s.TenantId = @tenantId AND s.Id = @id", new { tenantId, id }))?.ToHead();

    public async Task<IReadOnlyList<CostSettlementLineDto>> LinesAsync(long settlementId) =>
        (await QueryAsync<CostSettlementLineDto>("""
            SELECT l.WbsItemId, w.WbsCode, w.WbsName, l.CostCodeId, cc.CostCode, cc.CostName, l.Budget, l.Committed, l.Incurred, l.Settled,
                   l.EstimateToComplete, l.EstimateAtCompletion, l.Variance
            FROM fin.CostSettlementLine l LEFT JOIN prj.WbsItem w ON w.Id = l.WbsItemId LEFT JOIN est.CostCode cc ON cc.Id = l.CostCodeId
            WHERE l.SettlementId = @settlementId ORDER BY l.SortOrder, l.Id
            """, new { settlementId })).ToList();

    public async Task<IReadOnlyList<(long Id, long? WbsItemId)>> OpenScopesForUpdateAsync(long projectId) =>
        (await QueryAsync<(long Id, long? WbsItemId)>("""
            SELECT Id, WbsItemId FROM fin.CostSettlement WITH (UPDLOCK, HOLDLOCK)
            WHERE ProjectId = @projectId AND Status IN (N'DRAFT', N'PENDING_APPROVAL', N'APPROVED', N'REOPEN_PENDING')
            """, new { projectId })).ToList();

    public Task<long> InsertAsync(long tenantId, long companyId, long projectId, long? wbsItemId, string settlementNo, DateOnly asOfDate, string? note, long userId) =>
        ScalarAsync<long>("""
            INSERT fin.CostSettlement(TenantId, CompanyId, ProjectId, WbsItemId, SettlementNo, AsOfDate, Note, CreatedBy) OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @projectId, @wbsItemId, @settlementNo, @asOfDate, @note, @userId);
            """, new { tenantId, companyId, projectId, wbsItemId, settlementNo, asOfDate = asOfDate.ToDateTime(TimeOnly.MinValue), note, userId });

    public async Task<bool> UpdateDraftAsync(long id, DateOnly asOfDate, string? note, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE fin.CostSettlement SET AsOfDate = @asOfDate, Note = @note, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'DRAFT' AND RowVersion = @rowVersion
            """, new { id, asOfDate = asOfDate.ToDateTime(TimeOnly.MinValue), note, rowVersion, userId }) == 1;

    public async Task<bool> SubmitAsync(long tenantId, long id, byte[] rowVersion, IReadOnlyList<CostSettlementLineDto> lines, long workflowInstanceId, long userId)
    {
        var n = await ExecAsync("""
            UPDATE fin.CostSettlement SET Status = N'PENDING_APPROVAL', WorkflowInstanceId = @workflowInstanceId, SubmittedAt = sysutcdatetime(),
                   Budget = @budget, Committed = @committed, Incurred = @incurred, Settled = @settled, EstimateAtCompletion = @eac,
                   UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'DRAFT' AND RowVersion = @rowVersion
            """, new
        {
            id, rowVersion, workflowInstanceId, userId, budget = lines.Sum(l => l.Budget), committed = lines.Sum(l => l.Committed),
            incurred = lines.Sum(l => l.Incurred), settled = lines.Sum(l => l.Settled), eac = lines.Sum(l => l.EstimateAtCompletion),
        });
        if (n == 0) return false;
        await ExecAsync("DELETE FROM fin.CostSettlementLine WHERE SettlementId = @id", new { id });
        var order = 0;
        foreach (var l in lines)
            await ExecAsync("""
                INSERT fin.CostSettlementLine(TenantId, SettlementId, WbsItemId, CostCodeId, Budget, Committed, Incurred, Settled, EstimateToComplete,
                    EstimateAtCompletion, Variance, SortOrder)
                VALUES (@tenantId, @id, @WbsItemId, @CostCodeId, @Budget, @Committed, @Incurred, @Settled, @EstimateToComplete, @EstimateAtCompletion, @Variance, @order)
                """, new
            {
                tenantId, id, l.WbsItemId, l.CostCodeId, l.Budget, l.Committed, l.Incurred, l.Settled, l.EstimateToComplete, l.EstimateAtCompletion, l.Variance,
                order = ++order,
            });
        return true;
    }

    public async Task<bool> RequestReopenAsync(long id, byte[] rowVersion, string reason, long workflowInstanceId, long userId) =>
        await ExecAsync("""
            UPDATE fin.CostSettlement SET Status = N'REOPEN_PENDING', ReopenReason = @reason, ReopenRequestedAt = sysutcdatetime(), ReopenRequestedBy = @userId,
                   WorkflowInstanceId = @workflowInstanceId, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'APPROVED' AND RowVersion = @rowVersion
            """, new { id, rowVersion, reason, workflowInstanceId, userId }) == 1;

    public Task SetStatusAsync(long id, string status, long userId) =>
        ExecAsync("""
            UPDATE fin.CostSettlement SET
                ApprovedAt = CASE WHEN @status = N'APPROVED' AND Status = N'PENDING_APPROVAL' THEN sysutcdatetime() ELSE ApprovedAt END,
                ReopenedAt = CASE WHEN @status = N'REOPENED' THEN sysutcdatetime() ELSE ReopenedAt END,
                -- a refused reopen request leaves the settlement approved, without the request
                ReopenReason = CASE WHEN @status = N'APPROVED' AND Status = N'REOPEN_PENDING' THEN NULL ELSE ReopenReason END,
                ReopenRequestedAt = CASE WHEN @status = N'APPROVED' AND Status = N'REOPEN_PENDING' THEN NULL ELSE ReopenRequestedAt END,
                ReopenRequestedBy = CASE WHEN @status = N'APPROVED' AND Status = N'REOPEN_PENDING' THEN NULL ELSE ReopenRequestedBy END,
                SubmittedAt = CASE WHEN @status = N'DRAFT' THEN NULL ELSE SubmittedAt END,
                Status = @status, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id
            """, new { id, status, userId });

    public async Task<bool> CancelDraftAsync(long id, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE fin.CostSettlement SET Status = N'CANCELLED', UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'DRAFT' AND RowVersion = @rowVersion
            """, new { id, rowVersion, userId }) == 1;

    public Task<decimal> PostedAfterAsync(long tenantId, long projectId, IReadOnlyCollection<long>? wbsItemIds, DateTime since) =>
        ScalarAsync<decimal>($"""
            {CostAllocationRepository.Decimals}
            SELECT ISNULL(SUM(f.Amount), 0) FROM fin.fn_ProjectCostAllocated(@tenantId, @projectId, @dec) f
            JOIN fin.ProjectLedger l ON l.Id = f.EntryId
            WHERE l.CreatedAt > @since AND (@all = 1 OR f.WbsItemId IN @ids)
            """, new { tenantId, projectId, since, all = wbsItemIds is null ? 1 : 0, ids = wbsItemIds is { Count: > 0 } ? wbsItemIds.ToArray() : [0L] });
}

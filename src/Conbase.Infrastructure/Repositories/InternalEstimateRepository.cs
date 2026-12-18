using Conbase.Application.Abstractions;
using Conbase.Application.Estimates;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Repositories;

/// <summary>V079 internal estimate from the contract estimate: contract references, target cost, lines for the margin table. Filtered by tenant.</summary>
public sealed class InternalEstimateRepository(IDbSession db) : RepositoryBase(db), IInternalEstimateRepository
{
    public Task<InternalHead?> HeadAsync(long tenantId, long boqId) =>
        FirstAsync<InternalHead?>("""
            SELECT b.Id AS BoqId, b.BoqNo, b.VersionNo, b.Status, b.IsLocked, b.BoqType, b.ProjectId, b.ContractBoqId, b.TargetCost, b.TotalAmount, cu.CurrencyCode,
                   c.BoqNo AS ContractBoqNo, c.VersionNo AS ContractVersionNo, c.Status AS ContractStatus
            FROM est.Boq b
            JOIN core.Currency cu ON cu.Id = b.CurrencyId
            LEFT JOIN est.Boq c ON c.Id = b.ContractBoqId AND c.TenantId = b.TenantId
            WHERE b.TenantId = @tenantId AND b.Id = @boqId
            """, new { tenantId, boqId });

    public async Task<IReadOnlyList<MarginItem>> ItemsAsync(long boqId) =>
        (await QueryAsync<MarginItem>("""
            SELECT bi.Id, bi.BoqId, bi.ParentItemId, bi.ItemNo, bi.ItemType, bi.Description, u.UomCode AS UomText, bi.Quantity, bi.UnitPrice, bi.Amount, bi.SortOrder,
                   bi.ContractItemId
            FROM est.BoqItem bi LEFT JOIN mat.Uom u ON u.Id = bi.UomId
            WHERE bi.BoqId = @boqId
            """, new { boqId })).ToList();

    public async Task<IReadOnlyList<ContractSourceDto>> ContractSourcesAsync(long tenantId, long companyId, long projectId, long currencyId) =>
        (await QueryAsync<ContractSourceDto>("""
            SELECT b.Id AS BoqId, b.BoqNo, b.VersionNo, b.Status, f.FileNo, f.FileName, b.VariantCode, b.TotalAmount,
                   (SELECT COUNT(*) FROM est.BoqItem i WHERE i.BoqId = b.Id AND i.ItemType <> N'SECTION') AS Items, b.CreatedAt
            FROM est.Boq b LEFT JOIN est.EstimateFile f ON f.Id = b.EstimateFileId
            WHERE b.TenantId = @tenantId AND b.CompanyId = @companyId AND b.ProjectId = @projectId AND b.CurrencyId = @currencyId
              AND b.BoqType = N'CONTRACT' AND b.IsDeleted = 0
            ORDER BY CASE b.Status WHEN N'SUPERSEDED' THEN 1 ELSE 0 END, b.BoqNo, b.VersionNo DESC
            """, new { tenantId, companyId, projectId, currencyId })).ToList();

    public Task SetContractOriginAsync(long boqId, long contractBoqId) =>
        ExecAsync("""
            UPDATE est.BoqItem SET ContractItemId = SourceItemId, SourceItemId = NULL WHERE BoqId = @boqId;
            UPDATE est.Boq SET ContractBoqId = @contractBoqId WHERE Id = @boqId;
            """, new { boqId, contractBoqId });

    public Task SetTargetCostAsync(long boqId, decimal? targetCost, long userId) =>
        ExecAsync("UPDATE est.Boq SET TargetCost = @targetCost, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @boqId",
            new { boqId, targetCost, userId });
}

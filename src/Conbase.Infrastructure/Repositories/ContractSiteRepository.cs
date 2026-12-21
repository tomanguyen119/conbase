using Conbase.Application.Abstractions;
using Conbase.Application.Finance;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Repositories;

/// <summary>D6-04 (V126): site quantity verified per subcontract (ops.ProgressEntry.ContractId) against the contract's acceptances.</summary>
public sealed class ContractSiteRepository(IDbSession db) : RepositoryBase(db), IContractSiteRepository
{
    public async Task<IReadOnlyDictionary<long, decimal>> VerifiedByContractAsync(long contractId, IReadOnlyCollection<long> boqItemIds) =>
        boqItemIds.Count == 0 ? new Dictionary<long, decimal>() :
        (await QueryAsync<(long BoqItemId, decimal Qty)>("""
            SELECT e.BoqItemId, SUM(e.Quantity) FROM ops.ProgressEntry e
            WHERE e.ContractId = @contractId AND e.BoqItemId IN @boqItemIds AND e.IsDeleted = 0 AND e.Status = N'VERIFIED'
            GROUP BY e.BoqItemId
            """, new { contractId, boqItemIds })).ToDictionary(x => x.BoqItemId, x => x.Qty);

    public async Task<IReadOnlyDictionary<long, (decimal Approved, decimal Pending)>> AcceptedByContractAsync(long contractId,
        IReadOnlyCollection<long> boqItemIds, long? excludeAcceptanceId) =>
        boqItemIds.Count == 0 ? new Dictionary<long, (decimal, decimal)>() :
        (await QueryAsync<(long BoqItemId, decimal Approved, decimal Pending)>("""
            SELECT l.BoqItemId,
                   ISNULL(SUM(CASE WHEN a.Status = N'APPROVED' THEN l.CurrentQuantity END), 0),
                   ISNULL(SUM(CASE WHEN a.Status = N'PENDING_APPROVAL' THEN l.CurrentQuantity END), 0)
            FROM acp.AcceptanceLine l JOIN acp.Acceptance a ON a.Id = l.AcceptanceId
            WHERE a.ContractId = @contractId AND a.IsDeleted = 0 AND a.Status IN (N'APPROVED', N'PENDING_APPROVAL') AND l.BoqItemId IN @boqItemIds
              AND (@excludeAcceptanceId IS NULL OR a.Id <> @excludeAcceptanceId)
            GROUP BY l.BoqItemId
            """, new { contractId, boqItemIds, excludeAcceptanceId })).ToDictionary(x => x.BoqItemId, x => (x.Approved, x.Pending));

    public async Task<IReadOnlyDictionary<long, (string? ItemNo, string? Description)>> BoqItemsAsync(IReadOnlyCollection<long> boqItemIds) =>
        boqItemIds.Count == 0 ? new Dictionary<long, (string?, string?)>() :
        (await QueryAsync<(long Id, string? ItemNo, string? Description)>("SELECT Id, ItemNo, Description FROM est.BoqItem WHERE Id IN @boqItemIds",
            new { boqItemIds })).ToDictionary(x => x.Id, x => (x.ItemNo, x.Description));

    public Task<string?> RuleAsync(long acceptanceId) =>
        FirstAsync<string?>("SELECT QuantityCapRule FROM acp.Acceptance WHERE Id = @acceptanceId", new { acceptanceId });

    public Task SetRuleAsync(long acceptanceId, string? rule) =>
        ExecAsync("UPDATE acp.Acceptance SET QuantityCapRule = @rule WHERE Id = @acceptanceId", new { acceptanceId, rule });

    public async Task<IReadOnlyList<ContractSiteOverview>> OverviewAsync(long contractId) =>
        (await QueryAsync<ContractSiteOverview>("""
            SELECT cl.BoqItemId, bi.ItemNo, bi.Description, u.UomCode, cl.Id AS ContractLineId, CAST(cl.ContractQuantity + cl.VariationQuantity AS decimal(19,6)) AS ContractQuantity,
                   ISNULL((SELECT SUM(e.Quantity) FROM ops.ProgressEntry e WHERE e.ContractId = cl.ContractId AND e.BoqItemId = cl.BoqItemId
                           AND e.IsDeleted = 0 AND e.Status = N'VERIFIED'), 0) AS Verified,
                   ISNULL((SELECT SUM(e.Quantity) FROM ops.ProgressEntry e WHERE e.ContractId = cl.ContractId AND e.BoqItemId = cl.BoqItemId
                           AND e.IsDeleted = 0 AND e.Status IN (N'DRAFT', N'SUBMITTED')), 0) AS Submitted,
                   ISNULL((SELECT SUM(l.CurrentQuantity) FROM acp.AcceptanceLine l JOIN acp.Acceptance a ON a.Id = l.AcceptanceId
                           WHERE a.ContractId = cl.ContractId AND l.BoqItemId = cl.BoqItemId AND a.IsDeleted = 0 AND a.Status = N'APPROVED'), 0) AS Accepted,
                   ISNULL((SELECT SUM(l.CurrentQuantity) FROM acp.AcceptanceLine l JOIN acp.Acceptance a ON a.Id = l.AcceptanceId
                           WHERE a.ContractId = cl.ContractId AND l.BoqItemId = cl.BoqItemId AND a.IsDeleted = 0 AND a.Status = N'PENDING_APPROVAL'), 0) AS Pending
            FROM ctr.ContractLine cl JOIN est.BoqItem bi ON bi.Id = cl.BoqItemId LEFT JOIN mat.Uom u ON u.Id = bi.UomId
            WHERE cl.ContractId = @contractId
            ORDER BY bi.ItemNo, cl.Id
            """, new { contractId })).ToList();

    public async Task<bool> CrewLaborOverlapAsync(long contractId, IReadOnlyCollection<long> boqItemIds) =>
        boqItemIds.Count > 0 && await ScalarAsync<int>("""
            SELECT CASE WHEN EXISTS (SELECT 1 FROM res.CrewAttendance a JOIN res.Crew c ON c.Id = a.CrewId
                                     WHERE c.ContractId = @contractId AND a.IsDeleted = 0 AND a.Status = N'APPROVED' AND a.RateSource = N'CONTRACT' AND a.CostAmount > 0)
                         AND EXISTS (SELECT 1 FROM est.BoqItem bi JOIN mat.Uom u ON u.Id = bi.UomId WHERE bi.Id IN @boqItemIds AND u.UomCode = N'CONG')
                        THEN 1 ELSE 0 END
            """, new { contractId, boqItemIds }) == 1;
}

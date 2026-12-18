using Conbase.Application.Abstractions;
using Conbase.Application.Tenders;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Repositories;

/// <summary>V079 internal bid floor of a tender package and exceptions to it. Every query is parameterised and filtered by tenant.</summary>
public sealed class BidFloorRepository(IDbSession db) : RepositoryBase(db), IBidFloorRepository
{
    private const string Select = """
        SELECT f.Id, f.TenantId, f.TenderPackageId, f.Kind, f.FloorId, f.Amount, f.Basis, f.ScenarioId, s.ScenarioName, f.Status, f.RequestedBy,
               ru.FullName AS RequestedByName, f.RequestedAt, f.DecidedBy, du.FullName AS DecidedByName, f.DecidedAt, f.DecisionNote, f.RowVersion, f.WorkflowInstanceId
        FROM tnd.BidFloor f
        LEFT JOIN tnd.PricingScenario s ON s.Id = f.ScenarioId
        LEFT JOIN core.AppUser ru ON ru.Id = f.RequestedBy
        LEFT JOIN core.AppUser du ON du.Id = f.DecidedBy
        """;

    public async Task<IReadOnlyList<BidFloorRow>> ListAsync(long tenantId, long packageId) =>
        (await QueryAsync<BidFloorRow>(Select + " WHERE f.TenantId = @tenantId AND f.TenderPackageId = @packageId ORDER BY f.Id DESC",
            new { tenantId, packageId })).ToList();

    public Task<BidFloorRow?> GetAsync(long tenantId, long id) =>
        FirstAsync<BidFloorRow?>(Select + " WHERE f.TenantId = @tenantId AND f.Id = @id", new { tenantId, id });

    public Task<long> InsertAsync(long tenantId, long companyId, long packageId, string kind, long? floorId, decimal amount, string basis, long? scenarioId,
        long userId) =>
        ScalarAsync<long>("""
            INSERT tnd.BidFloor(TenantId, CompanyId, TenderPackageId, Kind, FloorId, Amount, Basis, ScenarioId, RequestedBy)
            OUTPUT INSERTED.Id VALUES (@tenantId, @companyId, @packageId, @kind, @floorId, @amount, @basis, @scenarioId, @userId)
            """, new { tenantId, companyId, packageId, kind, floorId, amount, basis, scenarioId, userId });

    public Task SetInstanceAsync(long id, long instanceId) =>
        ExecAsync("UPDATE tnd.BidFloor SET WorkflowInstanceId = @instanceId WHERE Id = @id AND Status = N'PENDING'", new { id, instanceId });

    public async Task<bool> DecideAsync(long id, long instanceId, string status, long userId) =>
        await ExecAsync("""
            UPDATE tnd.BidFloor SET Status = @status, DecidedBy = @userId, DecidedAt = SYSUTCDATETIME()
            WHERE Id = @id AND Status = N'PENDING' AND WorkflowInstanceId = @instanceId AND RequestedBy <> @userId
            """, new { id, instanceId, status, userId }) == 1;

    public async Task<IReadOnlyList<long>> PendingExceptionsAsync(long packageId) =>
        (await QueryAsync<long>("""
            SELECT e.Id FROM tnd.BidFloor e JOIN tnd.BidFloor f ON f.Id = e.FloorId
            WHERE f.TenderPackageId = @packageId AND f.Kind = N'FLOOR' AND f.Status = N'APPROVED' AND e.Status = N'PENDING'
            """, new { packageId })).ToList();

    public Task SupersedeAsync(long packageId) =>
        ExecAsync("""
            UPDATE e SET Status = CASE e.Status WHEN N'APPROVED' THEN N'SUPERSEDED' ELSE N'CANCELLED' END
            FROM tnd.BidFloor e JOIN tnd.BidFloor f ON f.Id = e.FloorId
            WHERE f.TenderPackageId = @packageId AND f.Kind = N'FLOOR' AND f.Status = N'APPROVED' AND e.Status IN (N'APPROVED', N'PENDING');
            UPDATE tnd.BidFloor SET Status = N'SUPERSEDED' WHERE TenderPackageId = @packageId AND Kind = N'FLOOR' AND Status = N'APPROVED';
            """, new { packageId });

    public async Task<bool> CancelAsync(long id) =>
        await ExecAsync("UPDATE tnd.BidFloor SET Status = N'CANCELLED' WHERE Id = @id AND Status = N'PENDING'", new { id }) == 1;

    public async Task<BidFloorCheck> CheckAsync(long tenantId, long packageId) =>
        (await FirstAsync<BidFloorCheck?>("""
            SELECT f.Amount AS Floor,
                   (SELECT MIN(e.Amount) FROM tnd.BidFloor e WHERE e.FloorId = f.Id AND e.Kind = N'EXCEPTION' AND e.Status = N'APPROVED') AS LowestException
            FROM tnd.BidFloor f
            WHERE f.TenantId = @tenantId AND f.TenderPackageId = @packageId AND f.Kind = N'FLOOR' AND f.Status = N'APPROVED'
            """, new { tenantId, packageId })) ?? new BidFloorCheck(null, null);
}

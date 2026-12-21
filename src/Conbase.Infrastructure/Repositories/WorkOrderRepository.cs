using Conbase.Application.Abstractions;
using Conbase.Application.Work;
using Conbase.Infrastructure.Data;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

/// <summary>D6-04 (V126): work orders = prj.ProjectTask rows with TaskType WORK_ORDER.</summary>
public sealed class WorkOrderRepository(IDbSession db) : RepositoryBase(db), IWorkOrderRepository
{
    private const string Select = """
        SELECT t.Id AS TaskId, t.TaskNo, t.ProjectId, t.Title, t.StatusCode, ISNULL(s.StatusName, t.StatusCode) AS StatusName, ISNULL(s.Category, N'TODO') AS Category,
               t.BoqItemId, bi.ItemNo, bi.Description AS BoqDescription, u.UomCode, t.AssignedQuantity, t.ContractId, ct.ContractNo,
               ISNULL(pc.PartnerName, pw.PartnerName) AS PartnerName, t.CrewId, cr.CrewName, t.AssigneeUserId, au.FullName AS AssigneeName, t.DueDate,
               CASE WHEN t.ContractId IS NULL THEN NULL ELSE ISNULL((SELECT SUM(e.Quantity) FROM ops.ProgressEntry e
                    WHERE e.ContractId = t.ContractId AND e.BoqItemId = t.BoqItemId AND e.IsDeleted = 0 AND e.Status = N'VERIFIED'), 0) END AS Verified,
               CASE WHEN t.ContractId IS NULL THEN NULL ELSE ISNULL((SELECT SUM(al.CurrentQuantity) FROM acp.Acceptance a JOIN acp.AcceptanceLine al ON al.AcceptanceId = a.Id
                    WHERE a.ContractId = t.ContractId AND al.BoqItemId = t.BoqItemId AND a.IsDeleted = 0 AND a.Status = N'APPROVED'), 0) END AS Accepted
        FROM prj.ProjectTask t
             LEFT JOIN prj.TaskStatus s ON s.TenantId = t.TenantId AND s.StatusCode = t.StatusCode
             JOIN est.BoqItem bi ON bi.Id = t.BoqItemId LEFT JOIN mat.Uom u ON u.Id = bi.UomId
             LEFT JOIN ctr.Contract ct ON ct.Id = t.ContractId LEFT JOIN core.Partner pc ON pc.Id = ct.PartnerId
             LEFT JOIN res.Crew cr ON cr.Id = t.CrewId LEFT JOIN core.Partner pw ON pw.Id = cr.PartnerId
             LEFT JOIN core.AppUser au ON au.Id = t.AssigneeUserId
        """;

    public async Task<PagedResult<WorkOrderItem>> ListAsync(long tenantId, long projectId, long? contractId, long? crewId, bool openOnly, int page, int pageSize)
    {
        const string where = """
            t.TenantId = @tenantId AND t.ProjectId = @projectId AND t.IsDeleted = 0 AND t.TaskType = N'WORK_ORDER'
            AND (@contractId IS NULL OR t.ContractId = @contractId) AND (@crewId IS NULL OR t.CrewId = @crewId)
            AND (@openOnly = 0 OR ISNULL(s.Category, N'TODO') IN (N'TODO', N'IN_PROGRESS'))
            """;
        var p = new { tenantId, projectId, contractId, crewId, openOnly, offset = (page - 1) * pageSize, pageSize };
        var total = await ScalarAsync<long>($"""
            SELECT COUNT_BIG(*) FROM prj.ProjectTask t LEFT JOIN prj.TaskStatus s ON s.TenantId = t.TenantId AND s.StatusCode = t.StatusCode WHERE {where}
            """, p);
        var items = await QueryAsync<WorkOrderItem>($"{Select} WHERE {where} ORDER BY t.Id DESC OFFSET @offset ROWS FETCH NEXT @pageSize ROWS ONLY", p);
        return new PagedResult<WorkOrderItem>(items.ToList(), page, pageSize, total);
    }

    public Task<WorkOrderItem?> GetAsync(long tenantId, long taskId) =>
        FirstAsync<WorkOrderItem?>($"{Select} WHERE t.TenantId = @tenantId AND t.Id = @taskId AND t.IsDeleted = 0 AND t.TaskType = N'WORK_ORDER'", new { tenantId, taskId });

    public Task<WorkOrderContractLine?> ContractLineAsync(long tenantId, long companyId, long projectId, long contractId, long boqItemId, long? exceptTaskId) =>
        FirstAsync<WorkOrderContractLine?>("""
            SELECT c.Id AS ContractId, c.ContractNo, c.ContractType, c.Direction, c.Status,
                   (SELECT SUM(l.ContractQuantity + ISNULL(l.VariationQuantity, 0)) FROM ctr.ContractLine l WHERE l.ContractId = c.Id AND l.BoqItemId = @boqItemId) AS ContractQuantity,
                   ISNULL((SELECT SUM(t.AssignedQuantity) FROM prj.ProjectTask t WITH (UPDLOCK, HOLDLOCK)
                           LEFT JOIN prj.TaskStatus s ON s.TenantId = t.TenantId AND s.StatusCode = t.StatusCode
                           WHERE t.ContractId = c.Id AND t.BoqItemId = @boqItemId AND t.IsDeleted = 0 AND t.TaskType = N'WORK_ORDER'
                             AND ISNULL(s.Category, N'TODO') <> N'CANCELLED' AND (@exceptTaskId IS NULL OR t.Id <> @exceptTaskId)), 0) AS Assigned
            FROM ctr.Contract c
            WHERE c.TenantId = @tenantId AND c.CompanyId = @companyId AND c.Id = @contractId AND c.ProjectId = @projectId AND c.IsDeleted = 0
              AND EXISTS (SELECT 1 FROM ctr.ContractLine l WHERE l.ContractId = c.Id AND l.BoqItemId = @boqItemId)
            """, new { tenantId, companyId, projectId, contractId, boqItemId, exceptTaskId });

    public Task SetWorkOrderAsync(long taskId, long boqItemId, decimal quantity, long? contractId, long? crewId, long userId) =>
        ExecAsync("""
            UPDATE prj.ProjectTask SET TaskType = N'WORK_ORDER', BoqItemId = @boqItemId, AssignedQuantity = @quantity, ContractId = @contractId, CrewId = @crewId,
                   UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @taskId
            """, new { taskId, boqItemId, quantity, contractId, crewId, userId });

    public async Task<bool> SetQuantityAsync(long taskId, decimal quantity, long userId) =>
        await ExecAsync("""
            UPDATE prj.ProjectTask SET AssignedQuantity = @quantity, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @taskId AND IsDeleted = 0 AND TaskType = N'WORK_ORDER'
            """, new { taskId, quantity, userId }) == 1;
}

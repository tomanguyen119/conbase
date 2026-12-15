using Conbase.Application.Abstractions;
using Conbase.Application.Equipment;
using Conbase.Infrastructure.Data;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

public sealed class AssetCountRepository(IDbSession db) : RepositoryBase(db), IAssetCountRepository
{
    public async Task<PagedResult<AssetCountListItem>> ListAsync(long tenantId, long companyId, AssetCountQuery q)
    {
        const string where = """
            c.TenantId = @tenantId AND c.CompanyId = @companyId AND (@status IS NULL OR c.Status = @status)
            AND (@from IS NULL OR c.CountDate >= @from) AND (@to IS NULL OR c.CountDate <= @to)
            AND (@search IS NULL OR c.CountNo LIKE @search OR w.WarehouseName LIKE @search OR p.ProjectCode LIKE @search)
            """;
        const string from = "FROM eqp.AssetCount c LEFT JOIN inv.Warehouse w ON w.Id = c.WarehouseId LEFT JOIN prj.Project p ON p.Id = c.ProjectId";
        var p = new { tenantId, companyId, status = q.Status, from = q.From, to = q.To, search = Like(q.Search), q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {from} WHERE {where}", p);
        var items = await QueryAsync<AssetCountListItem>($"""
            SELECT c.Id, c.CountNo, c.CountDate, c.WarehouseId, w.WarehouseName, c.ProjectId, p.ProjectCode, c.Status,
                   (SELECT COUNT(*) FROM eqp.AssetCountLine l WHERE l.CountId = c.Id) AS Lines,
                   (SELECT COUNT(*) FROM eqp.AssetCountLine l WHERE l.CountId = c.Id AND l.Result IS NOT NULL) AS Checked,
                   (SELECT COUNT(*) FROM eqp.AssetCountLine l WHERE l.CountId = c.Id AND l.Result = N'MISSING') AS Missing,
                   (SELECT COUNT(*) FROM eqp.AssetCountLine l WHERE l.CountId = c.Id AND l.Result = N'ELSEWHERE') AS Elsewhere,
                   (SELECT COUNT(*) FROM eqp.AssetCountLine l WHERE l.CountId = c.Id AND l.Result IN (N'FOUND', N'ELSEWHERE')
                       AND l.ActualCondition IS NOT NULL AND l.ActualCondition <> l.ExpectedCondition) AS ConditionChanged,
                   (SELECT COUNT(*) FROM eqp.AssetCountLine l WHERE l.CountId = c.Id AND c.Status = N'COMPLETED' AND l.ResolvedAction IS NULL
                       AND (l.Result IN (N'MISSING', N'ELSEWHERE') OR (l.Result = N'FOUND' AND l.ActualCondition IS NOT NULL
                            AND l.ActualCondition <> l.ExpectedCondition))) AS Unresolved
            {from} WHERE {where} ORDER BY c.CountDate DESC, c.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<AssetCountListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    private sealed record Head(long Id, string CountNo, DateOnly CountDate, long? WarehouseId, string? WarehouseName, long? ProjectId, string? ProjectCode,
        string? ProjectName, string? Members, string? Note, string? Conclusion, string Status, DateTime? CompletedAt, string? CompletedByName,
        string? CancelReason, DateTime CreatedAt, string? CreatedByName, string RowVersion, string CompanyName);

    public async Task<AssetCountDetail?> GetAsync(long tenantId, long companyId, long id)
    {
        using var g = await MultiAsync($"""
            SELECT c.Id, c.CountNo, c.CountDate, c.WarehouseId, w.WarehouseName, c.ProjectId, p.ProjectCode, p.ProjectName, c.Members, c.Note, c.Conclusion,
                   c.Status, c.CompletedAt, cu.FullName AS CompletedByName, c.CancelReason, c.CreatedAt, u.FullName AS CreatedByName,
                   {RowVersionB64("c.RowVersion")} AS RowVersion, co.CompanyName
            FROM eqp.AssetCount c JOIN core.Company co ON co.Id = c.CompanyId LEFT JOIN inv.Warehouse w ON w.Id = c.WarehouseId
                 LEFT JOIN prj.Project p ON p.Id = c.ProjectId LEFT JOIN core.AppUser cu ON cu.Id = c.CompletedBy LEFT JOIN core.AppUser u ON u.Id = c.CreatedBy
            WHERE c.TenantId = @tenantId AND c.CompanyId = @companyId AND c.Id = @id;

            SELECT l.Id, l.EquipmentId, e.EquipmentCode, e.EquipmentName, e.EquipmentType, e.Model, e.SerialNo, e.PlateNo, e.OwnershipType,
                   CASE WHEN e.OwnershipType = N'OWNED' THEN e.PurchaseCost ELSE 0 END AS OriginalCost, l.ExpectedWarehouseId,
                   ew.WarehouseName AS ExpectedWarehouseName, l.ExpectedProjectId, ep.ProjectCode AS ExpectedProjectCode, l.ExpectedCondition, l.Result,
                   l.ActualCondition, l.Note, l.CheckedAt, ku.FullName AS CheckedByName, l.ResolvedAction, l.ResolutionNote, l.ResolvedAt,
                   ru.FullName AS ResolvedByName, e.Status AS EquipmentStatus
            FROM eqp.AssetCountLine l JOIN eqp.AssetCount c ON c.Id = l.CountId JOIN eqp.Equipment e ON e.Id = l.EquipmentId
                 LEFT JOIN inv.Warehouse ew ON ew.Id = l.ExpectedWarehouseId LEFT JOIN prj.Project ep ON ep.Id = l.ExpectedProjectId
                 LEFT JOIN core.AppUser ku ON ku.Id = l.CheckedBy LEFT JOIN core.AppUser ru ON ru.Id = l.ResolvedBy
            WHERE l.CountId = @id AND c.TenantId = @tenantId AND c.CompanyId = @companyId ORDER BY e.EquipmentCode, l.Id;
            """, new { tenantId, companyId, id });
        var h = await g.ReadFirstOrDefaultAsync<Head>();
        if (h is null) return null;
        var lines = (await g.ReadAsync<AssetCountLineDto>()).ToList();
        return new AssetCountDetail(h.Id, h.CountNo, h.CountDate, h.WarehouseId, h.WarehouseName, h.ProjectId, h.ProjectCode, h.ProjectName, h.Members,
            h.Note, h.Conclusion, h.Status, h.CompletedAt, h.CompletedByName, h.CancelReason, h.CreatedAt, h.CreatedByName, h.RowVersion, h.CompanyName, lines);
    }

    public Task<AssetCountRow?> RowAsync(long tenantId, long companyId, long id, bool forUpdate = false) =>
        FirstAsync<AssetCountRow?>($"""
            SELECT Id, Status, WarehouseId, ProjectId, CountDate, CountNo FROM eqp.AssetCount {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")}
            WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id
            """, new { tenantId, companyId, id });

    public Task<long> InsertAsync(long tenantId, long companyId, string no, DateOnly date, long? warehouseId, long? projectId, string? members, string? note, long userId) =>
        ScalarAsync<long>("""
            INSERT eqp.AssetCount(TenantId, CompanyId, CountNo, CountDate, WarehouseId, ProjectId, Members, Note, Status, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @companyId, @no, @date, @warehouseId, @projectId, @members, @note, N'DRAFT', @userId)
            """, new { tenantId, companyId, no, date, warehouseId, projectId, members, note, userId });

    public Task<int> SnapshotAsync(long countId, long companyId, long? warehouseId, long? projectId) =>
        ExecAsync("""
            INSERT eqp.AssetCountLine(CountId, EquipmentId, ExpectedWarehouseId, ExpectedProjectId, ExpectedCondition)
            SELECT @countId, e.Id, e.CurrentWarehouseId, e.CurrentProjectId, e.Condition
            FROM eqp.Equipment e
            WHERE e.CompanyId = @companyId AND e.IsDeleted = 0 AND e.Status = N'ACTIVE'
              AND (@warehouseId IS NULL OR e.CurrentWarehouseId = @warehouseId) AND (@projectId IS NULL OR e.CurrentProjectId = @projectId)
            """, new { countId, companyId, warehouseId, projectId });

    public async Task<bool> UpdateLineAsync(long countId, long lineId, string? result, string? condition, string? note, long userId) =>
        await ExecAsync("""
            UPDATE eqp.AssetCountLine SET Result = @result, ActualCondition = @condition, Note = @note,
                   CheckedAt = CASE WHEN @result IS NULL THEN NULL ELSE SYSUTCDATETIME() END, CheckedBy = CASE WHEN @result IS NULL THEN NULL ELSE @userId END
            WHERE Id = @lineId AND CountId = @countId
            """, new { countId, lineId, result, condition, note, userId }) == 1;

    public Task<int> UncheckedAsync(long countId) =>
        ScalarAsync<int>("SELECT COUNT(*) FROM eqp.AssetCountLine WHERE CountId = @countId AND Result IS NULL", new { countId });

    public async Task<bool> CompleteAsync(long id, string? conclusion, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE eqp.AssetCount SET Status = N'COMPLETED', Conclusion = @conclusion, CompletedAt = SYSUTCDATETIME(), CompletedBy = @userId,
                   UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'DRAFT' AND RowVersion = @rowVersion
            """, new { id, conclusion, rowVersion, userId }) == 1;

    public async Task<bool> CancelAsync(long id, string reason, long userId) =>
        await ExecAsync("""
            UPDATE eqp.AssetCount SET Status = N'CANCELLED', CancelReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'DRAFT'
            """, new { id, reason, userId }) == 1;

    public Task<AssetCountLineRow?> LineAsync(long countId, long lineId) =>
        FirstAsync<AssetCountLineRow?>("""
            SELECT l.Id, l.EquipmentId, l.ExpectedCondition, l.Result, l.ActualCondition, l.ResolvedAction, e.OwnershipType
            FROM eqp.AssetCountLine l JOIN eqp.Equipment e ON e.Id = l.EquipmentId WHERE l.CountId = @countId AND l.Id = @lineId
            """, new { countId, lineId });

    public async Task<bool> ResolveLineAsync(long countId, long lineId, string action, string? note, long userId) =>
        await ExecAsync("""
            UPDATE eqp.AssetCountLine SET ResolvedAction = @action, ResolutionNote = @note, ResolvedAt = SYSUTCDATETIME(), ResolvedBy = @userId
            WHERE Id = @lineId AND CountId = @countId AND ResolvedAction IS NULL
            """, new { countId, lineId, action, note, userId }) == 1;
}

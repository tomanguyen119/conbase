using Conbase.Application.Abstractions;
using Conbase.Application.Purchasing;
using Conbase.Application.Subcontracts;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

public sealed class WorkPackageRepository(IDbSession db) : RepositoryBase(db), IWorkPackageRepository
{
    private static readonly Dictionary<string, string> Sorts = new()
    {
        ["packageCode"] = "w.PackageCode", ["packageName"] = "w.PackageName", ["budgetAmount"] = "w.BudgetAmount", ["plannedStart"] = "w.PlannedStart",
        ["status"] = "w.Status", ["projectName"] = "p.ProjectName",
    };

    public async Task<PagedResult<WorkPackageListItem>> ListAsync(long tenantId, long companyId, WorkPackageQuery q, ProjectScope scope, long userId)
    {
        var where = $"""
            w.TenantId = @tenantId AND w.CompanyId = @companyId AND w.IsDeleted = 0 AND p.IsDeleted = 0
            AND (@projectId IS NULL OR w.ProjectId = @projectId) AND (@status IS NULL OR w.Status = @status)
            AND (@search IS NULL OR w.PackageCode LIKE @search OR w.PackageName LIKE @search OR p.ProjectCode LIKE @search)
            AND {ScopeSql.ProjectPredicate}
            """;
        const string from = "FROM sub.WorkPackage w JOIN prj.Project p ON p.Id = w.ProjectId LEFT JOIN ctr.Contract c ON c.Id = w.ContractId";
        var p = ScopeSql.Params(scope, userId, new { tenantId, companyId, projectId = q.ProjectId, status = q.Status, search = Like(q.Search), q.Offset, q.PageSize });
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {from} WHERE {where}", p);
        var order = q.Sort is null || !Sorts.ContainsKey(q.Sort) ? "w.CreatedAt DESC" : q.ResolveSort(Sorts, "w.Id");
        var items = await QueryAsync<WorkPackageListItem>($"""
            SELECT w.Id, w.PackageCode, w.PackageName, w.ProjectId, p.ProjectCode, p.ProjectName, w.BudgetAmount, w.PlannedStart, w.PlannedEnd,
                   (SELECT COUNT(*) FROM sub.WorkPackageItem i WHERE i.WorkPackageId = w.Id) AS Items, w.ContractId, c.ContractNo, w.Status
            {from} WHERE {where} ORDER BY {order}, w.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<WorkPackageListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    private const string HeadSelect = "SELECT w.Id, w.TenantId, w.CompanyId, w.ProjectId, w.PackageCode, w.PackageName, w.ContractId, w.Status FROM sub.WorkPackage w";

    public Task<WorkPackageHeadRow?> GetHeadAsync(long tenantId, long companyId, long id, bool forUpdate = false) =>
        FirstAsync<WorkPackageHeadRow?>($"""
            {(forUpdate ? HeadSelect + " WITH (UPDLOCK, ROWLOCK)" : HeadSelect)}
            WHERE w.TenantId = @tenantId AND w.CompanyId = @companyId AND w.Id = @id AND w.IsDeleted = 0
            """, new { tenantId, companyId, id });

    private sealed record DetailRow(long Id, string PackageCode, string PackageName, long ProjectId, string ProjectCode, string ProjectName,
        string? ScopeOfWork, decimal BudgetAmount, DateOnly? PlannedStart, DateOnly? PlannedEnd, long? ContractId, string? ContractNo, string? ContractStatus,
        decimal? ContractValue, string Status, string RowVersion, DateTime CreatedAt);

    public async Task<WorkPackageDetail?> GetAsync(long tenantId, long id)
    {
        using var g = await MultiAsync($"""
            SELECT w.Id, w.PackageCode, w.PackageName, w.ProjectId, p.ProjectCode, p.ProjectName, w.ScopeOfWork, w.BudgetAmount, w.PlannedStart, w.PlannedEnd,
                   w.ContractId, c.ContractNo, c.Status AS ContractStatus, c.CurrentValue AS ContractValue, w.Status, {RowVersionB64("w.RowVersion")} AS RowVersion,
                   w.CreatedAt
            FROM sub.WorkPackage w JOIN prj.Project p ON p.Id = w.ProjectId LEFT JOIN ctr.Contract c ON c.Id = w.ContractId
            WHERE w.TenantId = @tenantId AND w.Id = @id AND w.IsDeleted = 0;

            SELECT i.Id, i.BoqItemId, COALESCE(bi.ItemNo, i.ItemNo) AS ItemNo, COALESCE(bi.Description, i.Description) AS Description,
                   COALESCE(bi.UomId, i.UomId) AS UomId, u.UomCode, i.Quantity, bi.Quantity AS BoqQuantity, COALESCE(bi.UnitPrice, i.UnitPrice) AS UnitPrice,
                   CAST(i.Quantity * COALESCE(bi.UnitPrice, i.UnitPrice) AS decimal(19,4)) AS Amount, i.Note,
                   CAST(CASE WHEN i.BoqItemId IS NULL THEN 1 ELSE 0 END AS bit) AS IsCustom
            FROM sub.WorkPackageItem i LEFT JOIN est.BoqItem bi ON bi.Id = i.BoqItemId LEFT JOIN mat.Uom u ON u.Id = COALESCE(bi.UomId, i.UomId)
            WHERE i.WorkPackageId = @id
            ORDER BY CASE WHEN i.BoqItemId IS NULL THEN 1 ELSE 0 END, bi.SortOrder, COALESCE(bi.ItemNo, i.ItemNo), i.Id;

            SELECT r.Id, r.RfqNo AS No, r.Title, r.Status, CAST(NULL AS decimal(19,4)) AS Amount
            FROM pur.Rfq r WHERE r.WorkPackageId = @id AND r.IsDeleted = 0 ORDER BY r.Id;
            """, new { tenantId, id });
        var r = await g.ReadFirstOrDefaultAsync<DetailRow>();
        if (r is null) return null;
        var items = (await g.ReadAsync<WorkPackageItemDto>()).ToList();
        var rfqs = (await g.ReadAsync<LinkedDocument>()).ToList();
        return new WorkPackageDetail(r.Id, r.PackageCode, r.PackageName, r.ProjectId, r.ProjectCode, r.ProjectName, r.ScopeOfWork, r.BudgetAmount, r.PlannedStart,
            r.PlannedEnd, r.ContractId, r.ContractNo, r.ContractStatus, r.ContractValue, r.Status, r.RowVersion, r.CreatedAt, items, rfqs);
    }

    public Task<string?> ProjectStatusAsync(long tenantId, long companyId, long projectId) =>
        FirstAsync<string?>("SELECT Status FROM prj.Project WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @projectId AND IsDeleted = 0",
            new { tenantId, companyId, projectId });

    public Task<BoqItemAvailability?> BoqItemAsync(long tenantId, long projectId, long boqItemId, long? excludePackageId) =>
        FirstAsync<BoqItemAvailability?>("""
            SELECT bi.Id, bi.ItemNo, bi.Description, bi.UomId, bi.Quantity, bi.UnitPrice,
                   ISNULL((SELECT SUM(i.Quantity) FROM sub.WorkPackageItem i WITH (UPDLOCK, HOLDLOCK, FORCESEEK) JOIN sub.WorkPackage w ON w.Id = i.WorkPackageId
                           WHERE i.BoqItemId = bi.Id AND w.IsDeleted = 0 AND w.Status <> N'CANCELLED'
                             AND (@excludePackageId IS NULL OR w.Id <> @excludePackageId)), 0) AS UsedElsewhere
            FROM est.BoqItem bi JOIN est.Boq b ON b.Id = bi.BoqId
            WHERE bi.TenantId = @tenantId AND bi.Id = @boqItemId AND b.ProjectId = @projectId AND b.IsDeleted = 0
              AND b.Status IN (N'APPROVED', N'LOCKED') AND bi.ItemType <> N'SECTION'
            """, new { tenantId, projectId, boqItemId, excludePackageId });

    public async Task<IReadOnlyList<PackageableBoqItem>> PackageableBoqItemsAsync(long tenantId, long projectId, long? excludePackageId) =>
        (await QueryAsync<PackageableBoqItem>("""
            SELECT bi.Id, b.Id AS BoqId, b.BoqNo, b.BoqName, b.VersionNo, bi.ParentItemId, s.ItemNo AS SectionNo, s.Description AS SectionDescription,
                   bi.ItemNo, bi.ItemType, bi.Description, bi.UomId, u.UomCode, bi.Quantity, bi.UnitPrice, ISNULL(x.Packaged, 0) AS Packaged,
                   bi.Quantity - ISNULL(x.Packaged, 0) AS Remaining, bi.SortOrder
            FROM est.BoqItem bi JOIN est.Boq b ON b.Id = bi.BoqId
            LEFT JOIN est.BoqItem s ON s.Id = bi.ParentItemId LEFT JOIN mat.Uom u ON u.Id = bi.UomId
            OUTER APPLY (SELECT SUM(i.Quantity) AS Packaged FROM sub.WorkPackageItem i JOIN sub.WorkPackage w ON w.Id = i.WorkPackageId
                         WHERE i.BoqItemId = bi.Id AND w.IsDeleted = 0 AND w.Status <> N'CANCELLED'
                           AND (@excludePackageId IS NULL OR w.Id <> @excludePackageId)) x
            WHERE b.TenantId = @tenantId AND b.ProjectId = @projectId AND b.IsDeleted = 0 AND b.Status IN (N'APPROVED', N'LOCKED')
              AND bi.ItemType <> N'SECTION'
            ORDER BY b.BoqNo, b.VersionNo, bi.SortOrder, bi.ItemNo, bi.Id
            """, new { tenantId, projectId, excludePackageId })).ToList();

    public async Task<IReadOnlyList<PackageUom>> UomsAsync(long tenantId) =>
        (await QueryAsync<PackageUom>("SELECT Id, UomCode, UomName FROM mat.Uom WHERE TenantId IS NULL OR TenantId = @tenantId ORDER BY UomCode",
            new { tenantId })).ToList();

    public async Task<bool> UomUsableAsync(long tenantId, long uomId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM mat.Uom WHERE Id = @uomId AND (TenantId IS NULL OR TenantId = @tenantId)", new { tenantId, uomId }) > 0;

    public async Task<string> NextCodeAsync(long projectId)
    {
        var n = await ScalarAsync<int>("SELECT COUNT(*) FROM sub.WorkPackage WITH (UPDLOCK, HOLDLOCK) WHERE ProjectId = @projectId", new { projectId });
        return $"GT-{n + 1:000}";
    }

    public Task<long> InsertAsync(long tenantId, long companyId, string code, WorkPackageInput i, decimal budget, long userId) =>
        ScalarAsync<long>("""
            INSERT sub.WorkPackage(TenantId, CompanyId, ProjectId, PackageCode, PackageName, ScopeOfWork, BudgetAmount, PlannedStart, PlannedEnd, Status, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @ProjectId, @code, @PackageName, @ScopeOfWork, @budget, @PlannedStart, @PlannedEnd, N'DRAFT', @userId)
            """, new { tenantId, companyId, i.ProjectId, code, i.PackageName, i.ScopeOfWork, budget, i.PlannedStart, i.PlannedEnd, userId });

    public async Task<bool> UpdateAsync(long id, WorkPackageInput i, decimal budget, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE sub.WorkPackage SET PackageName = @PackageName, ScopeOfWork = @ScopeOfWork, BudgetAmount = @budget, PlannedStart = @PlannedStart,
                PlannedEnd = @PlannedEnd, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND RowVersion = @rowVersion AND Status = N'DRAFT'
            """, new { id, i.PackageName, i.ScopeOfWork, budget, i.PlannedStart, i.PlannedEnd, rowVersion, userId }) == 1;

    public async Task ReplaceItemsAsync(long tenantId, long packageId, IReadOnlyList<CleanWorkPackageItem> items, long userId)
    {
        await ExecAsync("DELETE sub.WorkPackageItem WHERE WorkPackageId = @packageId", new { packageId });
        foreach (var x in items)
            await ExecAsync("""
                INSERT sub.WorkPackageItem(TenantId, WorkPackageId, BoqItemId, ItemNo, Description, UomId, UnitPrice, Quantity, Note, CreatedBy)
                VALUES (@tenantId, @packageId, @BoqItemId, @ItemNo, @Description, @UomId, @UnitPrice, @Quantity, @Note, @userId)
                """, new { tenantId, packageId, x.BoqItemId, x.ItemNo, x.Description, x.UomId, x.UnitPrice, x.Quantity, x.Note, userId });
    }

    public async Task<bool> SetStatusAsync(long id, string fromStatus, string toStatus, long userId) =>
        await ExecAsync("UPDATE sub.WorkPackage SET Status = @toStatus, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @id AND Status = @fromStatus",
            new { id, fromStatus, toStatus, userId }) == 1;

    public Task<int> ActiveRfqCountAsync(long packageId) =>
        ScalarAsync<int>("SELECT COUNT(*) FROM pur.Rfq WHERE WorkPackageId = @packageId AND IsDeleted = 0 AND Status <> N'CANCELLED'", new { packageId });
}

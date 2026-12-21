using Conbase.Application.Abstractions;
using Conbase.Application.Inventory;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

public sealed class InventoryRepository(IDbSession db) : RepositoryBase(db), IInventoryRepository
{
    private const string Counting = "CAST(CASE WHEN EXISTS (SELECT 1 FROM inv.StockCount sc WHERE sc.WarehouseId = w.Id AND sc.Status IN (N'COUNTING', N'PENDING_APPROVAL') AND sc.IsDeleted = 0) THEN 1 ELSE 0 END AS bit)";
    /// <summary>Warehouse visibility: company-level warehouses are visible to any holder of the permission; site warehouses follow their project's scope.</summary>
    private static readonly string WarehouseScope = $"(w.ProjectId IS NULL OR {ScopeSql.ProjectPredicate})";

    // ---- warehouses --------------------------------------------------------------------------------------------------------

    private static readonly Dictionary<string, string> WarehouseSorts = new()
    {
        ["warehouseCode"] = "w.WarehouseCode", ["warehouseName"] = "w.WarehouseName", ["warehouseType"] = "w.WarehouseType", ["status"] = "w.Status",
    };

    private const string WarehouseColumns = $"""
        w.Id, w.WarehouseCode, w.WarehouseName, w.WarehouseType, w.ProjectId, p.ProjectCode, p.ProjectName, w.Address, w.KeeperUserId, u.FullName AS KeeperName,
        (SELECT COUNT(*) FROM inv.StockBalance b WHERE b.WarehouseId = w.Id AND b.Quantity > 0) AS Materials,
        ISNULL((SELECT SUM(b.TotalValue) FROM inv.StockBalance b WHERE b.WarehouseId = w.Id), 0) AS StockValue,
        {Counting} AS IsCounting, w.Status
        """;
    private const string WarehouseFrom = "FROM inv.Warehouse w LEFT JOIN prj.Project p ON p.Id = w.ProjectId LEFT JOIN core.AppUser u ON u.Id = w.KeeperUserId";

    public async Task<PagedResult<WarehouseListItem>> ListWarehousesAsync(long tenantId, long companyId, WarehouseQuery q, ProjectScope scope, long userId)
    {
        var where = $"""
            w.TenantId = @tenantId AND w.CompanyId = @companyId AND w.IsDeleted = 0 AND {WarehouseScope}
            AND (@projectId IS NULL OR w.ProjectId = @projectId) AND (@type IS NULL OR w.WarehouseType = @type) AND (@status IS NULL OR w.Status = @status)
            AND (@search IS NULL OR w.WarehouseCode LIKE @search OR w.WarehouseName LIKE @search OR p.ProjectCode LIKE @search)
            """;
        var p = ScopeSql.Params(scope, userId, new { tenantId, companyId, projectId = q.ProjectId, type = q.WarehouseType, status = q.Status,
            search = Like(q.Search), q.Offset, q.PageSize });
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {WarehouseFrom} WHERE {where}", p);
        var order = q.Sort is null || !WarehouseSorts.ContainsKey(q.Sort) ? "w.Status, w.WarehouseCode" : q.ResolveSort(WarehouseSorts, "w.Id");
        var items = await QueryAsync<WarehouseListItem>($"""
            SELECT {WarehouseColumns} {WarehouseFrom} WHERE {where} ORDER BY {order}, w.Id OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<WarehouseListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<WarehouseRow?> WarehouseAsync(long tenantId, long companyId, long id, bool forUpdate = false) =>
        FirstAsync<WarehouseRow?>($"""
            SELECT w.Id, w.CompanyId, w.WarehouseCode, w.WarehouseName, w.WarehouseType, w.ProjectId, w.Status, {Counting} AS IsCounting
            FROM inv.Warehouse w {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")}
            WHERE w.TenantId = @tenantId AND w.CompanyId = @companyId AND w.Id = @id AND w.IsDeleted = 0
            """, new { tenantId, companyId, id });

    private sealed record WarehouseHead(long Id, string WarehouseCode, string WarehouseName, string WarehouseType, long? ProjectId, string? ProjectCode,
        string? ProjectName, string? Address, long? KeeperUserId, string? KeeperName, int Materials, decimal StockValue, bool IsCounting, string Status,
        string RowVersion);

    public async Task<WarehouseDetail?> WarehouseDetailAsync(long tenantId, long id)
    {
        using var g = await MultiAsync($"""
            SELECT {WarehouseColumns}, {RowVersionB64("w.RowVersion")} AS RowVersion {WarehouseFrom}
            WHERE w.TenantId = @tenantId AND w.Id = @id AND w.IsDeleted = 0;

            SELECT l.Id, l.MaterialId, m.MaterialCode, m.MaterialName, u.UomCode, l.MinQuantity, l.ReorderQuantity,
                   ISNULL((SELECT SUM(b.Quantity) FROM inv.StockBalance b WHERE b.WarehouseId = l.WarehouseId AND b.MaterialId = l.MaterialId), 0) AS OnHand
            FROM inv.MinStockLevel l JOIN mat.Material m ON m.Id = l.MaterialId JOIN mat.Uom u ON u.Id = m.BaseUomId
            WHERE l.WarehouseId = @id ORDER BY m.MaterialCode;
            """, new { tenantId, id });
        var h = await g.ReadFirstOrDefaultAsync<WarehouseHead>();
        if (h is null) return null;
        var mins = (await g.ReadAsync<MinLevelDto>()).ToList();
        return new WarehouseDetail(h.Id, h.WarehouseCode, h.WarehouseName, h.WarehouseType, h.ProjectId, h.ProjectCode, h.ProjectName, h.Address, h.KeeperUserId,
            h.KeeperName, h.Materials, h.StockValue, h.IsCounting, h.Status, h.RowVersion, mins);
    }

    public async Task<bool> WarehouseCodeExistsAsync(long companyId, string code, long? excludeId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM inv.Warehouse WHERE CompanyId = @companyId AND WarehouseCode = @code AND (@excludeId IS NULL OR Id <> @excludeId)",
            new { companyId, code, excludeId }) > 0;

    public async Task<string> NextWarehouseCodeAsync(long companyId)
    {
        var n = await ScalarAsync<int>("SELECT COUNT(*) FROM inv.Warehouse WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @companyId", new { companyId });
        for (var i = n + 1; ; i++)
        {
            var code = $"KHO-{i:000}";
            if (!await WarehouseCodeExistsAsync(companyId, code, null)) return code;
        }
    }

    public Task<long> InsertWarehouseAsync(long tenantId, long companyId, string code, WarehouseInput i, long userId) =>
        ScalarAsync<long>("""
            INSERT inv.Warehouse(TenantId, CompanyId, WarehouseCode, WarehouseName, WarehouseType, ProjectId, BranchId, Address, KeeperUserId, Status, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @code, @WarehouseName, @WarehouseType, @ProjectId,
                    (SELECT BranchId FROM prj.Project WHERE Id = @ProjectId), @Address, @KeeperUserId, N'ACTIVE', @userId)
            """, new { tenantId, companyId, code, i.WarehouseName, i.WarehouseType, i.ProjectId, i.Address, i.KeeperUserId, userId });

    public async Task<bool> UpdateWarehouseAsync(long id, WarehouseInput i, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE inv.Warehouse SET WarehouseCode = @WarehouseCode, WarehouseName = @WarehouseName, WarehouseType = @WarehouseType, ProjectId = @ProjectId,
                   BranchId = (SELECT BranchId FROM prj.Project WHERE Id = @ProjectId), Address = @Address, KeeperUserId = @KeeperUserId,
                   UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND RowVersion = @rowVersion
            """, new { id, i.WarehouseCode, i.WarehouseName, i.WarehouseType, i.ProjectId, i.Address, i.KeeperUserId, rowVersion, userId }) == 1;

    public async Task<bool> SetWarehouseStatusAsync(long id, string from, string to, long userId) =>
        await ExecAsync("UPDATE inv.Warehouse SET Status = @to, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @id AND Status = @from",
            new { id, from, to, userId }) == 1;

    private sealed record OpenItems(decimal Quantity, int Drafts);

    public async Task<(decimal Quantity, int Drafts)> WarehouseOpenItemsAsync(long warehouseId)
    {
        var r = await FirstAsync<OpenItems>("""
            SELECT ISNULL((SELECT SUM(Quantity) FROM inv.StockBalance WHERE WarehouseId = @warehouseId), 0) AS Quantity,
                   (SELECT COUNT(*) FROM inv.StockDocument WHERE (WarehouseId = @warehouseId OR CounterWarehouseId = @warehouseId)
                      AND Status = N'DRAFT' AND IsDeleted = 0) AS Drafts
            """, new { warehouseId });
        return (r!.Quantity, r.Drafts);
    }

    public Task UpsertMinLevelAsync(long tenantId, long warehouseId, MinLevelInput i, long userId) =>
        ExecAsync("""
            UPDATE inv.MinStockLevel WITH (UPDLOCK, HOLDLOCK) SET MinQuantity = @MinQuantity, ReorderQuantity = @ReorderQuantity, UpdatedAt = SYSUTCDATETIME(),
                   UpdatedBy = @userId
            WHERE WarehouseId = @warehouseId AND MaterialId = @MaterialId;
            IF @@ROWCOUNT = 0
                INSERT inv.MinStockLevel(TenantId, WarehouseId, MaterialId, MinQuantity, ReorderQuantity, CreatedBy)
                VALUES (@tenantId, @warehouseId, @MaterialId, @MinQuantity, @ReorderQuantity, @userId);
            """, new { tenantId, warehouseId, i.MaterialId, i.MinQuantity, i.ReorderQuantity, userId });

    public async Task<bool> DeleteMinLevelAsync(long warehouseId, long materialId) =>
        await ExecAsync("DELETE inv.MinStockLevel WHERE WarehouseId = @warehouseId AND MaterialId = @materialId", new { warehouseId, materialId }) == 1;

    // ---- reference data -----------------------------------------------------------------------------------------------------

    public Task<string?> ProjectStatusAsync(long tenantId, long companyId, long projectId) =>
        FirstAsync<string?>("SELECT Status FROM prj.Project WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @projectId AND IsDeleted = 0",
            new { tenantId, companyId, projectId });

    public Task<MaterialRef?> MaterialAsync(long tenantId, long materialId) =>
        FirstAsync<MaterialRef?>("SELECT Id, MaterialCode, MaterialName, BaseUomId, Status, TrackSerial FROM mat.Material WHERE TenantId = @tenantId AND Id = @materialId AND IsDeleted = 0",
            new { tenantId, materialId });

    public async Task<bool> InternalUserAsync(long tenantId, long userId) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM core.AppUser WHERE TenantId = @tenantId AND Id = @userId AND IsDeleted = 0 AND UserType = N'INTERNAL' AND Status = N'ACTIVE'
            """, new { tenantId, userId }) > 0;

    public async Task<bool> BoqItemOfProjectAsync(long tenantId, long projectId, long boqItemId) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM est.BoqItem bi JOIN est.Boq b ON b.Id = bi.BoqId
            WHERE bi.TenantId = @tenantId AND bi.Id = @boqItemId AND b.ProjectId = @projectId AND b.IsDeleted = 0 AND b.Status IN (N'APPROVED', N'LOCKED')
              AND bi.ItemType <> N'SECTION'
            """, new { tenantId, projectId, boqItemId }) > 0;

    public async Task<bool> CostCodeExistsAsync(long tenantId, long costCodeId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM est.CostCode WHERE TenantId = @tenantId AND Id = @costCodeId AND IsDeleted = 0 AND IsActive = 1",
            new { tenantId, costCodeId }) > 0;

    public async Task<bool> WbsItemOfProjectAsync(long projectId, long wbsItemId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM prj.WbsItem WHERE ProjectId = @projectId AND Id = @wbsItemId", new { projectId, wbsItemId }) > 0;

    public Task<long?> LotMaterialAsync(long tenantId, long lotId) =>
        FirstAsync<long?>("SELECT MaterialId FROM inv.Lot WHERE TenantId = @tenantId AND Id = @lotId", new { tenantId, lotId });

    public async Task<long> EnsureLotAsync(long tenantId, long materialId, string lotNo, DateOnly? expiry, long userId)
    {
        var id = await FirstAsync<long?>("SELECT Id FROM inv.Lot WITH (UPDLOCK, HOLDLOCK) WHERE TenantId = @tenantId AND MaterialId = @materialId AND LotNo = @lotNo",
            new { tenantId, materialId, lotNo });
        if (id is { } existing)
        {
            if (expiry is not null)
                await ExecAsync("UPDATE inv.Lot SET ExpiryDate = @expiry, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @existing AND ExpiryDate IS NULL",
                    new { existing, expiry, userId });
            return existing;
        }
        return await ScalarAsync<long>("""
            INSERT inv.Lot(TenantId, MaterialId, LotNo, ExpiryDate, CreatedBy) OUTPUT inserted.Id VALUES (@tenantId, @materialId, @lotNo, @expiry, @userId)
            """, new { tenantId, materialId, lotNo, expiry, userId });
    }

    // ---- documents ----------------------------------------------------------------------------------------------------------

    private static readonly Dictionary<string, string> DocSorts = new()
    {
        ["docNo"] = "d.DocNo", ["docDate"] = "d.DocDate", ["docType"] = "d.DocType", ["status"] = "d.Status", ["warehouseName"] = "w.WarehouseName",
    };

    public async Task<PagedResult<PendingReceiptItem>> PendingReceiptsAsync(long tenantId, long companyId, PendingReceiptQuery q, ProjectScope scope, long userId,
        DateOnly today)
    {
        var where = $"""
            po.TenantId = @tenantId AND po.CompanyId = @companyId AND po.IsDeleted = 0 AND p.IsDeleted = 0
            AND po.Status IN (N'APPROVED', N'SENT', N'PARTIALLY_RECEIVED') AND {ScopeSql.ProjectPredicate}
            AND EXISTS (SELECT 1 FROM pur.PurchaseOrderLine l WHERE l.PoId = po.Id AND l.Quantity > l.ReceivedQuantity - l.ReturnedQuantity)
            AND (@warehouseId IS NULL OR po.DeliveryWarehouseId = @warehouseId) AND (@projectId IS NULL OR po.ProjectId = @projectId)
            AND (@mine = 0 OR w.KeeperUserId = @userId)
            AND (@search IS NULL OR po.PoNo LIKE @search OR sp.PartnerName LIKE @search OR p.ProjectCode LIKE @search OR p.ProjectName LIKE @search)
            """;
        const string from = """
            FROM pur.PurchaseOrder po JOIN prj.Project p ON p.Id = po.ProjectId JOIN core.Partner sp ON sp.Id = po.SupplierPartnerId
            JOIN core.Currency cu ON cu.Id = po.CurrencyId LEFT JOIN inv.Warehouse w ON w.Id = po.DeliveryWarehouseId LEFT JOIN core.AppUser k ON k.Id = w.KeeperUserId
            """;
        var p = ScopeSql.Params(scope, userId, new { tenantId, companyId, warehouseId = q.WarehouseId, projectId = q.ProjectId, mine = q.Mine, userId, today,
            search = Like(q.Search), q.Offset, q.PageSize });
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {from} WHERE {where}", p);
        var items = await QueryAsync<PendingReceiptItem>($"""
            SELECT po.Id AS PoId, po.PoNo, po.ProjectId, p.ProjectCode, p.ProjectName, po.SupplierPartnerId, sp.PartnerName AS SupplierName, po.OrderDate,
                   po.ExpectedDeliveryDate, po.DeliveryWarehouseId, w.WarehouseName AS DeliveryWarehouseName, k.FullName AS KeeperName, po.Status,
                   (SELECT COUNT(*) FROM pur.PurchaseOrderLine l WHERE l.PoId = po.Id AND l.Quantity > l.ReceivedQuantity - l.ReturnedQuantity) AS OpenLines,
                   ISNULL((SELECT SUM(CAST((l.Quantity - (l.ReceivedQuantity - l.ReturnedQuantity)) * l.UnitPrice AS decimal(19,4)))
                           FROM pur.PurchaseOrderLine l WHERE l.PoId = po.Id AND l.Quantity > l.ReceivedQuantity - l.ReturnedQuantity), 0) AS OpenValue,
                   cu.CurrencyCode, CAST(CASE WHEN COALESCE(nd.ExpectedDate, po.ExpectedDeliveryDate) < @today THEN 1 ELSE 0 END AS bit) AS IsOverdue,
                   dr.DocNo AS DraftReceiptNo, dr.Id AS DraftReceiptId,
                   nd.Id AS NextDeliveryId, nd.DeliveryNo AS NextDeliveryNo, nd.ExpectedDate AS NextDeliveryDate, nd.Status AS NextDeliveryStatus
            {from}
            OUTER APPLY (SELECT TOP 1 d.Id, d.DocNo FROM inv.StockDocument d WHERE d.PoId = po.Id AND d.DocType = N'RECEIPT' AND d.Status = N'DRAFT' AND d.IsDeleted = 0
                         ORDER BY d.Id DESC) dr
            OUTER APPLY (SELECT TOP 1 x.Id, x.DeliveryNo, x.ExpectedDate, x.Status FROM pur.Delivery x
                         WHERE x.PoId = po.Id AND x.Status IN (N'SCHEDULED', N'DELAYED', N'IN_TRANSIT')
                         ORDER BY CASE WHEN x.ExpectedDate IS NULL THEN 1 ELSE 0 END, x.ExpectedDate, x.Id) nd
            WHERE {where}
            ORDER BY CASE WHEN COALESCE(nd.ExpectedDate, po.ExpectedDeliveryDate) IS NULL THEN 1 ELSE 0 END, COALESCE(nd.ExpectedDate, po.ExpectedDeliveryDate), po.Id
            OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<PendingReceiptItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    public async Task<PagedResult<StockDocListItem>> ListDocsAsync(long tenantId, long companyId, StockDocQuery q, ProjectScope scope, long userId)
    {
        var where = $"""
            d.TenantId = @tenantId AND d.CompanyId = @companyId AND d.IsDeleted = 0 AND {WarehouseScope}
            AND (@warehouseId IS NULL OR d.WarehouseId = @warehouseId) AND (@projectId IS NULL OR d.ProjectId = @projectId)
            AND (@docType IS NULL OR d.DocType = @docType) AND (@status IS NULL OR d.Status = @status) AND (@poId IS NULL OR d.PoId = @poId)
            AND (@search IS NULL OR d.DocNo LIKE @search OR d.Reason LIKE @search OR po.PoNo LIKE @search OR dp.ProjectCode LIKE @search)
            """;
        const string from = """
            FROM inv.StockDocument d JOIN inv.Warehouse w ON w.Id = d.WarehouseId LEFT JOIN prj.Project p ON p.Id = w.ProjectId
            LEFT JOIN inv.Warehouse cw ON cw.Id = d.CounterWarehouseId LEFT JOIN prj.Project dp ON dp.Id = d.ProjectId
            LEFT JOIN pur.PurchaseOrder po ON po.Id = d.PoId LEFT JOIN core.Partner pa ON pa.Id = d.PartnerId
            """;
        var p = ScopeSql.Params(scope, userId, new { tenantId, companyId, warehouseId = q.WarehouseId, projectId = q.ProjectId, docType = q.DocType,
            status = q.Status, poId = q.PoId, search = Like(q.Search), q.Offset, q.PageSize });
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {from} WHERE {where}", p);
        var order = q.Sort is null || !DocSorts.ContainsKey(q.Sort) ? "d.DocDate DESC, d.Id DESC" : q.ResolveSort(DocSorts, "d.Id");
        var items = await QueryAsync<StockDocListItem>($"""
            SELECT d.Id, d.DocNo, d.DocType, d.DocDate, d.WarehouseId, w.WarehouseName, cw.WarehouseName AS CounterWarehouseName, d.ProjectId, dp.ProjectCode,
                   po.PoNo, pa.PartnerName, (SELECT COUNT(*) FROM inv.StockDocumentLine l WHERE l.DocumentId = d.Id) AS Lines,
                   ISNULL((SELECT SUM(ABS(l.Amount)) FROM inv.StockDocumentLine l WHERE l.DocumentId = d.Id), 0) AS TotalAmount, d.Status,
                   ISNULL((SELECT SUM(l.Amount) FROM inv.StockDocumentLine l WHERE l.DocumentId = d.Id), 0) AS NetAmount
            {from} WHERE {where} ORDER BY {order} OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<StockDocListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    private const string DocHeadSelect = """
        SELECT d.Id, d.TenantId, d.CompanyId, d.DocNo, d.DocType, d.WarehouseId, d.CounterWarehouseId, d.ProjectId, d.PoId, d.PartnerId, d.WbsItemId,
               d.StockCountId, d.DocDate, d.Reason, d.Status, d.PurchaseRequestId
        FROM inv.StockDocument d
        """;

    public Task<StockDocHead?> DocHeadAsync(long tenantId, long companyId, long id, bool forUpdate = false) =>
        FirstAsync<StockDocHead?>($"""
            {DocHeadSelect} {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")}
            WHERE d.TenantId = @tenantId AND d.CompanyId = @companyId AND d.Id = @id AND d.IsDeleted = 0
            """, new { tenantId, companyId, id });

    private sealed record DocRow(long Id, string DocNo, string DocType, DateOnly DocDate, long WarehouseId, string WarehouseCode, string WarehouseName,
        long? WarehouseProjectId, long? CounterWarehouseId, string? CounterWarehouseName, long? TransferPairId, string? TransferPairNo, long? ProjectId,
        string? ProjectCode, string? ProjectName, long? PoId, string? PoNo, long? PartnerId, string? PartnerName, long? WbsItemId, string? WbsCode,
        long? StockCountId, string? CountNo, string? Reason, DateTime? PostedAt, string? PostedByName, string Status, string RowVersion, DateTime CreatedAt,
        string? CreatedByName, long? PurchaseRequestId, string? PrNo);

    public async Task<StockDocDetail?> DocAsync(long tenantId, long id)
    {
        using var g = await MultiAsync($"""
            SELECT d.Id, d.DocNo, d.DocType, d.DocDate, d.WarehouseId, w.WarehouseCode, w.WarehouseName, w.ProjectId AS WarehouseProjectId, d.CounterWarehouseId,
                   cw.WarehouseName AS CounterWarehouseName, d.TransferPairId, tp.DocNo AS TransferPairNo, d.ProjectId, p.ProjectCode, p.ProjectName, d.PoId,
                   po.PoNo, d.PartnerId, pa.PartnerName, d.WbsItemId, wi.WbsCode, d.StockCountId, sc.CountNo, d.Reason, d.PostedAt, pu.FullName AS PostedByName,
                   d.Status, {RowVersionB64("d.RowVersion")} AS RowVersion, d.CreatedAt, cu.FullName AS CreatedByName, d.PurchaseRequestId, prq.PrNo
            FROM inv.StockDocument d JOIN inv.Warehouse w ON w.Id = d.WarehouseId LEFT JOIN inv.Warehouse cw ON cw.Id = d.CounterWarehouseId
            LEFT JOIN pur.PurchaseRequest prq ON prq.Id = d.PurchaseRequestId
            LEFT JOIN inv.StockDocument tp ON tp.Id = d.TransferPairId LEFT JOIN prj.Project p ON p.Id = d.ProjectId
            LEFT JOIN pur.PurchaseOrder po ON po.Id = d.PoId LEFT JOIN core.Partner pa ON pa.Id = d.PartnerId LEFT JOIN prj.WbsItem wi ON wi.Id = d.WbsItemId
            LEFT JOIN inv.StockCount sc ON sc.Id = d.StockCountId LEFT JOIN core.AppUser pu ON pu.Id = d.PostedBy LEFT JOIN core.AppUser cu ON cu.Id = d.CreatedBy
            WHERE d.TenantId = @tenantId AND d.Id = @id AND d.IsDeleted = 0;

            SELECT l.Id, l.[LineNo], l.MaterialId, m.MaterialCode, m.MaterialName, u.UomCode, l.Quantity, l.UnitCost, l.Amount, l.LotId, lo.LotNo,
                   lo.ExpiryDate AS LotExpiryDate, l.PoLineId, l.BoqItemId, bi.ItemNo AS BoqItemNo, l.CostCodeId, cc.CostCode, l.QcStatus, l.Note,
                   eu.UomCode AS EntryUomCode, l.EntryQuantity, l.ConversionFactor,
                   STUFF((SELECT CHAR(10) + CAST(ls.SerialNo AS nvarchar(max)) FROM inv.StockDocumentLineSerial ls WHERE ls.DocumentLineId = l.Id ORDER BY ls.Id
                          FOR XML PATH(''), TYPE).value('.', 'nvarchar(max)'), 1, 1, N'') AS SerialText,
                   CASE WHEN l.QcStatus IN (N'CONDITIONAL', N'FAILED') THEN
                       (SELECT TOP 1 qi.Findings FROM ops.QualityInspection qi
                        WHERE qi.StockDocumentId = l.DocumentId AND qi.IsDeleted = 0 AND qi.Status = N'DONE'
                          AND qi.Result = CASE l.QcStatus WHEN N'FAILED' THEN N'FAIL' ELSE N'CONDITIONAL' END
                        ORDER BY qi.UpdatedAt DESC, qi.Id DESC) END AS QcFindings, l.PrLineId
            FROM inv.StockDocumentLine l JOIN mat.Material m ON m.Id = l.MaterialId JOIN mat.Uom u ON u.Id = l.UomId LEFT JOIN inv.Lot lo ON lo.Id = l.LotId
            LEFT JOIN mat.Uom eu ON eu.Id = l.EntryUomId
            LEFT JOIN est.BoqItem bi ON bi.Id = l.BoqItemId LEFT JOIN est.CostCode cc ON cc.Id = l.CostCodeId
            WHERE l.DocumentId = @id ORDER BY l.[LineNo];
            """, new { tenantId, id });
        var r = await g.ReadFirstOrDefaultAsync<DocRow>();
        if (r is null) return null;
        var lines = (await g.ReadAsync<StockLineDto>()).ToList();
        return new StockDocDetail(r.Id, r.DocNo, r.DocType, r.DocDate, r.WarehouseId, r.WarehouseCode, r.WarehouseName, r.WarehouseProjectId, r.CounterWarehouseId,
            r.CounterWarehouseName, r.TransferPairId, r.TransferPairNo, r.ProjectId, r.ProjectCode, r.ProjectName, r.PoId, r.PoNo, r.PartnerId, r.PartnerName,
            r.WbsItemId, r.WbsCode, r.StockCountId, r.CountNo, r.Reason, r.PostedAt, r.PostedByName, r.Status, r.RowVersion, r.CreatedAt, r.CreatedByName,
            lines.Sum(l => Math.Abs(l.Amount)), lines)
        {
            PurchaseRequestId = r.PurchaseRequestId, PrNo = r.PrNo,
            IncreaseAmount = lines.Where(l => l.Amount > 0).Sum(l => l.Amount),
            DecreaseAmount = -lines.Where(l => l.Amount < 0).Sum(l => l.Amount),
            NetAmount = lines.Sum(l => l.Amount),
        };
    }

    public Task<long> InsertDocAsync(long tenantId, long companyId, string docNo, string docType, long warehouseId, long? counterWarehouseId, long? projectId,
        long? poId, long? partnerId, long? wbsItemId, long? stockCountId, DateOnly docDate, string? reason, long userId, long? purchaseRequestId = null) =>
        ScalarAsync<long>("""
            INSERT inv.StockDocument(TenantId, CompanyId, DocNo, DocType, WarehouseId, CounterWarehouseId, ProjectId, PoId, PartnerId, WbsItemId, StockCountId,
                DocDate, Reason, Status, CreatedBy, PurchaseRequestId)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @docNo, @docType, @warehouseId, @counterWarehouseId, @projectId, @poId, @partnerId, @wbsItemId, @stockCountId,
                @docDate, @reason, N'DRAFT', @userId, @purchaseRequestId)
            """, new { tenantId, companyId, docNo, docType, warehouseId, counterWarehouseId, projectId, poId, partnerId, wbsItemId, stockCountId, docDate, reason, userId,
                purchaseRequestId });

    public async Task<bool> UpdateDocAsync(long id, long? counterWarehouseId, long? projectId, long? wbsItemId, DateOnly docDate, string? reason, byte[] rowVersion,
        long userId) =>
        await ExecAsync("""
            UPDATE inv.StockDocument SET CounterWarehouseId = @counterWarehouseId, ProjectId = @projectId, WbsItemId = @wbsItemId, DocDate = @docDate,
                   Reason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND RowVersion = @rowVersion AND Status = N'DRAFT'
            """, new { id, counterWarehouseId, projectId, wbsItemId, docDate, reason, rowVersion, userId }) == 1;

    public async Task ReplaceLinesAsync(long tenantId, long docId, IReadOnlyList<CleanStockLine> lines, long userId)
    {
        await ExecAsync("DELETE l FROM inv.StockDocumentLine l WITH (FORCESEEK) WHERE l.DocumentId = @docId", new { docId }); // line serials go with their lines (cascade); V100: seek, không quét dòng của phiếu khác
        var n = 0;
        foreach (var l in lines)
        {
            var lineId = await ScalarAsync<long>("""
                INSERT inv.StockDocumentLine(TenantId, DocumentId, [LineNo], MaterialId, LotId, UomId, Quantity, BaseQuantity, UnitCost, PoLineId, BoqItemId,
                    CostCodeId, QcStatus, Note, EntryUomId, EntryQuantity, ConversionFactor, CreatedBy, PrLineId)
                OUTPUT inserted.Id
                VALUES (@tenantId, @docId, @lineNo, @MaterialId, @LotId, @UomId, @Quantity, @Quantity, @UnitCost, @PoLineId, @BoqItemId, @CostCodeId,
                    @QcStatus, @Note, @EntryUomId, @EntryQuantity, @ConversionFactor, @userId, @PrLineId)
                """, new { tenantId, docId, lineNo = ++n, l.MaterialId, l.LotId, l.UomId, l.Quantity, l.UnitCost, l.PoLineId, l.BoqItemId, l.CostCodeId,
                l.QcStatus, l.Note, l.EntryUomId, l.EntryQuantity, l.ConversionFactor, userId, l.PrLineId });
            foreach (var sn in l.SerialNos ?? [])
                await ExecAsync("INSERT inv.StockDocumentLineSerial(TenantId, DocumentLineId, SerialNo) VALUES (@tenantId, @lineId, @sn)", new { tenantId, lineId, sn });
        }
    }

    // ---- serials (V071) -----------------------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<SerialRow>> SerialsAsync(long tenantId, long materialId, IReadOnlyList<string> serialNos) =>
        serialNos.Count == 0 ? [] : (await QueryAsync<SerialRow>("""
            SELECT Id, SerialNo, Status, WarehouseId, ProjectId FROM inv.Serial WHERE TenantId = @tenantId AND MaterialId = @materialId AND SerialNo IN @serialNos
            """, new { tenantId, materialId, serialNos })).ToList();

    public Task<int> InStockSerialCountAsync(long warehouseId, long materialId) =>
        ScalarAsync<int>("SELECT COUNT(*) FROM inv.Serial WHERE WarehouseId = @warehouseId AND MaterialId = @materialId AND Status = N'IN_STOCK'",
            new { warehouseId, materialId });

    public Task<long?> MoveSerialAsync(long tenantId, long materialId, string serialNo, string fromStatus, long? fromWarehouseId, long? fromProjectId,
        string toStatus, long? toWarehouseId, long? toProjectId, long docId, long userId) =>
        FirstAsync<long?>("""
            UPDATE inv.Serial SET Status = @toStatus, WarehouseId = @toWarehouseId, ProjectId = @toProjectId, LastDocumentId = @docId,
                   UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            OUTPUT inserted.Id
            WHERE TenantId = @tenantId AND MaterialId = @materialId AND SerialNo = @serialNo AND Status = @fromStatus
              AND (@fromWarehouseId IS NULL OR WarehouseId = @fromWarehouseId) AND (@fromProjectId IS NULL OR ProjectId = @fromProjectId)
            """, new { tenantId, materialId, serialNo, fromStatus, fromWarehouseId, fromProjectId, toStatus, toWarehouseId, toProjectId, docId, userId });

    public async Task<long?> ReceiveSerialAsync(long tenantId, long materialId, string serialNo, long warehouseId, long docId, long userId)
    {
        // a unit returned to the supplier earlier may come back; any other existing unit is elsewhere
        var back = await MoveSerialAsync(tenantId, materialId, serialNo, "RETURNED", null, null, "IN_STOCK", warehouseId, null, docId, userId);
        if (back is not null) return back;
        return await FirstAsync<long?>("""
            INSERT inv.Serial(TenantId, MaterialId, SerialNo, WarehouseId, Status, LastDocumentId, CreatedBy)
            OUTPUT inserted.Id
            SELECT @tenantId, @materialId, @serialNo, @warehouseId, N'IN_STOCK', @docId, @userId
            WHERE NOT EXISTS (SELECT 1 FROM inv.Serial WITH (UPDLOCK, HOLDLOCK) WHERE TenantId = @tenantId AND MaterialId = @materialId AND SerialNo = @serialNo)
            """, new { tenantId, materialId, serialNo, warehouseId, docId, userId });
    }

    public Task LinkLineSerialAsync(long lineId, string serialNo, long serialId) =>
        ExecAsync("UPDATE inv.StockDocumentLineSerial SET SerialId = @serialId WHERE DocumentLineId = @lineId AND SerialNo = @serialNo", new { lineId, serialNo, serialId });

    public async Task<PagedResult<SerialItem>> ListSerialsAsync(long tenantId, long companyId, SerialQuery q, ProjectScope scope, long userId)
    {
        // a unit is visible when its warehouse (or, once issued, its project) belongs to the company and is in the user's scope;
        // a unit returned / written off is shown through the warehouse of its last document
        const string from = """
            FROM inv.Serial s JOIN mat.Material m ON m.Id = s.MaterialId
            LEFT JOIN inv.StockDocument ld ON ld.Id = s.LastDocumentId
            LEFT JOIN inv.Warehouse w ON w.Id = COALESCE(s.WarehouseId, ld.WarehouseId)
            LEFT JOIN prj.Project p ON p.Id = COALESCE(s.ProjectId, w.ProjectId)
            LEFT JOIN inv.Warehouse cw ON cw.Id = s.WarehouseId LEFT JOIN prj.Project sp ON sp.Id = s.ProjectId
            """;
        var where = $"""
            s.TenantId = @tenantId AND w.CompanyId = @companyId AND (p.Id IS NULL OR {ScopeSql.ProjectPredicate})
            AND (@serialId IS NULL OR s.Id = @serialId) AND (@materialId IS NULL OR s.MaterialId = @materialId)
            AND (@warehouseId IS NULL OR s.WarehouseId = @warehouseId) AND (@status IS NULL OR s.Status = @status)
            AND (@search IS NULL OR s.SerialNo LIKE @search OR m.MaterialCode LIKE @search OR m.MaterialName LIKE @search)
            """;
        var p = ScopeSql.Params(scope, userId, new { tenantId, companyId, serialId = q.SerialId, materialId = q.MaterialId, warehouseId = q.WarehouseId,
            status = q.Status, search = Like(q.Search), q.Offset, q.PageSize });
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {from} WHERE {where}", p);
        var items = await QueryAsync<SerialItem>($"""
            SELECT s.Id, s.MaterialId, m.MaterialCode, m.MaterialName, s.SerialNo, s.Status, s.WarehouseId, cw.WarehouseCode, s.ProjectId, sp.ProjectCode,
                   s.LastDocumentId, ld.DocNo AS LastDocNo, s.CreatedAt
            {from} WHERE {where} ORDER BY m.MaterialCode, s.SerialNo, s.Id OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<SerialItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    public async Task<IReadOnlyList<SerialMove>> SerialHistoryAsync(long tenantId, long serialId) =>
        (await QueryAsync<SerialMove>("""
            SELECT d.Id AS DocumentId, d.DocNo, d.DocType, d.DocDate, d.Status, w.WarehouseCode, p.ProjectCode
            FROM inv.StockDocumentLineSerial ls JOIN inv.StockDocumentLine l ON l.Id = ls.DocumentLineId JOIN inv.StockDocument d ON d.Id = l.DocumentId
            JOIN inv.Warehouse w ON w.Id = d.WarehouseId LEFT JOIN prj.Project p ON p.Id = d.ProjectId
            WHERE ls.TenantId = @tenantId AND ls.SerialId = @serialId AND d.Status = N'POSTED'
            ORDER BY d.PostedAt, d.Id
            """, new { tenantId, serialId })).ToList();

    public async Task<IReadOnlyList<StockLineRow>> DocLinesAsync(long docId) =>
        (await QueryAsync<StockLineRow>("""
            SELECT l.Id, l.[LineNo], l.MaterialId, l.LotId, l.UomId, l.Quantity, l.UnitCost, l.PoLineId, l.BoqItemId, l.CostCodeId, l.Note, l.EntryUomId,
                   l.EntryQuantity, l.ConversionFactor,
                   STUFF((SELECT CHAR(10) + CAST(ls.SerialNo AS nvarchar(max)) FROM inv.StockDocumentLineSerial ls WHERE ls.DocumentLineId = l.Id ORDER BY ls.Id
                          FOR XML PATH(''), TYPE).value('.', 'nvarchar(max)'), 1, 1, N'') AS SerialText, l.PrLineId
            FROM inv.StockDocumentLine l WHERE l.DocumentId = @docId ORDER BY l.[LineNo]
            """, new { docId })).ToList();

    public Task SetLineCostAsync(long lineId, decimal unitCost) =>
        ExecAsync("UPDATE inv.StockDocumentLine SET UnitCost = @unitCost WHERE Id = @lineId", new { lineId, unitCost });

    public async Task<bool> SetDocStatusAsync(long id, string from, string to, long userId, bool posted = false) =>
        await ExecAsync("""
            UPDATE inv.StockDocument SET Status = @to, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId,
                   PostedAt = CASE WHEN @posted = 1 THEN SYSUTCDATETIME() ELSE PostedAt END, PostedBy = CASE WHEN @posted = 1 THEN @userId ELSE PostedBy END,
                   FiscalPeriodId = CASE WHEN @posted = 1 THEN (SELECT TOP 1 fp.Id FROM core.FiscalPeriod fp WHERE fp.TenantId = inv.StockDocument.TenantId
                        AND fp.CompanyId = inv.StockDocument.CompanyId AND fp.IsDeleted = 0 AND inv.StockDocument.DocDate BETWEEN fp.StartDate AND fp.EndDate)
                        ELSE FiscalPeriodId END
            WHERE Id = @id AND Status = @from
            """, new { id, from, to, userId, posted }) == 1;

    public Task SetTransferPairAsync(long outId, long inId) =>
        ExecAsync("""
            UPDATE inv.StockDocument SET TransferPairId = @inId WHERE Id = @outId;
            UPDATE inv.StockDocument SET TransferPairId = @outId WHERE Id = @inId;
            """, new { outId, inId });

    // ---- purchase orders -------------------------------------------------------------------------------------------------

    public Task<PoRef?> PoAsync(long tenantId, long companyId, long poId, bool forUpdate = false) =>
        FirstAsync<PoRef?>($"""
            SELECT po.Id, po.PoNo, po.ProjectId, po.SupplierPartnerId, po.Status,
                   CASE WHEN po.CurrencyId <> c.BaseCurrencyId THEN po.CurrencyId END AS FxCurrencyId,
                   CASE WHEN po.CurrencyId <> c.BaseCurrencyId THEN cu.CurrencyCode END AS FxCurrencyCode
            FROM pur.PurchaseOrder po {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} JOIN core.Company c ON c.Id = po.CompanyId
            LEFT JOIN core.Currency cu ON cu.Id = po.CurrencyId
            WHERE po.TenantId = @tenantId AND po.CompanyId = @companyId AND po.Id = @poId AND po.IsDeleted = 0
            """, new { tenantId, companyId, poId });

    public async Task<IReadOnlyList<PoLineRef>> PoLinesAsync(long poId, bool forUpdate = false)
    {
        // V100: ghi sổ phiếu nhập khóa đầu đơn hàng trước (cùng thứ tự với lập / sửa đợt giao hàng – LockPoAsync), rồi khóa dòng của đúng đơn đó bằng seek.
        // Trước đây chỉ khóa dòng (quét PK) → nhập kho đơn A và lập đợt giao đơn A/B cùng lúc deadlock (RangeX-X trên PK_pur_PurchaseOrderLine / X trên pur.Delivery).
        if (forUpdate) await ExecAsync("SELECT Id FROM pur.PurchaseOrder WITH (UPDLOCK, ROWLOCK) WHERE Id = @poId", new { poId });
        return (await QueryAsync<PoLineRef>($"""
            SELECT l.Id, l.[LineNo], l.MaterialId, l.UomId, l.Quantity, l.UnitPrice, l.ReceivedQuantity, l.ReturnedQuantity, l.BoqItemId, l.CostCodeId, l.Description,
                   l.BaseFactor, CAST({PoMoneySql.DirectQty("l")} AS decimal(19,6)) AS DirectQuantity
            FROM pur.PurchaseOrderLine l {(forUpdate ? "WITH (UPDLOCK, HOLDLOCK, FORCESEEK)" : "WITH (FORCESEEK)")} WHERE l.PoId = @poId ORDER BY l.[LineNo]
            """, new { poId })).ToList();
    }

    /// <summary>Guarded increment: never above the ordered quantity net of returns.</summary>
    /// <summary>V119 (BAD-021): the quantity the site confirmed as delivered straight to site is no longer receivable into a warehouse.</summary>
    public async Task<bool> AddPoReceivedAsync(long poLineId, decimal quantity, long userId) =>
        await ExecAsync($"""
            UPDATE pur.PurchaseOrderLine SET ReceivedQuantity = ReceivedQuantity + @quantity, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @poLineId AND ReceivedQuantity - ReturnedQuantity + @quantity + {PoMoneySql.DirectQty("pur.PurchaseOrderLine")} <= Quantity
            """, new { poLineId, quantity, userId }) == 1;

    public async Task<bool> AddPoReturnedAsync(long poLineId, decimal quantity, long userId) =>
        await ExecAsync("""
            UPDATE pur.PurchaseOrderLine SET ReturnedQuantity = ReturnedQuantity + @quantity, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @poLineId AND ReturnedQuantity + @quantity <= ReceivedQuantity
            """, new { poLineId, quantity, userId }) == 1;

    public Task SetPoStatusAsync(long poId, string status, long userId) =>
        ExecAsync("UPDATE pur.PurchaseOrder SET Status = @status, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @poId", new { poId, status, userId });

    // ---- stock ----------------------------------------------------------------------------------------------------------------

    private const string LotMatch = "(b.LotId = @lotId OR (b.LotId IS NULL AND @lotId IS NULL))";

    public Task<BalanceRow?> LockBalanceAsync(long warehouseId, long materialId, long? lotId) =>
        FirstAsync<BalanceRow?>($"""
            SELECT b.Id, b.Quantity, b.AvgUnitCost, b.TotalValue, b.QcHoldQuantity FROM inv.StockBalance b WITH (UPDLOCK, HOLDLOCK)
            WHERE b.WarehouseId = @warehouseId AND b.MaterialId = @materialId AND {LotMatch}
            """, new { warehouseId, materialId, lotId });

    public Task<decimal> AvailableAsync(long warehouseId, long materialId, long? lotId) =>
        ScalarAsync<decimal>($"""
            SELECT ISNULL(SUM(b.Quantity), 0) FROM inv.StockBalance b WHERE b.WarehouseId = @warehouseId AND b.MaterialId = @materialId AND {LotMatch}
            """, new { warehouseId, materialId, lotId });

    public Task<decimal> QcHoldAsync(long warehouseId, long materialId, long? lotId) =>
        ScalarAsync<decimal>($"""
            SELECT ISNULL(SUM(b.QcHoldQuantity), 0) FROM inv.StockBalance b WHERE b.WarehouseId = @warehouseId AND b.MaterialId = @materialId AND {LotMatch}
            """, new { warehouseId, materialId, lotId });

    public Task SaveBalanceAsync(long tenantId, long? balanceId, long warehouseId, long materialId, long? lotId, decimal quantity, decimal avgUnitCost,
        decimal totalValue, long userId, decimal qcHold = 0) =>
        balanceId is { } id
            ? ExecAsync("""
                UPDATE inv.StockBalance SET Quantity = @quantity, AvgUnitCost = @avgUnitCost, TotalValue = @totalValue, QcHoldQuantity = @qcHold,
                       LastMovementAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
                WHERE Id = @id
                """, new { id, quantity, avgUnitCost, totalValue, qcHold, userId })
            : ExecAsync("""
                INSERT inv.StockBalance(TenantId, WarehouseId, MaterialId, LotId, Quantity, AvgUnitCost, TotalValue, LastMovementAt, CreatedBy)
                VALUES (@tenantId, @warehouseId, @materialId, @lotId, @quantity, @avgUnitCost, @totalValue, SYSUTCDATETIME(), @userId)
                """, new { tenantId, warehouseId, materialId, lotId, quantity, avgUnitCost, totalValue, userId });

    /// <summary>Net of posted issues and returns from site of the project (exact ledger values); a return being posted is still DRAFT and not counted.</summary>
    public async Task<IssuedCost> ProjectIssuedAsync(long tenantId, long projectId, long materialId, long? wbsItemId) =>
        (await FirstAsync<IssuedCost>("""
            SELECT ISNULL(SUM(s.QtyOut - s.QtyIn), 0) AS Quantity, ISNULL(SUM(s.ValueOut - s.ValueIn), 0) AS Value
            FROM inv.StockLedger s JOIN inv.StockDocumentLine l ON l.Id = s.DocumentLineId JOIN inv.StockDocument d ON d.Id = l.DocumentId
            WHERE d.TenantId = @tenantId AND d.ProjectId = @projectId AND d.DocType IN (N'ISSUE', N'RETURN_FROM_SITE') AND d.Status = N'POSTED' AND d.IsDeleted = 0
              AND s.MaterialId = @materialId AND (@wbsItemId IS NULL OR d.WbsItemId = @wbsItemId)
            """, new { tenantId, projectId, materialId, wbsItemId }))!;

    // W2-04: reservations for stock-issue requests sit on the lot-less row of (warehouse, material); callers hold the warehouse lock

    public async Task<MaterialStock> MaterialStockAsync(long warehouseId, long materialId) =>
        (await FirstAsync<MaterialStock>("""
            SELECT ISNULL(SUM(b.Quantity), 0) AS Quantity, ISNULL(SUM(b.QcHoldQuantity), 0) AS QcHoldQuantity, ISNULL(SUM(b.ReservedQuantity), 0) AS ReservedQuantity
            FROM inv.StockBalance b WHERE b.WarehouseId = @warehouseId AND b.MaterialId = @materialId
            """, new { warehouseId, materialId }))!;

    public Task AddReservedAsync(long tenantId, long warehouseId, long materialId, decimal delta, long userId) =>
        ExecAsync("""
            UPDATE inv.StockBalance SET ReservedQuantity = ReservedQuantity + @delta, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE WarehouseId = @warehouseId AND MaterialId = @materialId AND LotId IS NULL;
            IF @@ROWCOUNT = 0
                INSERT inv.StockBalance(TenantId, WarehouseId, MaterialId, LotId, Quantity, ReservedQuantity, AvgUnitCost, TotalValue, CreatedBy)
                VALUES (@tenantId, @warehouseId, @materialId, NULL, 0, @delta, 0, 0, @userId);
            """, new { tenantId, warehouseId, materialId, delta, userId });

    public Task<decimal> WarehouseReservedAsync(long warehouseId) =>
        ScalarAsync<decimal>("SELECT ISNULL(SUM(ReservedQuantity), 0) FROM inv.StockBalance WHERE WarehouseId = @warehouseId", new { warehouseId });

    public async Task<IReadOnlyList<RevaluationBalance>> RevaluationBalancesAsync(long poLineId) =>
        (await QueryAsync<RevaluationBalance>("""
            SELECT b.Id, b.WarehouseId, b.MaterialId, b.LotId, b.Quantity, b.TotalValue, b.QcHoldQuantity, m.BaseUomId
            FROM pur.PurchaseOrderLine l JOIN inv.StockBalance b ON b.MaterialId = l.MaterialId JOIN mat.Material m ON m.Id = l.MaterialId
            WHERE l.Id = @poLineId AND b.Quantity > 0
              AND b.WarehouseId IN (SELECT sd.WarehouseId FROM inv.StockDocumentLine sdl JOIN inv.StockDocument sd ON sd.Id = sdl.DocumentId
                                    WHERE sdl.PoLineId = l.Id AND sd.DocType = N'RECEIPT' AND sd.Status = N'POSTED' AND sd.IsDeleted = 0)
            ORDER BY b.WarehouseId, b.Id
            """, new { poLineId })).ToList();

    public Task InsertMovementAsync(StockMovement m) =>
        ExecAsync("""
            INSERT inv.StockLedger(TenantId, CompanyId, WarehouseId, MaterialId, LotId, DocumentLineId, ProjectId, MovementDate, QtyIn, QtyOut, UnitCost, ValueIn,
                ValueOut, BalanceQty)
            VALUES (@TenantId, @CompanyId, @WarehouseId, @MaterialId, @LotId, @DocumentLineId, @ProjectId, @MovementDate, @QtyIn, @QtyOut, @UnitCost, @ValueIn,
                @ValueOut, @BalanceQty)
            """, m);

    // ---- counts ---------------------------------------------------------------------------------------------------------------

    private const string AdjustmentOf = "(SELECT TOP 1 a.Id FROM inv.StockDocument a WHERE a.StockCountId = c.Id AND a.IsDeleted = 0)";

    public async Task<PagedResult<StockCountListItem>> ListCountsAsync(long tenantId, long companyId, StockCountQuery q, ProjectScope scope, long userId)
    {
        var where = $"""
            c.TenantId = @tenantId AND c.CompanyId = @companyId AND c.IsDeleted = 0 AND {WarehouseScope}
            AND (@warehouseId IS NULL OR c.WarehouseId = @warehouseId) AND (@status IS NULL OR c.Status = @status)
            AND (@search IS NULL OR c.CountNo LIKE @search OR w.WarehouseName LIKE @search)
            """;
        const string from = "FROM inv.StockCount c JOIN inv.Warehouse w ON w.Id = c.WarehouseId LEFT JOIN prj.Project p ON p.Id = w.ProjectId";
        var p = ScopeSql.Params(scope, userId, new { tenantId, companyId, warehouseId = q.WarehouseId, status = q.Status, search = Like(q.Search), q.Offset, q.PageSize });
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {from} WHERE {where}", p);
        var items = await QueryAsync<StockCountListItem>($"""
            SELECT c.Id, c.CountNo, c.WarehouseId, w.WarehouseName, c.CountDate,
                   (SELECT COUNT(*) FROM inv.StockCountLine l WHERE l.CountId = c.Id) AS Lines,
                   (SELECT COUNT(*) FROM inv.StockCountLine l WHERE l.CountId = c.Id AND l.DiffQuantity <> 0) AS DiffLines,
                   {AdjustmentOf} AS AdjustmentId, (SELECT DocNo FROM inv.StockDocument WHERE Id = {AdjustmentOf}) AS AdjustmentNo, c.Status
            {from} WHERE {where} ORDER BY c.CountDate DESC, c.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<StockCountListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<CountHead?> CountHeadAsync(long tenantId, long companyId, long id, bool forUpdate = false) =>
        FirstAsync<CountHead?>($"""
            SELECT Id, CountNo, WarehouseId, CountDate, Status, CreatedBy, WorkflowInstanceId FROM inv.StockCount {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")}
            WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id AND IsDeleted = 0
            """, new { tenantId, companyId, id });

    private sealed record CountRow(long Id, string CountNo, long WarehouseId, string WarehouseCode, string WarehouseName, long? WarehouseProjectId,
        DateOnly CountDate, string? Note, long? AdjustmentId, string? AdjustmentNo, string Status, DateTime CreatedAt, long? CreatedBy, long? WorkflowInstanceId);

    public async Task<StockCountDetail?> CountAsync(long tenantId, long id)
    {
        using var g = await MultiAsync($"""
            SELECT c.Id, c.CountNo, c.WarehouseId, w.WarehouseCode, w.WarehouseName, w.ProjectId AS WarehouseProjectId, c.CountDate, c.Note,
                   {AdjustmentOf} AS AdjustmentId, (SELECT DocNo FROM inv.StockDocument WHERE Id = {AdjustmentOf}) AS AdjustmentNo, c.Status, c.CreatedAt,
                   c.CreatedBy, c.WorkflowInstanceId
            FROM inv.StockCount c JOIN inv.Warehouse w ON w.Id = c.WarehouseId
            WHERE c.TenantId = @tenantId AND c.Id = @id AND c.IsDeleted = 0;

            SELECT l.Id, l.MaterialId, m.MaterialCode, m.MaterialName, u.UomCode, l.LotId, lo.LotNo, l.SystemQuantity, l.CountedQuantity, l.DiffQuantity,
                   ISNULL((SELECT b.AvgUnitCost FROM inv.StockBalance b JOIN inv.StockCount c ON c.Id = l.CountId
                           WHERE b.WarehouseId = c.WarehouseId AND b.MaterialId = l.MaterialId AND (b.LotId = l.LotId OR (b.LotId IS NULL AND l.LotId IS NULL))), 0) AS AvgUnitCost
            FROM inv.StockCountLine l JOIN mat.Material m ON m.Id = l.MaterialId JOIN mat.Uom u ON u.Id = m.BaseUomId LEFT JOIN inv.Lot lo ON lo.Id = l.LotId
            WHERE l.CountId = @id ORDER BY m.MaterialCode, lo.LotNo;
            """, new { tenantId, id });
        var r = await g.ReadFirstOrDefaultAsync<CountRow>();
        if (r is null) return null;
        var lines = (await g.ReadAsync<StockCountLineDto>()).ToList();
        return new StockCountDetail(r.Id, r.CountNo, r.WarehouseId, r.WarehouseCode, r.WarehouseName, r.WarehouseProjectId, r.CountDate, r.Note, r.AdjustmentId,
            r.AdjustmentNo, r.Status, r.CreatedAt, lines) { CreatedBy = r.CreatedBy, WorkflowInstanceId = r.WorkflowInstanceId };
    }

    public Task<bool> CountingAsync(long warehouseId) =>
        ScalarAsync<bool>("""
            SELECT CAST(CASE WHEN EXISTS (SELECT 1 FROM inv.StockCount sc WHERE sc.WarehouseId = @warehouseId AND sc.Status = N'COUNTING' AND sc.IsDeleted = 0)
                        THEN 1 ELSE 0 END AS bit)
            """, new { warehouseId });

    public Task<bool> CountFrozenAsync(long warehouseId, long materialId, long? lotId) =>
        ScalarAsync<bool>("""
            SELECT CAST(CASE WHEN EXISTS (SELECT 1 FROM inv.StockCount sc JOIN inv.StockCountLine l ON l.CountId = sc.Id
                WHERE sc.WarehouseId = @warehouseId AND sc.Status = N'PENDING_APPROVAL' AND sc.IsDeleted = 0 AND l.MaterialId = @materialId
                  AND (l.LotId = @lotId OR (l.LotId IS NULL AND @lotId IS NULL)) AND l.DiffQuantity <> 0) THEN 1 ELSE 0 END AS bit)
            """, new { warehouseId, materialId, lotId });

    public Task RefreshCountLinesAsync(long countId, long warehouseId, long userId) =>
        ExecAsync("""
            UPDATE l SET SystemQuantity = x.Book, CountedQuantity = CASE WHEN l.CountedQuantity IS NULL THEN NULL ELSE l.CountedQuantity + x.Book - l.SystemQuantity END,
                   UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            FROM inv.StockCountLine l
            CROSS APPLY (SELECT ISNULL((SELECT SUM(b.Quantity) FROM inv.StockBalance b WHERE b.WarehouseId = @warehouseId AND b.MaterialId = l.MaterialId
                                        AND (b.LotId = l.LotId OR (b.LotId IS NULL AND l.LotId IS NULL))), 0) AS Book) x
            WHERE l.CountId = @countId AND x.Book <> l.SystemQuantity
            """, new { countId, warehouseId, userId });

    public Task SetCountWorkflowAsync(long id, long instanceId, long userId) =>
        ExecAsync("UPDATE inv.StockCount SET WorkflowInstanceId = @instanceId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @id",
            new { id, instanceId, userId });

    public Task<long> InsertCountAsync(long tenantId, long companyId, string countNo, long warehouseId, DateOnly countDate, string? note, long userId) =>
        ScalarAsync<long>("""
            INSERT inv.StockCount(TenantId, CompanyId, CountNo, WarehouseId, CountDate, Note, Status, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @companyId, @countNo, @warehouseId, @countDate, @note, N'COUNTING', @userId)
            """, new { tenantId, companyId, countNo, warehouseId, countDate, note, userId });

    public Task SnapshotCountAsync(long tenantId, long countId, long warehouseId, long userId) =>
        ExecAsync("""
            INSERT inv.StockCountLine(TenantId, CountId, MaterialId, LotId, SystemQuantity, CreatedBy)
            SELECT @tenantId, @countId, b.MaterialId, b.LotId, b.Quantity, @userId FROM inv.StockBalance b WHERE b.WarehouseId = @warehouseId AND b.Quantity > 0
            """, new { tenantId, countId, warehouseId, userId });

    public async Task<IReadOnlyList<CountLineRow>> CountLinesAsync(long countId) =>
        (await QueryAsync<CountLineRow>("SELECT Id, MaterialId, LotId, SystemQuantity, CountedQuantity FROM inv.StockCountLine WHERE CountId = @countId ORDER BY Id",
            new { countId })).ToList();

    public Task SetCountedAsync(long countId, long lineId, decimal? counted, long userId) =>
        ExecAsync("UPDATE inv.StockCountLine SET CountedQuantity = @counted, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @lineId AND CountId = @countId",
            new { countId, lineId, counted, userId });

    public Task InsertCountLineAsync(long tenantId, long countId, long materialId, long? lotId, decimal systemQuantity, decimal? counted, long userId) =>
        ExecAsync("""
            INSERT inv.StockCountLine(TenantId, CountId, MaterialId, LotId, SystemQuantity, CountedQuantity, CreatedBy)
            VALUES (@tenantId, @countId, @materialId, @lotId, @systemQuantity, @counted, @userId)
            """, new { tenantId, countId, materialId, lotId, systemQuantity, counted, userId });

    public async Task<bool> SetCountStatusAsync(long id, string from, string to, long userId) =>
        await ExecAsync("UPDATE inv.StockCount SET Status = @to, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @id AND Status = @from",
            new { id, from, to, userId }) == 1;

    // ---- reports ----------------------------------------------------------------------------------------------------------

    private static readonly Dictionary<string, string> BalanceSorts = new()
    {
        ["materialCode"] = "m.MaterialCode", ["materialName"] = "m.MaterialName", ["quantity"] = "b.Quantity", ["totalValue"] = "b.TotalValue",
        ["warehouseName"] = "w.WarehouseName",
    };

    public async Task<PagedResult<BalanceItem>> BalancesAsync(long tenantId, long companyId, BalanceQuery q, ProjectScope scope, long userId)
    {
        var where = $"""
            w.TenantId = @tenantId AND w.CompanyId = @companyId AND w.IsDeleted = 0 AND {WarehouseScope} AND b.Quantity > 0
            AND (@warehouseId IS NULL OR b.WarehouseId = @warehouseId) AND (@materialId IS NULL OR b.MaterialId = @materialId)
            AND (@projectId IS NULL OR w.ProjectId = @projectId)
            AND (@belowMin = 0 OR (ml.MinQuantity IS NOT NULL AND (SELECT SUM(b2.Quantity) FROM inv.StockBalance b2 WHERE b2.WarehouseId = b.WarehouseId
                 AND b2.MaterialId = b.MaterialId) < ml.MinQuantity))
            AND (@search IS NULL OR m.MaterialCode LIKE @search OR m.MaterialName LIKE @search OR lo.LotNo LIKE @search)
            """;
        const string from = """
            FROM inv.StockBalance b JOIN inv.Warehouse w ON w.Id = b.WarehouseId LEFT JOIN prj.Project p ON p.Id = w.ProjectId
            JOIN mat.Material m ON m.Id = b.MaterialId JOIN mat.Uom u ON u.Id = m.BaseUomId LEFT JOIN inv.Lot lo ON lo.Id = b.LotId
            LEFT JOIN inv.MinStockLevel ml ON ml.WarehouseId = b.WarehouseId AND ml.MaterialId = b.MaterialId
            """;
        var p = ScopeSql.Params(scope, userId, new { tenantId, companyId, warehouseId = q.WarehouseId, materialId = q.MaterialId, projectId = q.ProjectId,
            belowMin = q.BelowMin, search = Like(q.Search), q.Offset, q.PageSize });
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {from} WHERE {where}", p);
        var order = q.Sort is null || !BalanceSorts.ContainsKey(q.Sort) ? "w.WarehouseCode, m.MaterialCode, lo.LotNo" : q.ResolveSort(BalanceSorts, "b.Id");
        var items = await QueryAsync<BalanceItem>($"""
            SELECT b.WarehouseId, w.WarehouseCode, w.WarehouseName, b.MaterialId, m.MaterialCode, m.MaterialName, u.UomCode, b.LotId, lo.LotNo,
                   lo.ExpiryDate AS LotExpiryDate, b.Quantity, b.AvgUnitCost, b.TotalValue, ml.MinQuantity,
                   CAST(CASE WHEN ml.MinQuantity IS NOT NULL AND (SELECT SUM(b2.Quantity) FROM inv.StockBalance b2 WHERE b2.WarehouseId = b.WarehouseId
                        AND b2.MaterialId = b.MaterialId) < ml.MinQuantity THEN 1 ELSE 0 END AS bit) AS BelowMin, b.LastMovementAt, b.QcHoldQuantity,
                   ISNULL((SELECT SUM(b3.ReservedQuantity) FROM inv.StockBalance b3 WHERE b3.WarehouseId = b.WarehouseId AND b3.MaterialId = b.MaterialId), 0)
                       AS ReservedQuantity
            {from} WHERE {where} ORDER BY {order}, b.Id OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<BalanceItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    private sealed record CardHead(string WarehouseName, string MaterialCode, string MaterialName, string UomCode, decimal OpeningQty, decimal OpeningValue);
    private sealed record CardMove(DateOnly MovementDate, long DocumentId, string DocNo, string DocType, string? LotNo, decimal QtyIn, decimal QtyOut,
        decimal UnitCost, decimal ValueIn, decimal ValueOut);

    public async Task<StockCard> StockCardAsync(long tenantId, long warehouseId, long materialId, DateOnly from, DateOnly to)
    {
        using var g = await MultiAsync("""
            SELECT w.WarehouseName, m.MaterialCode, m.MaterialName, u.UomCode,
                   ISNULL((SELECT SUM(s.QtyIn - s.QtyOut) FROM inv.StockLedger s WHERE s.WarehouseId = w.Id AND s.MaterialId = m.Id AND s.MovementDate < @from), 0) AS OpeningQty,
                   ISNULL((SELECT SUM(s.ValueIn - s.ValueOut) FROM inv.StockLedger s WHERE s.WarehouseId = w.Id AND s.MaterialId = m.Id AND s.MovementDate < @from), 0) AS OpeningValue
            FROM inv.Warehouse w CROSS JOIN mat.Material m JOIN mat.Uom u ON u.Id = m.BaseUomId
            WHERE w.Id = @warehouseId AND m.Id = @materialId AND m.TenantId = @tenantId;

            SELECT s.MovementDate, d.Id AS DocumentId, d.DocNo, d.DocType, lo.LotNo, s.QtyIn, s.QtyOut, s.UnitCost, s.ValueIn, s.ValueOut
            FROM inv.StockLedger s JOIN inv.StockDocumentLine l ON l.Id = s.DocumentLineId JOIN inv.StockDocument d ON d.Id = l.DocumentId
            LEFT JOIN inv.Lot lo ON lo.Id = s.LotId
            WHERE s.WarehouseId = @warehouseId AND s.MaterialId = @materialId AND s.MovementDate BETWEEN @from AND @to
            ORDER BY s.MovementDate, s.Id;
            """, new { tenantId, warehouseId, materialId, from, to });
        var h = await g.ReadFirstAsync<CardHead>();
        var moves = (await g.ReadAsync<CardMove>()).ToList();
        decimal qty = h.OpeningQty, value = h.OpeningValue;
        var rows = new List<StockCardRow>(moves.Count);
        foreach (var m in moves)
        {
            qty += m.QtyIn - m.QtyOut;
            value += m.ValueIn - m.ValueOut;
            rows.Add(new StockCardRow(m.MovementDate, m.DocumentId, m.DocNo, m.DocType, m.LotNo, m.QtyIn, m.QtyOut, m.UnitCost, m.ValueIn, m.ValueOut, qty, value));
        }
        return new StockCard(warehouseId, h.WarehouseName, materialId, h.MaterialCode, h.MaterialName, h.UomCode, from, to, h.OpeningQty, h.OpeningValue,
            moves.Sum(x => x.QtyIn), moves.Sum(x => x.QtyOut), qty, value, rows);
    }

    public async Task<IReadOnlyList<MovementSummaryRow>> MovementSummaryAsync(long tenantId, long warehouseId, DateOnly from, DateOnly to) =>
        (await QueryAsync<MovementSummaryRow>("""
            SELECT m.Id AS MaterialId, m.MaterialCode, m.MaterialName, u.UomCode,
                   SUM(CASE WHEN s.MovementDate < @from THEN s.QtyIn - s.QtyOut ELSE 0 END) AS OpeningQty,
                   SUM(CASE WHEN s.MovementDate < @from THEN s.ValueIn - s.ValueOut ELSE 0 END) AS OpeningValue,
                   SUM(CASE WHEN s.MovementDate >= @from THEN s.QtyIn ELSE 0 END) AS InQty,
                   SUM(CASE WHEN s.MovementDate >= @from THEN s.ValueIn ELSE 0 END) AS InValue,
                   SUM(CASE WHEN s.MovementDate >= @from THEN s.QtyOut ELSE 0 END) AS OutQty,
                   SUM(CASE WHEN s.MovementDate >= @from THEN s.ValueOut ELSE 0 END) AS OutValue,
                   SUM(s.QtyIn - s.QtyOut) AS ClosingQty, SUM(s.ValueIn - s.ValueOut) AS ClosingValue
            FROM inv.StockLedger s JOIN mat.Material m ON m.Id = s.MaterialId JOIN mat.Uom u ON u.Id = m.BaseUomId
            WHERE s.TenantId = @tenantId AND s.WarehouseId = @warehouseId AND s.MovementDate <= @to
            GROUP BY m.Id, m.MaterialCode, m.MaterialName, u.UomCode
            HAVING SUM(CASE WHEN s.MovementDate >= @from THEN s.QtyIn + s.QtyOut ELSE 0 END) <> 0 OR SUM(s.QtyIn - s.QtyOut) <> 0
            ORDER BY m.MaterialCode
            """, new { tenantId, warehouseId, from, to })).ToList();

    private sealed record ReconRow(long WarehouseId, string WarehouseCode, long MaterialId, string MaterialCode, long? LotId, decimal BalanceQty,
        decimal LedgerQty, decimal BalanceValue, decimal LedgerValue);

    /// <summary>Full outer comparison of balances and ledger sums so that a movement without a balance row (or vice versa) also shows up.</summary>
    public async Task<StockReconciliation> ReconcileAsync(long tenantId, long companyId)
    {
        var rows = (await QueryAsync<ReconRow>("""
            WITH led AS (
                SELECT s.WarehouseId, s.MaterialId, s.LotId, SUM(s.QtyIn - s.QtyOut) AS Qty, SUM(s.ValueIn - s.ValueOut) AS Val
                FROM inv.StockLedger s WHERE s.TenantId = @tenantId AND s.CompanyId = @companyId GROUP BY s.WarehouseId, s.MaterialId, s.LotId),
            bal AS (
                SELECT b.WarehouseId, b.MaterialId, b.LotId, b.Quantity AS Qty, b.TotalValue AS Val
                FROM inv.StockBalance b JOIN inv.Warehouse w ON w.Id = b.WarehouseId WHERE w.TenantId = @tenantId AND w.CompanyId = @companyId)
            SELECT COALESCE(bal.WarehouseId, led.WarehouseId) AS WarehouseId, w.WarehouseCode, COALESCE(bal.MaterialId, led.MaterialId) AS MaterialId, m.MaterialCode,
                   COALESCE(bal.LotId, led.LotId) AS LotId, ISNULL(bal.Qty, 0) AS BalanceQty, ISNULL(led.Qty, 0) AS LedgerQty, ISNULL(bal.Val, 0) AS BalanceValue,
                   ISNULL(led.Val, 0) AS LedgerValue
            FROM bal FULL OUTER JOIN led ON led.WarehouseId = bal.WarehouseId AND led.MaterialId = bal.MaterialId
                 AND (led.LotId = bal.LotId OR (led.LotId IS NULL AND bal.LotId IS NULL))
            JOIN inv.Warehouse w ON w.Id = COALESCE(bal.WarehouseId, led.WarehouseId) JOIN mat.Material m ON m.Id = COALESCE(bal.MaterialId, led.MaterialId)
            """, new { tenantId, companyId })).ToList();
        var mismatches = rows.Where(r => r.BalanceQty != r.LedgerQty || r.BalanceValue != r.LedgerValue)
            .Select(r => new ReconciliationMismatch(r.WarehouseId, r.WarehouseCode, r.MaterialId, r.MaterialCode, r.LotId, r.BalanceQty, r.LedgerQty,
                r.BalanceValue, r.LedgerValue)).Take(200).ToList();
        return new StockReconciliation(rows.Count, mismatches.Count == 0, mismatches);
    }
}

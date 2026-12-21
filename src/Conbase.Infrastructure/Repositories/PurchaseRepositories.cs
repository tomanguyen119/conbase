using Conbase.Application.Abstractions;
using Conbase.Application.Purchasing;
using Conbase.Application.Rfqs;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

/// <summary>Shared SQL fragments for the purchasing module.</summary>
internal static class PurchaseSql
{
    /// <summary>Quantity of a request line held by purchase orders that are not cancelled (drafts included).
    /// V100: both sides FORCESEEK – the order lines are found by PrLineId first and each order head by its key, the same order as creating /
    /// editing an order (lines, then head); reading heads first deadlocked with an order being saved.</summary>
    public const string PrLineReserved = """
        ISNULL((SELECT SUM(pol.Quantity) FROM pur.PurchaseOrderLine pol WITH (FORCESEEK) JOIN pur.PurchaseOrder po WITH (FORCESEEK) ON po.Id = pol.PoId
                WHERE pol.PrLineId = l.Id AND po.Status <> N'CANCELLED' AND po.IsDeleted = 0 AND (@excludePoId IS NULL OR po.Id <> @excludePoId)), 0)
        """;
}

public sealed class PurchaseRequestRepository(IDbSession db) : RepositoryBase(db), IPurchaseRequestRepository
{
    private static readonly Dictionary<string, string> Sorts = new()
    {
        ["prNo"] = "r.PrNo", ["requestDate"] = "r.RequestDate", ["requiredDate"] = "r.RequiredDate", ["status"] = "r.Status",
        ["estimatedAmount"] = "r.EstimatedAmount", ["projectName"] = "p.ProjectName",
    };

    public async Task<PagedResult<PrListItem>> ListAsync(long tenantId, long companyId, PrQuery q, ProjectScope scope, long userId)
    {
        var where = $"""
            r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.IsDeleted = 0 AND p.IsDeleted = 0
            AND (@projectId IS NULL OR r.ProjectId = @projectId) AND (@status IS NULL OR r.Status = @status)
            AND (@requestType IS NULL OR r.RequestType = @requestType)
            AND (@search IS NULL OR r.PrNo LIKE @search OR r.Purpose LIKE @search OR p.ProjectName LIKE @search OR p.ProjectCode LIKE @search)
            AND {ScopeSql.ProjectPredicate}
            """;
        const string from = "FROM pur.PurchaseRequest r JOIN prj.Project p ON p.Id = r.ProjectId JOIN core.AppUser u ON u.Id = r.RequestedBy";
        var p = ScopeSql.Params(scope, userId, new { tenantId, companyId, projectId = q.ProjectId, status = q.Status, requestType = q.RequestType, search = Like(q.Search),
            q.Offset, q.PageSize });
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {from} WHERE {where}", p);
        var order = q.Sort is null || !Sorts.ContainsKey(q.Sort) ? "r.CreatedAt DESC" : q.ResolveSort(Sorts, "r.Id");
        var items = await QueryAsync<PrListItem>($"""
            SELECT r.Id, r.PrNo, r.ProjectId, p.ProjectCode, p.ProjectName, r.RequestDate, r.RequiredDate, u.FullName AS RequestedByName, r.EstimatedAmount,
                   (SELECT COUNT(*) FROM pur.PurchaseRequestLine l WHERE l.PrId = r.Id) AS Lines, r.Status, r.RequestType
            {from} WHERE {where} ORDER BY {order}, r.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<PrListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    private const string HeadSelect = """
        SELECT r.Id, r.TenantId, r.CompanyId, r.PrNo, r.ProjectId, r.RequestedBy, r.EstimatedAmount, r.Status, r.RequestType, r.SupplyWarehouseId, r.WbsItemId
        FROM pur.PurchaseRequest r
        """;

    public Task<PrHeadRow?> GetHeadAsync(long tenantId, long companyId, long id, bool forUpdate = false) =>
        FirstAsync<PrHeadRow?>($"""
            {(forUpdate ? HeadSelect + " WITH (UPDLOCK, ROWLOCK)" : HeadSelect)}
            WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.Id = @id AND r.IsDeleted = 0
            """, new { tenantId, companyId, id });

    public Task<PrHeadRow?> GetHeadByIdAsync(long tenantId, long id) =>
        FirstAsync<PrHeadRow?>($"{HeadSelect} WHERE r.TenantId = @tenantId AND r.Id = @id AND r.IsDeleted = 0", new { tenantId, id });

    private sealed record DetailRow(long Id, string PrNo, long ProjectId, string ProjectCode, string ProjectName, DateOnly RequestDate, DateOnly? RequiredDate,
        long RequestedBy, string RequestedByName, string? Purpose, decimal EstimatedAmount, long? WorkflowInstanceId, string Status, string RowVersion, DateTime CreatedAt,
        string RequestType, long? SupplyWarehouseId, string? SupplyWarehouseCode, string? SupplyWarehouseName, long? WbsItemId, string? WbsCode);

    public async Task<PrDetail?> GetAsync(long tenantId, long id)
    {
        using var g = await MultiAsync($"""
            SELECT r.Id, r.PrNo, r.ProjectId, p.ProjectCode, p.ProjectName, r.RequestDate, r.RequiredDate, r.RequestedBy, u.FullName AS RequestedByName,
                   r.Purpose, r.EstimatedAmount, r.WorkflowInstanceId, r.Status, {RowVersionB64("r.RowVersion")} AS RowVersion, r.CreatedAt,
                   r.RequestType, r.SupplyWarehouseId, sw.WarehouseCode AS SupplyWarehouseCode, sw.WarehouseName AS SupplyWarehouseName, r.WbsItemId, wi.WbsCode
            FROM pur.PurchaseRequest r JOIN prj.Project p ON p.Id = r.ProjectId JOIN core.AppUser u ON u.Id = r.RequestedBy
            LEFT JOIN inv.Warehouse sw ON sw.Id = r.SupplyWarehouseId LEFT JOIN prj.WbsItem wi ON wi.Id = r.WbsItemId
            WHERE r.TenantId = @tenantId AND r.Id = @id AND r.IsDeleted = 0;

            SELECT l.Id, l.[LineNo], l.MaterialId, m.MaterialCode, m.MaterialName, l.Description, l.UomId, uo.UomCode, l.Quantity, l.EstimatedUnitPrice,
                   CAST(l.Quantity * l.EstimatedUnitPrice AS decimal(19,4)) AS EstimatedAmount, l.BoqItemId, bi.ItemNo AS BoqItemNo, l.CostCodeId, cc.CostCode,
                   l.RequiredDate, l.OrderedQuantity, {PurchaseSql.PrLineReserved} AS ReservedQuantity,
                   l.Quantity - {PurchaseSql.PrLineReserved} AS RemainingQuantity, l.IssuedQuantity, l.StockReservedQuantity
            FROM pur.PurchaseRequestLine l JOIN mat.Material m ON m.Id = l.MaterialId JOIN mat.Uom uo ON uo.Id = l.UomId
            LEFT JOIN est.BoqItem bi ON bi.Id = l.BoqItemId LEFT JOIN est.CostCode cc ON cc.Id = l.CostCodeId
            WHERE l.PrId = @id ORDER BY l.[LineNo];

            SELECT q.Id, q.RfqNo AS No, q.Title, q.Status, CAST(NULL AS decimal(19,4)) AS Amount
            FROM pur.Rfq q WHERE q.PurchaseRequestId = @id AND q.IsDeleted = 0 ORDER BY q.Id;

            SELECT po.Id, po.PoNo AS No, sp.PartnerName AS Title, po.Status, po.TotalAmount AS Amount
            FROM pur.PurchaseOrder po WITH (FORCESEEK) JOIN core.Partner sp ON sp.Id = po.SupplierPartnerId
            WHERE po.IsDeleted = 0 AND po.Id IN (SELECT pol.PoId FROM pur.PurchaseRequestLine l JOIN pur.PurchaseOrderLine pol WITH (FORCESEEK) ON pol.PrLineId = l.Id
                                                 WHERE l.PrId = @id) -- V100: dòng đơn hàng trước, đầu đơn sau (cùng thứ tự với lưu đơn hàng)
            ORDER BY po.Id;

            SELECT d.Id, d.DocNo AS No, w.WarehouseName AS Title, d.Status, CAST(NULL AS decimal(19,4)) AS Amount
            FROM inv.StockDocument d JOIN inv.Warehouse w ON w.Id = d.WarehouseId
            WHERE d.PurchaseRequestId = @id AND d.IsDeleted = 0 ORDER BY d.Id;
            """, new { tenantId, id, excludePoId = (long?)null });
        var r = await g.ReadFirstOrDefaultAsync<DetailRow>();
        if (r is null) return null;
        var lines = (await g.ReadAsync<PrLineDto>()).ToList();
        var rfqs = (await g.ReadAsync<LinkedDocument>()).ToList();
        var pos = (await g.ReadAsync<LinkedDocument>()).ToList();
        var issues = (await g.ReadAsync<LinkedDocument>()).ToList();
        return new PrDetail(r.Id, r.PrNo, r.ProjectId, r.ProjectCode, r.ProjectName, r.RequestDate, r.RequiredDate, r.RequestedBy, r.RequestedByName, r.Purpose,
            r.EstimatedAmount, r.WorkflowInstanceId, r.Status, r.RowVersion, r.CreatedAt, lines, rfqs, pos)
        {
            RequestType = r.RequestType, SupplyWarehouseId = r.SupplyWarehouseId, SupplyWarehouseCode = r.SupplyWarehouseCode, SupplyWarehouseName = r.SupplyWarehouseName,
            WbsItemId = r.WbsItemId, WbsCode = r.WbsCode, StockIssues = issues,
        };
    }

    public Task<MaterialRef?> MaterialAsync(long tenantId, long materialId) =>
        FirstAsync<MaterialRef?>(
            "SELECT Id, MaterialName AS Name, BaseUomId, Status FROM mat.Material WHERE TenantId = @tenantId AND Id = @materialId AND IsDeleted = 0", new { tenantId, materialId });

    public Task<decimal?> LatestPriceAsync(long tenantId, long materialId) =>
        FirstAsync<decimal?>("""
            SELECT TOP 1 h.UnitPrice FROM mat.PriceHistory h JOIN mat.Material m ON m.Id = h.MaterialId
            WHERE h.TenantId = @tenantId AND h.MaterialId = @materialId AND h.UomId = m.BaseUomId ORDER BY h.PriceDate DESC, h.Id DESC
            """, new { tenantId, materialId });

    public async Task<bool> BoqItemUsableAsync(long tenantId, long projectId, long boqItemId) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM est.BoqItem bi JOIN est.Boq b ON b.Id = bi.BoqId
            WHERE bi.TenantId = @tenantId AND bi.Id = @boqItemId AND b.ProjectId = @projectId AND b.IsDeleted = 0
              AND b.Status IN (N'APPROVED', N'LOCKED') AND bi.ItemType <> N'SECTION'
            """, new { tenantId, projectId, boqItemId }) > 0;

    public async Task<bool> CostCodeUsableAsync(long tenantId, long costCodeId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM est.CostCode WHERE TenantId = @tenantId AND Id = @costCodeId AND IsDeleted = 0 AND IsActive = 1",
            new { tenantId, costCodeId }) > 0;

    public Task<long> InsertAsync(long tenantId, long companyId, string prNo, long projectId, DateOnly requestDate, DateOnly? requiredDate, string? purpose,
        decimal amount, long userId, string requestType = PrRequestType.Purchase, long? supplyWarehouseId = null, long? wbsItemId = null) =>
        ScalarAsync<long>("""
            INSERT pur.PurchaseRequest(TenantId, CompanyId, PrNo, ProjectId, RequestDate, RequiredDate, RequestedBy, Purpose, EstimatedAmount, Status, CreatedBy,
                RequestType, SupplyWarehouseId, WbsItemId)
            OUTPUT inserted.Id VALUES (@tenantId, @companyId, @prNo, @projectId, @requestDate, @requiredDate, @userId, @purpose, @amount, N'DRAFT', @userId,
                @requestType, @supplyWarehouseId, @wbsItemId)
            """, new { tenantId, companyId, prNo, projectId, requestDate, requiredDate, purpose, amount, userId, requestType, supplyWarehouseId, wbsItemId });

    public async Task<bool> UpdateAsync(long id, DateOnly requestDate, DateOnly? requiredDate, string? purpose, decimal amount, byte[] rowVersion, long userId,
        long? supplyWarehouseId = null, long? wbsItemId = null) =>
        await ExecAsync("""
            UPDATE pur.PurchaseRequest SET RequestDate = @requestDate, RequiredDate = @requiredDate, Purpose = @purpose, EstimatedAmount = @amount,
                SupplyWarehouseId = CASE WHEN RequestType = N'STOCK_ISSUE' THEN @supplyWarehouseId ELSE NULL END, WbsItemId = @wbsItemId,
                Status = N'DRAFT', UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND RowVersion = @rowVersion AND Status IN (N'DRAFT', N'REJECTED') AND IsDeleted = 0
            """, new { id, requestDate, requiredDate, purpose, amount, rowVersion, userId, supplyWarehouseId, wbsItemId }) == 1;

    public async Task ReplaceLinesAsync(long tenantId, long prId, IReadOnlyList<CleanPrLine> lines, long userId)
    {
        await ExecAsync("DELETE FROM pur.PurchaseRequestLine WHERE PrId = @prId", new { prId });
        for (var n = 0; n < lines.Count; n++)
        {
            var l = lines[n];
            await ExecAsync("""
                INSERT pur.PurchaseRequestLine(TenantId, PrId, [LineNo], MaterialId, Description, UomId, Quantity, EstimatedUnitPrice, BoqItemId, CostCodeId,
                    RequiredDate, CreatedBy)
                VALUES (@tenantId, @prId, @lineNo, @MaterialId, @Description, @UomId, @Quantity, @EstimatedUnitPrice, @BoqItemId, @CostCodeId, @RequiredDate, @userId)
                """, new { tenantId, prId, lineNo = n + 1, l.MaterialId, l.Description, l.UomId, l.Quantity, l.EstimatedUnitPrice, l.BoqItemId, l.CostCodeId,
                l.RequiredDate, userId });
        }
    }

    public Task SetStatusAsync(long id, string status, long userId) =>
        ExecAsync("UPDATE pur.PurchaseRequest SET Status = @status, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id", new { id, status, userId });

    public Task SetWorkflowAsync(long id, long instanceId, long userId) =>
        ExecAsync("""
            UPDATE pur.PurchaseRequest SET WorkflowInstanceId = @instanceId, Status = N'PENDING_APPROVAL', UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id
            """, new { id, instanceId, userId });

    public async Task<IReadOnlyList<PrLineRemaining>> RemainingLinesAsync(long prId, long? excludePoId = null) =>
        (await QueryAsync<PrLineRemaining>($"""
            SELECT l.Id, l.PrId, l.MaterialId, l.UomId, l.Description, l.Quantity, {PurchaseSql.PrLineReserved} AS Reserved, l.BoqItemId, l.CostCodeId
            FROM pur.PurchaseRequestLine l WITH (FORCESEEK) WHERE l.PrId = @prId ORDER BY l.[LineNo] -- chỉ dòng của đề nghị này (V100)
            """, new { prId, excludePoId })).ToList();

    public Task<int> ActivePoCountAsync(long prId) =>
        ScalarAsync<int>("""
            SELECT COUNT(DISTINCT po.Id) FROM pur.PurchaseOrder po JOIN pur.PurchaseOrderLine pol ON pol.PoId = po.Id
            JOIN pur.PurchaseRequestLine l ON l.Id = pol.PrLineId
            WHERE l.PrId = @prId AND po.Status <> N'CANCELLED' AND po.IsDeleted = 0
            """, new { prId });

    public Task<long?> PrIdOfLineAsync(long tenantId, long prLineId) =>
        FirstAsync<long?>("SELECT PrId FROM pur.PurchaseRequestLine WHERE TenantId = @tenantId AND Id = @prLineId", new { tenantId, prLineId });

    public async Task ApplyOrderedAsync(IReadOnlyList<(long PrLineId, decimal Delta)> deltas, long userId)
    {
        if (deltas.Count == 0) return;
        var lineIds = deltas.Select(d => d.PrLineId).Distinct().ToList();
        // V100: hai đơn hàng lập cùng lúc từng deadlock – mỗi bên khóa dòng / đề nghị của mình rồi quét bảng đề nghị mua chạm của bên kia.
        // Nay: lấy danh sách đề nghị trước, khóa chúng theo thứ tự Id (seek theo danh sách), cập nhật dòng theo thứ tự Id, cập nhật trạng thái theo danh sách.
        var prIds = (await QueryAsync<long>("SELECT DISTINCT PrId FROM pur.PurchaseRequestLine WHERE Id IN @lineIds", new { lineIds })).Order().ToList();
        await ExecAsync("SELECT Id FROM pur.PurchaseRequest WITH (UPDLOCK, HOLDLOCK) WHERE Id IN @prIds ORDER BY Id", new { prIds });
        foreach (var (lineId, delta) in deltas.OrderBy(d => d.PrLineId))
            await ExecAsync("UPDATE pur.PurchaseRequestLine SET OrderedQuantity = OrderedQuantity + @delta, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @lineId",
                new { lineId, delta, userId });
        await ExecAsync("""
            UPDATE r SET Status = CASE
                    WHEN NOT EXISTS (SELECT 1 FROM pur.PurchaseRequestLine x WHERE x.PrId = r.Id AND x.OrderedQuantity < x.Quantity) THEN N'ORDERED'
                    WHEN EXISTS (SELECT 1 FROM pur.PurchaseRequestLine x WHERE x.PrId = r.Id AND x.OrderedQuantity > 0) THEN N'PARTIALLY_ORDERED'
                    ELSE N'APPROVED' END,
                UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            FROM pur.PurchaseRequest r
            WHERE r.Id IN @prIds AND r.Status IN (N'APPROVED', N'PARTIALLY_ORDERED', N'ORDERED')
            """, new { prIds, userId });
    }

    // ---- W2-04 (V111): stock-issue requests -------------------------------------------------------------------------------------

    public async Task<bool> WbsItemOfProjectAsync(long projectId, long wbsItemId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM prj.WbsItem WHERE Id = @wbsItemId AND ProjectId = @projectId", new { projectId, wbsItemId }) > 0;

    public Task<long?> BoqItemWbsAsync(long boqItemId) =>
        FirstAsync<long?>("SELECT WbsItemId FROM est.BoqItem WHERE Id = @boqItemId", new { boqItemId });

    public async Task<IReadOnlyList<PrIssueLineRow>> IssueLinesAsync(long prId, bool forUpdate = false) =>
        (await QueryAsync<PrIssueLineRow>($"""
            SELECT l.Id, l.PrId, l.[LineNo], l.MaterialId, l.Quantity, l.IssuedQuantity, l.StockReservedQuantity, l.BoqItemId, l.CostCodeId
            FROM pur.PurchaseRequestLine l {(forUpdate ? "WITH (UPDLOCK, ROWLOCK, FORCESEEK)" : "WITH (FORCESEEK)")} WHERE l.PrId = @prId ORDER BY l.Id
            """, new { prId })).ToList();

    public async Task<IReadOnlyList<StockIssueShortfall>> ShortfallsAsync(long tenantId, long warehouseId, long stockDocumentId) =>
        (await QueryAsync<StockIssueShortfall>("""
            SELECT r.Id AS PrId, r.PrNo, r.RequestedBy, m.MaterialCode, m.MaterialName, l.Quantity - l.IssuedQuantity - l.StockReservedQuantity AS Shortfall,
                   x.Qty AS Received
            FROM pur.PurchaseRequest r JOIN pur.PurchaseRequestLine l ON l.PrId = r.Id JOIN mat.Material m ON m.Id = l.MaterialId
            CROSS APPLY (SELECT SUM(ABS(dl.Quantity)) AS Qty FROM inv.StockDocumentLine dl WHERE dl.DocumentId = @stockDocumentId AND dl.MaterialId = l.MaterialId) x
            WHERE r.TenantId = @tenantId AND r.SupplyWarehouseId = @warehouseId AND r.RequestType = N'STOCK_ISSUE' AND r.Status = N'APPROVED' AND r.IsDeleted = 0
              AND l.Quantity - l.IssuedQuantity - l.StockReservedQuantity > 0 AND x.Qty > 0
            ORDER BY r.Id, l.Id
            """, new { tenantId, warehouseId, stockDocumentId })).ToList();

    public Task SetLineReservedAsync(long lineId, decimal reserved, long userId) =>
        ExecAsync("UPDATE pur.PurchaseRequestLine SET StockReservedQuantity = @reserved, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @lineId",
            new { lineId, reserved, userId });

    public async Task<bool> AddLineIssuedAsync(long lineId, decimal quantity, decimal released, long userId) =>
        await ExecAsync("""
            UPDATE pur.PurchaseRequestLine SET IssuedQuantity = IssuedQuantity + @quantity, StockReservedQuantity = StockReservedQuantity - @released,
                   UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @lineId AND IssuedQuantity + @quantity <= Quantity AND StockReservedQuantity >= @released
            """, new { lineId, quantity, released, userId }) == 1;

    /// <summary>
    /// Norm of a line = BOQ item quantity × Σ consumption of the item's MATERIAL resources that are this material in its base unit (est.BoqItemResource);
    /// issued = posted issues − returns of the material to that BOQ item; requested = still to issue on the project's other submitted / approved
    /// stock-issue requests of the material and BOQ item (+ this request's own when it is still open). Only lines with a norm and above it come back.
    /// </summary>
    public async Task<IReadOnlyList<PrNormWarning>> NormCheckAsync(long tenantId, long prId, bool includeSelf) =>
        (await QueryAsync<PrNormWarning>("""
            SELECT l.[LineNo], m.MaterialCode, m.MaterialName, u.UomCode, bi.ItemNo AS BoqItemNo,
                   CAST(bi.Quantity * nr.Consumption AS decimal(19,6)) AS NormQuantity, CAST(ISNULL(iss.Qty, 0) AS decimal(19,6)) AS IssuedQuantity,
                   CAST(ISNULL(oth.Qty, 0) + CASE WHEN @includeSelf = 1 THEN l.Quantity - l.IssuedQuantity ELSE 0 END AS decimal(19,6)) AS RequestedQuantity
            FROM pur.PurchaseRequestLine l JOIN pur.PurchaseRequest r ON r.Id = l.PrId JOIN mat.Material m ON m.Id = l.MaterialId
            JOIN mat.Uom u ON u.Id = m.BaseUomId JOIN est.BoqItem bi ON bi.Id = l.BoqItemId
            CROSS APPLY (SELECT SUM(br.Consumption * (1 + ISNULL(br.WastagePct, 0) / 100)) AS Consumption FROM est.BoqItemResource br JOIN est.Resource rs ON rs.Id = br.ResourceId
                         WHERE br.BoqItemId = l.BoqItemId AND br.ComponentType = N'MATERIAL' AND rs.MaterialId = l.MaterialId AND rs.UomId = m.BaseUomId) nr
            OUTER APPLY (SELECT SUM(CASE WHEN d.DocType = N'ISSUE' THEN dl.BaseQuantity ELSE -dl.BaseQuantity END) AS Qty
                         FROM inv.StockDocumentLine dl JOIN inv.StockDocument d ON d.Id = dl.DocumentId
                         WHERE d.ProjectId = r.ProjectId AND d.IsDeleted = 0 AND d.Status = N'POSTED' AND d.DocType IN (N'ISSUE', N'RETURN_FROM_SITE')
                           AND dl.MaterialId = l.MaterialId AND dl.BoqItemId = l.BoqItemId) iss
            OUTER APPLY (SELECT SUM(x.Quantity - x.IssuedQuantity) AS Qty
                         FROM pur.PurchaseRequestLine x JOIN pur.PurchaseRequest r2 ON r2.Id = x.PrId
                         WHERE r2.ProjectId = r.ProjectId AND r2.Id <> r.Id AND r2.IsDeleted = 0 AND r2.RequestType = N'STOCK_ISSUE'
                           AND r2.Status IN (N'PENDING_APPROVAL', N'APPROVED') AND x.MaterialId = l.MaterialId AND x.BoqItemId = l.BoqItemId) oth
            WHERE l.PrId = @prId AND r.TenantId = @tenantId AND nr.Consumption IS NOT NULL
              AND ISNULL(iss.Qty, 0) + ISNULL(oth.Qty, 0) + CASE WHEN @includeSelf = 1 THEN l.Quantity - l.IssuedQuantity ELSE 0 END > bi.Quantity * nr.Consumption
            ORDER BY l.[LineNo]
            """, new { tenantId, prId, includeSelf })).ToList();
}

public sealed class PurchaseOrderRepository(IDbSession db) : RepositoryBase(db), IPurchaseOrderRepository
{
    private static readonly Dictionary<string, string> Sorts = new()
    {
        ["poNo"] = "po.PoNo", ["orderDate"] = "po.OrderDate", ["expectedDeliveryDate"] = "po.ExpectedDeliveryDate", ["status"] = "po.Status",
        ["totalAmount"] = "po.TotalAmount", ["supplierName"] = "sp.PartnerName", ["projectName"] = "p.ProjectName",
    };

    public async Task<PagedResult<PoListItem>> ListAsync(long tenantId, long companyId, PoQuery q, ProjectScope scope, long userId)
    {
        var where = $"""
            po.TenantId = @tenantId AND po.CompanyId = @companyId AND po.IsDeleted = 0 AND p.IsDeleted = 0
            AND (@projectId IS NULL OR po.ProjectId = @projectId) AND (@supplierId IS NULL OR po.SupplierPartnerId = @supplierId)
            AND (@status IS NULL OR po.Status = @status)
            AND (@search IS NULL OR po.PoNo LIKE @search OR sp.PartnerName LIKE @search OR p.ProjectName LIKE @search OR p.ProjectCode LIKE @search)
            AND {ScopeSql.ProjectPredicate}
            """;
        const string from = """
            FROM pur.PurchaseOrder po JOIN prj.Project p ON p.Id = po.ProjectId JOIN core.Partner sp ON sp.Id = po.SupplierPartnerId
            JOIN core.Currency cu ON cu.Id = po.CurrencyId LEFT JOIN pur.RfqAward a ON a.Id = po.RfqAwardId LEFT JOIN pur.Rfq r ON r.Id = a.RfqId
            """;
        var p = ScopeSql.Params(scope, userId, new { tenantId, companyId, projectId = q.ProjectId, supplierId = q.SupplierPartnerId, status = q.Status,
            search = Like(q.Search), q.Offset, q.PageSize });
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {from} WHERE {where}", p);
        var order = q.Sort is null || !Sorts.ContainsKey(q.Sort) ? "po.CreatedAt DESC" : q.ResolveSort(Sorts, "po.Id");
        var items = await QueryAsync<PoListItem>($"""
            SELECT po.Id, po.PoNo, po.ProjectId, p.ProjectCode, p.ProjectName, po.SupplierPartnerId, sp.PartnerName AS SupplierName, po.OrderDate,
                   po.ExpectedDeliveryDate, po.SubtotalAmount, po.TotalAmount, cu.CurrencyCode, po.Status, r.RfqNo
            {from} WHERE {where} ORDER BY {order}, po.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<PoListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    private const string HeadSelect = """
        SELECT po.Id, po.TenantId, po.CompanyId, po.PoNo, po.ProjectId, po.SupplierPartnerId, po.RfqAwardId, po.TotalAmount, po.Status, po.CreatedBy,
               po.ContractId, po.DeliveryWarehouseId, po.ExpectedDeliveryDate
        FROM pur.PurchaseOrder po
        """;

    public Task<PoHeadRow?> GetHeadAsync(long tenantId, long companyId, long id, bool forUpdate = false) =>
        FirstAsync<PoHeadRow?>($"""
            {(forUpdate ? HeadSelect + " WITH (UPDLOCK, ROWLOCK)" : HeadSelect)}
            WHERE po.TenantId = @tenantId AND po.CompanyId = @companyId AND po.Id = @id AND po.IsDeleted = 0
            """, new { tenantId, companyId, id });

    public Task<PoHeadRow?> GetHeadByIdAsync(long tenantId, long id) =>
        FirstAsync<PoHeadRow?>($"{HeadSelect} WHERE po.TenantId = @tenantId AND po.Id = @id AND po.IsDeleted = 0", new { tenantId, id });

    private sealed record DetailRow(long Id, string PoNo, long ProjectId, string ProjectCode, string ProjectName, long SupplierPartnerId, string SupplierName,
        string? SupplierTaxCode, long? RfqAwardId, long? RfqId, string? RfqNo, DateOnly OrderDate, DateOnly? ExpectedDeliveryDate, string CurrencyCode,
        string? PaymentTerms, decimal SubtotalAmount, decimal VatAmount, decimal TotalAmount, long? WorkflowInstanceId, string Status, string RowVersion,
        DateTime CreatedAt, long? CreatedBy, string? CreatedByName, decimal LedgerCommitted, long? ContractId, string? ContractNo, long? DeliveryWarehouseId,
        string? DeliveryWarehouseName);

    public async Task<PoDetail?> GetAsync(long tenantId, long id)
    {
        using var g = await MultiAsync($"""
            SELECT po.Id, po.PoNo, po.ProjectId, p.ProjectCode, p.ProjectName, po.SupplierPartnerId, sp.PartnerName AS SupplierName, sp.TaxCode AS SupplierTaxCode,
                   po.RfqAwardId, a.RfqId, r.RfqNo, po.OrderDate, po.ExpectedDeliveryDate, cu.CurrencyCode, po.PaymentTerms, po.SubtotalAmount, po.VatAmount,
                   po.TotalAmount, po.WorkflowInstanceId, po.Status, {RowVersionB64("po.RowVersion")} AS RowVersion, po.CreatedAt, po.CreatedBy,
                   cb.FullName AS CreatedByName,
                   ISNULL((SELECT SUM(ISNULL(e.FxAmount, e.Amount)) FROM fin.ProjectLedger e WHERE e.TenantId = po.TenantId AND e.SourceType = N'PO' AND e.SourceId = po.Id
                           AND e.Stage = N'COMMITTED'), 0) AS LedgerCommitted,
                   po.ContractId, ct.ContractNo, po.DeliveryWarehouseId, wh.WarehouseName AS DeliveryWarehouseName
            FROM pur.PurchaseOrder po JOIN prj.Project p ON p.Id = po.ProjectId JOIN core.Partner sp ON sp.Id = po.SupplierPartnerId
            JOIN core.Currency cu ON cu.Id = po.CurrencyId LEFT JOIN pur.RfqAward a ON a.Id = po.RfqAwardId LEFT JOIN pur.Rfq r ON r.Id = a.RfqId
            LEFT JOIN core.AppUser cb ON cb.Id = po.CreatedBy LEFT JOIN ctr.Contract ct ON ct.Id = po.ContractId
            LEFT JOIN inv.Warehouse wh ON wh.Id = po.DeliveryWarehouseId
            WHERE po.TenantId = @tenantId AND po.Id = @id AND po.IsDeleted = 0;

            SELECT l.Id, l.[LineNo], l.MaterialId, m.MaterialCode, m.MaterialName, l.Description, l.UomId, u.UomCode, l.Quantity, l.UnitPrice, l.VatRate, l.Amount,
                   l.PrLineId, pr.PrNo, l.AwardLineId, l.BoqItemId, bi.ItemNo AS BoqItemNo, l.CostCodeId, cc.CostCode, l.ReceivedQuantity,
                   l.BaseFactor, CASE WHEN l.BaseFactor IS NOT NULL THEN bu.UomCode END AS BaseUomCode
            FROM pur.PurchaseOrderLine l JOIN mat.Material m ON m.Id = l.MaterialId JOIN mat.Uom u ON u.Id = l.UomId JOIN mat.Uom bu ON bu.Id = m.BaseUomId
            LEFT JOIN pur.PurchaseRequestLine prl ON prl.Id = l.PrLineId LEFT JOIN pur.PurchaseRequest pr ON pr.Id = prl.PrId
            LEFT JOIN est.BoqItem bi ON bi.Id = l.BoqItemId LEFT JOIN est.CostCode cc ON cc.Id = l.CostCodeId
            WHERE l.PoId = @id ORDER BY l.[LineNo];

            SELECT a.Id, a.[LineNo], a.AdjustmentType, a.Description, a.VatRate, a.GrossAmount, a.Amount
            FROM pur.PurchaseOrderAdjustment a WHERE a.PoId = @id AND a.TenantId = @tenantId ORDER BY a.[LineNo];
            """, new { tenantId, id });
        var r = await g.ReadFirstOrDefaultAsync<DetailRow>();
        if (r is null) return null;
        var lines = (await g.ReadAsync<PoLineDto>()).ToList();
        var adjustments = (await g.ReadAsync<AdjustmentLineDto>()).ToList();
        return new PoDetail(r.Id, r.PoNo, r.ProjectId, r.ProjectCode, r.ProjectName, r.SupplierPartnerId, r.SupplierName, r.SupplierTaxCode, r.RfqAwardId, r.RfqId,
            r.RfqNo, r.OrderDate, r.ExpectedDeliveryDate, r.CurrencyCode, r.PaymentTerms, r.SubtotalAmount, r.VatAmount, r.TotalAmount, r.WorkflowInstanceId,
            r.Status, r.RowVersion, r.CreatedAt, r.CreatedBy, r.CreatedByName, r.LedgerCommitted, lines, r.ContractId, r.ContractNo, r.DeliveryWarehouseId,
            r.DeliveryWarehouseName) { Adjustments = adjustments };
    }

    public async Task<IReadOnlyList<PoLineRow>> LinesAsync(long poId) =>
        (await QueryAsync<PoLineRow>("""
            SELECT l.Id, l.MaterialId, l.Quantity, l.Amount, l.PrLineId, l.CostCodeId, l.ReceivedQuantity, COALESCE(l.Description, m.MaterialName) AS Description
            FROM pur.PurchaseOrderLine l JOIN mat.Material m ON m.Id = l.MaterialId WHERE l.PoId = @poId ORDER BY l.[LineNo]
            """, new { poId })).ToList();

    public Task<SupplierRef?> SupplierAsync(long tenantId, long partnerId) =>
        FirstAsync<SupplierRef?>("""
            SELECT p.Id, p.PartnerName, p.IsSupplier, p.Status, vp.ApprovalStatus
            FROM core.Partner p LEFT JOIN sup.VendorProfile vp ON vp.PartnerId = p.Id AND vp.IsDeleted = 0
            WHERE p.TenantId = @tenantId AND p.Id = @partnerId AND p.IsDeleted = 0
            """, new { tenantId, partnerId });

    public Task<AwardSource?> AwardAsync(long tenantId, long companyId, long awardId, bool forUpdate = false) =>
        FirstAsync<AwardSource?>($"""
            SELECT a.Id, a.RfqId, r.RfqNo, r.RfqType, r.ProjectId, a.PartnerId, r.CurrencyId, cu.CurrencyCode, a.Status, q.PaymentTerms, r.WorkPackageId
            FROM pur.RfqAward a {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} JOIN pur.Rfq r ON r.Id = a.RfqId JOIN core.Currency cu ON cu.Id = r.CurrencyId
            JOIN pur.Quotation q ON q.Id = a.QuotationId
            WHERE a.TenantId = @tenantId AND a.CompanyId = @companyId AND a.Id = @awardId AND a.IsDeleted = 0
            """, new { tenantId, companyId, awardId });

    public async Task<IReadOnlyList<AwardLineRemaining>> AwardRemainingAsync(long awardId, long? excludePoId) =>
        (await QueryAsync<AwardLineRemaining>("""
            SELECT al.Id, al.AwardId, al.RfqLineId, rl.MaterialId, rl.Description, rl.UomId, al.Quantity, al.UnitPrice, ql.VatRate,
                   ISNULL((SELECT SUM(pol.Quantity) FROM pur.PurchaseOrderLine pol WITH (FORCESEEK) JOIN pur.PurchaseOrder po WITH (FORCESEEK) ON po.Id = pol.PoId
                           WHERE pol.AwardLineId = al.Id AND po.Status <> N'CANCELLED' AND po.IsDeleted = 0 AND (@excludePoId IS NULL OR po.Id <> @excludePoId)), 0) AS Reserved,
                   rl.PrLineId, rl.BoqItemId
            FROM pur.RfqAwardLine al JOIN pur.RfqLine rl ON rl.Id = al.RfqLineId JOIN pur.QuotationLine ql ON ql.Id = al.QuotationLineId
            WHERE al.AwardId = @awardId ORDER BY rl.[LineNo]
            """, new { awardId, excludePoId })).ToList();

    public Task<long?> FindCurrencyIdAsync(string code) => FirstAsync<long?>("SELECT Id FROM core.Currency WHERE CurrencyCode = @code", new { code });

    public Task<QuoteAdjustments?> AwardQuoteAdjustmentsAsync(long awardId) =>
        FirstAsync<QuoteAdjustments?>("""
            SELECT q.Id AS QuotationId, q.DiscountAmount, q.ShippingCost, q.OtherCost
            FROM pur.RfqAward a JOIN pur.Quotation q ON q.Id = a.QuotationId WHERE a.Id = @awardId
            """, new { awardId });

    public async Task<AwardAdjustmentUsage> AwardAdjustmentUsageAsync(long awardId, long? excludePoId)
    {
        using var g = await MultiAsync("""
            SELECT ISNULL(SUM(pol.Amount), 0)
            FROM pur.PurchaseOrderLine pol JOIN pur.PurchaseOrder po ON po.Id = pol.PoId
            WHERE po.RfqAwardId = @awardId AND pol.AwardLineId IS NOT NULL AND po.Status <> N'CANCELLED' AND po.IsDeleted = 0
              AND (@excludePoId IS NULL OR po.Id <> @excludePoId);

            SELECT a.AdjustmentType, SUM(a.GrossAmount) AS Gross
            FROM pur.PurchaseOrderAdjustment a JOIN pur.PurchaseOrder po ON po.Id = a.PoId
            WHERE po.RfqAwardId = @awardId AND po.Status <> N'CANCELLED' AND po.IsDeleted = 0 AND (@excludePoId IS NULL OR po.Id <> @excludePoId)
            GROUP BY a.AdjustmentType;
            """, new { awardId, excludePoId });
        var ordered = await g.ReadFirstAsync<decimal>();
        var carried = (await g.ReadAsync<(string AdjustmentType, decimal Gross)>()).ToDictionary(x => x.AdjustmentType, x => x.Gross);
        return new AwardAdjustmentUsage(ordered, carried);
    }

    public async Task ReplaceAdjustmentsAsync(long tenantId, long poId, IReadOnlyList<AdjustmentLine> items, long userId)
    {
        await ExecAsync("DELETE FROM pur.PurchaseOrderAdjustment WHERE PoId = @poId AND TenantId = @tenantId", new { poId, tenantId });
        for (var n = 0; n < items.Count; n++)
        {
            var a = items[n];
            await ExecAsync("""
                INSERT pur.PurchaseOrderAdjustment(TenantId, PoId, [LineNo], AdjustmentType, Description, VatRate, GrossAmount, Amount, QuotationId, CreatedBy)
                VALUES (@tenantId, @poId, @lineNo, @AdjustmentType, @Description, @VatRate, @GrossAmount, @Amount, @QuotationId, @userId)
                """, new { tenantId, poId, lineNo = n + 1, a.AdjustmentType, a.Description, a.VatRate, a.GrossAmount, a.Amount, a.QuotationId, userId });
        }
    }

    public async Task<IReadOnlyList<AdjustmentLineDto>> AdjustmentsAsync(long poId) =>
        (await QueryAsync<AdjustmentLineDto>("""
            SELECT a.Id, a.[LineNo], a.AdjustmentType, a.Description, a.VatRate, a.GrossAmount, a.Amount
            FROM pur.PurchaseOrderAdjustment a WHERE a.PoId = @poId ORDER BY a.[LineNo]
            """, new { poId })).ToList();

    public async Task<bool> AwardHasContractAsync(long awardId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM ctr.Contract WHERE RfqAwardId = @awardId AND IsDeleted = 0 AND Status <> N'CANCELLED'", new { awardId }) > 0;

    public Task<long> InsertAsync(long tenantId, long companyId, string poNo, PoInput i, DateOnly orderDate, long currencyId, long userId) =>
        ScalarAsync<long>("""
            INSERT pur.PurchaseOrder(TenantId, CompanyId, PoNo, ProjectId, SupplierPartnerId, RfqAwardId, ContractId, OrderDate, ExpectedDeliveryDate,
                DeliveryWarehouseId, CurrencyId, PaymentTerms, Status, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @poNo, @ProjectId, @SupplierPartnerId, @RfqAwardId, @ContractId, @orderDate, @ExpectedDeliveryDate,
                @DeliveryWarehouseId, @currencyId, @PaymentTerms, N'DRAFT', @userId)
            """, new { tenantId, companyId, poNo, i.ProjectId, i.SupplierPartnerId, i.RfqAwardId, i.ContractId, orderDate, i.ExpectedDeliveryDate,
            i.DeliveryWarehouseId, currencyId, i.PaymentTerms, userId });

    public async Task<bool> UpdateAsync(long id, PoInput i, DateOnly orderDate, long currencyId, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE pur.PurchaseOrder SET OrderDate = @orderDate, ExpectedDeliveryDate = @ExpectedDeliveryDate, CurrencyId = @currencyId, PaymentTerms = @PaymentTerms,
                DeliveryWarehouseId = @DeliveryWarehouseId, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND RowVersion = @rowVersion AND Status = N'DRAFT' AND IsDeleted = 0
            """, new { id, orderDate, i.ExpectedDeliveryDate, currencyId, i.PaymentTerms, i.DeliveryWarehouseId, rowVersion, userId }) == 1;

    /// <summary>
    /// Lines are replaced and the header totals re-derived from the persisted line amounts and adjustment lines (V098) – so the ledger always
    /// equals SubtotalAmount. Adjustments are written first (<see cref="ReplaceAdjustmentsAsync"/>).
    /// </summary>
    public async Task ReplaceLinesAsync(long tenantId, long poId, IReadOnlyList<CleanPoLine> lines, long userId)
    {
        await ExecAsync("DELETE FROM pur.PurchaseOrderLine WHERE PoId = @poId", new { poId });
        for (var n = 0; n < lines.Count; n++)
        {
            var l = lines[n];
            await ExecAsync("""
                INSERT pur.PurchaseOrderLine(TenantId, PoId, [LineNo], MaterialId, Description, UomId, Quantity, UnitPrice, VatRate, PrLineId, AwardLineId, BoqItemId,
                    CostCodeId, BaseFactor, CreatedBy)
                SELECT @tenantId, @poId, @lineNo, m.Id, @Description, CASE WHEN @BaseFactor IS NULL THEN m.BaseUomId ELSE @UomId END, @Quantity, @UnitPrice, @VatRate,
                    @PrLineId, @AwardLineId, @BoqItemId, @CostCodeId, @BaseFactor, @userId
                FROM mat.Material m WHERE m.Id = @MaterialId
                """, new { tenantId, poId, lineNo = n + 1, l.MaterialId, l.Description, l.UomId, l.Quantity, l.UnitPrice, l.VatRate, l.PrLineId, l.AwardLineId, l.BoqItemId,
                l.CostCodeId, l.BaseFactor, userId });
        }
        await ExecAsync("""
            UPDATE po SET SubtotalAmount = t.Subtotal, VatAmount = t.Vat, TotalAmount = t.Subtotal + t.Vat, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            FROM pur.PurchaseOrder po
            CROSS APPLY (SELECT ISNULL(SUM(x.Amount), 0) AS Subtotal, ISNULL(SUM(ROUND(x.Amount * x.VatRate / 100, 0)), 0) AS Vat
                         FROM (SELECT l.Amount, l.VatRate FROM pur.PurchaseOrderLine l WHERE l.PoId = po.Id
                               UNION ALL
                               SELECT a.Amount, a.VatRate FROM pur.PurchaseOrderAdjustment a WHERE a.PoId = po.Id) x) t
            WHERE po.Id = @poId
            """, new { poId, userId });
    }

    public Task SetStatusAsync(long id, string status, long userId) =>
        ExecAsync("UPDATE pur.PurchaseOrder SET Status = @status, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id", new { id, status, userId });

    public Task SetWorkflowAsync(long id, long instanceId, long userId) =>
        ExecAsync("""
            UPDATE pur.PurchaseOrder SET WorkflowInstanceId = @instanceId, Status = N'PENDING_APPROVAL', UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id
            """, new { id, instanceId, userId });

    public async Task<IReadOnlyList<long>> PortalUserIdsAsync(long tenantId, long partnerId) =>
        (await QueryAsync<long>("""
            SELECT Id FROM core.AppUser WHERE TenantId = @tenantId AND PartnerId = @partnerId AND IsDeleted = 0 AND Status = N'ACTIVE'
              AND UserType IN (N'SUPPLIER', N'SUBCONTRACTOR')
            """, new { tenantId, partnerId })).ToList();

    public Task<string?> SupplierEmailAsync(long tenantId, long partnerId) =>
        FirstAsync<string?>("SELECT NULLIF(Email, N'') FROM core.Partner WHERE TenantId = @tenantId AND Id = @partnerId", new { tenantId, partnerId });

    public Task QueueEmailAsync(long tenantId, string recipient, string subject, string body) =>
        ExecAsync("INSERT core.OutboxMessage(TenantId, Channel, Recipient, Subject, Body) VALUES (@tenantId, N'EMAIL', @recipient, @subject, @body)",
            new { tenantId, recipient, subject, body });

    private const string PortalVisible = "po.Status IN (N'SENT', N'PARTIALLY_RECEIVED', N'RECEIVED', N'CLOSED')";

    public async Task<PagedResult<PortalPoListItem>> PortalListAsync(long tenantId, long partnerId, ListQuery q)
    {
        var where = $"po.TenantId = @tenantId AND po.SupplierPartnerId = @partnerId AND po.IsDeleted = 0 AND {PortalVisible} AND (@search IS NULL OR po.PoNo LIKE @search)";
        const string from = "FROM pur.PurchaseOrder po JOIN core.Company co ON co.Id = po.CompanyId JOIN prj.Project p ON p.Id = po.ProjectId JOIN core.Currency cu ON cu.Id = po.CurrencyId";
        var p = new { tenantId, partnerId, search = Like(q.Search), q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {from} WHERE {where}", p);
        var items = await QueryAsync<PortalPoListItem>($"""
            SELECT po.Id, po.PoNo, co.CompanyName, p.ProjectName, po.OrderDate, po.ExpectedDeliveryDate, po.TotalAmount, cu.CurrencyCode, po.Status
            {from} WHERE {where} ORDER BY po.OrderDate DESC, po.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<PortalPoListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    private sealed record PortalHead(long Id, string PoNo, string CompanyName, string ProjectName, string? ProjectAddress, DateOnly OrderDate,
        DateOnly? ExpectedDeliveryDate, string CurrencyCode, string? PaymentTerms, decimal SubtotalAmount, decimal VatAmount, decimal TotalAmount, string Status);

    public async Task<PortalPoDetail?> PortalGetAsync(long tenantId, long partnerId, long id)
    {
        using var g = await MultiAsync($"""
            SELECT po.Id, po.PoNo, co.CompanyName, p.ProjectName, p.Location AS ProjectAddress, po.OrderDate, po.ExpectedDeliveryDate, cu.CurrencyCode,
                   po.PaymentTerms, po.SubtotalAmount, po.VatAmount, po.TotalAmount, po.Status
            FROM pur.PurchaseOrder po JOIN core.Company co ON co.Id = po.CompanyId JOIN prj.Project p ON p.Id = po.ProjectId JOIN core.Currency cu ON cu.Id = po.CurrencyId
            WHERE po.TenantId = @tenantId AND po.SupplierPartnerId = @partnerId AND po.Id = @id AND po.IsDeleted = 0 AND {PortalVisible};

            SELECT l.[LineNo], m.MaterialName, l.Description, u.UomCode, l.Quantity, l.UnitPrice, l.VatRate, l.Amount
            FROM pur.PurchaseOrderLine l JOIN pur.PurchaseOrder po ON po.Id = l.PoId JOIN mat.Material m ON m.Id = l.MaterialId JOIN mat.Uom u ON u.Id = l.UomId
            WHERE l.PoId = @id AND po.SupplierPartnerId = @partnerId ORDER BY l.[LineNo];

            SELECT a.Id, a.[LineNo], a.AdjustmentType, a.Description, a.VatRate, a.GrossAmount, a.Amount
            FROM pur.PurchaseOrderAdjustment a JOIN pur.PurchaseOrder po ON po.Id = a.PoId
            WHERE a.PoId = @id AND po.SupplierPartnerId = @partnerId AND po.TenantId = @tenantId ORDER BY a.[LineNo];
            """, new { tenantId, partnerId, id });
        var h = await g.ReadFirstOrDefaultAsync<PortalHead>();
        if (h is null) return null;
        var lines = (await g.ReadAsync<PortalPoLine>()).ToList();
        var adjustments = (await g.ReadAsync<AdjustmentLineDto>()).ToList();
        return new PortalPoDetail(h.Id, h.PoNo, h.CompanyName, h.ProjectName, h.ProjectAddress, h.OrderDate, h.ExpectedDeliveryDate, h.CurrencyCode, h.PaymentTerms,
            h.SubtotalAmount, h.VatAmount, h.TotalAmount, h.Status, lines) { Adjustments = adjustments };
    }

    // ---- framework contracts & delivery warehouse ------------------------------------------------------------------------
    /// <summary>Orders (not cancelled, other than @excludePoId) placed against framework contract c.</summary>
    private const string FrameworkOrders = "po.ContractId = c.Id AND po.Status <> N'CANCELLED' AND po.IsDeleted = 0 AND (@excludePoId IS NULL OR po.Id <> @excludePoId)";

    public Task<FrameworkRef?> FrameworkAsync(long tenantId, long contractId, long? excludePoId, bool forUpdate = false) =>
        FirstAsync<FrameworkRef?>($"""
            SELECT c.Id, c.ContractNo, c.CompanyId, c.PartnerId, c.CurrencyId, cu.CurrencyCode, c.Status, c.IsFramework, c.EffectiveDate, c.ExpiryDate,
                   c.FrameworkCeiling, ISNULL((SELECT SUM(po.SubtotalAmount) FROM pur.PurchaseOrder po WHERE {FrameworkOrders}), 0) AS Ordered
            FROM ctr.Contract c {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} JOIN core.Currency cu ON cu.Id = c.CurrencyId
            WHERE c.TenantId = @tenantId AND c.Id = @contractId AND c.IsDeleted = 0
            """, new { tenantId, contractId, excludePoId });

    // prices in force on the order date: original price list or the latest approved price appendix (ctr.fn_FrameworkPrices, V034)
    public async Task<IReadOnlyList<FrameworkItem>> FrameworkItemsAsync(long contractId, long? excludePoId, DateOnly onDate) =>
        (await QueryAsync<FrameworkItem>("""
            SELECT pi.MaterialId, pi.UnitPrice, pi.VatRate, pi.MaxQuantity,
                   ISNULL((SELECT SUM(pol.Quantity) FROM pur.PurchaseOrderLine pol JOIN pur.PurchaseOrder po ON po.Id = pol.PoId
                           WHERE po.ContractId = @contractId AND pol.MaterialId = pi.MaterialId AND po.Status <> N'CANCELLED' AND po.IsDeleted = 0
                             AND (@excludePoId IS NULL OR po.Id <> @excludePoId)), 0) AS Ordered
            FROM ctr.fn_FrameworkPrices(@contractId, @onDate) pi ORDER BY pi.[LineNo]
            """, new { contractId, excludePoId, onDate })).ToList();

    public async Task<IReadOnlyList<FrameworkContractOption>> FrameworkContractsAsync(long tenantId, long companyId, long? supplierPartnerId, DateOnly onDate)
    {
        using var g = await MultiAsync($"""
            SELECT c.Id, c.ContractNo, c.ContractName, c.PartnerId, pt.PartnerName, p.ProjectCode, c.EffectiveDate, c.ExpiryDate, cu.CurrencyCode,
                   c.FrameworkCeiling, ISNULL((SELECT SUM(po.SubtotalAmount) FROM pur.PurchaseOrder po WHERE {FrameworkOrders}), 0) AS Ordered
            FROM ctr.Contract c JOIN core.Partner pt ON pt.Id = c.PartnerId JOIN prj.Project p ON p.Id = c.ProjectId JOIN core.Currency cu ON cu.Id = c.CurrencyId
            WHERE c.TenantId = @tenantId AND c.CompanyId = @companyId AND c.IsDeleted = 0 AND c.IsFramework = 1 AND c.Status = N'ACTIVE'
              AND (@supplierPartnerId IS NULL OR c.PartnerId = @supplierPartnerId)
              AND (c.EffectiveDate IS NULL OR c.EffectiveDate <= @onDate) AND (c.ExpiryDate IS NULL OR c.ExpiryDate >= @onDate)
            ORDER BY pt.PartnerName, c.ContractNo;

            SELECT c.Id AS ContractId, pi.MaterialId, m.MaterialCode, m.MaterialName, u.UomCode, pi.UnitPrice, pi.VatRate, pi.MaxQuantity,
                   ISNULL((SELECT SUM(pol.Quantity) FROM pur.PurchaseOrderLine pol JOIN pur.PurchaseOrder po ON po.Id = pol.PoId
                           WHERE po.ContractId = c.Id AND pol.MaterialId = pi.MaterialId AND po.Status <> N'CANCELLED' AND po.IsDeleted = 0), 0) AS OrderedQuantity
            FROM ctr.Contract c CROSS APPLY ctr.fn_FrameworkPrices(c.Id, @onDate) pi JOIN mat.Material m ON m.Id = pi.MaterialId JOIN mat.Uom u ON u.Id = pi.UomId
            WHERE c.TenantId = @tenantId AND c.CompanyId = @companyId AND c.IsDeleted = 0 AND c.IsFramework = 1 AND c.Status = N'ACTIVE'
              AND (@supplierPartnerId IS NULL OR c.PartnerId = @supplierPartnerId)
            ORDER BY c.Id, pi.[LineNo];
            """, new { tenantId, companyId, supplierPartnerId, onDate, excludePoId = (long?)null });
        var heads = (await g.ReadAsync<FrameworkContractOption>()).ToList();
        var items = (await g.ReadAsync<FrameworkPriceRow>()).ToList();
        return heads.Select(h => h with
        {
            Items = items.Where(x => x.ContractId == h.Id).Select(x => new FrameworkPriceOption(x.MaterialId, x.MaterialCode, x.MaterialName, x.UomCode,
                x.UnitPrice, x.VatRate, x.MaxQuantity, x.OrderedQuantity)).ToList(),
        }).ToList();
    }

    private sealed record FrameworkPriceRow(long ContractId, long MaterialId, string MaterialCode, string MaterialName, string UomCode, decimal UnitPrice,
        decimal VatRate, decimal? MaxQuantity, decimal OrderedQuantity);

    public Task<DeliveryWarehouseRef?> WarehouseAsync(long tenantId, long companyId, long warehouseId) =>
        FirstAsync<DeliveryWarehouseRef?>("""
            SELECT Id, WarehouseCode, WarehouseName, WarehouseType, ProjectId, Status, KeeperUserId
            FROM inv.Warehouse WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @warehouseId AND IsDeleted = 0
            """, new { tenantId, companyId, warehouseId });

    public async Task<long?> SoleSiteWarehouseAsync(long tenantId, long companyId, long projectId)
    {
        var ids = (await QueryAsync<long>("""
            SELECT TOP 2 Id FROM inv.Warehouse
            WHERE TenantId = @tenantId AND CompanyId = @companyId AND ProjectId = @projectId AND WarehouseType = N'SITE' AND Status = N'ACTIVE' AND IsDeleted = 0
            """, new { tenantId, companyId, projectId })).ToList();
        return ids.Count == 1 ? ids[0] : null;
    }
}

public sealed class LedgerRepository(IDbSession db) : RepositoryBase(db), ILedgerRepository
{
    public async Task PostAsync(long tenantId, long companyId, DateOnly entryDate, IReadOnlyList<LedgerPosting> postings)
    {
        foreach (var e in postings)
            await ExecAsync("""
                INSERT fin.ProjectLedger(TenantId, CompanyId, ProjectId, Category, Stage, CostCodeId, PartnerId, EntryDate, Amount, SourceType, SourceId, SourceLineId,
                    FiscalPeriodId, Description, FxCurrencyId, FxAmount, FxRate, WbsItemId)
                VALUES (@tenantId, @companyId, @ProjectId, @Category, @Stage, @CostCodeId, @PartnerId, @entryDate, @Amount, @SourceType, @SourceId, @SourceLineId,
                    (SELECT TOP 1 fp.Id FROM core.FiscalPeriod fp WHERE fp.TenantId = @tenantId AND fp.CompanyId = @companyId AND fp.IsDeleted = 0
                       AND @entryDate BETWEEN fp.StartDate AND fp.EndDate),
                    LEFT(@Description, 500), @FxCurrencyId, @FxAmount, @FxRate, @WbsItemId)
                """, new { tenantId, companyId, entryDate, e.ProjectId, e.Category, e.Stage, e.CostCodeId, e.PartnerId, e.Amount, e.SourceType, e.SourceId,
                e.SourceLineId, e.Description, e.FxCurrencyId, e.FxAmount, e.FxRate, e.WbsItemId });
    }

    public Task<int> ReverseAsync(long tenantId, string sourceType, long sourceId, DateOnly entryDate, string description) =>
        ExecAsync("""
            INSERT fin.ProjectLedger(TenantId, CompanyId, ProjectId, Category, Stage, CostCodeId, PartnerId, EntryDate, Amount, SourceType, SourceId, SourceLineId,
                FiscalPeriodId, ReversalOfId, Description, FxCurrencyId, FxAmount, FxRate, WbsItemId)
            SELECT e.TenantId, e.CompanyId, e.ProjectId, e.Category, e.Stage, e.CostCodeId, e.PartnerId, @entryDate, -e.Amount, e.SourceType, e.SourceId, e.SourceLineId,
                   (SELECT TOP 1 fp.Id FROM core.FiscalPeriod fp WHERE fp.TenantId = e.TenantId AND fp.CompanyId = e.CompanyId AND fp.IsDeleted = 0
                      AND @entryDate BETWEEN fp.StartDate AND fp.EndDate),
                   e.Id, LEFT(@description, 500), e.FxCurrencyId, -e.FxAmount, e.FxRate, e.WbsItemId
            FROM fin.ProjectLedger e
            WHERE e.TenantId = @tenantId AND e.SourceType = @sourceType AND e.SourceId = @sourceId AND e.ReversalOfId IS NULL
              AND NOT EXISTS (SELECT 1 FROM fin.ProjectLedger x WHERE x.ReversalOfId = e.Id)
            """, new { tenantId, sourceType, sourceId, entryDate, description });

    /// <summary>Document number of a ledger row aliased <c>e</c> (SourceType, SourceId, SourceLineId) – also used by the cost allocation (V063).</summary>
    internal const string SourceNo = """
        CASE e.SourceType WHEN N'PO' THEN (SELECT PoNo FROM pur.PurchaseOrder WHERE Id = e.SourceId)
                          WHEN N'PO_SETTLEMENT' THEN (SELECT PoNo FROM pur.PurchaseOrder WHERE Id = e.SourceId)
                          WHEN N'PO_DELIVERY' THEN (SELECT po.PoNo + N' / ' + d.DeliveryNo FROM pur.Delivery d JOIN pur.PurchaseOrder po ON po.Id = d.PoId WHERE d.Id = e.SourceId)
                          WHEN N'CONTRACT' THEN (SELECT ContractNo FROM ctr.Contract WHERE Id = e.SourceId)
                          WHEN N'VARIATION' THEN (SELECT c.ContractNo + N' / ' + v.VariationNo FROM ctr.Variation v JOIN ctr.Contract c ON c.Id = v.ContractId WHERE v.Id = e.SourceId)
                          WHEN N'STOCK' THEN (SELECT DocNo FROM inv.StockDocument WHERE Id = e.SourceId)
                          WHEN N'EQUIPMENT' THEN (SELECT q.EquipmentCode FROM eqp.OperatingCost oc JOIN eqp.Equipment q ON q.Id = oc.EquipmentId WHERE oc.Id = e.SourceId)
                          WHEN N'ACCEPTANCE' THEN (SELECT AcceptanceNo FROM acp.Acceptance WHERE Id = e.SourceId)
                          WHEN N'PAYMENT' THEN (SELECT OrderNo FROM pay.PaymentOrder WHERE Id = e.SourceId)
                          WHEN N'RECEIPT' THEN (SELECT r.ReceivableNo FROM pay.BankTransaction t JOIN fin.Receivable r ON r.Id = t.ReceivableId WHERE t.Id = e.SourceId)
                          WHEN N'RECEIPT_VOUCHER' THEN (SELECT v.VoucherNo + N' / ' + r.ReceivableNo FROM pay.ReceiptVoucher v
                                                        JOIN pay.ReceiptAllocation a ON a.VoucherId = v.Id JOIN fin.Receivable r ON r.Id = a.ReceivableId
                                                        WHERE v.Id = e.SourceId AND a.Id = e.SourceLineId)
                          WHEN N'LABOR' THEN (SELECT HrOnlineBatchRef FROM fin.LaborCostImport WHERE Id = e.SourceId)
                          WHEN N'CREW_LABOR' THEN (SELECT AttendanceNo FROM res.CrewAttendance WHERE Id = e.SourceId)
                          WHEN N'SETTLEMENT' THEN (SELECT c.ContractNo FROM acp.FinalSettlement s JOIN ctr.Contract c ON c.Id = s.ContractId WHERE s.Id = e.SourceId)
                          WHEN N'AP_INVOICE' THEN (SELECT ISNULL(InvoiceSeries + N'/', N'') + InvoiceNo FROM fin.ApInvoice WHERE Id = e.SourceId)
                          WHEN N'EXPENSE' THEN (SELECT RequestNo FROM fin.ExpenseRequest WHERE Id = e.SourceId)
                          WHEN N'CASH_VOUCHER' THEN (SELECT VoucherNo FROM pay.CashVoucher WHERE Id = e.SourceId)
                          WHEN N'AR_INVOICE' THEN (SELECT ISNULL(InvoiceSeries + N'/', N'') + InvoiceNo FROM fin.ArInvoice WHERE Id = e.SourceId)
                          WHEN N'EQUIPMENT_DEPRECIATION' THEN (SELECT q.EquipmentCode + N' / ' + fp.PeriodCode FROM eqp.DepreciationAllocation da
                                                               JOIN eqp.Depreciation dp ON dp.Id = da.DepreciationId JOIN eqp.Equipment q ON q.Id = dp.EquipmentId
                                                               JOIN core.FiscalPeriod fp ON fp.Id = dp.FiscalPeriodId WHERE da.Id = e.SourceLineId)
        END
        """;

    public async Task<PagedResult<LedgerEntryDto>> ListAsync(long tenantId, long projectId, LedgerQuery q)
    {
        const string where = """
            e.TenantId = @tenantId AND e.ProjectId = @projectId AND (@stage IS NULL OR e.Stage = @stage) AND (@sourceType IS NULL OR e.SourceType = @sourceType)
            AND (@search IS NULL OR e.Description LIKE @search OR pa.PartnerName LIKE @search)
            """;
        const string from = "FROM fin.ProjectLedger e LEFT JOIN core.Partner pa ON pa.Id = e.PartnerId LEFT JOIN est.CostCode cc ON cc.Id = e.CostCodeId";
        var p = new { tenantId, projectId, stage = q.Stage, sourceType = q.SourceType, search = Like(q.Search), q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {from} WHERE {where}", p);
        var items = await QueryAsync<LedgerEntryDto>($"""
            SELECT e.Id, e.EntryDate, e.Category, e.Stage, e.SourceType, e.SourceId, {SourceNo} AS SourceNo, e.CostCodeId, cc.CostCode, e.PartnerId, pa.PartnerName,
                   e.Amount, e.ReversalOfId, e.Description, e.CreatedAt, fxc.CurrencyCode AS FxCurrencyCode, e.FxAmount, e.FxRate
            {from} LEFT JOIN core.Currency fxc ON fxc.Id = e.FxCurrencyId WHERE {where} ORDER BY e.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<LedgerEntryDto>(items.ToList(), q.Page, q.PageSize, total);
    }

    public async Task<LedgerFxContext> FxContextAsync(long tenantId, long projectId, string sourceType, long sourceId) =>
        (await FirstAsync<LedgerFxContext>("""
            SELECT p.CurrencyId AS ProjectCurrencyId, co.BaseCurrencyId, s.CurrencyId AS SourceCurrencyId, cu.CurrencyCode AS SourceCurrencyCode
            FROM prj.Project p JOIN core.Company co ON co.Id = p.CompanyId
            CROSS APPLY (SELECT CASE @sourceType
                WHEN N'PO' THEN (SELECT CurrencyId FROM pur.PurchaseOrder WHERE Id = @sourceId)
                WHEN N'PO_SETTLEMENT' THEN (SELECT CurrencyId FROM pur.PurchaseOrder WHERE Id = @sourceId)
                WHEN N'PO_DELIVERY' THEN (SELECT po.CurrencyId FROM pur.Delivery d JOIN pur.PurchaseOrder po ON po.Id = d.PoId WHERE d.Id = @sourceId)
                WHEN N'CONTRACT' THEN (SELECT CurrencyId FROM ctr.Contract WHERE Id = @sourceId)
                WHEN N'VARIATION' THEN (SELECT c.CurrencyId FROM ctr.Variation v JOIN ctr.Contract c ON c.Id = v.ContractId WHERE v.Id = @sourceId)
                WHEN N'SETTLEMENT' THEN (SELECT c.CurrencyId FROM acp.FinalSettlement f JOIN ctr.Contract c ON c.Id = f.ContractId WHERE f.Id = @sourceId)
                WHEN N'ACCEPTANCE' THEN (SELECT c.CurrencyId FROM acp.Acceptance a JOIN ctr.Contract c ON c.Id = a.ContractId WHERE a.Id = @sourceId)
                WHEN N'AP_INVOICE' THEN (SELECT COALESCE(po.CurrencyId, c.CurrencyId) FROM fin.ApInvoice i LEFT JOIN pur.PurchaseOrder po ON po.Id = i.PoId
                                         LEFT JOIN ctr.Contract c ON c.Id = i.ContractId WHERE i.Id = @sourceId)
                WHEN N'AR_INVOICE' THEN (SELECT c.CurrencyId FROM fin.ArInvoice i JOIN ctr.Contract c ON c.Id = i.ContractId WHERE i.Id = @sourceId)
                WHEN N'PAYMENT' THEN (SELECT b.CurrencyId FROM pay.PaymentOrder o JOIN pay.BankAccount b ON b.Id = o.BankAccountId WHERE o.Id = @sourceId)
                WHEN N'RECEIPT' THEN (SELECT b.CurrencyId FROM pay.BankTransaction t JOIN pay.BankAccount b ON b.Id = t.BankAccountId WHERE t.Id = @sourceId)
                WHEN N'RECEIPT_VOUCHER' THEN (SELECT b.CurrencyId FROM pay.ReceiptVoucher v JOIN pay.BankAccount b ON b.Id = v.BankAccountId WHERE v.Id = @sourceId)
                WHEN N'CASH_VOUCHER' THEN (SELECT b.CurrencyId FROM pay.CashVoucher v JOIN pay.BankAccount b ON b.Id = v.BankAccountId WHERE v.Id = @sourceId)
                END AS CurrencyId) s
            LEFT JOIN core.Currency cu ON cu.Id = s.CurrencyId
            WHERE p.TenantId = @tenantId AND p.Id = @projectId
            """, new { tenantId, projectId, sourceType, sourceId }))!;

    private sealed record Head(string CurrencyCode, decimal BudgetAmount, decimal ContractValue, decimal PoDocuments, decimal ContractDocuments,
        decimal AcceptanceDocuments, decimal PaymentDocuments, decimal StockDocuments, decimal EquipmentDocuments);

    public async Task<ProjectCostSummary> SummaryAsync(long tenantId, long projectId)
    {
        using var g = await MultiAsync("""
            SELECT cu.CurrencyCode, p.BudgetAmount, p.ContractValue,
                   ISNULL((SELECT SUM(ISNULL(po.SettledSubtotal, po.SubtotalAmount)) FROM pur.PurchaseOrder po WHERE po.ProjectId = p.Id AND po.IsDeleted = 0
                           AND po.Status IN (N'APPROVED', N'SENT', N'PARTIALLY_RECEIVED', N'RECEIVED', N'CLOSED')), 0) AS PoDocuments,
                   ISNULL((SELECT SUM(ISNULL(fs.FinalValue, c.CurrentValue))
                           FROM ctr.Contract c
                           LEFT JOIN acp.FinalSettlement fs ON c.Status = N'LIQUIDATED' AND fs.ContractId = c.Id AND fs.Status = N'APPROVED' AND fs.IsDeleted = 0
                           WHERE c.ProjectId = p.Id AND c.IsDeleted = 0 AND c.Direction = N'COST'
                           AND c.Status IN (N'ACTIVE', N'SUSPENDED', N'COMPLETED', N'LIQUIDATED')), 0) AS ContractDocuments,
                   ISNULL((SELECT SUM(a.TotalAmount) FROM acp.Acceptance a WHERE a.ProjectId = p.Id AND a.IsDeleted = 0 AND a.Status = N'APPROVED'
                           AND a.ContractId IS NOT NULL), 0) AS AcceptanceDocuments,
                   ISNULL((SELECT SUM(o.Amount) FROM pay.PaymentOrder o JOIN fin.Payable py ON py.Id = o.PayableId
                           WHERE py.ProjectId = p.Id AND o.Status = N'CONFIRMED' AND o.IsDeleted = 0), 0) AS PaymentDocuments,
                   ISNULL((SELECT SUM(sl.ValueOut - sl.ValueIn) FROM inv.StockLedger sl
                           JOIN inv.StockDocumentLine dl ON dl.Id = sl.DocumentLineId JOIN inv.StockDocument d ON d.Id = dl.DocumentId
                           WHERE d.ProjectId = p.Id AND d.Status = N'POSTED'
                             AND d.DocType IN (N'ISSUE', N'RETURN_FROM_SITE', N'DAMAGE', N'ADJUSTMENT')), 0) AS StockDocuments,
                   ISNULL((SELECT SUM(oc.Amount) FROM eqp.OperatingCost oc WHERE oc.ProjectId = p.Id AND NOT EXISTS (SELECT 1 FROM fin.ProjectLedger r
                           WHERE r.SourceType = N'EQUIPMENT' AND r.SourceId = oc.Id AND r.ReversalOfId IS NOT NULL)), 0) AS EquipmentDocuments
            FROM prj.Project p JOIN core.Currency cu ON cu.Id = p.CurrencyId WHERE p.TenantId = @tenantId AND p.Id = @projectId;

            SELECT e.Category, e.Stage, e.SourceType, SUM(e.Amount) AS Amount, COUNT(*) AS Entries, SUM(ISNULL(e.FxAmount, e.Amount)) AS DocAmount
            FROM fin.ProjectLedger e WHERE e.TenantId = @tenantId AND e.ProjectId = @projectId
            GROUP BY e.Category, e.Stage, e.SourceType ORDER BY e.Category, e.Stage, e.SourceType;
            """, new { tenantId, projectId });
        var h = await g.ReadFirstAsync<Head>();
        var by = (await g.ReadAsync<LedgerSourceTotal>()).ToList();
        decimal Sum(string cat, string? stage = null, params string[] sources) =>
            by.Where(x => x.Category == cat && (stage is null || x.Stage == stage) && (sources.Length == 0 || sources.Contains(x.SourceType))).Sum(x => x.Amount);
        // reconciliation with the documents: in the documents' own currencies (V059 – a converted posting compares by its original amount)
        decimal Doc(string cat, string stage, params string[] sources) =>
            by.Where(x => x.Category == cat && x.Stage == stage && sources.Contains(x.SourceType)).Sum(x => x.DocAmount);
        var committed = Sum("COST", "COMMITTED");
        var poLedger = Doc("COST", "COMMITTED", "PO", "PO_SETTLEMENT"); // V104: settlement brings the order's commitment to its settled value
        var contractLedger = Doc("COST", "COMMITTED", "CONTRACT", "VARIATION", "SETTLEMENT");
        var acceptanceLedger = Doc("COST", "INCURRED", "ACCEPTANCE") + Doc("REVENUE", "INCURRED", "ACCEPTANCE");
        var paymentLedger = Doc("COST", "SETTLED", "PAYMENT");
        var stockLedger = Sum("COST", "INCURRED", "STOCK");
        var equipmentLedger = Sum("COST", "INCURRED", "EQUIPMENT");
        return new ProjectCostSummary(projectId, h.CurrencyCode, h.BudgetAmount, h.ContractValue, committed, Sum("COST", "INCURRED"), Sum("COST", "SETTLED"),
            Sum("REVENUE", "COMMITTED"), h.BudgetAmount - committed, poLedger, h.PoDocuments, contractLedger, h.ContractDocuments,
            poLedger == h.PoDocuments, contractLedger == h.ContractDocuments, stockLedger, h.StockDocuments, equipmentLedger, h.EquipmentDocuments,
            stockLedger == h.StockDocuments, equipmentLedger == h.EquipmentDocuments, Sum("REVENUE", "INCURRED"), Sum("REVENUE", "SETTLED"),
            acceptanceLedger, h.AcceptanceDocuments, acceptanceLedger == h.AcceptanceDocuments, paymentLedger, h.PaymentDocuments,
            paymentLedger == h.PaymentDocuments, by);
    }
}

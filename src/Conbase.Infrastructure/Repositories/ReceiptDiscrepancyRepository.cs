using Conbase.Application.Abstractions;
using Conbase.Application.Inventory;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

public sealed class ReceiptDiscrepancyRepository(IDbSession db) : RepositoryBase(db), IReceiptDiscrepancyRepository
{
    private static readonly Dictionary<string, string> Sorts = new()
    {
        ["discrepancyNo"] = "d.DiscrepancyNo", ["recordDate"] = "d.RecordDate", ["status"] = "d.Status", ["poNo"] = "po.PoNo", ["partnerName"] = "pt.PartnerName",
    };

    public async Task<PagedResult<DiscrepancyListItem>> ListAsync(long tenantId, long companyId, DiscrepancyQuery q, ProjectScope scope, long userId)
    {
        var where = $"""
            d.TenantId = @tenantId AND d.CompanyId = @companyId AND d.IsDeleted = 0 AND p.IsDeleted = 0
            AND (@projectId IS NULL OR d.ProjectId = @projectId) AND (@poId IS NULL OR d.PoId = @poId) AND (@status IS NULL OR d.Status = @status)
            AND (@search IS NULL OR d.DiscrepancyNo LIKE @search OR po.PoNo LIKE @search OR pt.PartnerName LIKE @search OR d.DeliveryNoteNo LIKE @search)
            AND {ScopeSql.ProjectPredicate}
            """;
        const string from = """
            FROM inv.ReceiptDiscrepancy d JOIN prj.Project p ON p.Id = d.ProjectId JOIN pur.PurchaseOrder po ON po.Id = d.PoId
            JOIN core.Partner pt ON pt.Id = d.PartnerId LEFT JOIN inv.Warehouse w ON w.Id = d.WarehouseId LEFT JOIN core.AppUser cb ON cb.Id = d.CreatedBy
            """;
        var p = ScopeSql.Params(scope, userId, new { tenantId, companyId, projectId = q.ProjectId, poId = q.PoId, status = q.Status, search = Like(q.Search),
            q.Offset, q.PageSize });
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {from} WHERE {where}", p);
        var order = q.Sort is null || !Sorts.ContainsKey(q.Sort) ? "d.CreatedAt DESC" : q.ResolveSort(Sorts, "d.Id");
        var items = await QueryAsync<DiscrepancyListItem>($"""
            SELECT d.Id, d.DiscrepancyNo, d.PoId, po.PoNo, d.ProjectId, p.ProjectCode, p.ProjectName, d.PartnerId, pt.PartnerName, w.WarehouseName, d.RecordDate,
                   (SELECT COUNT(*) FROM inv.ReceiptDiscrepancyLine x WHERE x.DiscrepancyId = d.Id) AS Lines,
                   ISNULL((SELECT SUM(x.DiscountAmount) FROM inv.ReceiptDiscrepancyLine x WHERE x.DiscrepancyId = d.Id), 0) AS DiscountAmount,
                   d.Status, d.CreatedAt, cb.FullName AS CreatedByName
            {from} WHERE {where} ORDER BY {order}, d.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<DiscrepancyListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<DiscrepancyHeadRow?> HeadAsync(long tenantId, long companyId, long id, bool forUpdate = false) =>
        FirstAsync<DiscrepancyHeadRow?>($"""
            SELECT d.Id, d.CompanyId, d.DiscrepancyNo, d.PoId, po.PoNo, d.ProjectId, d.Status, d.CreatedBy, po.CreatedBy AS PoCreatedBy
            FROM inv.ReceiptDiscrepancy d {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} JOIN pur.PurchaseOrder po ON po.Id = d.PoId
            WHERE d.TenantId = @tenantId AND d.CompanyId = @companyId AND d.Id = @id AND d.IsDeleted = 0
            """, new { tenantId, companyId, id });

    public async Task<DiscrepancyDetail?> GetAsync(long tenantId, long id)
    {
        using var g = await MultiAsync($"""
            SELECT d.Id, d.DiscrepancyNo, d.PoId, po.PoNo, d.StockDocumentId, sd.DocNo AS StockDocNo, d.ProjectId, p.ProjectCode, p.ProjectName, d.PartnerId,
                   pt.PartnerName, d.WarehouseId, w.WarehouseName, d.RecordDate, d.DeliveryNoteNo, d.SupplierRepName, d.Note, d.Status, d.ConfirmedAt,
                   cu.FullName AS ConfirmedByName, d.ResolvedAt, ru.FullName AS ResolvedByName, d.ResolutionNote, d.CancelReason,
                   {RowVersionB64("d.RowVersion")} AS RowVersion, d.CreatedAt, d.CreatedBy, cb.FullName AS CreatedByName
            FROM inv.ReceiptDiscrepancy d JOIN prj.Project p ON p.Id = d.ProjectId JOIN pur.PurchaseOrder po ON po.Id = d.PoId
            JOIN core.Partner pt ON pt.Id = d.PartnerId LEFT JOIN inv.Warehouse w ON w.Id = d.WarehouseId LEFT JOIN inv.StockDocument sd ON sd.Id = d.StockDocumentId
            LEFT JOIN core.AppUser cu ON cu.Id = d.ConfirmedBy LEFT JOIN core.AppUser ru ON ru.Id = d.ResolvedBy LEFT JOIN core.AppUser cb ON cb.Id = d.CreatedBy
            WHERE d.TenantId = @tenantId AND d.Id = @id AND d.IsDeleted = 0;

            SELECT l.Id, l.[LineNo], l.PoLineId, l.MaterialId, m.MaterialCode, m.MaterialName, u.UomCode, l.IssueType, l.OrderedQuantity, l.DeliveredQuantity,
                   l.ActualQuantity, l.AcceptedQuantity, l.IssueQuantity, l.UnitPrice, l.Resolution, l.DiscountAmount, l.Note
            FROM inv.ReceiptDiscrepancyLine l JOIN mat.Material m ON m.Id = l.MaterialId JOIN pur.PurchaseOrderLine pl ON pl.Id = l.PoLineId
            JOIN mat.Uom u ON u.Id = pl.UomId
            WHERE l.DiscrepancyId = @id ORDER BY l.[LineNo], l.Id;
            """, new { tenantId, id });
        var head = await g.ReadFirstOrDefaultAsync<DiscrepancyDetail>();
        if (head is null) return null;
        return head with { Lines = (await g.ReadAsync<DiscrepancyLineDto>()).ToList() };
    }

    public async Task<IReadOnlyList<DiscrepancyLineRow>> LinesAsync(long id) =>
        (await QueryAsync<DiscrepancyLineRow>("""
            SELECT l.Id, l.[LineNo], l.IssueType, l.IssueQuantity, l.UnitPrice, m.MaterialName
            FROM inv.ReceiptDiscrepancyLine l JOIN mat.Material m ON m.Id = l.MaterialId WHERE l.DiscrepancyId = @id ORDER BY l.[LineNo], l.Id
            """, new { id })).ToList();

    public Task<PoForDiscrepancy?> PoAsync(long tenantId, long companyId, long poId) =>
        FirstAsync<PoForDiscrepancy?>("""
            SELECT Id, CompanyId, PoNo, ProjectId, SupplierPartnerId AS PartnerId, Status FROM pur.PurchaseOrder
            WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @poId AND IsDeleted = 0
            """, new { tenantId, companyId, poId });

    public async Task<DiscrepancyPoInfo?> PoInfoAsync(long tenantId, long companyId, long poId)
    {
        using var g = await MultiAsync("""
            SELECT po.Id AS PoId, po.PoNo, po.ProjectId, p.ProjectName, po.SupplierPartnerId AS PartnerId, pt.PartnerName, po.Status, po.DeliveryWarehouseId
            FROM pur.PurchaseOrder po JOIN prj.Project p ON p.Id = po.ProjectId JOIN core.Partner pt ON pt.Id = po.SupplierPartnerId
            WHERE po.TenantId = @tenantId AND po.CompanyId = @companyId AND po.Id = @poId AND po.IsDeleted = 0;

            SELECT l.Id AS PoLineId, l.[LineNo], l.MaterialId, m.MaterialCode, m.MaterialName, u.UomCode, l.Quantity, l.ReceivedQuantity, l.ReturnedQuantity, l.UnitPrice
            FROM pur.PurchaseOrderLine l JOIN mat.Material m ON m.Id = l.MaterialId JOIN mat.Uom u ON u.Id = l.UomId
            WHERE l.PoId = @poId ORDER BY l.[LineNo], l.Id;
            """, new { tenantId, companyId, poId });
        var head = await g.ReadFirstOrDefaultAsync<DiscrepancyPoInfo>();
        if (head is null) return null;
        return head with { Lines = (await g.ReadAsync<DiscrepancyPoLine>()).ToList() };
    }

    public async Task<IReadOnlyList<PoLineForDiscrepancy>> PoLinesAsync(long poId) =>
        (await QueryAsync<PoLineForDiscrepancy>("SELECT Id, MaterialId, Quantity, UnitPrice FROM pur.PurchaseOrderLine WHERE PoId = @poId", new { poId })).ToList();

    public Task<StockDocForDiscrepancy?> StockDocAsync(long tenantId, long docId) =>
        FirstAsync<StockDocForDiscrepancy?>("""
            SELECT Id, CompanyId, PoId, DocType, WarehouseId, Status FROM inv.StockDocument WHERE TenantId = @tenantId AND Id = @docId AND IsDeleted = 0
            """, new { tenantId, docId });

    public async Task<bool> WarehouseUsableAsync(long tenantId, long companyId, long warehouseId) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM inv.Warehouse WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @warehouseId AND IsDeleted = 0 AND Status = N'ACTIVE'
            """, new { tenantId, companyId, warehouseId }) > 0;

    public Task<long> InsertAsync(long tenantId, long companyId, string no, DiscrepancyInput i, PoForDiscrepancy po, DateOnly date, long userId) =>
        ScalarAsync<long>("""
            INSERT inv.ReceiptDiscrepancy(TenantId, CompanyId, DiscrepancyNo, PoId, StockDocumentId, ProjectId, PartnerId, WarehouseId, RecordDate, DeliveryNoteNo,
                SupplierRepName, Note, Status, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @no, @poId, @StockDocumentId, @projectId, @partnerId, @WarehouseId, @date, @DeliveryNoteNo, @SupplierRepName, @Note,
                N'DRAFT', @userId)
            """, new { tenantId, companyId, no, poId = po.Id, i.StockDocumentId, projectId = po.ProjectId, partnerId = po.PartnerId, i.WarehouseId, date,
            i.DeliveryNoteNo, i.SupplierRepName, i.Note, userId });

    public async Task<bool> UpdateAsync(long id, DiscrepancyInput i, DateOnly date, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE inv.ReceiptDiscrepancy SET StockDocumentId = @StockDocumentId, WarehouseId = @WarehouseId, RecordDate = @date, DeliveryNoteNo = @DeliveryNoteNo,
                SupplierRepName = @SupplierRepName, Note = @Note, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND RowVersion = @rowVersion AND Status = N'DRAFT' AND IsDeleted = 0
            """, new { id, i.StockDocumentId, i.WarehouseId, date, i.DeliveryNoteNo, i.SupplierRepName, i.Note, rowVersion, userId }) == 1;

    public async Task ReplaceLinesAsync(long tenantId, long id, IReadOnlyList<CleanDiscrepancyLine> lines, long userId)
    {
        await ExecAsync("DELETE FROM inv.ReceiptDiscrepancyLine WHERE DiscrepancyId = @id", new { id });
        for (var n = 0; n < lines.Count; n++)
        {
            var l = lines[n];
            await ExecAsync("""
                INSERT inv.ReceiptDiscrepancyLine(TenantId, DiscrepancyId, [LineNo], PoLineId, MaterialId, IssueType, OrderedQuantity, DeliveredQuantity, ActualQuantity,
                    AcceptedQuantity, IssueQuantity, UnitPrice, Note, CreatedBy)
                VALUES (@tenantId, @id, @lineNo, @PoLineId, @MaterialId, @IssueType, @Ordered, @Delivered, @Actual, @Accepted, @Issue, @UnitPrice, @Note, @userId)
                """, new { tenantId, id, lineNo = n + 1, l.PoLineId, l.MaterialId, l.IssueType, l.Ordered, l.Delivered, l.Actual, l.Accepted, l.Issue, l.UnitPrice,
                l.Note, userId });
        }
    }

    public async Task<bool> SetStatusAsync(long id, string from, string to, long userId, string? note = null) =>
        await ExecAsync("""
            UPDATE inv.ReceiptDiscrepancy SET Status = @to, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId,
                ConfirmedAt = CASE WHEN @to = N'CONFIRMED' THEN sysutcdatetime() ELSE ConfirmedAt END,
                ConfirmedBy = CASE WHEN @to = N'CONFIRMED' THEN @userId ELSE ConfirmedBy END,
                ResolvedAt = CASE WHEN @to = N'RESOLVED' THEN sysutcdatetime() ELSE ResolvedAt END,
                ResolvedBy = CASE WHEN @to = N'RESOLVED' THEN @userId ELSE ResolvedBy END,
                ResolutionNote = CASE WHEN @to = N'RESOLVED' THEN @note ELSE ResolutionNote END,
                CancelReason = CASE WHEN @to = N'CANCELLED' THEN @note ELSE CancelReason END
            WHERE Id = @id AND Status = @from AND IsDeleted = 0
            """, new { id, from, to, userId, note }) == 1;

    public Task SetResolutionAsync(long lineId, string resolution, decimal discount, long userId) =>
        ExecAsync("""
            UPDATE inv.ReceiptDiscrepancyLine SET Resolution = @resolution, DiscountAmount = @discount, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @lineId
            """, new { lineId, resolution, discount, userId });

    public async Task<IReadOnlyList<long>> PurchasingContactsAsync(long poId) =>
        (await QueryAsync<long>("""
            SELECT po.CreatedBy FROM pur.PurchaseOrder po WHERE po.Id = @poId AND po.CreatedBy IS NOT NULL
            UNION
            SELECT pl.BuyerUserId FROM pur.PurchaseOrderLine ol JOIN pur.PurchasePlanLine pl ON pl.PrLineId = ol.PrLineId
            JOIN pur.PurchasePlan pp ON pp.Id = pl.PlanId
            WHERE ol.PoId = @poId AND pl.BuyerUserId IS NOT NULL AND pp.IsDeleted = 0 AND pp.Status IN (N'APPROVED', N'CLOSED')
            """, new { poId })).ToList();
}

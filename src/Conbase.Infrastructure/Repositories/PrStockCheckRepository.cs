using Conbase.Application.Abstractions;
using Conbase.Application.Purchasing;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Repositories;

public sealed class PrStockCheckRepository(IDbSession db) : RepositoryBase(db), IPrStockCheckRepository
{
    public async Task<IReadOnlyList<PrStockCheckItem>> TotalsAsync(long tenantId, long companyId, long projectId, IReadOnlyList<long> materialIds,
        long? excludePrId) =>
        (await QueryAsync<PrStockCheckItem>($"""
            SELECT m.Id AS MaterialId, m.MaterialCode, m.MaterialName, u.UomCode,
                   CAST(ISNULL(st.Site, 0) AS decimal(19,6)) AS SiteStock, CAST(ISNULL(st.Other, 0) AS decimal(19,6)) AS OtherStock,
                   CAST(ISNULL(oo.Qty, 0) AS decimal(19,6)) AS OnOrder, CAST(ISNULL(rq.Qty, 0) AS decimal(19,6)) AS Requested
            FROM mat.Material m JOIN mat.Uom u ON u.Id = m.BaseUomId
            OUTER APPLY (SELECT SUM(CASE WHEN w.ProjectId = @projectId THEN b.Quantity ELSE 0 END) AS Site,
                                SUM(CASE WHEN w.ProjectId = @projectId THEN 0 ELSE b.Quantity END) AS Other
                         FROM inv.StockBalance b JOIN inv.Warehouse w ON w.Id = b.WarehouseId
                         WHERE b.MaterialId = m.Id AND w.CompanyId = @companyId AND w.IsDeleted = 0 AND w.Status = N'ACTIVE' AND b.Quantity > 0) st
            OUTER APPLY (SELECT SUM(CASE WHEN pol.Quantity - (pol.ReceivedQuantity - pol.ReturnedQuantity) > 0
                                         THEN (pol.Quantity - (pol.ReceivedQuantity - pol.ReturnedQuantity)) * ISNULL(pol.BaseFactor, 1) ELSE 0 END) AS Qty
                         FROM pur.PurchaseOrderLine pol JOIN pur.PurchaseOrder po ON po.Id = pol.PoId
                         WHERE pol.MaterialId = m.Id AND po.ProjectId = @projectId AND po.CompanyId = @companyId AND po.IsDeleted = 0
                           AND po.Status IN (N'DRAFT', N'PENDING_APPROVAL', N'APPROVED', N'SENT', N'PARTIALLY_RECEIVED')) oo
            OUTER APPLY (SELECT SUM(CASE WHEN l.Quantity - r.Reserved - l.IssuedQuantity > 0 THEN l.Quantity - r.Reserved - l.IssuedQuantity ELSE 0 END) AS Qty
                         FROM pur.PurchaseRequestLine l JOIN pur.PurchaseRequest pr ON pr.Id = l.PrId
                         CROSS APPLY (SELECT {PurchaseSql.PrLineReserved} AS Reserved) r
                         WHERE l.MaterialId = m.Id AND pr.ProjectId = @projectId AND pr.CompanyId = @companyId AND pr.IsDeleted = 0
                           AND pr.Status IN (N'PENDING_APPROVAL', N'APPROVED', N'PARTIALLY_ORDERED')
                           AND (@excludePrId IS NULL OR pr.Id <> @excludePrId)) rq
            WHERE m.TenantId = @tenantId AND m.Id IN @materialIds
            ORDER BY m.MaterialCode
            """, new { tenantId, companyId, projectId, materialIds, excludePrId, excludePoId = (long?)null })).ToList();

    public async Task<IReadOnlyList<StockAtWarehouse>> WarehousesAsync(long tenantId, long companyId, IReadOnlyList<long> materialIds) =>
        (await QueryAsync<StockAtWarehouse>("""
            SELECT w.Id AS WarehouseId, w.WarehouseCode, w.WarehouseName, w.WarehouseType, w.ProjectId, p.ProjectCode, b.MaterialId,
                   CAST(SUM(b.Quantity) AS decimal(19,6)) AS Quantity
            FROM inv.StockBalance b JOIN inv.Warehouse w ON w.Id = b.WarehouseId LEFT JOIN prj.Project p ON p.Id = w.ProjectId
            WHERE w.TenantId = @tenantId AND w.CompanyId = @companyId AND w.IsDeleted = 0 AND w.Status = N'ACTIVE' AND b.MaterialId IN @materialIds AND b.Quantity > 0
            GROUP BY w.Id, w.WarehouseCode, w.WarehouseName, w.WarehouseType, w.ProjectId, p.ProjectCode, b.MaterialId
            """, new { tenantId, companyId, materialIds })).ToList();
}

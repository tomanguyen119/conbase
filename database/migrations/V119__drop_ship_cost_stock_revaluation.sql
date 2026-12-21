-- V119 (W2b-B – BAD-021, BAD-022) Hàng giao thẳng công trường ghi chi phí khi công trường xác nhận; chênh lệch giá của hàng còn tồn điều chỉnh giá trị tồn.
--  * pur.Delivery (đợt giao của đơn hàng – chứng từ có sẵn, không tạo loại chứng từ mới): DirectToSite = 1 khi đợt giao được công trường xác nhận là
--    giao thẳng (không qua kho); ConfirmedBy / ConfirmedAt: người / lúc xác nhận (quyền inv.stock.post theo dự án – người lập phiếu nhập kho).
--    Đợt giao thẳng không bao giờ có phiếu nhập kho (CHECK).
--  * pur.DeliveryLine.DirectQuantity: số lượng (đơn vị của đơn hàng) công trường xác nhận đã nhận giao thẳng. Chi phí thực hiện ghi ngay khi xác nhận
--    (nguồn sổ PO_DELIVERY, SourceId = đợt giao, SourceLineId = dòng đơn, theo đơn giá PO); phiếu nhập kho của phần đó bị từ chối.
--  * inv.StockDocument.DocType thêm REVALUATION: chứng từ điều chỉnh giá trị tồn (số lượng không đổi) do quyết toán đơn hàng sinh ra cho phần chênh lệch
--    giá của hàng còn tồn (BAD-022). Không người dùng nào lập tay.
--  * fin.fn_ProjectCostAllocated: dòng PO_DELIVERY kế thừa phân bổ WBS / CBS của đơn hàng như dòng PO_SETTLEMENT (V110).
-- Dữ liệu cũ không đổi (DirectToSite = 0, DirectQuantity NULL): chứng từ đã ghi sổ không bị ghi lại.
-- SQL Server 2014: chỉ ALTER TABLE / ALTER FUNCTION, không có cú pháp 2016+.
-- Rollback: database/rollback/V119__drop_ship_cost_stock_revaluation.down.sql.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'pur.Delivery', N'DirectToSite') IS NULL
    ALTER TABLE pur.Delivery ADD DirectToSite bit NOT NULL CONSTRAINT DF_pur_Delivery_DirectToSite DEFAULT (0);
GO
IF COL_LENGTH(N'pur.Delivery', N'ConfirmedBy') IS NULL
    ALTER TABLE pur.Delivery ADD ConfirmedBy bigint NULL;
GO
IF COL_LENGTH(N'pur.Delivery', N'ConfirmedAt') IS NULL
    ALTER TABLE pur.Delivery ADD ConfirmedAt datetime2(3) NULL;
GO
IF OBJECT_ID(N'pur.FK_pur_Delivery_ConfirmedBy', N'F') IS NULL
    ALTER TABLE pur.Delivery ADD CONSTRAINT FK_pur_Delivery_ConfirmedBy FOREIGN KEY (ConfirmedBy) REFERENCES core.AppUser (Id);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_Delivery_ConfirmedBy' AND object_id = OBJECT_ID(N'pur.Delivery'))
    CREATE NONCLUSTERED INDEX IX_pur_Delivery_ConfirmedBy ON pur.Delivery (ConfirmedBy) WHERE ConfirmedBy IS NOT NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_pur_Delivery_DirectToSite' AND parent_object_id = OBJECT_ID(N'pur.Delivery'))
    ALTER TABLE pur.Delivery ADD CONSTRAINT CK_pur_Delivery_DirectToSite
        CHECK (DirectToSite = 0 OR (StockDocumentId IS NULL AND Status = N'DELIVERED' AND ConfirmedAt IS NOT NULL));
GO
IF COL_LENGTH(N'pur.DeliveryLine', N'DirectQuantity') IS NULL
    ALTER TABLE pur.DeliveryLine ADD DirectQuantity decimal(19,6) NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_pur_DeliveryLine_DirectQuantity' AND parent_object_id = OBJECT_ID(N'pur.DeliveryLine'))
    ALTER TABLE pur.DeliveryLine ADD CONSTRAINT CK_pur_DeliveryLine_DirectQuantity CHECK (DirectQuantity IS NULL OR DirectQuantity > 0);
GO
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_inv_StockDocument_DocType' AND parent_object_id = OBJECT_ID(N'inv.StockDocument')
           AND definition NOT LIKE N'%REVALUATION%')
    ALTER TABLE inv.StockDocument DROP CONSTRAINT CK_inv_StockDocument_DocType;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_inv_StockDocument_DocType' AND parent_object_id = OBJECT_ID(N'inv.StockDocument'))
    ALTER TABLE inv.StockDocument ADD CONSTRAINT CK_inv_StockDocument_DocType CHECK ([DocType] IN (N'RECEIPT', N'ISSUE', N'TRANSFER_OUT', N'TRANSFER_IN',
        N'ADJUSTMENT', N'RETURN_TO_SUPPLIER', N'RETURN_FROM_SITE', N'DAMAGE', N'REVALUATION'));
GO
ALTER FUNCTION fin.fn_ProjectCostAllocated (@tenantId bigint, @projectId bigint, @decimals int)
RETURNS TABLE
AS RETURN
    WITH e AS (
        SELECT l.Id, l.Stage, l.SourceType, l.SourceId, l.SourceLineId, l.EntryDate, l.CostCodeId, l.WbsItemId, l.Amount, l.PartnerId,
               own.Id AS OwnId, own.SourceLineId AS OwnLineId, inh.Id AS InheritedId, po.Id AS PoAllocationId
        FROM fin.ProjectLedger l
        OUTER APPLY (SELECT TOP 1 a.Id, a.SourceLineId FROM fin.CostAllocation a
                     WHERE a.ProjectId = l.ProjectId AND a.SourceType = l.SourceType AND a.SourceId = l.SourceId AND a.Status = N'ACTIVE'
                       AND (a.SourceLineId IS NULL OR a.SourceLineId = l.SourceLineId)
                     ORDER BY CASE WHEN a.SourceLineId IS NULL THEN 1 ELSE 0 END) own
        OUTER APPLY (SELECT TOP 1 a.Id FROM fin.CostAllocation a
                     WHERE l.SourceType IN (N'ACCEPTANCE', N'VARIATION', N'SETTLEMENT') AND a.ProjectId = l.ProjectId AND a.SourceType = N'CONTRACT'
                       AND a.Status = N'ACTIVE' AND a.SourceLineId IS NULL
                       AND a.SourceId = CASE l.SourceType
                             WHEN N'ACCEPTANCE' THEN (SELECT x.ContractId FROM acp.Acceptance x WHERE x.Id = l.SourceId)
                             WHEN N'VARIATION' THEN (SELECT x.ContractId FROM ctr.Variation x WHERE x.Id = l.SourceId)
                             WHEN N'SETTLEMENT' THEN (SELECT x.ContractId FROM acp.FinalSettlement x WHERE x.Id = l.SourceId) END) inh
        -- V110: a settlement row of a purchase order (PO_SETTLEMENT, SourceId = order, SourceLineId = order line / −adjustment / 0) follows the order's
        -- split as the order's own entries do: the split of the same order line first, then the order's document split
        -- V119: so does a drop-ship confirmation row (PO_DELIVERY, SourceId = delivery of the order, SourceLineId = order line)
        OUTER APPLY (SELECT TOP 1 a.Id FROM fin.CostAllocation a
                     WHERE l.SourceType IN (N'PO_SETTLEMENT', N'PO_DELIVERY') AND a.ProjectId = l.ProjectId AND a.SourceType = N'PO'
                       AND a.SourceId = CASE WHEN l.SourceType = N'PO_DELIVERY' THEN (SELECT x.PoId FROM pur.Delivery x WHERE x.Id = l.SourceId) ELSE l.SourceId END
                       AND a.Status = N'ACTIVE' AND (a.SourceLineId IS NULL OR a.SourceLineId = l.SourceLineId)
                     ORDER BY CASE WHEN a.SourceLineId IS NULL THEN 1 ELSE 0 END) po
        WHERE l.TenantId = @tenantId AND l.ProjectId = @projectId AND l.Category = N'COST' AND l.Stage IN (N'COMMITTED', N'INCURRED')
    ), b AS (
        SELECT e.*, COALESCE(e.OwnId, CASE WHEN e.WbsItemId IS NULL THEN COALESCE(e.InheritedId, e.PoAllocationId) END) AS AllocationId,
               CASE WHEN e.OwnLineId IS NOT NULL THEN N'LINE' WHEN e.OwnId IS NOT NULL THEN N'OWN' WHEN e.WbsItemId IS NOT NULL THEN N'DOCUMENT'
                    WHEN e.InheritedId IS NOT NULL THEN N'CONTRACT' WHEN e.PoAllocationId IS NOT NULL THEN N'PO' ELSE N'NONE' END AS Basis
        FROM e
    ), s AS (
        SELECT b.Id, b.Stage, b.SourceType, b.SourceId, b.SourceLineId, b.EntryDate, b.PartnerId, b.Amount, b.Basis, b.AllocationId,
               COALESCE(al.WbsItemId, b.WbsItemId) AS WbsItemId, COALESCE(al.CostCodeId, b.CostCodeId) AS CostCodeId,
               ROUND(b.Amount * al.BasisValue / SUM(al.BasisValue) OVER (PARTITION BY b.Id), @decimals) AS Share,
               ROW_NUMBER() OVER (PARTITION BY b.Id ORDER BY al.SortOrder DESC, al.Id DESC) AS RevRn
        FROM b JOIN fin.CostAllocationLine al ON al.AllocationId = b.AllocationId
    )
    SELECT s.Id AS EntryId, s.Stage, s.SourceType, s.SourceId, s.SourceLineId, s.EntryDate, s.PartnerId, s.WbsItemId, s.CostCodeId, s.Basis, s.AllocationId,
           CAST(CASE WHEN s.RevRn = 1 THEN s.Amount - (SUM(s.Share) OVER (PARTITION BY s.Id) - s.Share) ELSE s.Share END AS decimal(19,4)) AS Amount
    FROM s
    UNION ALL
    SELECT b.Id, b.Stage, b.SourceType, b.SourceId, b.SourceLineId, b.EntryDate, b.PartnerId, b.WbsItemId, b.CostCodeId, b.Basis, NULL, b.Amount
    FROM b WHERE b.AllocationId IS NULL;
GO

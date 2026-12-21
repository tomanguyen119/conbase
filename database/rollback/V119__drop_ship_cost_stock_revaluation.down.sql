-- Rollback V119 (W2b-B): hàng giao thẳng xác nhận tại công trường, chứng từ điều chỉnh giá trị tồn (REVALUATION).
-- Bị từ chối khi đã có dữ liệu mới: đợt giao xác nhận giao thẳng, dòng sổ chi phí PO_DELIVERY hoặc chứng từ REVALUATION – gỡ cột / loại chứng từ khi đó
-- làm mất căn cứ của chi phí đã ghi và của giá trị tồn kho (inv.StockLedger). Không tự xóa dữ liệu nghiệp vụ.
-- fin.fn_ProjectCostAllocated trở lại định nghĩa của V110 (nguyên văn). Chạy bằng tài khoản migration: sqlcmd -b -I -i V119__drop_ship_cost_stock_revaluation.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF COL_LENGTH(N'pur.Delivery', N'DirectToSite') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM pur.Delivery WHERE DirectToSite = 1 OR ConfirmedAt IS NOT NULL)
        THROW 50119, N''V119 rollback refused: drop-ship deliveries were confirmed (pur.Delivery.DirectToSite).'', 1;');
IF COL_LENGTH(N'pur.DeliveryLine', N'DirectQuantity') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM pur.DeliveryLine WHERE DirectQuantity IS NOT NULL)
        THROW 50119, N''V119 rollback refused: drop-ship quantities exist (pur.DeliveryLine.DirectQuantity).'', 1;');
IF EXISTS (SELECT 1 FROM fin.ProjectLedger WHERE SourceType = N'PO_DELIVERY')
    THROW 50119, N'V119 rollback refused: project ledger rows of source PO_DELIVERY exist.', 1;
IF EXISTS (SELECT 1 FROM inv.StockDocument WHERE DocType = N'REVALUATION')
    THROW 50119, N'V119 rollback refused: stock revaluation documents exist (inv.StockDocument.DocType = REVALUATION).', 1;
-- Guards and changes are one batch: a refused guard stops the batch even when the script is run without sqlcmd -b.
BEGIN TRANSACTION;
IF OBJECT_ID(N'inv.CK_inv_StockDocument_DocType', N'C') IS NOT NULL ALTER TABLE inv.StockDocument DROP CONSTRAINT CK_inv_StockDocument_DocType;
ALTER TABLE inv.StockDocument ADD CONSTRAINT CK_inv_StockDocument_DocType CHECK ([DocType] IN (N'RECEIPT', N'ISSUE', N'TRANSFER_OUT', N'TRANSFER_IN',
    N'ADJUSTMENT', N'RETURN_TO_SUPPLIER', N'RETURN_FROM_SITE', N'DAMAGE'));
IF OBJECT_ID(N'pur.CK_pur_DeliveryLine_DirectQuantity', N'C') IS NOT NULL ALTER TABLE pur.DeliveryLine DROP CONSTRAINT CK_pur_DeliveryLine_DirectQuantity;
IF COL_LENGTH(N'pur.DeliveryLine', N'DirectQuantity') IS NOT NULL ALTER TABLE pur.DeliveryLine DROP COLUMN DirectQuantity;
IF OBJECT_ID(N'pur.CK_pur_Delivery_DirectToSite', N'C') IS NOT NULL ALTER TABLE pur.Delivery DROP CONSTRAINT CK_pur_Delivery_DirectToSite;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_Delivery_ConfirmedBy' AND object_id = OBJECT_ID(N'pur.Delivery'))
    DROP INDEX IX_pur_Delivery_ConfirmedBy ON pur.Delivery;
IF OBJECT_ID(N'pur.FK_pur_Delivery_ConfirmedBy', N'F') IS NOT NULL ALTER TABLE pur.Delivery DROP CONSTRAINT FK_pur_Delivery_ConfirmedBy;
IF COL_LENGTH(N'pur.Delivery', N'ConfirmedAt') IS NOT NULL ALTER TABLE pur.Delivery DROP COLUMN ConfirmedAt;
IF COL_LENGTH(N'pur.Delivery', N'ConfirmedBy') IS NOT NULL ALTER TABLE pur.Delivery DROP COLUMN ConfirmedBy;
IF OBJECT_ID(N'pur.DF_pur_Delivery_DirectToSite', N'D') IS NOT NULL ALTER TABLE pur.Delivery DROP CONSTRAINT DF_pur_Delivery_DirectToSite;
IF COL_LENGTH(N'pur.Delivery', N'DirectToSite') IS NOT NULL ALTER TABLE pur.Delivery DROP COLUMN DirectToSite;
-- fin.fn_ProjectCostAllocated back to its V110 definition (verbatim; ALTER – SQL Server 2014)
EXEC (N'ALTER FUNCTION fin.fn_ProjectCostAllocated (@tenantId bigint, @projectId bigint, @decimals int)
RETURNS TABLE
AS RETURN
    WITH e AS (
        SELECT l.Id, l.Stage, l.SourceType, l.SourceId, l.SourceLineId, l.EntryDate, l.CostCodeId, l.WbsItemId, l.Amount, l.PartnerId,
               own.Id AS OwnId, own.SourceLineId AS OwnLineId, inh.Id AS InheritedId, po.Id AS PoAllocationId
        FROM fin.ProjectLedger l
        OUTER APPLY (SELECT TOP 1 a.Id, a.SourceLineId FROM fin.CostAllocation a
                     WHERE a.ProjectId = l.ProjectId AND a.SourceType = l.SourceType AND a.SourceId = l.SourceId AND a.Status = N''ACTIVE''
                       AND (a.SourceLineId IS NULL OR a.SourceLineId = l.SourceLineId)
                     ORDER BY CASE WHEN a.SourceLineId IS NULL THEN 1 ELSE 0 END) own
        OUTER APPLY (SELECT TOP 1 a.Id FROM fin.CostAllocation a
                     WHERE l.SourceType IN (N''ACCEPTANCE'', N''VARIATION'', N''SETTLEMENT'') AND a.ProjectId = l.ProjectId AND a.SourceType = N''CONTRACT''
                       AND a.Status = N''ACTIVE'' AND a.SourceLineId IS NULL
                       AND a.SourceId = CASE l.SourceType
                             WHEN N''ACCEPTANCE'' THEN (SELECT x.ContractId FROM acp.Acceptance x WHERE x.Id = l.SourceId)
                             WHEN N''VARIATION'' THEN (SELECT x.ContractId FROM ctr.Variation x WHERE x.Id = l.SourceId)
                             WHEN N''SETTLEMENT'' THEN (SELECT x.ContractId FROM acp.FinalSettlement x WHERE x.Id = l.SourceId) END) inh
        -- V110: a settlement row of a purchase order (PO_SETTLEMENT, SourceId = order, SourceLineId = order line / −adjustment / 0) follows the order''s
        -- split as the order''s own entries do: the split of the same order line first, then the order''s document split
        OUTER APPLY (SELECT TOP 1 a.Id FROM fin.CostAllocation a
                     WHERE l.SourceType = N''PO_SETTLEMENT'' AND a.ProjectId = l.ProjectId AND a.SourceType = N''PO'' AND a.SourceId = l.SourceId
                       AND a.Status = N''ACTIVE'' AND (a.SourceLineId IS NULL OR a.SourceLineId = l.SourceLineId)
                     ORDER BY CASE WHEN a.SourceLineId IS NULL THEN 1 ELSE 0 END) po
        WHERE l.TenantId = @tenantId AND l.ProjectId = @projectId AND l.Category = N''COST'' AND l.Stage IN (N''COMMITTED'', N''INCURRED'')
    ), b AS (
        SELECT e.*, COALESCE(e.OwnId, CASE WHEN e.WbsItemId IS NULL THEN COALESCE(e.InheritedId, e.PoAllocationId) END) AS AllocationId,
               CASE WHEN e.OwnLineId IS NOT NULL THEN N''LINE'' WHEN e.OwnId IS NOT NULL THEN N''OWN'' WHEN e.WbsItemId IS NOT NULL THEN N''DOCUMENT''
                    WHEN e.InheritedId IS NOT NULL THEN N''CONTRACT'' WHEN e.PoAllocationId IS NOT NULL THEN N''PO'' ELSE N''NONE'' END AS Basis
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
    FROM b WHERE b.AllocationId IS NULL;');
DELETE dbo.SchemaVersion WHERE Version = 119;
COMMIT;
GO

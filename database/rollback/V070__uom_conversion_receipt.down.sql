-- Rollback V070: order unit of purchase order lines, entry unit of stock document lines, tenant-scoped unique key of mat.UomConversion.
-- Refused (THROW 50070) while a stock line was entered in another unit: without the columns, the order quantities received in that unit could no
-- longer be traced back and a return would count base units against the order. Decide with the users first.
-- Refused too while two tenants declare the same conversion (the old key without TenantId cannot hold them); remove one first.
-- Back up first; run as the migration login; delete the V070 row from dbo.SchemaVersion; redeploy the application version before V070.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF COL_LENGTH(N'inv.StockDocumentLine', N'EntryUomId') IS NOT NULL
   AND EXISTS (SELECT 1 FROM inv.StockDocumentLine WHERE EntryUomId IS NOT NULL)
    THROW 50070, N'V070 rollback refused: stock lines entered in a non-base unit exist (inv.StockDocumentLine.EntryUomId).', 1;
GO
IF COL_LENGTH(N'pur.PurchaseOrderLine', N'BaseFactor') IS NOT NULL
   AND EXISTS (SELECT 1 FROM pur.PurchaseOrderLine WHERE BaseFactor IS NOT NULL)
    THROW 50070, N'V070 rollback refused: purchase order lines ordered in a non-base unit exist (pur.PurchaseOrderLine.BaseFactor).', 1;
GO
IF EXISTS (SELECT 1 FROM mat.UomConversion GROUP BY MaterialId, FromUomId, ToUomId HAVING COUNT(*) > 1)
    THROW 50070, N'V070 rollback refused: the same conversion is declared by more than one tenant (mat.UomConversion).', 1;
GO
BEGIN TRANSACTION;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_inv_StockDocumentLine_EntryUomId' AND object_id = OBJECT_ID(N'inv.StockDocumentLine'))
    DROP INDEX IX_inv_StockDocumentLine_EntryUomId ON inv.StockDocumentLine;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_mat_UomConversion_MaterialId' AND object_id = OBJECT_ID(N'mat.UomConversion'))
    DROP INDEX IX_mat_UomConversion_MaterialId ON mat.UomConversion;
IF OBJECT_ID(N'inv.CK_inv_StockDocumentLine_Entry', N'C') IS NOT NULL ALTER TABLE inv.StockDocumentLine DROP CONSTRAINT CK_inv_StockDocumentLine_Entry;
IF OBJECT_ID(N'inv.FK_inv_StockDocumentLine_EntryUomId', N'F') IS NOT NULL ALTER TABLE inv.StockDocumentLine DROP CONSTRAINT FK_inv_StockDocumentLine_EntryUomId;
IF COL_LENGTH(N'inv.StockDocumentLine', N'EntryUomId') IS NOT NULL ALTER TABLE inv.StockDocumentLine DROP COLUMN EntryUomId, EntryQuantity, ConversionFactor;
IF OBJECT_ID(N'pur.CK_pur_PurchaseOrderLine_BaseFactor', N'C') IS NOT NULL ALTER TABLE pur.PurchaseOrderLine DROP CONSTRAINT CK_pur_PurchaseOrderLine_BaseFactor;
IF COL_LENGTH(N'pur.PurchaseOrderLine', N'BaseFactor') IS NOT NULL ALTER TABLE pur.PurchaseOrderLine DROP COLUMN BaseFactor;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_mat_UomConversion_1' AND object_id = OBJECT_ID(N'mat.UomConversion'))
    DROP INDEX UX_mat_UomConversion_1 ON mat.UomConversion;
CREATE UNIQUE NONCLUSTERED INDEX UX_mat_UomConversion_1 ON mat.UomConversion (MaterialId, FromUomId, ToUomId);
COMMIT;
GO

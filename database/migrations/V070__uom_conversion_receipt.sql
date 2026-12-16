-- V070 Inventory (group D item 12): receive a purchase-order line ordered in a unit other than the material's base unit.
--   1. inv.StockDocumentLine.EntryUomId / EntryQuantity / ConversionFactor: the unit and quantity the line was entered in (the order's unit) and the factor
--      used (1 entry unit = ConversionFactor base units). Quantity / BaseQuantity / UomId keep meaning the base unit, so balances, the stock ledger,
--      reports and costing are unchanged. All three NULL = entered in the base unit (every line before V070).
--   2. mat.UomConversion: the unique key now includes TenantId (before, two tenants could not both declare a tenant-wide KG→TAN); conversions are managed
--      from the material catalog (api/materials/uom-conversions).
--   3. pur.PurchaseOrderLine.BaseFactor: a free order line (not from a request, award or framework contract) may be ordered in another unit of the
--      material; BaseFactor = base units in one order unit, fixed when the order is saved (NULL = the base unit, as every line before V070). Receipts
--      use it, so changing a declared conversion later does not change open orders.
-- No data is written. Rollback: database/rollback/V070__uom_conversion_receipt.down.sql.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF COL_LENGTH(N'inv.StockDocumentLine', N'EntryUomId') IS NULL
    ALTER TABLE inv.StockDocumentLine ADD EntryUomId bigint NULL, EntryQuantity decimal(19,6) NULL, ConversionFactor decimal(28,10) NULL;
GO
IF OBJECT_ID(N'inv.FK_inv_StockDocumentLine_EntryUomId', N'F') IS NULL
    ALTER TABLE inv.StockDocumentLine ADD CONSTRAINT FK_inv_StockDocumentLine_EntryUomId FOREIGN KEY (EntryUomId) REFERENCES mat.Uom(Id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_inv_StockDocumentLine_EntryUomId' AND object_id = OBJECT_ID(N'inv.StockDocumentLine'))
    CREATE NONCLUSTERED INDEX IX_inv_StockDocumentLine_EntryUomId ON inv.StockDocumentLine (EntryUomId) WHERE EntryUomId IS NOT NULL;
IF OBJECT_ID(N'inv.CK_inv_StockDocumentLine_Entry', N'C') IS NULL
    ALTER TABLE inv.StockDocumentLine ADD CONSTRAINT CK_inv_StockDocumentLine_Entry CHECK (
        (EntryUomId IS NULL AND EntryQuantity IS NULL AND ConversionFactor IS NULL)
        OR (EntryUomId IS NOT NULL AND EntryQuantity IS NOT NULL AND ConversionFactor > 0 AND EntryUomId <> UomId));
GO

IF COL_LENGTH(N'pur.PurchaseOrderLine', N'BaseFactor') IS NULL
    ALTER TABLE pur.PurchaseOrderLine ADD BaseFactor decimal(28,10) NULL;
GO
IF OBJECT_ID(N'pur.CK_pur_PurchaseOrderLine_BaseFactor', N'C') IS NULL
    ALTER TABLE pur.PurchaseOrderLine ADD CONSTRAINT CK_pur_PurchaseOrderLine_BaseFactor CHECK (BaseFactor IS NULL OR BaseFactor > 0);
GO

IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_mat_UomConversion_1' AND object_id = OBJECT_ID(N'mat.UomConversion'))
   AND NOT EXISTS (SELECT 1 FROM sys.index_columns ic JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
                   JOIN sys.indexes i ON i.object_id = ic.object_id AND i.index_id = ic.index_id
                   WHERE i.name = N'UX_mat_UomConversion_1' AND i.object_id = OBJECT_ID(N'mat.UomConversion') AND c.name = N'TenantId')
    DROP INDEX UX_mat_UomConversion_1 ON mat.UomConversion;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_mat_UomConversion_1' AND object_id = OBJECT_ID(N'mat.UomConversion'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_mat_UomConversion_1 ON mat.UomConversion (TenantId, MaterialId, FromUomId, ToUomId);
-- the material's foreign key keeps an index of its own (it led the old unique key)
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_mat_UomConversion_MaterialId' AND object_id = OBJECT_ID(N'mat.UomConversion'))
    CREATE NONCLUSTERED INDEX IX_mat_UomConversion_MaterialId ON mat.UomConversion (MaterialId);
GO

-- Rollback V112 (đề nghị cấp vật tư từ kho, giữ chỗ tồn kho, phiếu xuất theo đề nghị).
-- Bị từ chối khi đã có đề nghị cấp vật tư (RequestType = STOCK_ISSUE) hoặc phiếu kho tham chiếu đề nghị: gỡ cột khi đó làm mất liên kết
-- đề nghị ↔ phiếu xuất và để lại giữ chỗ tồn kho (inv.StockBalance.ReservedQuantity) không ai nhả được.
-- Xử lý trước: đóng / hủy các đề nghị cấp vật tư (nhả giữ chỗ), rồi xóa dữ liệu theo quy trình của doanh nghiệp.
-- Guards and changes are one batch: a refused guard stops the batch even when the script is run without sqlcmd -b.
-- Run with the migration login: sqlcmd -b -I -i V112__stock_issue_request.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF COL_LENGTH(N'pur.PurchaseRequest', N'RequestType') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM pur.PurchaseRequest WHERE RequestType <> N''PURCHASE'')
        THROW 50112, N''V112 rollback refused: stock issue requests exist (pur.PurchaseRequest.RequestType = STOCK_ISSUE).'', 1;');
IF COL_LENGTH(N'inv.StockDocument', N'PurchaseRequestId') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM inv.StockDocument WHERE PurchaseRequestId IS NOT NULL)
        THROW 50112, N''V112 rollback refused: stock documents reference a request (inv.StockDocument.PurchaseRequestId).'', 1;');
IF EXISTS (SELECT 1 FROM inv.StockBalance WHERE ReservedQuantity <> 0)
    THROW 50112, N'V112 rollback refused: stock is reserved (inv.StockBalance.ReservedQuantity).', 1;
BEGIN TRANSACTION;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_inv_StockDocumentLine_PrLineId' AND object_id = OBJECT_ID(N'inv.StockDocumentLine'))
    DROP INDEX IX_inv_StockDocumentLine_PrLineId ON inv.StockDocumentLine;
IF OBJECT_ID(N'inv.FK_inv_StockDocumentLine_PrLineId', N'F') IS NOT NULL ALTER TABLE inv.StockDocumentLine DROP CONSTRAINT FK_inv_StockDocumentLine_PrLineId;
IF COL_LENGTH(N'inv.StockDocumentLine', N'PrLineId') IS NOT NULL ALTER TABLE inv.StockDocumentLine DROP COLUMN PrLineId;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_inv_StockDocument_PurchaseRequestId' AND object_id = OBJECT_ID(N'inv.StockDocument'))
    DROP INDEX IX_inv_StockDocument_PurchaseRequestId ON inv.StockDocument;
IF OBJECT_ID(N'inv.FK_inv_StockDocument_PurchaseRequestId', N'F') IS NOT NULL ALTER TABLE inv.StockDocument DROP CONSTRAINT FK_inv_StockDocument_PurchaseRequestId;
IF COL_LENGTH(N'inv.StockDocument', N'PurchaseRequestId') IS NOT NULL ALTER TABLE inv.StockDocument DROP COLUMN PurchaseRequestId;
IF OBJECT_ID(N'pur.CK_pur_PurchaseRequestLine_Issue', N'C') IS NOT NULL ALTER TABLE pur.PurchaseRequestLine DROP CONSTRAINT CK_pur_PurchaseRequestLine_Issue;
IF OBJECT_ID(N'pur.DF_pur_PurchaseRequestLine_StockReservedQuantity', N'D') IS NOT NULL
    ALTER TABLE pur.PurchaseRequestLine DROP CONSTRAINT DF_pur_PurchaseRequestLine_StockReservedQuantity;
IF COL_LENGTH(N'pur.PurchaseRequestLine', N'StockReservedQuantity') IS NOT NULL ALTER TABLE pur.PurchaseRequestLine DROP COLUMN StockReservedQuantity;
IF OBJECT_ID(N'pur.DF_pur_PurchaseRequestLine_IssuedQuantity', N'D') IS NOT NULL
    ALTER TABLE pur.PurchaseRequestLine DROP CONSTRAINT DF_pur_PurchaseRequestLine_IssuedQuantity;
IF COL_LENGTH(N'pur.PurchaseRequestLine', N'IssuedQuantity') IS NOT NULL ALTER TABLE pur.PurchaseRequestLine DROP COLUMN IssuedQuantity;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_PurchaseRequest_WbsItemId' AND object_id = OBJECT_ID(N'pur.PurchaseRequest'))
    DROP INDEX IX_pur_PurchaseRequest_WbsItemId ON pur.PurchaseRequest;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_PurchaseRequest_SupplyWarehouseId' AND object_id = OBJECT_ID(N'pur.PurchaseRequest'))
    DROP INDEX IX_pur_PurchaseRequest_SupplyWarehouseId ON pur.PurchaseRequest;
IF OBJECT_ID(N'pur.FK_pur_PurchaseRequest_WbsItemId', N'F') IS NOT NULL ALTER TABLE pur.PurchaseRequest DROP CONSTRAINT FK_pur_PurchaseRequest_WbsItemId;
IF OBJECT_ID(N'pur.FK_pur_PurchaseRequest_SupplyWarehouseId', N'F') IS NOT NULL ALTER TABLE pur.PurchaseRequest DROP CONSTRAINT FK_pur_PurchaseRequest_SupplyWarehouseId;
IF OBJECT_ID(N'pur.CK_pur_PurchaseRequest_RequestType', N'C') IS NOT NULL ALTER TABLE pur.PurchaseRequest DROP CONSTRAINT CK_pur_PurchaseRequest_RequestType;
IF COL_LENGTH(N'pur.PurchaseRequest', N'WbsItemId') IS NOT NULL ALTER TABLE pur.PurchaseRequest DROP COLUMN WbsItemId;
IF COL_LENGTH(N'pur.PurchaseRequest', N'SupplyWarehouseId') IS NOT NULL ALTER TABLE pur.PurchaseRequest DROP COLUMN SupplyWarehouseId;
IF OBJECT_ID(N'pur.DF_pur_PurchaseRequest_RequestType', N'D') IS NOT NULL ALTER TABLE pur.PurchaseRequest DROP CONSTRAINT DF_pur_PurchaseRequest_RequestType;
IF COL_LENGTH(N'pur.PurchaseRequest', N'RequestType') IS NOT NULL ALTER TABLE pur.PurchaseRequest DROP COLUMN RequestType;
DELETE dbo.SchemaVersion WHERE Version = 112;
COMMIT;
GO

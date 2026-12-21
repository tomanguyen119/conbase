-- Rollback V105 (khóa tồn không đạt QC, kho cách ly, QC đạt có điều kiện).
-- Bị từ chối khi đã có kho cách ly hoặc tồn đang bị khóa QC: gỡ các cột/ràng buộc khi đó sẽ làm hàng không đạt xuất được trở lại.
-- Xử lý trước bằng quy trình đã quyết định (trả NCC / hủy hàng không đạt, chuyển hết tồn khỏi kho cách ly rồi đóng kho).
-- Dòng phiếu nhập CONDITIONAL được ghi lại thành PASSED (như trước V105: đạt có điều kiện = đạt), kết luận gốc vẫn còn ở phiếu kiểm tra.
-- Guards and changes are one batch: a refused guard stops the batch even when the script is run without sqlcmd -b.
-- Run with the migration login: sqlcmd -b -I -i V105__qc_hold_quarantine_conditional.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF EXISTS (SELECT 1 FROM inv.Warehouse WHERE WarehouseType = N'QUARANTINE')
    THROW 50112, N'V105 rollback refused: quarantine warehouses exist (inv.Warehouse.WarehouseType = QUARANTINE).', 1;
IF COL_LENGTH(N'inv.StockBalance', N'QcHoldQuantity') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM inv.StockBalance WHERE QcHoldQuantity > 0)
        THROW 50112, N''V105 rollback refused: stock is on QC hold (inv.StockBalance.QcHoldQuantity).'', 1;');
BEGIN TRANSACTION;
UPDATE inv.StockDocumentLine SET QcStatus = N'PASSED' WHERE QcStatus = N'CONDITIONAL';
IF OBJECT_ID(N'inv.CK_inv_StockDocumentLine_QcStatus', N'C') IS NOT NULL ALTER TABLE inv.StockDocumentLine DROP CONSTRAINT CK_inv_StockDocumentLine_QcStatus;
ALTER TABLE inv.StockDocumentLine ADD CONSTRAINT CK_inv_StockDocumentLine_QcStatus CHECK (QcStatus IN (N'NA', N'PENDING', N'PASSED', N'FAILED'));
IF OBJECT_ID(N'inv.CK_inv_Warehouse_WarehouseType', N'C') IS NOT NULL ALTER TABLE inv.Warehouse DROP CONSTRAINT CK_inv_Warehouse_WarehouseType;
ALTER TABLE inv.Warehouse ADD CONSTRAINT CK_inv_Warehouse_WarehouseType CHECK (WarehouseType IN (N'CENTRAL', N'SITE', N'BRANCH'));
IF OBJECT_ID(N'inv.CK_inv_StockBalance_QcHold', N'C') IS NOT NULL ALTER TABLE inv.StockBalance DROP CONSTRAINT CK_inv_StockBalance_QcHold;
IF OBJECT_ID(N'inv.DF_inv_StockBalance_QcHoldQuantity', N'D') IS NOT NULL ALTER TABLE inv.StockBalance DROP CONSTRAINT DF_inv_StockBalance_QcHoldQuantity;
IF COL_LENGTH(N'inv.StockBalance', N'QcHoldQuantity') IS NOT NULL ALTER TABLE inv.StockBalance DROP COLUMN QcHoldQuantity;
DELETE dbo.SchemaVersion WHERE Version = 105;
COMMIT;
GO

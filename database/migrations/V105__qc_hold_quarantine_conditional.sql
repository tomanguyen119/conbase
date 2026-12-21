-- V105: khóa tồn kho vật tư không đạt QC (Q3), kho cách ly, kết quả QC "Đạt có điều kiện".
--  * inv.StockBalance.QcHoldQuantity: phần tồn của (kho, vật tư, lô) bị khóa vì phiếu nhập có kết quả kiểm tra vật liệu KHÔNG ĐẠT.
--    Phần này không được xuất cho dự án hay chuyển sang kho thường; chỉ chuyển sang kho cách ly, trả nhà cung cấp hoặc lập phiếu hủy.
--    Luôn 0 <= QcHoldQuantity <= Quantity. Không tự điền cho dữ liệu cũ (không biết phần tồn còn lại là hàng đạt hay không đạt).
--  * inv.Warehouse.WarehouseType thêm QUARANTINE (kho cách ly).
--  * inv.StockDocumentLine.QcStatus thêm CONDITIONAL (đạt có điều kiện – xuất được, điều kiện ghi ở phiếu kiểm tra).
-- Rollback: database/rollback/V105__qc_hold_quarantine_conditional.down.sql.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'inv.StockBalance', N'QcHoldQuantity') IS NULL
    ALTER TABLE inv.StockBalance ADD QcHoldQuantity decimal(19,6) NOT NULL CONSTRAINT DF_inv_StockBalance_QcHoldQuantity DEFAULT (0);
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_inv_StockBalance_QcHold' AND parent_object_id = OBJECT_ID(N'inv.StockBalance'))
    ALTER TABLE inv.StockBalance ADD CONSTRAINT CK_inv_StockBalance_QcHold CHECK (QcHoldQuantity >= 0 AND QcHoldQuantity <= Quantity);
GO
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_inv_Warehouse_WarehouseType' AND parent_object_id = OBJECT_ID(N'inv.Warehouse')
           AND definition NOT LIKE N'%''QUARANTINE''%')
    ALTER TABLE inv.Warehouse DROP CONSTRAINT CK_inv_Warehouse_WarehouseType;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_inv_Warehouse_WarehouseType' AND parent_object_id = OBJECT_ID(N'inv.Warehouse'))
    ALTER TABLE inv.Warehouse ADD CONSTRAINT CK_inv_Warehouse_WarehouseType CHECK (WarehouseType IN (N'CENTRAL', N'SITE', N'BRANCH', N'QUARANTINE'));
GO
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_inv_StockDocumentLine_QcStatus' AND parent_object_id = OBJECT_ID(N'inv.StockDocumentLine')
           AND definition NOT LIKE N'%''CONDITIONAL''%')
    ALTER TABLE inv.StockDocumentLine DROP CONSTRAINT CK_inv_StockDocumentLine_QcStatus;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_inv_StockDocumentLine_QcStatus' AND parent_object_id = OBJECT_ID(N'inv.StockDocumentLine'))
    ALTER TABLE inv.StockDocumentLine ADD CONSTRAINT CK_inv_StockDocumentLine_QcStatus
        CHECK (QcStatus IN (N'NA', N'PENDING', N'PASSED', N'CONDITIONAL', N'FAILED'));
GO

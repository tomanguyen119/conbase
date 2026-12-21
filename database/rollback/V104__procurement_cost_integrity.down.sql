-- Rollback V104: bỏ fin.ApInvoice.StockDocumentId / DirectCost và pur.PurchaseOrder.SettledSubtotal.
-- Dữ liệu giữ lại: mọi hóa đơn, mọi dòng sổ chi phí (kể cả dòng PO_SETTLEMENT – bản trước V104 chỉ hiển thị chúng như nguồn lạ; đối soát PO sẽ lệch
-- đúng bằng phần điều chỉnh cam kết của các đơn đã quyết toán). Dữ liệu mất: liên kết hóa đơn ↔ phiếu nhập, xác nhận "chi phí trực tiếp" và giá trị
-- quyết toán của đơn. Sao lưu trước; chạy bằng tài khoản migration: sqlcmd -b -I -i V104__procurement_cost_integrity.down.sql; triển khai lại bản trước V104.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_ApInvoice_StockDocumentId' AND object_id = OBJECT_ID(N'fin.ApInvoice'))
    DROP INDEX IX_fin_ApInvoice_StockDocumentId ON fin.ApInvoice;
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_fin_ApInvoice_StockSource')
    ALTER TABLE fin.ApInvoice DROP CONSTRAINT CK_fin_ApInvoice_StockSource;
IF OBJECT_ID(N'fin.FK_fin_ApInvoice_StockDocumentId', N'F') IS NOT NULL
    ALTER TABLE fin.ApInvoice DROP CONSTRAINT FK_fin_ApInvoice_StockDocumentId;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_fin_ApInvoice_DirectCost')
    ALTER TABLE fin.ApInvoice DROP CONSTRAINT DF_fin_ApInvoice_DirectCost;
GO
IF COL_LENGTH(N'fin.ApInvoice', N'StockDocumentId') IS NOT NULL ALTER TABLE fin.ApInvoice DROP COLUMN StockDocumentId;
IF COL_LENGTH(N'fin.ApInvoice', N'DirectCost') IS NOT NULL ALTER TABLE fin.ApInvoice DROP COLUMN DirectCost;
IF COL_LENGTH(N'pur.PurchaseOrder', N'SettledSubtotal') IS NOT NULL ALTER TABLE pur.PurchaseOrder DROP COLUMN SettledSubtotal;
GO
DELETE dbo.SchemaVersion WHERE Version = 104;
GO

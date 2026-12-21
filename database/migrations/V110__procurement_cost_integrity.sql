-- V110 Toàn vẹn chi phí mua hàng (H-06, M-02, M-06). Chỉ thêm cột / ràng buộc, không đổi dữ liệu hiện có.
--   fin.ApInvoice.StockDocumentId: hóa đơn NCC không theo đơn hàng của hàng đã nhập kho bằng phiếu nhập thủ công (không theo PO). Hóa đơn có phiếu nhập
--     KHÔNG ghi chi phí dự án ở bước ghi sổ (chi phí đi vào dự án khi xuất kho); chỉ phần chênh lệch giữa tiền hàng của hóa đơn và giá trị phiếu nhập
--     được ghi INCURRED. Một phiếu nhập chỉ gắn với một hóa đơn còn hiệu lực (kiểm ở ứng dụng, dưới khóa).
--   fin.ApInvoice.DirectCost: người dùng xác nhận hóa đơn không theo đơn hàng là chi phí trực tiếp (dịch vụ / vật tư dùng thẳng tại công trường,
--     KHÔNG nhập kho) – bắt buộc khi dự án còn phiếu nhập thủ công chưa gắn hóa đơn.
--   CK_fin_ApInvoice_StockSource: hóa đơn gắn phiếu nhập không đồng thời theo đơn hàng / hồ sơ thanh toán, và không đồng thời là chi phí trực tiếp.
--   pur.PurchaseOrder.SettledSubtotal: giá trị cuối cùng (chưa VAT) của đơn khi quyết toán = tổng hóa đơn đã ghi sổ. Cam kết (COMMITTED) của đơn được
--     điều chỉnh về đúng giá trị này bằng các dòng sổ nguồn PO_SETTLEMENT; NULL = đơn chưa quyết toán (giữ nguyên giá trị đặt hàng như trước V110).
-- Rollback: database/rollback/V110__procurement_cost_integrity.down.sql.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'fin.ApInvoice', N'StockDocumentId') IS NULL
    ALTER TABLE fin.ApInvoice ADD StockDocumentId bigint NULL;
GO
IF COL_LENGTH(N'fin.ApInvoice', N'DirectCost') IS NULL
    ALTER TABLE fin.ApInvoice ADD DirectCost bit NOT NULL CONSTRAINT DF_fin_ApInvoice_DirectCost DEFAULT (0);
GO
IF OBJECT_ID(N'fin.FK_fin_ApInvoice_StockDocumentId', N'F') IS NULL
    ALTER TABLE fin.ApInvoice ADD CONSTRAINT FK_fin_ApInvoice_StockDocumentId FOREIGN KEY (StockDocumentId) REFERENCES inv.StockDocument (Id);
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_fin_ApInvoice_StockSource')
    ALTER TABLE fin.ApInvoice ADD CONSTRAINT CK_fin_ApInvoice_StockSource
        CHECK (StockDocumentId IS NULL OR (PoId IS NULL AND PaymentClaimId IS NULL AND DirectCost = 0));
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_ApInvoice_StockDocumentId' AND object_id = OBJECT_ID(N'fin.ApInvoice'))
    CREATE NONCLUSTERED INDEX IX_fin_ApInvoice_StockDocumentId ON fin.ApInvoice (StockDocumentId) INCLUDE (Status, IsDeleted)
        WHERE StockDocumentId IS NOT NULL;
GO
IF COL_LENGTH(N'pur.PurchaseOrder', N'SettledSubtotal') IS NULL
    ALTER TABLE pur.PurchaseOrder ADD SettledSubtotal decimal(19,4) NULL;
GO

-- V112: Đề nghị cấp vật tư từ kho (công trường → kho) – mở rộng phiếu yêu cầu vật tư (pur.PurchaseRequest) thay vì tạo chứng từ mới.
--  * pur.PurchaseRequest.RequestType: PURCHASE (đề nghị mua – như trước) | STOCK_ISSUE (đề nghị cấp vật tư từ kho SupplyWarehouseId).
--    Đề nghị cấp vật tư đi qua cùng quy trình duyệt PURCHASE_REQUEST, không đi vào báo giá / đơn mua / kế hoạch mua.
--  * pur.PurchaseRequest.WbsItemId: hạng mục WBS nhận vật tư (phiếu xuất lập từ đề nghị kế thừa → chi phí dự án vào đúng WBS).
--  * pur.PurchaseRequestLine.IssuedQuantity: số lượng đã xuất kho theo dòng (phiếu xuất đã ghi sổ); không vượt Quantity.
--  * pur.PurchaseRequestLine.StockReservedQuantity: phần tồn kho đang giữ chỗ cho dòng tại kho cấp (cộng vào inv.StockBalance.ReservedQuantity
--    của dòng tồn không lô của (kho, vật tư)). Giữ chỗ khi đề nghị được duyệt, trừ dần khi xuất, nhả hết khi hủy / đóng.
--  * inv.StockDocument.PurchaseRequestId / inv.StockDocumentLine.PrLineId: phiếu xuất tham chiếu đề nghị và dòng đề nghị.
-- Dữ liệu cũ: mọi đề nghị hiện có là PURCHASE, các số lượng mới = 0 (không đổi nghiệp vụ đang chạy).
-- Rollback: database/rollback/V112__stock_issue_request.down.sql.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'pur.PurchaseRequest', N'RequestType') IS NULL
    ALTER TABLE pur.PurchaseRequest ADD RequestType nvarchar(20) NOT NULL CONSTRAINT DF_pur_PurchaseRequest_RequestType DEFAULT (N'PURCHASE');
GO
IF COL_LENGTH(N'pur.PurchaseRequest', N'SupplyWarehouseId') IS NULL
    ALTER TABLE pur.PurchaseRequest ADD SupplyWarehouseId bigint NULL;
GO
IF COL_LENGTH(N'pur.PurchaseRequest', N'WbsItemId') IS NULL
    ALTER TABLE pur.PurchaseRequest ADD WbsItemId bigint NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_pur_PurchaseRequest_RequestType' AND parent_object_id = OBJECT_ID(N'pur.PurchaseRequest'))
    ALTER TABLE pur.PurchaseRequest ADD CONSTRAINT CK_pur_PurchaseRequest_RequestType
        CHECK ((RequestType = N'PURCHASE' AND SupplyWarehouseId IS NULL) OR (RequestType = N'STOCK_ISSUE' AND SupplyWarehouseId IS NOT NULL));
GO
IF OBJECT_ID(N'pur.FK_pur_PurchaseRequest_SupplyWarehouseId', N'F') IS NULL
    ALTER TABLE pur.PurchaseRequest ADD CONSTRAINT FK_pur_PurchaseRequest_SupplyWarehouseId FOREIGN KEY (SupplyWarehouseId) REFERENCES inv.Warehouse (Id);
GO
IF OBJECT_ID(N'pur.FK_pur_PurchaseRequest_WbsItemId', N'F') IS NULL
    ALTER TABLE pur.PurchaseRequest ADD CONSTRAINT FK_pur_PurchaseRequest_WbsItemId FOREIGN KEY (WbsItemId) REFERENCES prj.WbsItem (Id);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_PurchaseRequest_SupplyWarehouseId' AND object_id = OBJECT_ID(N'pur.PurchaseRequest'))
    CREATE NONCLUSTERED INDEX IX_pur_PurchaseRequest_SupplyWarehouseId ON pur.PurchaseRequest (SupplyWarehouseId) INCLUDE (Status, IsDeleted)
        WHERE SupplyWarehouseId IS NOT NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_PurchaseRequest_WbsItemId' AND object_id = OBJECT_ID(N'pur.PurchaseRequest'))
    CREATE NONCLUSTERED INDEX IX_pur_PurchaseRequest_WbsItemId ON pur.PurchaseRequest (WbsItemId) WHERE WbsItemId IS NOT NULL;
GO
IF COL_LENGTH(N'pur.PurchaseRequestLine', N'IssuedQuantity') IS NULL
    ALTER TABLE pur.PurchaseRequestLine ADD IssuedQuantity decimal(19,6) NOT NULL CONSTRAINT DF_pur_PurchaseRequestLine_IssuedQuantity DEFAULT (0);
GO
IF COL_LENGTH(N'pur.PurchaseRequestLine', N'StockReservedQuantity') IS NULL
    ALTER TABLE pur.PurchaseRequestLine ADD StockReservedQuantity decimal(19,6) NOT NULL CONSTRAINT DF_pur_PurchaseRequestLine_StockReservedQuantity DEFAULT (0);
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_pur_PurchaseRequestLine_Issue' AND parent_object_id = OBJECT_ID(N'pur.PurchaseRequestLine'))
    ALTER TABLE pur.PurchaseRequestLine ADD CONSTRAINT CK_pur_PurchaseRequestLine_Issue
        CHECK (IssuedQuantity >= 0 AND StockReservedQuantity >= 0 AND IssuedQuantity + StockReservedQuantity <= Quantity);
GO
IF COL_LENGTH(N'inv.StockDocument', N'PurchaseRequestId') IS NULL
    ALTER TABLE inv.StockDocument ADD PurchaseRequestId bigint NULL;
GO
IF OBJECT_ID(N'inv.FK_inv_StockDocument_PurchaseRequestId', N'F') IS NULL
    ALTER TABLE inv.StockDocument ADD CONSTRAINT FK_inv_StockDocument_PurchaseRequestId FOREIGN KEY (PurchaseRequestId) REFERENCES pur.PurchaseRequest (Id);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_inv_StockDocument_PurchaseRequestId' AND object_id = OBJECT_ID(N'inv.StockDocument'))
    CREATE NONCLUSTERED INDEX IX_inv_StockDocument_PurchaseRequestId ON inv.StockDocument (PurchaseRequestId) INCLUDE (Status, IsDeleted)
        WHERE PurchaseRequestId IS NOT NULL;
GO
IF COL_LENGTH(N'inv.StockDocumentLine', N'PrLineId') IS NULL
    ALTER TABLE inv.StockDocumentLine ADD PrLineId bigint NULL;
GO
IF OBJECT_ID(N'inv.FK_inv_StockDocumentLine_PrLineId', N'F') IS NULL
    ALTER TABLE inv.StockDocumentLine ADD CONSTRAINT FK_inv_StockDocumentLine_PrLineId FOREIGN KEY (PrLineId) REFERENCES pur.PurchaseRequestLine (Id);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_inv_StockDocumentLine_PrLineId' AND object_id = OBJECT_ID(N'inv.StockDocumentLine'))
    CREATE NONCLUSTERED INDEX IX_inv_StockDocumentLine_PrLineId ON inv.StockDocumentLine (PrLineId) WHERE PrLineId IS NOT NULL;
GO

-- V071 Inventory (group D item 13): per-unit serial numbers for materials managed by serial (mat.Material.TrackSerial).
--   1. inv.StockDocumentLineSerial: the serial numbers of a stock document line (one row per unit). SerialNo is kept on the draft (a receipt's serials
--      do not exist yet); SerialId is set when the document is posted.
--   2. inv.Serial (V002, unused until now): one row per unit received; Status IN_STOCK (WarehouseId) / ISSUED (ProjectId) / RETURNED (to the supplier) /
--      DAMAGED; ProjectId and LastDocumentId added. Posting moves the unit; a draft only reserves nothing.
-- Stock received before V071 has no serials: it can still be issued without serials as long as enough untracked units remain in the warehouse.
-- No data is written. Rollback: database/rollback/V071__stock_serials.down.sql.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF COL_LENGTH(N'inv.Serial', N'ProjectId') IS NULL
    ALTER TABLE inv.Serial ADD ProjectId bigint NULL, LastDocumentId bigint NULL;
GO
IF OBJECT_ID(N'inv.FK_inv_Serial_ProjectId', N'F') IS NULL
    ALTER TABLE inv.Serial ADD CONSTRAINT FK_inv_Serial_ProjectId FOREIGN KEY (ProjectId) REFERENCES prj.Project(Id);
IF OBJECT_ID(N'inv.FK_inv_Serial_LastDocumentId', N'F') IS NULL
    ALTER TABLE inv.Serial ADD CONSTRAINT FK_inv_Serial_LastDocumentId FOREIGN KEY (LastDocumentId) REFERENCES inv.StockDocument(Id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_inv_Serial_ProjectId' AND object_id = OBJECT_ID(N'inv.Serial'))
    CREATE NONCLUSTERED INDEX IX_inv_Serial_ProjectId ON inv.Serial (ProjectId) WHERE ProjectId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_inv_Serial_LastDocumentId' AND object_id = OBJECT_ID(N'inv.Serial'))
    CREATE NONCLUSTERED INDEX IX_inv_Serial_LastDocumentId ON inv.Serial (LastDocumentId) WHERE LastDocumentId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_inv_Serial_Stock' AND object_id = OBJECT_ID(N'inv.Serial'))
    CREATE NONCLUSTERED INDEX IX_inv_Serial_Stock ON inv.Serial (WarehouseId, MaterialId, Status);
GO

IF OBJECT_ID(N'inv.StockDocumentLineSerial', N'U') IS NULL
CREATE TABLE inv.StockDocumentLineSerial (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_inv_StockDocumentLineSerial PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_inv_StockDocumentLineSerial_TenantId REFERENCES core.Tenant(Id),
    DocumentLineId bigint NOT NULL CONSTRAINT FK_inv_StockDocumentLineSerial_Line REFERENCES inv.StockDocumentLine(Id) ON DELETE CASCADE,
    SerialNo nvarchar(100) NOT NULL,
    SerialId bigint NULL CONSTRAINT FK_inv_StockDocumentLineSerial_Serial REFERENCES inv.Serial(Id),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_inv_StockDocumentLineSerial_CreatedAt DEFAULT (sysutcdatetime()),
    CONSTRAINT CK_inv_StockDocumentLineSerial_No CHECK (LEN(SerialNo) > 0)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_inv_StockDocumentLineSerial' AND object_id = OBJECT_ID(N'inv.StockDocumentLineSerial'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_inv_StockDocumentLineSerial ON inv.StockDocumentLineSerial (DocumentLineId, SerialNo);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_inv_StockDocumentLineSerial_Serial' AND object_id = OBJECT_ID(N'inv.StockDocumentLineSerial'))
    CREATE NONCLUSTERED INDEX IX_inv_StockDocumentLineSerial_Serial ON inv.StockDocumentLineSerial (SerialId) WHERE SerialId IS NOT NULL;
GO

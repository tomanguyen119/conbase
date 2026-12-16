-- Rollback V071: stock document line serials, project / last document of inv.Serial.
-- Refused (THROW 50071) while serials were recorded (inv.Serial rows or line serials): removing them would lose which unit is where. Decide with the
-- users first; the stock quantities and values themselves are not affected by this migration.
-- Back up first; run as the migration login; delete the V071 row from dbo.SchemaVersion; redeploy the application version before V071.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF (OBJECT_ID(N'inv.StockDocumentLineSerial', N'U') IS NOT NULL AND EXISTS (SELECT 1 FROM inv.StockDocumentLineSerial))
   OR EXISTS (SELECT 1 FROM inv.Serial)
    THROW 50071, N'V071 rollback refused: serial numbers exist (inv.Serial / inv.StockDocumentLineSerial).', 1;
GO
BEGIN TRANSACTION;
IF OBJECT_ID(N'inv.StockDocumentLineSerial', N'U') IS NOT NULL DROP TABLE inv.StockDocumentLineSerial;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_inv_Serial_ProjectId' AND object_id = OBJECT_ID(N'inv.Serial')) DROP INDEX IX_inv_Serial_ProjectId ON inv.Serial;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_inv_Serial_LastDocumentId' AND object_id = OBJECT_ID(N'inv.Serial')) DROP INDEX IX_inv_Serial_LastDocumentId ON inv.Serial;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_inv_Serial_Stock' AND object_id = OBJECT_ID(N'inv.Serial')) DROP INDEX IX_inv_Serial_Stock ON inv.Serial;
IF OBJECT_ID(N'inv.FK_inv_Serial_LastDocumentId', N'F') IS NOT NULL ALTER TABLE inv.Serial DROP CONSTRAINT FK_inv_Serial_LastDocumentId;
IF OBJECT_ID(N'inv.FK_inv_Serial_ProjectId', N'F') IS NOT NULL ALTER TABLE inv.Serial DROP CONSTRAINT FK_inv_Serial_ProjectId;
IF COL_LENGTH(N'inv.Serial', N'ProjectId') IS NOT NULL ALTER TABLE inv.Serial DROP COLUMN ProjectId, LastDocumentId;
COMMIT;
GO

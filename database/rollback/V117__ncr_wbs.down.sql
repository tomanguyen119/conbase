-- Rollback V117 (BAD-019): bỏ ops.NonConformance.WbsItemId.
-- Từ chối (THROW) khi có NCR mang WBS mà rollback sẽ làm mất: NCR không gắn phiếu kiểm tra, hoặc WBS khác WBS của phiếu kiểm tra. NCR chỉ mang WBS mặc định
-- của phiếu kiểm tra thì không mất gì (sau rollback vẫn tính qua phiếu kiểm tra như V112).
-- Guard and changes are one batch (the THROW stops it). Run with the migration login: sqlcmd -b -I -i V117__ncr_wbs.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF COL_LENGTH(N'ops.NonConformance', N'WbsItemId') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM ops.NonConformance n LEFT JOIN ops.QualityInspection i ON i.Id = n.InspectionId
                       WHERE n.WbsItemId IS NOT NULL AND (i.WbsItemId IS NULL OR i.WbsItemId <> n.WbsItemId))
        THROW 50117, N''V117 rollback refused: NCRs carry a WBS item of their own (ops.NonConformance.WbsItemId).'', 1;');
BEGIN TRANSACTION;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ops_NonConformance_WbsItemId' AND object_id = OBJECT_ID(N'ops.NonConformance'))
    DROP INDEX IX_ops_NonConformance_WbsItemId ON ops.NonConformance;
IF OBJECT_ID(N'ops.FK_ops_NonConformance_WbsItemId', N'F') IS NOT NULL ALTER TABLE ops.NonConformance DROP CONSTRAINT FK_ops_NonConformance_WbsItemId;
IF COL_LENGTH(N'ops.NonConformance', N'WbsItemId') IS NOT NULL ALTER TABLE ops.NonConformance DROP COLUMN WbsItemId;
DELETE dbo.SchemaVersion WHERE Version = 117;
COMMIT;
GO

-- Rollback V127 (D6-05): bỏ ITP / điểm dừng (qa.InspectionTestPlan, qa.ItpItem, ops.QualityInspection.ItpItemId, lược đồ qa).
-- Từ chối (THROW) khi đã có dữ liệu người dùng: một ITP bất kỳ (kể cả đã xóa mềm) hoặc phiếu kiểm tra đã gắn bước kiểm – rollback sẽ làm mất chúng.
-- Cài đặt quality.itpEnforcement (core.Setting) không bị xóa: sau rollback không còn được đọc, không ảnh hưởng gì.
-- Guard and changes are one batch (the THROW stops it). Run with the migration login: sqlcmd -b -I -i V127__itp_hold_points.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF OBJECT_ID(N'qa.InspectionTestPlan', N'U') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM qa.InspectionTestPlan)
        THROW 50127, N''V127 rollback refused: inspection and test plans exist (qa.InspectionTestPlan).'', 1;');
IF COL_LENGTH(N'ops.QualityInspection', N'ItpItemId') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM ops.QualityInspection WHERE ItpItemId IS NOT NULL)
        THROW 50127, N''V127 rollback refused: quality inspections are linked to ITP steps (ops.QualityInspection.ItpItemId).'', 1;');
BEGIN TRANSACTION;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ops_QualityInspection_ItpItemId' AND object_id = OBJECT_ID(N'ops.QualityInspection'))
    DROP INDEX IX_ops_QualityInspection_ItpItemId ON ops.QualityInspection;
IF OBJECT_ID(N'ops.FK_ops_QualityInspection_ItpItemId', N'F') IS NOT NULL ALTER TABLE ops.QualityInspection DROP CONSTRAINT FK_ops_QualityInspection_ItpItemId;
IF COL_LENGTH(N'ops.QualityInspection', N'ItpItemId') IS NOT NULL ALTER TABLE ops.QualityInspection DROP COLUMN ItpItemId;
IF OBJECT_ID(N'qa.ItpItem', N'U') IS NOT NULL DROP TABLE qa.ItpItem;
IF OBJECT_ID(N'qa.InspectionTestPlan', N'U') IS NOT NULL DROP TABLE qa.InspectionTestPlan;
DELETE dbo.SchemaVersion WHERE Version = 127;
COMMIT;
GO
IF SCHEMA_ID(N'qa') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.objects WHERE schema_id = SCHEMA_ID(N'qa'))
    EXEC (N'DROP SCHEMA [qa]');
GO

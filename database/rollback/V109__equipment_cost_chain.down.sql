-- Rollback V109 (chuỗi chi phí thiết bị – chi phí bảo dưỡng ghi sổ dự án, chỉ mục kiểm tra trùng).
-- Refused while maintenance costs exist (eqp.OperatingCost.MaintenanceId): they are posted project costs (fin.ProjectLedger, nguồn EQUIPMENT) – reverse
-- them first ("Đảo chi phí" trên thiết bị) and decide how to keep their history; the rows are not deleted by this script.
-- Guards and changes are one batch. Run with the migration login: sqlcmd -b -I -i V109__equipment_cost_chain.down.sql,
-- then DELETE dbo.SchemaVersion WHERE Version = 109.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF COL_LENGTH(N'eqp.OperatingCost', N'MaintenanceId') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM eqp.OperatingCost WHERE MaintenanceId IS NOT NULL)
        THROW 50109, N''V109 rollback refused: maintenance costs exist (eqp.OperatingCost.MaintenanceId).'', 1;');
BEGIN TRANSACTION;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_OperatingCost_EquipmentProjectDate' AND object_id = OBJECT_ID(N'eqp.OperatingCost'))
    DROP INDEX IX_eqp_OperatingCost_EquipmentProjectDate ON eqp.OperatingCost;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_eqp_OperatingCost_Maintenance' AND object_id = OBJECT_ID(N'eqp.OperatingCost'))
    DROP INDEX UX_eqp_OperatingCost_Maintenance ON eqp.OperatingCost;
IF OBJECT_ID(N'eqp.CK_eqp_OperatingCost_Origin', N'C') IS NOT NULL ALTER TABLE eqp.OperatingCost DROP CONSTRAINT CK_eqp_OperatingCost_Origin;
IF OBJECT_ID(N'eqp.FK_eqp_OperatingCost_MaintenanceId', N'F') IS NOT NULL ALTER TABLE eqp.OperatingCost DROP CONSTRAINT FK_eqp_OperatingCost_MaintenanceId;
IF COL_LENGTH(N'eqp.OperatingCost', N'MaintenanceId') IS NOT NULL ALTER TABLE eqp.OperatingCost DROP COLUMN MaintenanceId;
COMMIT;
GO

-- Rollback V103 (đơn giá ngày điều động thiết bị tính vào chi phí dự án).
-- Refused while daily-rate charges exist (eqp.OperatingCost.AssignmentId): they are posted project costs (fin.ProjectLedger, nguồn EQUIPMENT) – reverse
-- them first ("Đảo chi phí" trên thiết bị) and decide how to keep their history; the rows are not deleted by this script.
-- Planned assignments (Status PLANNED) stay valid for the older application (the status existed since V002); start or cancel them before rolling back.
-- Guards and changes are one batch. Run with the migration login: sqlcmd -b -I -i V103__equipment_daily_rate_charge.down.sql,
-- then DELETE dbo.SchemaVersion WHERE Version = 103.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF COL_LENGTH(N'eqp.OperatingCost', N'AssignmentId') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM eqp.OperatingCost WHERE AssignmentId IS NOT NULL)
        THROW 50106, N''V103 rollback refused: daily-rate charges exist (eqp.OperatingCost.AssignmentId).'', 1;');
BEGIN TRANSACTION;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_eqp_OperatingCost_AssignmentPeriod' AND object_id = OBJECT_ID(N'eqp.OperatingCost'))
    DROP INDEX UX_eqp_OperatingCost_AssignmentPeriod ON eqp.OperatingCost;
IF OBJECT_ID(N'eqp.CK_eqp_OperatingCost_Period', N'C') IS NOT NULL ALTER TABLE eqp.OperatingCost DROP CONSTRAINT CK_eqp_OperatingCost_Period;
IF OBJECT_ID(N'eqp.FK_eqp_OperatingCost_AssignmentId', N'F') IS NOT NULL ALTER TABLE eqp.OperatingCost DROP CONSTRAINT FK_eqp_OperatingCost_AssignmentId;
IF COL_LENGTH(N'eqp.OperatingCost', N'PeriodTo') IS NOT NULL ALTER TABLE eqp.OperatingCost DROP COLUMN PeriodTo;
IF COL_LENGTH(N'eqp.OperatingCost', N'PeriodFrom') IS NOT NULL ALTER TABLE eqp.OperatingCost DROP COLUMN PeriodFrom;
IF COL_LENGTH(N'eqp.OperatingCost', N'AssignmentId') IS NOT NULL ALTER TABLE eqp.OperatingCost DROP COLUMN AssignmentId;
IF OBJECT_ID(N'eqp.DF_eqp_Assignment_ChargeDailyRate', N'D') IS NOT NULL ALTER TABLE eqp.Assignment DROP CONSTRAINT DF_eqp_Assignment_ChargeDailyRate;
IF COL_LENGTH(N'eqp.Assignment', N'ChargeDailyRate') IS NOT NULL ALTER TABLE eqp.Assignment DROP COLUMN ChargeDailyRate;
COMMIT;
GO

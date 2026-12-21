-- Rollback V126 (D6-04): bỏ cột lệnh giao việc của prj.ProjectTask, acp.Acceptance.QuantityCapRule và chỉ mục ops.IX_ops_ProgressEntry_ContractBoq.
-- Từ chối (THROW) khi rollback làm mất dữ liệu người dùng: đã có lệnh giao việc (TaskType WORK_ORDER), hoặc biên bản nghiệm thu đã chụp chính sách
-- acceptance.quantityCap WARN / BLOCK (NONE không mất gì – tương đương không áp). Số HĐ thầu phụ trên báo cáo tiến độ (ops.ProgressEntry.ContractId,
-- cột có từ V002) KHÔNG bị xóa. Các khóa core.Setting acceptance.quantityCap / site.crewLaborCost.enabled giữ nguyên (mã cũ không đọc chúng).
-- Guard and changes are one batch (the THROW stops it). Run with the migration login: sqlcmd -b -I -i V126__work_orders_subcontract_quantity.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF COL_LENGTH(N'prj.ProjectTask', N'TaskType') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM prj.ProjectTask WHERE TaskType IS NOT NULL)
        THROW 50126, N''V126 rollback refused: work orders exist (prj.ProjectTask.TaskType = WORK_ORDER).'', 1;');
IF COL_LENGTH(N'acp.Acceptance', N'QuantityCapRule') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM acp.Acceptance WHERE QuantityCapRule IN (N''WARN'', N''BLOCK''))
        THROW 50126, N''V126 rollback refused: acceptances carry the company quantity-cap rule (acp.Acceptance.QuantityCapRule).'', 1;');
BEGIN TRANSACTION;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ops_ProgressEntry_ContractBoq' AND object_id = OBJECT_ID(N'ops.ProgressEntry'))
    DROP INDEX IX_ops_ProgressEntry_ContractBoq ON ops.ProgressEntry;
IF OBJECT_ID(N'acp.CK_acp_Acceptance_QuantityCapRule', N'C') IS NOT NULL ALTER TABLE acp.Acceptance DROP CONSTRAINT CK_acp_Acceptance_QuantityCapRule;
IF COL_LENGTH(N'acp.Acceptance', N'QuantityCapRule') IS NOT NULL ALTER TABLE acp.Acceptance DROP COLUMN QuantityCapRule;
IF OBJECT_ID(N'prj.CK_prj_ProjectTask_WorkOrder', N'C') IS NOT NULL ALTER TABLE prj.ProjectTask DROP CONSTRAINT CK_prj_ProjectTask_WorkOrder;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_ProjectTask_BoqItemId' AND object_id = OBJECT_ID(N'prj.ProjectTask'))
    DROP INDEX IX_prj_ProjectTask_BoqItemId ON prj.ProjectTask;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_ProjectTask_ContractId' AND object_id = OBJECT_ID(N'prj.ProjectTask'))
    DROP INDEX IX_prj_ProjectTask_ContractId ON prj.ProjectTask;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_ProjectTask_CrewId' AND object_id = OBJECT_ID(N'prj.ProjectTask'))
    DROP INDEX IX_prj_ProjectTask_CrewId ON prj.ProjectTask;
IF OBJECT_ID(N'prj.FK_prj_ProjectTask_BoqItemId', N'F') IS NOT NULL ALTER TABLE prj.ProjectTask DROP CONSTRAINT FK_prj_ProjectTask_BoqItemId;
IF OBJECT_ID(N'prj.FK_prj_ProjectTask_ContractId', N'F') IS NOT NULL ALTER TABLE prj.ProjectTask DROP CONSTRAINT FK_prj_ProjectTask_ContractId;
IF OBJECT_ID(N'prj.FK_prj_ProjectTask_CrewId', N'F') IS NOT NULL ALTER TABLE prj.ProjectTask DROP CONSTRAINT FK_prj_ProjectTask_CrewId;
IF COL_LENGTH(N'prj.ProjectTask', N'TaskType') IS NOT NULL ALTER TABLE prj.ProjectTask DROP COLUMN TaskType, BoqItemId, AssignedQuantity, ContractId, CrewId;
DELETE dbo.SchemaVersion WHERE Version = 126;
COMMIT;
GO

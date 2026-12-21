-- Rollback V122 (BAD-029): bỏ wf.WorkflowInstance.BranchId.
-- Từ chối (THROW) khi còn yêu cầu phê duyệt đang chờ (PENDING) mang chi nhánh: bỏ cột sẽ làm các bước sau của chúng tìm người duyệt khác. Yêu cầu đã kết
-- thúc không mất gì (chi nhánh suy lại được từ dự án / kho).
-- Guard and changes are one batch (the THROW stops it). Run with the migration login: sqlcmd -b -I -i V122__workflow_instance_branch.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF COL_LENGTH(N'wf.WorkflowInstance', N'BranchId') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM wf.WorkflowInstance WHERE BranchId IS NOT NULL AND Status = N''PENDING'')
        THROW 50122, N''V122 rollback refused: pending approval requests carry a branch (wf.WorkflowInstance.BranchId).'', 1;');
BEGIN TRANSACTION;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_wf_WorkflowInstance_BranchId' AND object_id = OBJECT_ID(N'wf.WorkflowInstance'))
    DROP INDEX IX_wf_WorkflowInstance_BranchId ON wf.WorkflowInstance;
IF OBJECT_ID(N'wf.FK_wf_WorkflowInstance_BranchId', N'F') IS NOT NULL ALTER TABLE wf.WorkflowInstance DROP CONSTRAINT FK_wf_WorkflowInstance_BranchId;
IF COL_LENGTH(N'wf.WorkflowInstance', N'BranchId') IS NOT NULL ALTER TABLE wf.WorkflowInstance DROP COLUMN BranchId;
DELETE dbo.SchemaVersion WHERE Version = 122;
COMMIT;
GO

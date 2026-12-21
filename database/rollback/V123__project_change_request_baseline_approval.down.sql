-- Rollback V123 (D6-03): bỏ Change Request dự án và trạng thái duyệt của baseline.
-- Từ chối (THROW) khi rollback làm mất dữ liệu người dùng:
--   * đã có Change Request (prj.ChangeRequest) – kể cả nháp / đã hủy;
--   * có baseline chưa duyệt (DRAFT / PENDING) – sau rollback nó sẽ thành phiên bản thường, mất trạng thái và yêu cầu duyệt đang chờ.
-- Cài đặt công ty project.schedule.changeRequired (core.Setting) không bị xóa (bảng có sẵn; không còn mã đọc sau rollback).
-- Định nghĩa quy trình wf loại WBS_BASELINE / PROJECT_CHANGE_REQUEST do ứng dụng tạo được giữ (dữ liệu cấu hình của tenant).
-- Guard and changes are one batch (the THROW stops it). Run with the migration login: sqlcmd -b -I -i V123__project_change_request_baseline_approval.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF OBJECT_ID(N'prj.ChangeRequest', N'U') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM prj.ChangeRequest)
        THROW 50123, N''V123 rollback refused: project change requests exist (prj.ChangeRequest).'', 1;');
IF COL_LENGTH(N'prj.WbsBaseline', N'Status') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM prj.WbsBaseline WHERE Status <> N''APPROVED'')
        THROW 50123, N''V123 rollback refused: baselines not approved yet (prj.WbsBaseline.Status DRAFT / PENDING).'', 1;');
BEGIN TRANSACTION;
IF OBJECT_ID(N'prj.ChangeRequestItem', N'U') IS NOT NULL DROP TABLE prj.ChangeRequestItem;
IF OBJECT_ID(N'prj.ChangeRequest', N'U') IS NOT NULL DROP TABLE prj.ChangeRequest;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_prj_WbsBaseline_Current' AND object_id = OBJECT_ID(N'prj.WbsBaseline'))
    DROP INDEX UX_prj_WbsBaseline_Current ON prj.WbsBaseline;
IF OBJECT_ID(N'prj.CK_prj_WbsBaseline_Current', N'C') IS NOT NULL ALTER TABLE prj.WbsBaseline DROP CONSTRAINT CK_prj_WbsBaseline_Current;
IF OBJECT_ID(N'prj.CK_prj_WbsBaseline_Status', N'C') IS NOT NULL ALTER TABLE prj.WbsBaseline DROP CONSTRAINT CK_prj_WbsBaseline_Status;
IF OBJECT_ID(N'prj.DF_prj_WbsBaseline_Status', N'D') IS NOT NULL ALTER TABLE prj.WbsBaseline DROP CONSTRAINT DF_prj_WbsBaseline_Status;
IF OBJECT_ID(N'prj.DF_prj_WbsBaseline_IsCurrent', N'D') IS NOT NULL ALTER TABLE prj.WbsBaseline DROP CONSTRAINT DF_prj_WbsBaseline_IsCurrent;
IF OBJECT_ID(N'prj.FK_prj_WbsBaseline_UpdatedBy', N'F') IS NOT NULL ALTER TABLE prj.WbsBaseline DROP CONSTRAINT FK_prj_WbsBaseline_UpdatedBy;
IF COL_LENGTH(N'prj.WbsBaseline', N'Status') IS NOT NULL ALTER TABLE prj.WbsBaseline DROP COLUMN Status;
IF COL_LENGTH(N'prj.WbsBaseline', N'IsCurrent') IS NOT NULL ALTER TABLE prj.WbsBaseline DROP COLUMN IsCurrent;
IF COL_LENGTH(N'prj.WbsBaseline', N'WorkflowInstanceId') IS NOT NULL ALTER TABLE prj.WbsBaseline DROP COLUMN WorkflowInstanceId;
IF COL_LENGTH(N'prj.WbsBaseline', N'SubmittedAt') IS NOT NULL ALTER TABLE prj.WbsBaseline DROP COLUMN SubmittedAt;
IF COL_LENGTH(N'prj.WbsBaseline', N'ApprovedAt') IS NOT NULL ALTER TABLE prj.WbsBaseline DROP COLUMN ApprovedAt;
IF COL_LENGTH(N'prj.WbsBaseline', N'UpdatedAt') IS NOT NULL ALTER TABLE prj.WbsBaseline DROP COLUMN UpdatedAt;
IF COL_LENGTH(N'prj.WbsBaseline', N'UpdatedBy') IS NOT NULL ALTER TABLE prj.WbsBaseline DROP COLUMN UpdatedBy;
DELETE dbo.SchemaVersion WHERE Version = 123;
COMMIT;
GO

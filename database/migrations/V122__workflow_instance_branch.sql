-- V122 (BAD-029 / BAD-P33): chi nhánh của yêu cầu phê duyệt.
--   wf.WorkflowInstance.BranchId: chi nhánh dùng khi trình – chi nhánh riêng của chứng từ (kho của phiên kiểm kê) nếu có, không thì chi nhánh của dự án
--     (WorkflowService.SubmitAsync). Dùng để chọn quy trình theo chi nhánh và tìm người duyệt có vai trò phạm vi BRANCH ở mọi bước (kể cả bước sau, trả
--     về bước trước), không chỉ lúc trình.
--   Không điền ngược: yêu cầu đã trình trước V122 giữ BranchId = NULL nên tiếp tục đúng như cũ (yêu cầu đang chờ giữ nguyên).
--   Chỉ mục IX_wf_WorkflowInstance_BranchId cho khóa ngoại (SchemaGuardTests: mọi cột FK có chỉ mục).
-- SQL Server 2014. Rollback: database/rollback/V122__workflow_instance_branch.down.sql (từ chối khi còn yêu cầu đang chờ mang chi nhánh).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'wf.WorkflowInstance', N'BranchId') IS NULL
    ALTER TABLE wf.WorkflowInstance ADD BranchId bigint NULL CONSTRAINT FK_wf_WorkflowInstance_BranchId FOREIGN KEY REFERENCES core.Branch (Id);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_wf_WorkflowInstance_BranchId' AND object_id = OBJECT_ID(N'wf.WorkflowInstance'))
    CREATE NONCLUSTERED INDEX IX_wf_WorkflowInstance_BranchId ON wf.WorkflowInstance (BranchId) WHERE BranchId IS NOT NULL;
GO

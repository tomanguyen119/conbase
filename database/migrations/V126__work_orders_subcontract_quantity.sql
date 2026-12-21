-- V126 (D6-04, BAD-030 – thiết kế Đợt 6 §3.1, §3.2): khối lượng theo thầu phụ và lệnh giao việc.
--   prj.ProjectTask (bảng công việc có sẵn – không tạo hệ công việc thứ hai):
--     TaskType          NULL = công việc thường (mọi dòng cũ); N'WORK_ORDER' = lệnh giao việc có khối lượng giao.
--     BoqItemId         công tác BOQ được giao; AssignedQuantity: khối lượng giao (> 0).
--     ContractId        HĐ thầu phụ nhận việc, HOẶC CrewId: tổ đội nhận việc (đúng một trong hai – CHECK).
--   acp.Acceptance.QuantityCapRule: chính sách công ty acceptance.quantityCap (NONE / WARN / BLOCK) chụp lúc LẬP biên bản thầu phụ – quy tắc
--     "lũy kế nghiệm thu theo HĐ ≤ KL hiện trường đã xác nhận của chính HĐ đó" chỉ áp cho biên bản lập sau khi có cột này; biên bản cũ NULL = không áp
--     (không đổi kết quả chứng từ lịch sử). Quy tắc BAD-002 (tổng KL hiện trường theo luồng) giữ nguyên, chạy song song.
--   ops.ProgressEntry.ContractId đã có từ V002 – chỉ thêm chỉ mục lọc phục vụ "KL đã xác nhận theo HĐ".
-- Chính sách công ty lưu ở core.Setting (acceptance.quantityCap, site.crewLaborCost.enabled) – không cần cột / bảng mới.
-- SQL Server 2014. Rollback: database/rollback/V126__work_orders_subcontract_quantity.down.sql (từ chối khi đã có lệnh giao việc / biên bản mang chính sách).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'prj.ProjectTask', N'TaskType') IS NULL
ALTER TABLE prj.ProjectTask ADD
    TaskType nvarchar(20) NULL,
    BoqItemId bigint NULL CONSTRAINT FK_prj_ProjectTask_BoqItemId FOREIGN KEY REFERENCES est.BoqItem (Id),
    AssignedQuantity decimal(19,6) NULL,
    ContractId bigint NULL CONSTRAINT FK_prj_ProjectTask_ContractId FOREIGN KEY REFERENCES ctr.Contract (Id),
    CrewId bigint NULL CONSTRAINT FK_prj_ProjectTask_CrewId FOREIGN KEY REFERENCES res.Crew (Id);
GO
IF OBJECT_ID(N'prj.CK_prj_ProjectTask_WorkOrder', N'C') IS NULL
ALTER TABLE prj.ProjectTask ADD CONSTRAINT CK_prj_ProjectTask_WorkOrder CHECK (
    (TaskType IS NULL AND BoqItemId IS NULL AND AssignedQuantity IS NULL AND ContractId IS NULL AND CrewId IS NULL)
    OR (TaskType = N'WORK_ORDER' AND BoqItemId IS NOT NULL AND AssignedQuantity > 0
        AND ((ContractId IS NOT NULL AND CrewId IS NULL) OR (ContractId IS NULL AND CrewId IS NOT NULL))));
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_ProjectTask_BoqItemId' AND object_id = OBJECT_ID(N'prj.ProjectTask'))
    CREATE NONCLUSTERED INDEX IX_prj_ProjectTask_BoqItemId ON prj.ProjectTask (BoqItemId) INCLUDE (ContractId, CrewId, AssignedQuantity, Status, IsDeleted)
    WHERE BoqItemId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_ProjectTask_ContractId' AND object_id = OBJECT_ID(N'prj.ProjectTask'))
    CREATE NONCLUSTERED INDEX IX_prj_ProjectTask_ContractId ON prj.ProjectTask (ContractId) WHERE ContractId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_ProjectTask_CrewId' AND object_id = OBJECT_ID(N'prj.ProjectTask'))
    CREATE NONCLUSTERED INDEX IX_prj_ProjectTask_CrewId ON prj.ProjectTask (CrewId) WHERE CrewId IS NOT NULL;
GO

IF COL_LENGTH(N'acp.Acceptance', N'QuantityCapRule') IS NULL
    ALTER TABLE acp.Acceptance ADD QuantityCapRule nvarchar(10) NULL
        CONSTRAINT CK_acp_Acceptance_QuantityCapRule CHECK (QuantityCapRule IS NULL OR QuantityCapRule IN (N'NONE', N'WARN', N'BLOCK'));
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ops_ProgressEntry_ContractBoq' AND object_id = OBJECT_ID(N'ops.ProgressEntry'))
    CREATE NONCLUSTERED INDEX IX_ops_ProgressEntry_ContractBoq ON ops.ProgressEntry (ContractId, BoqItemId) INCLUDE (Quantity, Status, IsDeleted)
    WHERE ContractId IS NOT NULL;
GO

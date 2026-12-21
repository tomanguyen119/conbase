-- V116 (BAD-020 / BAD-P03): lệnh điều động thiết bị có hạng mục WBS tùy chọn.
--   eqp.Assignment.WbsItemId: hạng mục WBS (cùng dự án, đang dùng, nhận chi phí – kiểm ở EquipmentService) mà chi phí tự sinh của lệnh điều động ghi vào:
--     đơn giá ngày (chốt kỳ / thu hồi / tác vụ nền) và chi phí bảo dưỡng hoàn thành trong thời gian điều động; chi phí nhập tay không chọn WBS lấy WBS này.
--     NULL = như trước (chi phí "chưa phân bổ" WBS). Lệnh điều động cũ giữ NULL – không đổi dữ liệu có sẵn.
--   Chỉ mục IX_eqp_Assignment_WbsItemId cho khóa ngoại (SchemaGuardTests: mọi cột FK có chỉ mục).
-- SQL Server 2014. Rollback: database/rollback/V116__equipment_assignment_wbs.down.sql (từ chối khi đã có lệnh điều động gắn WBS).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'eqp.Assignment', N'WbsItemId') IS NULL
    ALTER TABLE eqp.Assignment ADD WbsItemId bigint NULL CONSTRAINT FK_eqp_Assignment_WbsItemId FOREIGN KEY REFERENCES prj.WbsItem (Id);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_Assignment_WbsItemId' AND object_id = OBJECT_ID(N'eqp.Assignment'))
    CREATE NONCLUSTERED INDEX IX_eqp_Assignment_WbsItemId ON eqp.Assignment (WbsItemId) WHERE WbsItemId IS NOT NULL;
GO

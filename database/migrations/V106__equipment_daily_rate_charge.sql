-- V106 (đợt 1 – D1-03, M-20 / BUG-07 thiết bị): đơn giá ngày của lệnh điều động thiết bị được ghi vào chi phí dự án. Additive only.
--   eqp.Assignment.ChargeDailyRate: 1 = đơn giá ngày (DailyRate) được hệ thống tính thành chi phí dự án (RENTAL, nguồn EQUIPMENT) theo kỳ chốt
--     và khi thu hồi. Lệnh điều động lập TRƯỚC bản này giữ nguyên ý nghĩa cũ (đơn giá chỉ để tham chiếu, chi phí đã/đang nhập tay ở "Chi phí vận
--     hành") → đặt 0 để không tính trùng.
--   eqp.OperatingCost.AssignmentId / PeriodFrom / PeriodTo: dòng chi phí sinh từ đơn giá ngày của một lệnh điều động, cho khoảng ngày
--     [PeriodFrom, PeriodTo]. Chỉ mục duy nhất (AssignmentId, PeriodFrom) bảo đảm mỗi ngày chỉ tính một lần (idempotent).
--   Lệnh điều động tương lai dùng trạng thái PLANNED đã có trong CK_eqp_Assignment_Status (V002) – không đổi ràng buộc.
-- Rollback: database/rollback/V106__equipment_daily_rate_charge.down.sql.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'eqp.Assignment', N'ChargeDailyRate') IS NULL
BEGIN
    ALTER TABLE eqp.Assignment ADD ChargeDailyRate bit NOT NULL CONSTRAINT DF_eqp_Assignment_ChargeDailyRate DEFAULT (1);
    -- existing assignments: the daily rate was a reference only
    EXEC (N'UPDATE eqp.Assignment SET ChargeDailyRate = 0;');
END
GO
IF COL_LENGTH(N'eqp.OperatingCost', N'AssignmentId') IS NULL
    ALTER TABLE eqp.OperatingCost ADD
        AssignmentId bigint NULL CONSTRAINT FK_eqp_OperatingCost_AssignmentId FOREIGN KEY REFERENCES eqp.Assignment (Id),
        PeriodFrom date NULL,
        PeriodTo date NULL;
GO
IF OBJECT_ID(N'eqp.CK_eqp_OperatingCost_Period', N'C') IS NULL
    ALTER TABLE eqp.OperatingCost ADD CONSTRAINT CK_eqp_OperatingCost_Period
        CHECK (AssignmentId IS NULL AND PeriodFrom IS NULL AND PeriodTo IS NULL
               OR AssignmentId IS NOT NULL AND PeriodFrom IS NOT NULL AND PeriodTo IS NOT NULL AND PeriodTo >= PeriodFrom);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_eqp_OperatingCost_AssignmentPeriod' AND object_id = OBJECT_ID(N'eqp.OperatingCost'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_eqp_OperatingCost_AssignmentPeriod ON eqp.OperatingCost (AssignmentId, PeriodFrom) INCLUDE (PeriodTo)
        WHERE AssignmentId IS NOT NULL;
GO

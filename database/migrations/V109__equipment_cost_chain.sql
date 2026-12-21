-- V109 (đợt 2 – W2-01, chuỗi chi phí thiết bị). Additive only.
--   eqp.OperatingCost.MaintenanceId: dòng chi phí sinh khi hoàn thành phiếu bảo dưỡng có chi phí (quyết định D2-2: ghi sổ chi phí dự án, loại REPAIR,
--     nguồn EQUIPMENT, cho dự án mà thiết bị đang được điều động vào ngày hoàn thành). Chỉ mục duy nhất có lọc bảo đảm mỗi phiếu chỉ ghi một lần.
--     Một dòng không thể vừa là chi phí đơn giá ngày (AssignmentId, V103) vừa là chi phí bảo dưỡng.
--   IX_eqp_OperatingCost_EquipmentProjectDate: kiểm tra trùng chi phí RENTAL / FUEL theo thiết bị, dự án, ngày (D2-5).
--   WBS / mã chi phí của chi phí máy được ghi trên bút toán fin.ProjectLedger (WbsItemId từ V063, CostCodeId) – không thêm cột trùng.
-- Rollback: database/rollback/V109__equipment_cost_chain.down.sql.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'eqp.OperatingCost', N'MaintenanceId') IS NULL
    ALTER TABLE eqp.OperatingCost ADD
        MaintenanceId bigint NULL CONSTRAINT FK_eqp_OperatingCost_MaintenanceId FOREIGN KEY REFERENCES eqp.Maintenance (Id);
GO
IF OBJECT_ID(N'eqp.CK_eqp_OperatingCost_Origin', N'C') IS NULL
    ALTER TABLE eqp.OperatingCost ADD CONSTRAINT CK_eqp_OperatingCost_Origin CHECK (MaintenanceId IS NULL OR AssignmentId IS NULL);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_eqp_OperatingCost_Maintenance' AND object_id = OBJECT_ID(N'eqp.OperatingCost'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_eqp_OperatingCost_Maintenance ON eqp.OperatingCost (MaintenanceId) WHERE MaintenanceId IS NOT NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_OperatingCost_EquipmentProjectDate' AND object_id = OBJECT_ID(N'eqp.OperatingCost'))
    CREATE NONCLUSTERED INDEX IX_eqp_OperatingCost_EquipmentProjectDate ON eqp.OperatingCost (EquipmentId, ProjectId, CostDate)
        INCLUDE (CostType, Amount, AssignmentId, MaintenanceId);
GO

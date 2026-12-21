-- Rollback V115: bỏ ops.SiteDiaryEquipment và ba cột đồng bộ WBS của prj.ProjectTask (ActualEnd, WbsSyncedAt, ProgressManualAt).
-- Mất danh sách thiết bị có cấu trúc của nhật ký (trường text EquipmentSummary vẫn còn; giờ máy đã tạo nằm ở eqp.UsageLog, không bị xóa)
-- và ngày kết thúc thực tế/nguồn đồng bộ của công việc (% tiến độ của công việc giữ nguyên giá trị hiện tại).
-- Run with the migration login: sqlcmd -b -I -i V115__wbs_task_sync_diary_equipment.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'ops.SiteDiaryEquipment', N'U') IS NOT NULL
    DROP TABLE ops.SiteDiaryEquipment;
GO
IF COL_LENGTH(N'prj.ProjectTask', N'ProgressManualAt') IS NOT NULL
    ALTER TABLE prj.ProjectTask DROP COLUMN ProgressManualAt;
GO
IF COL_LENGTH(N'prj.ProjectTask', N'WbsSyncedAt') IS NOT NULL
    ALTER TABLE prj.ProjectTask DROP COLUMN WbsSyncedAt;
GO
IF COL_LENGTH(N'prj.ProjectTask', N'ActualEnd') IS NOT NULL
    ALTER TABLE prj.ProjectTask DROP COLUMN ActualEnd;
GO
DELETE dbo.SchemaVersion WHERE Version = 115;
GO

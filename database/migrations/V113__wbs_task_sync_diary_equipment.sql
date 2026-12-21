-- V113 (Đợt 2 – W2-08): dữ liệu song song tiến độ và hiện trường (E/B4 D5, D8).
-- D5 – đồng bộ MỘT CHIỀU WBS → công việc (prj.ProjectTask gắn WbsItemId). Khi một báo cáo tiến độ được xác nhận, công việc lá (không có công việc con)
--   gắn trực tiếp hạng mục WBS đó, còn mở (Cần làm/Đang làm), nhận % tiến độ và ngày thực tế bắt đầu/kết thúc của hạng mục WBS.
--   prj.ProjectTask.ActualEnd      : ngày kết thúc thực tế (từ WBS; công việc không gắn WBS giữ NULL – ngày hoàn thành vẫn là CompletedAt).
--   prj.ProjectTask.WbsSyncedAt    : thời điểm đồng bộ gần nhất từ WBS (NULL = chưa từng đồng bộ).
--   prj.ProjectTask.ProgressManualAt: thời điểm cập nhật % bằng tay gần nhất. Quy tắc: công việc có ProgressManualAt >= WbsSyncedAt (hoặc đã cập nhật
--   tay mà chưa từng đồng bộ) KHÔNG bị ghi đè; người dùng chọn "Đồng bộ lại từ WBS" để theo WBS trở lại. Gantt → WBS KHÔNG đồng bộ.
--   Điền ngược an toàn: công việc gắn WBS đang có % > 0 (do người dùng nhập trước V113) được coi là cập nhật tay → không bị ghi đè.
-- D8 – thiết bị có cấu trúc của nhật ký công trường: ops.SiteDiaryEquipment (nhật ký → thiết bị; tùy chọn, giữ trường text EquipmentSummary cũ).
--   AssignmentId = điều động vào dự án bao trùm ngày nhật ký (NULL = không có điều động ngày đó → cảnh báo, vẫn lưu).
--   Không lưu giờ máy/nhiên liệu ở đây (không trùng eqp.UsageLog): giờ máy của ngày là eqp.UsageLog (thiết bị, dự án, ngày), có thể tạo từ nhật ký.
-- Rollback: database/rollback/V113__wbs_task_sync_diary_equipment.down.sql.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'prj.ProjectTask', N'ActualEnd') IS NULL
    ALTER TABLE prj.ProjectTask ADD ActualEnd date NULL;
GO
IF COL_LENGTH(N'prj.ProjectTask', N'WbsSyncedAt') IS NULL
    ALTER TABLE prj.ProjectTask ADD WbsSyncedAt datetime2(3) NULL;
GO
IF COL_LENGTH(N'prj.ProjectTask', N'ProgressManualAt') IS NULL
BEGIN
    ALTER TABLE prj.ProjectTask ADD ProgressManualAt datetime2(3) NULL;
    EXEC (N'UPDATE prj.ProjectTask SET ProgressManualAt = ISNULL(UpdatedAt, CreatedAt) WHERE WbsItemId IS NOT NULL AND ProgressPercent > 0;');
END
GO
IF OBJECT_ID(N'ops.SiteDiaryEquipment', N'U') IS NULL
CREATE TABLE ops.SiteDiaryEquipment (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ops_SiteDiaryEquipment PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_ops_SiteDiaryEquipment_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    DiaryId bigint NOT NULL CONSTRAINT FK_ops_SiteDiaryEquipment_DiaryId FOREIGN KEY REFERENCES ops.SiteDiary (Id),
    EquipmentId bigint NOT NULL CONSTRAINT FK_ops_SiteDiaryEquipment_EquipmentId FOREIGN KEY REFERENCES eqp.Equipment (Id),
    AssignmentId bigint NULL CONSTRAINT FK_ops_SiteDiaryEquipment_AssignmentId FOREIGN KEY REFERENCES eqp.Assignment (Id),
    Note nvarchar(500) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_ops_SiteDiaryEquipment_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy bigint NULL,
    CONSTRAINT UQ_ops_SiteDiaryEquipment UNIQUE (DiaryId, EquipmentId)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ops_SiteDiaryEquipment_EquipmentId' AND object_id = OBJECT_ID(N'ops.SiteDiaryEquipment'))
    CREATE NONCLUSTERED INDEX IX_ops_SiteDiaryEquipment_EquipmentId ON ops.SiteDiaryEquipment (EquipmentId);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ops_SiteDiaryEquipment_AssignmentId' AND object_id = OBJECT_ID(N'ops.SiteDiaryEquipment'))
    CREATE NONCLUSTERED INDEX IX_ops_SiteDiaryEquipment_AssignmentId ON ops.SiteDiaryEquipment (AssignmentId) WHERE AssignmentId IS NOT NULL;
GO

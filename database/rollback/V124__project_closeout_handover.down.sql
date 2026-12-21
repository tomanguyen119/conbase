-- Rollback V124 (D6-03): bỏ checklist hồ sơ hoàn công và biên bản bàn giao.
-- Từ chối (THROW) khi đã có dữ liệu người dùng trong prj.CloseoutChecklist / prj.CloseoutChecklistItem / prj.Handover (mẫu checklist của công ty,
-- checklist dự án, biên bản bàn giao) – rollback sẽ làm mất chúng. Tài liệu ASBUILT, mốc HANDOVER và yêu cầu duyệt cổng CĐT không bị đụng tới.
-- Cài đặt công ty project.close.* (core.Setting) không bị xóa.
-- Guard and changes are one batch (the THROW stops it). Run with the migration login: sqlcmd -b -I -i V124__project_closeout_handover.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF OBJECT_ID(N'prj.Handover', N'U') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM prj.Handover)
        THROW 50124, N''V124 rollback refused: handover records exist (prj.Handover).'', 1;');
IF OBJECT_ID(N'prj.CloseoutChecklist', N'U') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM prj.CloseoutChecklist)
        THROW 50124, N''V124 rollback refused: closeout checklists exist (prj.CloseoutChecklist).'', 1;');
BEGIN TRANSACTION;
IF OBJECT_ID(N'prj.Handover', N'U') IS NOT NULL DROP TABLE prj.Handover;
IF OBJECT_ID(N'prj.CloseoutChecklistItem', N'U') IS NOT NULL DROP TABLE prj.CloseoutChecklistItem;
IF OBJECT_ID(N'prj.CloseoutChecklist', N'U') IS NOT NULL DROP TABLE prj.CloseoutChecklist;
DELETE dbo.SchemaVersion WHERE Version = 124;
COMMIT;
GO

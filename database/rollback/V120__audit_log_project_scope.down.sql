-- Rollback V120: bỏ cột core.AuditLog.ProjectId và hai chỉ mục. Mất thông tin dự án của bản ghi kiểm toán (dữ liệu dẫn xuất);
-- bản ứng dụng trước V120 không đọc cột này. Chạy bằng tài khoản migration: sqlcmd -b -I -i V120__audit_log_project_scope.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_AuditLog_Company' AND object_id = OBJECT_ID(N'core.AuditLog'))
    DROP INDEX IX_core_AuditLog_Company ON core.AuditLog;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_AuditLog_Project' AND object_id = OBJECT_ID(N'core.AuditLog'))
    DROP INDEX IX_core_AuditLog_Project ON core.AuditLog;
GO
IF COL_LENGTH(N'core.AuditLog', N'ProjectId') IS NOT NULL
    ALTER TABLE core.AuditLog DROP COLUMN ProjectId;
GO
DELETE dbo.SchemaVersion WHERE Version = 120;
GO

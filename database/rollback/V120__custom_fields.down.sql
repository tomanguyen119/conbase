-- Rollback V120 (Đợt 7 – D7-01): bỏ core.CustomFieldValue và core.CustomFieldDefinition.
-- Từ chối (THROW) khi đã có định nghĩa trường tùy biến: gỡ bảng làm mất cấu hình và giá trị người dùng đã nhập.
-- Guard and changes are one batch (the THROW stops it). Run with the migration login: sqlcmd -b -I -i V120__custom_fields.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF OBJECT_ID(N'core.CustomFieldDefinition', N'U') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM core.CustomFieldDefinition)
        THROW 50120, N''V120 rollback refused: custom field definitions exist (core.CustomFieldDefinition).'', 1;');
BEGIN TRANSACTION;
IF OBJECT_ID(N'core.CustomFieldValue', N'U') IS NOT NULL DROP TABLE core.CustomFieldValue;
IF OBJECT_ID(N'core.CustomFieldDefinition', N'U') IS NOT NULL DROP TABLE core.CustomFieldDefinition;
DELETE dbo.SchemaVersion WHERE Version = 120;
COMMIT;
GO

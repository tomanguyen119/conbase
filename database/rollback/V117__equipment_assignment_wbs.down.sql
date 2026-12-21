-- Rollback V117 (BAD-020): bỏ eqp.Assignment.WbsItemId.
-- Từ chối (THROW) khi đã có lệnh điều động gắn WBS: đó là lựa chọn của người dùng, sẽ mất khi xóa cột. Các bút toán chi phí đã ghi (fin.ProjectLedger.WbsItemId)
-- không bị ảnh hưởng. Muốn rollback: bỏ WBS khỏi các lệnh điều động (sau khi lưu lại) rồi chạy lại.
-- Guard and changes are one batch (the THROW stops it). Run with the migration login: sqlcmd -b -I -i V117__equipment_assignment_wbs.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF COL_LENGTH(N'eqp.Assignment', N'WbsItemId') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM eqp.Assignment WHERE WbsItemId IS NOT NULL)
        THROW 50117, N''V117 rollback refused: equipment assignments carry a WBS item (eqp.Assignment.WbsItemId).'', 1;');
BEGIN TRANSACTION;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_Assignment_WbsItemId' AND object_id = OBJECT_ID(N'eqp.Assignment'))
    DROP INDEX IX_eqp_Assignment_WbsItemId ON eqp.Assignment;
IF OBJECT_ID(N'eqp.FK_eqp_Assignment_WbsItemId', N'F') IS NOT NULL ALTER TABLE eqp.Assignment DROP CONSTRAINT FK_eqp_Assignment_WbsItemId;
IF COL_LENGTH(N'eqp.Assignment', N'WbsItemId') IS NOT NULL ALTER TABLE eqp.Assignment DROP COLUMN WbsItemId;
DELETE dbo.SchemaVersion WHERE Version = 117;
COMMIT;
GO

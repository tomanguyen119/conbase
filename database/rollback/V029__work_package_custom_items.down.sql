-- Rollback of V029__work_package_custom_items.sql (run with the migration account).
-- Refuses while any work package holds an item entered outside the BOQ: those rows cannot be represented by the old schema and are never deleted here.
-- Review them first: SELECT w.PackageCode, i.* FROM sub.WorkPackageItem i JOIN sub.WorkPackage w ON w.Id = i.WorkPackageId WHERE i.BoqItemId IS NULL;
IF EXISTS (SELECT 1 FROM sub.WorkPackageItem WHERE BoqItemId IS NULL)
    THROW 50000, N'Từ chối rollback V029: có gói thầu phụ chứa hạng mục tự thêm (BoqItemId NULL). Xử lý các dòng này trước.', 1;
GO
IF OBJECT_ID(N'sub.CK_sub_WorkPackageItem_Source', N'C') IS NOT NULL ALTER TABLE sub.WorkPackageItem DROP CONSTRAINT CK_sub_WorkPackageItem_Source;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sub_WorkPackageItem_UomId' AND object_id = OBJECT_ID(N'sub.WorkPackageItem')) DROP INDEX IX_sub_WorkPackageItem_UomId ON sub.WorkPackageItem;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_sub_WorkPackageItem_ItemNo' AND object_id = OBJECT_ID(N'sub.WorkPackageItem')) DROP INDEX UX_sub_WorkPackageItem_ItemNo ON sub.WorkPackageItem;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_sub_WorkPackageItem_1' AND object_id = OBJECT_ID(N'sub.WorkPackageItem')) DROP INDEX UX_sub_WorkPackageItem_1 ON sub.WorkPackageItem;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sub_WorkPackageItem_BoqItemId' AND object_id = OBJECT_ID(N'sub.WorkPackageItem')) DROP INDEX IX_sub_WorkPackageItem_BoqItemId ON sub.WorkPackageItem;
IF OBJECT_ID(N'sub.FK_sub_WorkPackageItem_UomId', N'F') IS NOT NULL ALTER TABLE sub.WorkPackageItem DROP CONSTRAINT FK_sub_WorkPackageItem_UomId;
IF COL_LENGTH(N'sub.WorkPackageItem', N'UnitPrice') IS NOT NULL ALTER TABLE sub.WorkPackageItem DROP COLUMN UnitPrice;
IF COL_LENGTH(N'sub.WorkPackageItem', N'UomId') IS NOT NULL ALTER TABLE sub.WorkPackageItem DROP COLUMN UomId;
IF COL_LENGTH(N'sub.WorkPackageItem', N'Description') IS NOT NULL ALTER TABLE sub.WorkPackageItem DROP COLUMN Description;
IF COL_LENGTH(N'sub.WorkPackageItem', N'ItemNo') IS NOT NULL ALTER TABLE sub.WorkPackageItem DROP COLUMN ItemNo;
GO
ALTER TABLE sub.WorkPackageItem ALTER COLUMN BoqItemId bigint NOT NULL;
GO
CREATE UNIQUE NONCLUSTERED INDEX UX_sub_WorkPackageItem_1 ON sub.WorkPackageItem (WorkPackageId, BoqItemId);
CREATE NONCLUSTERED INDEX IX_sub_WorkPackageItem_BoqItemId ON sub.WorkPackageItem (BoqItemId);
IF OBJECT_ID(N'dbo.SchemaVersion', N'U') IS NOT NULL DELETE FROM dbo.SchemaVersion WHERE Version = 29;

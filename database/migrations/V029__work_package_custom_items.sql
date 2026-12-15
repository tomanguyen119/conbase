-- Subcontract work packages: work items outside the project's estimate.
--   A package line is either a work item of an approved/locked BOQ of the project (BoqItemId set, description/unit/price read from the BOQ)
--   or a work item entered on the package itself (BoqItemId NULL with its own ItemNo, Description, UomId and UnitPrice).
--   Existing rows are BOQ lines and stay valid unchanged. The BOQ quantity rule (a BOQ quantity is packaged once across active packages)
--   still applies to BOQ lines only. No data is changed by this script.
-- Rollback: database/rollback/V029__work_package_custom_items.down.sql (refuses while packages hold custom items).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON; -- filtered indexes below (sqlcmd defaults to OFF; SqlClient/SSMS to ON)
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_sub_WorkPackageItem_1' AND object_id = OBJECT_ID(N'sub.WorkPackageItem'))
    DROP INDEX UX_sub_WorkPackageItem_1 ON sub.WorkPackageItem;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sub_WorkPackageItem_BoqItemId' AND object_id = OBJECT_ID(N'sub.WorkPackageItem'))
    DROP INDEX IX_sub_WorkPackageItem_BoqItemId ON sub.WorkPackageItem;
GO
IF EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID(N'sub.WorkPackageItem') AND name = N'BoqItemId' AND is_nullable = 0)
    ALTER TABLE sub.WorkPackageItem ALTER COLUMN BoqItemId bigint NULL;
IF COL_LENGTH(N'sub.WorkPackageItem', N'ItemNo') IS NULL
    ALTER TABLE sub.WorkPackageItem ADD ItemNo nvarchar(50) NULL;
IF COL_LENGTH(N'sub.WorkPackageItem', N'Description') IS NULL
    ALTER TABLE sub.WorkPackageItem ADD Description nvarchar(1000) NULL;
IF COL_LENGTH(N'sub.WorkPackageItem', N'UomId') IS NULL
    ALTER TABLE sub.WorkPackageItem ADD UomId bigint NULL CONSTRAINT FK_sub_WorkPackageItem_UomId FOREIGN KEY REFERENCES mat.Uom (Id);
IF COL_LENGTH(N'sub.WorkPackageItem', N'UnitPrice') IS NULL
    ALTER TABLE sub.WorkPackageItem ADD UnitPrice decimal(19,4) NULL;
GO
IF OBJECT_ID(N'sub.CK_sub_WorkPackageItem_Source', N'C') IS NULL
    ALTER TABLE sub.WorkPackageItem ADD CONSTRAINT CK_sub_WorkPackageItem_Source CHECK (
        (BoqItemId IS NOT NULL AND ItemNo IS NULL AND Description IS NULL AND UomId IS NULL AND UnitPrice IS NULL)
        OR (BoqItemId IS NULL AND ItemNo IS NOT NULL AND Description IS NOT NULL AND UomId IS NOT NULL AND UnitPrice IS NOT NULL AND UnitPrice >= 0));
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_sub_WorkPackageItem_1' AND object_id = OBJECT_ID(N'sub.WorkPackageItem'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_sub_WorkPackageItem_1 ON sub.WorkPackageItem (WorkPackageId, BoqItemId) WHERE BoqItemId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_sub_WorkPackageItem_ItemNo' AND object_id = OBJECT_ID(N'sub.WorkPackageItem'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_sub_WorkPackageItem_ItemNo ON sub.WorkPackageItem (WorkPackageId, ItemNo) WHERE ItemNo IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sub_WorkPackageItem_BoqItemId' AND object_id = OBJECT_ID(N'sub.WorkPackageItem'))
    CREATE NONCLUSTERED INDEX IX_sub_WorkPackageItem_BoqItemId ON sub.WorkPackageItem (BoqItemId) WHERE BoqItemId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sub_WorkPackageItem_UomId' AND object_id = OBJECT_ID(N'sub.WorkPackageItem'))
    CREATE NONCLUSTERED INDEX IX_sub_WorkPackageItem_UomId ON sub.WorkPackageItem (UomId) WHERE UomId IS NOT NULL;
GO

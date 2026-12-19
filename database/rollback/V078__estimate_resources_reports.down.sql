-- Rollback V078 (estimate snapshot: direct cost lines and resources, exports log, Report Studio sources ESTIMATE_RESOURCE / ESTIMATE_COST).
-- Refused while an estimate has a snapshot (est.Estimate.SnapshotHash), resources (est.EstimateResource), direct cost lines (est.EstimateLine) or exports
-- (est.EstimateExport): they are the numbers the estimates were issued with – removing them would change what budgets "from estimate" and reports read.
-- Remove them only by a decided procedure. Reports, widgets, measures or field policies built on the two sources must be removed first too.
-- Run with the migration login: sqlcmd -b -i V078__estimate_resources_reports.down.sql, then DELETE dbo.SchemaVersion WHERE Version = 78.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF OBJECT_ID(N'est.EstimateResource', N'U') IS NOT NULL AND EXISTS (SELECT 1 FROM est.EstimateResource)
    THROW 50078, N'V078 rollback refused: estimate resources exist (est.EstimateResource).', 1;
IF OBJECT_ID(N'est.EstimateExport', N'U') IS NOT NULL AND EXISTS (SELECT 1 FROM est.EstimateExport)
    THROW 50078, N'V078 rollback refused: estimate exports are logged (est.EstimateExport).', 1;
IF EXISTS (SELECT 1 FROM est.EstimateLine)
    THROW 50078, N'V078 rollback refused: estimate direct cost lines exist (est.EstimateLine).', 1;
IF COL_LENGTH(N'est.Estimate', N'SnapshotHash') IS NOT NULL
    AND EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID(N'est.Estimate') AND name = N'SnapshotHash')
    EXEC (N'IF EXISTS (SELECT 1 FROM est.Estimate WHERE SnapshotHash IS NOT NULL) THROW 50078, N''V078 rollback refused: estimates have a snapshot.'', 1;');
DECLARE @src TABLE (Id bigint PRIMARY KEY);
INSERT @src SELECT Id FROM rpt.DataSource WHERE SourceCode IN (N'ESTIMATE_RESOURCE', N'ESTIMATE_COST');
IF EXISTS (SELECT 1 FROM rpt.Report WHERE DataSourceId IN (SELECT Id FROM @src))
   OR EXISTS (SELECT 1 FROM rpt.Widget WHERE DataSourceId IN (SELECT Id FROM @src))
   OR EXISTS (SELECT 1 FROM rpt.Measure WHERE DataSourceId IN (SELECT Id FROM @src))
   OR EXISTS (SELECT 1 FROM rpt.FieldPolicy fp JOIN rpt.DataSourceField f ON f.Id = fp.FieldId WHERE f.DataSourceId IN (SELECT Id FROM @src))
    THROW 50078, N'V078 rollback refused: reports, widgets, measures or field policies use the V078 report sources. Remove them first.', 1;
-- guards and changes in one batch: a refused guard stops the batch even when the script is run without sqlcmd -b
BEGIN TRANSACTION;
DELETE FROM rpt.DimensionBinding WHERE DataSourceId IN (SELECT Id FROM @src);
DELETE FROM rpt.DataSourceJoin WHERE LeftSourceId IN (SELECT Id FROM @src) OR RightSourceId IN (SELECT Id FROM @src);
DELETE FROM rpt.DataSourceField WHERE DataSourceId IN (SELECT Id FROM @src);
DELETE FROM rpt.DataSource WHERE Id IN (SELECT Id FROM @src);
IF OBJECT_ID(N'rpt.vw_EstimateCost', N'V') IS NOT NULL DROP VIEW rpt.vw_EstimateCost;
IF OBJECT_ID(N'rpt.vw_EstimateResource', N'V') IS NOT NULL DROP VIEW rpt.vw_EstimateResource;
IF OBJECT_ID(N'est.EstimateExport', N'U') IS NOT NULL DROP TABLE est.EstimateExport;
IF OBJECT_ID(N'est.EstimateResource', N'U') IS NOT NULL DROP TABLE est.EstimateResource;
IF COL_LENGTH(N'est.Estimate', N'SnapshotHash') IS NOT NULL ALTER TABLE est.Estimate DROP COLUMN SnapshotHash;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_EstimateLine_Estimate' AND object_id = OBJECT_ID(N'est.EstimateLine'))
    DROP INDEX IX_est_EstimateLine_Estimate ON est.EstimateLine;
IF OBJECT_ID(N'est.CK_est_EstimateLine_PriceSource', N'C') IS NOT NULL ALTER TABLE est.EstimateLine DROP CONSTRAINT CK_est_EstimateLine_PriceSource;
IF COL_LENGTH(N'est.EstimateLine', N'PriceSource') IS NOT NULL ALTER TABLE est.EstimateLine DROP COLUMN PriceSource;
IF COL_LENGTH(N'est.EstimateLine', N'SectionName') IS NOT NULL ALTER TABLE est.EstimateLine DROP COLUMN SectionName;
IF COL_LENGTH(N'est.EstimateLine', N'SectionNo') IS NOT NULL ALTER TABLE est.EstimateLine DROP COLUMN SectionNo;
IF COL_LENGTH(N'est.EstimateLine', N'SectionItemId') IS NOT NULL ALTER TABLE est.EstimateLine DROP COLUMN SectionItemId;
IF COL_LENGTH(N'est.EstimateLine', N'SortOrder') IS NOT NULL ALTER TABLE est.EstimateLine DROP COLUMN SortOrder;
IF COL_LENGTH(N'est.EstimateLine', N'UomText') IS NOT NULL ALTER TABLE est.EstimateLine DROP COLUMN UomText;
IF COL_LENGTH(N'est.EstimateLine', N'ItemNo') IS NOT NULL ALTER TABLE est.EstimateLine DROP COLUMN ItemNo;
IF OBJECT_ID(N'est.FK_est_EstimateLine_BoqItemId', N'F') IS NULL
    ALTER TABLE est.EstimateLine ADD CONSTRAINT FK_est_EstimateLine_BoqItemId FOREIGN KEY (BoqItemId) REFERENCES est.BoqItem (Id);
COMMIT;
GO

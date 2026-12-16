-- Rollback V068 (dimension WBS and the 13 measures it added; WBS_OVERDUE_ITEMS and other V019 measures are kept).
-- Refused while anything saved uses them: Studio reports / dashboards (current definition), Excel report templates, tenant formulas.
-- Remove or change those first (the dashboard template COST_WBS is code and goes with the application version before V068).
-- Deleted (IsDeleted = 1) reports, dashboards and templates cannot be restored from the application and are not counted.
-- Insight run history (rpt.InsightRun) is a log and only keeps the codes as text; it is left as it is.
-- Run with the migration login: sqlcmd -b -i V068__cost_wbs_measures.down.sql, then DELETE dbo.SchemaVersion WHERE Version = 68.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
DECLARE @codes TABLE (Code nvarchar(50) PRIMARY KEY);
INSERT @codes VALUES (N'WBS_BUDGET'), (N'WBS_COMMITTED'), (N'WBS_INCURRED'), (N'WBS_PAID'), (N'WBS_FORECAST_ETC'), (N'WBS_UNCOMMITTED'), (N'WBS_PLANNED_MONTH'), (N'WBS_INCURRED_MONTH'), (N'WBS_SETTLED_COST'), (N'WBS_SETTLEMENT_COUNT'), (N'WBS_COMMITTED_PCT'), (N'WBS_INCURRED_PCT'), (N'WBS_OVER_BUDGET');
IF EXISTS (SELECT 1 FROM rpt.Report r WHERE r.IsDeleted = 0 AND (r.DefinitionJson LIKE N'%"dimension":"WBS"%'
              OR EXISTS (SELECT 1 FROM @codes c WHERE r.DefinitionJson LIKE N'%"' + c.Code + N'"%')))
   OR EXISTS (SELECT 1 FROM rpt.Dashboard d WHERE d.IsDeleted = 0 AND (d.DefinitionJson LIKE N'%"dimension":"WBS"%'
              OR EXISTS (SELECT 1 FROM @codes c WHERE d.DefinitionJson LIKE N'%"' + c.Code + N'"%')))
   OR EXISTS (SELECT 1 FROM rpt.ReportTemplate t WHERE t.IsDeleted = 0 AND (t.MappingJson LIKE N'%"WBS"%'
              OR EXISTS (SELECT 1 FROM @codes c WHERE t.MappingJson LIKE N'%"' + c.Code + N'"%')))
   OR EXISTS (SELECT 1 FROM rpt.Measure m JOIN @codes c ON m.Expression LIKE N'%[[]' + c.Code + N']%' WHERE m.TenantId IS NOT NULL)
    THROW 50068, N'V068 rollback refused: saved reports, dashboards, report templates or tenant formulas use the WBS dimension or WBS_ measures. Remove them first.', 1;
GO
BEGIN TRANSACTION;
DECLARE @codes TABLE (Code nvarchar(50) PRIMARY KEY);
INSERT @codes VALUES (N'WBS_BUDGET'), (N'WBS_COMMITTED'), (N'WBS_INCURRED'), (N'WBS_PAID'), (N'WBS_FORECAST_ETC'), (N'WBS_UNCOMMITTED'), (N'WBS_PLANNED_MONTH'), (N'WBS_INCURRED_MONTH'), (N'WBS_SETTLED_COST'), (N'WBS_SETTLEMENT_COUNT'), (N'WBS_COMMITTED_PCT'), (N'WBS_INCURRED_PCT'), (N'WBS_OVER_BUDGET');
DELETE v FROM rpt.MeasureVersion v JOIN rpt.Measure m ON m.Id = v.MeasureId WHERE m.TenantId IS NULL AND m.MeasureCode IN (SELECT Code FROM @codes);
DELETE FROM rpt.Measure WHERE TenantId IS NULL AND MeasureCode IN (SELECT Code FROM @codes);
DELETE b FROM rpt.DimensionBinding b JOIN rpt.Dimension d ON d.Id = b.DimensionId WHERE d.TenantId IS NULL AND d.DimensionCode = N'WBS';
DELETE FROM rpt.Dimension WHERE TenantId IS NULL AND DimensionCode = N'WBS';
COMMIT;
GO

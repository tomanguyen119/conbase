-- Rollback V067 (cost settlement by WBS / project, Report Studio sources for project cost management).
-- Refused while cost settlements exist: a settlement is an approved business record (removing it would silently re-open settled WBS items);
-- cancel / archive them by a decided procedure first. Reports, widgets or measures built on the new sources must be removed first too
-- (their rows reference rpt.DataSource); the script refuses if any exist. Ledger, allocations, budgets and mappings are untouched.
-- Run with the migration login: sqlcmd -b -i V067__cost_settlement.down.sql, then DELETE dbo.SchemaVersion WHERE Version = 67.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF OBJECT_ID(N'fin.CostSettlement', N'U') IS NOT NULL AND EXISTS (SELECT 1 FROM fin.CostSettlement)
    THROW 50067, N'V067 rollback refused: cost settlements exist (fin.CostSettlement). Remove them by a decided procedure first.', 1;
GO
DECLARE @src TABLE (Id bigint PRIMARY KEY);
INSERT @src SELECT Id FROM rpt.DataSource WHERE SourceCode IN (N'COST_CONTROL', N'COST_MONTHLY', N'BOQ_MAPPING', N'PROJECT_PROFIT', N'COST_SETTLEMENT');
IF EXISTS (SELECT 1 FROM rpt.Report WHERE DataSourceId IN (SELECT Id FROM @src))
   OR EXISTS (SELECT 1 FROM rpt.Widget WHERE DataSourceId IN (SELECT Id FROM @src))
   OR EXISTS (SELECT 1 FROM rpt.Measure WHERE DataSourceId IN (SELECT Id FROM @src))
   OR EXISTS (SELECT 1 FROM rpt.FieldPolicy fp JOIN rpt.DataSourceField f ON f.Id = fp.FieldId WHERE f.DataSourceId IN (SELECT Id FROM @src))
    THROW 50067, N'V067 rollback refused: reports, widgets, measures or field policies use the V067 report sources. Remove them first.', 1;
GO
BEGIN TRANSACTION;
DECLARE @src TABLE (Id bigint PRIMARY KEY);
INSERT @src SELECT Id FROM rpt.DataSource WHERE SourceCode IN (N'COST_CONTROL', N'COST_MONTHLY', N'BOQ_MAPPING', N'PROJECT_PROFIT', N'COST_SETTLEMENT');
DELETE FROM rpt.DimensionBinding WHERE DataSourceId IN (SELECT Id FROM @src);
DELETE FROM rpt.DataSourceJoin WHERE LeftSourceId IN (SELECT Id FROM @src) OR RightSourceId IN (SELECT Id FROM @src);
DELETE FROM rpt.DataSourceField WHERE DataSourceId IN (SELECT Id FROM @src);
DELETE FROM rpt.DataSource WHERE Id IN (SELECT Id FROM @src);
IF OBJECT_ID(N'rpt.vw_CostSettlement', N'V') IS NOT NULL DROP VIEW rpt.vw_CostSettlement;
IF OBJECT_ID(N'rpt.vw_ProjectProfitability', N'V') IS NOT NULL DROP VIEW rpt.vw_ProjectProfitability;
IF OBJECT_ID(N'rpt.vw_BoqMapping', N'V') IS NOT NULL DROP VIEW rpt.vw_BoqMapping;
IF OBJECT_ID(N'rpt.vw_ProjectCostMonthly', N'V') IS NOT NULL DROP VIEW rpt.vw_ProjectCostMonthly;
IF OBJECT_ID(N'rpt.vw_ProjectCostControl', N'V') IS NOT NULL DROP VIEW rpt.vw_ProjectCostControl;
IF OBJECT_ID(N'fin.CostSettlementLine', N'U') IS NOT NULL DROP TABLE fin.CostSettlementLine;
IF OBJECT_ID(N'fin.CostSettlement', N'U') IS NOT NULL DROP TABLE fin.CostSettlement;
COMMIT;
GO

-- Rollback V065: cost forecasts go back to one figure per cost code and day; the EAC method per project is dropped.
-- Refused (nothing changed; run with sqlcmd -b so the script stops) while a forecast is entered for a WBS item – it could not be told apart from the
-- forecast of its cost code after the rollback. Delete or merge those first (a decision for the project's cost controller), then run again.
-- Data kept: every forecast per cost code (estimate to complete, note); remaining-quantity forecasts keep their worked-out estimate to complete.
-- Data lost: the method, remaining quantity and unit cost of forecasts, and the per-project EAC method (EAC goes back to COMMITTED).
-- Back up first; run as the migration login; delete the V065 row from dbo.SchemaVersion; redeploy the application version before V065.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'fin.CostForecast', N'WbsItemId') IS NOT NULL
BEGIN
    IF EXISTS (SELECT 1 FROM fin.CostForecast WHERE WbsItemId IS NOT NULL)
        THROW 50065, N'V065 rollback refused: forecasts by WBS item exist (fin.CostForecast.WbsItemId). Delete or merge them first.', 1;
END
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_CostForecast_WbsItemId' AND object_id = OBJECT_ID(N'fin.CostForecast'))
    DROP INDEX IX_fin_CostForecast_WbsItemId ON fin.CostForecast;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_fin_CostForecast_Key' AND object_id = OBJECT_ID(N'fin.CostForecast'))
    DROP INDEX UX_fin_CostForecast_Key ON fin.CostForecast;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_fin_CostForecast_1' AND object_id = OBJECT_ID(N'fin.CostForecast'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_fin_CostForecast_1 ON fin.CostForecast (ProjectId, CostCodeId, ForecastDate);
GO
IF OBJECT_ID(N'fin.CK_fin_CostForecast_Method', N'C') IS NOT NULL ALTER TABLE fin.CostForecast DROP CONSTRAINT CK_fin_CostForecast_Method;
IF OBJECT_ID(N'fin.DF_fin_CostForecast_Method', N'D') IS NOT NULL ALTER TABLE fin.CostForecast DROP CONSTRAINT DF_fin_CostForecast_Method;
IF OBJECT_ID(N'fin.FK_fin_CostForecast_WbsItemId', N'F') IS NOT NULL ALTER TABLE fin.CostForecast DROP CONSTRAINT FK_fin_CostForecast_WbsItemId;
GO
IF COL_LENGTH(N'fin.CostForecast', N'UnitCost') IS NOT NULL ALTER TABLE fin.CostForecast DROP COLUMN UnitCost;
IF COL_LENGTH(N'fin.CostForecast', N'RemainingQuantity') IS NOT NULL ALTER TABLE fin.CostForecast DROP COLUMN RemainingQuantity;
IF COL_LENGTH(N'fin.CostForecast', N'Method') IS NOT NULL ALTER TABLE fin.CostForecast DROP COLUMN Method;
IF COL_LENGTH(N'fin.CostForecast', N'WbsItemId') IS NOT NULL ALTER TABLE fin.CostForecast DROP COLUMN WbsItemId;
GO
IF OBJECT_ID(N'fin.CK_fin_ProjectCostPolicy_EacMethod', N'C') IS NOT NULL ALTER TABLE fin.ProjectCostPolicy DROP CONSTRAINT CK_fin_ProjectCostPolicy_EacMethod;
IF OBJECT_ID(N'fin.DF_fin_ProjectCostPolicy_EacMethod', N'D') IS NOT NULL ALTER TABLE fin.ProjectCostPolicy DROP CONSTRAINT DF_fin_ProjectCostPolicy_EacMethod;
IF COL_LENGTH(N'fin.ProjectCostPolicy', N'EacMethod') IS NOT NULL ALTER TABLE fin.ProjectCostPolicy DROP COLUMN EacMethod;
GO

-- V065: cost forecast by WBS item and estimate-at-completion method per project.
-- fin.CostForecast gains WbsItemId (NULL = the cost code as a whole, as before), Method (MANUAL: the estimate to complete is typed; REMAINING_QTY:
--   remaining quantity × unit cost), RemainingQuantity and UnitCost. The unique key becomes (project, cost code, WBS item, day).
-- fin.ProjectCostPolicy.EacMethod: how the estimate at completion of a WBS × cost code row without a forecast is worked out:
--   COMMITTED (default – unchanged behaviour: the larger of commitment and incurred cost), BUDGET_REMAINING (at least the budget),
--   CPI (budget ÷ cost performance index, from the WBS progress; falls back to BUDGET_REMAINING without progress).
-- Existing forecasts keep their values (WbsItemId NULL, Method MANUAL). Rollback: database/rollback/V065__forecast_eac.down.sql.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF COL_LENGTH(N'fin.CostForecast', N'WbsItemId') IS NULL
    ALTER TABLE fin.CostForecast ADD WbsItemId bigint NULL CONSTRAINT FK_fin_CostForecast_WbsItemId FOREIGN KEY REFERENCES prj.WbsItem (Id);
IF COL_LENGTH(N'fin.CostForecast', N'Method') IS NULL
    ALTER TABLE fin.CostForecast ADD Method nvarchar(20) NOT NULL CONSTRAINT DF_fin_CostForecast_Method DEFAULT (N'MANUAL');
IF COL_LENGTH(N'fin.CostForecast', N'RemainingQuantity') IS NULL
    ALTER TABLE fin.CostForecast ADD RemainingQuantity decimal(19,6) NULL;
IF COL_LENGTH(N'fin.CostForecast', N'UnitCost') IS NULL
    ALTER TABLE fin.CostForecast ADD UnitCost decimal(19,4) NULL;
GO
IF OBJECT_ID(N'fin.CK_fin_CostForecast_Method', N'C') IS NULL
    ALTER TABLE fin.CostForecast ADD CONSTRAINT CK_fin_CostForecast_Method CHECK (
        (Method = N'MANUAL' AND RemainingQuantity IS NULL AND UnitCost IS NULL)
        OR (Method = N'REMAINING_QTY' AND RemainingQuantity >= 0 AND UnitCost >= 0));
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_fin_CostForecast_1' AND object_id = OBJECT_ID(N'fin.CostForecast'))
    DROP INDEX UX_fin_CostForecast_1 ON fin.CostForecast;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_fin_CostForecast_Key' AND object_id = OBJECT_ID(N'fin.CostForecast'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_fin_CostForecast_Key ON fin.CostForecast (ProjectId, CostCodeId, WbsItemId, ForecastDate);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_CostForecast_WbsItemId' AND object_id = OBJECT_ID(N'fin.CostForecast'))
    CREATE NONCLUSTERED INDEX IX_fin_CostForecast_WbsItemId ON fin.CostForecast (WbsItemId) WHERE WbsItemId IS NOT NULL;
GO

IF COL_LENGTH(N'fin.ProjectCostPolicy', N'EacMethod') IS NULL
    ALTER TABLE fin.ProjectCostPolicy ADD EacMethod nvarchar(20) NOT NULL CONSTRAINT DF_fin_ProjectCostPolicy_EacMethod DEFAULT (N'COMMITTED');
GO
IF OBJECT_ID(N'fin.CK_fin_ProjectCostPolicy_EacMethod', N'C') IS NULL
    ALTER TABLE fin.ProjectCostPolicy ADD CONSTRAINT CK_fin_ProjectCostPolicy_EacMethod CHECK (EacMethod IN (N'COMMITTED', N'BUDGET_REMAINING', N'CPI'));
GO

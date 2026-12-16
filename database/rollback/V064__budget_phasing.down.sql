-- Rollback V064: drops the monthly phasing of budget lines and the budget-overrun rule.
-- Data kept: every budget, budget line (amount, cost code, WBS), the estimate link of budgets (column from V002) and every ledger entry.
-- Data lost: the monthly phasing of budget lines and the per-project budget-overrun rule (commitments are no longer checked against the budget).
-- Back up first; run as the migration login; delete the V064 row from dbo.SchemaVersion; redeploy the application version before V064.
-- Roll back V065 first when it is applied.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'fin.BudgetLinePeriod', N'U') IS NOT NULL DROP TABLE fin.BudgetLinePeriod;
GO
IF OBJECT_ID(N'fin.CK_fin_ProjectCostPolicy_BudgetOverrunRule', N'C') IS NOT NULL
    ALTER TABLE fin.ProjectCostPolicy DROP CONSTRAINT CK_fin_ProjectCostPolicy_BudgetOverrunRule;
IF OBJECT_ID(N'fin.DF_fin_ProjectCostPolicy_BudgetOverrunRule', N'D') IS NOT NULL
    ALTER TABLE fin.ProjectCostPolicy DROP CONSTRAINT DF_fin_ProjectCostPolicy_BudgetOverrunRule;
IF COL_LENGTH(N'fin.ProjectCostPolicy', N'BudgetOverrunRule') IS NOT NULL
    ALTER TABLE fin.ProjectCostPolicy DROP COLUMN BudgetOverrunRule;
GO

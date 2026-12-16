-- V064: project budget by WBS × CBS with monthly phasing, budget from an approved estimate / Excel, and the budget-overrun rule.
-- fin.BudgetLinePeriod: the planned amount of a budget line per month (first day of the month). The months of a line add up to at most the line amount
--   (the rest is "not phased"); copied with the lines when a new budget version is made.
-- fin.ProjectCostPolicy.BudgetOverrunRule: what happens when a commitment would take the cost of a code (or of the project) over the current budget:
--   NONE (default – unchanged behaviour), WARN (shown on the cost control screen), BLOCK (the approval that posts the commitment is refused).
-- No existing data is changed: projects keep NONE, budget lines have no phasing until someone enters it.
-- Rollback: database/rollback/V064__budget_phasing.down.sql.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'fin.BudgetLinePeriod', N'U') IS NULL
CREATE TABLE fin.BudgetLinePeriod (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_fin_BudgetLinePeriod PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_fin_BudgetLinePeriod_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    BudgetLineId bigint NOT NULL CONSTRAINT FK_fin_BudgetLinePeriod_BudgetLineId FOREIGN KEY REFERENCES fin.BudgetLine (Id),
    PeriodMonth date NOT NULL,
    Amount decimal(19,4) NOT NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_fin_BudgetLinePeriod_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_fin_BudgetLinePeriod_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    CONSTRAINT CK_fin_BudgetLinePeriod_Month CHECK (DAY(PeriodMonth) = 1),
    CONSTRAINT CK_fin_BudgetLinePeriod_Amount CHECK (Amount >= 0)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_fin_BudgetLinePeriod_LineMonth' AND object_id = OBJECT_ID(N'fin.BudgetLinePeriod'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_fin_BudgetLinePeriod_LineMonth ON fin.BudgetLinePeriod (BudgetLineId, PeriodMonth) INCLUDE (Amount);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_BudgetLinePeriod_TenantId' AND object_id = OBJECT_ID(N'fin.BudgetLinePeriod'))
    CREATE NONCLUSTERED INDEX IX_fin_BudgetLinePeriod_TenantId ON fin.BudgetLinePeriod (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_BudgetLinePeriod_CreatedBy' AND object_id = OBJECT_ID(N'fin.BudgetLinePeriod'))
    CREATE NONCLUSTERED INDEX IX_fin_BudgetLinePeriod_CreatedBy ON fin.BudgetLinePeriod (CreatedBy) WHERE CreatedBy IS NOT NULL;
GO

IF COL_LENGTH(N'fin.ProjectCostPolicy', N'BudgetOverrunRule') IS NULL
    ALTER TABLE fin.ProjectCostPolicy ADD BudgetOverrunRule nvarchar(10) NOT NULL CONSTRAINT DF_fin_ProjectCostPolicy_BudgetOverrunRule DEFAULT (N'NONE');
GO
IF OBJECT_ID(N'fin.CK_fin_ProjectCostPolicy_BudgetOverrunRule', N'C') IS NULL
    ALTER TABLE fin.ProjectCostPolicy ADD CONSTRAINT CK_fin_ProjectCostPolicy_BudgetOverrunRule CHECK (BudgetOverrunRule IN (N'NONE', N'WARN', N'BLOCK'));
GO

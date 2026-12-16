-- V067 Cost settlement by WBS / phase / project + Report Studio sources for project cost management (docs/18-project-cost-management.md, step 5).
-- fin.CostSettlement: the cost of a WBS item (and everything under it – a phase is a WBS node) or of the whole project (WbsItemId NULL) is settled at a date.
--   DRAFT → PENDING_APPROVAL → APPROVED (settled: new cost documents on that scope are refused by the cost gate, rule WBS_SETTLED)
--   APPROVED → REOPEN_PENDING (reopen request with a reason, approved through the same workflow) → REOPENED (cost can be posted again; history kept).
--   A draft can be CANCELLED. At most one open settlement (DRAFT / PENDING_APPROVAL / APPROVED / REOPEN_PENDING) per (project, scope).
-- fin.CostSettlementLine: the snapshot frozen at approval request time – budget / committed / incurred / paid / ETC / EAC by WBS × cost code of the scope,
--   taken from cost control (V065). Ledger entries, allocations and budgets are never rewritten by a settlement.
-- Report Studio (pattern V019): rpt.vw_ProjectCostControl, rpt.vw_ProjectCostMonthly, rpt.vw_BoqMapping, rpt.vw_ProjectProfitability,
--   rpt.vw_CostSettlement – registered in rpt.DataSource with their permission, fields, descriptions and the relationship to PROJECT.
-- No existing data is changed. Rollback: database/rollback/V067__cost_settlement.down.sql (refused while settlements exist).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'fin.CostSettlement', N'U') IS NULL
CREATE TABLE fin.CostSettlement (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_fin_CostSettlement PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_fin_CostSettlement_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_fin_CostSettlement_CompanyId FOREIGN KEY REFERENCES core.Company (Id),
    ProjectId bigint NOT NULL CONSTRAINT FK_fin_CostSettlement_ProjectId FOREIGN KEY REFERENCES prj.Project (Id),
    -- NULL = the whole project
    WbsItemId bigint NULL CONSTRAINT FK_fin_CostSettlement_WbsItemId FOREIGN KEY REFERENCES prj.WbsItem (Id),
    SettlementNo nvarchar(30) NOT NULL,
    AsOfDate date NOT NULL,
    Status nvarchar(20) NOT NULL CONSTRAINT DF_fin_CostSettlement_Status DEFAULT (N'DRAFT'),
    Note nvarchar(1000) NULL,
    Budget decimal(19,4) NOT NULL CONSTRAINT DF_fin_CostSettlement_Budget DEFAULT (0),
    Committed decimal(19,4) NOT NULL CONSTRAINT DF_fin_CostSettlement_Committed DEFAULT (0),
    Incurred decimal(19,4) NOT NULL CONSTRAINT DF_fin_CostSettlement_Incurred DEFAULT (0),
    Settled decimal(19,4) NOT NULL CONSTRAINT DF_fin_CostSettlement_Settled DEFAULT (0),
    EstimateAtCompletion decimal(19,4) NOT NULL CONSTRAINT DF_fin_CostSettlement_Eac DEFAULT (0),
    WorkflowInstanceId bigint NULL CONSTRAINT FK_fin_CostSettlement_WorkflowInstanceId FOREIGN KEY REFERENCES wf.WorkflowInstance (Id),
    SubmittedAt datetime2(3) NULL,
    ApprovedAt datetime2(3) NULL,
    ReopenReason nvarchar(1000) NULL,
    ReopenRequestedAt datetime2(3) NULL,
    ReopenRequestedBy bigint NULL CONSTRAINT FK_fin_CostSettlement_ReopenRequestedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    ReopenedAt datetime2(3) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_fin_CostSettlement_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_fin_CostSettlement_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_fin_CostSettlement_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_fin_CostSettlement_Status CHECK (Status IN (N'DRAFT', N'PENDING_APPROVAL', N'APPROVED', N'REOPEN_PENDING', N'REOPENED', N'CANCELLED')),
    CONSTRAINT CK_fin_CostSettlement_Approved CHECK (Status NOT IN (N'APPROVED', N'REOPEN_PENDING', N'REOPENED') OR ApprovedAt IS NOT NULL),
    CONSTRAINT CK_fin_CostSettlement_Reopen CHECK (Status NOT IN (N'REOPEN_PENDING', N'REOPENED') OR ReopenReason IS NOT NULL)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_fin_CostSettlement_No' AND object_id = OBJECT_ID(N'fin.CostSettlement'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_fin_CostSettlement_No ON fin.CostSettlement (CompanyId, SettlementNo);
-- one open settlement per scope (NULL WbsItemId = project scope counts as one value in a unique index)
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_fin_CostSettlement_OpenScope' AND object_id = OBJECT_ID(N'fin.CostSettlement'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_fin_CostSettlement_OpenScope ON fin.CostSettlement (ProjectId, WbsItemId)
        WHERE Status IN (N'DRAFT', N'PENDING_APPROVAL', N'APPROVED', N'REOPEN_PENDING');
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_CostSettlement_Project' AND object_id = OBJECT_ID(N'fin.CostSettlement'))
    CREATE NONCLUSTERED INDEX IX_fin_CostSettlement_Project ON fin.CostSettlement (ProjectId, Status) INCLUDE (WbsItemId, AsOfDate);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_CostSettlement_TenantId' AND object_id = OBJECT_ID(N'fin.CostSettlement'))
    CREATE NONCLUSTERED INDEX IX_fin_CostSettlement_TenantId ON fin.CostSettlement (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_CostSettlement_WbsItemId' AND object_id = OBJECT_ID(N'fin.CostSettlement'))
    CREATE NONCLUSTERED INDEX IX_fin_CostSettlement_WbsItemId ON fin.CostSettlement (WbsItemId) WHERE WbsItemId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_CostSettlement_WorkflowInstanceId' AND object_id = OBJECT_ID(N'fin.CostSettlement'))
    CREATE NONCLUSTERED INDEX IX_fin_CostSettlement_WorkflowInstanceId ON fin.CostSettlement (WorkflowInstanceId) WHERE WorkflowInstanceId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_CostSettlement_ReopenRequestedBy' AND object_id = OBJECT_ID(N'fin.CostSettlement'))
    CREATE NONCLUSTERED INDEX IX_fin_CostSettlement_ReopenRequestedBy ON fin.CostSettlement (ReopenRequestedBy) WHERE ReopenRequestedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_CostSettlement_CreatedBy' AND object_id = OBJECT_ID(N'fin.CostSettlement'))
    CREATE NONCLUSTERED INDEX IX_fin_CostSettlement_CreatedBy ON fin.CostSettlement (CreatedBy) WHERE CreatedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_CostSettlement_UpdatedBy' AND object_id = OBJECT_ID(N'fin.CostSettlement'))
    CREATE NONCLUSTERED INDEX IX_fin_CostSettlement_UpdatedBy ON fin.CostSettlement (UpdatedBy) WHERE UpdatedBy IS NOT NULL;
GO

IF OBJECT_ID(N'fin.CostSettlementLine', N'U') IS NULL
CREATE TABLE fin.CostSettlementLine (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_fin_CostSettlementLine PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_fin_CostSettlementLine_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    SettlementId bigint NOT NULL CONSTRAINT FK_fin_CostSettlementLine_SettlementId FOREIGN KEY REFERENCES fin.CostSettlement (Id),
    WbsItemId bigint NULL CONSTRAINT FK_fin_CostSettlementLine_WbsItemId FOREIGN KEY REFERENCES prj.WbsItem (Id),
    CostCodeId bigint NULL CONSTRAINT FK_fin_CostSettlementLine_CostCodeId FOREIGN KEY REFERENCES est.CostCode (Id),
    Budget decimal(19,4) NOT NULL,
    Committed decimal(19,4) NOT NULL,
    Incurred decimal(19,4) NOT NULL,
    Settled decimal(19,4) NOT NULL,
    EstimateToComplete decimal(19,4) NOT NULL,
    EstimateAtCompletion decimal(19,4) NOT NULL,
    Variance decimal(19,4) NOT NULL,
    SortOrder int NOT NULL CONSTRAINT DF_fin_CostSettlementLine_SortOrder DEFAULT (0)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_CostSettlementLine_SettlementId' AND object_id = OBJECT_ID(N'fin.CostSettlementLine'))
    CREATE NONCLUSTERED INDEX IX_fin_CostSettlementLine_SettlementId ON fin.CostSettlementLine (SettlementId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_CostSettlementLine_TenantId' AND object_id = OBJECT_ID(N'fin.CostSettlementLine'))
    CREATE NONCLUSTERED INDEX IX_fin_CostSettlementLine_TenantId ON fin.CostSettlementLine (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_CostSettlementLine_WbsItemId' AND object_id = OBJECT_ID(N'fin.CostSettlementLine'))
    CREATE NONCLUSTERED INDEX IX_fin_CostSettlementLine_WbsItemId ON fin.CostSettlementLine (WbsItemId) WHERE WbsItemId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_CostSettlementLine_CostCodeId' AND object_id = OBJECT_ID(N'fin.CostSettlementLine'))
    CREATE NONCLUSTERED INDEX IX_fin_CostSettlementLine_CostCodeId ON fin.CostSettlementLine (CostCodeId) WHERE CostCodeId IS NOT NULL;
GO

-- ---------------------------------------------------------------- Report Studio views (TenantId / CompanyId / ProjectId exposed, soft-deleted rows excluded)
-- Cost control facts by project × WBS × cost code: current budget, committed / incurred cost after allocation (fin.fn_ProjectCostAllocated, as the cost
-- control screen), payments, and the latest forecast cost to complete. EAC is NOT computed here (it depends on each project's EAC method): the cost
-- control screen and the AI tools give it.
CREATE OR ALTER VIEW rpt.vw_ProjectCostControl AS
WITH prj AS (
    SELECT p.TenantId, p.CompanyId, p.Id, p.ProjectCode, p.ProjectName, CAST(cu.DecimalPlaces AS int) AS Decimals
    FROM prj.Project p JOIN core.Currency cu ON cu.Id = p.CurrencyId WHERE p.IsDeleted = 0),
bud AS (
    SELECT b.ProjectId, l.CostCodeId, l.WbsItemId, SUM(l.Amount) AS Amount FROM fin.BudgetLine l JOIN fin.Budget b ON b.Id = l.BudgetId
    WHERE b.IsCurrent = 1 AND b.IsDeleted = 0 GROUP BY b.ProjectId, l.CostCodeId, l.WbsItemId),
alloc AS (
    SELECT prj.Id AS ProjectId, f.CostCodeId, f.WbsItemId, SUM(CASE WHEN f.Stage = N'COMMITTED' THEN f.Amount ELSE 0 END) AS Committed,
           SUM(CASE WHEN f.Stage = N'INCURRED' THEN f.Amount ELSE 0 END) AS Incurred
    FROM prj CROSS APPLY fin.fn_ProjectCostAllocated(prj.TenantId, prj.Id, prj.Decimals) f GROUP BY prj.Id, f.CostCodeId, f.WbsItemId),
st AS (
    SELECT e.ProjectId, e.CostCodeId, e.WbsItemId, SUM(e.Amount) AS Settled FROM fin.ProjectLedger e
    WHERE e.Category = N'COST' AND e.Stage = N'SETTLED' AND e.ProjectId IS NOT NULL GROUP BY e.ProjectId, e.CostCodeId, e.WbsItemId),
fc AS (
    SELECT f.ProjectId, f.CostCodeId, f.WbsItemId, f.EstimateToComplete, f.ForecastDate,
           ROW_NUMBER() OVER (PARTITION BY f.ProjectId, f.CostCodeId, f.WbsItemId ORDER BY f.ForecastDate DESC, f.Id DESC) AS rn
    FROM fin.CostForecast f),
k AS (SELECT ProjectId, CostCodeId, WbsItemId FROM bud UNION SELECT ProjectId, CostCodeId, WbsItemId FROM alloc
      UNION SELECT ProjectId, CostCodeId, WbsItemId FROM st UNION SELECT ProjectId, CostCodeId, WbsItemId FROM fc WHERE rn = 1)
SELECT prj.TenantId, prj.CompanyId, k.ProjectId, prj.ProjectCode, prj.ProjectName, w.WbsCode, w.WbsName, w.Level AS WbsLevel, w.ProgressPercent,
       cc.CostCode, cc.CostName, ISNULL(bud.Amount, 0) AS Budget, ISNULL(alloc.Committed, 0) AS Committed, ISNULL(alloc.Incurred, 0) AS Incurred,
       ISNULL(st.Settled, 0) AS Paid, fc.EstimateToComplete AS ForecastEtc, fc.ForecastDate,
       ISNULL(bud.Amount, 0) - ISNULL(alloc.Committed, 0) AS BudgetUncommitted, ISNULL(bud.Amount, 0) - ISNULL(alloc.Incurred, 0) AS BudgetUnspent,
       CAST(CASE WHEN k.WbsItemId IS NULL THEN 0 ELSE 1 END AS bit) AS HasWbs,
       CAST(CASE WHEN EXISTS (
            SELECT 1 FROM fin.CostSettlement s
            WHERE s.ProjectId = k.ProjectId AND s.Status IN (N'APPROVED', N'REOPEN_PENDING')
              AND (s.WbsItemId IS NULL OR s.WbsItemId = k.WbsItemId)) THEN 1 ELSE 0 END AS bit) AS IsSettled
FROM k JOIN prj ON prj.Id = k.ProjectId
LEFT JOIN prj.WbsItem w ON w.Id = k.WbsItemId
LEFT JOIN est.CostCode cc ON cc.Id = k.CostCodeId
LEFT JOIN bud ON bud.ProjectId = k.ProjectId AND EXISTS (SELECT bud.CostCodeId, bud.WbsItemId INTERSECT SELECT k.CostCodeId, k.WbsItemId)
LEFT JOIN alloc ON alloc.ProjectId = k.ProjectId AND EXISTS (SELECT alloc.CostCodeId, alloc.WbsItemId INTERSECT SELECT k.CostCodeId, k.WbsItemId)
LEFT JOIN st ON st.ProjectId = k.ProjectId AND EXISTS (SELECT st.CostCodeId, st.WbsItemId INTERSECT SELECT k.CostCodeId, k.WbsItemId)
LEFT JOIN fc ON fc.rn = 1 AND fc.ProjectId = k.ProjectId AND EXISTS (SELECT fc.CostCodeId, fc.WbsItemId INTERSECT SELECT k.CostCodeId, k.WbsItemId);
GO
-- Planned (budget phased by month, V064) vs incurred cost (after allocation) by project × month × WBS × cost code.
CREATE OR ALTER VIEW rpt.vw_ProjectCostMonthly AS
WITH prj AS (
    SELECT p.TenantId, p.CompanyId, p.Id, p.ProjectCode, p.ProjectName, CAST(cu.DecimalPlaces AS int) AS Decimals
    FROM prj.Project p JOIN core.Currency cu ON cu.Id = p.CurrencyId WHERE p.IsDeleted = 0),
m AS (
    SELECT b.ProjectId, bp.PeriodMonth AS PeriodMonth, l.WbsItemId, l.CostCodeId, bp.Amount AS Planned, CAST(0 AS decimal(19,4)) AS Incurred
    FROM fin.BudgetLinePeriod bp JOIN fin.BudgetLine l ON l.Id = bp.BudgetLineId JOIN fin.Budget b ON b.Id = l.BudgetId
    WHERE b.IsCurrent = 1 AND b.IsDeleted = 0
    UNION ALL
    SELECT prj.Id, DATEFROMPARTS(YEAR(f.EntryDate), MONTH(f.EntryDate), 1), f.WbsItemId, f.CostCodeId, CAST(0 AS decimal(19,4)), f.Amount
    FROM prj CROSS APPLY fin.fn_ProjectCostAllocated(prj.TenantId, prj.Id, prj.Decimals) f WHERE f.Stage = N'INCURRED')
SELECT prj.TenantId, prj.CompanyId, m.ProjectId, prj.ProjectCode, prj.ProjectName, m.PeriodMonth, w.WbsCode, w.WbsName, cc.CostCode, cc.CostName,
       SUM(m.Planned) AS Planned, SUM(m.Incurred) AS Incurred, SUM(m.Planned) - SUM(m.Incurred) AS Difference
FROM m JOIN prj ON prj.Id = m.ProjectId
LEFT JOIN prj.WbsItem w ON w.Id = m.WbsItemId
LEFT JOIN est.CostCode cc ON cc.Id = m.CostCodeId
GROUP BY prj.TenantId, prj.CompanyId, m.ProjectId, prj.ProjectCode, prj.ProjectName, m.PeriodMonth, w.WbsCode, w.WbsName, cc.CostCode, cc.CostName
HAVING SUM(m.Planned) <> 0 OR SUM(m.Incurred) <> 0;
GO
-- Lines of the commercial ↔ construction mapping in force (V066): the commercial line, its target (construction line or WBS item) and the amount of the
-- commercial line given to it (same rule as the application: RATIO = amount × rate %, QUANTITY = quantity × unit price, VALUE = value; rounded to the
-- currency decimals).
CREATE OR ALTER VIEW rpt.vw_BoqMapping AS
SELECT m.TenantId, m.CompanyId, m.ProjectId, p.ProjectCode, p.ProjectName, m.VersionNo AS MappingVersion, CAST(m.ApprovedAt AS date) AS ApprovedDate,
       cb.BoqNo AS CommercialBoqNo, ci.ItemNo AS CommercialItemNo, ci.Description AS CommercialDescription, ci.Amount AS CommercialAmount,
       kb.BoqNo AS ConstructionBoqNo, ki.ItemNo AS ConstructionItemNo, ki.Description AS ConstructionDescription,
       ISNULL(w.WbsCode, kw.WbsCode) AS WbsCode, ISNULL(w.WbsName, kw.WbsName) AS WbsName, l.Method, l.Rate, l.Quantity,
       CAST(ROUND(CASE l.Method WHEN N'RATIO' THEN ci.Amount * l.Rate / 100 WHEN N'QUANTITY' THEN l.Quantity * ci.UnitPrice ELSE l.Value END,
                  CAST(cu.DecimalPlaces AS int)) AS decimal(19,4)) AS AllocatedAmount
FROM est.BoqMapping m
JOIN est.BoqMappingLine l ON l.MappingId = m.Id
JOIN prj.Project p ON p.Id = m.ProjectId
JOIN core.Currency cu ON cu.Id = p.CurrencyId
JOIN est.BoqItem ci ON ci.Id = l.CommercialBoqItemId
JOIN est.Boq cb ON cb.Id = ci.BoqId
LEFT JOIN est.BoqItem ki ON ki.Id = l.ConstructionBoqItemId
LEFT JOIN est.Boq kb ON kb.Id = ki.BoqId
LEFT JOIN prj.WbsItem w ON w.Id = l.WbsItemId
LEFT JOIN prj.WbsItem kw ON kw.Id = ki.WbsItemId
WHERE m.Status = N'APPROVED' AND p.IsDeleted = 0;
GO
-- One row per project: revenue and cost from the project ledger (net of VAT; SETTLED = cash), the current budget and the profit figures derived from them.
CREATE OR ALTER VIEW rpt.vw_ProjectProfitability AS
SELECT p.TenantId, p.CompanyId, p.Id AS ProjectId, p.ProjectCode, p.ProjectName, p.Status AS ProjectStatus, p.ContractValue,
       ISNULL(b.Budget, 0) AS Budget, ISNULL(x.RevenueCommitted, 0) AS RevenueCommitted, ISNULL(x.RevenueIncurred, 0) AS RevenueIncurred,
       ISNULL(x.RevenueSettled, 0) AS RevenueReceived, ISNULL(x.CostCommitted, 0) AS CostCommitted, ISNULL(x.CostIncurred, 0) AS CostIncurred,
       ISNULL(x.CostSettled, 0) AS CostPaid,
       ISNULL(x.RevenueCommitted, 0) - ISNULL(b.Budget, 0) AS BudgetedProfit,
       ISNULL(x.RevenueIncurred, 0) - ISNULL(x.CostIncurred, 0) AS IncurredProfit,
       ISNULL(x.RevenueSettled, 0) - ISNULL(x.CostSettled, 0) AS NetCash
FROM prj.Project p
OUTER APPLY (SELECT SUM(bl.Amount) AS Budget FROM fin.Budget bb JOIN fin.BudgetLine bl ON bl.BudgetId = bb.Id
             WHERE bb.ProjectId = p.Id AND bb.IsCurrent = 1 AND bb.IsDeleted = 0) b
OUTER APPLY (SELECT SUM(CASE WHEN e.Category = N'REVENUE' AND e.Stage = N'COMMITTED' THEN e.Amount ELSE 0 END) AS RevenueCommitted,
                    SUM(CASE WHEN e.Category = N'REVENUE' AND e.Stage = N'INCURRED' THEN e.Amount ELSE 0 END) AS RevenueIncurred,
                    SUM(CASE WHEN e.Category = N'REVENUE' AND e.Stage = N'SETTLED' THEN e.Amount ELSE 0 END) AS RevenueSettled,
                    SUM(CASE WHEN e.Category = N'COST' AND e.Stage = N'COMMITTED' THEN e.Amount ELSE 0 END) AS CostCommitted,
                    SUM(CASE WHEN e.Category = N'COST' AND e.Stage = N'INCURRED' THEN e.Amount ELSE 0 END) AS CostIncurred,
                    SUM(CASE WHEN e.Category = N'COST' AND e.Stage = N'SETTLED' THEN e.Amount ELSE 0 END) AS CostSettled
             FROM fin.ProjectLedger e WHERE e.ProjectId = p.Id) x
WHERE p.IsDeleted = 0;
GO
-- Cost settlements and their frozen lines.
CREATE OR ALTER VIEW rpt.vw_CostSettlement AS
SELECT s.TenantId, s.CompanyId, s.ProjectId, p.ProjectCode, p.ProjectName, s.SettlementNo, s.AsOfDate, s.Status,
       CASE WHEN s.WbsItemId IS NULL THEN N'PROJECT' ELSE N'WBS' END AS Scope, sw.WbsCode AS ScopeWbsCode, sw.WbsName AS ScopeWbsName,
       CAST(s.ApprovedAt AS date) AS ApprovedDate, CAST(s.ReopenedAt AS date) AS ReopenedDate,
       w.WbsCode, w.WbsName, cc.CostCode, cc.CostName, l.Budget, l.Committed, l.Incurred, l.Settled AS Paid, l.EstimateToComplete,
       l.EstimateAtCompletion, l.Variance
FROM fin.CostSettlement s
JOIN fin.CostSettlementLine l ON l.SettlementId = s.Id
JOIN prj.Project p ON p.Id = s.ProjectId
LEFT JOIN prj.WbsItem sw ON sw.Id = s.WbsItemId
LEFT JOIN prj.WbsItem w ON w.Id = l.WbsItemId
LEFT JOIN est.CostCode cc ON cc.Id = l.CostCodeId
WHERE s.Status <> N'CANCELLED' AND p.IsDeleted = 0;
GO
DECLARE @sql nvarchar(max) = N'';
SELECT @sql += N'GRANT SELECT ON ' + QUOTENAME(SCHEMA_NAME(v.schema_id)) + N'.' + QUOTENAME(v.name) + N' TO conbase_report_reader;' + CHAR(10)
FROM sys.views v WHERE SCHEMA_NAME(v.schema_id) = N'rpt' AND v.name IN (N'vw_ProjectCostControl', N'vw_ProjectCostMonthly', N'vw_BoqMapping',
    N'vw_ProjectProfitability', N'vw_CostSettlement');
IF DATABASE_PRINCIPAL_ID(N'conbase_report_reader') IS NOT NULL EXEC sys.sp_executesql @sql;
GO

MERGE rpt.DataSource AS t
USING (VALUES
    (N'COST_CONTROL',        N'Kiểm soát chi phí (WBS × mã chi phí)', N'rpt.vw_ProjectCostControl',   N'fin', N'fin.report.view', 20000),
    (N'COST_MONTHLY',        N'Chi phí kế hoạch – thực tế theo tháng', N'rpt.vw_ProjectCostMonthly',  N'fin', N'fin.report.view', 20000),
    (N'BOQ_MAPPING',         N'Liên kết BOQ thương mại – thi công',   N'rpt.vw_BoqMapping',           N'est', N'est.boq.view',    20000),
    (N'PROJECT_PROFIT',      N'Lợi nhuận dự án',                     N'rpt.vw_ProjectProfitability', N'fin', N'fin.profit.view', 10000),
    (N'COST_SETTLEMENT',     N'Quyết toán chi phí WBS / dự án',      N'rpt.vw_CostSettlement',       N'fin', N'fin.report.view', 20000)
) AS s(SourceCode, DisplayName, ViewName, ModuleCode, RequiredPermission, MaxRows)
ON t.SourceCode = s.SourceCode
WHEN MATCHED THEN UPDATE SET DisplayName = s.DisplayName, ViewName = s.ViewName, ModuleCode = s.ModuleCode, RequiredPermission = s.RequiredPermission,
    TenantColumn = N'TenantId', CompanyColumn = N'CompanyId', ProjectColumn = N'ProjectId', MaxRows = s.MaxRows, IsActive = 1
WHEN NOT MATCHED THEN INSERT (SourceCode, DisplayName, ViewName, ModuleCode, RequiredPermission, TenantColumn, CompanyColumn, ProjectColumn, MaxRows, IsActive)
    VALUES (s.SourceCode, s.DisplayName, s.ViewName, s.ModuleCode, s.RequiredPermission, N'TenantId', N'CompanyId', N'ProjectId', s.MaxRows, 1);
GO

DECLARE @f TABLE (SourceCode nvarchar(50), FieldCode nvarchar(50), ColumnName nvarchar(128), DisplayName nvarchar(255), DataType nvarchar(30),
                  Aggs nvarchar(100), Filterable bit, Groupable bit, SortOrder int);
INSERT @f VALUES
 (N'COST_CONTROL', N'projectCode', N'ProjectCode', N'Mã dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 1),
 (N'COST_CONTROL', N'projectName', N'ProjectName', N'Tên dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 2),
 (N'COST_CONTROL', N'wbsCode', N'WbsCode', N'Mã WBS', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 3),
 (N'COST_CONTROL', N'wbsName', N'WbsName', N'Hạng mục WBS', N'STRING', N'COUNT', 1, 1, 4),
 (N'COST_CONTROL', N'wbsLevel', N'WbsLevel', N'Cấp WBS', N'NUMBER', N'MIN,MAX', 1, 1, 5),
 (N'COST_CONTROL', N'costCode', N'CostCode', N'Mã chi phí', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 6),
 (N'COST_CONTROL', N'costName', N'CostName', N'Tên mã chi phí', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 7),
 (N'COST_CONTROL', N'budget', N'Budget', N'Ngân sách', N'MONEY', N'SUM,AVG,MIN,MAX,COUNT', 1, 0, 8),
 (N'COST_CONTROL', N'committed', N'Committed', N'Đã cam kết', N'MONEY', N'SUM,AVG,MIN,MAX,COUNT', 1, 0, 9),
 (N'COST_CONTROL', N'incurred', N'Incurred', N'Đã thực hiện', N'MONEY', N'SUM,AVG,MIN,MAX,COUNT', 1, 0, 10),
 (N'COST_CONTROL', N'paid', N'Paid', N'Đã thanh toán', N'MONEY', N'SUM,AVG,MIN,MAX,COUNT', 1, 0, 11),
 (N'COST_CONTROL', N'forecastEtc', N'ForecastEtc', N'Dự báo chi phí còn lại (lần gần nhất)', N'MONEY', N'SUM,MIN,MAX,COUNT', 1, 0, 12),
 (N'COST_CONTROL', N'forecastDate', N'ForecastDate', N'Ngày dự báo', N'DATE', N'MIN,MAX,COUNT', 1, 1, 13),
 (N'COST_CONTROL', N'budgetUncommitted', N'BudgetUncommitted', N'Ngân sách chưa cam kết', N'MONEY', N'SUM,MIN,MAX', 1, 0, 14),
 (N'COST_CONTROL', N'budgetUnspent', N'BudgetUnspent', N'Ngân sách chưa thực hiện', N'MONEY', N'SUM,MIN,MAX', 1, 0, 15),
 (N'COST_CONTROL', N'progressPercent', N'ProgressPercent', N'Tiến độ WBS (%)', N'NUMBER', N'AVG,MIN,MAX', 1, 0, 16),
 (N'COST_CONTROL', N'hasWbs', N'HasWbs', N'Đã phân bổ WBS', N'BOOL', N'', 1, 1, 17),
 (N'COST_CONTROL', N'isSettled', N'IsSettled', N'Đã quyết toán', N'BOOL', N'', 1, 1, 18),
 (N'COST_MONTHLY', N'projectCode', N'ProjectCode', N'Mã dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 1),
 (N'COST_MONTHLY', N'projectName', N'ProjectName', N'Tên dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 2),
 (N'COST_MONTHLY', N'periodMonth', N'PeriodMonth', N'Tháng', N'DATE', N'MIN,MAX,COUNT', 1, 1, 3),
 (N'COST_MONTHLY', N'wbsCode', N'WbsCode', N'Mã WBS', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 4),
 (N'COST_MONTHLY', N'wbsName', N'WbsName', N'Hạng mục WBS', N'STRING', N'COUNT', 1, 1, 5),
 (N'COST_MONTHLY', N'costCode', N'CostCode', N'Mã chi phí', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 6),
 (N'COST_MONTHLY', N'costName', N'CostName', N'Tên mã chi phí', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 7),
 (N'COST_MONTHLY', N'planned', N'Planned', N'Kế hoạch (ngân sách phân kỳ)', N'MONEY', N'SUM,AVG,MIN,MAX', 1, 0, 8),
 (N'COST_MONTHLY', N'incurred', N'Incurred', N'Thực hiện', N'MONEY', N'SUM,AVG,MIN,MAX', 1, 0, 9),
 (N'COST_MONTHLY', N'difference', N'Difference', N'Chênh lệch (kế hoạch − thực hiện)', N'MONEY', N'SUM,MIN,MAX', 1, 0, 10),
 (N'BOQ_MAPPING', N'projectCode', N'ProjectCode', N'Mã dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 1),
 (N'BOQ_MAPPING', N'projectName', N'ProjectName', N'Tên dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 2),
 (N'BOQ_MAPPING', N'mappingVersion', N'MappingVersion', N'Phiên bản liên kết', N'NUMBER', N'MIN,MAX', 1, 1, 3),
 (N'BOQ_MAPPING', N'approvedDate', N'ApprovedDate', N'Ngày duyệt', N'DATE', N'MIN,MAX,COUNT', 1, 1, 4),
 (N'BOQ_MAPPING', N'commercialBoqNo', N'CommercialBoqNo', N'BOQ thương mại', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 5),
 (N'BOQ_MAPPING', N'commercialItemNo', N'CommercialItemNo', N'Mã dòng thương mại', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 6),
 (N'BOQ_MAPPING', N'commercialDescription', N'CommercialDescription', N'Nội dung dòng thương mại', N'STRING', N'COUNT', 1, 1, 7),
 (N'BOQ_MAPPING', N'commercialAmount', N'CommercialAmount', N'Giá trị dòng thương mại', N'MONEY', N'MIN,MAX,COUNT', 1, 0, 8),
 (N'BOQ_MAPPING', N'constructionBoqNo', N'ConstructionBoqNo', N'BOQ thi công', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 9),
 (N'BOQ_MAPPING', N'constructionItemNo', N'ConstructionItemNo', N'Mã dòng thi công', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 10),
 (N'BOQ_MAPPING', N'constructionDescription', N'ConstructionDescription', N'Nội dung dòng thi công', N'STRING', N'COUNT', 1, 1, 11),
 (N'BOQ_MAPPING', N'wbsCode', N'WbsCode', N'Mã WBS', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 12),
 (N'BOQ_MAPPING', N'wbsName', N'WbsName', N'Hạng mục WBS', N'STRING', N'COUNT', 1, 1, 13),
 (N'BOQ_MAPPING', N'method', N'Method', N'Cách liên kết', N'STRING', N'COUNT', 1, 1, 14),
 (N'BOQ_MAPPING', N'rate', N'Rate', N'Tỷ lệ (%)', N'NUMBER', N'MIN,MAX,AVG', 1, 0, 15),
 (N'BOQ_MAPPING', N'quantity', N'Quantity', N'Khối lượng', N'NUMBER', N'SUM,MIN,MAX', 1, 0, 16),
 (N'BOQ_MAPPING', N'allocatedAmount', N'AllocatedAmount', N'Giá trị được giao', N'MONEY', N'SUM,AVG,MIN,MAX,COUNT', 1, 0, 17),
 (N'PROJECT_PROFIT', N'projectCode', N'ProjectCode', N'Mã dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 1),
 (N'PROJECT_PROFIT', N'projectName', N'ProjectName', N'Tên dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 2),
 (N'PROJECT_PROFIT', N'projectStatus', N'ProjectStatus', N'Trạng thái dự án', N'STRING', N'COUNT', 1, 1, 3),
 (N'PROJECT_PROFIT', N'contractValue', N'ContractValue', N'Giá trị hợp đồng khai báo', N'MONEY', N'SUM,AVG,MIN,MAX', 1, 0, 4),
 (N'PROJECT_PROFIT', N'budget', N'Budget', N'Ngân sách hiện hành', N'MONEY', N'SUM,AVG,MIN,MAX', 1, 0, 5),
 (N'PROJECT_PROFIT', N'revenueCommitted', N'RevenueCommitted', N'Doanh thu hợp đồng (cam kết)', N'MONEY', N'SUM,AVG,MIN,MAX', 1, 0, 6),
 (N'PROJECT_PROFIT', N'revenueIncurred', N'RevenueIncurred', N'Doanh thu đã nghiệm thu', N'MONEY', N'SUM,AVG,MIN,MAX', 1, 0, 7),
 (N'PROJECT_PROFIT', N'revenueReceived', N'RevenueReceived', N'Tiền đã thu', N'MONEY', N'SUM,AVG,MIN,MAX', 1, 0, 8),
 (N'PROJECT_PROFIT', N'costCommitted', N'CostCommitted', N'Chi phí cam kết', N'MONEY', N'SUM,AVG,MIN,MAX', 1, 0, 9),
 (N'PROJECT_PROFIT', N'costIncurred', N'CostIncurred', N'Chi phí thực hiện', N'MONEY', N'SUM,AVG,MIN,MAX', 1, 0, 10),
 (N'PROJECT_PROFIT', N'costPaid', N'CostPaid', N'Chi phí đã trả', N'MONEY', N'SUM,AVG,MIN,MAX', 1, 0, 11),
 (N'PROJECT_PROFIT', N'budgetedProfit', N'BudgetedProfit', N'Lợi nhuận theo ngân sách', N'MONEY', N'SUM,AVG,MIN,MAX', 1, 0, 12),
 (N'PROJECT_PROFIT', N'incurredProfit', N'IncurredProfit', N'Lợi nhuận thực hiện', N'MONEY', N'SUM,AVG,MIN,MAX', 1, 0, 13),
 (N'PROJECT_PROFIT', N'netCash', N'NetCash', N'Dòng tiền ròng (thu − chi)', N'MONEY', N'SUM,AVG,MIN,MAX', 1, 0, 14),
 (N'COST_SETTLEMENT', N'projectCode', N'ProjectCode', N'Mã dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 1),
 (N'COST_SETTLEMENT', N'projectName', N'ProjectName', N'Tên dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 2),
 (N'COST_SETTLEMENT', N'settlementNo', N'SettlementNo', N'Số quyết toán', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 3),
 (N'COST_SETTLEMENT', N'asOfDate', N'AsOfDate', N'Ngày chốt', N'DATE', N'MIN,MAX,COUNT', 1, 1, 4),
 (N'COST_SETTLEMENT', N'status', N'Status', N'Trạng thái', N'STRING', N'COUNT', 1, 1, 5),
 (N'COST_SETTLEMENT', N'scope', N'Scope', N'Phạm vi', N'STRING', N'COUNT', 1, 1, 6),
 (N'COST_SETTLEMENT', N'scopeWbsCode', N'ScopeWbsCode', N'WBS quyết toán', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 7),
 (N'COST_SETTLEMENT', N'scopeWbsName', N'ScopeWbsName', N'Tên WBS quyết toán', N'STRING', N'COUNT', 1, 1, 8),
 (N'COST_SETTLEMENT', N'approvedDate', N'ApprovedDate', N'Ngày duyệt', N'DATE', N'MIN,MAX,COUNT', 1, 1, 9),
 (N'COST_SETTLEMENT', N'reopenedDate', N'ReopenedDate', N'Ngày mở lại', N'DATE', N'MIN,MAX,COUNT', 1, 1, 10),
 (N'COST_SETTLEMENT', N'wbsCode', N'WbsCode', N'Mã WBS dòng', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 11),
 (N'COST_SETTLEMENT', N'wbsName', N'WbsName', N'Hạng mục WBS dòng', N'STRING', N'COUNT', 1, 1, 12),
 (N'COST_SETTLEMENT', N'costCode', N'CostCode', N'Mã chi phí', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 13),
 (N'COST_SETTLEMENT', N'costName', N'CostName', N'Tên mã chi phí', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 14),
 (N'COST_SETTLEMENT', N'budget', N'Budget', N'Ngân sách', N'MONEY', N'SUM,AVG,MIN,MAX', 1, 0, 15),
 (N'COST_SETTLEMENT', N'committed', N'Committed', N'Đã cam kết', N'MONEY', N'SUM,AVG,MIN,MAX', 1, 0, 16),
 (N'COST_SETTLEMENT', N'incurred', N'Incurred', N'Đã thực hiện', N'MONEY', N'SUM,AVG,MIN,MAX', 1, 0, 17),
 (N'COST_SETTLEMENT', N'paid', N'Paid', N'Đã thanh toán', N'MONEY', N'SUM,AVG,MIN,MAX', 1, 0, 18),
 (N'COST_SETTLEMENT', N'estimateToComplete', N'EstimateToComplete', N'Chi phí còn lại (ETC)', N'MONEY', N'SUM,MIN,MAX', 1, 0, 19),
 (N'COST_SETTLEMENT', N'estimateAtCompletion', N'EstimateAtCompletion', N'Chi phí hoàn thành (EAC)', N'MONEY', N'SUM,AVG,MIN,MAX', 1, 0, 20),
 (N'COST_SETTLEMENT', N'variance', N'Variance', N'Chênh lệch ngân sách − EAC', N'MONEY', N'SUM,MIN,MAX', 1, 0, 21);
MERGE rpt.DataSourceField AS t
USING (SELECT d.Id AS DataSourceId, f.* FROM @f f JOIN rpt.DataSource d ON d.SourceCode = f.SourceCode) AS s
ON t.DataSourceId = s.DataSourceId AND t.FieldCode = s.FieldCode
WHEN MATCHED THEN UPDATE SET ColumnName = s.ColumnName, DisplayName = s.DisplayName, DataType = s.DataType, IsFilterable = s.Filterable,
    IsGroupable = s.Groupable, AllowedAggregates = s.Aggs, SortOrder = s.SortOrder
WHEN NOT MATCHED THEN INSERT (DataSourceId, FieldCode, ColumnName, DisplayName, DataType, IsFilterable, IsGroupable, AllowedAggregates, SortOrder)
    VALUES (s.DataSourceId, s.FieldCode, s.ColumnName, s.DisplayName, s.DataType, s.Filterable, s.Groupable, s.Aggs, s.SortOrder);
GO

UPDATE d SET Description = s.Description, EntityName = s.EntityName, Grain = s.Grain
FROM rpt.DataSource d JOIN (VALUES
    (N'COST_CONTROL', N'CostControl', N'Một dòng = một cặp (hạng mục WBS, mã chi phí) của một dự án',
     N'Kiểm soát chi phí theo WBS × mã chi phí: ngân sách hiện hành, chi phí cam kết / thực hiện sau phân bổ WBS, đã thanh toán, dự báo chi phí còn lại gần nhất, đã quyết toán hay chưa. Giá trị chưa VAT. EAC theo phương pháp của dự án xem ở màn hình Kiểm soát chi phí.'),
    (N'COST_MONTHLY', N'CostPeriod', N'Một dòng = một tháng của một cặp (WBS, mã chi phí) của một dự án',
     N'Chi phí kế hoạch (ngân sách phân kỳ theo tháng) so với chi phí thực hiện (sau phân bổ WBS) theo tháng.'),
    (N'BOQ_MAPPING', N'BoqMappingLine', N'Một dòng = một dòng liên kết của phiên bản liên kết đang hiệu lực',
     N'Liên kết BOQ thương mại (hợp đồng với chủ đầu tư) với BOQ thi công / hạng mục WBS: phương pháp, tỷ lệ / khối lượng và giá trị được giao.'),
    (N'PROJECT_PROFIT', N'ProjectProfit', N'Một dòng = một dự án',
     N'Lợi nhuận dự án từ sổ chi phí – doanh thu: doanh thu cam kết / nghiệm thu / đã thu, chi phí cam kết / thực hiện / đã trả, ngân sách, lợi nhuận theo ngân sách và lợi nhuận thực hiện. Giá trị chưa VAT, trừ tiền đã thu / đã trả.'),
    (N'COST_SETTLEMENT', N'CostSettlement', N'Một dòng = một dòng (WBS, mã chi phí) của một quyết toán chi phí',
     N'Quyết toán chi phí theo WBS / giai đoạn / dự án: số liệu chốt tại ngày quyết toán (ngân sách, cam kết, thực hiện, đã trả, ETC, EAC), trạng thái duyệt / mở lại.')
) AS s(SourceCode, EntityName, Grain, Description) ON s.SourceCode = d.SourceCode;
GO
UPDATE f SET FieldRole = CASE
    WHEN f.DataType IN (N'NUMBER', N'MONEY') AND f.IsGroupable = 0 THEN N'MEASURE'
    WHEN f.IsGroupable = 1 AND f.DataType IN (N'STRING', N'DATE', N'DATETIME', N'BOOL') THEN N'DIMENSION'
    ELSE N'ATTRIBUTE' END
FROM rpt.DataSourceField f JOIN rpt.DataSource d ON d.Id = f.DataSourceId
WHERE d.SourceCode IN (N'COST_CONTROL', N'COST_MONTHLY', N'BOQ_MAPPING', N'PROJECT_PROFIT', N'COST_SETTLEMENT');
GO
-- relationships: <source>.projectCode → PROJECT.projectCode (as V019 section 6)
INSERT rpt.DataSourceJoin (LeftSourceId, RightSourceId, LeftFieldId, RightFieldId, JoinType, Cardinality, Description, IsActive)
SELECT l.Id, r.Id, lf.Id, rf.Id, N'LEFT', CASE WHEN l.SourceCode = N'PROJECT_PROFIT' THEN N'ONE_TO_ONE' ELSE N'MANY_TO_ONE' END,
       l.DisplayName + N' thuộc một dự án (theo mã dự án)', 1
FROM rpt.DataSource l
JOIN rpt.DataSourceField lf ON lf.DataSourceId = l.Id AND lf.FieldCode = N'projectCode'
JOIN rpt.DataSource r ON r.SourceCode = N'PROJECT'
JOIN rpt.DataSourceField rf ON rf.DataSourceId = r.Id AND rf.FieldCode = N'projectCode'
WHERE l.SourceCode IN (N'COST_CONTROL', N'COST_MONTHLY', N'BOQ_MAPPING', N'PROJECT_PROFIT', N'COST_SETTLEMENT')
  AND NOT EXISTS (SELECT 1 FROM rpt.DataSourceJoin j WHERE j.LeftSourceId = l.Id AND j.RightSourceId = r.Id);
GO
-- conformed dimensions carried by the new sources (as V019 section 7)
DECLARE @b TABLE (Dim nvarchar(50), Src nvarchar(50), KeyField nvarchar(50), LabelField nvarchar(50), Note nvarchar(255));
INSERT @b VALUES
 (N'PROJECT', N'COST_CONTROL', N'projectCode', N'projectName', NULL),
 (N'PROJECT', N'COST_MONTHLY', N'projectCode', N'projectName', NULL),
 (N'PROJECT', N'BOQ_MAPPING', N'projectCode', N'projectName', NULL),
 (N'PROJECT', N'PROJECT_PROFIT', N'projectCode', N'projectName', NULL),
 (N'PROJECT', N'COST_SETTLEMENT', N'projectCode', N'projectName', NULL),
 (N'TIME', N'COST_MONTHLY', N'periodMonth', NULL, N'Tháng kế hoạch / thực hiện'),
 (N'TIME', N'BOQ_MAPPING', N'approvedDate', NULL, N'Ngày duyệt liên kết'),
 (N'TIME', N'COST_SETTLEMENT', N'asOfDate', NULL, N'Ngày chốt quyết toán'),
 (N'COST_CODE', N'COST_CONTROL', N'costCode', N'costName', NULL),
 (N'COST_CODE', N'COST_MONTHLY', N'costCode', N'costName', NULL),
 (N'COST_CODE', N'COST_SETTLEMENT', N'costCode', N'costName', NULL),
 (N'PROJECT_STATUS', N'PROJECT_PROFIT', N'projectStatus', NULL, NULL);
MERGE rpt.DimensionBinding AS t
USING (
    SELECT d.Id AS DimensionId, s.Id AS DataSourceId, kf.Id AS KeyFieldId, lf.Id AS LabelFieldId, b.Note
    FROM @b b
    JOIN rpt.Dimension d ON d.TenantId IS NULL AND d.DimensionCode = b.Dim
    JOIN rpt.DataSource s ON s.SourceCode = b.Src
    JOIN rpt.DataSourceField kf ON kf.DataSourceId = s.Id AND kf.FieldCode = b.KeyField
    LEFT JOIN rpt.DataSourceField lf ON lf.DataSourceId = s.Id AND lf.FieldCode = b.LabelField
) AS s ON t.DimensionId = s.DimensionId AND t.DataSourceId = s.DataSourceId
WHEN MATCHED THEN UPDATE SET KeyFieldId = s.KeyFieldId, LabelFieldId = s.LabelFieldId, Note = s.Note
WHEN NOT MATCHED THEN INSERT (DimensionId, DataSourceId, KeyFieldId, LabelFieldId, Note) VALUES (s.DimensionId, s.DataSourceId, s.KeyFieldId, s.LabelFieldId, s.Note);
GO

-- Rollback V063: drops the cost allocation function, tables and the project cost policy, and the ledger index added by V063.
-- Data kept: every project ledger entry (amount, stage, source, cost code, and the WBS written by acceptances / stock documents), every document and
-- every general-ledger entry – V063 never changed them. Data lost: all WBS / CBS splits and their history, and the per-project "missing WBS" policy
-- (cost by WBS falls back to the WBS written on the entries). Back up first; run as the migration login; delete the V063 row from dbo.SchemaVersion;
-- redeploy the application version before V063.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'fin.fn_ProjectCostAllocated', N'IF') IS NOT NULL DROP FUNCTION fin.fn_ProjectCostAllocated;
GO
IF OBJECT_ID(N'fin.CostAllocationLine', N'U') IS NOT NULL DROP TABLE fin.CostAllocationLine;
IF OBJECT_ID(N'fin.CostAllocation', N'U') IS NOT NULL DROP TABLE fin.CostAllocation;
IF OBJECT_ID(N'fin.ProjectCostPolicy', N'U') IS NOT NULL DROP TABLE fin.ProjectCostPolicy;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_ProjectLedger_ProjectSource' AND object_id = OBJECT_ID(N'fin.ProjectLedger'))
    DROP INDEX IX_fin_ProjectLedger_ProjectSource ON fin.ProjectLedger;
GO

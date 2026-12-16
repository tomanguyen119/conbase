-- V063 Cost allocation to WBS / CBS (docs/18-project-cost-management.md, step 2).
-- fin.CostAllocation / fin.CostAllocationLine: how the cost of one source document of a project (purchase order, contract, variation, acceptance, stock
-- document, supplier invoice, expense, equipment cost, labour batch, cash voucher, depreciation run, settlement) is split over WBS items and / or cost
-- codes. A version is never changed: a new split supersedes the previous one (Status SUPERSEDED) or the split is withdrawn (CANCELLED) – history stays.
-- Lines hold the user's basis (amount, percent, quantity, days or factor) and the split is applied as basis / total basis to every ledger entry of the
-- source when read (fin.fn_ProjectCostAllocated). fin.ProjectLedger itself is NOT split or re-posted: amounts, the unique source index, the general
-- ledger postings fed from it and the reversal signals keep working unchanged.
-- fin.ProjectCostPolicy: per project, what happens when a cost document is approved without WBS (ALLOW / WARN / BLOCK).
-- No data is written by this migration (projects without a policy row behave as WARN; ledger entries without WBS show as "not allocated").
-- Rollback: database/rollback/V063__cost_allocation.down.sql.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'fin.CostAllocation', N'U') IS NULL
CREATE TABLE fin.CostAllocation (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_fin_CostAllocation PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_fin_CostAllocation_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_fin_CostAllocation_CompanyId FOREIGN KEY REFERENCES core.Company (Id),
    ProjectId bigint NOT NULL CONSTRAINT FK_fin_CostAllocation_ProjectId FOREIGN KEY REFERENCES prj.Project (Id),
    SourceType nvarchar(50) NOT NULL,
    SourceId bigint NOT NULL,
    VersionNo int NOT NULL,
    Method nvarchar(20) NOT NULL,
    Status nvarchar(20) NOT NULL CONSTRAINT DF_fin_CostAllocation_Status DEFAULT (N'ACTIVE'),
    Reason nvarchar(500) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_fin_CostAllocation_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_fin_CostAllocation_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    ClosedAt datetime2(3) NULL,
    ClosedBy bigint NULL CONSTRAINT FK_fin_CostAllocation_ClosedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    CONSTRAINT CK_fin_CostAllocation_Method CHECK (Method IN (N'VALUE', N'RATIO', N'QUANTITY', N'TIME', N'FACTOR')),
    CONSTRAINT CK_fin_CostAllocation_Status CHECK (Status IN (N'ACTIVE', N'SUPERSEDED', N'CANCELLED')),
    CONSTRAINT CK_fin_CostAllocation_Version CHECK (VersionNo >= 1),
    CONSTRAINT CK_fin_CostAllocation_Closed CHECK ((Status = N'ACTIVE' AND ClosedAt IS NULL) OR (Status <> N'ACTIVE' AND ClosedAt IS NOT NULL))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_fin_CostAllocation_Version' AND object_id = OBJECT_ID(N'fin.CostAllocation'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_fin_CostAllocation_Version ON fin.CostAllocation (ProjectId, SourceType, SourceId, VersionNo);
-- at most one split in force per source of a project
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_fin_CostAllocation_Active' AND object_id = OBJECT_ID(N'fin.CostAllocation'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_fin_CostAllocation_Active ON fin.CostAllocation (ProjectId, SourceType, SourceId) WHERE Status = N'ACTIVE';
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_CostAllocation_TenantId' AND object_id = OBJECT_ID(N'fin.CostAllocation'))
    CREATE NONCLUSTERED INDEX IX_fin_CostAllocation_TenantId ON fin.CostAllocation (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_CostAllocation_CompanyId' AND object_id = OBJECT_ID(N'fin.CostAllocation'))
    CREATE NONCLUSTERED INDEX IX_fin_CostAllocation_CompanyId ON fin.CostAllocation (CompanyId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_CostAllocation_CreatedBy' AND object_id = OBJECT_ID(N'fin.CostAllocation'))
    CREATE NONCLUSTERED INDEX IX_fin_CostAllocation_CreatedBy ON fin.CostAllocation (CreatedBy) WHERE CreatedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_CostAllocation_ClosedBy' AND object_id = OBJECT_ID(N'fin.CostAllocation'))
    CREATE NONCLUSTERED INDEX IX_fin_CostAllocation_ClosedBy ON fin.CostAllocation (ClosedBy) WHERE ClosedBy IS NOT NULL;
GO

IF OBJECT_ID(N'fin.CostAllocationLine', N'U') IS NULL
CREATE TABLE fin.CostAllocationLine (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_fin_CostAllocationLine PRIMARY KEY CLUSTERED,
    AllocationId bigint NOT NULL CONSTRAINT FK_fin_CostAllocationLine_AllocationId FOREIGN KEY REFERENCES fin.CostAllocation (Id),
    WbsItemId bigint NULL CONSTRAINT FK_fin_CostAllocationLine_WbsItemId FOREIGN KEY REFERENCES prj.WbsItem (Id),
    CostCodeId bigint NULL CONSTRAINT FK_fin_CostAllocationLine_CostCodeId FOREIGN KEY REFERENCES est.CostCode (Id),
    BasisValue decimal(19,4) NOT NULL,
    SortOrder int NOT NULL CONSTRAINT DF_fin_CostAllocationLine_SortOrder DEFAULT (0),
    Note nvarchar(255) NULL,
    CONSTRAINT CK_fin_CostAllocationLine_Basis CHECK (BasisValue > 0),
    CONSTRAINT CK_fin_CostAllocationLine_Target CHECK (WbsItemId IS NOT NULL OR CostCodeId IS NOT NULL)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_CostAllocationLine_AllocationId' AND object_id = OBJECT_ID(N'fin.CostAllocationLine'))
    CREATE NONCLUSTERED INDEX IX_fin_CostAllocationLine_AllocationId ON fin.CostAllocationLine (AllocationId) INCLUDE (WbsItemId, CostCodeId, BasisValue, SortOrder);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_CostAllocationLine_WbsItemId' AND object_id = OBJECT_ID(N'fin.CostAllocationLine'))
    CREATE NONCLUSTERED INDEX IX_fin_CostAllocationLine_WbsItemId ON fin.CostAllocationLine (WbsItemId) WHERE WbsItemId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_CostAllocationLine_CostCodeId' AND object_id = OBJECT_ID(N'fin.CostAllocationLine'))
    CREATE NONCLUSTERED INDEX IX_fin_CostAllocationLine_CostCodeId ON fin.CostAllocationLine (CostCodeId) WHERE CostCodeId IS NOT NULL;
GO

IF OBJECT_ID(N'fin.ProjectCostPolicy', N'U') IS NULL
CREATE TABLE fin.ProjectCostPolicy (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_fin_ProjectCostPolicy PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_fin_ProjectCostPolicy_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    ProjectId bigint NOT NULL CONSTRAINT FK_fin_ProjectCostPolicy_ProjectId FOREIGN KEY REFERENCES prj.Project (Id),
    MissingWbsRule nvarchar(10) NOT NULL CONSTRAINT DF_fin_ProjectCostPolicy_MissingWbsRule DEFAULT (N'WARN'),
    UpdatedAt datetime2(3) NOT NULL CONSTRAINT DF_fin_ProjectCostPolicy_UpdatedAt DEFAULT (sysutcdatetime()),
    UpdatedBy bigint NULL CONSTRAINT FK_fin_ProjectCostPolicy_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_fin_ProjectCostPolicy_MissingWbsRule CHECK (MissingWbsRule IN (N'ALLOW', N'WARN', N'BLOCK'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_fin_ProjectCostPolicy_Project' AND object_id = OBJECT_ID(N'fin.ProjectCostPolicy'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_fin_ProjectCostPolicy_Project ON fin.ProjectCostPolicy (ProjectId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_ProjectCostPolicy_TenantId' AND object_id = OBJECT_ID(N'fin.ProjectCostPolicy'))
    CREATE NONCLUSTERED INDEX IX_fin_ProjectCostPolicy_TenantId ON fin.ProjectCostPolicy (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_ProjectCostPolicy_UpdatedBy' AND object_id = OBJECT_ID(N'fin.ProjectCostPolicy'))
    CREATE NONCLUSTERED INDEX IX_fin_ProjectCostPolicy_UpdatedBy ON fin.ProjectCostPolicy (UpdatedBy) WHERE UpdatedBy IS NOT NULL;
-- the ledger is read by project and source when the split is applied
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_ProjectLedger_ProjectSource' AND object_id = OBJECT_ID(N'fin.ProjectLedger'))
    CREATE NONCLUSTERED INDEX IX_fin_ProjectLedger_ProjectSource ON fin.ProjectLedger (ProjectId, SourceType, SourceId) INCLUDE (Category, Stage, Amount, WbsItemId, CostCodeId);
GO

-- Cost entries (COMMITTED / INCURRED) of a project with the WBS / CBS split applied. One row per entry and allocation line (one row when not split).
-- Which split applies to an entry, in this order:
--   OWN       – the source's own split in force;
--   DOCUMENT  – the WBS written on the entry by its document (acceptance or stock document with a WBS item);
--   CONTRACT  – for an acceptance, variation or settlement, the split in force of its contract;
--   NONE      – not allocated (WbsItemId = NULL).
-- Shares are rounded to @decimals; the last line of a split takes the remainder, so the rows of an entry always add up to the entry exactly (a reversal,
-- being the negative entry, splits to the exact negatives).
CREATE OR ALTER FUNCTION fin.fn_ProjectCostAllocated (@tenantId bigint, @projectId bigint, @decimals int)
RETURNS TABLE
AS RETURN
    WITH e AS (
        SELECT l.Id, l.Stage, l.SourceType, l.SourceId, l.SourceLineId, l.EntryDate, l.CostCodeId, l.WbsItemId, l.Amount, l.PartnerId,
               own.Id AS OwnId, inh.Id AS InheritedId
        FROM fin.ProjectLedger l
        OUTER APPLY (SELECT TOP 1 a.Id FROM fin.CostAllocation a
                     WHERE a.ProjectId = l.ProjectId AND a.SourceType = l.SourceType AND a.SourceId = l.SourceId AND a.Status = N'ACTIVE') own
        OUTER APPLY (SELECT TOP 1 a.Id FROM fin.CostAllocation a
                     WHERE l.SourceType IN (N'ACCEPTANCE', N'VARIATION', N'SETTLEMENT') AND a.ProjectId = l.ProjectId AND a.SourceType = N'CONTRACT'
                       AND a.Status = N'ACTIVE'
                       AND a.SourceId = CASE l.SourceType
                             WHEN N'ACCEPTANCE' THEN (SELECT x.ContractId FROM acp.Acceptance x WHERE x.Id = l.SourceId)
                             WHEN N'VARIATION' THEN (SELECT x.ContractId FROM ctr.Variation x WHERE x.Id = l.SourceId)
                             WHEN N'SETTLEMENT' THEN (SELECT x.ContractId FROM acp.FinalSettlement x WHERE x.Id = l.SourceId) END) inh
        WHERE l.TenantId = @tenantId AND l.ProjectId = @projectId AND l.Category = N'COST' AND l.Stage IN (N'COMMITTED', N'INCURRED')
    ), b AS (
        SELECT e.*, COALESCE(e.OwnId, CASE WHEN e.WbsItemId IS NULL THEN e.InheritedId END) AS AllocationId,
               CASE WHEN e.OwnId IS NOT NULL THEN N'OWN' WHEN e.WbsItemId IS NOT NULL THEN N'DOCUMENT' WHEN e.InheritedId IS NOT NULL THEN N'CONTRACT'
                    ELSE N'NONE' END AS Basis
        FROM e
    ), s AS (
        SELECT b.Id, b.Stage, b.SourceType, b.SourceId, b.SourceLineId, b.EntryDate, b.PartnerId, b.Amount, b.Basis, b.AllocationId,
               COALESCE(al.WbsItemId, b.WbsItemId) AS WbsItemId, COALESCE(al.CostCodeId, b.CostCodeId) AS CostCodeId,
               ROUND(b.Amount * al.BasisValue / SUM(al.BasisValue) OVER (PARTITION BY b.Id), @decimals) AS Share,
               ROW_NUMBER() OVER (PARTITION BY b.Id ORDER BY al.SortOrder DESC, al.Id DESC) AS RevRn
        FROM b JOIN fin.CostAllocationLine al ON al.AllocationId = b.AllocationId
    )
    SELECT s.Id AS EntryId, s.Stage, s.SourceType, s.SourceId, s.SourceLineId, s.EntryDate, s.PartnerId, s.WbsItemId, s.CostCodeId, s.Basis, s.AllocationId,
           CAST(CASE WHEN s.RevRn = 1 THEN s.Amount - (SUM(s.Share) OVER (PARTITION BY s.Id) - s.Share) ELSE s.Share END AS decimal(19,4)) AS Amount
    FROM s
    UNION ALL
    SELECT b.Id, b.Stage, b.SourceType, b.SourceId, b.SourceLineId, b.EntryDate, b.PartnerId, b.WbsItemId, b.CostCodeId, b.Basis, NULL, b.Amount
    FROM b WHERE b.AllocationId IS NULL;
GO

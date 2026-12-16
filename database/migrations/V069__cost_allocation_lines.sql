-- V069 Cost management, remaining items of docs/18 (group C):
--   1. Split by LINE: fin.CostAllocation.SourceLineId (NULL = the whole document, as before). A line split applies to the ledger entries of that source
--      line only and takes precedence over the document split; versions are numbered per (source, line).
--   2. prj.WbsItem.IsCostBearing (default 1 = every item, as before): an item set to 0 (a summary / heading item) receives no cost – allocations and
--      documents may not put cost on it.
--   3. prj.WbsSetting: per company, the pattern the next WBS code is suggested from (WBS_CODE_PATTERN, e.g. {PROJECT}-GD{L1:00}-{L2:00}-{L3:000});
--      no row = the suggestion stays "parent code + .NN".
--   fin.fn_ProjectCostAllocated: OWN = the line split of the entry's source line if any, else the document split; Basis LINE for the former.
-- No data is written. Rollback: database/rollback/V069__cost_allocation_lines.down.sql.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF COL_LENGTH(N'fin.CostAllocation', N'SourceLineId') IS NULL
    ALTER TABLE fin.CostAllocation ADD SourceLineId bigint NULL;
GO
-- versions and "one split in force" are per (source, line); NULLs compare equal in a unique index, so the document split keeps its own sequence
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_fin_CostAllocation_Version' AND object_id = OBJECT_ID(N'fin.CostAllocation'))
   AND NOT EXISTS (SELECT 1 FROM sys.index_columns ic JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
                   JOIN sys.indexes i ON i.object_id = ic.object_id AND i.index_id = ic.index_id
                   WHERE i.name = N'UX_fin_CostAllocation_Version' AND i.object_id = OBJECT_ID(N'fin.CostAllocation') AND c.name = N'SourceLineId')
    DROP INDEX UX_fin_CostAllocation_Version ON fin.CostAllocation;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_fin_CostAllocation_Version' AND object_id = OBJECT_ID(N'fin.CostAllocation'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_fin_CostAllocation_Version ON fin.CostAllocation (ProjectId, SourceType, SourceId, SourceLineId, VersionNo);
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_fin_CostAllocation_Active' AND object_id = OBJECT_ID(N'fin.CostAllocation'))
   AND NOT EXISTS (SELECT 1 FROM sys.index_columns ic JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
                   JOIN sys.indexes i ON i.object_id = ic.object_id AND i.index_id = ic.index_id
                   WHERE i.name = N'UX_fin_CostAllocation_Active' AND i.object_id = OBJECT_ID(N'fin.CostAllocation') AND c.name = N'SourceLineId')
    DROP INDEX UX_fin_CostAllocation_Active ON fin.CostAllocation;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_fin_CostAllocation_Active' AND object_id = OBJECT_ID(N'fin.CostAllocation'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_fin_CostAllocation_Active ON fin.CostAllocation (ProjectId, SourceType, SourceId, SourceLineId) WHERE Status = N'ACTIVE';
GO

IF COL_LENGTH(N'prj.WbsItem', N'IsCostBearing') IS NULL
    ALTER TABLE prj.WbsItem ADD IsCostBearing bit NOT NULL CONSTRAINT DF_prj_WbsItem_IsCostBearing DEFAULT (1);
GO

IF OBJECT_ID(N'prj.WbsSetting', N'U') IS NULL
CREATE TABLE prj.WbsSetting (
    CompanyId bigint NOT NULL CONSTRAINT PK_prj_WbsSetting PRIMARY KEY CLUSTERED CONSTRAINT FK_prj_WbsSetting_CompanyId FOREIGN KEY REFERENCES core.Company (Id),
    TenantId bigint NOT NULL CONSTRAINT FK_prj_WbsSetting_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    CodePattern nvarchar(100) NULL,
    UpdatedAt datetime2(3) NOT NULL CONSTRAINT DF_prj_WbsSetting_UpdatedAt DEFAULT (sysutcdatetime()),
    UpdatedBy bigint NULL CONSTRAINT FK_prj_WbsSetting_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    RowVersion rowversion NOT NULL
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_WbsSetting_TenantId' AND object_id = OBJECT_ID(N'prj.WbsSetting'))
    CREATE NONCLUSTERED INDEX IX_prj_WbsSetting_TenantId ON prj.WbsSetting (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_WbsSetting_UpdatedBy' AND object_id = OBJECT_ID(N'prj.WbsSetting'))
    CREATE NONCLUSTERED INDEX IX_prj_WbsSetting_UpdatedBy ON prj.WbsSetting (UpdatedBy) WHERE UpdatedBy IS NOT NULL;
GO

-- Same contract as V063 (columns, order, rounding); only the choice of the own split changes: the split of the entry's source line first, then the
-- document split. Basis LINE = the entry follows a line split.
CREATE OR ALTER FUNCTION fin.fn_ProjectCostAllocated (@tenantId bigint, @projectId bigint, @decimals int)
RETURNS TABLE
AS RETURN
    WITH e AS (
        SELECT l.Id, l.Stage, l.SourceType, l.SourceId, l.SourceLineId, l.EntryDate, l.CostCodeId, l.WbsItemId, l.Amount, l.PartnerId,
               own.Id AS OwnId, own.SourceLineId AS OwnLineId, inh.Id AS InheritedId
        FROM fin.ProjectLedger l
        OUTER APPLY (SELECT TOP 1 a.Id, a.SourceLineId FROM fin.CostAllocation a
                     WHERE a.ProjectId = l.ProjectId AND a.SourceType = l.SourceType AND a.SourceId = l.SourceId AND a.Status = N'ACTIVE'
                       AND (a.SourceLineId IS NULL OR a.SourceLineId = l.SourceLineId)
                     ORDER BY CASE WHEN a.SourceLineId IS NULL THEN 1 ELSE 0 END) own
        OUTER APPLY (SELECT TOP 1 a.Id FROM fin.CostAllocation a
                     WHERE l.SourceType IN (N'ACCEPTANCE', N'VARIATION', N'SETTLEMENT') AND a.ProjectId = l.ProjectId AND a.SourceType = N'CONTRACT'
                       AND a.Status = N'ACTIVE' AND a.SourceLineId IS NULL
                       AND a.SourceId = CASE l.SourceType
                             WHEN N'ACCEPTANCE' THEN (SELECT x.ContractId FROM acp.Acceptance x WHERE x.Id = l.SourceId)
                             WHEN N'VARIATION' THEN (SELECT x.ContractId FROM ctr.Variation x WHERE x.Id = l.SourceId)
                             WHEN N'SETTLEMENT' THEN (SELECT x.ContractId FROM acp.FinalSettlement x WHERE x.Id = l.SourceId) END) inh
        WHERE l.TenantId = @tenantId AND l.ProjectId = @projectId AND l.Category = N'COST' AND l.Stage IN (N'COMMITTED', N'INCURRED')
    ), b AS (
        SELECT e.*, COALESCE(e.OwnId, CASE WHEN e.WbsItemId IS NULL THEN e.InheritedId END) AS AllocationId,
               CASE WHEN e.OwnLineId IS NOT NULL THEN N'LINE' WHEN e.OwnId IS NOT NULL THEN N'OWN' WHEN e.WbsItemId IS NOT NULL THEN N'DOCUMENT'
                    WHEN e.InheritedId IS NOT NULL THEN N'CONTRACT' ELSE N'NONE' END AS Basis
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

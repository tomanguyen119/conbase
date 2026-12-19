-- Rollback V069: line splits, IsCostBearing, WBS code pattern.
-- Refused (THROW 50069) while a line split exists (in force or in history): removing the column would merge their versions into the document sequence
-- and change how cost is split. Withdraw the line splits and decide with the users first.
-- Data lost when it runs: the "receives cost" flag of WBS items (every item receives cost again, as before V069) and the WBS code pattern of each company
-- (the suggestion goes back to "parent code + .NN"). Splits made by "spread unallocated cost" are ordinary document splits and are kept.
-- Back up first; run as the migration login; delete the V069 row from dbo.SchemaVersion; redeploy the application version before V069.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF COL_LENGTH(N'fin.CostAllocation', N'SourceLineId') IS NOT NULL
   AND EXISTS (SELECT 1 FROM fin.CostAllocation WHERE SourceLineId IS NOT NULL)
    THROW 50069, N'V069 rollback refused: line cost splits exist (fin.CostAllocation.SourceLineId). Remove them first.', 1;
GO
BEGIN TRANSACTION;
-- the V063 function (own split = the document split)
-- ALTER (not CREATE OR ALTER): SQL Server 2014; the function exists since V063
EXEC (N'ALTER FUNCTION fin.fn_ProjectCostAllocated (@tenantId bigint, @projectId bigint, @decimals int)
RETURNS TABLE
AS RETURN
    WITH e AS (
        SELECT l.Id, l.Stage, l.SourceType, l.SourceId, l.SourceLineId, l.EntryDate, l.CostCodeId, l.WbsItemId, l.Amount, l.PartnerId,
               own.Id AS OwnId, inh.Id AS InheritedId
        FROM fin.ProjectLedger l
        OUTER APPLY (SELECT TOP 1 a.Id FROM fin.CostAllocation a
                     WHERE a.ProjectId = l.ProjectId AND a.SourceType = l.SourceType AND a.SourceId = l.SourceId AND a.Status = N''ACTIVE'') own
        OUTER APPLY (SELECT TOP 1 a.Id FROM fin.CostAllocation a
                     WHERE l.SourceType IN (N''ACCEPTANCE'', N''VARIATION'', N''SETTLEMENT'') AND a.ProjectId = l.ProjectId AND a.SourceType = N''CONTRACT''
                       AND a.Status = N''ACTIVE''
                       AND a.SourceId = CASE l.SourceType
                             WHEN N''ACCEPTANCE'' THEN (SELECT x.ContractId FROM acp.Acceptance x WHERE x.Id = l.SourceId)
                             WHEN N''VARIATION'' THEN (SELECT x.ContractId FROM ctr.Variation x WHERE x.Id = l.SourceId)
                             WHEN N''SETTLEMENT'' THEN (SELECT x.ContractId FROM acp.FinalSettlement x WHERE x.Id = l.SourceId) END) inh
        WHERE l.TenantId = @tenantId AND l.ProjectId = @projectId AND l.Category = N''COST'' AND l.Stage IN (N''COMMITTED'', N''INCURRED'')
    ), b AS (
        SELECT e.*, COALESCE(e.OwnId, CASE WHEN e.WbsItemId IS NULL THEN e.InheritedId END) AS AllocationId,
               CASE WHEN e.OwnId IS NOT NULL THEN N''OWN'' WHEN e.WbsItemId IS NOT NULL THEN N''DOCUMENT'' WHEN e.InheritedId IS NOT NULL THEN N''CONTRACT''
                    ELSE N''NONE'' END AS Basis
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
    FROM b WHERE b.AllocationId IS NULL;');

IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_fin_CostAllocation_Active' AND object_id = OBJECT_ID(N'fin.CostAllocation'))
    DROP INDEX UX_fin_CostAllocation_Active ON fin.CostAllocation;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_fin_CostAllocation_Version' AND object_id = OBJECT_ID(N'fin.CostAllocation'))
    DROP INDEX UX_fin_CostAllocation_Version ON fin.CostAllocation;
IF COL_LENGTH(N'fin.CostAllocation', N'SourceLineId') IS NOT NULL
    ALTER TABLE fin.CostAllocation DROP COLUMN SourceLineId;
CREATE UNIQUE NONCLUSTERED INDEX UX_fin_CostAllocation_Version ON fin.CostAllocation (ProjectId, SourceType, SourceId, VersionNo);
CREATE UNIQUE NONCLUSTERED INDEX UX_fin_CostAllocation_Active ON fin.CostAllocation (ProjectId, SourceType, SourceId) WHERE Status = N'ACTIVE';

IF COL_LENGTH(N'prj.WbsItem', N'IsCostBearing') IS NOT NULL
BEGIN
    ALTER TABLE prj.WbsItem DROP CONSTRAINT DF_prj_WbsItem_IsCostBearing;
    ALTER TABLE prj.WbsItem DROP COLUMN IsCostBearing;
END
IF OBJECT_ID(N'prj.WbsSetting', N'U') IS NOT NULL DROP TABLE prj.WbsSetting;
COMMIT;
GO

-- Rollback V111: fin.fn_ProjectCostAllocated trở lại định nghĩa của V069 (nguyên văn) – dòng PO_SETTLEMENT không kế thừa phân bổ của đơn hàng nữa
-- (báo cáo theo WBS lệch tổng dự án đúng bằng phần điều chỉnh quyết toán đơn hàng, như trước V111). Không có dữ liệu nào bị đổi hoặc mất: V111 chỉ thay
-- cách ĐỌC sổ chi phí. Chạy bằng tài khoản migration: sqlcmd -b -I -i V111__po_settlement_allocation.down.sql; triển khai lại bản ứng dụng trước V111.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
-- ALTER (SQL Server 2014): hàm có từ V063
ALTER FUNCTION fin.fn_ProjectCostAllocated (@tenantId bigint, @projectId bigint, @decimals int)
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
DELETE dbo.SchemaVersion WHERE Version = 111;
GO

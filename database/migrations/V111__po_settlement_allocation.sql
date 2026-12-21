-- V111 (Đợt 2 – W2-03) Sổ chi phí mua hàng: dòng quyết toán đơn hàng (nguồn PO_SETTLEMENT, V104) kế thừa phân bổ WBS / CBS của đơn hàng.
--   Trước V111 các dòng này (điều chỉnh cam kết, chênh lệch giá, hàng giao thẳng) không có phân bổ nên nằm ngoài mọi hạng mục WBS: báo cáo theo WBS lệch
--   tổng dự án đúng bằng phần quyết toán. fin.fn_ProjectCostAllocated giờ áp cho dòng PO_SETTLEMENT (không có phân bổ riêng, không có WBS trên chứng từ)
--   phân bổ đang hiệu lực của ĐƠN HÀNG: phân bổ theo dòng của cùng dòng đơn trước, rồi phân bổ chứng từ – đúng như các dòng sổ của chính đơn hàng.
--   Basis mới: PO (theo phân bổ của đơn hàng). Cột, thứ tự cột và cách làm tròn giữ nguyên (V063 / V069).
-- Chỉ thay hàm (ALTER – chạy trên SQL Server 2014), không ghi dữ liệu. Rollback: database/rollback/V111__po_settlement_allocation.down.sql.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
ALTER FUNCTION fin.fn_ProjectCostAllocated (@tenantId bigint, @projectId bigint, @decimals int)
RETURNS TABLE
AS RETURN
    WITH e AS (
        SELECT l.Id, l.Stage, l.SourceType, l.SourceId, l.SourceLineId, l.EntryDate, l.CostCodeId, l.WbsItemId, l.Amount, l.PartnerId,
               own.Id AS OwnId, own.SourceLineId AS OwnLineId, inh.Id AS InheritedId, po.Id AS PoAllocationId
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
        -- V111: a settlement row of a purchase order (PO_SETTLEMENT, SourceId = order, SourceLineId = order line / −adjustment / 0) follows the order's
        -- split as the order's own entries do: the split of the same order line first, then the order's document split
        OUTER APPLY (SELECT TOP 1 a.Id FROM fin.CostAllocation a
                     WHERE l.SourceType = N'PO_SETTLEMENT' AND a.ProjectId = l.ProjectId AND a.SourceType = N'PO' AND a.SourceId = l.SourceId
                       AND a.Status = N'ACTIVE' AND (a.SourceLineId IS NULL OR a.SourceLineId = l.SourceLineId)
                     ORDER BY CASE WHEN a.SourceLineId IS NULL THEN 1 ELSE 0 END) po
        WHERE l.TenantId = @tenantId AND l.ProjectId = @projectId AND l.Category = N'COST' AND l.Stage IN (N'COMMITTED', N'INCURRED')
    ), b AS (
        SELECT e.*, COALESCE(e.OwnId, CASE WHEN e.WbsItemId IS NULL THEN COALESCE(e.InheritedId, e.PoAllocationId) END) AS AllocationId,
               CASE WHEN e.OwnLineId IS NOT NULL THEN N'LINE' WHEN e.OwnId IS NOT NULL THEN N'OWN' WHEN e.WbsItemId IS NOT NULL THEN N'DOCUMENT'
                    WHEN e.InheritedId IS NOT NULL THEN N'CONTRACT' WHEN e.PoAllocationId IS NOT NULL THEN N'PO' ELSE N'NONE' END AS Basis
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

-- V114 (M-14 / B7): phiên bản dự toán và trạng thái SUPERSEDED cho dữ liệu đã có.
-- Phạm vi của một dự toán: cùng công ty, cùng số BOQ (mọi phiên bản của BOQ) và cùng loại dự toán (TENDER / BUDGET / REVISED).
-- Từ bản này ứng dụng đánh số VersionNo 1, 2, 3… trong phạm vi và khi duyệt bản mới thì bản đã duyệt trước đó chuyển SUPERSEDED.
-- Dữ liệu cũ (VersionNo luôn = 1, có thể nhiều dự toán APPROVED cùng phạm vi):
--   1) VersionNo đánh lại theo thứ tự lập (Id) trong phạm vi (dự toán đã xóa mềm vẫn giữ số để số không bị dùng lại);
--   2) trong mỗi phạm vi chỉ giữ dự toán APPROVED có phiên bản cao nhất, các dự toán APPROVED khác chuyển SUPERSEDED (giữ nguyên ApprovedAt).
-- Không đổi cấu trúc bảng (CK_est_Estimate_Status đã có SUPERSEDED từ V002). Chạy được trên SQL Server 2014.
-- Rollback: database/rollback/V114__estimate_versions.down.sql.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
DECLARE @renumbered int, @superseded int;
;WITH s AS (
    SELECT e.VersionNo,
           ROW_NUMBER() OVER (PARTITION BY e.TenantId, e.CompanyId, b.BoqNo, e.EstimateType ORDER BY e.Id) AS rn
    FROM est.Estimate e JOIN est.Boq b ON b.Id = e.BoqId
)
UPDATE s SET VersionNo = rn WHERE VersionNo <> rn;
SET @renumbered = @@ROWCOUNT;

;WITH a AS (
    SELECT e.Status, e.UpdatedAt,
           ROW_NUMBER() OVER (PARTITION BY e.TenantId, e.CompanyId, b.BoqNo, e.EstimateType ORDER BY e.VersionNo DESC, e.Id DESC) AS rn
    FROM est.Estimate e JOIN est.Boq b ON b.Id = e.BoqId
    WHERE e.Status = N'APPROVED' AND e.IsDeleted = 0
)
UPDATE a SET Status = N'SUPERSEDED', UpdatedAt = SYSUTCDATETIME() WHERE rn > 1;
SET @superseded = @@ROWCOUNT;
PRINT N'V114: đánh lại phiên bản ' + CAST(@renumbered AS nvarchar(20)) + N' dự toán; chuyển SUPERSEDED ' + CAST(@superseded AS nvarchar(20)) + N' dự toán.';
GO

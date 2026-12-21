-- Xem trước tác động của V106 (estimate_versions) TRƯỚC khi chạy migration trên CSDL thật.
-- Chỉ đọc (SELECT), không thay đổi dữ liệu. Chạy bằng tài khoản migration hoặc tài khoản chỉ đọc:
--   sqlcmd -S <server> -d Conbase -E -b -I -W -s"|" -i V106__estimate_versions.preview.sql
-- Kết quả 1: dự toán sẽ được đánh lại VersionNo (số cũ → số mới).
-- Kết quả 2: dự toán đang APPROVED sẽ chuyển SUPERSEDED (vì cùng phạm vi đã có bản APPROVED phiên bản cao hơn).
-- Kết quả 3: tổng hợp. Phạm vi = cùng tenant, công ty, số BOQ, loại dự toán (giống hệt V106).
-- Chạy được trên SQL Server 2014.
SET NOCOUNT ON;

;WITH s AS (
    SELECT e.Id, e.TenantId, e.CompanyId, b.BoqNo, e.EstimateType, e.Status, e.IsDeleted, e.VersionNo AS VersionNoCu,
           ROW_NUMBER() OVER (PARTITION BY e.TenantId, e.CompanyId, b.BoqNo, e.EstimateType ORDER BY e.Id) AS VersionNoMoi
    FROM est.Estimate e JOIN est.Boq b ON b.Id = e.BoqId
)
SELECT N'DANH_LAI_PHIEN_BAN' AS ThayDoi, Id AS EstimateId, TenantId, CompanyId, BoqNo, EstimateType, Status, IsDeleted, VersionNoCu, VersionNoMoi
FROM s WHERE VersionNoCu <> VersionNoMoi
ORDER BY TenantId, CompanyId, BoqNo, EstimateType, Id;

;WITH s AS (
    SELECT e.Id, e.TenantId, e.CompanyId, b.BoqNo, e.EstimateType, e.Status, e.IsDeleted, e.ApprovedAt,
           ROW_NUMBER() OVER (PARTITION BY e.TenantId, e.CompanyId, b.BoqNo, e.EstimateType ORDER BY e.Id) AS VersionNoMoi
    FROM est.Estimate e JOIN est.Boq b ON b.Id = e.BoqId
), a AS (
    SELECT s.*, ROW_NUMBER() OVER (PARTITION BY TenantId, CompanyId, BoqNo, EstimateType ORDER BY VersionNoMoi DESC, Id DESC) AS rn
    FROM s WHERE Status = N'APPROVED' AND IsDeleted = 0
)
SELECT N'APPROVED_THANH_SUPERSEDED' AS ThayDoi, Id AS EstimateId, TenantId, CompanyId, BoqNo, EstimateType, VersionNoMoi, ApprovedAt
FROM a WHERE rn > 1
ORDER BY TenantId, CompanyId, BoqNo, EstimateType, Id;

;WITH s AS (
    SELECT e.Id, e.Status, e.IsDeleted, e.VersionNo,
           ROW_NUMBER() OVER (PARTITION BY e.TenantId, e.CompanyId, b.BoqNo, e.EstimateType ORDER BY e.Id) AS VersionNoMoi,
           SUM(CASE WHEN e.Status = N'APPROVED' AND e.IsDeleted = 0 THEN 1 ELSE 0 END)
               OVER (PARTITION BY e.TenantId, e.CompanyId, b.BoqNo, e.EstimateType) AS SoApprovedTrongPhamVi
    FROM est.Estimate e JOIN est.Boq b ON b.Id = e.BoqId
)
SELECT COUNT(*) AS TongDuToan,
       SUM(CASE WHEN VersionNo <> VersionNoMoi THEN 1 ELSE 0 END) AS SeDanhLaiPhienBan,
       SUM(CASE WHEN Status = N'APPROVED' AND IsDeleted = 0 AND SoApprovedTrongPhamVi > 1 THEN 1 ELSE 0 END) AS ApprovedTrongPhamViCoNhieuBan
FROM s;

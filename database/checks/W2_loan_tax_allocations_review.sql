-- W2-06 – Rà soát dữ liệu cũ sau D1-09 (Q4: phiếu chi trả nợ gốc vay và nộp thuế KHÔNG BAO GIỜ là chi phí dự án).
-- Trước bản D1-09, phiếu chi loại LOAN_REPAY (trả nợ vay – trước đây gộp cả lãi vay) và TAX được phân bổ cho dự án; phân bổ cũ vẫn nằm trong
-- chi phí dự án (fin.ProjectLedger, nguồn CASH_VOUCHER). Script liệt kê các phân bổ đó để kế toán mở phiếu và BỎ phân bổ (gửi danh sách rỗng –
-- hệ thống ghi bút toán đảo). Phiếu LOAN_REPAY thực chất là lãi vay phải được xử lý tay (đổi loại LOAN_INTEREST nếu nghiệp vụ cho phép rồi phân bổ lại).
--
-- CHỈ ĐỌC (SELECT), không thay đổi dữ liệu. Tương thích SQL Server 2014:
--   sqlcmd -S <server> -d Conbase -E -b -I -W -s"|" -i W2_loan_tax_allocations_review.sql
-- Kết quả 1: từng dòng phân bổ dự án của phiếu chi LOAN_REPAY / TAX, kèm số đang nằm trong sổ chi phí dự án (INCURRED / SETTLED ròng sau đảo).
-- Kết quả 2: phiếu LOAN_REPAY / TAX không còn dòng phân bổ nhưng sổ chi phí dự án vẫn còn số ròng ≠ 0 (bất thường, cần kiểm tra).
-- Kết quả 3: tổng hợp theo dự án.
SET NOCOUNT ON;

;WITH ledger AS (
    SELECT l.SourceId, l.SourceLineId, l.ProjectId,
           SUM(CASE WHEN l.Stage = N'INCURRED' THEN l.Amount ELSE 0 END) AS SoDaGhiNhan,
           SUM(CASE WHEN l.Stage = N'SETTLED' THEN l.Amount ELSE 0 END) AS SoDaThanhToan
    FROM fin.ProjectLedger l
    WHERE l.SourceType = N'CASH_VOUCHER' AND l.Category = N'COST'
    GROUP BY l.SourceId, l.SourceLineId, l.ProjectId
)
SELECT v.TenantId, v.CompanyId, v.VoucherNo AS PhieuChi, v.VoucherDate AS NgayChi, v.Category AS LoaiPhieu, v.Status AS TrangThaiPhieu,
       v.Amount AS SoTienPhieu, p.ProjectCode, p.ProjectName, cc.CostCode, a.Amount AS SoPhanBo, a.Ratio AS TyLe, a.Note AS GhiChuPhanBo,
       ISNULL(lg.SoDaGhiNhan, 0) AS ChiPhiDuAnDangGhiNhan, ISNULL(lg.SoDaThanhToan, 0) AS ChiPhiDuAnDaThanhToan,
       v.Description AS DienGiai, a.CreatedAt AS NgayPhanBo, v.Id AS VoucherId, a.Id AS AllocationId
FROM pay.CashVoucherAllocation a
JOIN pay.CashVoucher v ON v.Id = a.VoucherId
JOIN prj.Project p ON p.Id = a.ProjectId
LEFT JOIN est.CostCode cc ON cc.Id = a.CostCodeId
LEFT JOIN ledger lg ON lg.SourceId = v.Id AND lg.SourceLineId = a.Id
WHERE v.Category IN (N'LOAN_REPAY', N'TAX') AND v.IsDeleted = 0
ORDER BY v.TenantId, v.CompanyId, v.VoucherDate, v.VoucherNo, a.Id;

;WITH ledger AS (
    SELECT l.SourceId, l.ProjectId,
           SUM(CASE WHEN l.Stage = N'INCURRED' THEN l.Amount ELSE 0 END) AS SoDaGhiNhan,
           SUM(CASE WHEN l.Stage = N'SETTLED' THEN l.Amount ELSE 0 END) AS SoDaThanhToan
    FROM fin.ProjectLedger l
    WHERE l.SourceType = N'CASH_VOUCHER' AND l.Category = N'COST'
    GROUP BY l.SourceId, l.ProjectId
)
SELECT v.TenantId, v.CompanyId, v.VoucherNo AS PhieuChi, v.VoucherDate AS NgayChi, v.Category AS LoaiPhieu, v.Status AS TrangThaiPhieu,
       p.ProjectCode, lg.SoDaGhiNhan AS ChiPhiDuAnDangGhiNhan, lg.SoDaThanhToan AS ChiPhiDuAnDaThanhToan, v.Id AS VoucherId
FROM ledger lg
JOIN pay.CashVoucher v ON v.Id = lg.SourceId
JOIN prj.Project p ON p.Id = lg.ProjectId
WHERE v.Category IN (N'LOAN_REPAY', N'TAX') AND (lg.SoDaGhiNhan <> 0 OR lg.SoDaThanhToan <> 0)
  AND NOT EXISTS (SELECT 1 FROM pay.CashVoucherAllocation a WHERE a.VoucherId = v.Id AND a.ProjectId = lg.ProjectId)
ORDER BY v.TenantId, v.CompanyId, v.VoucherDate, v.VoucherNo;

SELECT v.TenantId, v.CompanyId, p.ProjectCode, p.ProjectName, v.Category AS LoaiPhieu, COUNT(DISTINCT v.Id) AS SoPhieu, SUM(a.Amount) AS TongPhanBo
FROM pay.CashVoucherAllocation a
JOIN pay.CashVoucher v ON v.Id = a.VoucherId
JOIN prj.Project p ON p.Id = a.ProjectId
WHERE v.Category IN (N'LOAN_REPAY', N'TAX') AND v.IsDeleted = 0
GROUP BY v.TenantId, v.CompanyId, p.ProjectCode, p.ProjectName, v.Category
ORDER BY v.TenantId, v.CompanyId, p.ProjectCode, v.Category;

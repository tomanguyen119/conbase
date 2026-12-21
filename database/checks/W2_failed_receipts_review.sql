-- W2-06 – Rà soát dữ liệu cũ sau V105 (khóa hàng không đạt QC – Q3, D1-06 "rủi ro còn lại").
-- Dòng phiếu nhập đã kết luận KHÔNG ĐẠT (QcStatus = FAILED) TRƯỚC khi chạy V105 không được khóa tự động (V105 không biết phần tồn còn lại
-- là hàng đạt hay không). Script liệt kê các dòng đó mà kho nhập vẫn còn tồn CHƯA KHÓA (Quantity − QcHoldQuantity > 0) cùng vật tư / lô,
-- để thủ kho + QA xử lý tay: chuyển kho cách ly (TRANSFER_OUT sang kho QUARANTINE) hoặc trả nhà cung cấp (RETURN_TO_SUPPLIER theo đơn).
--
-- CHỈ ĐỌC (SELECT), không thay đổi dữ liệu. Chạy SAU V105 (cần cột inv.StockBalance.QcHoldQuantity). Tương thích SQL Server 2014:
--   sqlcmd -S <server> -d Conbase -E -b -I -W -s"|" -i W2_failed_receipts_review.sql
-- "Trước V105": thời điểm dòng được đặt FAILED (UpdatedAt của dòng, UTC) sớm hơn thời điểm chạy V105 (dbo.SchemaVersion.AppliedAt).
-- Kết quả 1: từng dòng phiếu nhập FAILED trước V105 còn tồn chưa khóa (SoLuongCanXuLy = MIN(SL nhập của dòng, tồn chưa khóa)).
-- Kết quả 2: tổng hợp theo kho.
SET NOCOUNT ON;

IF COL_LENGTH(N'inv.StockBalance', N'QcHoldQuantity') IS NULL
BEGIN
    RAISERROR(N'CSDL chưa chạy V105 (thiếu cột inv.StockBalance.QcHoldQuantity) – chưa cần rà soát.', 16, 1);
    SET NOEXEC ON;
END
GO

DECLARE @v105 datetime2 = (SELECT MAX(AppliedAt) FROM dbo.SchemaVersion WHERE ScriptName LIKE N'V105[_][_]%');

;WITH f AS (
    SELECT l.Id AS LineId, d.TenantId, d.CompanyId, d.Id AS DocumentId, d.DocNo, d.DocDate, d.PoId, d.WarehouseId, l.MaterialId, l.LotId,
           l.BaseQuantity AS SoLuongNhap, COALESCE(l.UpdatedAt, l.CreatedAt) AS ThoiDiemFailed
    FROM inv.StockDocumentLine l JOIN inv.StockDocument d ON d.Id = l.DocumentId
    WHERE l.QcStatus = N'FAILED' AND d.DocType = N'RECEIPT' AND d.Status = N'POSTED' AND d.IsDeleted = 0
      AND (@v105 IS NULL OR COALESCE(l.UpdatedAt, l.CreatedAt) < @v105)
)
SELECT f.TenantId, f.CompanyId, w.WarehouseCode, w.WarehouseName, w.WarehouseType, f.DocNo AS PhieuNhap, f.DocDate AS NgayNhap, po.PoNo AS DonMuaHang,
       m.MaterialCode, m.MaterialName, lo.LotNo, f.SoLuongNhap, b.Quantity AS TonHienTai, b.QcHoldQuantity AS DangKhoa,
       b.Quantity - b.QcHoldQuantity AS TonChuaKhoa,
       CASE WHEN f.SoLuongNhap < b.Quantity - b.QcHoldQuantity THEN f.SoLuongNhap ELSE b.Quantity - b.QcHoldQuantity END AS SoLuongCanXuLy,
       qi.InspectionNo AS PhieuKiemTra, qi.Findings AS NoiDungKhongDat, f.ThoiDiemFailed, f.DocumentId, f.LineId
FROM f
JOIN inv.Warehouse w ON w.Id = f.WarehouseId
JOIN mat.Material m ON m.Id = f.MaterialId
JOIN inv.StockBalance b ON b.WarehouseId = f.WarehouseId AND b.MaterialId = f.MaterialId
                       AND (b.LotId = f.LotId OR (b.LotId IS NULL AND f.LotId IS NULL))
LEFT JOIN inv.Lot lo ON lo.Id = f.LotId
LEFT JOIN pur.PurchaseOrder po ON po.Id = f.PoId
OUTER APPLY (SELECT TOP 1 i.InspectionNo, i.Findings FROM ops.QualityInspection i
             WHERE i.StockDocumentId = f.DocumentId AND i.IsDeleted = 0 AND i.Status = N'DONE' AND i.Result = N'FAIL'
             ORDER BY i.UpdatedAt DESC, i.Id DESC) qi
WHERE b.Quantity - b.QcHoldQuantity > 0
ORDER BY f.TenantId, f.CompanyId, w.WarehouseCode, m.MaterialCode, f.DocDate, f.DocNo;

;WITH f AS (
    SELECT d.TenantId, d.CompanyId, d.WarehouseId, l.MaterialId, l.LotId
    FROM inv.StockDocumentLine l JOIN inv.StockDocument d ON d.Id = l.DocumentId
    WHERE l.QcStatus = N'FAILED' AND d.DocType = N'RECEIPT' AND d.Status = N'POSTED' AND d.IsDeleted = 0
      AND (@v105 IS NULL OR COALESCE(l.UpdatedAt, l.CreatedAt) < @v105)
    GROUP BY d.TenantId, d.CompanyId, d.WarehouseId, l.MaterialId, l.LotId
)
SELECT f.TenantId, f.CompanyId, w.WarehouseCode, w.WarehouseName, COUNT(*) AS SoVatTuLo,
       SUM(b.Quantity - b.QcHoldQuantity) AS TongTonChuaKhoa, SUM(CASE WHEN b.Quantity = 0 THEN 0 ELSE (b.Quantity - b.QcHoldQuantity) * b.TotalValue / b.Quantity END) AS GiaTriUocTinh
FROM f
JOIN inv.Warehouse w ON w.Id = f.WarehouseId
JOIN inv.StockBalance b ON b.WarehouseId = f.WarehouseId AND b.MaterialId = f.MaterialId
                       AND (b.LotId = f.LotId OR (b.LotId IS NULL AND f.LotId IS NULL))
WHERE b.Quantity - b.QcHoldQuantity > 0
GROUP BY f.TenantId, f.CompanyId, w.WarehouseCode, w.WarehouseName
ORDER BY f.TenantId, f.CompanyId, w.WarehouseCode;
GO
SET NOEXEC OFF;
GO

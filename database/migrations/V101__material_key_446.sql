-- V101: khóa nhận diện vật tư (mat.Material.NormalizedKey) tối đa 446 ký tự thay vì 450.
-- Lý do: chỉ mục duy nhất UX_mat_Material_2 (TenantId bigint 8 byte + NormalizedKey nvarchar) phải ≤ 900 byte trên SQL Server 2014
-- (2016+ cho 1 700 byte với chỉ mục nonclustered): 8 + 446 × 2 = 900. Khóa dài hơn làm SQL Server 2014 từ chối ghi vật tư.
-- MaterialKey.Build cắt ở 446 từ bản này; khóa cũ dài hơn được cắt cùng cách (LEFT 446 – đúng bằng kết quả Build mới, vì Build chỉ cắt đuôi).
-- Dòng nào cắt xong sẽ trùng khóa với dòng khác của cùng tenant thì GIỮ NGUYÊN (không phá chỉ mục duy nhất, không gộp dữ liệu tự động);
-- số dòng giữ nguyên được in ra. Không đổi kiểu cột.
-- Rollback: database/rollback/V101__material_key_446.down.sql.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
DECLARE @long int = (SELECT COUNT(*) FROM mat.Material WHERE LEN(NormalizedKey) > 446), @cut int;
UPDATE m SET NormalizedKey = LEFT(m.NormalizedKey, 446)
FROM mat.Material m
WHERE LEN(m.NormalizedKey) > 446
  AND (m.IsDeleted = 1 OR NOT EXISTS (SELECT 1 FROM mat.Material o
                  WHERE o.TenantId = m.TenantId AND o.Id <> m.Id AND o.IsDeleted = 0 AND LEFT(o.NormalizedKey, 446) = LEFT(m.NormalizedKey, 446)));
SET @cut = @@ROWCOUNT;
PRINT CONCAT(N'V101: khóa vật tư dài hơn 446 ký tự: ', @long, N'; đã cắt: ', @cut, N'; giữ nguyên do trùng sau khi cắt: ', @long - @cut);
GO

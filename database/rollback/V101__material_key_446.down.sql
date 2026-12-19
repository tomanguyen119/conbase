-- Rollback V101: không có thao tác dữ liệu. NormalizedKey là dữ liệu dẫn xuất (MaterialKey.Build từ tên, quy cách, thương hiệu, ĐVT cơ sở):
-- bản ứng dụng trước V101 tự tính lại khóa (tối đa 450 ký tự) khi vật tư được lưu lại; khóa đã cắt còn 446 ký tự vẫn hợp lệ với bản cũ.
-- Chỉ cần xóa dấu vết phiên bản để migration chạy lại được khi triển khai lại:
-- sqlcmd -b -I -i V101__material_key_446.down.sql (bằng tài khoản migration).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
DELETE dbo.SchemaVersion WHERE Version = 101;
GO

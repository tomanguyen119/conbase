-- Rollback V107: bỏ bảng core.IdempotencyKey (chỉ là khóa chống gửi trùng, không phải dữ liệu nghiệp vụ). Sau rollback, gửi lại cùng một yêu cầu
-- tạo phiếu thu/chi khác, lệnh chi, phiếu đề nghị thanh toán chi phí có thể lại tạo chứng từ trùng (như trước V107); bản ứng dụng trước V107
-- không đọc bảng này. Chạy bằng tài khoản migration: sqlcmd -b -I -i V107__idempotency_key.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'core.IdempotencyKey', N'U') IS NOT NULL DROP TABLE core.IdempotencyKey;
GO
DELETE dbo.SchemaVersion WHERE Version = 107;
GO

-- Rollback V121 (D4-02): IX_est_BoqItem_Sheet trở lại khóa (BoqId, SortOrder, Id) INCLUDE (ItemType, Amount) như V099. Không đụng dữ liệu.
-- Lưu ý: sau rollback, đọc bảng dự toán lớn theo trang lại phải sắp xếp toàn bộ BOQ ở mỗi trang (chậm hơn, kết quả không đổi).
-- Chạy bằng tài khoản migration: sqlcmd -b -I -i V121__estimate_sheet_page_index.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_BoqItem_Sheet' AND object_id = OBJECT_ID(N'est.BoqItem'))
    THROW 50121, N'V121 rollback refused: index est.BoqItem.IX_est_BoqItem_Sheet does not exist.', 1;
GO
BEGIN TRANSACTION;
CREATE NONCLUSTERED INDEX IX_est_BoqItem_Sheet ON est.BoqItem (BoqId, SortOrder, Id) INCLUDE (ItemType, Amount) WITH (DROP_EXISTING = ON);
DELETE dbo.SchemaVersion WHERE Version = 121;
COMMIT;
GO

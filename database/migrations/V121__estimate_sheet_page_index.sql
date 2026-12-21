-- V121 (D4-02 – dự toán đến 100 000 dòng công việc): chỉ mục đọc bảng dự toán theo trang. Chỉ đổi chỉ mục, không đổi dữ liệu.
-- Bảng dự toán đọc theo thứ tự (SortOrder, ItemNo, Id) với OFFSET / FETCH. IX_est_BoqItem_Sheet (BoqId, SortOrder, Id) không có ItemNo trong khóa nên mỗi
-- trang phải sắp xếp lại toàn bộ dòng của BOQ (đo ở 100 000 dòng: ~0,7–1 giây mỗi trang, kể cả trang 50 dòng). Thêm ItemNo vào khóa (giữ INCLUDE
-- (ItemType, Amount) của V099 cho phép tính tổng BOQ) → trang được lấy theo đúng thứ tự chỉ mục, chỉ đọc phần khóa của các dòng đứng trước trang.
-- SQL Server 2014: CREATE INDEX … WITH (DROP_EXISTING = ON) – không có cú pháp 2016+.
-- Rollback: database/rollback/V121__estimate_sheet_page_index.down.sql.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
CREATE NONCLUSTERED INDEX IX_est_BoqItem_Sheet ON est.BoqItem (BoqId, SortOrder, ItemNo, Id) INCLUDE (ItemType, Amount) WITH (DROP_EXISTING = ON);
GO

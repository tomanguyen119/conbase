-- Rollback V106 (M-14 / B7): trước V106 mọi dự toán có VersionNo = 1 và không có dự toán nào ở trạng thái SUPERSEDED
-- (không câu lệnh nào đặt trạng thái này). Hoàn nguyên đúng như vậy: dự toán SUPERSEDED đã từng được duyệt (ApprovedAt có giá trị) trở lại APPROVED,
-- VersionNo về 1. Chỉ dùng cùng với việc triển khai lại bản ứng dụng trước V106.
-- sqlcmd -b -I -i V106__estimate_versions.down.sql (bằng tài khoản migration).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
UPDATE est.Estimate SET Status = N'APPROVED' WHERE Status = N'SUPERSEDED' AND ApprovedAt IS NOT NULL;
UPDATE est.Estimate SET VersionNo = 1 WHERE VersionNo <> 1;
DELETE dbo.SchemaVersion WHERE Version = 106;
GO

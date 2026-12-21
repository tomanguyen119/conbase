-- Rollback V114 (biến đầu vào của mẫu tổng hợp kinh phí – tổng mức đầu tư; tỷ lệ hao hụt vật liệu).
-- Bị từ chối khi đã có dữ liệu do người dùng nhập: biến của mẫu (est.CalcTemplateVariable), tỷ lệ hao hụt trong định mức / phân tích đơn giá /
-- ảnh chụp tài nguyên của dự toán. Gỡ khi đó làm mất cấu trúc tổng mức đầu tư của mẫu và làm đơn giá đã tính không giải thích được.
-- Xử lý trước theo quy trình của doanh nghiệp (xóa biến của mẫu nháp, bỏ tỷ lệ hao hụt, lập lại dự toán), rồi mới chạy.
-- Guards and changes are one batch: a refused guard stops the batch even when the script is run without sqlcmd -b.
-- Run with the migration login: sqlcmd -b -I -i V114__estimate_investment_wastage.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF OBJECT_ID(N'est.CalcTemplateVariable', N'U') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM est.CalcTemplateVariable)
        THROW 50114, N''V114 rollback refused: cost summary templates declare input variables (est.CalcTemplateVariable).'', 1;');
IF COL_LENGTH(N'est.NormComponent', N'WastagePct') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM est.NormComponent WHERE WastagePct IS NOT NULL)
        THROW 50114, N''V114 rollback refused: norms declare a wastage rate (est.NormComponent.WastagePct).'', 1;');
IF COL_LENGTH(N'est.BoqItemResource', N'WastagePct') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM est.BoqItemResource WHERE WastagePct IS NOT NULL)
        THROW 50114, N''V114 rollback refused: unit price analyses use a wastage rate (est.BoqItemResource.WastagePct).'', 1;');
IF COL_LENGTH(N'est.EstimateResource', N'WastagePct') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM est.EstimateResource WHERE WastagePct IS NOT NULL)
        THROW 50114, N''V114 rollback refused: estimates hold resources with wastage (est.EstimateResource.WastagePct).'', 1;');
BEGIN TRANSACTION;
IF OBJECT_ID(N'est.CK_est_EstimateResource_Wastage', N'C') IS NOT NULL ALTER TABLE est.EstimateResource DROP CONSTRAINT CK_est_EstimateResource_Wastage;
IF COL_LENGTH(N'est.EstimateResource', N'WastageQuantity') IS NOT NULL ALTER TABLE est.EstimateResource DROP COLUMN WastageQuantity;
IF COL_LENGTH(N'est.EstimateResource', N'WastagePct') IS NOT NULL ALTER TABLE est.EstimateResource DROP COLUMN WastagePct;
IF OBJECT_ID(N'est.CK_est_BoqItemResource_Wastage', N'C') IS NOT NULL ALTER TABLE est.BoqItemResource DROP CONSTRAINT CK_est_BoqItemResource_Wastage;
IF COL_LENGTH(N'est.BoqItemResource', N'WastagePct') IS NOT NULL ALTER TABLE est.BoqItemResource DROP COLUMN WastagePct;
IF OBJECT_ID(N'est.CK_est_NormComponent_Wastage', N'C') IS NOT NULL ALTER TABLE est.NormComponent DROP CONSTRAINT CK_est_NormComponent_Wastage;
IF COL_LENGTH(N'est.NormComponent', N'WastagePct') IS NOT NULL ALTER TABLE est.NormComponent DROP COLUMN WastagePct;
IF OBJECT_ID(N'est.CalcTemplateVariable', N'U') IS NOT NULL DROP TABLE est.CalcTemplateVariable;
DELETE dbo.SchemaVersion WHERE Version = 114;
COMMIT;
GO

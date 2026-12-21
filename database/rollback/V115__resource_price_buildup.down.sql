-- Rollback V115 (bảng tính giá ca máy / đơn giá nhân công của bộ giá).
-- Bị từ chối khi đã có bảng tính giá (est.ResourcePriceBuildUp): gỡ khi đó làm mất số liệu doanh nghiệp đã khai báo (nguyên giá, tỷ lệ khấu hao,
-- mức lương…) và đơn giá trong bộ giá không còn giải thích được. Đơn giá đã ghi vào est.ResourcePrice không bị đụng tới.
-- Guards and changes are one batch: a refused guard stops the batch even when the script is run without sqlcmd -b.
-- Run with the migration login: sqlcmd -b -I -i V115__resource_price_buildup.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF OBJECT_ID(N'est.ResourcePriceBuildUp', N'U') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM est.ResourcePriceBuildUp)
        THROW 50115, N''V115 rollback refused: price build-ups exist (est.ResourcePriceBuildUp).'', 1;');
BEGIN TRANSACTION;
IF OBJECT_ID(N'est.ResourcePriceBuildUpCrew', N'U') IS NOT NULL DROP TABLE est.ResourcePriceBuildUpCrew;
IF OBJECT_ID(N'est.ResourcePriceBuildUp', N'U') IS NOT NULL DROP TABLE est.ResourcePriceBuildUp;
DELETE dbo.SchemaVersion WHERE Version = 115;
COMMIT;
GO

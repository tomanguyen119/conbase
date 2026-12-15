-- Rollback of V046: drops the tender status history and the liquidation-minutes columns (number, place, representatives).
-- Tender packages, competitors, settlements and the liquidation figures are untouched. Back up first; run with the migration login; delete the V046
-- row of dbo.SchemaVersion; go back to the application build before V046.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'tnd.TenderStatusHistory', N'U') IS NOT NULL DROP TABLE tnd.TenderStatusHistory;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ctr_Liquidation_No' AND object_id = OBJECT_ID(N'ctr.Liquidation'))
DROP INDEX UX_ctr_Liquidation_No ON ctr.Liquidation;
GO
IF COL_LENGTH(N'ctr.Liquidation', N'LiquidationNo') IS NOT NULL
ALTER TABLE ctr.Liquidation DROP COLUMN LiquidationNo, Place, OwnerRepName, OwnerRepTitle, PartnerRepName, PartnerRepTitle;
GO

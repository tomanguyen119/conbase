-- Rollback V079 (internal estimate from the contract estimate, target cost, commercial discount of pricing scenarios, internal bid floor).
-- Refused while it is used: a bid floor or exception exists (tnd.BidFloor), an internal estimate keeps a contract reference or a target cost, or a
-- pricing scenario has a commercial discount (dropping it would change the scenario's price). Those are decisions people made – remove them only by a
-- decided procedure. Guards and changes are one batch: a refused guard stops the batch even when the script is run without sqlcmd -b.
-- Run with the migration login: sqlcmd -b -i V079__internal_estimate_bid_floor.down.sql, then DELETE dbo.SchemaVersion WHERE Version = 79.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF OBJECT_ID(N'tnd.BidFloor', N'U') IS NOT NULL AND EXISTS (SELECT 1 FROM tnd.BidFloor)
    THROW 50079, N'V079 rollback refused: bid floors or exceptions exist (tnd.BidFloor).', 1;
IF COL_LENGTH(N'est.Boq', N'ContractBoqId') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM est.Boq WHERE ContractBoqId IS NOT NULL OR TargetCost IS NOT NULL)
        THROW 50079, N''V079 rollback refused: internal estimates keep a contract reference or a target cost (est.Boq).'', 1;');
IF COL_LENGTH(N'est.BoqItem', N'ContractItemId') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM est.BoqItem WHERE ContractItemId IS NOT NULL)
        THROW 50079, N''V079 rollback refused: estimate lines keep a contract line reference (est.BoqItem.ContractItemId).'', 1;');
IF COL_LENGTH(N'tnd.PricingScenario', N'CommercialDiscountPct') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM tnd.PricingScenario WHERE CommercialDiscountPct <> 0 OR DiscountAmount <> 0)
        THROW 50079, N''V079 rollback refused: pricing scenarios have a commercial discount.'', 1;');
BEGIN TRANSACTION;
IF OBJECT_ID(N'tnd.BidFloor', N'U') IS NOT NULL DROP TABLE tnd.BidFloor;
IF OBJECT_ID(N'tnd.CK_tnd_PricingScenario_Discount', N'C') IS NOT NULL ALTER TABLE tnd.PricingScenario DROP CONSTRAINT CK_tnd_PricingScenario_Discount;
IF OBJECT_ID(N'tnd.DF_tnd_PricingScenario_DiscountAmount', N'D') IS NOT NULL ALTER TABLE tnd.PricingScenario DROP CONSTRAINT DF_tnd_PricingScenario_DiscountAmount;
IF COL_LENGTH(N'tnd.PricingScenario', N'DiscountAmount') IS NOT NULL ALTER TABLE tnd.PricingScenario DROP COLUMN DiscountAmount;
IF OBJECT_ID(N'tnd.DF_tnd_PricingScenario_CommercialDiscountPct', N'D') IS NOT NULL
    ALTER TABLE tnd.PricingScenario DROP CONSTRAINT DF_tnd_PricingScenario_CommercialDiscountPct;
IF COL_LENGTH(N'tnd.PricingScenario', N'CommercialDiscountPct') IS NOT NULL ALTER TABLE tnd.PricingScenario DROP COLUMN CommercialDiscountPct;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_BoqItem_ContractItemId' AND object_id = OBJECT_ID(N'est.BoqItem'))
    DROP INDEX IX_est_BoqItem_ContractItemId ON est.BoqItem;
IF COL_LENGTH(N'est.BoqItem', N'ContractItemId') IS NOT NULL ALTER TABLE est.BoqItem DROP COLUMN ContractItemId;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_Boq_ContractBoqId' AND object_id = OBJECT_ID(N'est.Boq'))
    DROP INDEX IX_est_Boq_ContractBoqId ON est.Boq;
IF OBJECT_ID(N'est.CK_est_Boq_TargetCost', N'C') IS NOT NULL ALTER TABLE est.Boq DROP CONSTRAINT CK_est_Boq_TargetCost;
IF COL_LENGTH(N'est.Boq', N'TargetCost') IS NOT NULL ALTER TABLE est.Boq DROP COLUMN TargetCost;
IF COL_LENGTH(N'est.Boq', N'ContractBoqId') IS NOT NULL ALTER TABLE est.Boq DROP COLUMN ContractBoqId;
COMMIT;
GO

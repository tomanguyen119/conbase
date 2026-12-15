-- Rollback V047: drops asset counts, disposal records and warehouse transfers, and the two asset columns.
-- Assets, their status (DISPOSED stays DISPOSED), assignments, usage, maintenance and operating costs are kept. Lost: the warehouse each asset
-- is in and its move history, the purchase / rental contract link, disposal details (method, buyer, proceeds, book value) and asset counts.
-- Back up first; run as the migration login; delete the V047 row from dbo.SchemaVersion; redeploy the application version before V047.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'eqp.AssetCountLine', N'U') IS NOT NULL DROP TABLE eqp.AssetCountLine;
IF OBJECT_ID(N'eqp.AssetCount', N'U') IS NOT NULL DROP TABLE eqp.AssetCount;
IF OBJECT_ID(N'eqp.Disposal', N'U') IS NOT NULL DROP TABLE eqp.Disposal;
IF OBJECT_ID(N'eqp.Transfer', N'U') IS NOT NULL DROP TABLE eqp.Transfer;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_Equipment_CurrentWarehouseId' AND object_id = OBJECT_ID(N'eqp.Equipment'))
    DROP INDEX IX_eqp_Equipment_CurrentWarehouseId ON eqp.Equipment;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_Equipment_ContractId' AND object_id = OBJECT_ID(N'eqp.Equipment'))
    DROP INDEX IX_eqp_Equipment_ContractId ON eqp.Equipment;
IF OBJECT_ID(N'eqp.FK_eqp_Equipment_CurrentWarehouseId', N'F') IS NOT NULL ALTER TABLE eqp.Equipment DROP CONSTRAINT FK_eqp_Equipment_CurrentWarehouseId;
IF OBJECT_ID(N'eqp.FK_eqp_Equipment_ContractId', N'F') IS NOT NULL ALTER TABLE eqp.Equipment DROP CONSTRAINT FK_eqp_Equipment_ContractId;
GO
IF COL_LENGTH(N'eqp.Equipment', N'CurrentWarehouseId') IS NOT NULL ALTER TABLE eqp.Equipment DROP COLUMN CurrentWarehouseId;
IF COL_LENGTH(N'eqp.Equipment', N'ContractId') IS NOT NULL ALTER TABLE eqp.Equipment DROP COLUMN ContractId;
GO

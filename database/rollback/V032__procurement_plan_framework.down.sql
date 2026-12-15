-- Rollback of V032__procurement_plan_framework.sql (run with the migration account, after a backup).
-- Removes purchase-plan buyer assignment, buyer rules and framework price lists. Purchase orders keep their ContractId / DeliveryWarehouseId
-- values (both columns predate V032). Plans in status CANCELLED are set back to CLOSED so the original status rule can be restored.
-- WARNING: framework contracts become ordinary SUPPLY contracts with value 0; review them before running this script.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'ctr.ContractPriceItem', N'U') IS NOT NULL DROP TABLE ctr.ContractPriceItem;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_Contract_Framework' AND object_id = OBJECT_ID(N'ctr.Contract')) DROP INDEX IX_ctr_Contract_Framework ON ctr.Contract;
IF OBJECT_ID(N'ctr.CK_ctr_Contract_Framework', N'C') IS NOT NULL ALTER TABLE ctr.Contract DROP CONSTRAINT CK_ctr_Contract_Framework;
IF OBJECT_ID(N'ctr.DF_ctr_Contract_IsFramework', N'D') IS NOT NULL ALTER TABLE ctr.Contract DROP CONSTRAINT DF_ctr_Contract_IsFramework;
IF COL_LENGTH(N'ctr.Contract', N'IsFramework') IS NOT NULL ALTER TABLE ctr.Contract DROP COLUMN IsFramework;
IF COL_LENGTH(N'ctr.Contract', N'FrameworkCeiling') IS NOT NULL ALTER TABLE ctr.Contract DROP COLUMN FrameworkCeiling;
GO
IF OBJECT_ID(N'pur.BuyerRule', N'U') IS NOT NULL DROP TABLE pur.BuyerRule;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_PurchasePlanLine_PrLineId' AND object_id = OBJECT_ID(N'pur.PurchasePlanLine')) DROP INDEX IX_pur_PurchasePlanLine_PrLineId ON pur.PurchasePlanLine;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_PurchasePlanLine_BuyerUserId' AND object_id = OBJECT_ID(N'pur.PurchasePlanLine')) DROP INDEX IX_pur_PurchasePlanLine_BuyerUserId ON pur.PurchasePlanLine;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_PurchasePlanLine_ContractId' AND object_id = OBJECT_ID(N'pur.PurchasePlanLine')) DROP INDEX IX_pur_PurchasePlanLine_ContractId ON pur.PurchasePlanLine;
IF OBJECT_ID(N'pur.FK_pur_PurchasePlanLine_PrLineId', N'F') IS NOT NULL ALTER TABLE pur.PurchasePlanLine DROP CONSTRAINT FK_pur_PurchasePlanLine_PrLineId;
IF OBJECT_ID(N'pur.FK_pur_PurchasePlanLine_BuyerUserId', N'F') IS NOT NULL ALTER TABLE pur.PurchasePlanLine DROP CONSTRAINT FK_pur_PurchasePlanLine_BuyerUserId;
IF OBJECT_ID(N'pur.FK_pur_PurchasePlanLine_ContractId', N'F') IS NOT NULL ALTER TABLE pur.PurchasePlanLine DROP CONSTRAINT FK_pur_PurchasePlanLine_ContractId;
IF OBJECT_ID(N'pur.CK_pur_PurchasePlanLine_Method', N'C') IS NOT NULL ALTER TABLE pur.PurchasePlanLine DROP CONSTRAINT CK_pur_PurchasePlanLine_Method;
IF COL_LENGTH(N'pur.PurchasePlanLine', N'LineNo') IS NOT NULL ALTER TABLE pur.PurchasePlanLine DROP COLUMN [LineNo];
IF COL_LENGTH(N'pur.PurchasePlanLine', N'PrLineId') IS NOT NULL ALTER TABLE pur.PurchasePlanLine DROP COLUMN PrLineId;
IF COL_LENGTH(N'pur.PurchasePlanLine', N'BuyerUserId') IS NOT NULL ALTER TABLE pur.PurchasePlanLine DROP COLUMN BuyerUserId;
IF COL_LENGTH(N'pur.PurchasePlanLine', N'Method') IS NOT NULL ALTER TABLE pur.PurchasePlanLine DROP COLUMN Method;
IF COL_LENGTH(N'pur.PurchasePlanLine', N'ContractId') IS NOT NULL ALTER TABLE pur.PurchasePlanLine DROP COLUMN ContractId;
IF COL_LENGTH(N'pur.PurchasePlanLine', N'Note') IS NOT NULL ALTER TABLE pur.PurchasePlanLine DROP COLUMN Note;
GO
UPDATE pur.PurchasePlan SET Status = N'CLOSED' WHERE Status = N'CANCELLED';
IF OBJECT_ID(N'pur.CK_pur_PurchasePlan_Status', N'C') IS NOT NULL ALTER TABLE pur.PurchasePlan DROP CONSTRAINT CK_pur_PurchasePlan_Status;
ALTER TABLE pur.PurchasePlan ADD CONSTRAINT CK_pur_PurchasePlan_Status CHECK ([Status] IN (N'DRAFT', N'APPROVED', N'CLOSED'));
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_PurchasePlan_IssuedBy' AND object_id = OBJECT_ID(N'pur.PurchasePlan')) DROP INDEX IX_pur_PurchasePlan_IssuedBy ON pur.PurchasePlan;
IF OBJECT_ID(N'pur.FK_pur_PurchasePlan_IssuedBy', N'F') IS NOT NULL ALTER TABLE pur.PurchasePlan DROP CONSTRAINT FK_pur_PurchasePlan_IssuedBy;
IF COL_LENGTH(N'pur.PurchasePlan', N'IssuedBy') IS NOT NULL ALTER TABLE pur.PurchasePlan DROP COLUMN IssuedBy;
IF COL_LENGTH(N'pur.PurchasePlan', N'IssuedAt') IS NOT NULL ALTER TABLE pur.PurchasePlan DROP COLUMN IssuedAt;
IF COL_LENGTH(N'pur.PurchasePlan', N'Title') IS NOT NULL ALTER TABLE pur.PurchasePlan DROP COLUMN Title;
IF COL_LENGTH(N'pur.PurchasePlan', N'Note') IS NOT NULL ALTER TABLE pur.PurchasePlan DROP COLUMN Note;
GO
IF OBJECT_ID(N'dbo.SchemaVersion', N'U') IS NOT NULL DELETE FROM dbo.SchemaVersion WHERE Version = 32;

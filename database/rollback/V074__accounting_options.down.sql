-- Rollback of V074. Refused while a company uses the periodic inventory method or a non-calendar fiscal year, or an asset is depreciated by another
-- method than straight-line: without the columns their figures would silently change. Switch them back first (with the chief accountant).
-- Back up first; run as the migration login; DELETE dbo.SchemaVersion WHERE Version = 74; deploy the application version before V074.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'gl.Setting', N'InventoryMethod') IS NOT NULL
   AND EXISTS (SELECT 1 FROM gl.Setting WHERE InventoryMethod <> N'PERPETUAL' OR FiscalYearStartMonth <> 1)
    THROW 50074, N'V074 rollback refused: a company uses the periodic inventory method or a non-calendar fiscal year (gl.Setting).', 1;
IF COL_LENGTH(N'eqp.Equipment', N'DepreciationMethod') IS NOT NULL
   AND EXISTS (SELECT 1 FROM eqp.Equipment WHERE DepreciationMethod <> N'STRAIGHT_LINE' OR TotalUnits IS NOT NULL)
    THROW 50074, N'V074 rollback refused: equipment depreciated by another method than straight-line (eqp.Equipment.DepreciationMethod).', 1;
GO
IF OBJECT_ID(N'gl.CK_gl_Setting_InventoryMethod', N'C') IS NOT NULL ALTER TABLE gl.Setting DROP CONSTRAINT CK_gl_Setting_InventoryMethod;
IF OBJECT_ID(N'gl.CK_gl_Setting_FiscalYearStartMonth', N'C') IS NOT NULL ALTER TABLE gl.Setting DROP CONSTRAINT CK_gl_Setting_FiscalYearStartMonth;
IF OBJECT_ID(N'gl.DF_gl_Setting_InventoryMethod', N'D') IS NOT NULL ALTER TABLE gl.Setting DROP CONSTRAINT DF_gl_Setting_InventoryMethod;
IF OBJECT_ID(N'gl.DF_gl_Setting_FiscalYearStartMonth', N'D') IS NOT NULL ALTER TABLE gl.Setting DROP CONSTRAINT DF_gl_Setting_FiscalYearStartMonth;
IF COL_LENGTH(N'gl.Setting', N'InventoryMethod') IS NOT NULL ALTER TABLE gl.Setting DROP COLUMN InventoryMethod, FiscalYearStartMonth;
IF OBJECT_ID(N'eqp.CK_eqp_Equipment_DepreciationMethod', N'C') IS NOT NULL ALTER TABLE eqp.Equipment DROP CONSTRAINT CK_eqp_Equipment_DepreciationMethod;
IF OBJECT_ID(N'eqp.DF_eqp_Equipment_DepreciationMethod', N'D') IS NOT NULL ALTER TABLE eqp.Equipment DROP CONSTRAINT DF_eqp_Equipment_DepreciationMethod;
IF COL_LENGTH(N'eqp.Equipment', N'DepreciationMethod') IS NOT NULL ALTER TABLE eqp.Equipment DROP COLUMN DepreciationMethod, TotalUnits;
GO

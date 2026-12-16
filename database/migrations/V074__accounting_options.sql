-- V074 Accounting options (group E items 18, 19, 20).
--   gl.Setting.InventoryMethod: PERPETUAL (kê khai thường xuyên – default, unchanged behaviour) or PERIODIC (kiểm kê định kỳ: the closing moves
--     621/622/623/627 to 631 and 631 to cost of sales / closing work in progress).
--   gl.Setting.FiscalYearStartMonth: first month of the fiscal year (1 = calendar year – default, unchanged behaviour).
--   eqp.Equipment.DepreciationMethod: STRAIGHT_LINE (default, unchanged), DECLINING (số dư giảm dần có điều chỉnh) or UNITS (theo sản lượng: machine
--     hours of the usage log against TotalUnits).
-- Existing rows get the defaults: no figure changes. No data is written.
-- Rollback: database/rollback/V074__accounting_options.down.sql (refused while a non-default option is in use).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'gl.Setting', N'InventoryMethod') IS NULL
    ALTER TABLE gl.Setting ADD InventoryMethod nvarchar(10) NOT NULL CONSTRAINT DF_gl_Setting_InventoryMethod DEFAULT (N'PERPETUAL');
IF COL_LENGTH(N'gl.Setting', N'FiscalYearStartMonth') IS NULL
    ALTER TABLE gl.Setting ADD FiscalYearStartMonth tinyint NOT NULL CONSTRAINT DF_gl_Setting_FiscalYearStartMonth DEFAULT (1);
IF COL_LENGTH(N'eqp.Equipment', N'DepreciationMethod') IS NULL
    ALTER TABLE eqp.Equipment ADD DepreciationMethod nvarchar(20) NOT NULL CONSTRAINT DF_eqp_Equipment_DepreciationMethod DEFAULT (N'STRAIGHT_LINE');
IF COL_LENGTH(N'eqp.Equipment', N'TotalUnits') IS NULL
    ALTER TABLE eqp.Equipment ADD TotalUnits decimal(18,2) NULL;
GO
IF OBJECT_ID(N'gl.CK_gl_Setting_InventoryMethod', N'C') IS NULL
    ALTER TABLE gl.Setting ADD CONSTRAINT CK_gl_Setting_InventoryMethod CHECK (InventoryMethod IN (N'PERPETUAL', N'PERIODIC'));
IF OBJECT_ID(N'gl.CK_gl_Setting_FiscalYearStartMonth', N'C') IS NULL
    ALTER TABLE gl.Setting ADD CONSTRAINT CK_gl_Setting_FiscalYearStartMonth CHECK (FiscalYearStartMonth BETWEEN 1 AND 12);
IF OBJECT_ID(N'eqp.CK_eqp_Equipment_DepreciationMethod', N'C') IS NULL
    ALTER TABLE eqp.Equipment ADD CONSTRAINT CK_eqp_Equipment_DepreciationMethod
        CHECK (DepreciationMethod IN (N'STRAIGHT_LINE', N'DECLINING', N'UNITS') AND (TotalUnits IS NULL OR TotalUnits > 0)
               AND (DepreciationMethod <> N'UNITS' OR TotalUnits IS NOT NULL));
GO

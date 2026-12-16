-- Rollback V061: drops the CBS attributes of est.CostCode (index, CHECKs, defaults, FK, columns).
-- Data kept: every cost code (code, name, parent, element, active) and every document using it. Data lost: description, direct / indirect,
-- fixed / variable, default unit, allocation rule, time-related flag and display order. Codes added by "load the default CBS" stay (they are
-- ordinary codes). Back up first; run as the migration login; delete the V061 row from dbo.SchemaVersion; redeploy the application version before V061.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_CostCode_DefaultUomId' AND object_id = OBJECT_ID(N'est.CostCode'))
    DROP INDEX IX_est_CostCode_DefaultUomId ON est.CostCode;
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_est_CostCode_CostBehavior') ALTER TABLE est.CostCode DROP CONSTRAINT CK_est_CostCode_CostBehavior;
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_est_CostCode_Variability') ALTER TABLE est.CostCode DROP CONSTRAINT CK_est_CostCode_Variability;
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_est_CostCode_AllocationRule') ALTER TABLE est.CostCode DROP CONSTRAINT CK_est_CostCode_AllocationRule;
IF EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_est_CostCode_DefaultUomId') ALTER TABLE est.CostCode DROP CONSTRAINT FK_est_CostCode_DefaultUomId;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_est_CostCode_CostBehavior') ALTER TABLE est.CostCode DROP CONSTRAINT DF_est_CostCode_CostBehavior;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_est_CostCode_Variability') ALTER TABLE est.CostCode DROP CONSTRAINT DF_est_CostCode_Variability;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_est_CostCode_AllocationRule') ALTER TABLE est.CostCode DROP CONSTRAINT DF_est_CostCode_AllocationRule;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_est_CostCode_IsTimeRelated') ALTER TABLE est.CostCode DROP CONSTRAINT DF_est_CostCode_IsTimeRelated;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_est_CostCode_SortOrder') ALTER TABLE est.CostCode DROP CONSTRAINT DF_est_CostCode_SortOrder;
GO
IF COL_LENGTH(N'est.CostCode', N'Description') IS NOT NULL ALTER TABLE est.CostCode DROP COLUMN Description;
IF COL_LENGTH(N'est.CostCode', N'CostBehavior') IS NOT NULL ALTER TABLE est.CostCode DROP COLUMN CostBehavior;
IF COL_LENGTH(N'est.CostCode', N'Variability') IS NOT NULL ALTER TABLE est.CostCode DROP COLUMN Variability;
IF COL_LENGTH(N'est.CostCode', N'DefaultUomId') IS NOT NULL ALTER TABLE est.CostCode DROP COLUMN DefaultUomId;
IF COL_LENGTH(N'est.CostCode', N'AllocationRule') IS NOT NULL ALTER TABLE est.CostCode DROP COLUMN AllocationRule;
IF COL_LENGTH(N'est.CostCode', N'IsTimeRelated') IS NOT NULL ALTER TABLE est.CostCode DROP COLUMN IsTimeRelated;
IF COL_LENGTH(N'est.CostCode', N'SortOrder') IS NOT NULL ALTER TABLE est.CostCode DROP COLUMN SortOrder;
GO

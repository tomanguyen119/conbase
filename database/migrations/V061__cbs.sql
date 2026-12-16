-- V061 Cost Breakdown Structure (CBS): est.CostCode, shared by every company of the tenant, gains the attributes cost control needs.
--   Description; CostBehavior DIRECT / INDIRECT (charged to work items or spread); Variability FIXED / VARIABLE; DefaultUomId (mat.Uom);
--   AllocationRule NONE / VALUE / RATIO / QUANTITY / TIME / FACTOR (default way an amount of this code is spread – used from V062);
--   IsTimeRelated (cost grows with the duration of the works: site management, safety, utilities… – used by the delay scenario); SortOrder.
-- Existing codes keep their values: DIRECT, VARIABLE, NONE, not time-related, SortOrder 0 (no other data change). The default CBS tree is never
-- inserted by the migration: a user loads it on demand (only missing codes are added).
-- Rollback: database/rollback/V061__cbs.down.sql.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'est.CostCode', N'Description') IS NULL
    ALTER TABLE est.CostCode ADD Description nvarchar(1000) NULL;
IF COL_LENGTH(N'est.CostCode', N'CostBehavior') IS NULL
    ALTER TABLE est.CostCode ADD CostBehavior nvarchar(20) NOT NULL CONSTRAINT DF_est_CostCode_CostBehavior DEFAULT (N'DIRECT');
IF COL_LENGTH(N'est.CostCode', N'Variability') IS NULL
    ALTER TABLE est.CostCode ADD Variability nvarchar(20) NOT NULL CONSTRAINT DF_est_CostCode_Variability DEFAULT (N'VARIABLE');
IF COL_LENGTH(N'est.CostCode', N'DefaultUomId') IS NULL
    ALTER TABLE est.CostCode ADD DefaultUomId bigint NULL CONSTRAINT FK_est_CostCode_DefaultUomId FOREIGN KEY REFERENCES mat.Uom (Id);
IF COL_LENGTH(N'est.CostCode', N'AllocationRule') IS NULL
    ALTER TABLE est.CostCode ADD AllocationRule nvarchar(20) NOT NULL CONSTRAINT DF_est_CostCode_AllocationRule DEFAULT (N'NONE');
IF COL_LENGTH(N'est.CostCode', N'IsTimeRelated') IS NULL
    ALTER TABLE est.CostCode ADD IsTimeRelated bit NOT NULL CONSTRAINT DF_est_CostCode_IsTimeRelated DEFAULT (0);
IF COL_LENGTH(N'est.CostCode', N'SortOrder') IS NULL
    ALTER TABLE est.CostCode ADD SortOrder int NOT NULL CONSTRAINT DF_est_CostCode_SortOrder DEFAULT (0);
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_est_CostCode_CostBehavior')
    ALTER TABLE est.CostCode ADD CONSTRAINT CK_est_CostCode_CostBehavior CHECK (CostBehavior IN (N'DIRECT', N'INDIRECT'));
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_est_CostCode_Variability')
    ALTER TABLE est.CostCode ADD CONSTRAINT CK_est_CostCode_Variability CHECK (Variability IN (N'FIXED', N'VARIABLE'));
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_est_CostCode_AllocationRule')
    ALTER TABLE est.CostCode ADD CONSTRAINT CK_est_CostCode_AllocationRule CHECK (AllocationRule IN (N'NONE', N'VALUE', N'RATIO', N'QUANTITY', N'TIME', N'FACTOR'));
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_CostCode_DefaultUomId' AND object_id = OBJECT_ID(N'est.CostCode'))
    CREATE NONCLUSTERED INDEX IX_est_CostCode_DefaultUomId ON est.CostCode (DefaultUomId) WHERE DefaultUomId IS NOT NULL;
GO

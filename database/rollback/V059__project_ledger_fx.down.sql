-- Rollback V059: drops fin.ProjectLedger.FxCurrencyId / FxAmount / FxRate.
-- Data kept: every ledger row and its VND Amount (cost and revenue figures stay converted). Data lost: the original-currency amount and rate of
-- converted rows, so the application before V059 would compare purchase orders / contracts with the VND amounts and show them as not reconciled
-- for foreign-currency documents. Back up first; run as the migration login; delete the V059 row from dbo.SchemaVersion; redeploy the application
-- version before V059.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_ProjectLedger_FxCurrencyId' AND object_id = OBJECT_ID(N'fin.ProjectLedger'))
    DROP INDEX IX_fin_ProjectLedger_FxCurrencyId ON fin.ProjectLedger;
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_fin_ProjectLedger_Fx')
    ALTER TABLE fin.ProjectLedger DROP CONSTRAINT CK_fin_ProjectLedger_Fx;
IF EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_fin_ProjectLedger_FxCurrencyId')
    ALTER TABLE fin.ProjectLedger DROP CONSTRAINT FK_fin_ProjectLedger_FxCurrencyId;
GO
IF COL_LENGTH(N'fin.ProjectLedger', N'FxCurrencyId') IS NOT NULL ALTER TABLE fin.ProjectLedger DROP COLUMN FxCurrencyId;
IF COL_LENGTH(N'fin.ProjectLedger', N'FxAmount') IS NOT NULL ALTER TABLE fin.ProjectLedger DROP COLUMN FxAmount;
IF COL_LENGTH(N'fin.ProjectLedger', N'FxRate') IS NOT NULL ALTER TABLE fin.ProjectLedger DROP COLUMN FxRate;
GO

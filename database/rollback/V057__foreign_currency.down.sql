-- Rollback V057: drops gl.ExchangeRate, gl.JournalLine.CurrencyId / FxAmount and gl.Closing.FxDiffAmount.
-- Data loss: the exchange rates entered and the original-currency amounts kept on journal lines. The VND amounts of every journal entry stay
-- (entries posted from foreign-currency documents remain, converted); only the foreign-currency memo is lost, so a later revaluation cannot be
-- recomputed by the older version (it reports foreign documents as FX_NOT_SUPPORTED again for documents not yet posted).
-- Back up first; run as the migration login; delete the V057 row from dbo.SchemaVersion; redeploy the application version before V057.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_JournalLine_CurrencyId' AND object_id = OBJECT_ID(N'gl.JournalLine'))
    DROP INDEX IX_gl_JournalLine_CurrencyId ON gl.JournalLine;
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_gl_JournalLine_Fx')
    ALTER TABLE gl.JournalLine DROP CONSTRAINT CK_gl_JournalLine_Fx;
IF EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_gl_JournalLine_CurrencyId')
    ALTER TABLE gl.JournalLine DROP CONSTRAINT FK_gl_JournalLine_CurrencyId;
GO
IF COL_LENGTH(N'gl.JournalLine', N'CurrencyId') IS NOT NULL ALTER TABLE gl.JournalLine DROP COLUMN CurrencyId;
IF COL_LENGTH(N'gl.JournalLine', N'FxAmount') IS NOT NULL ALTER TABLE gl.JournalLine DROP COLUMN FxAmount;
GO
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_gl_Closing_FxDiffAmount')
    ALTER TABLE gl.Closing DROP CONSTRAINT DF_gl_Closing_FxDiffAmount;
GO
IF COL_LENGTH(N'gl.Closing', N'FxDiffAmount') IS NOT NULL ALTER TABLE gl.Closing DROP COLUMN FxDiffAmount;
GO
IF OBJECT_ID(N'gl.ExchangeRate', N'U') IS NOT NULL DROP TABLE gl.ExchangeRate;
GO

-- V059 Project cost ledger in VND for foreign-currency documents.
-- fin.ProjectLedger.FxCurrencyId / FxAmount / FxRate: when the source document (purchase order, contract, variation, settlement, acceptance,
-- supplier / sales invoice, payment, receipt, other voucher) is in a currency other than the company's bookkeeping currency and the project is kept
-- in that bookkeeping currency, the posting is converted at the company's rate of the posting date (gl.ExchangeRate, latest within 31 days):
-- Amount = VND, FxAmount = the document amount, FxRate = the rate used. A reversal copies them negated. All three NULL otherwise and on every
-- existing row (no existing data is changed: entries posted before V059 from foreign documents keep their original-currency amount).
-- Rollback: database/rollback/V059__project_ledger_fx.down.sql.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'fin.ProjectLedger', N'FxCurrencyId') IS NULL
    ALTER TABLE fin.ProjectLedger ADD FxCurrencyId bigint NULL CONSTRAINT FK_fin_ProjectLedger_FxCurrencyId FOREIGN KEY REFERENCES core.Currency (Id);
IF COL_LENGTH(N'fin.ProjectLedger', N'FxAmount') IS NULL
    ALTER TABLE fin.ProjectLedger ADD FxAmount decimal(19,4) NULL;
IF COL_LENGTH(N'fin.ProjectLedger', N'FxRate') IS NULL
    ALTER TABLE fin.ProjectLedger ADD FxRate decimal(19,6) NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_fin_ProjectLedger_Fx')
    ALTER TABLE fin.ProjectLedger ADD CONSTRAINT CK_fin_ProjectLedger_Fx CHECK (
        (FxCurrencyId IS NULL AND FxAmount IS NULL AND FxRate IS NULL) OR (FxCurrencyId IS NOT NULL AND FxAmount IS NOT NULL AND FxRate > 0));
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_ProjectLedger_FxCurrencyId' AND object_id = OBJECT_ID(N'fin.ProjectLedger'))
    CREATE NONCLUSTERED INDEX IX_fin_ProjectLedger_FxCurrencyId ON fin.ProjectLedger (FxCurrencyId) WHERE FxCurrencyId IS NOT NULL;
GO

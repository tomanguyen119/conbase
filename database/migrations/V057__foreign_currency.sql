-- V057 Foreign-currency accounting (kế toán ngoại tệ).
-- 1. gl.ExchangeRate: the company's exchange rate per currency and date (VND per 1 unit), entered by the accountant (tỷ giá giao dịch thực tế /
--    tỷ giá mua chuyển khoản của ngân hàng giao dịch). Automatic posting converts a foreign-currency document at the latest rate on or before its
--    date (at most 31 days old); the period-end closing revalues foreign-currency monetary balances at the rate of the closing date.
-- 2. gl.JournalLine.CurrencyId / FxAmount: the original-currency amount (signed: debit > 0, credit < 0) of a line on a monetary account (cash and
--    bank in foreign currency, receivables, payables, loans, deposits) – the ledger keeps both, so the revaluation knows the foreign balance.
--    Both NULL on every existing line (all posted in VND) and on VND documents.
-- 3. gl.Closing.FxDiffAmount: net exchange difference posted by the closing (gain > 0, loss < 0). Existing rows: 0.
-- No existing data is changed except adding the nullable / defaulted columns.
-- Rollback: database/rollback/V057__foreign_currency.down.sql.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'gl.ExchangeRate', N'U') IS NULL
CREATE TABLE gl.ExchangeRate (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_gl_ExchangeRate PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_gl_ExchangeRate_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_gl_ExchangeRate_CompanyId FOREIGN KEY REFERENCES core.Company (Id),
    CurrencyId bigint NOT NULL CONSTRAINT FK_gl_ExchangeRate_CurrencyId FOREIGN KEY REFERENCES core.Currency (Id),
    RateDate date NOT NULL,
    Rate decimal(19,6) NOT NULL,
    Note nvarchar(300) NULL,
    UpdatedAt datetime2(3) NOT NULL CONSTRAINT DF_gl_ExchangeRate_UpdatedAt DEFAULT (sysutcdatetime()),
    UpdatedBy bigint NULL CONSTRAINT FK_gl_ExchangeRate_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    CONSTRAINT CK_gl_ExchangeRate_Rate CHECK (Rate > 0 AND Rate < 10000000),
    CONSTRAINT CK_gl_ExchangeRate_Date CHECK (YEAR(RateDate) BETWEEN 2000 AND 2200)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_gl_ExchangeRate_Day' AND object_id = OBJECT_ID(N'gl.ExchangeRate'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_gl_ExchangeRate_Day ON gl.ExchangeRate (CompanyId, CurrencyId, RateDate) INCLUDE (Rate);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_ExchangeRate_CurrencyId' AND object_id = OBJECT_ID(N'gl.ExchangeRate'))
    CREATE NONCLUSTERED INDEX IX_gl_ExchangeRate_CurrencyId ON gl.ExchangeRate (CurrencyId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_ExchangeRate_TenantId' AND object_id = OBJECT_ID(N'gl.ExchangeRate'))
    CREATE NONCLUSTERED INDEX IX_gl_ExchangeRate_TenantId ON gl.ExchangeRate (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_ExchangeRate_UpdatedBy' AND object_id = OBJECT_ID(N'gl.ExchangeRate'))
    CREATE NONCLUSTERED INDEX IX_gl_ExchangeRate_UpdatedBy ON gl.ExchangeRate (UpdatedBy) WHERE UpdatedBy IS NOT NULL;
GO
IF COL_LENGTH(N'gl.JournalLine', N'CurrencyId') IS NULL
    ALTER TABLE gl.JournalLine ADD CurrencyId bigint NULL CONSTRAINT FK_gl_JournalLine_CurrencyId FOREIGN KEY REFERENCES core.Currency (Id);
IF COL_LENGTH(N'gl.JournalLine', N'FxAmount') IS NULL
    ALTER TABLE gl.JournalLine ADD FxAmount decimal(19,4) NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_gl_JournalLine_Fx')
    ALTER TABLE gl.JournalLine ADD CONSTRAINT CK_gl_JournalLine_Fx CHECK ((CurrencyId IS NULL AND FxAmount IS NULL) OR (CurrencyId IS NOT NULL AND FxAmount IS NOT NULL));
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_JournalLine_CurrencyId' AND object_id = OBJECT_ID(N'gl.JournalLine'))
    CREATE NONCLUSTERED INDEX IX_gl_JournalLine_CurrencyId ON gl.JournalLine (CurrencyId) INCLUDE (EntryId, AccountId, PartnerId, BankAccountId, Debit, Credit, FxAmount)
        WHERE CurrencyId IS NOT NULL;
GO
IF COL_LENGTH(N'gl.Closing', N'FxDiffAmount') IS NULL
    ALTER TABLE gl.Closing ADD FxDiffAmount decimal(19,4) NOT NULL CONSTRAINT DF_gl_Closing_FxDiffAmount DEFAULT (0);
GO

-- Other receipt / payment vouchers (phiếu thu / chi khác): money in or out of a company bank account or cash fund that settles no receivable and no
-- payable – bank fees, deposit interest, loans and loan repayments, capital contributions, taxes, deposits, and transfers between the company's own
-- accounts (e.g. cash withdrawn from the bank into the cash fund).
--   * pay.CashVoucher: one voucher with its own number (PTK-… in, PCK-… out), category, account, date, amount, payer / payee, reference and
--     description. It is posted when created – one bank transaction (a transfer: OUT on the source account and IN on the target account) – and a
--     mistake is corrected by cancelling it with a reason (its transactions are voided); it is never deleted and its number is never reused.
--   * pay.BankTransaction gains CashVoucherId: the transaction(s) of the voucher.
-- Project costs keep going through expense requests / payables; these vouchers post nothing to the project ledger.
-- Only a new table, a new nullable column, constraints and indexes: no existing row is modified.
-- Rollback: database/rollback/V042__cash_voucher.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'pay.CashVoucher', N'U') IS NULL
CREATE TABLE pay.CashVoucher (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_pay_CashVoucher PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL,
    CompanyId bigint NOT NULL,
    VoucherNo nvarchar(50) NOT NULL,
    Direction nvarchar(3) NOT NULL,
    Category nvarchar(30) NOT NULL,
    BankAccountId bigint NOT NULL,
    TargetAccountId bigint NULL,
    VoucherDate date NOT NULL,
    Amount decimal(19,4) NOT NULL,
    PartnerId bigint NULL,
    PersonName nvarchar(255) NULL,
    Reference nvarchar(100) NULL,
    Description nvarchar(1000) NOT NULL,
    OriginalDocs nvarchar(255) NULL,
    Status nvarchar(30) NOT NULL CONSTRAINT DF_pay_CashVoucher_Status DEFAULT (N'POSTED'),
    CancelReason nvarchar(1000) NULL,
    CancelledAt datetime2(3) NULL,
    CancelledBy bigint NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_pay_CashVoucher_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL,
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL,
    IsDeleted bit NOT NULL CONSTRAINT DF_pay_CashVoucher_IsDeleted DEFAULT (0),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_pay_CashVoucher_Direction CHECK (Direction IN (N'IN', N'OUT')),
    CONSTRAINT CK_pay_CashVoucher_Status CHECK (Status IN (N'POSTED', N'CANCELLED')),
    CONSTRAINT CK_pay_CashVoucher_Amount CHECK (Amount > 0),
    CONSTRAINT CK_pay_CashVoucher_Cancel CHECK (Status <> N'CANCELLED' OR (CancelReason IS NOT NULL AND CancelledAt IS NOT NULL)),
    CONSTRAINT CK_pay_CashVoucher_Transfer CHECK ((Category = N'TRANSFER' AND Direction = N'OUT' AND TargetAccountId IS NOT NULL AND TargetAccountId <> BankAccountId)
                                                  OR (Category <> N'TRANSFER' AND TargetAccountId IS NULL)),
    CONSTRAINT FK_pay_CashVoucher_TenantId FOREIGN KEY (TenantId) REFERENCES core.Tenant (Id),
    CONSTRAINT FK_pay_CashVoucher_CompanyId FOREIGN KEY (CompanyId) REFERENCES core.Company (Id),
    CONSTRAINT FK_pay_CashVoucher_BankAccountId FOREIGN KEY (BankAccountId) REFERENCES pay.BankAccount (Id),
    CONSTRAINT FK_pay_CashVoucher_TargetAccountId FOREIGN KEY (TargetAccountId) REFERENCES pay.BankAccount (Id),
    CONSTRAINT FK_pay_CashVoucher_PartnerId FOREIGN KEY (PartnerId) REFERENCES core.Partner (Id),
    CONSTRAINT FK_pay_CashVoucher_CancelledBy FOREIGN KEY (CancelledBy) REFERENCES core.AppUser (Id),
    CONSTRAINT FK_pay_CashVoucher_CreatedBy FOREIGN KEY (CreatedBy) REFERENCES core.AppUser (Id),
    CONSTRAINT FK_pay_CashVoucher_UpdatedBy FOREIGN KEY (UpdatedBy) REFERENCES core.AppUser (Id)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_pay_CashVoucher_No' AND object_id = OBJECT_ID(N'pay.CashVoucher'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_pay_CashVoucher_No ON pay.CashVoucher (CompanyId, VoucherNo);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_CashVoucher_List' AND object_id = OBJECT_ID(N'pay.CashVoucher'))
    CREATE NONCLUSTERED INDEX IX_pay_CashVoucher_List ON pay.CashVoucher (TenantId, CompanyId, VoucherDate) INCLUDE (Direction, Category, Status, Amount)
    WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_CashVoucher_BankAccountId' AND object_id = OBJECT_ID(N'pay.CashVoucher'))
    CREATE NONCLUSTERED INDEX IX_pay_CashVoucher_BankAccountId ON pay.CashVoucher (BankAccountId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_CashVoucher_TargetAccountId' AND object_id = OBJECT_ID(N'pay.CashVoucher'))
    CREATE NONCLUSTERED INDEX IX_pay_CashVoucher_TargetAccountId ON pay.CashVoucher (TargetAccountId) WHERE TargetAccountId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_CashVoucher_PartnerId' AND object_id = OBJECT_ID(N'pay.CashVoucher'))
    CREATE NONCLUSTERED INDEX IX_pay_CashVoucher_PartnerId ON pay.CashVoucher (PartnerId) WHERE PartnerId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_CashVoucher_CancelledBy' AND object_id = OBJECT_ID(N'pay.CashVoucher'))
    CREATE NONCLUSTERED INDEX IX_pay_CashVoucher_CancelledBy ON pay.CashVoucher (CancelledBy) WHERE CancelledBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_CashVoucher_CreatedBy' AND object_id = OBJECT_ID(N'pay.CashVoucher'))
    CREATE NONCLUSTERED INDEX IX_pay_CashVoucher_CreatedBy ON pay.CashVoucher (CreatedBy) WHERE CreatedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_CashVoucher_UpdatedBy' AND object_id = OBJECT_ID(N'pay.CashVoucher'))
    CREATE NONCLUSTERED INDEX IX_pay_CashVoucher_UpdatedBy ON pay.CashVoucher (UpdatedBy) WHERE UpdatedBy IS NOT NULL;
GO
IF COL_LENGTH(N'pay.BankTransaction', N'CashVoucherId') IS NULL
    ALTER TABLE pay.BankTransaction ADD CashVoucherId bigint NULL;
GO
IF OBJECT_ID(N'pay.FK_pay_BankTransaction_CashVoucherId', N'F') IS NULL
    ALTER TABLE pay.BankTransaction ADD CONSTRAINT FK_pay_BankTransaction_CashVoucherId FOREIGN KEY (CashVoucherId) REFERENCES pay.CashVoucher (Id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_BankTransaction_CashVoucherId' AND object_id = OBJECT_ID(N'pay.BankTransaction'))
    CREATE NONCLUSTERED INDEX IX_pay_BankTransaction_CashVoucherId ON pay.BankTransaction (CashVoucherId) WHERE CashVoucherId IS NOT NULL;
GO

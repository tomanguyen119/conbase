-- Receipt vouchers – "phiếu thu": one document per amount of money a customer / investor paid into one of our bank accounts.
--   * pay.ReceiptVoucher: the receipt (partner, bank account, date, bank reference, amount). It is recorded from the bank statement, so it is posted
--     when created; a mistake is corrected by cancelling it with a reason (never deleted, the number is never reused).
--   * pay.ReceiptAllocation: how the money settles the partner's receivables (one or more lines; the lines add up to the voucher amount).
--   * pay.BankTransaction gains ReceiptVoucherId: the single IN transaction of the voucher on the bank account. Transactions recorded before this
--     version keep ReceivableId (one receivable each); a transaction never carries both.
-- Revenue SETTLED postings use SourceType RECEIPT_VOUCHER (one line per allocation); cancelling the voucher voids its bank transaction, gives the
-- received amounts back to the receivables and reverses the postings.
-- Only new tables, a new nullable column, constraints and indexes: no existing row is modified.
-- Rollback: database/rollback/V039__receipt_voucher.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'pay.ReceiptVoucher', N'U') IS NULL
CREATE TABLE pay.ReceiptVoucher (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_pay_ReceiptVoucher PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL,
    CompanyId bigint NOT NULL,
    VoucherNo nvarchar(50) NOT NULL,
    PartnerId bigint NOT NULL,
    BankAccountId bigint NOT NULL,
    ReceiptDate date NOT NULL,
    Amount decimal(19,4) NOT NULL,
    BankReference nvarchar(100) NOT NULL,
    Description nvarchar(1000) NULL,
    Status nvarchar(30) NOT NULL CONSTRAINT DF_pay_ReceiptVoucher_Status DEFAULT (N'POSTED'),
    CancelReason nvarchar(1000) NULL,
    CancelledAt datetime2(3) NULL,
    CancelledBy bigint NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_pay_ReceiptVoucher_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL,
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL,
    IsDeleted bit NOT NULL CONSTRAINT DF_pay_ReceiptVoucher_IsDeleted DEFAULT (0),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_pay_ReceiptVoucher_Status CHECK (Status IN (N'POSTED', N'CANCELLED')),
    CONSTRAINT CK_pay_ReceiptVoucher_Amount CHECK (Amount > 0),
    CONSTRAINT CK_pay_ReceiptVoucher_Cancel CHECK (Status <> N'CANCELLED' OR (CancelReason IS NOT NULL AND CancelledAt IS NOT NULL)),
    CONSTRAINT FK_pay_ReceiptVoucher_TenantId FOREIGN KEY (TenantId) REFERENCES core.Tenant (Id),
    CONSTRAINT FK_pay_ReceiptVoucher_CompanyId FOREIGN KEY (CompanyId) REFERENCES core.Company (Id),
    CONSTRAINT FK_pay_ReceiptVoucher_PartnerId FOREIGN KEY (PartnerId) REFERENCES core.Partner (Id),
    CONSTRAINT FK_pay_ReceiptVoucher_BankAccountId FOREIGN KEY (BankAccountId) REFERENCES pay.BankAccount (Id),
    CONSTRAINT FK_pay_ReceiptVoucher_CancelledBy FOREIGN KEY (CancelledBy) REFERENCES core.AppUser (Id),
    CONSTRAINT FK_pay_ReceiptVoucher_CreatedBy FOREIGN KEY (CreatedBy) REFERENCES core.AppUser (Id),
    CONSTRAINT FK_pay_ReceiptVoucher_UpdatedBy FOREIGN KEY (UpdatedBy) REFERENCES core.AppUser (Id)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_pay_ReceiptVoucher_No' AND object_id = OBJECT_ID(N'pay.ReceiptVoucher'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_pay_ReceiptVoucher_No ON pay.ReceiptVoucher (CompanyId, VoucherNo);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_ReceiptVoucher_List' AND object_id = OBJECT_ID(N'pay.ReceiptVoucher'))
    CREATE NONCLUSTERED INDEX IX_pay_ReceiptVoucher_List ON pay.ReceiptVoucher (TenantId, CompanyId, ReceiptDate) INCLUDE (Status, PartnerId, Amount)
    WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_ReceiptVoucher_PartnerId' AND object_id = OBJECT_ID(N'pay.ReceiptVoucher'))
    CREATE NONCLUSTERED INDEX IX_pay_ReceiptVoucher_PartnerId ON pay.ReceiptVoucher (PartnerId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_ReceiptVoucher_BankAccountId' AND object_id = OBJECT_ID(N'pay.ReceiptVoucher'))
    CREATE NONCLUSTERED INDEX IX_pay_ReceiptVoucher_BankAccountId ON pay.ReceiptVoucher (BankAccountId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_ReceiptVoucher_CancelledBy' AND object_id = OBJECT_ID(N'pay.ReceiptVoucher'))
    CREATE NONCLUSTERED INDEX IX_pay_ReceiptVoucher_CancelledBy ON pay.ReceiptVoucher (CancelledBy) WHERE CancelledBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_ReceiptVoucher_CreatedBy' AND object_id = OBJECT_ID(N'pay.ReceiptVoucher'))
    CREATE NONCLUSTERED INDEX IX_pay_ReceiptVoucher_CreatedBy ON pay.ReceiptVoucher (CreatedBy) WHERE CreatedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_ReceiptVoucher_UpdatedBy' AND object_id = OBJECT_ID(N'pay.ReceiptVoucher'))
    CREATE NONCLUSTERED INDEX IX_pay_ReceiptVoucher_UpdatedBy ON pay.ReceiptVoucher (UpdatedBy) WHERE UpdatedBy IS NOT NULL;
GO
IF OBJECT_ID(N'pay.ReceiptAllocation', N'U') IS NULL
CREATE TABLE pay.ReceiptAllocation (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_pay_ReceiptAllocation PRIMARY KEY CLUSTERED,
    VoucherId bigint NOT NULL,
    ReceivableId bigint NOT NULL,
    Amount decimal(19,4) NOT NULL,
    CONSTRAINT CK_pay_ReceiptAllocation_Amount CHECK (Amount > 0),
    CONSTRAINT FK_pay_ReceiptAllocation_VoucherId FOREIGN KEY (VoucherId) REFERENCES pay.ReceiptVoucher (Id),
    CONSTRAINT FK_pay_ReceiptAllocation_ReceivableId FOREIGN KEY (ReceivableId) REFERENCES fin.Receivable (Id)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_pay_ReceiptAllocation_1' AND object_id = OBJECT_ID(N'pay.ReceiptAllocation'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_pay_ReceiptAllocation_1 ON pay.ReceiptAllocation (VoucherId, ReceivableId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_ReceiptAllocation_ReceivableId' AND object_id = OBJECT_ID(N'pay.ReceiptAllocation'))
    CREATE NONCLUSTERED INDEX IX_pay_ReceiptAllocation_ReceivableId ON pay.ReceiptAllocation (ReceivableId) INCLUDE (VoucherId, Amount);
GO
IF COL_LENGTH(N'pay.BankTransaction', N'ReceiptVoucherId') IS NULL
    ALTER TABLE pay.BankTransaction ADD ReceiptVoucherId bigint NULL;
GO
IF OBJECT_ID(N'pay.FK_pay_BankTransaction_ReceiptVoucherId', N'F') IS NULL
    ALTER TABLE pay.BankTransaction ADD CONSTRAINT FK_pay_BankTransaction_ReceiptVoucherId FOREIGN KEY (ReceiptVoucherId) REFERENCES pay.ReceiptVoucher (Id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_pay_BankTransaction_ReceiptVoucherId' AND object_id = OBJECT_ID(N'pay.BankTransaction'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_pay_BankTransaction_ReceiptVoucherId ON pay.BankTransaction (ReceiptVoucherId) WHERE ReceiptVoucherId IS NOT NULL;
IF OBJECT_ID(N'pay.CK_pay_BankTransaction_OneSource', N'C') IS NULL
    ALTER TABLE pay.BankTransaction ADD CONSTRAINT CK_pay_BankTransaction_OneSource CHECK (ReceivableId IS NULL OR ReceiptVoucherId IS NULL);
GO

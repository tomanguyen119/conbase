-- Receipt vouchers, part 2, and cash funds.
--   * pay.ReceiptVoucher.PartnerId becomes nullable: money that arrived from a payer not yet identified is recorded at once (bank balance right) and
--     assigned to a customer later. The service requires a partner as soon as the voucher settles a receivable.
--   * A voucher's amount may now exceed what it settles: the rest is "unallocated" (customer paid more, or before the receivable exists). It is
--     allocated later (pay.ReceiptAllocation.AllocatedAt / AllocatedBy record when; NULL = allocated when the voucher was created) or paid back.
--   * pay.ReceiptRefund: money paid back out of a voucher's unallocated part, each with its own OUT bank transaction.
--   * pay.BankAccount.AccountType: BANK (default, every existing account) or CASH (quỹ tiền mặt). Cash funds use the same balance, receipt and payment
--     rules; a cash receipt needs no bank reference.
-- No existing row changes meaning: existing vouchers keep their partner and are fully allocated, existing accounts are BANK.
-- Rollback: database/rollback/V040__receipt_unallocated_cash.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
-- PartnerId NULL: the column is in two indexes and a foreign key, which must be dropped around ALTER COLUMN and recreated as before.
IF EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID(N'pay.ReceiptVoucher') AND name = N'PartnerId' AND is_nullable = 0)
BEGIN
    IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_ReceiptVoucher_List' AND object_id = OBJECT_ID(N'pay.ReceiptVoucher'))
        DROP INDEX IX_pay_ReceiptVoucher_List ON pay.ReceiptVoucher;
    IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_ReceiptVoucher_PartnerId' AND object_id = OBJECT_ID(N'pay.ReceiptVoucher'))
        DROP INDEX IX_pay_ReceiptVoucher_PartnerId ON pay.ReceiptVoucher;
    IF OBJECT_ID(N'pay.FK_pay_ReceiptVoucher_PartnerId', N'F') IS NOT NULL
        ALTER TABLE pay.ReceiptVoucher DROP CONSTRAINT FK_pay_ReceiptVoucher_PartnerId;
    ALTER TABLE pay.ReceiptVoucher ALTER COLUMN PartnerId bigint NULL;
END
GO
IF OBJECT_ID(N'pay.FK_pay_ReceiptVoucher_PartnerId', N'F') IS NULL
    ALTER TABLE pay.ReceiptVoucher ADD CONSTRAINT FK_pay_ReceiptVoucher_PartnerId FOREIGN KEY (PartnerId) REFERENCES core.Partner (Id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_ReceiptVoucher_PartnerId' AND object_id = OBJECT_ID(N'pay.ReceiptVoucher'))
    CREATE NONCLUSTERED INDEX IX_pay_ReceiptVoucher_PartnerId ON pay.ReceiptVoucher (PartnerId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_ReceiptVoucher_List' AND object_id = OBJECT_ID(N'pay.ReceiptVoucher'))
    CREATE NONCLUSTERED INDEX IX_pay_ReceiptVoucher_List ON pay.ReceiptVoucher (TenantId, CompanyId, ReceiptDate) INCLUDE (Status, PartnerId, Amount)
    WHERE IsDeleted = 0;
GO
IF COL_LENGTH(N'pay.ReceiptAllocation', N'AllocatedAt') IS NULL
    ALTER TABLE pay.ReceiptAllocation ADD AllocatedAt datetime2(3) NULL, AllocatedBy bigint NULL;
GO
IF OBJECT_ID(N'pay.FK_pay_ReceiptAllocation_AllocatedBy', N'F') IS NULL
    ALTER TABLE pay.ReceiptAllocation ADD CONSTRAINT FK_pay_ReceiptAllocation_AllocatedBy FOREIGN KEY (AllocatedBy) REFERENCES core.AppUser (Id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_ReceiptAllocation_AllocatedBy' AND object_id = OBJECT_ID(N'pay.ReceiptAllocation'))
    CREATE NONCLUSTERED INDEX IX_pay_ReceiptAllocation_AllocatedBy ON pay.ReceiptAllocation (AllocatedBy) WHERE AllocatedBy IS NOT NULL;
GO
IF OBJECT_ID(N'pay.ReceiptRefund', N'U') IS NULL
CREATE TABLE pay.ReceiptRefund (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_pay_ReceiptRefund PRIMARY KEY CLUSTERED,
    VoucherId bigint NOT NULL,
    RefundDate date NOT NULL,
    Amount decimal(19,4) NOT NULL,
    BankTransactionId bigint NOT NULL,
    Reference nvarchar(100) NULL,
    Description nvarchar(1000) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_pay_ReceiptRefund_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL,
    CONSTRAINT CK_pay_ReceiptRefund_Amount CHECK (Amount > 0),
    CONSTRAINT FK_pay_ReceiptRefund_VoucherId FOREIGN KEY (VoucherId) REFERENCES pay.ReceiptVoucher (Id),
    CONSTRAINT FK_pay_ReceiptRefund_BankTransactionId FOREIGN KEY (BankTransactionId) REFERENCES pay.BankTransaction (Id),
    CONSTRAINT FK_pay_ReceiptRefund_CreatedBy FOREIGN KEY (CreatedBy) REFERENCES core.AppUser (Id)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_ReceiptRefund_VoucherId' AND object_id = OBJECT_ID(N'pay.ReceiptRefund'))
    CREATE NONCLUSTERED INDEX IX_pay_ReceiptRefund_VoucherId ON pay.ReceiptRefund (VoucherId) INCLUDE (Amount);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_pay_ReceiptRefund_BankTransactionId' AND object_id = OBJECT_ID(N'pay.ReceiptRefund'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_pay_ReceiptRefund_BankTransactionId ON pay.ReceiptRefund (BankTransactionId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_ReceiptRefund_CreatedBy' AND object_id = OBJECT_ID(N'pay.ReceiptRefund'))
    CREATE NONCLUSTERED INDEX IX_pay_ReceiptRefund_CreatedBy ON pay.ReceiptRefund (CreatedBy) WHERE CreatedBy IS NOT NULL;
GO
IF COL_LENGTH(N'pay.BankAccount', N'AccountType') IS NULL
    ALTER TABLE pay.BankAccount ADD AccountType nvarchar(10) NOT NULL CONSTRAINT DF_pay_BankAccount_AccountType DEFAULT (N'BANK');
GO
IF OBJECT_ID(N'pay.CK_pay_BankAccount_AccountType', N'C') IS NULL
    ALTER TABLE pay.BankAccount ADD CONSTRAINT CK_pay_BankAccount_AccountType CHECK (AccountType IN (N'BANK', N'CASH'));
GO

-- Rollback of V040__receipt_unallocated_cash.sql. Back up the database first and run with the migration account (sqlcmd -b, so an error stops it).
-- Refused while a receipt voucher has no partner: assign the customer (Phân bổ) or cancel those vouchers first – rollback never deletes vouchers.
-- What is lost: the refund records (their OUT bank transactions stay, as ordinary manual transactions, so balances do not change), when later
-- allocations were made, and the BANK / CASH type (cash funds become ordinary accounts). Vouchers with unallocated money keep their amount.
-- Deploy the application version before V040 at the same time. Afterwards delete the V040 row from dbo.SchemaVersion.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF EXISTS (SELECT 1 FROM pay.ReceiptVoucher WHERE PartnerId IS NULL)
    THROW 50040, N'Còn phiếu thu chưa xác định khách hàng – gán khách hàng hoặc hủy các phiếu đó trước khi rollback V040.', 1;
GO
IF OBJECT_ID(N'pay.CK_pay_BankAccount_AccountType', N'C') IS NOT NULL
    ALTER TABLE pay.BankAccount DROP CONSTRAINT CK_pay_BankAccount_AccountType;
IF OBJECT_ID(N'pay.DF_pay_BankAccount_AccountType', N'D') IS NOT NULL
    ALTER TABLE pay.BankAccount DROP CONSTRAINT DF_pay_BankAccount_AccountType;
GO
IF COL_LENGTH(N'pay.BankAccount', N'AccountType') IS NOT NULL
    ALTER TABLE pay.BankAccount DROP COLUMN AccountType;
GO
IF OBJECT_ID(N'pay.ReceiptRefund', N'U') IS NOT NULL
    DROP TABLE pay.ReceiptRefund;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_ReceiptAllocation_AllocatedBy' AND object_id = OBJECT_ID(N'pay.ReceiptAllocation'))
    DROP INDEX IX_pay_ReceiptAllocation_AllocatedBy ON pay.ReceiptAllocation;
IF OBJECT_ID(N'pay.FK_pay_ReceiptAllocation_AllocatedBy', N'F') IS NOT NULL
    ALTER TABLE pay.ReceiptAllocation DROP CONSTRAINT FK_pay_ReceiptAllocation_AllocatedBy;
GO
IF COL_LENGTH(N'pay.ReceiptAllocation', N'AllocatedAt') IS NOT NULL
    ALTER TABLE pay.ReceiptAllocation DROP COLUMN AllocatedAt, AllocatedBy;
GO
IF EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID(N'pay.ReceiptVoucher') AND name = N'PartnerId' AND is_nullable = 1)
BEGIN
    DROP INDEX IX_pay_ReceiptVoucher_List ON pay.ReceiptVoucher;
    DROP INDEX IX_pay_ReceiptVoucher_PartnerId ON pay.ReceiptVoucher;
    ALTER TABLE pay.ReceiptVoucher DROP CONSTRAINT FK_pay_ReceiptVoucher_PartnerId;
    ALTER TABLE pay.ReceiptVoucher ALTER COLUMN PartnerId bigint NOT NULL;
    ALTER TABLE pay.ReceiptVoucher ADD CONSTRAINT FK_pay_ReceiptVoucher_PartnerId FOREIGN KEY (PartnerId) REFERENCES core.Partner (Id);
    CREATE NONCLUSTERED INDEX IX_pay_ReceiptVoucher_PartnerId ON pay.ReceiptVoucher (PartnerId);
    CREATE NONCLUSTERED INDEX IX_pay_ReceiptVoucher_List ON pay.ReceiptVoucher (TenantId, CompanyId, ReceiptDate) INCLUDE (Status, PartnerId, Amount)
    WHERE IsDeleted = 0;
END
GO

-- Rollback of V039__receipt_voucher.sql. Back up the database first and run with the migration account.
-- Removes the receipt vouchers and their allocations and the link column on pay.BankTransaction. The bank transactions themselves, the receivables'
-- received amounts and the ledger postings stay as they are. A voucher that settled one receivable keeps its link through ReceivableId; for a voucher
-- split over several receivables only the split is lost.
-- Afterwards delete the V039 row from dbo.SchemaVersion.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'pay.CK_pay_BankTransaction_OneSource', N'C') IS NOT NULL
    ALTER TABLE pay.BankTransaction DROP CONSTRAINT CK_pay_BankTransaction_OneSource;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_pay_BankTransaction_ReceiptVoucherId' AND object_id = OBJECT_ID(N'pay.BankTransaction'))
    DROP INDEX UX_pay_BankTransaction_ReceiptVoucherId ON pay.BankTransaction;
IF OBJECT_ID(N'pay.FK_pay_BankTransaction_ReceiptVoucherId', N'F') IS NOT NULL
    ALTER TABLE pay.BankTransaction DROP CONSTRAINT FK_pay_BankTransaction_ReceiptVoucherId;
GO
-- Keep the pre-V039 link for vouchers that settled a single receivable, so the cash-flow and benchmark figures of the previous version still see them.
IF COL_LENGTH(N'pay.BankTransaction', N'ReceiptVoucherId') IS NOT NULL
    EXEC (N'UPDATE t SET t.ReceivableId = a.ReceivableId
            FROM pay.BankTransaction t JOIN pay.ReceiptAllocation a ON a.VoucherId = t.ReceiptVoucherId
            WHERE t.ReceivableId IS NULL AND (SELECT COUNT(*) FROM pay.ReceiptAllocation x WHERE x.VoucherId = t.ReceiptVoucherId) = 1;');
GO
IF COL_LENGTH(N'pay.BankTransaction', N'ReceiptVoucherId') IS NOT NULL
    ALTER TABLE pay.BankTransaction DROP COLUMN ReceiptVoucherId;
GO
IF OBJECT_ID(N'pay.ReceiptAllocation', N'U') IS NOT NULL
    DROP TABLE pay.ReceiptAllocation;
IF OBJECT_ID(N'pay.ReceiptVoucher', N'U') IS NOT NULL
    DROP TABLE pay.ReceiptVoucher;
GO

-- Rollback of V042 (other receipt / payment vouchers). The bank transactions of the vouchers stay as they are (balances do not change): they become
-- plain manual transactions, as recorded before V042. The vouchers themselves (numbers, categories, payer / payee, cancel reasons) are dropped –
-- export pay.CashVoucher first if they must be kept.
-- Back up first, run with the migration login, then delete the V042 row from dbo.SchemaVersion and deploy the application version before V042.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_BankTransaction_CashVoucherId' AND object_id = OBJECT_ID(N'pay.BankTransaction'))
    DROP INDEX IX_pay_BankTransaction_CashVoucherId ON pay.BankTransaction;
IF OBJECT_ID(N'pay.FK_pay_BankTransaction_CashVoucherId', N'F') IS NOT NULL
    ALTER TABLE pay.BankTransaction DROP CONSTRAINT FK_pay_BankTransaction_CashVoucherId;
GO
IF COL_LENGTH(N'pay.BankTransaction', N'CashVoucherId') IS NOT NULL
    ALTER TABLE pay.BankTransaction DROP COLUMN CashVoucherId;
GO
IF OBJECT_ID(N'pay.CashVoucher', N'U') IS NOT NULL DROP TABLE pay.CashVoucher;
GO

-- Bank statement balances (đối chiếu số dư cuối kỳ): a statement file usually carries a running balance column ("Số dư"). When the import reads it
-- and the balances chain correctly (each balance = previous balance ± the line's amount, in the file's order), the statement keeps
--   * OpeningBalance: the bank's balance before the file's first transaction,
--   * ClosingBalance / BalanceDate: the bank's balance after the file's last transaction and the date of that transaction,
-- so the statement screen can compare the bank's closing balance with the book balance of the account at the same date.
-- Statements imported before V043, or files without a (consistent) balance column, keep NULL: nothing is guessed.
-- Only new nullable columns and a check constraint: no existing row is modified.
-- Rollback: database/rollback/V043__statement_balance.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'pay.BankStatement', N'OpeningBalance') IS NULL
    ALTER TABLE pay.BankStatement ADD OpeningBalance decimal(19,4) NULL;
IF COL_LENGTH(N'pay.BankStatement', N'ClosingBalance') IS NULL
    ALTER TABLE pay.BankStatement ADD ClosingBalance decimal(19,4) NULL;
IF COL_LENGTH(N'pay.BankStatement', N'BalanceDate') IS NULL
    ALTER TABLE pay.BankStatement ADD BalanceDate date NULL;
GO
IF OBJECT_ID(N'pay.CK_pay_BankStatement_Balance', N'C') IS NULL
    ALTER TABLE pay.BankStatement ADD CONSTRAINT CK_pay_BankStatement_Balance
        CHECK ((OpeningBalance IS NULL AND ClosingBalance IS NULL AND BalanceDate IS NULL)
            OR (OpeningBalance IS NOT NULL AND ClosingBalance IS NOT NULL AND BalanceDate IS NOT NULL));
GO

-- Rollback of V043 (bank statement balances). Statements, their lines and matches are kept; only the opening / closing balances read from the files
-- are dropped (re-importing is not needed: the reconciliation panel simply disappears).
-- Back up first, run with the migration login, then delete the V043 row from dbo.SchemaVersion and deploy the application version before V043.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'pay.CK_pay_BankStatement_Balance', N'C') IS NOT NULL
    ALTER TABLE pay.BankStatement DROP CONSTRAINT CK_pay_BankStatement_Balance;
GO
IF COL_LENGTH(N'pay.BankStatement', N'BalanceDate') IS NOT NULL
    ALTER TABLE pay.BankStatement DROP COLUMN BalanceDate;
IF COL_LENGTH(N'pay.BankStatement', N'ClosingBalance') IS NOT NULL
    ALTER TABLE pay.BankStatement DROP COLUMN ClosingBalance;
IF COL_LENGTH(N'pay.BankStatement', N'OpeningBalance') IS NOT NULL
    ALTER TABLE pay.BankStatement DROP COLUMN OpeningBalance;
GO

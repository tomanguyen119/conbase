-- Rollback of V041 (bank statement import). Statement lines are working data: the bank transactions they were matched to, and every receipt voucher
-- or manual transaction recorded from a line, stay as they are. Only the "reconciled" mark of matched transactions is cleared, as before V041.
-- Back up first, run with the migration login, then delete the V041 row from dbo.SchemaVersion and deploy the application version before V041.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'pay.BankStatementLine', N'U') IS NOT NULL
    UPDATE t SET IsReconciled = 0
    FROM pay.BankTransaction t
    WHERE t.IsReconciled = 1 AND EXISTS (SELECT 1 FROM pay.BankStatementLine l WHERE l.BankTransactionId = t.Id);
GO
IF OBJECT_ID(N'pay.BankStatementLine', N'U') IS NOT NULL DROP TABLE pay.BankStatementLine;
IF OBJECT_ID(N'pay.BankStatement', N'U') IS NOT NULL DROP TABLE pay.BankStatement;
GO

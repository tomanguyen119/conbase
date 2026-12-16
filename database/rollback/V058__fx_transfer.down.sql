-- Rollback V058: drops pay.CashVoucher.TargetAmount.
-- Refuses while a posted cross-currency transfer exists: its target transaction would lose the amount that explains it. Cancel those vouchers
-- (or keep V058) first. Back up first; run as the migration login; delete the V058 row from dbo.SchemaVersion; redeploy the application version
-- before V058.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'pay.CashVoucher', N'TargetAmount') IS NOT NULL
   AND EXISTS (SELECT 1 FROM pay.CashVoucher WHERE TargetAmount IS NOT NULL AND Status = N'POSTED' AND IsDeleted = 0)
    THROW 50058, N'V058 rollback refused: posted cross-currency transfers exist (pay.CashVoucher.TargetAmount).', 1;
GO
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_pay_CashVoucher_TargetAmount')
    ALTER TABLE pay.CashVoucher DROP CONSTRAINT CK_pay_CashVoucher_TargetAmount;
GO
IF COL_LENGTH(N'pay.CashVoucher', N'TargetAmount') IS NOT NULL ALTER TABLE pay.CashVoucher DROP COLUMN TargetAmount;
GO

-- V058 Transfers between own accounts of different currencies (mua / bán ngoại tệ).
-- pay.CashVoucher.TargetAmount: for a TRANSFER whose target account is in another currency, the amount received on the target account (in its
-- currency). The source transaction carries Amount, the target transaction TargetAmount; the ledger posts the VND side as the value and keeps the
-- original amount on the foreign-currency account (the closing revaluation settles the rate difference).
-- NULL on every existing voucher (same-currency transfers and other receipts / payments are unchanged). No existing data is changed.
-- Rollback: database/rollback/V058__fx_transfer.down.sql.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'pay.CashVoucher', N'TargetAmount') IS NULL
    ALTER TABLE pay.CashVoucher ADD TargetAmount decimal(19,4) NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_pay_CashVoucher_TargetAmount')
    ALTER TABLE pay.CashVoucher ADD CONSTRAINT CK_pay_CashVoucher_TargetAmount
        CHECK (TargetAmount IS NULL OR (TargetAmount > 0 AND Category = N'TRANSFER' AND TargetAccountId IS NOT NULL));
GO

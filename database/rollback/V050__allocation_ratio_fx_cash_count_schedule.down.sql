-- Rollback of V050 (allocation basis / ratio, currency and exchange rate of cash counts, cash count schedules).
-- What is lost: the basis (percent / cost / revenue / contract value, period) and ratio of allocations – the allocated amounts and their
-- project ledger postings stay as they are; the exchange rate (and so the VND equivalent) of foreign currency cash counts – the counted and
-- book amounts in the fund's currency stay; the count schedules and their reminder state. No money, balance or ledger entry changes.
-- Export them first if they must be kept:
--   SELECT Id, VoucherNo, AllocationBasis, AllocationFrom, AllocationTo FROM pay.CashVoucher WHERE AllocationBasis IS NOT NULL;
--   SELECT Id, CountNo, CurrencyCode, ExchangeRate FROM pay.CashCount WHERE ExchangeRate IS NOT NULL;
--   SELECT * FROM pay.CashCountSchedule;
-- Back up first, run with the migration login, then delete the V050 row from dbo.SchemaVersion and deploy the application version before V050.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'pay.CashCountSchedule', N'U') IS NOT NULL DROP TABLE pay.CashCountSchedule;
GO
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_pay_CashCount_ExchangeRate')
    ALTER TABLE pay.CashCount DROP CONSTRAINT CK_pay_CashCount_ExchangeRate;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_pay_CashCount_CurrencyCode')
    ALTER TABLE pay.CashCount DROP CONSTRAINT DF_pay_CashCount_CurrencyCode;
GO
IF COL_LENGTH('pay.CashCount', 'ExchangeRate') IS NOT NULL ALTER TABLE pay.CashCount DROP COLUMN ExchangeRate;
IF COL_LENGTH('pay.CashCount', 'CurrencyCode') IS NOT NULL ALTER TABLE pay.CashCount DROP COLUMN CurrencyCode;
GO
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_pay_CashVoucherAllocation_Ratio')
    ALTER TABLE pay.CashVoucherAllocation DROP CONSTRAINT CK_pay_CashVoucherAllocation_Ratio;
GO
IF COL_LENGTH('pay.CashVoucherAllocation', 'Ratio') IS NOT NULL ALTER TABLE pay.CashVoucherAllocation DROP COLUMN Ratio;
GO
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_pay_CashVoucher_AllocationPeriod')
    ALTER TABLE pay.CashVoucher DROP CONSTRAINT CK_pay_CashVoucher_AllocationPeriod;
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_pay_CashVoucher_AllocationBasis')
    ALTER TABLE pay.CashVoucher DROP CONSTRAINT CK_pay_CashVoucher_AllocationBasis;
GO
IF COL_LENGTH('pay.CashVoucher', 'AllocationTo') IS NOT NULL ALTER TABLE pay.CashVoucher DROP COLUMN AllocationTo;
IF COL_LENGTH('pay.CashVoucher', 'AllocationFrom') IS NOT NULL ALTER TABLE pay.CashVoucher DROP COLUMN AllocationFrom;
IF COL_LENGTH('pay.CashVoucher', 'AllocationBasis') IS NOT NULL ALTER TABLE pay.CashVoucher DROP COLUMN AllocationBasis;
GO

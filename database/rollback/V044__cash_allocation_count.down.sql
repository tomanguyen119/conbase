-- Rollback of V044 (project allocation of other payments, cash counts). The project ledger is append-only and is NOT touched: entries posted by
-- allocations (SourceType CASH_VOUCHER) stay and keep counting in project costs. Before rolling back, check them
--   SELECT * FROM fin.ProjectLedger WHERE SourceType = N'CASH_VOUCHER';
-- and, if the costs must leave the projects, re-allocate each voucher to nothing in the application first (that posts the reversals).
-- Cash counts (biên bản kiểm kê quỹ) are dropped: export pay.CashCount / pay.CashCountLine first if they must be kept. Settlement vouchers stay
-- as ordinary other receipt / payment vouchers. Bank transactions and balances do not change.
-- Back up first, run with the migration login, then delete the V044 row from dbo.SchemaVersion and deploy the application version before V044.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'pay.CashCountLine', N'U') IS NOT NULL DROP TABLE pay.CashCountLine;
GO
IF OBJECT_ID(N'pay.CashCount', N'U') IS NOT NULL DROP TABLE pay.CashCount;
GO
IF OBJECT_ID(N'pay.CashVoucherAllocation', N'U') IS NOT NULL DROP TABLE pay.CashVoucherAllocation;
GO

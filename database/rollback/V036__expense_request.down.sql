-- Rollback of V036__expense_request.sql (run with the migration account, after a backup).
-- Drops the expense requests (data in fin.ExpenseRequest is lost: export first if needed). EXPENSE payables created by approved requests and
-- their ledger postings stay (only the link column is dropped), so balances and project costs do not change. Workflow definitions of type
-- EXPENSE_REQUEST and the fin.expense.* permissions are left in place (inert).
-- After running, delete the V036 row of dbo.SchemaVersion so the migration can be applied again.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_fin_Payable_ExpenseRequestId' AND object_id = OBJECT_ID(N'fin.Payable'))
    DROP INDEX UX_fin_Payable_ExpenseRequestId ON fin.Payable;
IF OBJECT_ID(N'fin.FK_fin_Payable_ExpenseRequestId', N'F') IS NOT NULL
    ALTER TABLE fin.Payable DROP CONSTRAINT FK_fin_Payable_ExpenseRequestId;
IF COL_LENGTH(N'fin.Payable', N'ExpenseRequestId') IS NOT NULL
    ALTER TABLE fin.Payable DROP COLUMN ExpenseRequestId;
GO
IF OBJECT_ID(N'fin.ExpenseRequest', N'U') IS NOT NULL DROP TABLE fin.ExpenseRequest;
GO

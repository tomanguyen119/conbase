-- Rollback of V033__receipt_discrepancy_supplier_payment.sql (run with the migration account, after a backup).
-- Drops the discrepancy records and the supplier payment requests (data in these tables is lost: export first if needed).
-- ADVANCE payables created by approved requests stay in fin.Payable (only their link column is dropped); offsets already applied to
-- invoice payables (PaidAmount) are kept, so balances do not change. Workflow definitions of type SUPPLIER_PAYMENT are left in place (inert).
-- After running, delete the V033 row of dbo.SchemaVersion so the migration can be applied again.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_Payable_SupplierPaymentRequestId' AND object_id = OBJECT_ID(N'fin.Payable'))
    DROP INDEX IX_fin_Payable_SupplierPaymentRequestId ON fin.Payable;
IF OBJECT_ID(N'fin.FK_fin_Payable_SupplierPaymentRequestId', N'F') IS NOT NULL
    ALTER TABLE fin.Payable DROP CONSTRAINT FK_fin_Payable_SupplierPaymentRequestId;
IF COL_LENGTH(N'fin.Payable', N'SupplierPaymentRequestId') IS NOT NULL
    ALTER TABLE fin.Payable DROP COLUMN SupplierPaymentRequestId;
GO
IF OBJECT_ID(N'fin.SupplierPaymentRequestItem', N'U') IS NOT NULL DROP TABLE fin.SupplierPaymentRequestItem;
IF OBJECT_ID(N'fin.SupplierPaymentRequest', N'U') IS NOT NULL DROP TABLE fin.SupplierPaymentRequest;
IF OBJECT_ID(N'inv.ReceiptDiscrepancyLine', N'U') IS NOT NULL DROP TABLE inv.ReceiptDiscrepancyLine;
IF OBJECT_ID(N'inv.ReceiptDiscrepancy', N'U') IS NOT NULL DROP TABLE inv.ReceiptDiscrepancy;
GO

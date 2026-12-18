-- Rollback V096 (document numbers unique per company).
-- Refused while two companies of one tenant hold the same number in any of the five tables: going back to (TenantId, No) would not be possible
-- without renumbering issued documents, which needs a decided procedure.
-- Guards and changes are one batch: a refused guard stops the batch even when the script is run without sqlcmd -b.
-- Run with the migration login: sqlcmd -b -I -i V096__document_number_per_company.down.sql, then DELETE dbo.SchemaVersion WHERE Version = 96.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF EXISTS (SELECT 1 FROM inv.ReceiptDiscrepancy GROUP BY TenantId, DiscrepancyNo HAVING COUNT(*) > 1)
    THROW 50096, N'V096 rollback refused: companies of one tenant share receipt discrepancy numbers (inv.ReceiptDiscrepancy).', 1;
IF EXISTS (SELECT 1 FROM fin.SupplierPaymentRequest GROUP BY TenantId, RequestNo HAVING COUNT(*) > 1)
    THROW 50096, N'V096 rollback refused: companies of one tenant share supplier payment request numbers (fin.SupplierPaymentRequest).', 1;
IF EXISTS (SELECT 1 FROM fin.ExpenseRequest GROUP BY TenantId, RequestNo HAVING COUNT(*) > 1)
    THROW 50096, N'V096 rollback refused: companies of one tenant share expense request numbers (fin.ExpenseRequest).', 1;
IF EXISTS (SELECT 1 FROM sec.ExportApprovalRequest GROUP BY TenantId, RequestNo HAVING COUNT(*) > 1)
    THROW 50096, N'V096 rollback refused: companies of one tenant share export approval numbers (sec.ExportApprovalRequest).', 1;
IF EXISTS (SELECT 1 FROM ctr.Liquidation WHERE LiquidationNo IS NOT NULL GROUP BY TenantId, LiquidationNo HAVING COUNT(*) > 1)
    THROW 50096, N'V096 rollback refused: companies of one tenant share liquidation numbers (ctr.Liquidation).', 1;
BEGIN TRANSACTION;
-- each step checks the current key first, so the script can be run again
IF EXISTS (SELECT 1 FROM sys.index_columns ic JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
           WHERE ic.object_id = OBJECT_ID(N'inv.ReceiptDiscrepancy') AND ic.index_id = INDEXPROPERTY(OBJECT_ID(N'inv.ReceiptDiscrepancy'), N'UX_inv_ReceiptDiscrepancy_No', N'IndexID') AND c.name = N'CompanyId')
BEGIN
    ALTER TABLE inv.ReceiptDiscrepancy DROP CONSTRAINT UX_inv_ReceiptDiscrepancy_No;
    ALTER TABLE inv.ReceiptDiscrepancy ADD CONSTRAINT UX_inv_ReceiptDiscrepancy_No UNIQUE (TenantId, DiscrepancyNo);
END
IF EXISTS (SELECT 1 FROM sys.index_columns ic JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
           WHERE ic.object_id = OBJECT_ID(N'fin.SupplierPaymentRequest') AND ic.index_id = INDEXPROPERTY(OBJECT_ID(N'fin.SupplierPaymentRequest'), N'UX_fin_SupplierPaymentRequest_No', N'IndexID') AND c.name = N'CompanyId')
BEGIN
    ALTER TABLE fin.SupplierPaymentRequest DROP CONSTRAINT UX_fin_SupplierPaymentRequest_No;
    ALTER TABLE fin.SupplierPaymentRequest ADD CONSTRAINT UX_fin_SupplierPaymentRequest_No UNIQUE (TenantId, RequestNo);
END
IF EXISTS (SELECT 1 FROM sys.index_columns ic JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
           WHERE ic.object_id = OBJECT_ID(N'fin.ExpenseRequest') AND ic.index_id = INDEXPROPERTY(OBJECT_ID(N'fin.ExpenseRequest'), N'UX_fin_ExpenseRequest_No', N'IndexID') AND c.name = N'CompanyId')
BEGIN
    ALTER TABLE fin.ExpenseRequest DROP CONSTRAINT UX_fin_ExpenseRequest_No;
    ALTER TABLE fin.ExpenseRequest ADD CONSTRAINT UX_fin_ExpenseRequest_No UNIQUE (TenantId, RequestNo);
END
IF EXISTS (SELECT 1 FROM sys.index_columns ic JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
           WHERE ic.object_id = OBJECT_ID(N'sec.ExportApprovalRequest') AND ic.index_id = INDEXPROPERTY(OBJECT_ID(N'sec.ExportApprovalRequest'), N'UQ_sec_ExportApprovalRequest_No', N'IndexID') AND c.name = N'CompanyId')
BEGIN
    ALTER TABLE sec.ExportApprovalRequest DROP CONSTRAINT UQ_sec_ExportApprovalRequest_No;
    ALTER TABLE sec.ExportApprovalRequest ADD CONSTRAINT UQ_sec_ExportApprovalRequest_No UNIQUE (TenantId, RequestNo);
END
IF COL_LENGTH(N'ctr.Liquidation', N'CompanyId') IS NOT NULL
BEGIN
    IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ctr_Liquidation_No' AND object_id = OBJECT_ID(N'ctr.Liquidation')) DROP INDEX UX_ctr_Liquidation_No ON ctr.Liquidation;
    IF OBJECT_ID(N'ctr.FK_ctr_Liquidation_CompanyId', N'F') IS NOT NULL ALTER TABLE ctr.Liquidation DROP CONSTRAINT FK_ctr_Liquidation_CompanyId;
    ALTER TABLE ctr.Liquidation DROP COLUMN CompanyId;
END
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ctr_Liquidation_No' AND object_id = OBJECT_ID(N'ctr.Liquidation'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_ctr_Liquidation_No ON ctr.Liquidation (TenantId, LiquidationNo) WHERE LiquidationNo IS NOT NULL;
COMMIT;
GO

-- Document numbers are unique per company, as they are issued.
-- core.NumberSequence (INumberingService) keeps one counter per company, sequence and year. Purchase orders, contracts, etc. are already unique on
-- (CompanyId, No). Five tables were unique on (TenantId, No) instead, so a second company of the same tenant drew "…-2026-00001" again, the insert
-- failed with 409 DUPLICATE, the transaction rolled back, the counter did not move, and the second company could never create the document:
--   inv.ReceiptDiscrepancy, fin.SupplierPaymentRequest, fin.ExpenseRequest, sec.ExportApprovalRequest, ctr.Liquidation.
-- ctr.Liquidation had no CompanyId: it gets one, taken from its contract (the settlement / liquidation service only serves the contract's company).
-- Data is not changed apart from that backfill; existing numbers are already unique per tenant, hence per company.
-- Rollback: database/rollback/V096__document_number_per_company.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
BEGIN TRANSACTION;

IF OBJECT_ID(N'inv.UX_inv_ReceiptDiscrepancy_No', N'UQ') IS NOT NULL ALTER TABLE inv.ReceiptDiscrepancy DROP CONSTRAINT UX_inv_ReceiptDiscrepancy_No;
ALTER TABLE inv.ReceiptDiscrepancy ADD CONSTRAINT UX_inv_ReceiptDiscrepancy_No UNIQUE (CompanyId, DiscrepancyNo);

IF OBJECT_ID(N'fin.UX_fin_SupplierPaymentRequest_No', N'UQ') IS NOT NULL ALTER TABLE fin.SupplierPaymentRequest DROP CONSTRAINT UX_fin_SupplierPaymentRequest_No;
ALTER TABLE fin.SupplierPaymentRequest ADD CONSTRAINT UX_fin_SupplierPaymentRequest_No UNIQUE (CompanyId, RequestNo);

IF OBJECT_ID(N'fin.UX_fin_ExpenseRequest_No', N'UQ') IS NOT NULL ALTER TABLE fin.ExpenseRequest DROP CONSTRAINT UX_fin_ExpenseRequest_No;
ALTER TABLE fin.ExpenseRequest ADD CONSTRAINT UX_fin_ExpenseRequest_No UNIQUE (CompanyId, RequestNo);

IF OBJECT_ID(N'sec.UQ_sec_ExportApprovalRequest_No', N'UQ') IS NOT NULL ALTER TABLE sec.ExportApprovalRequest DROP CONSTRAINT UQ_sec_ExportApprovalRequest_No;
ALTER TABLE sec.ExportApprovalRequest ADD CONSTRAINT UQ_sec_ExportApprovalRequest_No UNIQUE (CompanyId, RequestNo);

IF COL_LENGTH(N'ctr.Liquidation', N'CompanyId') IS NULL
    ALTER TABLE ctr.Liquidation ADD CompanyId bigint NULL;
COMMIT;
GO
BEGIN TRANSACTION;
UPDATE l SET CompanyId = c.CompanyId FROM ctr.Liquidation l JOIN ctr.Contract c ON c.Id = l.ContractId WHERE l.CompanyId IS NULL;
ALTER TABLE ctr.Liquidation ALTER COLUMN CompanyId bigint NOT NULL;
IF OBJECT_ID(N'ctr.FK_ctr_Liquidation_CompanyId', N'F') IS NULL
    ALTER TABLE ctr.Liquidation ADD CONSTRAINT FK_ctr_Liquidation_CompanyId FOREIGN KEY (CompanyId) REFERENCES core.Company(Id);
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ctr_Liquidation_No' AND object_id = OBJECT_ID(N'ctr.Liquidation'))
    DROP INDEX UX_ctr_Liquidation_No ON ctr.Liquidation;
CREATE UNIQUE NONCLUSTERED INDEX UX_ctr_Liquidation_No ON ctr.Liquidation (CompanyId, LiquidationNo) WHERE LiquidationNo IS NOT NULL;
COMMIT;
GO

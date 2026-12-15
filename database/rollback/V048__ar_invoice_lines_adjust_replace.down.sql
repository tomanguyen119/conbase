-- Rollback V048: drops invoice lines and the adjustment / replacement columns of fin.ArInvoice.
-- REFUSES to run (RAISERROR, nothing changed) while adjustment or replacement invoices, or invoices in status REPLACED, exist: their signed
-- amounts and the REPLACED status do not fit the V038 checks. Cancel / clear those first (with an approved plan), or restore the pre-V048 backup.
-- Original invoices, their amounts, receivables and ledger entries are kept; lost: the invoice lines (the header totals stay).
-- Back up first; run as the migration login; delete the V048 row from dbo.SchemaVersion; redeploy the application version before V048.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'fin.ArInvoice', N'InvoiceKind') IS NOT NULL
   AND EXISTS (SELECT 1 FROM fin.ArInvoice WHERE InvoiceKind <> N'ORIGINAL' OR Status = N'REPLACED')
BEGIN
    RAISERROR(N'V048 rollback stopped: adjustment / replacement invoices exist. Nothing was changed.', 16, 1);
    SET NOEXEC ON;
END
GO
IF OBJECT_ID(N'fin.ArInvoiceLine', N'U') IS NOT NULL DROP TABLE fin.ArInvoiceLine;
GO
IF OBJECT_ID(N'fin.CK_fin_ArInvoice_Amounts', N'C') IS NOT NULL ALTER TABLE fin.ArInvoice DROP CONSTRAINT CK_fin_ArInvoice_Amounts;
ALTER TABLE fin.ArInvoice ADD CONSTRAINT CK_fin_ArInvoice_Amounts CHECK (SubtotalAmount > 0 AND VatAmount >= 0 AND VatAmount <= SubtotalAmount);
IF OBJECT_ID(N'fin.CK_fin_ArInvoice_Status', N'C') IS NOT NULL ALTER TABLE fin.ArInvoice DROP CONSTRAINT CK_fin_ArInvoice_Status;
ALTER TABLE fin.ArInvoice ADD CONSTRAINT CK_fin_ArInvoice_Status CHECK (Status IN (N'DRAFT', N'POSTED', N'CANCELLED'));
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_fin_ArInvoice_Replacement' AND object_id = OBJECT_ID(N'fin.ArInvoice'))
    DROP INDEX UX_fin_ArInvoice_Replacement ON fin.ArInvoice;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_ArInvoice_OriginalInvoiceId' AND object_id = OBJECT_ID(N'fin.ArInvoice'))
    DROP INDEX IX_fin_ArInvoice_OriginalInvoiceId ON fin.ArInvoice;
IF OBJECT_ID(N'fin.FK_fin_ArInvoice_OriginalInvoiceId', N'F') IS NOT NULL ALTER TABLE fin.ArInvoice DROP CONSTRAINT FK_fin_ArInvoice_OriginalInvoiceId;
IF OBJECT_ID(N'fin.CK_fin_ArInvoice_Kind', N'C') IS NOT NULL ALTER TABLE fin.ArInvoice DROP CONSTRAINT CK_fin_ArInvoice_Kind;
IF OBJECT_ID(N'fin.DF_fin_ArInvoice_InvoiceKind', N'D') IS NOT NULL ALTER TABLE fin.ArInvoice DROP CONSTRAINT DF_fin_ArInvoice_InvoiceKind;
GO
IF COL_LENGTH(N'fin.ArInvoice', N'AgreementRef') IS NOT NULL ALTER TABLE fin.ArInvoice DROP COLUMN AgreementRef;
IF COL_LENGTH(N'fin.ArInvoice', N'AdjustmentReason') IS NOT NULL ALTER TABLE fin.ArInvoice DROP COLUMN AdjustmentReason;
IF COL_LENGTH(N'fin.ArInvoice', N'OriginalInvoiceId') IS NOT NULL ALTER TABLE fin.ArInvoice DROP COLUMN OriginalInvoiceId;
IF COL_LENGTH(N'fin.ArInvoice', N'InvoiceKind') IS NOT NULL ALTER TABLE fin.ArInvoice DROP COLUMN InvoiceKind;
GO
SET NOEXEC OFF;
GO

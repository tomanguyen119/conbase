-- Rollback of V038__ar_invoice.sql (run with the migration account, after a backup).
-- Drops the new checks, index and columns. Invoices already recorded stay in fin.ArInvoice (number, dates, amounts, status, links) but lose their
-- description, cancellation reason and posting time / user (export fin.ArInvoice first if those are needed). Receivables created by invoices stay.
-- After running, delete the V038 row of dbo.SchemaVersion so the migration can be applied again.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'fin.CK_fin_Receivable_ArInvoice', N'C') IS NOT NULL ALTER TABLE fin.Receivable DROP CONSTRAINT CK_fin_Receivable_ArInvoice;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_ArInvoice_List' AND object_id = OBJECT_ID(N'fin.ArInvoice'))
    DROP INDEX IX_fin_ArInvoice_List ON fin.ArInvoice;
IF OBJECT_ID(N'fin.CK_fin_ArInvoice_DueDate', N'C') IS NOT NULL ALTER TABLE fin.ArInvoice DROP CONSTRAINT CK_fin_ArInvoice_DueDate;
IF OBJECT_ID(N'fin.CK_fin_ArInvoice_ClaimNeedsContract', N'C') IS NOT NULL ALTER TABLE fin.ArInvoice DROP CONSTRAINT CK_fin_ArInvoice_ClaimNeedsContract;
IF OBJECT_ID(N'fin.CK_fin_ArInvoice_Amounts', N'C') IS NOT NULL ALTER TABLE fin.ArInvoice DROP CONSTRAINT CK_fin_ArInvoice_Amounts;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_ArInvoice_PostedBy' AND object_id = OBJECT_ID(N'fin.ArInvoice'))
    DROP INDEX IX_fin_ArInvoice_PostedBy ON fin.ArInvoice;
IF OBJECT_ID(N'fin.FK_fin_ArInvoice_PostedBy', N'F') IS NOT NULL ALTER TABLE fin.ArInvoice DROP CONSTRAINT FK_fin_ArInvoice_PostedBy;
GO
IF COL_LENGTH(N'fin.ArInvoice', N'PostedBy') IS NOT NULL ALTER TABLE fin.ArInvoice DROP COLUMN PostedBy;
IF COL_LENGTH(N'fin.ArInvoice', N'PostedAt') IS NOT NULL ALTER TABLE fin.ArInvoice DROP COLUMN PostedAt;
IF COL_LENGTH(N'fin.ArInvoice', N'CancelReason') IS NOT NULL ALTER TABLE fin.ArInvoice DROP COLUMN CancelReason;
IF COL_LENGTH(N'fin.ArInvoice', N'Description') IS NOT NULL ALTER TABLE fin.ArInvoice DROP COLUMN Description;
GO

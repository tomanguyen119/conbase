-- Rollback V060: drops fin.ApInvoice.OutsideContract and CK_fin_ApInvoice_Source.
-- Data kept: every invoice; PaymentClaimId stays filled on invoices attached to a claim (the column predates V060). The application before V060
-- does not re-post them (they are already POSTED without payable, so no journal entry is produced either); cancelling one there would only
-- change its status. Data lost: the "outside the contract" confirmation of invoices. Back up first; run as the migration login; delete the
-- V060 row from dbo.SchemaVersion; redeploy the application version before V060.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_fin_ApInvoice_Source')
    ALTER TABLE fin.ApInvoice DROP CONSTRAINT CK_fin_ApInvoice_Source;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_fin_ApInvoice_OutsideContract')
    ALTER TABLE fin.ApInvoice DROP CONSTRAINT DF_fin_ApInvoice_OutsideContract;
GO
IF COL_LENGTH(N'fin.ApInvoice', N'OutsideContract') IS NOT NULL ALTER TABLE fin.ApInvoice DROP COLUMN OutsideContract;
GO

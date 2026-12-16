-- V060 Subcontractor invoices are recorded against the payment claim they bill, so their cost is not counted twice.
-- The cost of a subcontract reaches the project ledger (INCURRED) and the general ledger (WIP 154 / accrued 335) through its acceptance, and the
-- payable plus input VAT through its certified payment claim. A supplier invoice of the subcontractor is now attached to that claim
-- (fin.ApInvoice.PaymentClaimId, column already present since V002, filled from V060): it creates no payable, no project-ledger cost and no
-- journal entry of its own – it is the tax document of the claim (payment-claim checklist "INVOICE").
-- fin.ApInvoice.OutsideContract: the user confirmed that an invoice without order or claim, from a partner holding a cost contract on the project,
-- bills goods / services outside that contract (it is then a direct project cost as before).
-- CHECK CK_fin_ApInvoice_Source: an invoice bills either an order or a payment claim, never both.
-- No existing data is changed (PaymentClaimId is NULL on every existing invoice, OutsideContract defaults to 0).
-- Rollback: database/rollback/V060__ap_invoice_claim_link.down.sql.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'fin.ApInvoice', N'OutsideContract') IS NULL
    ALTER TABLE fin.ApInvoice ADD OutsideContract bit NOT NULL CONSTRAINT DF_fin_ApInvoice_OutsideContract DEFAULT (0);
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_fin_ApInvoice_Source')
    ALTER TABLE fin.ApInvoice ADD CONSTRAINT CK_fin_ApInvoice_Source CHECK (PoId IS NULL OR PaymentClaimId IS NULL);
GO

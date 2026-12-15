-- Sales (output VAT) invoices – "hóa đơn bán ra" – on the existing fin.ArInvoice table (created in V002, unused until now).
--   Two kinds:
--     * invoice for an investor contract (ContractId set, optionally the certified payment claim it bills): the money owed is already a receivable
--       created by the claim / advance / retention release, so posting such an invoice creates NO receivable and no revenue posting (revenue is
--       recognised by approved acceptances). The invoice only records output VAT and what has been invoiced against the contract and claim.
--     * other sale (no contract: scrap, equipment rental, services…): posting creates a receivable (SourceType AR_INVOICE) and an INCURRED revenue
--       posting, both reversed when the invoice is cancelled before any money is received.
--   fin.ArInvoice gains Description, CancelReason, PostedAt / PostedBy, amount checks and an index for the list.
--   fin.Receivable gains a check: an AR_INVOICE receivable must point to its invoice.
-- The invoice number stays unique per company + series even after cancellation (UX_fin_ArInvoice_1 from V003): a cancelled number is never reused.
-- Only new nullable columns, checks and an index: no existing row is modified (no code wrote fin.ArInvoice before this version).
-- Rollback: database/rollback/V038__ar_invoice.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'fin.ArInvoice', N'Description') IS NULL
    ALTER TABLE fin.ArInvoice ADD Description nvarchar(1000) NULL;
IF COL_LENGTH(N'fin.ArInvoice', N'CancelReason') IS NULL
    ALTER TABLE fin.ArInvoice ADD CancelReason nvarchar(1000) NULL;
IF COL_LENGTH(N'fin.ArInvoice', N'PostedAt') IS NULL
    ALTER TABLE fin.ArInvoice ADD PostedAt datetime2(3) NULL;
IF COL_LENGTH(N'fin.ArInvoice', N'PostedBy') IS NULL
    ALTER TABLE fin.ArInvoice ADD PostedBy bigint NULL;
GO
IF OBJECT_ID(N'fin.FK_fin_ArInvoice_PostedBy', N'F') IS NULL
    ALTER TABLE fin.ArInvoice ADD CONSTRAINT FK_fin_ArInvoice_PostedBy FOREIGN KEY (PostedBy) REFERENCES core.AppUser (Id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_ArInvoice_PostedBy' AND object_id = OBJECT_ID(N'fin.ArInvoice'))
    CREATE NONCLUSTERED INDEX IX_fin_ArInvoice_PostedBy ON fin.ArInvoice (PostedBy) WHERE PostedBy IS NOT NULL;
IF OBJECT_ID(N'fin.CK_fin_ArInvoice_Amounts', N'C') IS NULL
    ALTER TABLE fin.ArInvoice ADD CONSTRAINT CK_fin_ArInvoice_Amounts CHECK (SubtotalAmount > 0 AND VatAmount >= 0 AND VatAmount <= SubtotalAmount);
IF OBJECT_ID(N'fin.CK_fin_ArInvoice_ClaimNeedsContract', N'C') IS NULL
    ALTER TABLE fin.ArInvoice ADD CONSTRAINT CK_fin_ArInvoice_ClaimNeedsContract CHECK (PaymentClaimId IS NULL OR ContractId IS NOT NULL);
IF OBJECT_ID(N'fin.CK_fin_ArInvoice_DueDate', N'C') IS NULL
    ALTER TABLE fin.ArInvoice ADD CONSTRAINT CK_fin_ArInvoice_DueDate CHECK (DueDate IS NULL OR DueDate >= InvoiceDate);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_ArInvoice_List' AND object_id = OBJECT_ID(N'fin.ArInvoice'))
    CREATE NONCLUSTERED INDEX IX_fin_ArInvoice_List ON fin.ArInvoice (TenantId, CompanyId, InvoiceDate) INCLUDE (Status, ProjectId, ContractId, PaymentClaimId)
    WHERE IsDeleted = 0;
GO
IF OBJECT_ID(N'fin.CK_fin_Receivable_ArInvoice', N'C') IS NULL
    ALTER TABLE fin.Receivable ADD CONSTRAINT CK_fin_Receivable_ArInvoice CHECK (SourceType <> N'AR_INVOICE' OR ArInvoiceId IS NOT NULL);
GO

-- Rollback of V035__ap_invoice_lines.sql (run with the migration account, after a backup).
-- Drops the invoice lines and their matching to order lines (data in these tables is lost: export first if needed).
-- Invoice headers (fin.ApInvoice), payables and postings are untouched: totals were always kept on the header.
-- After running, delete the V035 row of dbo.SchemaVersion so the migration can be applied again.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'fin.ApInvoiceLineMatch', N'U') IS NOT NULL DROP TABLE fin.ApInvoiceLineMatch;
IF OBJECT_ID(N'fin.ApInvoiceLine', N'U') IS NOT NULL DROP TABLE fin.ApInvoiceLine;
GO

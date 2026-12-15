-- Rollback of V045: drops the payment claim document checklist. Claims, acceptances, invoices and stored documents are untouched (only the ticks
-- "received" and the links checklist item → document are lost). Back up first; run with the migration login; delete the V045 row of
-- dbo.SchemaVersion; go back to the application build before V045.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'acp.PaymentClaimDocument', N'U') IS NOT NULL DROP TABLE acp.PaymentClaimDocument;
GO

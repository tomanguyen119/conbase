-- Rollback V056: drops gl.StatementReclass (long-term reclassification of B01-DN lines).
-- Data loss: the long-term amounts entered by the chief accountant – B01 then shows every balance as short-term again. Export / print the B01
-- statements that use them first if they are still needed. No journal entry or ledger balance depends on this table; nothing else is touched.
-- Back up first; run as the migration login; delete the V056 row from dbo.SchemaVersion; redeploy the application version before V056.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'gl.StatementReclass', N'U') IS NOT NULL DROP TABLE gl.StatementReclass;
GO

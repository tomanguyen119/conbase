-- Rollback V053: drops the general ledger (schema gl: chart of accounts, posting roles, settings, posting runs, issues, journal entries and lines)
-- and the GL_ENTRY number sequences.
-- REFUSES to run (RAISERROR, nothing changed) while any journal entry exists: entries are accounting records (automatic, opening and manual
-- entries alike) – decide with an approved plan (export the journal and trial balance first, or restore the pre-V053 backup); this script never
-- deletes them. A chart of accounts, role mapping, settings, posting runs and posting issues without entries are configuration only and are dropped.
-- Not touched: business documents (vouchers, invoices, claims, stock…) – V053 never changed them; the fin.gl.* permission codes and their role
-- grants stay in iam (unused by the application before V053; removed by hand only with an approved plan).
-- Back up first; run as the migration login; delete the V053 row from dbo.SchemaVersion; redeploy the application version before V053.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
DECLARE @entries int = 0;
IF OBJECT_ID(N'gl.JournalEntry', N'U') IS NOT NULL
    EXEC sp_executesql N'SELECT @n = COUNT(*) FROM gl.JournalEntry', N'@n int OUTPUT', @n = @entries OUTPUT;
IF @entries > 0
BEGIN
    RAISERROR(N'V053 rollback stopped: %d journal entr(ies) exist. Nothing was changed.', 16, 1, @entries);
    SET NOEXEC ON;
END
GO
IF OBJECT_ID(N'gl.JournalLine', N'U') IS NOT NULL DROP TABLE gl.JournalLine;
GO
IF OBJECT_ID(N'gl.JournalEntry', N'U') IS NOT NULL DROP TABLE gl.JournalEntry;
GO
IF OBJECT_ID(N'gl.PostingIssue', N'U') IS NOT NULL DROP TABLE gl.PostingIssue;
GO
IF OBJECT_ID(N'gl.PostingRun', N'U') IS NOT NULL DROP TABLE gl.PostingRun;
GO
IF OBJECT_ID(N'gl.Setting', N'U') IS NOT NULL DROP TABLE gl.Setting;
GO
IF OBJECT_ID(N'gl.AccountRole', N'U') IS NOT NULL DROP TABLE gl.AccountRole;
GO
IF OBJECT_ID(N'gl.Account', N'U') IS NOT NULL DROP TABLE gl.Account;
GO
IF SCHEMA_ID(N'gl') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.objects WHERE schema_id = SCHEMA_ID(N'gl'))
    EXEC(N'DROP SCHEMA [gl]');
GO
DELETE FROM core.NumberSequence WHERE SequenceCode = N'GL_ENTRY';
GO
SET NOEXEC OFF;
GO

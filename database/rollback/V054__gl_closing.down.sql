-- Rollback V054: drops gl.Closing (period-end closing register).
-- REFUSES to run (RAISERROR, nothing changed) while any closing exists – posted or cancelled – or any journal entry of source GL_CLOSING exists:
-- closing entries are accounting records and the application before V054 cannot show where they came from. Decide with an approved plan
-- (cancel the closings in the application, export the journal, or restore the pre-V054 backup); this script never deletes entries.
-- Not touched: gl.JournalEntry / gl.JournalLine (V053), the posting role rows added for closing (COGS, PL_RESULT, RETAINED_*, CIT_*) in
-- gl.AccountRole – configuration only, ignored by the application before V054.
-- Back up first; run as the migration login; delete the V054 row from dbo.SchemaVersion; redeploy the application version before V054.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
DECLARE @closings int = 0, @entries int = 0;
IF OBJECT_ID(N'gl.Closing', N'U') IS NOT NULL
    EXEC sp_executesql N'SELECT @n = COUNT(*) FROM gl.Closing', N'@n int OUTPUT', @n = @closings OUTPUT;
IF OBJECT_ID(N'gl.JournalEntry', N'U') IS NOT NULL
    EXEC sp_executesql N'SELECT @n = COUNT(*) FROM gl.JournalEntry WHERE SourceType = N''GL_CLOSING''', N'@n int OUTPUT', @n = @entries OUTPUT;
IF @closings > 0 OR @entries > 0
BEGIN
    RAISERROR(N'V054 rollback stopped: %d closing(s) and %d closing entr(ies) exist. Nothing was changed.', 16, 1, @closings, @entries);
    SET NOEXEC ON;
END
GO
IF OBJECT_ID(N'gl.Closing', N'U') IS NOT NULL DROP TABLE gl.Closing;
GO
SET NOEXEC OFF;

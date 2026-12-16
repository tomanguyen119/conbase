-- Rollback V055: drops gl.TaxReturnLine and gl.TaxReturn (tax returns prepared in the application).
-- REFUSES to run (RAISERROR, nothing changed) while any FINAL return exists: a finalized return is what the company filed and must stay
-- traceable. Drafts and cancelled returns are working copies and are dropped with the tables. Decide with an approved plan (print / export
-- the finalized returns, or restore the pre-V055 backup); this script never deletes a finalized return.
-- No other table is touched (V055 changes nothing else). The ledger, invoices and statements are unaffected.
-- Back up first; run as the migration login; delete the V055 row from dbo.SchemaVersion; redeploy the application version before V055.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
DECLARE @final int = 0;
IF OBJECT_ID(N'gl.TaxReturn', N'U') IS NOT NULL
    EXEC sp_executesql N'SELECT @n = COUNT(*) FROM gl.TaxReturn WHERE Status = N''FINAL''', N'@n int OUTPUT', @n = @final OUTPUT;
IF @final > 0
BEGIN
    RAISERROR(N'V055 rollback stopped: %d finalized tax return(s) exist. Nothing was changed.', 16, 1, @final);
    SET NOEXEC ON;
END
GO
IF OBJECT_ID(N'gl.TaxReturnLine', N'U') IS NOT NULL DROP TABLE gl.TaxReturnLine;
IF OBJECT_ID(N'gl.TaxReturn', N'U') IS NOT NULL DROP TABLE gl.TaxReturn;
GO
SET NOEXEC OFF;

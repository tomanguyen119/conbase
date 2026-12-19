-- Rollback V089 (Work Management phase 6 – construction integration).
-- REFUSES to run (THROW 50089, nothing changed) once a task is linked to a business record: dropping the links would lose which tasks follow up
-- which field issue / NCR / obligation / purchase / acceptance. Tasks created from a record and draft progress reports proposed from tasks are
-- ordinary rows of prj.ProjectTask / ops.ProgressEntry and are never touched by this script.
-- When it runs: drops prj.TaskLink. Back up first; run as the migration login; then DELETE dbo.SchemaVersion WHERE Version = 89; redeploy the
-- application version before V089.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
DECLARE @used int = 0;
IF OBJECT_ID(N'prj.TaskLink', N'U') IS NOT NULL
    EXEC sp_executesql N'SELECT @n = COUNT(*) FROM prj.TaskLink', N'@n int OUTPUT', @n = @used OUTPUT;
IF @used > 0
BEGIN
    DECLARE @msg nvarchar(300) = CONCAT(N'V089 rollback stopped: ', @used, N' task link(s) to business records exist. Nothing was changed.');
    THROW 50089, @msg, 1;
END
GO
IF OBJECT_ID(N'prj.TaskLink', N'U') IS NOT NULL DROP TABLE prj.TaskLink;
GO

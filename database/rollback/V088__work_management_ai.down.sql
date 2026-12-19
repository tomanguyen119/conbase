-- Rollback V088 (Work Management phase 5 – AI drafts).
-- REFUSES to run (THROW 50088, nothing changed) once AI drafts exist or a tenant has set the Work Management AI switch: dropping them would lose
-- the record of what the AI proposed and who applied it. When it runs: drops ai.WorkDraft and the column ai.Setting.WorkAssistEnabled.
-- Back up first; run as the migration login; then DELETE dbo.SchemaVersion WHERE Version = 88; redeploy the application version before V088.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
DECLARE @used int = 0, @n int = 0;
IF OBJECT_ID(N'ai.WorkDraft', N'U') IS NOT NULL
    EXEC sp_executesql N'SELECT @n = COUNT(*) FROM ai.WorkDraft', N'@n int OUTPUT', @n = @n OUTPUT;
SET @used = @n;
SET @n = 0;
IF COL_LENGTH(N'ai.Setting', N'WorkAssistEnabled') IS NOT NULL
    EXEC sp_executesql N'SELECT @n = COUNT(*) FROM ai.Setting WHERE WorkAssistEnabled IS NOT NULL', N'@n int OUTPUT', @n = @n OUTPUT;
SET @used = @used + @n;
IF @used > 0
BEGIN
    DECLARE @msg nvarchar(300) = CONCAT(N'V088 rollback stopped: ', @used, N' Work Management AI record(s) exist (drafts or tenant switch settings). Nothing was changed.');
    THROW 50088, @msg, 1;
END
GO
IF OBJECT_ID(N'ai.WorkDraft', N'U') IS NOT NULL DROP TABLE ai.WorkDraft;
GO
IF COL_LENGTH(N'ai.Setting', N'WorkAssistEnabled') IS NOT NULL ALTER TABLE ai.Setting DROP COLUMN WorkAssistEnabled;
GO

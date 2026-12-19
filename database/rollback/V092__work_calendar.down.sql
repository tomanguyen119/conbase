-- Rollback V092 (Work Management – tenant working calendar).
-- REFUSES to run (THROW 50092, nothing changed) once a working-calendar day exists, a recurring rule uses a holiday policy other than KEEP, or an
-- occurrence was shifted to another date: dropping them would lose the calendar the administrators entered and change how rules behave.
-- When it runs: drops prj.WorkCalendarDay, the column prj.TaskRecurrence.HolidayPolicy (with its default and check) and
-- prj.TaskRecurrenceOccurrence.TaskDate. Back up first; run as the migration login; then DELETE dbo.SchemaVersion WHERE Version = 92 and redeploy
-- the application version before V092.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
DECLARE @used int = 0;
IF OBJECT_ID(N'prj.WorkCalendarDay', N'U') IS NOT NULL
    EXEC sp_executesql N'SELECT @n = (SELECT COUNT(*) FROM prj.WorkCalendarDay)', N'@n int OUTPUT', @n = @used OUTPUT;
IF COL_LENGTH(N'prj.TaskRecurrence', N'HolidayPolicy') IS NOT NULL
BEGIN
    DECLARE @rules int = 0;
    EXEC sp_executesql N'SELECT @n = COUNT(*) FROM prj.TaskRecurrence WHERE HolidayPolicy <> N''KEEP''', N'@n int OUTPUT', @n = @rules OUTPUT;
    SET @used += @rules;
END
IF COL_LENGTH(N'prj.TaskRecurrenceOccurrence', N'TaskDate') IS NOT NULL
BEGIN
    DECLARE @shifted int = 0;
    EXEC sp_executesql N'SELECT @n = COUNT(*) FROM prj.TaskRecurrenceOccurrence WHERE TaskDate IS NOT NULL', N'@n int OUTPUT', @n = @shifted OUTPUT;
    SET @used += @shifted;
END
IF @used > 0
BEGIN
    DECLARE @msg nvarchar(300) = CONCAT(N'V092 rollback stopped: ', @used,
        N' working-calendar record(s) exist (calendar days, recurring rules with a holiday policy, shifted occurrences). Nothing was changed.');
    THROW 50092, @msg, 1;
END
GO
IF OBJECT_ID(N'prj.WorkCalendarDay', N'U') IS NOT NULL DROP TABLE prj.WorkCalendarDay;
GO
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_prj_TaskRecurrence_HolidayPolicy')
    ALTER TABLE prj.TaskRecurrence DROP CONSTRAINT CK_prj_TaskRecurrence_HolidayPolicy;
IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_prj_TaskRecurrence_HolidayPolicy')
    ALTER TABLE prj.TaskRecurrence DROP CONSTRAINT DF_prj_TaskRecurrence_HolidayPolicy;
GO
IF COL_LENGTH(N'prj.TaskRecurrence', N'HolidayPolicy') IS NOT NULL ALTER TABLE prj.TaskRecurrence DROP COLUMN HolidayPolicy;
IF COL_LENGTH(N'prj.TaskRecurrenceOccurrence', N'TaskDate') IS NOT NULL ALTER TABLE prj.TaskRecurrenceOccurrence DROP COLUMN TaskDate;
GO

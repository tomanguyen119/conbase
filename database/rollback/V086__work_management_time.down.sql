-- Rollback V086 (Work Management phase 3 – calendar, workload, timesheet).
-- REFUSES to run (THROW 50086, nothing changed) once a timesheet or a TIMESHEET approval request exists: dropping them would lose hours people
-- typed and their approval history. When it runs: drops prj.TimeEntry, prj.Timesheet and the Report Studio view rpt.vw_TimeEntry, stops (does not
-- delete) the TIMESHEET report source, removes the default TIMESHEET approval workflows created by the application (no request uses them) and the
-- workload capacity setting (core.Setting key work.capacity – a configuration value only). Calendar and workload have no tables of their own.
-- Back up first; run as the migration login; then DELETE dbo.SchemaVersion WHERE Version = 86; redeploy the application version before V086.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
DECLARE @used int = 0;
IF OBJECT_ID(N'prj.Timesheet', N'U') IS NOT NULL
    EXEC sp_executesql N'SELECT @n = (SELECT COUNT(*) FROM prj.Timesheet) + (SELECT COUNT(*) FROM prj.TimeEntry)
        + (SELECT COUNT(*) FROM wf.WorkflowInstance WHERE DocumentType = N''TIMESHEET'')', N'@n int OUTPUT', @n = @used OUTPUT;
IF @used > 0
BEGIN
    DECLARE @msg nvarchar(300) = CONCAT(N'V086 rollback stopped: ', @used, N' timesheet record(s) exist (timesheets, time entries, TIMESHEET approval requests). Nothing was changed.');
    THROW 50086, @msg, 1;
END
GO
UPDATE rpt.DataSource SET IsActive = 0 WHERE SourceCode = N'TIMESHEET';
IF OBJECT_ID(N'rpt.vw_TimeEntry', N'V') IS NOT NULL DROP VIEW rpt.vw_TimeEntry;
GO
IF OBJECT_ID(N'prj.TimeEntry', N'U') IS NOT NULL DROP TABLE prj.TimeEntry;
IF OBJECT_ID(N'prj.Timesheet', N'U') IS NOT NULL DROP TABLE prj.Timesheet;
GO
DELETE s FROM wf.WorkflowStep s JOIN wf.WorkflowDefinition d ON d.Id = s.DefinitionId
WHERE d.DocumentType = N'TIMESHEET' AND NOT EXISTS (SELECT 1 FROM wf.WorkflowInstance i WHERE i.DefinitionId = d.Id);
DELETE d FROM wf.WorkflowDefinition d
WHERE d.DocumentType = N'TIMESHEET' AND NOT EXISTS (SELECT 1 FROM wf.WorkflowInstance i WHERE i.DefinitionId = d.Id)
  AND NOT EXISTS (SELECT 1 FROM wf.WorkflowStep s WHERE s.DefinitionId = d.Id);
DELETE core.Setting WHERE SettingKey = N'work.capacity';
GO

-- Rollback V087 (Work Management phase 4: task templates, recurring tasks, Report Studio sources / dimensions / measures for tasks).
-- REFUSES to run (THROW 50087, nothing changed) while anything uses the new structures:
--   * task templates, recurring rules or occurrences exist, or a task records that it came from a template / an occurrence;
--   * saved Studio reports / dashboards (not deleted), Excel report templates or tenant formulas use the TASK_* measures, the TASK_* dimensions
--     or the sources TASK_FLOW / TASK_DEPENDENCY; a saved report on source TASK uses one of the eight columns V087 added; a tenant measure or a
--     sensitive-field policy points at a source / field V087 added.
--   Remove those first in the application. The dashboard templates WORK_* are code and go with the application version before V087.
-- When it runs: removes the 17 measures (and versions), 5 dimensions and every binding / join / field V087 added, drops the views
-- rpt.vw_TaskStatusChange and rpt.vw_TaskDependency (sources TASK_FLOW / TASK_DEPENDENCY are deleted, or deactivated when a deleted report or a
-- widget row still points at them), restores rpt.vw_ProjectTask to its V084 definition, drops prj.ProjectTask.TemplateId / RecurrenceOccurrenceId
-- and the five new tables. prj.ProjectTask rows are kept.
-- Back up first; run as the migration login (sqlcmd -b -i …); then DELETE dbo.SchemaVersion WHERE Version = 87; redeploy the application version before V087.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
DECLARE @used int = 0;
IF OBJECT_ID(N'prj.TaskTemplate', N'U') IS NOT NULL
    EXEC sp_executesql N'SELECT @n = (SELECT COUNT(*) FROM prj.TaskTemplate) + (SELECT COUNT(*) FROM prj.TaskRecurrence)
        + (SELECT COUNT(*) FROM prj.TaskRecurrenceOccurrence)
        + (SELECT COUNT(*) FROM prj.ProjectTask WHERE TemplateId IS NOT NULL OR RecurrenceOccurrenceId IS NOT NULL)', N'@n int OUTPUT', @n = @used OUTPUT;
IF @used > 0
BEGIN
    DECLARE @msg nvarchar(300) = CONCAT(N'V087 rollback stopped: ', @used, N' record(s) use task templates or recurring tasks (templates, rules, occurrences, tasks created from them). Nothing was changed.');
    THROW 50087, @msg, 1;
END
GO
DECLARE @codes TABLE (Code nvarchar(50) PRIMARY KEY);
INSERT @codes VALUES (N'TASK_COUNT'), (N'TASK_OPEN'), (N'TASK_OVERDUE'), (N'TASK_DONE'), (N'TASK_DONE_ON_TIME'), (N'TASK_ON_TIME_PCT'), (N'TASK_OVERDUE_PCT'),
    (N'TASK_EST_HOURS'), (N'TASK_OPEN_EST_HOURS'), (N'TASK_AVG_PROGRESS'), (N'TASK_DAYS_OVERDUE_AVG'), (N'TASK_CREATED'), (N'TASK_COMPLETIONS'), (N'TASK_REOPENS'),
    (N'TASK_LEAD_TIME_AVG'), (N'TASK_DEPENDENCY_COUNT'), (N'TASK_DEPENDENCY_VIOLATED'),
    -- dimensions and sources (as they appear in saved definitions)
    (N'TASK_ASSIGNEE'), (N'TASK_STATUS'), (N'TASK_STATUS_GROUP'), (N'TASK_PRIORITY'), (N'TASK_OVERDUE_AGE'), (N'TASK_FLOW'), (N'TASK_DEPENDENCY');
DECLARE @taskFields TABLE (Code nvarchar(50) PRIMARY KEY);
INSERT @taskFields VALUES (N'priorityName'), (N'statusGroupName'), (N'daysOverdue'), (N'overdueBucket'), (N'isMilestone'), (N'createdDate'), (N'isFromTemplate'), (N'isRecurring');
DECLARE @src TABLE (Id bigint PRIMARY KEY);
INSERT @src SELECT Id FROM rpt.DataSource WHERE SourceCode IN (N'TASK_FLOW', N'TASK_DEPENDENCY');
DECLARE @fields TABLE (Id bigint PRIMARY KEY);
INSERT @fields SELECT f.Id FROM rpt.DataSourceField f WHERE f.DataSourceId IN (SELECT Id FROM @src)
    OR (f.DataSourceId = (SELECT Id FROM rpt.DataSource WHERE SourceCode = N'TASK') AND f.FieldCode IN (SELECT Code FROM @taskFields));

IF EXISTS (SELECT 1 FROM rpt.Report r WHERE r.IsDeleted = 0 AND (r.DataSourceId IN (SELECT Id FROM @src)
              OR EXISTS (SELECT 1 FROM @codes c WHERE r.DefinitionJson LIKE N'%"' + c.Code + N'"%' OR r.QueryJson LIKE N'%"' + c.Code + N'"%')
              OR (r.DataSourceId = (SELECT Id FROM rpt.DataSource WHERE SourceCode = N'TASK')
                  AND EXISTS (SELECT 1 FROM @taskFields c WHERE r.DefinitionJson LIKE N'%"' + c.Code + N'"%' OR r.QueryJson LIKE N'%"' + c.Code + N'"%'))))
   OR EXISTS (SELECT 1 FROM rpt.Dashboard d WHERE d.IsDeleted = 0
              AND (EXISTS (SELECT 1 FROM @codes c WHERE d.DefinitionJson LIKE N'%"' + c.Code + N'"%')
                   OR EXISTS (SELECT 1 FROM rpt.Widget w WHERE w.DashboardId = d.Id AND (w.DataSourceId IN (SELECT Id FROM @src)
                              OR EXISTS (SELECT 1 FROM @codes c WHERE w.QueryJson LIKE N'%"' + c.Code + N'"%')))))
   OR EXISTS (SELECT 1 FROM rpt.ReportTemplate t WHERE t.IsDeleted = 0 AND EXISTS (SELECT 1 FROM @codes c WHERE t.MappingJson LIKE N'%"' + c.Code + N'"%'))
   OR EXISTS (SELECT 1 FROM rpt.Measure m WHERE m.TenantId IS NOT NULL AND (m.DataSourceId IN (SELECT Id FROM @src) OR m.FieldId IN (SELECT Id FROM @fields)
              OR EXISTS (SELECT 1 FROM @codes c WHERE m.Expression LIKE N'%[[]' + c.Code + N']%')))
   OR EXISTS (SELECT 1 FROM rpt.FieldPolicy p WHERE p.FieldId IN (SELECT Id FROM @fields))
    THROW 50087, N'V087 rollback refused: saved reports, dashboards, report templates, tenant formulas or field policies use the task measures, dimensions or sources added by V087. Remove them first.', 1;
GO
BEGIN TRANSACTION;
DECLARE @measures TABLE (Code nvarchar(50) PRIMARY KEY);
INSERT @measures VALUES (N'TASK_COUNT'), (N'TASK_OPEN'), (N'TASK_OVERDUE'), (N'TASK_DONE'), (N'TASK_DONE_ON_TIME'), (N'TASK_ON_TIME_PCT'), (N'TASK_OVERDUE_PCT'),
    (N'TASK_EST_HOURS'), (N'TASK_OPEN_EST_HOURS'), (N'TASK_AVG_PROGRESS'), (N'TASK_DAYS_OVERDUE_AVG'), (N'TASK_CREATED'), (N'TASK_COMPLETIONS'), (N'TASK_REOPENS'),
    (N'TASK_LEAD_TIME_AVG'), (N'TASK_DEPENDENCY_COUNT'), (N'TASK_DEPENDENCY_VIOLATED');
DECLARE @dims TABLE (Code nvarchar(50) PRIMARY KEY);
INSERT @dims VALUES (N'TASK_ASSIGNEE'), (N'TASK_STATUS'), (N'TASK_STATUS_GROUP'), (N'TASK_PRIORITY'), (N'TASK_OVERDUE_AGE');
DECLARE @src TABLE (Id bigint PRIMARY KEY);
INSERT @src SELECT Id FROM rpt.DataSource WHERE SourceCode IN (N'TASK_FLOW', N'TASK_DEPENDENCY');
DECLARE @fields TABLE (Id bigint PRIMARY KEY);
INSERT @fields SELECT f.Id FROM rpt.DataSourceField f WHERE f.DataSourceId IN (SELECT Id FROM @src)
    OR (f.DataSourceId = (SELECT Id FROM rpt.DataSource WHERE SourceCode = N'TASK')
        AND f.FieldCode IN (N'priorityName', N'statusGroupName', N'daysOverdue', N'overdueBucket', N'isMilestone', N'createdDate', N'isFromTemplate', N'isRecurring'));

DELETE v FROM rpt.MeasureVersion v JOIN rpt.Measure m ON m.Id = v.MeasureId WHERE m.TenantId IS NULL AND m.MeasureCode IN (SELECT Code FROM @measures);
DELETE FROM rpt.Measure WHERE TenantId IS NULL AND MeasureCode IN (SELECT Code FROM @measures);
DELETE b FROM rpt.DimensionBinding b JOIN rpt.Dimension d ON d.Id = b.DimensionId WHERE d.TenantId IS NULL AND d.DimensionCode IN (SELECT Code FROM @dims);
DELETE FROM rpt.DimensionBinding WHERE DataSourceId IN (SELECT Id FROM @src) OR KeyFieldId IN (SELECT Id FROM @fields) OR LabelFieldId IN (SELECT Id FROM @fields);
DELETE FROM rpt.Dimension WHERE TenantId IS NULL AND DimensionCode IN (SELECT Code FROM @dims);
DELETE FROM rpt.DataSourceJoin WHERE LeftSourceId IN (SELECT Id FROM @src) OR RightSourceId IN (SELECT Id FROM @src)
    OR LeftFieldId IN (SELECT Id FROM @fields) OR RightFieldId IN (SELECT Id FROM @fields);
DELETE FROM rpt.DataSourceField WHERE Id IN (SELECT Id FROM @fields);
-- a deleted report or a widget row may still point at the source: keep it, inactive (its view is dropped below)
UPDATE rpt.DataSource SET IsActive = 0 WHERE Id IN (SELECT Id FROM @src);
DELETE s FROM rpt.DataSource s WHERE s.Id IN (SELECT Id FROM @src)
    AND NOT EXISTS (SELECT 1 FROM rpt.Report r WHERE r.DataSourceId = s.Id) AND NOT EXISTS (SELECT 1 FROM rpt.Widget w WHERE w.DataSourceId = s.Id)
    AND NOT EXISTS (SELECT 1 FROM rpt.Dimension d WHERE d.HomeSourceId = s.Id) AND NOT EXISTS (SELECT 1 FROM rpt.Measure m WHERE m.DataSourceId = s.Id);
COMMIT;
GO
IF OBJECT_ID(N'rpt.vw_TaskStatusChange', N'V') IS NOT NULL DROP VIEW rpt.vw_TaskStatusChange;
IF OBJECT_ID(N'rpt.vw_TaskDependency', N'V') IS NOT NULL DROP VIEW rpt.vw_TaskDependency;
GO
-- the V084 definition (V087 only appended columns); ALTER (not CREATE OR ALTER): SQL Server 2014, the view exists since V084
ALTER VIEW rpt.vw_ProjectTask AS
SELECT t.TenantId, t.CompanyId, t.ProjectId, p.ProjectCode, p.ProjectName, t.TaskNo, t.Title, t.Priority,
       t.Status AS StatusCategory, ISNULL(s.StatusName, t.StatusCode) AS StatusName, w.WbsCode,
       u.FullName AS AssigneeName, t.StartDate, t.DueDate, CAST(t.CompletedAt AS date) AS CompletedDate,
       t.ProgressPercent, t.EstimatedHours,
       CAST(CASE WHEN t.ParentTaskId IS NULL THEN 0 ELSE 1 END AS bit) AS IsSubtask,
       CAST(CASE WHEN t.Status IN (N'TODO', N'IN_PROGRESS') THEN 1 ELSE 0 END AS bit) AS IsOpen,
       CAST(CASE WHEN t.Status IN (N'TODO', N'IN_PROGRESS') AND t.DueDate < CAST(SYSDATETIME() AS date) THEN 1 ELSE 0 END AS bit) AS IsOverdue,
       CAST(CASE WHEN t.Status = N'DONE' AND t.DueDate IS NOT NULL AND CAST(t.CompletedAt AS date) <= t.DueDate THEN 1 ELSE 0 END AS bit) AS IsOnTime
FROM prj.ProjectTask t
JOIN prj.Project p ON p.Id = t.ProjectId
LEFT JOIN prj.TaskStatus s ON s.TenantId = t.TenantId AND s.StatusCode = t.StatusCode
LEFT JOIN prj.WbsItem w ON w.Id = t.WbsItemId
LEFT JOIN core.AppUser u ON u.Id = t.AssigneeUserId
WHERE t.IsDeleted = 0 AND p.IsDeleted = 0;
GO
IF DATABASE_PRINCIPAL_ID(N'conbase_report_reader') IS NOT NULL GRANT SELECT ON rpt.vw_ProjectTask TO conbase_report_reader;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_ProjectTask_TemplateId' AND object_id = OBJECT_ID(N'prj.ProjectTask'))
    DROP INDEX IX_prj_ProjectTask_TemplateId ON prj.ProjectTask;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_ProjectTask_RecurrenceOccurrenceId' AND object_id = OBJECT_ID(N'prj.ProjectTask'))
    DROP INDEX IX_prj_ProjectTask_RecurrenceOccurrenceId ON prj.ProjectTask;
IF OBJECT_ID(N'prj.FK_prj_ProjectTask_TemplateId', N'F') IS NOT NULL ALTER TABLE prj.ProjectTask DROP CONSTRAINT FK_prj_ProjectTask_TemplateId;
IF OBJECT_ID(N'prj.FK_prj_ProjectTask_RecurrenceOccurrenceId', N'F') IS NOT NULL ALTER TABLE prj.ProjectTask DROP CONSTRAINT FK_prj_ProjectTask_RecurrenceOccurrenceId;
GO
IF COL_LENGTH(N'prj.ProjectTask', N'TemplateId') IS NOT NULL ALTER TABLE prj.ProjectTask DROP COLUMN TemplateId;
IF COL_LENGTH(N'prj.ProjectTask', N'RecurrenceOccurrenceId') IS NOT NULL ALTER TABLE prj.ProjectTask DROP COLUMN RecurrenceOccurrenceId;
GO
IF OBJECT_ID(N'prj.TaskRecurrenceOccurrence', N'U') IS NOT NULL DROP TABLE prj.TaskRecurrenceOccurrence;
IF OBJECT_ID(N'prj.TaskRecurrence', N'U') IS NOT NULL DROP TABLE prj.TaskRecurrence;
IF OBJECT_ID(N'prj.TaskTemplateChecklistItem', N'U') IS NOT NULL DROP TABLE prj.TaskTemplateChecklistItem;
IF OBJECT_ID(N'prj.TaskTemplateItem', N'U') IS NOT NULL DROP TABLE prj.TaskTemplateItem;
IF OBJECT_ID(N'prj.TaskTemplate', N'U') IS NOT NULL DROP TABLE prj.TaskTemplate;
GO

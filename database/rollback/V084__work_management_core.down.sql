-- Rollback V084 (Work Management phase 1).
-- REFUSES to run (THROW 50084, nothing changed) once tasks were created or worked on with the new features: a task with a number or a parent,
-- members, checklist items, comments or status history. Those exist only through the application from V084 on; dropping them would lose work.
-- When it runs: drops the new task columns and tables, the notification de-duplication key, and the Report Studio view; the TASK data source is
-- kept but deactivated (saved reports referencing it stay readable as definitions). prj.ProjectTask rows and their Status are kept.
-- Back up first; run as the migration login; then DELETE dbo.SchemaVersion WHERE Version = 84; redeploy the application version before V084.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
DECLARE @used int = 0;
IF COL_LENGTH(N'prj.ProjectTask', N'TaskNo') IS NOT NULL
    EXEC sp_executesql N'SELECT @n = (SELECT COUNT(*) FROM prj.ProjectTask WHERE TaskNo IS NOT NULL OR ParentTaskId IS NOT NULL)
        + (SELECT COUNT(*) FROM prj.TaskMember) + (SELECT COUNT(*) FROM prj.TaskChecklistItem) + (SELECT COUNT(*) FROM prj.TaskComment)
        + (SELECT COUNT(*) FROM prj.TaskStatusHistory)', N'@n int OUTPUT', @n = @used OUTPUT;
IF @used > 0
BEGIN
    DECLARE @msg nvarchar(300) = CONCAT(N'V084 rollback stopped: ', @used, N' task record(s) use Work Management data (numbered/sub-tasks, members, checklist, comments, status history). Nothing was changed.');
    THROW 50084, @msg, 1;
END
GO
UPDATE rpt.DataSource SET IsActive = 0 WHERE SourceCode = N'TASK';
GO
IF OBJECT_ID(N'rpt.vw_ProjectTask', N'V') IS NOT NULL DROP VIEW rpt.vw_ProjectTask;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_core_Notification_DedupKey' AND object_id = OBJECT_ID(N'core.Notification'))
    DROP INDEX UX_core_Notification_DedupKey ON core.Notification;
IF COL_LENGTH(N'core.Notification', N'DedupKey') IS NOT NULL ALTER TABLE core.Notification DROP COLUMN DedupKey;
GO
IF OBJECT_ID(N'prj.TaskComment', N'U') IS NOT NULL DROP TABLE prj.TaskComment;
IF OBJECT_ID(N'prj.TaskChecklistItem', N'U') IS NOT NULL DROP TABLE prj.TaskChecklistItem;
IF OBJECT_ID(N'prj.TaskMember', N'U') IS NOT NULL DROP TABLE prj.TaskMember;
IF OBJECT_ID(N'prj.TaskStatusHistory', N'U') IS NOT NULL DROP TABLE prj.TaskStatusHistory;
IF OBJECT_ID(N'prj.TaskTransition', N'U') IS NOT NULL DROP TABLE prj.TaskTransition;
IF OBJECT_ID(N'prj.TaskStatus', N'U') IS NOT NULL DROP TABLE prj.TaskStatus;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_ProjectTask_ParentTaskId' AND object_id = OBJECT_ID(N'prj.ProjectTask')) DROP INDEX IX_prj_ProjectTask_ParentTaskId ON prj.ProjectTask;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_ProjectTask_ProjectId' AND object_id = OBJECT_ID(N'prj.ProjectTask')) DROP INDEX IX_prj_ProjectTask_ProjectId ON prj.ProjectTask;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_ProjectTask_WbsItemId' AND object_id = OBJECT_ID(N'prj.ProjectTask')) DROP INDEX IX_prj_ProjectTask_WbsItemId ON prj.ProjectTask;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_prj_ProjectTask_TaskNo' AND object_id = OBJECT_ID(N'prj.ProjectTask')) DROP INDEX UX_prj_ProjectTask_TaskNo ON prj.ProjectTask;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_ProjectTask_Reminder' AND object_id = OBJECT_ID(N'prj.ProjectTask')) DROP INDEX IX_prj_ProjectTask_Reminder ON prj.ProjectTask;
GO
DECLARE @c sysname;
DECLARE cs CURSOR LOCAL FAST_FORWARD FOR
    SELECT name FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID(N'prj.ProjectTask')
      AND name IN (N'CK_prj_ProjectTask_Dates', N'CK_prj_ProjectTask_Progress', N'CK_prj_ProjectTask_Hours', N'CK_prj_ProjectTask_NotOwnParent')
    UNION ALL SELECT name FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'prj.ProjectTask')
      AND name IN (N'DF_prj_ProjectTask_ProgressPercent', N'DF_prj_ProjectTask_SortOrder', N'DF_prj_ProjectTask_RequiresApproval')
    UNION ALL SELECT name FROM sys.foreign_keys WHERE parent_object_id = OBJECT_ID(N'prj.ProjectTask') AND name = N'FK_prj_ProjectTask_ParentTaskId';
OPEN cs; FETCH NEXT FROM cs INTO @c;
WHILE @@FETCH_STATUS = 0
BEGIN
    EXEC (N'ALTER TABLE prj.ProjectTask DROP CONSTRAINT ' + @c);
    FETCH NEXT FROM cs INTO @c;
END
CLOSE cs; DEALLOCATE cs;
GO
IF COL_LENGTH(N'prj.ProjectTask', N'TaskNo') IS NOT NULL
    ALTER TABLE prj.ProjectTask DROP COLUMN TaskNo, ParentTaskId, StatusCode, StartDate, ActualStart, ProgressPercent, EstimatedHours, SortOrder,
        ReminderAt, ReminderSentAt, OverdueNotifiedOn, RequiresApproval;
GO

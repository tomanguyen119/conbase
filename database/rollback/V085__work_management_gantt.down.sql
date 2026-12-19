-- Rollback V085 (Work Management phase 2 – Gantt).
-- REFUSES to run (THROW 50085, nothing changed) once task dependencies, task milestones or task rows in plan versions exist: dropping them would
-- lose planning work. When it runs: drops prj.TaskDependency, prj.TaskBaselineItem and prj.ProjectTask.IsMilestone (+ its check and default).
-- Back up first; run as the migration login; then DELETE dbo.SchemaVersion WHERE Version = 85; redeploy the application version before V085.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
DECLARE @used int = 0;
IF OBJECT_ID(N'prj.TaskDependency', N'U') IS NOT NULL
    EXEC sp_executesql N'SELECT @n = (SELECT COUNT(*) FROM prj.TaskDependency) + (SELECT COUNT(*) FROM prj.TaskBaselineItem)
        + (SELECT COUNT(*) FROM prj.ProjectTask WHERE IsMilestone = 1)', N'@n int OUTPUT', @n = @used OUTPUT;
IF @used > 0
BEGIN
    DECLARE @msg nvarchar(300) = CONCAT(N'V085 rollback stopped: ', @used, N' Gantt record(s) exist (dependencies, task milestones, task rows of plan versions). Nothing was changed.');
    THROW 50085, @msg, 1;
END
GO
IF OBJECT_ID(N'prj.TaskBaselineItem', N'U') IS NOT NULL DROP TABLE prj.TaskBaselineItem;
IF OBJECT_ID(N'prj.TaskDependency', N'U') IS NOT NULL DROP TABLE prj.TaskDependency;
GO
IF OBJECT_ID(N'prj.CK_prj_ProjectTask_Milestone', N'C') IS NOT NULL ALTER TABLE prj.ProjectTask DROP CONSTRAINT CK_prj_ProjectTask_Milestone;
IF OBJECT_ID(N'prj.DF_prj_ProjectTask_IsMilestone', N'D') IS NOT NULL ALTER TABLE prj.ProjectTask DROP CONSTRAINT DF_prj_ProjectTask_IsMilestone;
GO
IF COL_LENGTH(N'prj.ProjectTask', N'IsMilestone') IS NOT NULL ALTER TABLE prj.ProjectTask DROP COLUMN IsMilestone;
GO

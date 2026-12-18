-- V085: Work Management phase 2 – Gantt. Task-to-task dependencies (FS/SS/FF/SF with lag; the application refuses cycles), task milestones
-- (a flag on the existing prj.ProjectTask – project milestones stay in prj.Milestone) and task snapshots inside the EXISTING plan versions
-- (prj.WbsBaseline): saving a version from the WBS Builder or from the Gantt freezes the WBS and the tasks together – no second baseline header.
-- Rollback: database/rollback/V085__work_management_gantt.down.sql (refuses once dependencies, milestones or task snapshots exist).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'prj.ProjectTask', N'IsMilestone') IS NULL
ALTER TABLE prj.ProjectTask ADD IsMilestone bit NOT NULL CONSTRAINT DF_prj_ProjectTask_IsMilestone DEFAULT (0);
GO
-- a milestone is a point in time: one date (start = due) or none yet
IF OBJECT_ID(N'prj.CK_prj_ProjectTask_Milestone', N'C') IS NULL
ALTER TABLE prj.ProjectTask ADD CONSTRAINT CK_prj_ProjectTask_Milestone
    CHECK (IsMilestone = 0 OR StartDate IS NULL OR DueDate IS NULL OR StartDate = DueDate);
GO
IF OBJECT_ID(N'prj.TaskDependency', N'U') IS NULL
CREATE TABLE prj.TaskDependency (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_prj_TaskDependency PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_prj_TaskDependency_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    ProjectId bigint NOT NULL CONSTRAINT FK_prj_TaskDependency_ProjectId FOREIGN KEY REFERENCES prj.Project (Id),
    PredecessorTaskId bigint NOT NULL CONSTRAINT FK_prj_TaskDependency_Predecessor FOREIGN KEY REFERENCES prj.ProjectTask (Id),
    SuccessorTaskId bigint NOT NULL CONSTRAINT FK_prj_TaskDependency_Successor FOREIGN KEY REFERENCES prj.ProjectTask (Id),
    DependencyType nvarchar(2) NOT NULL CONSTRAINT DF_prj_TaskDependency_Type DEFAULT (N'FS'),
    LagDays int NOT NULL CONSTRAINT DF_prj_TaskDependency_Lag DEFAULT (0),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_prj_TaskDependency_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy bigint NULL CONSTRAINT FK_prj_TaskDependency_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    CONSTRAINT UQ_prj_TaskDependency UNIQUE (PredecessorTaskId, SuccessorTaskId),
    CONSTRAINT CK_prj_TaskDependency_Self CHECK (PredecessorTaskId <> SuccessorTaskId),
    CONSTRAINT CK_prj_TaskDependency_Type CHECK (DependencyType IN (N'FS', N'SS', N'FF', N'SF')),
    CONSTRAINT CK_prj_TaskDependency_Lag CHECK (LagDays BETWEEN -365 AND 365)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_TaskDependency_ProjectId' AND object_id = OBJECT_ID(N'prj.TaskDependency'))
    CREATE NONCLUSTERED INDEX IX_prj_TaskDependency_ProjectId ON prj.TaskDependency (ProjectId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_TaskDependency_SuccessorTaskId' AND object_id = OBJECT_ID(N'prj.TaskDependency'))
    CREATE NONCLUSTERED INDEX IX_prj_TaskDependency_SuccessorTaskId ON prj.TaskDependency (SuccessorTaskId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_TaskDependency_TenantId' AND object_id = OBJECT_ID(N'prj.TaskDependency'))
    CREATE NONCLUSTERED INDEX IX_prj_TaskDependency_TenantId ON prj.TaskDependency (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_TaskDependency_CreatedBy' AND object_id = OBJECT_ID(N'prj.TaskDependency'))
    CREATE NONCLUSTERED INDEX IX_prj_TaskDependency_CreatedBy ON prj.TaskDependency (CreatedBy) WHERE CreatedBy IS NOT NULL;
GO
-- task rows of a plan version (prj.WbsBaseline); frozen copies, never updated
IF OBJECT_ID(N'prj.TaskBaselineItem', N'U') IS NULL
CREATE TABLE prj.TaskBaselineItem (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_prj_TaskBaselineItem PRIMARY KEY CLUSTERED,
    BaselineId bigint NOT NULL CONSTRAINT FK_prj_TaskBaselineItem_BaselineId FOREIGN KEY REFERENCES prj.WbsBaseline (Id),
    TaskId bigint NOT NULL,
    TaskNo nvarchar(30) NULL,
    Title nvarchar(255) NOT NULL,
    ParentTaskId bigint NULL,
    StartDate date NULL,
    DueDate date NULL,
    IsMilestone bit NOT NULL,
    ProgressPercent decimal(5,2) NOT NULL,
    StatusCode nvarchar(30) NOT NULL
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_prj_TaskBaselineItem_Task' AND object_id = OBJECT_ID(N'prj.TaskBaselineItem'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_prj_TaskBaselineItem_Task ON prj.TaskBaselineItem (BaselineId, TaskId);
GO

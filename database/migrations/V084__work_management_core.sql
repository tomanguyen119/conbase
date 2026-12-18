-- V084: Work Management phase 1 – core tasks. Extends the existing prj.ProjectTask (no second task table) and adds what a task needs to be
-- worked on: a configurable status workflow per tenant (statuses grouped into the four fixed categories the dashboards already count,
-- allowed transitions, WIP limit), status history, members (collaborator / watcher / approver – the assignee stays on the task), checklist,
-- comments; attachments reuse doc.Document + doc.DocumentLink (EntityName 'prj.ProjectTask'). core.Notification gets an optional
-- de-duplication key so a retried request or a re-run reminder never notifies twice. Report Studio source TASK (rpt.vw_ProjectTask).
-- Rollback: database/rollback/V084__work_management_core.down.sql (refuses once tasks use the new data).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- ---- status workflow (per tenant) -------------------------------------------------------------------------------------------------
IF OBJECT_ID(N'prj.TaskStatus', N'U') IS NULL
CREATE TABLE prj.TaskStatus (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_prj_TaskStatus PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_prj_TaskStatus_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    StatusCode nvarchar(30) NOT NULL,
    StatusName nvarchar(100) NOT NULL,
    -- the fixed group every status belongs to: drives prj.ProjectTask.Status (dashboards, counts) and the completion rules
    Category nvarchar(20) NOT NULL,
    SortOrder int NOT NULL CONSTRAINT DF_prj_TaskStatus_SortOrder DEFAULT (0),
    WipLimit int NULL,
    IsDefault bit NOT NULL CONSTRAINT DF_prj_TaskStatus_IsDefault DEFAULT (0),
    IsActive bit NOT NULL CONSTRAINT DF_prj_TaskStatus_IsActive DEFAULT (1),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_prj_TaskStatus_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy bigint NULL CONSTRAINT FK_prj_TaskStatus_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_prj_TaskStatus_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    RowVersion rowversion NOT NULL,
    CONSTRAINT UQ_prj_TaskStatus_Code UNIQUE (TenantId, StatusCode),
    CONSTRAINT CK_prj_TaskStatus_Category CHECK (Category IN (N'TODO', N'IN_PROGRESS', N'DONE', N'CANCELLED')),
    CONSTRAINT CK_prj_TaskStatus_Code CHECK (StatusCode NOT LIKE N'%[^A-Z0-9_]%' AND LEN(StatusCode) BETWEEN 2 AND 30),
    CONSTRAINT CK_prj_TaskStatus_Wip CHECK (WipLimit IS NULL OR WipLimit BETWEEN 1 AND 1000)
);
GO
-- one default (starting) status per tenant
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_prj_TaskStatus_Default' AND object_id = OBJECT_ID(N'prj.TaskStatus'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_prj_TaskStatus_Default ON prj.TaskStatus (TenantId) WHERE IsDefault = 1;
GO
IF OBJECT_ID(N'prj.TaskTransition', N'U') IS NULL
CREATE TABLE prj.TaskTransition (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_prj_TaskTransition PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_prj_TaskTransition_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    FromStatusId bigint NOT NULL CONSTRAINT FK_prj_TaskTransition_From FOREIGN KEY REFERENCES prj.TaskStatus (Id),
    ToStatusId bigint NOT NULL CONSTRAINT FK_prj_TaskTransition_To FOREIGN KEY REFERENCES prj.TaskStatus (Id),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_prj_TaskTransition_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CONSTRAINT UQ_prj_TaskTransition UNIQUE (FromStatusId, ToStatusId),
    CONSTRAINT CK_prj_TaskTransition_Self CHECK (FromStatusId <> ToStatusId)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_TaskTransition_ToStatusId' AND object_id = OBJECT_ID(N'prj.TaskTransition'))
    CREATE NONCLUSTERED INDEX IX_prj_TaskTransition_ToStatusId ON prj.TaskTransition (ToStatusId);
GO

-- ---- the task itself: existing table, new columns ------------------------------------------------------------------------------------
IF COL_LENGTH(N'prj.ProjectTask', N'TaskNo') IS NULL
ALTER TABLE prj.ProjectTask ADD
    TaskNo nvarchar(30) NULL,
    ParentTaskId bigint NULL CONSTRAINT FK_prj_ProjectTask_ParentTaskId FOREIGN KEY REFERENCES prj.ProjectTask (Id),
    StatusCode nvarchar(30) NULL,
    StartDate date NULL,
    ActualStart date NULL,
    ProgressPercent decimal(5,2) NOT NULL CONSTRAINT DF_prj_ProjectTask_ProgressPercent DEFAULT (0),
    EstimatedHours decimal(9,2) NULL,
    SortOrder int NOT NULL CONSTRAINT DF_prj_ProjectTask_SortOrder DEFAULT (0),
    ReminderAt datetime2(3) NULL,
    ReminderSentAt datetime2(3) NULL,
    OverdueNotifiedOn date NULL,
    -- only an approver member (or a task manager) may move a task that requires approval into a DONE status
    RequiresApproval bit NOT NULL CONSTRAINT DF_prj_ProjectTask_RequiresApproval DEFAULT (0);
GO
UPDATE prj.ProjectTask SET StatusCode = Status WHERE StatusCode IS NULL;
GO
ALTER TABLE prj.ProjectTask ALTER COLUMN StatusCode nvarchar(30) NOT NULL;
GO
IF OBJECT_ID(N'prj.CK_prj_ProjectTask_Dates', N'C') IS NULL
ALTER TABLE prj.ProjectTask ADD
    CONSTRAINT CK_prj_ProjectTask_Dates CHECK (StartDate IS NULL OR DueDate IS NULL OR StartDate <= DueDate),
    CONSTRAINT CK_prj_ProjectTask_Progress CHECK (ProgressPercent BETWEEN 0 AND 100),
    CONSTRAINT CK_prj_ProjectTask_Hours CHECK (EstimatedHours IS NULL OR EstimatedHours BETWEEN 0 AND 100000),
    CONSTRAINT CK_prj_ProjectTask_NotOwnParent CHECK (ParentTaskId IS NULL OR ParentTaskId <> Id);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_ProjectTask_ParentTaskId' AND object_id = OBJECT_ID(N'prj.ProjectTask'))
    CREATE NONCLUSTERED INDEX IX_prj_ProjectTask_ParentTaskId ON prj.ProjectTask (ParentTaskId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_ProjectTask_ProjectId' AND object_id = OBJECT_ID(N'prj.ProjectTask'))
    CREATE NONCLUSTERED INDEX IX_prj_ProjectTask_ProjectId ON prj.ProjectTask (ProjectId, StatusCode) INCLUDE (IsDeleted, SortOrder);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_ProjectTask_WbsItemId' AND object_id = OBJECT_ID(N'prj.ProjectTask'))
    CREATE NONCLUSTERED INDEX IX_prj_ProjectTask_WbsItemId ON prj.ProjectTask (WbsItemId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_prj_ProjectTask_TaskNo' AND object_id = OBJECT_ID(N'prj.ProjectTask'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_prj_ProjectTask_TaskNo ON prj.ProjectTask (CompanyId, TaskNo) WHERE TaskNo IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_ProjectTask_Reminder' AND object_id = OBJECT_ID(N'prj.ProjectTask'))
    CREATE NONCLUSTERED INDEX IX_prj_ProjectTask_Reminder ON prj.ProjectTask (ReminderAt) WHERE ReminderAt IS NOT NULL AND ReminderSentAt IS NULL;
GO

IF OBJECT_ID(N'prj.TaskStatusHistory', N'U') IS NULL
CREATE TABLE prj.TaskStatusHistory (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_prj_TaskStatusHistory PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_prj_TaskStatusHistory_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    TaskId bigint NOT NULL CONSTRAINT FK_prj_TaskStatusHistory_TaskId FOREIGN KEY REFERENCES prj.ProjectTask (Id),
    FromStatusCode nvarchar(30) NULL,
    ToStatusCode nvarchar(30) NOT NULL,
    Note nvarchar(1000) NULL,
    ChangedBy bigint NOT NULL CONSTRAINT FK_prj_TaskStatusHistory_ChangedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    ChangedAt datetime2(3) NOT NULL CONSTRAINT DF_prj_TaskStatusHistory_ChangedAt DEFAULT (SYSUTCDATETIME())
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_TaskStatusHistory_TaskId' AND object_id = OBJECT_ID(N'prj.TaskStatusHistory'))
    CREATE NONCLUSTERED INDEX IX_prj_TaskStatusHistory_TaskId ON prj.TaskStatusHistory (TaskId, ChangedAt);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_TaskStatusHistory_ChangedBy' AND object_id = OBJECT_ID(N'prj.TaskStatusHistory'))
    CREATE NONCLUSTERED INDEX IX_prj_TaskStatusHistory_ChangedBy ON prj.TaskStatusHistory (ChangedBy);
GO

IF OBJECT_ID(N'prj.TaskMember', N'U') IS NULL
CREATE TABLE prj.TaskMember (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_prj_TaskMember PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_prj_TaskMember_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    TaskId bigint NOT NULL CONSTRAINT FK_prj_TaskMember_TaskId FOREIGN KEY REFERENCES prj.ProjectTask (Id),
    UserId bigint NOT NULL CONSTRAINT FK_prj_TaskMember_UserId FOREIGN KEY REFERENCES core.AppUser (Id),
    MemberRole nvarchar(20) NOT NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_prj_TaskMember_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy bigint NULL CONSTRAINT FK_prj_TaskMember_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    CONSTRAINT UQ_prj_TaskMember UNIQUE (TaskId, UserId, MemberRole),
    CONSTRAINT CK_prj_TaskMember_Role CHECK (MemberRole IN (N'COLLABORATOR', N'WATCHER', N'APPROVER'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_TaskMember_UserId' AND object_id = OBJECT_ID(N'prj.TaskMember'))
    CREATE NONCLUSTERED INDEX IX_prj_TaskMember_UserId ON prj.TaskMember (UserId) INCLUDE (TaskId, MemberRole);
GO

IF OBJECT_ID(N'prj.TaskChecklistItem', N'U') IS NULL
CREATE TABLE prj.TaskChecklistItem (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_prj_TaskChecklistItem PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_prj_TaskChecklistItem_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    TaskId bigint NOT NULL CONSTRAINT FK_prj_TaskChecklistItem_TaskId FOREIGN KEY REFERENCES prj.ProjectTask (Id),
    Title nvarchar(500) NOT NULL,
    IsDone bit NOT NULL CONSTRAINT DF_prj_TaskChecklistItem_IsDone DEFAULT (0),
    DoneBy bigint NULL CONSTRAINT FK_prj_TaskChecklistItem_DoneBy FOREIGN KEY REFERENCES core.AppUser (Id),
    DoneAt datetime2(3) NULL,
    SortOrder int NOT NULL CONSTRAINT DF_prj_TaskChecklistItem_SortOrder DEFAULT (0),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_prj_TaskChecklistItem_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy bigint NULL CONSTRAINT FK_prj_TaskChecklistItem_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_prj_TaskChecklistItem_Done CHECK ((IsDone = 0 AND DoneAt IS NULL) OR (IsDone = 1 AND DoneAt IS NOT NULL))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_TaskChecklistItem_TaskId' AND object_id = OBJECT_ID(N'prj.TaskChecklistItem'))
    CREATE NONCLUSTERED INDEX IX_prj_TaskChecklistItem_TaskId ON prj.TaskChecklistItem (TaskId, SortOrder);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_TaskChecklistItem_DoneBy' AND object_id = OBJECT_ID(N'prj.TaskChecklistItem'))
    CREATE NONCLUSTERED INDEX IX_prj_TaskChecklistItem_DoneBy ON prj.TaskChecklistItem (DoneBy);
GO

IF OBJECT_ID(N'prj.TaskComment', N'U') IS NULL
CREATE TABLE prj.TaskComment (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_prj_TaskComment PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_prj_TaskComment_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    TaskId bigint NOT NULL CONSTRAINT FK_prj_TaskComment_TaskId FOREIGN KEY REFERENCES prj.ProjectTask (Id),
    Body nvarchar(4000) NOT NULL,
    -- a client-generated key: a comment re-sent after a network error is stored (and notified) once
    ClientRequestId nvarchar(64) NULL,
    CreatedBy bigint NOT NULL CONSTRAINT FK_prj_TaskComment_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_prj_TaskComment_CreatedAt DEFAULT (SYSUTCDATETIME()),
    EditedAt datetime2(3) NULL,
    IsDeleted bit NOT NULL CONSTRAINT DF_prj_TaskComment_IsDeleted DEFAULT (0),
    RowVersion rowversion NOT NULL
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_TaskComment_TaskId' AND object_id = OBJECT_ID(N'prj.TaskComment'))
    CREATE NONCLUSTERED INDEX IX_prj_TaskComment_TaskId ON prj.TaskComment (TaskId, CreatedAt);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_TaskComment_CreatedBy' AND object_id = OBJECT_ID(N'prj.TaskComment'))
    CREATE NONCLUSTERED INDEX IX_prj_TaskComment_CreatedBy ON prj.TaskComment (CreatedBy);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_prj_TaskComment_ClientRequest' AND object_id = OBJECT_ID(N'prj.TaskComment'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_prj_TaskComment_ClientRequest ON prj.TaskComment (TenantId, ClientRequestId) WHERE ClientRequestId IS NOT NULL;
GO

-- ---- notifications: optional de-duplication key --------------------------------------------------------------------------------------
IF COL_LENGTH(N'core.Notification', N'DedupKey') IS NULL
ALTER TABLE core.Notification ADD DedupKey nvarchar(200) NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_core_Notification_DedupKey' AND object_id = OBJECT_ID(N'core.Notification'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_core_Notification_DedupKey ON core.Notification (TenantId, UserId, DedupKey) WHERE DedupKey IS NOT NULL;
GO

-- ---- default workflow for existing tenants (new tenants get it from the application on first use) ------------------------------------
INSERT prj.TaskStatus (TenantId, StatusCode, StatusName, Category, SortOrder, IsDefault)
SELECT t.Id, s.Code, s.Name, s.Category, s.SortOrder, s.IsDefault
FROM core.Tenant t
CROSS JOIN (VALUES
    (N'TODO', N'Cần làm', N'TODO', 10, 1),
    (N'IN_PROGRESS', N'Đang làm', N'IN_PROGRESS', 20, 0),
    (N'REVIEW', N'Chờ kiểm tra', N'IN_PROGRESS', 30, 0),
    (N'DONE', N'Hoàn thành', N'DONE', 40, 0),
    (N'CANCELLED', N'Đã hủy', N'CANCELLED', 50, 0)
) AS s(Code, Name, Category, SortOrder, IsDefault)
WHERE NOT EXISTS (SELECT 1 FROM prj.TaskStatus x WHERE x.TenantId = t.Id);
GO

-- ---- Report Studio source -------------------------------------------------------------------------------------------------------------
CREATE OR ALTER VIEW rpt.vw_ProjectTask AS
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
MERGE rpt.DataSource AS t
USING (VALUES (N'TASK', N'Công việc', N'rpt.vw_ProjectTask', N'prj', N'prj.task.view', 10000))
    AS s(SourceCode, DisplayName, ViewName, ModuleCode, RequiredPermission, MaxRows)
ON t.SourceCode = s.SourceCode
WHEN MATCHED THEN UPDATE SET DisplayName = s.DisplayName, ViewName = s.ViewName, ModuleCode = s.ModuleCode, RequiredPermission = s.RequiredPermission,
    TenantColumn = N'TenantId', CompanyColumn = N'CompanyId', ProjectColumn = N'ProjectId', MaxRows = s.MaxRows, IsActive = 1
WHEN NOT MATCHED THEN INSERT (SourceCode, DisplayName, ViewName, ModuleCode, RequiredPermission, TenantColumn, CompanyColumn, ProjectColumn, MaxRows, IsActive)
    VALUES (s.SourceCode, s.DisplayName, s.ViewName, s.ModuleCode, s.RequiredPermission, N'TenantId', N'CompanyId', N'ProjectId', s.MaxRows, 1);
GO
DECLARE @f TABLE (SourceCode nvarchar(50), FieldCode nvarchar(50), ColumnName nvarchar(128), DisplayName nvarchar(255), DataType nvarchar(30),
                  Aggs nvarchar(100), Filterable bit, Groupable bit, SortOrder int);
INSERT @f VALUES
 (N'TASK', N'projectCode', N'ProjectCode', N'Mã dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 1),
 (N'TASK', N'projectName', N'ProjectName', N'Tên dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 2),
 (N'TASK', N'taskNo', N'TaskNo', N'Mã công việc', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 3),
 (N'TASK', N'title', N'Title', N'Tên công việc', N'STRING', N'COUNT', 1, 1, 4),
 (N'TASK', N'priority', N'Priority', N'Ưu tiên', N'STRING', N'COUNT', 1, 1, 5),
 (N'TASK', N'statusCategory', N'StatusCategory', N'Nhóm trạng thái', N'STRING', N'COUNT', 1, 1, 6),
 (N'TASK', N'statusName', N'StatusName', N'Trạng thái', N'STRING', N'COUNT', 1, 1, 7),
 (N'TASK', N'wbsCode', N'WbsCode', N'Mã WBS', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 8),
 (N'TASK', N'assigneeName', N'AssigneeName', N'Người thực hiện', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 9),
 (N'TASK', N'startDate', N'StartDate', N'Ngày bắt đầu', N'DATE', N'MIN,MAX,COUNT', 1, 1, 10),
 (N'TASK', N'dueDate', N'DueDate', N'Hạn hoàn thành', N'DATE', N'MIN,MAX,COUNT', 1, 1, 11),
 (N'TASK', N'completedDate', N'CompletedDate', N'Ngày hoàn thành', N'DATE', N'MIN,MAX,COUNT', 1, 1, 12),
 (N'TASK', N'progressPercent', N'ProgressPercent', N'Tiến độ công việc (%)', N'NUMBER', N'AVG,MIN,MAX', 1, 0, 13),
 (N'TASK', N'estimatedHours', N'EstimatedHours', N'Giờ ước tính', N'NUMBER', N'SUM,AVG,MIN,MAX', 1, 0, 14),
 (N'TASK', N'isSubtask', N'IsSubtask', N'Là việc con', N'BOOL', N'', 1, 1, 15),
 (N'TASK', N'isOpen', N'IsOpen', N'Đang mở', N'BOOL', N'', 1, 1, 16),
 (N'TASK', N'isOverdue', N'IsOverdue', N'Quá hạn', N'BOOL', N'', 1, 1, 17),
 (N'TASK', N'isOnTime', N'IsOnTime', N'Hoàn thành đúng hạn', N'BOOL', N'', 1, 1, 18);
MERGE rpt.DataSourceField AS t
USING (SELECT d.Id AS DataSourceId, f.* FROM @f f JOIN rpt.DataSource d ON d.SourceCode = f.SourceCode) AS s
ON t.DataSourceId = s.DataSourceId AND t.FieldCode = s.FieldCode
WHEN MATCHED THEN UPDATE SET ColumnName = s.ColumnName, DisplayName = s.DisplayName, DataType = s.DataType, IsFilterable = s.Filterable,
    IsGroupable = s.Groupable, AllowedAggregates = s.Aggs, SortOrder = s.SortOrder
WHEN NOT MATCHED THEN INSERT (DataSourceId, FieldCode, ColumnName, DisplayName, DataType, IsFilterable, IsGroupable, AllowedAggregates, SortOrder)
    VALUES (s.DataSourceId, s.FieldCode, s.ColumnName, s.DisplayName, s.DataType, s.Filterable, s.Groupable, s.Aggs, s.SortOrder);
GO
UPDATE d SET Description = N'Công việc của dự án (Quản lý công việc): người thực hiện, trạng thái theo quy trình của doanh nghiệp, hạn, tiến độ công việc tự khai (không phải tiến độ khối lượng đã xác nhận), giờ ước tính.',
             EntityName = N'ProjectTask', Grain = N'Một dòng = một công việc (kể cả việc con)'
FROM rpt.DataSource d WHERE d.SourceCode = N'TASK';
GO
UPDATE f SET FieldRole = CASE
    WHEN f.DataType IN (N'NUMBER', N'MONEY') AND f.IsGroupable = 0 THEN N'MEASURE'
    WHEN f.IsGroupable = 1 AND f.DataType IN (N'STRING', N'DATE', N'DATETIME', N'BOOL') THEN N'DIMENSION'
    ELSE N'ATTRIBUTE' END
FROM rpt.DataSourceField f JOIN rpt.DataSource d ON d.Id = f.DataSourceId
WHERE d.SourceCode = N'TASK';
GO
INSERT rpt.DataSourceJoin (LeftSourceId, RightSourceId, LeftFieldId, RightFieldId, JoinType, Cardinality, Description, IsActive)
SELECT l.Id, r.Id, lf.Id, rf.Id, N'LEFT', N'MANY_TO_ONE', l.DisplayName + N' thuộc một dự án (theo mã dự án)', 1
FROM rpt.DataSource l
JOIN rpt.DataSourceField lf ON lf.DataSourceId = l.Id AND lf.FieldCode = N'projectCode'
JOIN rpt.DataSource r ON r.SourceCode = N'PROJECT'
JOIN rpt.DataSourceField rf ON rf.DataSourceId = r.Id AND rf.FieldCode = N'projectCode'
WHERE l.SourceCode = N'TASK'
  AND NOT EXISTS (SELECT 1 FROM rpt.DataSourceJoin j WHERE j.LeftSourceId = l.Id AND j.RightSourceId = r.Id);
GO
DECLARE @b TABLE (Dim nvarchar(50), Src nvarchar(50), KeyField nvarchar(50), LabelField nvarchar(50), Note nvarchar(255));
INSERT @b VALUES
 (N'PROJECT', N'TASK', N'projectCode', N'projectName', NULL),
 (N'TIME', N'TASK', N'dueDate', NULL, N'Hạn hoàn thành');
MERGE rpt.DimensionBinding AS t
USING (
    SELECT d.Id AS DimensionId, s.Id AS DataSourceId, kf.Id AS KeyFieldId, lf.Id AS LabelFieldId, b.Note
    FROM @b b
    JOIN rpt.Dimension d ON d.TenantId IS NULL AND d.DimensionCode = b.Dim
    JOIN rpt.DataSource s ON s.SourceCode = b.Src
    JOIN rpt.DataSourceField kf ON kf.DataSourceId = s.Id AND kf.FieldCode = b.KeyField
    LEFT JOIN rpt.DataSourceField lf ON lf.DataSourceId = s.Id AND lf.FieldCode = b.LabelField
) AS s ON t.DimensionId = s.DimensionId AND t.DataSourceId = s.DataSourceId
WHEN MATCHED THEN UPDATE SET KeyFieldId = s.KeyFieldId, LabelFieldId = s.LabelFieldId, Note = s.Note
WHEN NOT MATCHED THEN INSERT (DimensionId, DataSourceId, KeyFieldId, LabelFieldId, Note) VALUES (s.DimensionId, s.DataSourceId, s.KeyFieldId, s.LabelFieldId, s.Note);
GO

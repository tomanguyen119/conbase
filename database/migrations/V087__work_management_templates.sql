-- V087: Work Management phase 4 – task templates, recurring tasks, reporting through Report Studio (docs/22-work-templates-reporting.md).
--   Task templates (tenant-wide): prj.TaskTemplate + prj.TaskTemplateItem (a tree of tasks with relative day offsets) + prj.TaskTemplateChecklistItem.
--     Applying a template creates REAL rows in the existing prj.ProjectTask (no second task table); prj.ProjectTask.TemplateId records where a task came from.
--   Recurring tasks: prj.TaskRecurrence (rule: template + project + assignee, DAILY / WEEKLY on week days / MONTHLY on day N, every N, start, end or count)
--     and prj.TaskRecurrenceOccurrence with UNIQUE (RecurrenceId, OccurrenceDate): the idempotency key of the generator – a rerun, a second instance or
--     a crash between steps can never create an occurrence twice. prj.ProjectTask.RecurrenceOccurrenceId links the tasks of an occurrence.
--   Report Studio: rpt.vw_ProjectTask gets appended columns (priority / status-group names, days overdue + ageing bucket, milestone, created date, from
--     template / recurring); two new whitelisted sources TASK_FLOW (rpt.vw_TaskStatusChange – one row per status change: throughput, reopen, lead time)
--     and TASK_DEPENDENCY (rpt.vw_TaskDependency – one row per Gantt dependency with the planned-date violation flag), permission prj.task.view, tenant /
--     company / project filtering like every source. 5 system dimensions and 17 system measures feed the dashboard templates WORK_* (code:
--     DashboardTemplates). No business data is read or changed by the semantic rows.
-- Rollback: database/rollback/V087__work_management_templates.down.sql (refuses once templates, rules or saved Studio objects use the new structures).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'prj.TaskStatusHistory', N'U') IS NULL OR OBJECT_ID(N'prj.TaskDependency', N'U') IS NULL
    THROW 50087, N'V087 requires V084 and V085 (Work Management core and Gantt).', 1;
GO

-- ---- task templates ---------------------------------------------------------------------------------------------------------------------
IF OBJECT_ID(N'prj.TaskTemplate', N'U') IS NULL
CREATE TABLE prj.TaskTemplate (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_prj_TaskTemplate PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_prj_TaskTemplate_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    TemplateName nvarchar(200) NOT NULL,
    Description nvarchar(2000) NULL,
    IsActive bit NOT NULL CONSTRAINT DF_prj_TaskTemplate_IsActive DEFAULT (1),
    -- the task it was saved from ("Lưu thành mẫu"), for information only
    SourceTaskId bigint NULL CONSTRAINT FK_prj_TaskTemplate_SourceTaskId FOREIGN KEY REFERENCES prj.ProjectTask (Id),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_prj_TaskTemplate_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy bigint NULL CONSTRAINT FK_prj_TaskTemplate_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_prj_TaskTemplate_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    RowVersion rowversion NOT NULL,
    CONSTRAINT UQ_prj_TaskTemplate_Name UNIQUE (TenantId, TemplateName)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_TaskTemplate_SourceTaskId' AND object_id = OBJECT_ID(N'prj.TaskTemplate'))
    CREATE NONCLUSTERED INDEX IX_prj_TaskTemplate_SourceTaskId ON prj.TaskTemplate (SourceTaskId) WHERE SourceTaskId IS NOT NULL;
GO
IF OBJECT_ID(N'prj.TaskTemplateItem', N'U') IS NULL
CREATE TABLE prj.TaskTemplateItem (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_prj_TaskTemplateItem PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_prj_TaskTemplateItem_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    TemplateId bigint NOT NULL CONSTRAINT FK_prj_TaskTemplateItem_TemplateId FOREIGN KEY REFERENCES prj.TaskTemplate (Id),
    ParentItemId bigint NULL CONSTRAINT FK_prj_TaskTemplateItem_ParentItemId FOREIGN KEY REFERENCES prj.TaskTemplateItem (Id),
    Title nvarchar(255) NOT NULL,
    Description nvarchar(max) NULL,
    Priority nvarchar(30) NOT NULL CONSTRAINT DF_prj_TaskTemplateItem_Priority DEFAULT (N'MEDIUM'),
    EstimatedHours decimal(9,2) NULL,
    -- days after the date the template is applied on (or the occurrence date of a recurring rule); NULL = no date
    StartOffsetDays int NULL,
    DueOffsetDays int NULL,
    RequiresApproval bit NOT NULL CONSTRAINT DF_prj_TaskTemplateItem_RequiresApproval DEFAULT (0),
    SortOrder int NOT NULL CONSTRAINT DF_prj_TaskTemplateItem_SortOrder DEFAULT (0),
    CONSTRAINT CK_prj_TaskTemplateItem_Priority CHECK (Priority IN (N'LOW', N'MEDIUM', N'HIGH', N'URGENT')),
    CONSTRAINT CK_prj_TaskTemplateItem_Hours CHECK (EstimatedHours IS NULL OR EstimatedHours BETWEEN 0 AND 100000),
    CONSTRAINT CK_prj_TaskTemplateItem_Offsets CHECK ((StartOffsetDays IS NULL OR StartOffsetDays BETWEEN 0 AND 3650)
        AND (DueOffsetDays IS NULL OR DueOffsetDays BETWEEN 0 AND 3650)
        AND (StartOffsetDays IS NULL OR DueOffsetDays IS NULL OR StartOffsetDays <= DueOffsetDays)),
    CONSTRAINT CK_prj_TaskTemplateItem_NotOwnParent CHECK (ParentItemId IS NULL OR ParentItemId <> Id)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_TaskTemplateItem_TemplateId' AND object_id = OBJECT_ID(N'prj.TaskTemplateItem'))
    CREATE NONCLUSTERED INDEX IX_prj_TaskTemplateItem_TemplateId ON prj.TaskTemplateItem (TemplateId, SortOrder);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_TaskTemplateItem_ParentItemId' AND object_id = OBJECT_ID(N'prj.TaskTemplateItem'))
    CREATE NONCLUSTERED INDEX IX_prj_TaskTemplateItem_ParentItemId ON prj.TaskTemplateItem (ParentItemId) WHERE ParentItemId IS NOT NULL;
GO
IF OBJECT_ID(N'prj.TaskTemplateChecklistItem', N'U') IS NULL
CREATE TABLE prj.TaskTemplateChecklistItem (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_prj_TaskTemplateChecklistItem PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_prj_TaskTemplateChecklistItem_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    ItemId bigint NOT NULL CONSTRAINT FK_prj_TaskTemplateChecklistItem_ItemId FOREIGN KEY REFERENCES prj.TaskTemplateItem (Id),
    Title nvarchar(500) NOT NULL,
    SortOrder int NOT NULL CONSTRAINT DF_prj_TaskTemplateChecklistItem_SortOrder DEFAULT (0)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_TaskTemplateChecklistItem_ItemId' AND object_id = OBJECT_ID(N'prj.TaskTemplateChecklistItem'))
    CREATE NONCLUSTERED INDEX IX_prj_TaskTemplateChecklistItem_ItemId ON prj.TaskTemplateChecklistItem (ItemId, SortOrder);
GO

-- ---- recurring tasks ------------------------------------------------------------------------------------------------------------------------
IF OBJECT_ID(N'prj.TaskRecurrence', N'U') IS NULL
CREATE TABLE prj.TaskRecurrence (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_prj_TaskRecurrence PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_prj_TaskRecurrence_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_prj_TaskRecurrence_CompanyId FOREIGN KEY REFERENCES core.Company (Id),
    ProjectId bigint NOT NULL CONSTRAINT FK_prj_TaskRecurrence_ProjectId FOREIGN KEY REFERENCES prj.Project (Id),
    TemplateId bigint NOT NULL CONSTRAINT FK_prj_TaskRecurrence_TemplateId FOREIGN KEY REFERENCES prj.TaskTemplate (Id),
    RuleName nvarchar(200) NOT NULL,
    AssigneeUserId bigint NULL CONSTRAINT FK_prj_TaskRecurrence_AssigneeUserId FOREIGN KEY REFERENCES core.AppUser (Id),
    Frequency nvarchar(10) NOT NULL,
    IntervalCount int NOT NULL CONSTRAINT DF_prj_TaskRecurrence_IntervalCount DEFAULT (1),
    -- WEEKLY: Monday = 1, Tuesday = 2, Wednesday = 4 … Sunday = 64
    WeekDays tinyint NULL,
    -- MONTHLY: day of month; a month without that day uses its last day
    MonthDay tinyint NULL,
    StartDate date NOT NULL,
    EndDate date NULL,
    MaxOccurrences int NULL,
    -- occurrences are created this many days ahead of their date (the generation horizon)
    LeadDays int NOT NULL CONSTRAINT DF_prj_TaskRecurrence_LeadDays DEFAULT (7),
    Status nvarchar(10) NOT NULL CONSTRAINT DF_prj_TaskRecurrence_Status DEFAULT (N'ACTIVE'),
    GeneratedCount int NOT NULL CONSTRAINT DF_prj_TaskRecurrence_GeneratedCount DEFAULT (0),
    LastOccurrenceDate date NULL,
    LastRunAt datetime2(3) NULL,
    LastRunNote nvarchar(300) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_prj_TaskRecurrence_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy bigint NULL CONSTRAINT FK_prj_TaskRecurrence_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_prj_TaskRecurrence_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_prj_TaskRecurrence_Frequency CHECK (Frequency IN (N'DAILY', N'WEEKLY', N'MONTHLY')),
    CONSTRAINT CK_prj_TaskRecurrence_Interval CHECK (IntervalCount BETWEEN 1 AND 365),
    CONSTRAINT CK_prj_TaskRecurrence_Shape CHECK ((Frequency = N'DAILY' AND WeekDays IS NULL AND MonthDay IS NULL)
        OR (Frequency = N'WEEKLY' AND WeekDays BETWEEN 1 AND 127 AND MonthDay IS NULL)
        OR (Frequency = N'MONTHLY' AND WeekDays IS NULL AND MonthDay BETWEEN 1 AND 31)),
    CONSTRAINT CK_prj_TaskRecurrence_End CHECK (EndDate IS NULL OR EndDate >= StartDate),
    CONSTRAINT CK_prj_TaskRecurrence_Max CHECK (MaxOccurrences IS NULL OR MaxOccurrences BETWEEN 1 AND 1000),
    CONSTRAINT CK_prj_TaskRecurrence_Lead CHECK (LeadDays BETWEEN 0 AND 60),
    CONSTRAINT CK_prj_TaskRecurrence_Status CHECK (Status IN (N'ACTIVE', N'PAUSED', N'ENDED'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_TaskRecurrence_Active' AND object_id = OBJECT_ID(N'prj.TaskRecurrence'))
    CREATE NONCLUSTERED INDEX IX_prj_TaskRecurrence_Active ON prj.TaskRecurrence (TenantId, CompanyId) WHERE Status = N'ACTIVE';
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_TaskRecurrence_ProjectId' AND object_id = OBJECT_ID(N'prj.TaskRecurrence'))
    CREATE NONCLUSTERED INDEX IX_prj_TaskRecurrence_ProjectId ON prj.TaskRecurrence (ProjectId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_TaskRecurrence_TemplateId' AND object_id = OBJECT_ID(N'prj.TaskRecurrence'))
    CREATE NONCLUSTERED INDEX IX_prj_TaskRecurrence_TemplateId ON prj.TaskRecurrence (TemplateId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_TaskRecurrence_AssigneeUserId' AND object_id = OBJECT_ID(N'prj.TaskRecurrence'))
    CREATE NONCLUSTERED INDEX IX_prj_TaskRecurrence_AssigneeUserId ON prj.TaskRecurrence (AssigneeUserId) WHERE AssigneeUserId IS NOT NULL;
GO
IF OBJECT_ID(N'prj.TaskRecurrenceOccurrence', N'U') IS NULL
CREATE TABLE prj.TaskRecurrenceOccurrence (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_prj_TaskRecurrenceOccurrence PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_prj_TaskRecurrenceOccurrence_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    RecurrenceId bigint NOT NULL CONSTRAINT FK_prj_TaskRecurrenceOccurrence_RecurrenceId FOREIGN KEY REFERENCES prj.TaskRecurrence (Id),
    OccurrenceDate date NOT NULL,
    TaskCount int NOT NULL CONSTRAINT DF_prj_TaskRecurrenceOccurrence_TaskCount DEFAULT (0),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_prj_TaskRecurrenceOccurrence_CreatedAt DEFAULT (SYSUTCDATETIME()),
    -- the idempotency key of the generator
    CONSTRAINT UQ_prj_TaskRecurrenceOccurrence UNIQUE (RecurrenceId, OccurrenceDate)
);
GO

-- ---- where a task came from (existing table, new nullable columns) ------------------------------------------------------------------------
IF COL_LENGTH(N'prj.ProjectTask', N'TemplateId') IS NULL
ALTER TABLE prj.ProjectTask ADD
    TemplateId bigint NULL CONSTRAINT FK_prj_ProjectTask_TemplateId FOREIGN KEY REFERENCES prj.TaskTemplate (Id),
    RecurrenceOccurrenceId bigint NULL CONSTRAINT FK_prj_ProjectTask_RecurrenceOccurrenceId FOREIGN KEY REFERENCES prj.TaskRecurrenceOccurrence (Id);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_ProjectTask_TemplateId' AND object_id = OBJECT_ID(N'prj.ProjectTask'))
    CREATE NONCLUSTERED INDEX IX_prj_ProjectTask_TemplateId ON prj.ProjectTask (TemplateId) WHERE TemplateId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_ProjectTask_RecurrenceOccurrenceId' AND object_id = OBJECT_ID(N'prj.ProjectTask'))
    CREATE NONCLUSTERED INDEX IX_prj_ProjectTask_RecurrenceOccurrenceId ON prj.ProjectTask (RecurrenceOccurrenceId) WHERE RecurrenceOccurrenceId IS NOT NULL;
GO

-- ---- Report Studio: TASK source, appended columns (the V084 columns keep their names and order) ---------------------------------------------
-- Dates are business dates in Viet Nam (UTC+7, no daylight saving) – the same "today" the application uses for overdue (IClock.Today); V084
-- compared with the SQL Server host date and the UTC completion date, which differ from it between 0:00 and 7:00 Viet Nam time.
CREATE OR ALTER VIEW rpt.vw_ProjectTask AS
SELECT t.TenantId, t.CompanyId, t.ProjectId, p.ProjectCode, p.ProjectName, t.TaskNo, t.Title, t.Priority,
       t.Status AS StatusCategory, ISNULL(s.StatusName, t.StatusCode) AS StatusName, w.WbsCode,
       u.FullName AS AssigneeName, t.StartDate, t.DueDate, CAST(DATEADD(HOUR, 7, t.CompletedAt) AS date) AS CompletedDate,
       t.ProgressPercent, t.EstimatedHours,
       CAST(CASE WHEN t.ParentTaskId IS NULL THEN 0 ELSE 1 END AS bit) AS IsSubtask,
       CAST(CASE WHEN t.Status IN (N'TODO', N'IN_PROGRESS') THEN 1 ELSE 0 END AS bit) AS IsOpen,
       CAST(CASE WHEN t.Status IN (N'TODO', N'IN_PROGRESS') AND t.DueDate < od.Today THEN 1 ELSE 0 END AS bit) AS IsOverdue,
       CAST(CASE WHEN t.Status = N'DONE' AND t.DueDate IS NOT NULL AND CAST(DATEADD(HOUR, 7, t.CompletedAt) AS date) <= t.DueDate THEN 1 ELSE 0 END AS bit) AS IsOnTime,
       -- V087
       CASE t.Priority WHEN N'URGENT' THEN N'Khẩn' WHEN N'HIGH' THEN N'Cao' WHEN N'MEDIUM' THEN N'Trung bình' ELSE N'Thấp' END AS PriorityName,
       CASE t.Status WHEN N'TODO' THEN N'Cần làm' WHEN N'IN_PROGRESS' THEN N'Đang làm' WHEN N'DONE' THEN N'Hoàn thành' ELSE N'Đã hủy' END AS StatusGroupName,
       od.DaysOverdue,
       CASE WHEN od.DaysOverdue IS NULL THEN NULL WHEN od.DaysOverdue <= 7 THEN N'01–07 ngày' WHEN od.DaysOverdue <= 14 THEN N'08–14 ngày'
            WHEN od.DaysOverdue <= 30 THEN N'15–30 ngày' WHEN od.DaysOverdue <= 60 THEN N'31–60 ngày' ELSE N'> 60 ngày' END AS OverdueBucket,
       t.IsMilestone,
       CAST(DATEADD(HOUR, 7, t.CreatedAt) AS date) AS CreatedDate,
       CAST(CASE WHEN t.TemplateId IS NULL THEN 0 ELSE 1 END AS bit) AS IsFromTemplate,
       CAST(CASE WHEN t.RecurrenceOccurrenceId IS NULL THEN 0 ELSE 1 END AS bit) AS IsRecurring
FROM prj.ProjectTask t
JOIN prj.Project p ON p.Id = t.ProjectId
LEFT JOIN prj.TaskStatus s ON s.TenantId = t.TenantId AND s.StatusCode = t.StatusCode
LEFT JOIN prj.WbsItem w ON w.Id = t.WbsItemId
LEFT JOIN core.AppUser u ON u.Id = t.AssigneeUserId
CROSS APPLY (SELECT CAST(DATEADD(HOUR, 7, SYSUTCDATETIME()) AS date) AS Today) d0
CROSS APPLY (SELECT d0.Today AS Today,
                    CASE WHEN t.Status IN (N'TODO', N'IN_PROGRESS') AND t.DueDate < d0.Today THEN DATEDIFF(DAY, t.DueDate, d0.Today) END AS DaysOverdue) od
WHERE t.IsDeleted = 0 AND p.IsDeleted = 0;
GO

-- ---- Report Studio: TASK_FLOW – one row per status change ------------------------------------------------------------------------------------
CREATE OR ALTER VIEW rpt.vw_TaskStatusChange AS
SELECT t.TenantId, t.CompanyId, t.ProjectId, p.ProjectCode, p.ProjectName, t.TaskNo, t.Title, u.FullName AS AssigneeName,
       t.Priority,
       CASE t.Priority WHEN N'URGENT' THEN N'Khẩn' WHEN N'HIGH' THEN N'Cao' WHEN N'MEDIUM' THEN N'Trung bình' ELSE N'Thấp' END AS PriorityName,
       ISNULL(fs.StatusName, h.FromStatusCode) AS FromStatusName, ISNULL(ts.StatusName, h.ToStatusCode) AS ToStatusName,
       ts.Category AS ToCategory,
       CAST(DATEADD(HOUR, 7, h.ChangedAt) AS date) AS ChangedDate,
       cb.FullName AS ChangedByName,
       CAST(CASE WHEN h.FromStatusCode IS NULL THEN 1 ELSE 0 END AS bit) AS IsCreation,
       CAST(CASE WHEN h.FromStatusCode IS NOT NULL AND ts.Category = N'DONE' AND ISNULL(fs.Category, N'') <> N'DONE' THEN 1 ELSE 0 END AS bit) AS IsCompletion,
       CAST(CASE WHEN fs.Category IN (N'DONE', N'CANCELLED') AND ts.Category IN (N'TODO', N'IN_PROGRESS') THEN 1 ELSE 0 END AS bit) AS IsReopen,
       CAST(CASE WHEN h.FromStatusCode IS NOT NULL AND ts.Category = N'CANCELLED' AND ISNULL(fs.Category, N'') <> N'CANCELLED' THEN 1 ELSE 0 END AS bit) AS IsCancellation,
       -- days from the task's creation to this completion (lead time); other rows: NULL
       CASE WHEN h.FromStatusCode IS NOT NULL AND ts.Category = N'DONE' AND ISNULL(fs.Category, N'') <> N'DONE'
            THEN DATEDIFF(DAY, CAST(DATEADD(HOUR, 7, t.CreatedAt) AS date), CAST(DATEADD(HOUR, 7, h.ChangedAt) AS date)) END AS LeadTimeDays,
       -- days the task spent in the status it leaves (since the previous change)
       DATEDIFF(DAY, CAST(DATEADD(HOUR, 7, LAG(h.ChangedAt) OVER (PARTITION BY h.TaskId ORDER BY h.ChangedAt, h.Id)) AS date),
                CAST(DATEADD(HOUR, 7, h.ChangedAt) AS date)) AS DaysInPreviousStatus
FROM prj.TaskStatusHistory h
JOIN prj.ProjectTask t ON t.Id = h.TaskId AND t.TenantId = h.TenantId
JOIN prj.Project p ON p.Id = t.ProjectId
LEFT JOIN prj.TaskStatus fs ON fs.TenantId = h.TenantId AND fs.StatusCode = h.FromStatusCode
LEFT JOIN prj.TaskStatus ts ON ts.TenantId = h.TenantId AND ts.StatusCode = h.ToStatusCode
LEFT JOIN core.AppUser u ON u.Id = t.AssigneeUserId
LEFT JOIN core.AppUser cb ON cb.Id = h.ChangedBy
WHERE t.IsDeleted = 0 AND p.IsDeleted = 0;
GO

-- ---- Report Studio: TASK_DEPENDENCY – one row per Gantt dependency ---------------------------------------------------------------------------
-- Same rule as the Gantt engine on PLANNED dates: a task occupies [S, E) with S = start, E = due + 1; a milestone is the point S = E = its date.
-- FS: S(succ) >= E(pred) + lag · SS: S(succ) >= S(pred) + lag · FF: E(succ) >= E(pred) + lag · SF: E(succ) >= S(pred) + lag.
-- Not planned (a date missing) → IsScheduled = 0 and never violated. The critical path is computed by the Gantt screen, not here.
CREATE OR ALTER VIEW rpt.vw_TaskDependency AS
SELECT d.TenantId, p.CompanyId, d.ProjectId, p.ProjectCode, p.ProjectName,
       pt.TaskNo AS PredecessorNo, pt.Title AS PredecessorTitle, st.TaskNo AS SuccessorNo, st.Title AS SuccessorTitle,
       su.FullName AS SuccessorAssigneeName, d.DependencyType, d.LagDays,
       CAST(CASE WHEN ps.S IS NOT NULL AND ss.S IS NOT NULL THEN 1 ELSE 0 END AS bit) AS IsScheduled,
       CAST(CASE WHEN ps.S IS NULL OR ss.S IS NULL THEN 0
                 WHEN d.DependencyType = N'SS' AND ss.S < ps.S + d.LagDays THEN 1
                 WHEN d.DependencyType = N'FF' AND ss.E < ps.E + d.LagDays THEN 1
                 WHEN d.DependencyType = N'SF' AND ss.E < ps.S + d.LagDays THEN 1
                 WHEN d.DependencyType = N'FS' AND ss.S < ps.E + d.LagDays THEN 1
                 ELSE 0 END AS bit) AS IsViolated,
       CAST(CASE WHEN pt.Status IN (N'TODO', N'IN_PROGRESS') THEN 1 ELSE 0 END AS bit) AS PredecessorOpen,
       CAST(CASE WHEN st.Status IN (N'TODO', N'IN_PROGRESS') THEN 1 ELSE 0 END AS bit) AS SuccessorOpen
FROM prj.TaskDependency d
JOIN prj.Project p ON p.Id = d.ProjectId
JOIN prj.ProjectTask pt ON pt.Id = d.PredecessorTaskId
JOIN prj.ProjectTask st ON st.Id = d.SuccessorTaskId
LEFT JOIN core.AppUser su ON su.Id = st.AssigneeUserId
CROSS APPLY (SELECT CASE WHEN pt.DueDate IS NULL OR (pt.IsMilestone = 0 AND pt.StartDate IS NULL) THEN NULL
                         ELSE DATEDIFF(DAY, '20000101', CASE WHEN pt.IsMilestone = 1 THEN pt.DueDate ELSE pt.StartDate END) END AS S,
                    CASE WHEN pt.DueDate IS NULL OR (pt.IsMilestone = 0 AND pt.StartDate IS NULL) THEN NULL
                         ELSE DATEDIFF(DAY, '20000101', pt.DueDate) + CASE WHEN pt.IsMilestone = 1 THEN 0 ELSE 1 END END AS E) ps
CROSS APPLY (SELECT CASE WHEN st.DueDate IS NULL OR (st.IsMilestone = 0 AND st.StartDate IS NULL) THEN NULL
                         ELSE DATEDIFF(DAY, '20000101', CASE WHEN st.IsMilestone = 1 THEN st.DueDate ELSE st.StartDate END) END AS S,
                    CASE WHEN st.DueDate IS NULL OR (st.IsMilestone = 0 AND st.StartDate IS NULL) THEN NULL
                         ELSE DATEDIFF(DAY, '20000101', st.DueDate) + CASE WHEN st.IsMilestone = 1 THEN 0 ELSE 1 END END AS E) ss
WHERE pt.IsDeleted = 0 AND st.IsDeleted = 0 AND p.IsDeleted = 0;
GO
IF DATABASE_PRINCIPAL_ID(N'conbase_report_reader') IS NOT NULL
BEGIN
    GRANT SELECT ON rpt.vw_ProjectTask TO conbase_report_reader;
    GRANT SELECT ON rpt.vw_TaskStatusChange TO conbase_report_reader;
    GRANT SELECT ON rpt.vw_TaskDependency TO conbase_report_reader;
END
GO

MERGE rpt.DataSource AS t
USING (VALUES (N'TASK_FLOW', N'Công việc – lịch sử trạng thái', N'rpt.vw_TaskStatusChange', N'prj', N'prj.task.view', 20000),
              (N'TASK_DEPENDENCY', N'Công việc – phụ thuộc (Gantt)', N'rpt.vw_TaskDependency', N'prj', N'prj.task.view', 10000))
    AS s(SourceCode, DisplayName, ViewName, ModuleCode, RequiredPermission, MaxRows)
ON t.SourceCode = s.SourceCode
WHEN MATCHED THEN UPDATE SET DisplayName = s.DisplayName, ViewName = s.ViewName, ModuleCode = s.ModuleCode, RequiredPermission = s.RequiredPermission,
    TenantColumn = N'TenantId', CompanyColumn = N'CompanyId', ProjectColumn = N'ProjectId', MaxRows = s.MaxRows, IsActive = 1
WHEN NOT MATCHED THEN INSERT (SourceCode, DisplayName, ViewName, ModuleCode, RequiredPermission, TenantColumn, CompanyColumn, ProjectColumn, MaxRows, IsActive)
    VALUES (s.SourceCode, s.DisplayName, s.ViewName, s.ModuleCode, s.RequiredPermission, N'TenantId', N'CompanyId', N'ProjectId', s.MaxRows, 1);
GO
UPDATE d SET Description = s.Description, EntityName = s.EntityName, Grain = s.Grain
FROM rpt.DataSource d
JOIN (VALUES
    (N'TASK_FLOW', N'TaskStatusHistory', N'Một dòng = một lần đổi trạng thái của một công việc (kể cả lần tạo)',
     N'Lịch sử trạng thái công việc: số việc tạo mới, hoàn thành, mở lại, hủy theo ngày; thời gian từ lúc tạo đến khi hoàn thành; số ngày ở trạng thái trước.'),
    (N'TASK_DEPENDENCY', N'TaskDependency', N'Một dòng = một phụ thuộc giữa hai công việc',
     N'Phụ thuộc Gantt (FS/SS/FF/SF, độ trễ) và cờ vi phạm theo ngày kế hoạch – cùng quy tắc với màn hình Gantt. Đường găng không có ở đây (Gantt tính khi mở).')
) AS s(SourceCode, EntityName, Grain, Description) ON s.SourceCode = d.SourceCode;
GO
DECLARE @f TABLE (SourceCode nvarchar(50), FieldCode nvarchar(50), ColumnName nvarchar(128), DisplayName nvarchar(255), DataType nvarchar(30),
                  Aggs nvarchar(100), Filterable bit, Groupable bit, SortOrder int);
INSERT @f VALUES
 (N'TASK', N'priorityName', N'PriorityName', N'Mức ưu tiên', N'STRING', N'COUNT', 1, 1, 19),
 (N'TASK', N'statusGroupName', N'StatusGroupName', N'Nhóm trạng thái (tên)', N'STRING', N'COUNT', 1, 1, 20),
 (N'TASK', N'daysOverdue', N'DaysOverdue', N'Số ngày quá hạn', N'NUMBER', N'SUM,AVG,MIN,MAX', 1, 0, 21),
 (N'TASK', N'overdueBucket', N'OverdueBucket', N'Nhóm tuổi quá hạn', N'STRING', N'COUNT', 1, 1, 22),
 (N'TASK', N'isMilestone', N'IsMilestone', N'Là mốc tiến độ', N'BOOL', N'', 1, 1, 23),
 (N'TASK', N'createdDate', N'CreatedDate', N'Ngày tạo', N'DATE', N'MIN,MAX,COUNT', 1, 1, 24),
 (N'TASK', N'isFromTemplate', N'IsFromTemplate', N'Tạo từ mẫu', N'BOOL', N'', 1, 1, 25),
 (N'TASK', N'isRecurring', N'IsRecurring', N'Việc lặp lại', N'BOOL', N'', 1, 1, 26),
 (N'TASK_FLOW', N'projectCode', N'ProjectCode', N'Mã dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 1),
 (N'TASK_FLOW', N'projectName', N'ProjectName', N'Tên dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 2),
 (N'TASK_FLOW', N'taskNo', N'TaskNo', N'Mã công việc', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 3),
 (N'TASK_FLOW', N'title', N'Title', N'Tên công việc', N'STRING', N'COUNT', 1, 1, 4),
 (N'TASK_FLOW', N'assigneeName', N'AssigneeName', N'Người thực hiện', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 5),
 (N'TASK_FLOW', N'priority', N'Priority', N'Ưu tiên (mã)', N'STRING', N'COUNT', 1, 1, 6),
 (N'TASK_FLOW', N'priorityName', N'PriorityName', N'Mức ưu tiên', N'STRING', N'COUNT', 1, 1, 7),
 (N'TASK_FLOW', N'fromStatusName', N'FromStatusName', N'Từ trạng thái', N'STRING', N'COUNT', 1, 1, 8),
 (N'TASK_FLOW', N'toStatusName', N'ToStatusName', N'Sang trạng thái', N'STRING', N'COUNT', 1, 1, 9),
 (N'TASK_FLOW', N'toCategory', N'ToCategory', N'Sang nhóm trạng thái', N'STRING', N'COUNT', 1, 1, 10),
 (N'TASK_FLOW', N'changedDate', N'ChangedDate', N'Ngày đổi trạng thái', N'DATE', N'MIN,MAX,COUNT', 1, 1, 11),
 (N'TASK_FLOW', N'changedByName', N'ChangedByName', N'Người đổi', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 12),
 (N'TASK_FLOW', N'isCreation', N'IsCreation', N'Là lần tạo', N'BOOL', N'', 1, 1, 13),
 (N'TASK_FLOW', N'isCompletion', N'IsCompletion', N'Là lần hoàn thành', N'BOOL', N'', 1, 1, 14),
 (N'TASK_FLOW', N'isReopen', N'IsReopen', N'Là lần mở lại', N'BOOL', N'', 1, 1, 15),
 (N'TASK_FLOW', N'isCancellation', N'IsCancellation', N'Là lần hủy', N'BOOL', N'', 1, 1, 16),
 (N'TASK_FLOW', N'leadTimeDays', N'LeadTimeDays', N'Số ngày từ tạo đến hoàn thành', N'NUMBER', N'SUM,AVG,MIN,MAX', 1, 0, 17),
 (N'TASK_FLOW', N'daysInPreviousStatus', N'DaysInPreviousStatus', N'Số ngày ở trạng thái trước', N'NUMBER', N'SUM,AVG,MIN,MAX', 1, 0, 18),
 (N'TASK_DEPENDENCY', N'projectCode', N'ProjectCode', N'Mã dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 1),
 (N'TASK_DEPENDENCY', N'projectName', N'ProjectName', N'Tên dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 2),
 (N'TASK_DEPENDENCY', N'predecessorNo', N'PredecessorNo', N'Mã việc trước', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 3),
 (N'TASK_DEPENDENCY', N'predecessorTitle', N'PredecessorTitle', N'Việc trước', N'STRING', N'COUNT', 1, 1, 4),
 (N'TASK_DEPENDENCY', N'successorNo', N'SuccessorNo', N'Mã việc sau', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 5),
 (N'TASK_DEPENDENCY', N'successorTitle', N'SuccessorTitle', N'Việc sau', N'STRING', N'COUNT', 1, 1, 6),
 (N'TASK_DEPENDENCY', N'successorAssigneeName', N'SuccessorAssigneeName', N'Người thực hiện việc sau', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 7),
 (N'TASK_DEPENDENCY', N'dependencyType', N'DependencyType', N'Loại phụ thuộc', N'STRING', N'COUNT', 1, 1, 8),
 (N'TASK_DEPENDENCY', N'lagDays', N'LagDays', N'Độ trễ (ngày)', N'NUMBER', N'SUM,AVG,MIN,MAX', 1, 0, 9),
 (N'TASK_DEPENDENCY', N'isScheduled', N'IsScheduled', N'Đủ ngày kế hoạch', N'BOOL', N'', 1, 1, 10),
 (N'TASK_DEPENDENCY', N'isViolated', N'IsViolated', N'Vi phạm theo kế hoạch', N'BOOL', N'', 1, 1, 11),
 (N'TASK_DEPENDENCY', N'predecessorOpen', N'PredecessorOpen', N'Việc trước đang mở', N'BOOL', N'', 1, 1, 12),
 (N'TASK_DEPENDENCY', N'successorOpen', N'SuccessorOpen', N'Việc sau đang mở', N'BOOL', N'', 1, 1, 13);
MERGE rpt.DataSourceField AS t
USING (SELECT d.Id AS DataSourceId, f.* FROM @f f JOIN rpt.DataSource d ON d.SourceCode = f.SourceCode) AS s
ON t.DataSourceId = s.DataSourceId AND t.FieldCode = s.FieldCode
WHEN MATCHED THEN UPDATE SET ColumnName = s.ColumnName, DisplayName = s.DisplayName, DataType = s.DataType, IsFilterable = s.Filterable,
    IsGroupable = s.Groupable, AllowedAggregates = s.Aggs, SortOrder = s.SortOrder
WHEN NOT MATCHED THEN INSERT (DataSourceId, FieldCode, ColumnName, DisplayName, DataType, IsFilterable, IsGroupable, AllowedAggregates, SortOrder)
    VALUES (s.DataSourceId, s.FieldCode, s.ColumnName, s.DisplayName, s.DataType, s.Filterable, s.Groupable, s.Aggs, s.SortOrder);
GO
UPDATE f SET FieldRole = CASE
    WHEN f.DataType IN (N'NUMBER', N'MONEY') AND f.IsGroupable = 0 THEN N'MEASURE'
    WHEN f.IsGroupable = 1 AND f.DataType IN (N'STRING', N'DATE', N'DATETIME', N'BOOL') THEN N'DIMENSION'
    ELSE N'ATTRIBUTE' END
FROM rpt.DataSourceField f JOIN rpt.DataSource d ON d.Id = f.DataSourceId
WHERE d.SourceCode IN (N'TASK', N'TASK_FLOW', N'TASK_DEPENDENCY');
GO
-- many-to-one to PROJECT (branch / project manager / investor dimensions reach the new sources through it)
INSERT rpt.DataSourceJoin (LeftSourceId, RightSourceId, LeftFieldId, RightFieldId, JoinType, Cardinality, Description, IsActive)
SELECT l.Id, r.Id, lf.Id, rf.Id, N'LEFT', N'MANY_TO_ONE', l.DisplayName + N' thuộc một dự án (theo mã dự án)', 1
FROM rpt.DataSource l
JOIN rpt.DataSourceField lf ON lf.DataSourceId = l.Id AND lf.FieldCode = N'projectCode'
JOIN rpt.DataSource r ON r.SourceCode = N'PROJECT'
JOIN rpt.DataSourceField rf ON rf.DataSourceId = r.Id AND rf.FieldCode = N'projectCode'
WHERE l.SourceCode IN (N'TASK_FLOW', N'TASK_DEPENDENCY')
  AND NOT EXISTS (SELECT 1 FROM rpt.DataSourceJoin j WHERE j.LeftSourceId = l.Id AND j.RightSourceId = r.Id);
GO

-- ---- dimensions -----------------------------------------------------------------------------------------------------------------------------
MERGE rpt.Dimension AS t
USING (VALUES
    (N'TASK_ASSIGNEE', N'Người thực hiện công việc', N'Người được giao công việc (tên người dùng). Việc chưa giao hiện ở giá trị trống.'),
    (N'TASK_STATUS', N'Trạng thái công việc', N'Trạng thái theo quy trình của doanh nghiệp (tên trạng thái).'),
    (N'TASK_STATUS_GROUP', N'Nhóm trạng thái công việc', N'Bốn nhóm cố định: Cần làm, Đang làm, Hoàn thành, Đã hủy.'),
    (N'TASK_PRIORITY', N'Mức ưu tiên công việc', N'Khẩn, Cao, Trung bình, Thấp.'),
    (N'TASK_OVERDUE_AGE', N'Tuổi quá hạn công việc', N'Việc đang mở đã quá hạn, nhóm theo số ngày quá hạn (theo ngày Việt Nam).')
) AS s(Code, Name, Description)
ON t.TenantId IS NULL AND t.DimensionCode = s.Code
WHEN MATCHED THEN UPDATE SET DisplayName = s.Name, Description = s.Description, DimensionType = N'ATTRIBUTE', HomeSourceId = NULL, Hierarchy = NULL,
    IsSystem = 1, IsActive = 1
WHEN NOT MATCHED THEN INSERT (TenantId, DimensionCode, DisplayName, Description, DimensionType, HomeSourceId, Hierarchy, IsSystem, IsActive)
    VALUES (NULL, s.Code, s.Name, s.Description, N'ATTRIBUTE', NULL, NULL, 1, 1);
GO
DECLARE @b TABLE (Dim nvarchar(50), Src nvarchar(50), KeyField nvarchar(50), LabelField nvarchar(50), Note nvarchar(255));
INSERT @b VALUES
 (N'TASK_ASSIGNEE', N'TASK', N'assigneeName', NULL, NULL),
 (N'TASK_ASSIGNEE', N'TASK_FLOW', N'assigneeName', NULL, N'Người thực hiện hiện tại của công việc'),
 (N'TASK_ASSIGNEE', N'TASK_DEPENDENCY', N'successorAssigneeName', NULL, N'Người thực hiện việc sau'),
 (N'TASK_STATUS', N'TASK', N'statusName', NULL, NULL),
 (N'TASK_STATUS', N'TASK_FLOW', N'toStatusName', NULL, N'Trạng thái được chuyển sang'),
 (N'TASK_STATUS_GROUP', N'TASK', N'statusCategory', N'statusGroupName', NULL),
 (N'TASK_STATUS_GROUP', N'TASK_FLOW', N'toCategory', NULL, N'Nhóm của trạng thái được chuyển sang'),
 (N'TASK_PRIORITY', N'TASK', N'priority', N'priorityName', NULL),
 (N'TASK_PRIORITY', N'TASK_FLOW', N'priority', N'priorityName', NULL),
 (N'TASK_OVERDUE_AGE', N'TASK', N'overdueBucket', NULL, NULL),
 (N'PROJECT', N'TASK_FLOW', N'projectCode', N'projectName', NULL),
 (N'PROJECT', N'TASK_DEPENDENCY', N'projectCode', N'projectName', NULL),
 (N'TIME', N'TASK_FLOW', N'changedDate', NULL, N'Ngày đổi trạng thái');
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

-- ---- measures -------------------------------------------------------------------------------------------------------------------------------
DECLARE @m TABLE (Code nvarchar(50), Name nvarchar(255), Description nvarchar(1000), Kind nvarchar(10), Src nvarchar(50), Field nvarchar(50),
                  Agg nvarchar(20), Filters nvarchar(2000), Expr nvarchar(1000), Unit nvarchar(20), Decimals tinyint, NullRule nvarchar(10), ScopeNote nvarchar(500));
INSERT @m VALUES
 (N'TASK_COUNT', N'Số công việc', N'Số công việc (kể cả việc con), mọi trạng thái.', N'BASE', N'TASK', NULL, N'COUNT', NULL, NULL, N'COUNT', 0, N'ZERO', NULL),
 (N'TASK_OPEN', N'Công việc đang mở', N'Số công việc thuộc nhóm Cần làm hoặc Đang làm.', N'BASE', N'TASK', NULL, N'COUNT',
    N'[{"field":"isOpen","op":"EQ","value":"true"}]', NULL, N'COUNT', 0, N'ZERO', NULL),
 (N'TASK_OVERDUE', N'Công việc quá hạn', N'Số công việc đang mở đã qua hạn hoàn thành.', N'BASE', N'TASK', NULL, N'COUNT',
    N'[{"field":"isOverdue","op":"EQ","value":"true"}]', NULL, N'COUNT', 0, N'ZERO', NULL),
 (N'TASK_DONE', N'Công việc hoàn thành', N'Số công việc đang ở nhóm Hoàn thành.', N'BASE', N'TASK', NULL, N'COUNT',
    N'[{"field":"statusCategory","op":"EQ","value":"DONE"}]', NULL, N'COUNT', 0, N'ZERO', NULL),
 (N'TASK_DONE_ON_TIME', N'Hoàn thành đúng hạn', N'Số công việc đã hoàn thành không muộn hơn hạn (công việc không có hạn không tính).', N'BASE', N'TASK', NULL, N'COUNT',
    N'[{"field":"isOnTime","op":"EQ","value":"true"}]', NULL, N'COUNT', 0, N'ZERO', NULL),
 (N'TASK_ON_TIME_PCT', N'Tỷ lệ hoàn thành đúng hạn', N'Hoàn thành đúng hạn / Công việc hoàn thành × 100%. Chưa có việc hoàn thành → để trống.', N'FORMULA', NULL, NULL, NULL, NULL,
    N'PCT([TASK_DONE_ON_TIME], [TASK_DONE])', N'PERCENT', 1, N'NULL', NULL),
 (N'TASK_OVERDUE_PCT', N'Tỷ lệ quá hạn', N'Công việc quá hạn / Công việc đang mở × 100%.', N'FORMULA', NULL, NULL, NULL, NULL,
    N'PCT([TASK_OVERDUE], [TASK_OPEN])', N'PERCENT', 1, N'NULL', NULL),
 (N'TASK_EST_HOURS', N'Giờ ước tính', N'Tổng giờ ước tính của công việc (mọi trạng thái).', N'BASE', N'TASK', N'estimatedHours', N'SUM', NULL, NULL, N'NUMBER', 1, N'ZERO', N'Chỉ việc đã nhập giờ ước tính.'),
 (N'TASK_OPEN_EST_HOURS', N'Giờ ước tính còn mở', N'Tổng giờ ước tính của công việc đang mở – khối lượng việc đang giao.', N'BASE', N'TASK', N'estimatedHours', N'SUM',
    N'[{"field":"isOpen","op":"EQ","value":"true"}]', NULL, N'NUMBER', 1, N'ZERO', N'Chỉ việc đã nhập giờ ước tính.'),
 (N'TASK_AVG_PROGRESS', N'Tiến độ trung bình việc đang mở', N'Trung bình % hoàn thành tự khai của công việc đang mở (không phải tiến độ khối lượng đã xác nhận).', N'BASE', N'TASK', N'progressPercent', N'AVG',
    N'[{"field":"isOpen","op":"EQ","value":"true"}]', NULL, N'PERCENT', 1, N'NULL', NULL),
 (N'TASK_DAYS_OVERDUE_AVG', N'Số ngày quá hạn trung bình', N'Trung bình số ngày đã quá hạn của công việc đang mở quá hạn.', N'BASE', N'TASK', N'daysOverdue', N'AVG',
    N'[{"field":"isOverdue","op":"EQ","value":"true"}]', NULL, N'DAYS', 1, N'NULL', NULL),
 (N'TASK_CREATED', N'Công việc tạo mới', N'Số công việc được tạo (theo ngày tạo trong lịch sử trạng thái).', N'BASE', N'TASK_FLOW', NULL, N'COUNT',
    N'[{"field":"isCreation","op":"EQ","value":"true"}]', NULL, N'COUNT', 0, N'ZERO', NULL),
 (N'TASK_COMPLETIONS', N'Lượt hoàn thành', N'Số lần công việc được chuyển vào nhóm Hoàn thành (một việc mở lại rồi hoàn thành lại tính hai lần).', N'BASE', N'TASK_FLOW', NULL, N'COUNT',
    N'[{"field":"isCompletion","op":"EQ","value":"true"}]', NULL, N'COUNT', 0, N'ZERO', NULL),
 (N'TASK_REOPENS', N'Lượt mở lại', N'Số lần công việc đã hoàn thành / đã hủy được mở lại.', N'BASE', N'TASK_FLOW', NULL, N'COUNT',
    N'[{"field":"isReopen","op":"EQ","value":"true"}]', NULL, N'COUNT', 0, N'ZERO', NULL),
 (N'TASK_LEAD_TIME_AVG', N'Thời gian hoàn thành trung bình', N'Trung bình số ngày từ lúc tạo đến lúc hoàn thành, theo từng lượt hoàn thành.', N'BASE', N'TASK_FLOW', N'leadTimeDays', N'AVG',
    N'[{"field":"isCompletion","op":"EQ","value":"true"}]', NULL, N'DAYS', 1, N'NULL', NULL),
 (N'TASK_DEPENDENCY_COUNT', N'Số phụ thuộc', N'Số phụ thuộc giữa các công việc (Gantt).', N'BASE', N'TASK_DEPENDENCY', NULL, N'COUNT', NULL, NULL, N'COUNT', 0, N'ZERO', NULL),
 (N'TASK_DEPENDENCY_VIOLATED', N'Phụ thuộc bị vi phạm', N'Số phụ thuộc mà ngày kế hoạch của việc sau không thỏa (FS/SS/FF/SF + độ trễ) – cùng quy tắc màn hình Gantt.', N'BASE', N'TASK_DEPENDENCY', NULL, N'COUNT',
    N'[{"field":"isViolated","op":"EQ","value":"true"}]', NULL, N'COUNT', 0, N'ZERO', NULL);
MERGE rpt.Measure AS t
USING (
    SELECT m.*, s.Id AS SourceId, f.Id AS FieldId
    FROM @m m
    LEFT JOIN rpt.DataSource s ON s.SourceCode = m.Src
    LEFT JOIN rpt.DataSourceField f ON f.DataSourceId = s.Id AND f.FieldCode = m.Field
) AS s ON t.TenantId IS NULL AND t.MeasureCode = s.Code
WHEN MATCHED THEN UPDATE SET DisplayName = s.Name, Description = s.Description, Kind = s.Kind, DataSourceId = s.SourceId, FieldId = s.FieldId,
    Aggregate = s.Agg, FilterJson = s.Filters, Expression = s.Expr, Unit = s.Unit, DecimalPlaces = s.Decimals, NullRule = s.NullRule,
    ScopeNote = s.ScopeNote, IsSystem = 1, Status = N'ACTIVE'
WHEN NOT MATCHED THEN INSERT (TenantId, MeasureCode, DisplayName, Description, Kind, DataSourceId, FieldId, Aggregate, FilterJson, Expression, Unit,
    DecimalPlaces, NullRule, ScopeNote, Version, Status, IsSystem)
    VALUES (NULL, s.Code, s.Name, s.Description, s.Kind, s.SourceId, s.FieldId, s.Agg, s.Filters, s.Expr, s.Unit, s.Decimals, s.NullRule, s.ScopeNote, 1, N'ACTIVE', 1);
GO
INSERT rpt.MeasureVersion (MeasureId, Version, DefinitionJson, ChangeNote)
SELECT m.Id, m.Version,
       (SELECT m.Kind AS kind, m.DataSourceId AS dataSourceId, m.FieldId AS fieldId, m.Aggregate AS aggregate, m.FilterJson AS filterJson,
               m.Expression AS expression, m.Unit AS unit, m.NullRule AS nullRule FOR JSON PATH, WITHOUT_ARRAY_WRAPPER),
       N'Định nghĩa hệ thống ban đầu (V087)'
FROM rpt.Measure m
WHERE m.TenantId IS NULL AND m.MeasureCode LIKE N'TASK[_]%'
  AND NOT EXISTS (SELECT 1 FROM rpt.MeasureVersion v WHERE v.MeasureId = m.Id AND v.Version = m.Version);
GO
-- every BASE measure must have resolved its source (and its field when it sums / averages one)
IF EXISTS (SELECT 1 FROM rpt.Measure WHERE TenantId IS NULL AND MeasureCode LIKE N'TASK[_]%' AND Kind = N'BASE'
           AND (DataSourceId IS NULL OR (Aggregate <> N'COUNT' AND FieldId IS NULL)))
    THROW 50087, N'V087: a TASK_ measure did not resolve its source field.', 1;
GO

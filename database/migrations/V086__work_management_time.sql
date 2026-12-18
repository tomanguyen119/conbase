-- V086: Work Management phase 3 – calendar, workload, timesheet ("Bảng giờ công").
-- Calendar and workload are read-only views over prj.ProjectTask / prj.Milestone (no new table). Workload capacity reuses the existing generic
-- core.Setting (key work.capacity, written by the application) and the HrOnline mirror (core.HrEmployee, core.Department) is JOINED in place – no HR
-- data is copied. Conbase holds no leave/attendance data, so leave is not deducted from capacity.
-- Timesheet: nothing in Conbase stores hours per person per task yet (fin.LaborCostImport = payroll amount per project and period from HrOnline,
-- ops.SiteDiaryManpower = head count per trade on a site diary), so two new tables: prj.Timesheet (one sheet per person, company and week, approved
-- through the existing workflow engine, document type TIMESHEET) and prj.TimeEntry (hours typed by the person per task and day – never tracked
-- automatically). Report Studio source TIMESHEET (rpt.vw_TimeEntry). Hours are NOT posted to accounting or project cost.
-- Rollback: database/rollback/V086__work_management_time.down.sql (refuses once a timesheet exists).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'prj.Timesheet', N'U') IS NULL
CREATE TABLE prj.Timesheet (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_prj_Timesheet PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_prj_Timesheet_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_prj_Timesheet_CompanyId FOREIGN KEY REFERENCES core.Company (Id),
    UserId bigint NOT NULL CONSTRAINT FK_prj_Timesheet_UserId FOREIGN KEY REFERENCES core.AppUser (Id),
    WeekStart date NOT NULL,
    Status nvarchar(20) NOT NULL CONSTRAINT DF_prj_Timesheet_Status DEFAULT (N'DRAFT'),
    TotalHours decimal(6,2) NOT NULL CONSTRAINT DF_prj_Timesheet_TotalHours DEFAULT (0),
    WorkflowInstanceId bigint NULL CONSTRAINT FK_prj_Timesheet_WorkflowInstanceId FOREIGN KEY REFERENCES wf.WorkflowInstance (Id),
    SubmittedAt datetime2(3) NULL,
    SubmitNote nvarchar(1000) NULL,
    DecidedAt datetime2(3) NULL,
    DecidedBy bigint NULL CONSTRAINT FK_prj_Timesheet_DecidedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    ReopenCount int NOT NULL CONSTRAINT DF_prj_Timesheet_ReopenCount DEFAULT (0),
    ReopenedAt datetime2(3) NULL,
    ReopenedBy bigint NULL CONSTRAINT FK_prj_Timesheet_ReopenedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    ReopenReason nvarchar(1000) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_prj_Timesheet_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy bigint NULL CONSTRAINT FK_prj_Timesheet_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_prj_Timesheet_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_prj_Timesheet_Status CHECK (Status IN (N'DRAFT', N'SUBMITTED', N'APPROVED', N'REJECTED')),
    -- weeks start on Monday (1900-01-01 was a Monday)
    CONSTRAINT CK_prj_Timesheet_Monday CHECK (DATEDIFF(DAY, CONVERT(date, '19000101', 112), WeekStart) % 7 = 0),
    CONSTRAINT CK_prj_Timesheet_TotalHours CHECK (TotalHours BETWEEN 0 AND 168),
    CONSTRAINT CK_prj_Timesheet_Workflow CHECK (Status <> N'SUBMITTED' OR WorkflowInstanceId IS NOT NULL)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_prj_Timesheet_UserWeek' AND object_id = OBJECT_ID(N'prj.Timesheet'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_prj_Timesheet_UserWeek ON prj.Timesheet (TenantId, CompanyId, UserId, WeekStart);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_Timesheet_CompanyWeek' AND object_id = OBJECT_ID(N'prj.Timesheet'))
    CREATE NONCLUSTERED INDEX IX_prj_Timesheet_CompanyWeek ON prj.Timesheet (CompanyId, WeekStart, Status);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_Timesheet_UserId' AND object_id = OBJECT_ID(N'prj.Timesheet'))
    CREATE NONCLUSTERED INDEX IX_prj_Timesheet_UserId ON prj.Timesheet (UserId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_Timesheet_WorkflowInstanceId' AND object_id = OBJECT_ID(N'prj.Timesheet'))
    CREATE NONCLUSTERED INDEX IX_prj_Timesheet_WorkflowInstanceId ON prj.Timesheet (WorkflowInstanceId) WHERE WorkflowInstanceId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_Timesheet_DecidedBy' AND object_id = OBJECT_ID(N'prj.Timesheet'))
    CREATE NONCLUSTERED INDEX IX_prj_Timesheet_DecidedBy ON prj.Timesheet (DecidedBy) WHERE DecidedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_Timesheet_ReopenedBy' AND object_id = OBJECT_ID(N'prj.Timesheet'))
    CREATE NONCLUSTERED INDEX IX_prj_Timesheet_ReopenedBy ON prj.Timesheet (ReopenedBy) WHERE ReopenedBy IS NOT NULL;
GO

IF OBJECT_ID(N'prj.TimeEntry', N'U') IS NULL
CREATE TABLE prj.TimeEntry (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_prj_TimeEntry PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_prj_TimeEntry_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    TimesheetId bigint NOT NULL CONSTRAINT FK_prj_TimeEntry_TimesheetId FOREIGN KEY REFERENCES prj.Timesheet (Id),
    UserId bigint NOT NULL CONSTRAINT FK_prj_TimeEntry_UserId FOREIGN KEY REFERENCES core.AppUser (Id),
    TaskId bigint NOT NULL CONSTRAINT FK_prj_TimeEntry_TaskId FOREIGN KEY REFERENCES prj.ProjectTask (Id),
    -- the task's project (a task never moves to another project): kept for scope filters and reports
    ProjectId bigint NOT NULL CONSTRAINT FK_prj_TimeEntry_ProjectId FOREIGN KEY REFERENCES prj.Project (Id),
    WorkDate date NOT NULL,
    Hours decimal(5,2) NOT NULL,
    Note nvarchar(500) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_prj_TimeEntry_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy bigint NULL CONSTRAINT FK_prj_TimeEntry_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_prj_TimeEntry_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    RowVersion rowversion NOT NULL,
    -- quarter hours from 0.25 to 24
    CONSTRAINT CK_prj_TimeEntry_Hours CHECK (Hours >= 0.25 AND Hours <= 24 AND Hours * 4 = FLOOR(Hours * 4))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_prj_TimeEntry_SheetTaskDay' AND object_id = OBJECT_ID(N'prj.TimeEntry'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_prj_TimeEntry_SheetTaskDay ON prj.TimeEntry (TimesheetId, TaskId, WorkDate);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_TimeEntry_UserDay' AND object_id = OBJECT_ID(N'prj.TimeEntry'))
    CREATE NONCLUSTERED INDEX IX_prj_TimeEntry_UserDay ON prj.TimeEntry (UserId, WorkDate) INCLUDE (Hours, ProjectId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_TimeEntry_ProjectDay' AND object_id = OBJECT_ID(N'prj.TimeEntry'))
    CREATE NONCLUSTERED INDEX IX_prj_TimeEntry_ProjectDay ON prj.TimeEntry (ProjectId, WorkDate) INCLUDE (Hours, UserId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_TimeEntry_TaskId' AND object_id = OBJECT_ID(N'prj.TimeEntry'))
    CREATE NONCLUSTERED INDEX IX_prj_TimeEntry_TaskId ON prj.TimeEntry (TaskId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_TimeEntry_TenantId' AND object_id = OBJECT_ID(N'prj.TimeEntry'))
    CREATE NONCLUSTERED INDEX IX_prj_TimeEntry_TenantId ON prj.TimeEntry (TenantId);
GO

-- ---- Report Studio source -------------------------------------------------------------------------------------------------------------
CREATE OR ALTER VIEW rpt.vw_TimeEntry AS
SELECT e.TenantId, s.CompanyId, e.ProjectId, p.ProjectCode, p.ProjectName, t.TaskNo, t.Title AS TaskTitle, u.FullName AS PersonName,
       h.EmployeeCode, d.DepartmentName, e.WorkDate, s.WeekStart, e.Hours, s.Status AS SheetStatus,
       CAST(CASE WHEN s.Status = N'APPROVED' THEN 1 ELSE 0 END AS bit) AS IsApproved
FROM prj.TimeEntry e
JOIN prj.Timesheet s ON s.Id = e.TimesheetId
JOIN prj.Project p ON p.Id = e.ProjectId
JOIN prj.ProjectTask t ON t.Id = e.TaskId
JOIN core.AppUser u ON u.Id = e.UserId
LEFT JOIN core.HrEmployee h ON h.TenantId = u.TenantId AND h.UserId = u.Id
LEFT JOIN core.Department d ON d.Id = u.DepartmentId
WHERE p.IsDeleted = 0;
GO
IF DATABASE_PRINCIPAL_ID(N'conbase_report_reader') IS NOT NULL GRANT SELECT ON rpt.vw_TimeEntry TO conbase_report_reader;
GO
MERGE rpt.DataSource AS t
USING (VALUES (N'TIMESHEET', N'Giờ công', N'rpt.vw_TimeEntry', N'prj', N'prj.time.view', 50000))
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
 (N'TIMESHEET', N'projectCode', N'ProjectCode', N'Mã dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 1),
 (N'TIMESHEET', N'projectName', N'ProjectName', N'Tên dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 2),
 (N'TIMESHEET', N'taskNo', N'TaskNo', N'Mã công việc', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 3),
 (N'TIMESHEET', N'taskTitle', N'TaskTitle', N'Tên công việc', N'STRING', N'COUNT', 1, 1, 4),
 (N'TIMESHEET', N'personName', N'PersonName', N'Người ghi giờ', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 5),
 (N'TIMESHEET', N'employeeCode', N'EmployeeCode', N'Mã nhân viên (HrOnline)', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 6),
 (N'TIMESHEET', N'departmentName', N'DepartmentName', N'Phòng ban', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 7),
 (N'TIMESHEET', N'workDate', N'WorkDate', N'Ngày làm', N'DATE', N'MIN,MAX,COUNT', 1, 1, 8),
 (N'TIMESHEET', N'weekStart', N'WeekStart', N'Tuần (thứ Hai)', N'DATE', N'MIN,MAX,COUNT', 1, 1, 9),
 (N'TIMESHEET', N'hours', N'Hours', N'Số giờ', N'NUMBER', N'SUM,AVG,MIN,MAX', 1, 0, 10),
 (N'TIMESHEET', N'sheetStatus', N'SheetStatus', N'Trạng thái bảng giờ', N'STRING', N'COUNT', 1, 1, 11),
 (N'TIMESHEET', N'isApproved', N'IsApproved', N'Đã duyệt', N'BOOL', N'', 1, 1, 12);
MERGE rpt.DataSourceField AS t
USING (SELECT d.Id AS DataSourceId, f.* FROM @f f JOIN rpt.DataSource d ON d.SourceCode = f.SourceCode) AS s
ON t.DataSourceId = s.DataSourceId AND t.FieldCode = s.FieldCode
WHEN MATCHED THEN UPDATE SET ColumnName = s.ColumnName, DisplayName = s.DisplayName, DataType = s.DataType, IsFilterable = s.Filterable,
    IsGroupable = s.Groupable, AllowedAggregates = s.Aggs, SortOrder = s.SortOrder
WHEN NOT MATCHED THEN INSERT (DataSourceId, FieldCode, ColumnName, DisplayName, DataType, IsFilterable, IsGroupable, AllowedAggregates, SortOrder)
    VALUES (s.DataSourceId, s.FieldCode, s.ColumnName, s.DisplayName, s.DataType, s.Filterable, s.Groupable, s.Aggs, s.SortOrder);
GO
UPDATE d SET Description = N'Giờ công do từng người tự ghi theo công việc và ngày (Bảng giờ công tuần, duyệt qua quy trình phê duyệt). Không phải chấm công, không phải chi phí lương.',
             EntityName = N'TimeEntry', Grain = N'Một dòng = số giờ của một người cho một công việc trong một ngày'
FROM rpt.DataSource d WHERE d.SourceCode = N'TIMESHEET';
GO
UPDATE f SET FieldRole = CASE
    WHEN f.DataType IN (N'NUMBER', N'MONEY') AND f.IsGroupable = 0 THEN N'MEASURE'
    WHEN f.IsGroupable = 1 AND f.DataType IN (N'STRING', N'DATE', N'DATETIME', N'BOOL') THEN N'DIMENSION'
    ELSE N'ATTRIBUTE' END
FROM rpt.DataSourceField f JOIN rpt.DataSource d ON d.Id = f.DataSourceId
WHERE d.SourceCode = N'TIMESHEET';
GO
INSERT rpt.DataSourceJoin (LeftSourceId, RightSourceId, LeftFieldId, RightFieldId, JoinType, Cardinality, Description, IsActive)
SELECT l.Id, r.Id, lf.Id, rf.Id, N'LEFT', N'MANY_TO_ONE', l.DisplayName + N' thuộc một dự án (theo mã dự án)', 1
FROM rpt.DataSource l
JOIN rpt.DataSourceField lf ON lf.DataSourceId = l.Id AND lf.FieldCode = N'projectCode'
JOIN rpt.DataSource r ON r.SourceCode = N'PROJECT'
JOIN rpt.DataSourceField rf ON rf.DataSourceId = r.Id AND rf.FieldCode = N'projectCode'
WHERE l.SourceCode = N'TIMESHEET'
  AND NOT EXISTS (SELECT 1 FROM rpt.DataSourceJoin j WHERE j.LeftSourceId = l.Id AND j.RightSourceId = r.Id);
GO
DECLARE @b TABLE (Dim nvarchar(50), Src nvarchar(50), KeyField nvarchar(50), LabelField nvarchar(50), Note nvarchar(255));
INSERT @b VALUES
 (N'PROJECT', N'TIMESHEET', N'projectCode', N'projectName', NULL),
 (N'TIME', N'TIMESHEET', N'workDate', NULL, N'Ngày làm');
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

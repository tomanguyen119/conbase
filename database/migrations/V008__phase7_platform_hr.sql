-- =============================================================================
-- CONBASE – V008 phase 7: platform administration & HrOnline integration
-- 1) Workflow escalation marker (a task is escalated at most once).
-- 2) HrOnline connector: endpoint settings (target company, leaver policy, last run), a read-only mirror of
--    HrOnline employees (HrOnline stays the single source of HR data – Conbase never edits these rows by hand),
--    and a log of every sync run.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'wf.WorkflowTask', N'EscalatedAt') IS NULL
    ALTER TABLE wf.WorkflowTask ADD EscalatedAt datetime2(3) NULL;
GO

IF COL_LENGTH(N'core.IntegrationEndpoint', N'CompanyId') IS NULL
    ALTER TABLE core.IntegrationEndpoint ADD
        CompanyId bigint NULL CONSTRAINT FK_core_IntegrationEndpoint_CompanyId REFERENCES core.Company(Id),
        AutoLockLeavers bit NOT NULL CONSTRAINT DF_core_IntegrationEndpoint_AutoLockLeavers DEFAULT (1),
        SyncIntervalMinutes int NULL,
        LastSyncAt datetime2(3) NULL,
        LastSyncStatus nvarchar(30) NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_core_IntegrationEndpoint_SyncInterval')
    ALTER TABLE core.IntegrationEndpoint ADD CONSTRAINT CK_core_IntegrationEndpoint_SyncInterval CHECK (SyncIntervalMinutes IS NULL OR SyncIntervalMinutes BETWEEN 15 AND 10080);
GO
-- one connector per external system and tenant
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_core_IntegrationEndpoint_System' AND object_id = OBJECT_ID(N'core.IntegrationEndpoint'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_core_IntegrationEndpoint_System ON core.IntegrationEndpoint (TenantId, SystemType) WHERE IsDeleted = 0 AND SystemType = N'HRONLINE';
GO

IF OBJECT_ID(N'core.HrEmployee', N'U') IS NULL
CREATE TABLE core.HrEmployee (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_core_HrEmployee PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_core_HrEmployee_TenantId REFERENCES core.Tenant(Id),
    EmployeeRef nvarchar(100) NOT NULL,
    EmployeeCode nvarchar(50) NULL,
    FullName nvarchar(150) NOT NULL,
    Email nvarchar(255) NULL,
    Phone nvarchar(30) NULL,
    DepartmentRef nvarchar(100) NULL,
    JobTitle nvarchar(150) NULL,
    Status nvarchar(30) NOT NULL,
    TerminationDate date NULL,
    UserId bigint NULL CONSTRAINT FK_core_HrEmployee_UserId REFERENCES core.AppUser(Id),
    FirstSyncedAt datetime2(3) NOT NULL CONSTRAINT DF_core_HrEmployee_FirstSyncedAt DEFAULT (sysutcdatetime()),
    LastSyncedAt datetime2(3) NOT NULL CONSTRAINT DF_core_HrEmployee_LastSyncedAt DEFAULT (sysutcdatetime()),
    CONSTRAINT CK_core_HrEmployee_Status CHECK (Status IN (N'ACTIVE', N'ON_LEAVE', N'TERMINATED'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_core_HrEmployee_Ref' AND object_id = OBJECT_ID(N'core.HrEmployee'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_core_HrEmployee_Ref ON core.HrEmployee (TenantId, EmployeeRef);
GO
-- a Conbase account is linked to at most one HrOnline employee
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_core_HrEmployee_User' AND object_id = OBJECT_ID(N'core.HrEmployee'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_core_HrEmployee_User ON core.HrEmployee (TenantId, UserId) WHERE UserId IS NOT NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_core_AppUser_HrRef' AND object_id = OBJECT_ID(N'core.AppUser'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_core_AppUser_HrRef ON core.AppUser (TenantId, HrOnlineEmployeeRef) WHERE HrOnlineEmployeeRef IS NOT NULL AND IsDeleted = 0;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_core_Department_HrRef' AND object_id = OBJECT_ID(N'core.Department'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_core_Department_HrRef ON core.Department (CompanyId, HrOnlineRef) WHERE HrOnlineRef IS NOT NULL AND IsDeleted = 0;
GO

IF OBJECT_ID(N'core.IntegrationSyncRun', N'U') IS NULL
CREATE TABLE core.IntegrationSyncRun (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_core_IntegrationSyncRun PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_core_IntegrationSyncRun_TenantId REFERENCES core.Tenant(Id),
    EndpointId bigint NOT NULL CONSTRAINT FK_core_IntegrationSyncRun_EndpointId REFERENCES core.IntegrationEndpoint(Id),
    SyncKind nvarchar(30) NOT NULL,
    TriggerType nvarchar(30) NOT NULL,
    StartedAt datetime2(3) NOT NULL,
    FinishedAt datetime2(3) NULL,
    Status nvarchar(30) NOT NULL,
    StatsJson nvarchar(max) NULL,
    Message nvarchar(2000) NULL,
    TriggeredBy bigint NULL CONSTRAINT FK_core_IntegrationSyncRun_TriggeredBy REFERENCES core.AppUser(Id),
    CONSTRAINT CK_core_IntegrationSyncRun_Kind CHECK (SyncKind IN (N'DIRECTORY', N'LABOR_COST', N'TEST')),
    CONSTRAINT CK_core_IntegrationSyncRun_Trigger CHECK (TriggerType IN (N'MANUAL', N'SCHEDULE')),
    CONSTRAINT CK_core_IntegrationSyncRun_Status CHECK (Status IN (N'RUNNING', N'SUCCESS', N'PARTIAL', N'FAILED'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_IntegrationSyncRun_Endpoint' AND object_id = OBJECT_ID(N'core.IntegrationSyncRun'))
    CREATE NONCLUSTERED INDEX IX_core_IntegrationSyncRun_Endpoint ON core.IntegrationSyncRun (EndpointId, Id DESC);
GO
-- every FK column leads an index (schema guard): lookups/deletes of AppUser must not scan these tables
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_HrEmployee_UserId' AND object_id = OBJECT_ID(N'core.HrEmployee'))
    CREATE NONCLUSTERED INDEX IX_core_HrEmployee_UserId ON core.HrEmployee (UserId) WHERE UserId IS NOT NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_IntegrationSyncRun_TriggeredBy' AND object_id = OBJECT_ID(N'core.IntegrationSyncRun'))
    CREATE NONCLUSTERED INDEX IX_core_IntegrationSyncRun_TriggeredBy ON core.IntegrationSyncRun (TriggeredBy) WHERE TriggeredBy IS NOT NULL;
GO

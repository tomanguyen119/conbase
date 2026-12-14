-- Report Studio Phase 6: scheduling, distribution and the export engine (Excel, Excel on an uploaded template, PDF, CSV) in the background.
-- A scheduled or requested export is ALWAYS produced as the person who receives it: the background worker runs the report under that user's
-- identity (rights and project scope read from the database at run time), so a file never holds more than its recipient may see. Recipients are
-- system users only (no free e-mail address); e-mails carry a link, never the data, and the file is downloadable only by that user.
IF OBJECT_ID(N'rpt.ReportSchedule', N'U') IS NULL
CREATE TABLE rpt.ReportSchedule (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_rpt_ReportSchedule PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL,
    CompanyId bigint NOT NULL,
    OwnerUserId bigint NOT NULL,
    ReportId bigint NOT NULL,
    ScheduleName nvarchar(200) NOT NULL,
    Format nvarchar(20) NOT NULL,              -- XLSX · XLSX_TEMPLATE · PDF · CSV
    TemplateId bigint NULL,                    -- XLSX_TEMPLATE: rpt.ReportTemplate of the owner
    ParametersJson nvarchar(max) NULL,
    Frequency nvarchar(10) NOT NULL,           -- DAILY · WEEKLY · MONTHLY (Vietnam time, UTC+7)
    TimeOfDay time(0) NOT NULL,
    DayOfWeek tinyint NULL,                    -- WEEKLY: 1 = Monday … 7 = Sunday
    DayOfMonth tinyint NULL,                   -- MONTHLY: 1 … 28
    DeliverEmail bit NOT NULL CONSTRAINT DF_rpt_ReportSchedule_DeliverEmail DEFAULT (0),
    IsActive bit NOT NULL CONSTRAINT DF_rpt_ReportSchedule_IsActive DEFAULT (1),
    NextRunAt datetime2(0) NULL,
    LastRunAt datetime2(0) NULL,
    LastStatus nvarchar(20) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_rpt_ReportSchedule_CreatedAt DEFAULT (sysutcdatetime()),
    UpdatedAt datetime2(3) NULL,
    IsDeleted bit NOT NULL CONSTRAINT DF_rpt_ReportSchedule_IsDeleted DEFAULT (0),
    RowVersion rowversion NOT NULL,
    CONSTRAINT FK_rpt_ReportSchedule_Tenant FOREIGN KEY (TenantId) REFERENCES core.Tenant (Id),
    CONSTRAINT FK_rpt_ReportSchedule_Owner FOREIGN KEY (OwnerUserId) REFERENCES core.AppUser (Id),
    CONSTRAINT FK_rpt_ReportSchedule_Report FOREIGN KEY (ReportId) REFERENCES rpt.Report (Id),
    CONSTRAINT FK_rpt_ReportSchedule_Template FOREIGN KEY (TemplateId) REFERENCES rpt.ReportTemplate (Id),
    CONSTRAINT CK_rpt_ReportSchedule_Format CHECK (Format IN (N'XLSX', N'XLSX_TEMPLATE', N'PDF', N'CSV')),
    CONSTRAINT CK_rpt_ReportSchedule_TemplateFmt CHECK ((Format = N'XLSX_TEMPLATE' AND TemplateId IS NOT NULL) OR (Format <> N'XLSX_TEMPLATE' AND TemplateId IS NULL)),
    CONSTRAINT CK_rpt_ReportSchedule_Frequency CHECK (Frequency IN (N'DAILY', N'WEEKLY', N'MONTHLY')),
    CONSTRAINT CK_rpt_ReportSchedule_Dow CHECK (DayOfWeek IS NULL OR DayOfWeek BETWEEN 1 AND 7),
    CONSTRAINT CK_rpt_ReportSchedule_Dom CHECK (DayOfMonth IS NULL OR DayOfMonth BETWEEN 1 AND 28),
    CONSTRAINT CK_rpt_ReportSchedule_Status CHECK (LastStatus IS NULL OR LastStatus IN (N'DONE', N'PARTIAL', N'FAILED'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_ReportSchedule_Due' AND object_id = OBJECT_ID(N'rpt.ReportSchedule'))
    CREATE NONCLUSTERED INDEX IX_rpt_ReportSchedule_Due ON rpt.ReportSchedule (NextRunAt) INCLUDE (IsActive, IsDeleted);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_ReportSchedule_Owner' AND object_id = OBJECT_ID(N'rpt.ReportSchedule'))
    CREATE NONCLUSTERED INDEX IX_rpt_ReportSchedule_Owner ON rpt.ReportSchedule (OwnerUserId, IsDeleted);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_ReportSchedule_Report' AND object_id = OBJECT_ID(N'rpt.ReportSchedule'))
    CREATE NONCLUSTERED INDEX IX_rpt_ReportSchedule_Report ON rpt.ReportSchedule (ReportId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_ReportSchedule_TemplateId' AND object_id = OBJECT_ID(N'rpt.ReportSchedule'))
    CREATE NONCLUSTERED INDEX IX_rpt_ReportSchedule_TemplateId ON rpt.ReportSchedule (TemplateId);
GO

IF OBJECT_ID(N'rpt.ScheduleRecipient', N'U') IS NULL
CREATE TABLE rpt.ScheduleRecipient (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_rpt_ScheduleRecipient PRIMARY KEY CLUSTERED,
    ScheduleId bigint NOT NULL,
    UserId bigint NOT NULL,
    CONSTRAINT FK_rpt_ScheduleRecipient_Schedule FOREIGN KEY (ScheduleId) REFERENCES rpt.ReportSchedule (Id),
    CONSTRAINT FK_rpt_ScheduleRecipient_User FOREIGN KEY (UserId) REFERENCES core.AppUser (Id),
    CONSTRAINT UQ_rpt_ScheduleRecipient UNIQUE (ScheduleId, UserId)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_ScheduleRecipient_User' AND object_id = OBJECT_ID(N'rpt.ScheduleRecipient'))
    CREATE NONCLUSTERED INDEX IX_rpt_ScheduleRecipient_User ON rpt.ScheduleRecipient (UserId);
GO

IF OBJECT_ID(N'rpt.ScheduleRun', N'U') IS NULL
CREATE TABLE rpt.ScheduleRun (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_rpt_ScheduleRun PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL,
    ScheduleId bigint NOT NULL,
    TriggerKind nvarchar(10) NOT NULL,             -- SCHEDULE · MANUAL
    Status nvarchar(20) NOT NULL,              -- RUNNING · DONE · PARTIAL · FAILED
    Delivered int NOT NULL CONSTRAINT DF_rpt_ScheduleRun_Delivered DEFAULT (0),
    Denied int NOT NULL CONSTRAINT DF_rpt_ScheduleRun_Denied DEFAULT (0),
    Failed int NOT NULL CONSTRAINT DF_rpt_ScheduleRun_Failed DEFAULT (0),
    StartedAt datetime2(3) NOT NULL CONSTRAINT DF_rpt_ScheduleRun_StartedAt DEFAULT (sysutcdatetime()),
    FinishedAt datetime2(3) NULL,
    CONSTRAINT FK_rpt_ScheduleRun_Tenant FOREIGN KEY (TenantId) REFERENCES core.Tenant (Id),
    CONSTRAINT FK_rpt_ScheduleRun_Schedule FOREIGN KEY (ScheduleId) REFERENCES rpt.ReportSchedule (Id),
    CONSTRAINT CK_rpt_ScheduleRun_Trigger CHECK (TriggerKind IN (N'SCHEDULE', N'MANUAL')),
    CONSTRAINT CK_rpt_ScheduleRun_Status CHECK (Status IN (N'RUNNING', N'DONE', N'PARTIAL', N'FAILED'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_ScheduleRun_Schedule' AND object_id = OBJECT_ID(N'rpt.ScheduleRun'))
    CREATE NONCLUSTERED INDEX IX_rpt_ScheduleRun_Schedule ON rpt.ScheduleRun (ScheduleId, StartedAt DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_ScheduleRun_Open' AND object_id = OBJECT_ID(N'rpt.ScheduleRun'))
    CREATE NONCLUSTERED INDEX IX_rpt_ScheduleRun_Open ON rpt.ScheduleRun (Status) WHERE Status = N'RUNNING';
GO

IF OBJECT_ID(N'rpt.ExportJob', N'U') IS NULL
CREATE TABLE rpt.ExportJob (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_rpt_ExportJob PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL,
    CompanyId bigint NOT NULL,
    UserId bigint NOT NULL,                    -- the person the file is produced AS and FOR (only they can download it)
    ReportId bigint NOT NULL,
    ScheduleId bigint NULL,
    ScheduleRunId bigint NULL,
    Format nvarchar(20) NOT NULL,
    TemplateId bigint NULL,
    ParametersJson nvarchar(max) NULL,
    DeliverEmail bit NOT NULL CONSTRAINT DF_rpt_ExportJob_DeliverEmail DEFAULT (0),
    Status nvarchar(20) NOT NULL,              -- QUEUED · RUNNING · DONE · DENIED · FAILED
    Message nvarchar(1000) NULL,
    ReportName nvarchar(255) NULL,
    ReportVersion int NULL,
    FileName nvarchar(255) NULL,
    ContentType nvarchar(100) NULL,
    StorageKey nvarchar(400) NULL,
    FileSize bigint NULL,
    Sha256 char(64) NULL,
    DeniedSections int NOT NULL CONSTRAINT DF_rpt_ExportJob_DeniedSections DEFAULT (0),
    DownloadCount int NOT NULL CONSTRAINT DF_rpt_ExportJob_DownloadCount DEFAULT (0),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_rpt_ExportJob_CreatedAt DEFAULT (sysutcdatetime()),
    StartedAt datetime2(3) NULL,
    FinishedAt datetime2(3) NULL,
    ExpiresAt datetime2(3) NULL,
    CONSTRAINT FK_rpt_ExportJob_Tenant FOREIGN KEY (TenantId) REFERENCES core.Tenant (Id),
    CONSTRAINT FK_rpt_ExportJob_User FOREIGN KEY (UserId) REFERENCES core.AppUser (Id),
    CONSTRAINT FK_rpt_ExportJob_Report FOREIGN KEY (ReportId) REFERENCES rpt.Report (Id),
    CONSTRAINT FK_rpt_ExportJob_Schedule FOREIGN KEY (ScheduleId) REFERENCES rpt.ReportSchedule (Id),
    CONSTRAINT FK_rpt_ExportJob_Run FOREIGN KEY (ScheduleRunId) REFERENCES rpt.ScheduleRun (Id),
    CONSTRAINT FK_rpt_ExportJob_Template FOREIGN KEY (TemplateId) REFERENCES rpt.ReportTemplate (Id),
    CONSTRAINT CK_rpt_ExportJob_Format CHECK (Format IN (N'XLSX', N'XLSX_TEMPLATE', N'PDF', N'CSV')),
    CONSTRAINT CK_rpt_ExportJob_TemplateFmt CHECK ((Format = N'XLSX_TEMPLATE' AND TemplateId IS NOT NULL) OR (Format <> N'XLSX_TEMPLATE' AND TemplateId IS NULL)),
    CONSTRAINT CK_rpt_ExportJob_Status CHECK (Status IN (N'QUEUED', N'RUNNING', N'DONE', N'DENIED', N'FAILED')),
    CONSTRAINT CK_rpt_ExportJob_File CHECK (Status <> N'DONE' OR (StorageKey IS NOT NULL AND Sha256 IS NOT NULL))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_ExportJob_Queue' AND object_id = OBJECT_ID(N'rpt.ExportJob'))
    CREATE NONCLUSTERED INDEX IX_rpt_ExportJob_Queue ON rpt.ExportJob (Status, Id) WHERE Status IN (N'QUEUED', N'RUNNING');
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_ExportJob_User' AND object_id = OBJECT_ID(N'rpt.ExportJob'))
    CREATE NONCLUSTERED INDEX IX_rpt_ExportJob_User ON rpt.ExportJob (TenantId, UserId, CreatedAt DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_ExportJob_UserId' AND object_id = OBJECT_ID(N'rpt.ExportJob'))
    CREATE NONCLUSTERED INDEX IX_rpt_ExportJob_UserId ON rpt.ExportJob (UserId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_ExportJob_Report' AND object_id = OBJECT_ID(N'rpt.ExportJob'))
    CREATE NONCLUSTERED INDEX IX_rpt_ExportJob_Report ON rpt.ExportJob (ReportId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_ExportJob_Run' AND object_id = OBJECT_ID(N'rpt.ExportJob'))
    CREATE NONCLUSTERED INDEX IX_rpt_ExportJob_Run ON rpt.ExportJob (ScheduleRunId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_ExportJob_ScheduleId' AND object_id = OBJECT_ID(N'rpt.ExportJob'))
    CREATE NONCLUSTERED INDEX IX_rpt_ExportJob_ScheduleId ON rpt.ExportJob (ScheduleId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_ExportJob_TemplateId' AND object_id = OBJECT_ID(N'rpt.ExportJob'))
    CREATE NONCLUSTERED INDEX IX_rpt_ExportJob_TemplateId ON rpt.ExportJob (TemplateId);
GO

-- Security Phase 4: monitoring, alert handling and incident response.
--   * sec.SecurityAlert gains Occurrences/LastSeenAt: a repeated detection bumps the open alert instead of creating a new one (no alert storms)
--     and AcknowledgedBy/At so "who saw it first" is kept when the alert is later resolved by someone else.
--   * sec.SecurityIncident + sec.SecurityIncidentAlert + sec.SecurityIncidentLog: incident record, linked alerts, append-only timeline.
--   * indexes for the detection rules (failures per IP / per account in a short window).
-- Nothing here stores passwords, codes, tokens or secrets. Rollback: database/rollback/V028__security_monitoring.down.sql
IF COL_LENGTH(N'sec.SecurityAlert', N'Occurrences') IS NULL
    ALTER TABLE sec.SecurityAlert ADD Occurrences int NOT NULL CONSTRAINT DF_sec_SecurityAlert_Occurrences DEFAULT (1);
IF COL_LENGTH(N'sec.SecurityAlert', N'LastSeenAt') IS NULL
    ALTER TABLE sec.SecurityAlert ADD LastSeenAt datetime2(3) NULL;
IF COL_LENGTH(N'sec.SecurityAlert', N'AcknowledgedBy') IS NULL
    ALTER TABLE sec.SecurityAlert ADD AcknowledgedBy bigint NULL CONSTRAINT FK_sec_SecurityAlert_AckBy FOREIGN KEY REFERENCES core.AppUser (Id);
IF COL_LENGTH(N'sec.SecurityAlert', N'AcknowledgedAt') IS NULL
    ALTER TABLE sec.SecurityAlert ADD AcknowledgedAt datetime2(3) NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_SecurityAlert_AckBy' AND object_id = OBJECT_ID(N'sec.SecurityAlert'))
    CREATE NONCLUSTERED INDEX IX_sec_SecurityAlert_AckBy ON sec.SecurityAlert (AcknowledgedBy);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_SecurityEvent_TenantType' AND object_id = OBJECT_ID(N'sec.SecurityEvent'))
    CREATE NONCLUSTERED INDEX IX_sec_SecurityEvent_TenantType ON sec.SecurityEvent (TenantId, EventType, CreatedAt DESC) INCLUDE (UserId, Result, RiskLevel);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_LoginLog_TenantIp' AND object_id = OBJECT_ID(N'core.LoginLog'))
    CREATE NONCLUSTERED INDEX IX_core_LoginLog_TenantIp ON core.LoginLog (TenantId, IpAddress, CreatedAt) INCLUDE (UserName, IsSuccess, UserId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_LoginLog_UserTime' AND object_id = OBJECT_ID(N'core.LoginLog'))
    CREATE NONCLUSTERED INDEX IX_core_LoginLog_UserTime ON core.LoginLog (UserId, CreatedAt) INCLUDE (IsSuccess, IpAddress);
GO

IF OBJECT_ID(N'sec.SecurityIncident', N'U') IS NULL
CREATE TABLE sec.SecurityIncident (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_sec_SecurityIncident PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL,
    IncidentNo nvarchar(30) NOT NULL,                -- SC-2026-0001, numbered per tenant and year
    YearNo int NOT NULL,
    SeqNo int NOT NULL,
    Title nvarchar(300) NOT NULL,
    Severity nvarchar(10) NOT NULL,                  -- LOW · MEDIUM · HIGH · CRITICAL
    Category nvarchar(30) NOT NULL,
    Status nvarchar(12) NOT NULL CONSTRAINT DF_sec_SecurityIncident_Status DEFAULT (N'OPEN'),   -- OPEN · CONTAINED · RESOLVED · CLOSED
    Summary nvarchar(2000) NULL,
    OwnerId bigint NULL,
    DetectedAt datetime2(3) NOT NULL,
    ContainedAt datetime2(3) NULL,
    ResolvedAt datetime2(3) NULL,
    ClosedAt datetime2(3) NULL,
    Resolution nvarchar(2000) NULL,
    RootCause nvarchar(2000) NULL,
    LessonsLearned nvarchar(2000) NULL,
    CreatedBy bigint NOT NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_sec_SecurityIncident_CreatedAt DEFAULT (sysutcdatetime()),
    UpdatedBy bigint NULL,
    UpdatedAt datetime2(3) NOT NULL CONSTRAINT DF_sec_SecurityIncident_UpdatedAt DEFAULT (sysutcdatetime()),
    RowVer rowversion NOT NULL,
    CONSTRAINT FK_sec_SecurityIncident_Tenant FOREIGN KEY (TenantId) REFERENCES core.Tenant (Id),
    CONSTRAINT FK_sec_SecurityIncident_Owner FOREIGN KEY (OwnerId) REFERENCES core.AppUser (Id),
    CONSTRAINT FK_sec_SecurityIncident_CreatedBy FOREIGN KEY (CreatedBy) REFERENCES core.AppUser (Id),
    CONSTRAINT FK_sec_SecurityIncident_UpdatedBy FOREIGN KEY (UpdatedBy) REFERENCES core.AppUser (Id),
    CONSTRAINT UX_sec_SecurityIncident_No UNIQUE (TenantId, YearNo, SeqNo),
    CONSTRAINT CK_sec_SecurityIncident_Severity CHECK (Severity IN (N'LOW', N'MEDIUM', N'HIGH', N'CRITICAL')),
    CONSTRAINT CK_sec_SecurityIncident_Status CHECK (Status IN (N'OPEN', N'CONTAINED', N'RESOLVED', N'CLOSED')),
    CONSTRAINT CK_sec_SecurityIncident_Category CHECK (Category IN (N'ACCOUNT_COMPROMISE', N'BRUTE_FORCE', N'DATA_EXFILTRATION', N'PRIVILEGE_MISUSE',
        N'MALWARE', N'PHISHING', N'MISCONFIGURATION', N'LOST_DEVICE', N'OTHER')),
    CONSTRAINT CK_sec_SecurityIncident_Closed CHECK (Status <> N'CLOSED' OR (RootCause IS NOT NULL AND LessonsLearned IS NOT NULL AND Resolution IS NOT NULL))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_SecurityIncident_Tenant' AND object_id = OBJECT_ID(N'sec.SecurityIncident'))
    CREATE NONCLUSTERED INDEX IX_sec_SecurityIncident_Tenant ON sec.SecurityIncident (TenantId, Status, DetectedAt DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_SecurityIncident_Owner' AND object_id = OBJECT_ID(N'sec.SecurityIncident'))
    CREATE NONCLUSTERED INDEX IX_sec_SecurityIncident_Owner ON sec.SecurityIncident (OwnerId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_SecurityIncident_CreatedBy' AND object_id = OBJECT_ID(N'sec.SecurityIncident'))
    CREATE NONCLUSTERED INDEX IX_sec_SecurityIncident_CreatedBy ON sec.SecurityIncident (CreatedBy);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_SecurityIncident_UpdatedBy' AND object_id = OBJECT_ID(N'sec.SecurityIncident'))
    CREATE NONCLUSTERED INDEX IX_sec_SecurityIncident_UpdatedBy ON sec.SecurityIncident (UpdatedBy);
GO

-- an alert belongs to at most one incident
IF OBJECT_ID(N'sec.SecurityIncidentAlert', N'U') IS NULL
CREATE TABLE sec.SecurityIncidentAlert (
    IncidentId bigint NOT NULL,
    AlertId bigint NOT NULL,
    TenantId bigint NOT NULL,
    LinkedBy bigint NOT NULL,
    LinkedAt datetime2(3) NOT NULL CONSTRAINT DF_sec_SecurityIncidentAlert_LinkedAt DEFAULT (sysutcdatetime()),
    CONSTRAINT PK_sec_SecurityIncidentAlert PRIMARY KEY CLUSTERED (IncidentId, AlertId),
    CONSTRAINT UX_sec_SecurityIncidentAlert_Alert UNIQUE (AlertId),
    CONSTRAINT FK_sec_SecurityIncidentAlert_Incident FOREIGN KEY (IncidentId) REFERENCES sec.SecurityIncident (Id),
    CONSTRAINT FK_sec_SecurityIncidentAlert_Alert FOREIGN KEY (AlertId) REFERENCES sec.SecurityAlert (Id),
    CONSTRAINT FK_sec_SecurityIncidentAlert_Tenant FOREIGN KEY (TenantId) REFERENCES core.Tenant (Id),
    CONSTRAINT FK_sec_SecurityIncidentAlert_LinkedBy FOREIGN KEY (LinkedBy) REFERENCES core.AppUser (Id)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_SecurityIncidentAlert_Tenant' AND object_id = OBJECT_ID(N'sec.SecurityIncidentAlert'))
    CREATE NONCLUSTERED INDEX IX_sec_SecurityIncidentAlert_Tenant ON sec.SecurityIncidentAlert (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_SecurityIncidentAlert_LinkedBy' AND object_id = OBJECT_ID(N'sec.SecurityIncidentAlert'))
    CREATE NONCLUSTERED INDEX IX_sec_SecurityIncidentAlert_LinkedBy ON sec.SecurityIncidentAlert (LinkedBy);
GO

-- timeline: every status change, note and containment action, append-only for the application
IF OBJECT_ID(N'sec.SecurityIncidentLog', N'U') IS NULL
CREATE TABLE sec.SecurityIncidentLog (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_sec_SecurityIncidentLog PRIMARY KEY CLUSTERED,
    IncidentId bigint NOT NULL,
    TenantId bigint NOT NULL,
    Action nvarchar(30) NOT NULL,                   -- CREATED · STATUS · NOTE · LINK_ALERT · CONTAIN_REVOKE_SESSIONS · CONTAIN_RESET_MFA · CONTAIN_LOCK · UPDATED
    FromStatus nvarchar(12) NULL,
    ToStatus nvarchar(12) NULL,
    TargetUserId bigint NULL,
    Note nvarchar(2000) NULL,
    ByUser bigint NOT NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_sec_SecurityIncidentLog_CreatedAt DEFAULT (sysutcdatetime()),
    CONSTRAINT FK_sec_SecurityIncidentLog_Incident FOREIGN KEY (IncidentId) REFERENCES sec.SecurityIncident (Id),
    CONSTRAINT FK_sec_SecurityIncidentLog_Tenant FOREIGN KEY (TenantId) REFERENCES core.Tenant (Id),
    CONSTRAINT FK_sec_SecurityIncidentLog_Target FOREIGN KEY (TargetUserId) REFERENCES core.AppUser (Id),
    CONSTRAINT FK_sec_SecurityIncidentLog_By FOREIGN KEY (ByUser) REFERENCES core.AppUser (Id)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_SecurityIncidentLog_Incident' AND object_id = OBJECT_ID(N'sec.SecurityIncidentLog'))
    CREATE NONCLUSTERED INDEX IX_sec_SecurityIncidentLog_Incident ON sec.SecurityIncidentLog (IncidentId, Id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_SecurityIncidentLog_Tenant' AND object_id = OBJECT_ID(N'sec.SecurityIncidentLog'))
    CREATE NONCLUSTERED INDEX IX_sec_SecurityIncidentLog_Tenant ON sec.SecurityIncidentLog (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_SecurityIncidentLog_Target' AND object_id = OBJECT_ID(N'sec.SecurityIncidentLog'))
    CREATE NONCLUSTERED INDEX IX_sec_SecurityIncidentLog_Target ON sec.SecurityIncidentLog (TargetUserId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_SecurityIncidentLog_By' AND object_id = OBJECT_ID(N'sec.SecurityIncidentLog'))
    CREATE NONCLUSTERED INDEX IX_sec_SecurityIncidentLog_By ON sec.SecurityIncidentLog (ByUser);
GO
IF DATABASE_PRINCIPAL_ID(N'conbase_runtime') IS NOT NULL
    DENY UPDATE, DELETE ON OBJECT::sec.SecurityIncidentLog TO conbase_runtime;
GO

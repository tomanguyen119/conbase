-- =============================================================================
-- CONBASE – V018 strategic phase S9: Unified Intelligence (see docs/10-strategic-audit.md, §3.10)
-- A connecting layer over S1–S8. It never copies business data: every figure is recomputed from the module that owns it.
--   intel.ProjectRiskSnapshot – one risk assessment per project and day: overall level plus every factor (schedule, cost, cash, contract,
--                               field, client approvals) with its value, data kind (ACTUAL / FORECAST / INFERRED / CONFIRMED), source and time.
--                               Readers only see the factors their own permissions allow.
--   intel.RiskRefresh         – projects whose assessment must be recomputed because a business event touched them. One row per project
--                               (repeated events collapse), retried with back-off, parked as DEAD_LETTER after repeated failures.
--   intel.ConsumerCheckpoint  – last business event read by each internal consumer (read once, in order, never re-applied).
--   intel.Recommendation      – cross-module recommendations derived from combined risk factors (fingerprinted, never duplicated);
--                               people acknowledge or dismiss them, the system resolves them when the condition disappears.
--   intel.CommandLog          – history of the global AI command box (what was asked, how it was understood, which screen was opened).
--   ai.AutonomyPolicy         – autonomy matrix per tenant: the highest execution level allowed for an agent and/or a business domain / tool.
--                               The effective level of a tool call is the LOWER of the agent's level and every matching row.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF SCHEMA_ID(N'intel') IS NULL EXEC(N'CREATE SCHEMA intel AUTHORIZATION dbo');
GO

-- ------------------------------------------------------------------ risk snapshots
IF OBJECT_ID(N'intel.ProjectRiskSnapshot', N'U') IS NULL
CREATE TABLE intel.ProjectRiskSnapshot (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_intel_ProjectRiskSnapshot PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_intel_ProjectRiskSnapshot_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_intel_ProjectRiskSnapshot_CompanyId REFERENCES core.Company(Id),
    ProjectId bigint NOT NULL CONSTRAINT FK_intel_ProjectRiskSnapshot_ProjectId REFERENCES prj.Project(Id),
    SnapshotDate date NOT NULL,
    ComputedAt datetime2(3) NOT NULL,
    Source nvarchar(10) NOT NULL,
    OverallScore int NOT NULL,
    OverallLevel nvarchar(12) NOT NULL,
    AssessedFactors int NOT NULL,
    InsufficientFactors int NOT NULL,
    FactorsJson nvarchar(max) NOT NULL,
    CorrelationId nvarchar(64) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_intel_ProjectRiskSnapshot_CreatedAt DEFAULT (sysutcdatetime()),
    CONSTRAINT CK_intel_ProjectRiskSnapshot_Source CHECK (Source IN (N'SCHEDULED', N'EVENT', N'MANUAL')),
    CONSTRAINT CK_intel_ProjectRiskSnapshot_Level CHECK (OverallLevel IN (N'LOW', N'WATCH', N'HIGH', N'CRITICAL', N'UNKNOWN')),
    CONSTRAINT CK_intel_ProjectRiskSnapshot_Score CHECK (OverallScore BETWEEN 0 AND 100),
    CONSTRAINT CK_intel_ProjectRiskSnapshot_Json CHECK (ISJSON(FactorsJson) = 1)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_intel_ProjectRiskSnapshot_Day' AND object_id = OBJECT_ID(N'intel.ProjectRiskSnapshot'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_intel_ProjectRiskSnapshot_Day ON intel.ProjectRiskSnapshot (ProjectId, SnapshotDate);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_intel_ProjectRiskSnapshot_Company' AND object_id = OBJECT_ID(N'intel.ProjectRiskSnapshot'))
    CREATE NONCLUSTERED INDEX IX_intel_ProjectRiskSnapshot_Company ON intel.ProjectRiskSnapshot (TenantId, CompanyId, SnapshotDate DESC);
GO

-- ------------------------------------------------------------------ event-driven refresh queue
IF OBJECT_ID(N'intel.RiskRefresh', N'U') IS NULL
CREATE TABLE intel.RiskRefresh (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_intel_RiskRefresh PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_intel_RiskRefresh_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_intel_RiskRefresh_CompanyId REFERENCES core.Company(Id),
    ProjectId bigint NOT NULL CONSTRAINT FK_intel_RiskRefresh_ProjectId REFERENCES prj.Project(Id),
    Reason nvarchar(80) NOT NULL,
    LastEventId bigint NULL,
    EventCount int NOT NULL CONSTRAINT DF_intel_RiskRefresh_EventCount DEFAULT (1),
    CorrelationId nvarchar(64) NULL,
    RequestedAt datetime2(3) NOT NULL,
    Status nvarchar(12) NOT NULL CONSTRAINT DF_intel_RiskRefresh_Status DEFAULT (N'PENDING'),
    Attempts int NOT NULL CONSTRAINT DF_intel_RiskRefresh_Attempts DEFAULT (0),
    NextAttemptAt datetime2(3) NULL,
    LastError nvarchar(2000) NULL,
    UpdatedAt datetime2(3) NULL,
    CONSTRAINT CK_intel_RiskRefresh_Status CHECK (Status IN (N'PENDING', N'DEAD_LETTER'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_intel_RiskRefresh_Project' AND object_id = OBJECT_ID(N'intel.RiskRefresh'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_intel_RiskRefresh_Project ON intel.RiskRefresh (ProjectId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_intel_RiskRefresh_Due' AND object_id = OBJECT_ID(N'intel.RiskRefresh'))
    CREATE NONCLUSTERED INDEX IX_intel_RiskRefresh_Due ON intel.RiskRefresh (Status, NextAttemptAt, Id);
GO

IF OBJECT_ID(N'intel.ConsumerCheckpoint', N'U') IS NULL
CREATE TABLE intel.ConsumerCheckpoint (
    ConsumerCode nvarchar(50) NOT NULL CONSTRAINT PK_intel_ConsumerCheckpoint PRIMARY KEY CLUSTERED,
    LastEventId bigint NOT NULL,
    UpdatedAt datetime2(3) NOT NULL
);
GO

-- ------------------------------------------------------------------ cross-module recommendations
IF OBJECT_ID(N'intel.Recommendation', N'U') IS NULL
CREATE TABLE intel.Recommendation (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_intel_Recommendation PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_intel_Recommendation_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_intel_Recommendation_CompanyId REFERENCES core.Company(Id),
    ProjectId bigint NOT NULL CONSTRAINT FK_intel_Recommendation_ProjectId REFERENCES prj.Project(Id),
    RuleCode nvarchar(40) NOT NULL,
    Fingerprint nvarchar(120) NOT NULL,
    Severity nvarchar(10) NOT NULL,
    Title nvarchar(255) NOT NULL,
    Explanation nvarchar(2000) NOT NULL,
    ActionText nvarchar(1000) NOT NULL,
    ActionRoute nvarchar(300) NULL,
    Domains nvarchar(200) NOT NULL,
    EvidenceJson nvarchar(max) NOT NULL,
    Status nvarchar(12) NOT NULL CONSTRAINT DF_intel_Recommendation_Status DEFAULT (N'OPEN'),
    FirstDetectedAt datetime2(3) NOT NULL,
    LastDetectedAt datetime2(3) NOT NULL,
    DecidedAt datetime2(3) NULL,
    DecidedBy bigint NULL CONSTRAINT FK_intel_Recommendation_DecidedBy REFERENCES core.AppUser(Id),
    DecisionNote nvarchar(1000) NULL,
    ResolvedAt datetime2(3) NULL,
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_intel_Recommendation_Status CHECK (Status IN (N'OPEN', N'ACKNOWLEDGED', N'DISMISSED', N'RESOLVED')),
    CONSTRAINT CK_intel_Recommendation_Severity CHECK (Severity IN (N'LOW', N'MEDIUM', N'HIGH')),
    CONSTRAINT CK_intel_Recommendation_Decided CHECK (Status NOT IN (N'ACKNOWLEDGED', N'DISMISSED') OR (DecidedAt IS NOT NULL AND DecidedBy IS NOT NULL)),
    CONSTRAINT CK_intel_Recommendation_Json CHECK (ISJSON(EvidenceJson) = 1)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_intel_Recommendation_Fingerprint' AND object_id = OBJECT_ID(N'intel.Recommendation'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_intel_Recommendation_Fingerprint ON intel.Recommendation (ProjectId, Fingerprint);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_intel_Recommendation_Company' AND object_id = OBJECT_ID(N'intel.Recommendation'))
    CREATE NONCLUSTERED INDEX IX_intel_Recommendation_Company ON intel.Recommendation (TenantId, CompanyId, Status, LastDetectedAt DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_intel_Recommendation_DecidedBy' AND object_id = OBJECT_ID(N'intel.Recommendation'))
    CREATE NONCLUSTERED INDEX IX_intel_Recommendation_DecidedBy ON intel.Recommendation (DecidedBy) WHERE DecidedBy IS NOT NULL;
GO

-- ------------------------------------------------------------------ global command history
IF OBJECT_ID(N'intel.CommandLog', N'U') IS NULL
CREATE TABLE intel.CommandLog (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_intel_CommandLog PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_intel_CommandLog_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_intel_CommandLog_CompanyId REFERENCES core.Company(Id),
    UserId bigint NOT NULL CONSTRAINT FK_intel_CommandLog_UserId REFERENCES core.AppUser(Id),
    CommandText nvarchar(500) NOT NULL,
    Intent nvarchar(30) NOT NULL,
    ProjectId bigint NULL CONSTRAINT FK_intel_CommandLog_ProjectId REFERENCES prj.Project(Id),
    Route nvarchar(300) NULL,
    Outcome nvarchar(20) NOT NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_intel_CommandLog_CreatedAt DEFAULT (sysutcdatetime()),
    CONSTRAINT CK_intel_CommandLog_Outcome CHECK (Outcome IN (N'ANSWERED', N'NAVIGATED', N'NEEDS_PROJECT', N'AMBIGUOUS', N'FORBIDDEN', N'UNKNOWN'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_intel_CommandLog_UserId' AND object_id = OBJECT_ID(N'intel.CommandLog'))
    CREATE NONCLUSTERED INDEX IX_intel_CommandLog_UserId ON intel.CommandLog (UserId, Id DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_intel_CommandLog_ProjectId' AND object_id = OBJECT_ID(N'intel.CommandLog'))
    CREATE NONCLUSTERED INDEX IX_intel_CommandLog_ProjectId ON intel.CommandLog (ProjectId) WHERE ProjectId IS NOT NULL;
GO

-- ------------------------------------------------------------------ autonomy matrix
IF OBJECT_ID(N'ai.AutonomyPolicy', N'U') IS NULL
CREATE TABLE ai.AutonomyPolicy (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ai_AutonomyPolicy PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_ai_AutonomyPolicy_TenantId REFERENCES core.Tenant(Id),
    AgentId bigint NULL CONSTRAINT FK_ai_AutonomyPolicy_AgentId REFERENCES ai.Agent(Id),
    Domain nvarchar(30) NULL,
    ToolCode nvarchar(80) NULL,
    MaxLevel nvarchar(10) NOT NULL,
    Note nvarchar(500) NULL,
    IsActive bit NOT NULL CONSTRAINT DF_ai_AutonomyPolicy_IsActive DEFAULT (1),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_ai_AutonomyPolicy_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NOT NULL CONSTRAINT FK_ai_AutonomyPolicy_CreatedBy REFERENCES core.AppUser(Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_ai_AutonomyPolicy_UpdatedBy REFERENCES core.AppUser(Id),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_ai_AutonomyPolicy_Level CHECK (MaxLevel IN (N'OBSERVE', N'RECOMMEND', N'PROPOSE', N'EXECUTE')),
    CONSTRAINT CK_ai_AutonomyPolicy_Target CHECK (AgentId IS NOT NULL OR Domain IS NOT NULL OR ToolCode IS NOT NULL)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_AutonomyPolicy_AgentId' AND object_id = OBJECT_ID(N'ai.AutonomyPolicy'))
    CREATE NONCLUSTERED INDEX IX_ai_AutonomyPolicy_AgentId ON ai.AutonomyPolicy (AgentId) WHERE AgentId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_AutonomyPolicy_Tenant' AND object_id = OBJECT_ID(N'ai.AutonomyPolicy'))
    CREATE NONCLUSTERED INDEX IX_ai_AutonomyPolicy_Tenant ON ai.AutonomyPolicy (TenantId, IsActive);
-- one active rule per (agent, domain, tool) combination
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_ai_AutonomyPolicy_Target' AND object_id = OBJECT_ID(N'ai.AutonomyPolicy'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_ai_AutonomyPolicy_Target ON ai.AutonomyPolicy (TenantId, AgentId, Domain, ToolCode) WHERE IsActive = 1;
GO

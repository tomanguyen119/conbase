-- =============================================================================
-- CONBASE – V009 phase 8: AI OS (see docs/09-ai-os-architecture.md)
-- Agent registry (agents, immutable versions, event subscriptions), automation workflows, execution (runs, steps,
-- tool executions), tool registry (code catalogue + tenant settings), business event bus (outbox), agent memory,
-- knowledge base, kill switch, evaluation suites and an LLM response cache. Proposals from agents reuse
-- ai.ActionProposal (Human Approval Center); usage is attributed to agent / run / project / department.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- ------------------------------------------------------------------ gateway: model tiers per provider
IF COL_LENGTH(N'ai.Provider', N'SmallModel') IS NULL
    ALTER TABLE ai.Provider ADD SmallModel nvarchar(100) NULL, LargeModel nvarchar(100) NULL;
GO

-- ------------------------------------------------------------------ settings (kill switch)
IF OBJECT_ID(N'ai.Setting', N'U') IS NULL
CREATE TABLE ai.Setting (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ai_Setting PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_ai_Setting_TenantId REFERENCES core.Tenant(Id),
    KillSwitch bit NOT NULL CONSTRAINT DF_ai_Setting_KillSwitch DEFAULT (0),
    KillSwitchReason nvarchar(500) NULL,
    KillSwitchAt datetime2(3) NULL,
    KillSwitchBy bigint NULL CONSTRAINT FK_ai_Setting_KillSwitchBy REFERENCES core.AppUser(Id),
    UpdatedAt datetime2(3) NULL,
    CONSTRAINT UQ_ai_Setting_Tenant UNIQUE (TenantId),
    CONSTRAINT CK_ai_Setting_Reason CHECK (KillSwitch = 0 OR KillSwitchReason IS NOT NULL)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_Setting_KillSwitchBy' AND object_id = OBJECT_ID(N'ai.Setting'))
    CREATE NONCLUSTERED INDEX IX_ai_Setting_KillSwitchBy ON ai.Setting (KillSwitchBy);
GO

-- ------------------------------------------------------------------ agent registry
IF OBJECT_ID(N'ai.Agent', N'U') IS NULL
CREATE TABLE ai.Agent (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ai_Agent PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_ai_Agent_TenantId REFERENCES core.Tenant(Id),
    AgentCode nvarchar(50) NOT NULL,
    AgentName nvarchar(150) NOT NULL,
    Description nvarchar(1000) NULL,
    BusinessDomain nvarchar(30) NOT NULL,
    IdentityUserId bigint NOT NULL CONSTRAINT FK_ai_Agent_IdentityUserId REFERENCES core.AppUser(Id),
    OwnerDepartmentId bigint NULL CONSTRAINT FK_ai_Agent_OwnerDepartmentId REFERENCES core.Department(Id),
    CurrentVersionId bigint NULL,
    ExecutionLevel nvarchar(20) NOT NULL CONSTRAINT DF_ai_Agent_ExecutionLevel DEFAULT (N'OBSERVE'),
    Status nvarchar(20) NOT NULL CONSTRAINT DF_ai_Agent_Status DEFAULT (N'DRAFT'),
    StatusReason nvarchar(500) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_ai_Agent_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL,
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL,
    IsDeleted bit NOT NULL CONSTRAINT DF_ai_Agent_IsDeleted DEFAULT (0),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_ai_Agent_Domain CHECK (BusinessDomain IN (N'PROCUREMENT', N'MATERIAL', N'FINANCE', N'SUPPLIER', N'DATA', N'WORKFLOW', N'DOCUMENT', N'PROJECT', N'CONTRACT', N'GENERAL')),
    CONSTRAINT CK_ai_Agent_Level CHECK (ExecutionLevel IN (N'OBSERVE', N'RECOMMEND', N'PROPOSE', N'EXECUTE')),
    CONSTRAINT CK_ai_Agent_Status CHECK (Status IN (N'DRAFT', N'ACTIVE', N'PAUSED', N'RETIRED'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ai_Agent_Code' AND object_id = OBJECT_ID(N'ai.Agent'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_ai_Agent_Code ON ai.Agent (TenantId, AgentCode) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ai_Agent_Identity' AND object_id = OBJECT_ID(N'ai.Agent'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_ai_Agent_Identity ON ai.Agent (IdentityUserId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_Agent_OwnerDepartmentId' AND object_id = OBJECT_ID(N'ai.Agent'))
    CREATE NONCLUSTERED INDEX IX_ai_Agent_OwnerDepartmentId ON ai.Agent (OwnerDepartmentId);
GO

IF OBJECT_ID(N'ai.AgentVersion', N'U') IS NULL
CREATE TABLE ai.AgentVersion (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ai_AgentVersion PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_ai_AgentVersion_TenantId REFERENCES core.Tenant(Id),
    AgentId bigint NOT NULL CONSTRAINT FK_ai_AgentVersion_AgentId REFERENCES ai.Agent(Id),
    VersionNo int NOT NULL,
    SystemInstructions nvarchar(max) NOT NULL,
    ProviderId bigint NULL CONSTRAINT FK_ai_AgentVersion_ProviderId REFERENCES ai.Provider(Id),
    ModelTier nvarchar(20) NOT NULL CONSTRAINT DF_ai_AgentVersion_ModelTier DEFAULT (N'STANDARD'),
    ModelOverride nvarchar(100) NULL,
    AllowedToolsJson nvarchar(max) NOT NULL,
    AllowedDelegatesJson nvarchar(max) NULL,
    ApprovalRulesJson nvarchar(max) NULL,
    MaxSteps int NOT NULL CONSTRAINT DF_ai_AgentVersion_MaxSteps DEFAULT (8),
    MaxToolCalls int NOT NULL CONSTRAINT DF_ai_AgentVersion_MaxToolCalls DEFAULT (20),
    TimeoutSeconds int NOT NULL CONSTRAINT DF_ai_AgentVersion_TimeoutSeconds DEFAULT (300),
    MaxRunsPerHour int NOT NULL CONSTRAINT DF_ai_AgentVersion_MaxRunsPerHour DEFAULT (30),
    MonthlyTokenLimit bigint NULL,
    MonthlyCostLimit decimal(19,4) NULL,
    MemoryEnabled bit NOT NULL CONSTRAINT DF_ai_AgentVersion_MemoryEnabled DEFAULT (0),
    MemoryRetentionDays int NOT NULL CONSTRAINT DF_ai_AgentVersion_MemoryRetentionDays DEFAULT (90),
    MinEvalAccuracy decimal(5,4) NOT NULL CONSTRAINT DF_ai_AgentVersion_MinEvalAccuracy DEFAULT (0.9),
    MinToolSuccess decimal(5,4) NOT NULL CONSTRAINT DF_ai_AgentVersion_MinToolSuccess DEFAULT (0.95),
    MaxHallucinationRate decimal(5,4) NOT NULL CONSTRAINT DF_ai_AgentVersion_MaxHallucinationRate DEFAULT (0.02),
    MinEvalCases int NOT NULL CONSTRAINT DF_ai_AgentVersion_MinEvalCases DEFAULT (5),
    ChangeNote nvarchar(500) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_ai_AgentVersion_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL,
    CONSTRAINT UQ_ai_AgentVersion_No UNIQUE (AgentId, VersionNo),
    CONSTRAINT CK_ai_AgentVersion_Tier CHECK (ModelTier IN (N'SMALL', N'STANDARD', N'LARGE')),
    CONSTRAINT CK_ai_AgentVersion_Limits CHECK (MaxSteps BETWEEN 1 AND 30 AND MaxToolCalls BETWEEN 1 AND 100 AND TimeoutSeconds BETWEEN 10 AND 3600
        AND MaxRunsPerHour BETWEEN 1 AND 1000 AND MemoryRetentionDays BETWEEN 1 AND 3650 AND MinEvalCases BETWEEN 1 AND 1000
        AND MinEvalAccuracy BETWEEN 0 AND 1 AND MinToolSuccess BETWEEN 0 AND 1 AND MaxHallucinationRate BETWEEN 0 AND 1)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_AgentVersion_ProviderId' AND object_id = OBJECT_ID(N'ai.AgentVersion'))
    CREATE NONCLUSTERED INDEX IX_ai_AgentVersion_ProviderId ON ai.AgentVersion (ProviderId);
GO
IF OBJECT_ID(N'ai.FK_ai_Agent_CurrentVersionId', N'F') IS NULL
    ALTER TABLE ai.Agent ADD CONSTRAINT FK_ai_Agent_CurrentVersionId FOREIGN KEY (CurrentVersionId) REFERENCES ai.AgentVersion(Id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_Agent_CurrentVersionId' AND object_id = OBJECT_ID(N'ai.Agent'))
    CREATE NONCLUSTERED INDEX IX_ai_Agent_CurrentVersionId ON ai.Agent (CurrentVersionId);
GO

-- ------------------------------------------------------------------ automation workflows
IF OBJECT_ID(N'ai.AutomationWorkflow', N'U') IS NULL
CREATE TABLE ai.AutomationWorkflow (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ai_AutomationWorkflow PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_ai_AutomationWorkflow_TenantId REFERENCES core.Tenant(Id),
    WorkflowCode nvarchar(50) NOT NULL,
    WorkflowName nvarchar(255) NOT NULL,
    Description nvarchar(1000) NULL,
    TriggerType nvarchar(20) NOT NULL,
    EventType nvarchar(80) NULL,
    ScheduleMinutes int NULL,
    ConditionsJson nvarchar(max) NULL,
    StepsJson nvarchar(max) NOT NULL,
    TimeoutSeconds int NOT NULL CONSTRAINT DF_ai_AutomationWorkflow_TimeoutSeconds DEFAULT (900),
    MaxRetries int NOT NULL CONSTRAINT DF_ai_AutomationWorkflow_MaxRetries DEFAULT (2),
    CompletionCriteria nvarchar(500) NULL,
    EscalationRoleId bigint NULL CONSTRAINT FK_ai_AutomationWorkflow_EscalationRoleId REFERENCES core.Role(Id),
    Status nvarchar(20) NOT NULL CONSTRAINT DF_ai_AutomationWorkflow_Status DEFAULT (N'DRAFT'),
    VersionNo int NOT NULL CONSTRAINT DF_ai_AutomationWorkflow_VersionNo DEFAULT (1),
    LastScheduledAt datetime2(3) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_ai_AutomationWorkflow_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL,
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL,
    IsDeleted bit NOT NULL CONSTRAINT DF_ai_AutomationWorkflow_IsDeleted DEFAULT (0),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_ai_AutomationWorkflow_Trigger CHECK (TriggerType IN (N'EVENT', N'SCHEDULE', N'MANUAL')),
    CONSTRAINT CK_ai_AutomationWorkflow_TriggerData CHECK ((TriggerType <> N'EVENT' OR EventType IS NOT NULL) AND (TriggerType <> N'SCHEDULE' OR ScheduleMinutes BETWEEN 15 AND 10080)),
    CONSTRAINT CK_ai_AutomationWorkflow_Status CHECK (Status IN (N'DRAFT', N'ACTIVE', N'PAUSED', N'RETIRED')),
    CONSTRAINT CK_ai_AutomationWorkflow_Limits CHECK (TimeoutSeconds BETWEEN 30 AND 86400 AND MaxRetries BETWEEN 0 AND 10)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ai_AutomationWorkflow_Code' AND object_id = OBJECT_ID(N'ai.AutomationWorkflow'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_ai_AutomationWorkflow_Code ON ai.AutomationWorkflow (TenantId, WorkflowCode) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_AutomationWorkflow_EscalationRoleId' AND object_id = OBJECT_ID(N'ai.AutomationWorkflow'))
    CREATE NONCLUSTERED INDEX IX_ai_AutomationWorkflow_EscalationRoleId ON ai.AutomationWorkflow (EscalationRoleId);
GO

IF OBJECT_ID(N'ai.AgentSubscription', N'U') IS NULL
CREATE TABLE ai.AgentSubscription (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ai_AgentSubscription PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_ai_AgentSubscription_TenantId REFERENCES core.Tenant(Id),
    AgentId bigint NULL CONSTRAINT FK_ai_AgentSubscription_AgentId REFERENCES ai.Agent(Id),
    WorkflowId bigint NULL CONSTRAINT FK_ai_AgentSubscription_WorkflowId REFERENCES ai.AutomationWorkflow(Id),
    EventType nvarchar(80) NOT NULL,
    ConditionJson nvarchar(max) NULL,
    Instruction nvarchar(2000) NULL,
    IsActive bit NOT NULL CONSTRAINT DF_ai_AgentSubscription_IsActive DEFAULT (1),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_ai_AgentSubscription_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL,
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL,
    IsDeleted bit NOT NULL CONSTRAINT DF_ai_AgentSubscription_IsDeleted DEFAULT (0),
    CONSTRAINT CK_ai_AgentSubscription_Target CHECK ((AgentId IS NULL AND WorkflowId IS NOT NULL) OR (AgentId IS NOT NULL AND WorkflowId IS NULL))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_AgentSubscription_AgentId' AND object_id = OBJECT_ID(N'ai.AgentSubscription'))
    CREATE NONCLUSTERED INDEX IX_ai_AgentSubscription_AgentId ON ai.AgentSubscription (AgentId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_AgentSubscription_WorkflowId' AND object_id = OBJECT_ID(N'ai.AgentSubscription'))
    CREATE NONCLUSTERED INDEX IX_ai_AgentSubscription_WorkflowId ON ai.AgentSubscription (WorkflowId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_AgentSubscription_Event' AND object_id = OBJECT_ID(N'ai.AgentSubscription'))
    CREATE NONCLUSTERED INDEX IX_ai_AgentSubscription_Event ON ai.AgentSubscription (TenantId, EventType) WHERE IsActive = 1 AND IsDeleted = 0;
GO

-- ------------------------------------------------------------------ event bus (transactional outbox)
IF OBJECT_ID(N'ai.BusinessEvent', N'U') IS NULL
CREATE TABLE ai.BusinessEvent (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ai_BusinessEvent PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_ai_BusinessEvent_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NULL,
    EventType nvarchar(80) NOT NULL,
    EntityType nvarchar(100) NOT NULL,
    EntityId bigint NULL,
    ProjectId bigint NULL,
    PayloadJson nvarchar(max) NOT NULL,
    IdempotencyKey nvarchar(200) NOT NULL,
    OccurredAt datetime2(3) NOT NULL CONSTRAINT DF_ai_BusinessEvent_OccurredAt DEFAULT (sysutcdatetime()),
    ProducedBy bigint NULL,
    Source nvarchar(20) NOT NULL CONSTRAINT DF_ai_BusinessEvent_Source DEFAULT (N'SERVICE'),
    Status nvarchar(20) NOT NULL CONSTRAINT DF_ai_BusinessEvent_Status DEFAULT (N'PENDING'),
    DispatchedAt datetime2(3) NULL,
    RunsCreated int NOT NULL CONSTRAINT DF_ai_BusinessEvent_RunsCreated DEFAULT (0),
    Attempts int NOT NULL CONSTRAINT DF_ai_BusinessEvent_Attempts DEFAULT (0),
    LastError nvarchar(2000) NULL,
    CONSTRAINT CK_ai_BusinessEvent_Status CHECK (Status IN (N'PENDING', N'DISPATCHED', N'NO_SUBSCRIBER', N'SUPPRESSED', N'FAILED')),
    CONSTRAINT CK_ai_BusinessEvent_Source CHECK (Source IN (N'SERVICE', N'SCANNER', N'MANUAL'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ai_BusinessEvent_Key' AND object_id = OBJECT_ID(N'ai.BusinessEvent'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_ai_BusinessEvent_Key ON ai.BusinessEvent (TenantId, IdempotencyKey);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_BusinessEvent_Pending' AND object_id = OBJECT_ID(N'ai.BusinessEvent'))
    CREATE NONCLUSTERED INDEX IX_ai_BusinessEvent_Pending ON ai.BusinessEvent (Status, Id) WHERE Status = N'PENDING';
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_BusinessEvent_TenantType' AND object_id = OBJECT_ID(N'ai.BusinessEvent'))
    CREATE NONCLUSTERED INDEX IX_ai_BusinessEvent_TenantType ON ai.BusinessEvent (TenantId, EventType, Id DESC);
GO

-- ------------------------------------------------------------------ execution
IF OBJECT_ID(N'ai.AgentRun', N'U') IS NULL
CREATE TABLE ai.AgentRun (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ai_AgentRun PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_ai_AgentRun_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL,
    TriggerType nvarchar(20) NOT NULL,
    EventId bigint NULL CONSTRAINT FK_ai_AgentRun_EventId REFERENCES ai.BusinessEvent(Id),
    SubscriptionId bigint NULL CONSTRAINT FK_ai_AgentRun_SubscriptionId REFERENCES ai.AgentSubscription(Id),
    WorkflowId bigint NULL CONSTRAINT FK_ai_AgentRun_WorkflowId REFERENCES ai.AutomationWorkflow(Id),
    WorkflowVersionNo int NULL,
    AgentId bigint NULL CONSTRAINT FK_ai_AgentRun_AgentId REFERENCES ai.Agent(Id),
    AgentVersionId bigint NULL CONSTRAINT FK_ai_AgentRun_AgentVersionId REFERENCES ai.AgentVersion(Id),
    ParentRunId bigint NULL CONSTRAINT FK_ai_AgentRun_ParentRunId REFERENCES ai.AgentRun(Id),
    ProjectId bigint NULL,
    Title nvarchar(255) NOT NULL,
    Instruction nvarchar(4000) NULL,
    Status nvarchar(20) NOT NULL CONSTRAINT DF_ai_AgentRun_Status DEFAULT (N'QUEUED'),
    Outcome nvarchar(30) NULL,
    CurrentStepNo int NOT NULL CONSTRAINT DF_ai_AgentRun_CurrentStepNo DEFAULT (0),
    ContextJson nvarchar(max) NOT NULL,
    Summary nvarchar(4000) NULL,
    Attempt int NOT NULL CONSTRAINT DF_ai_AgentRun_Attempt DEFAULT (0),
    MaxAttempts int NOT NULL CONSTRAINT DF_ai_AgentRun_MaxAttempts DEFAULT (3),
    NextAttemptAt datetime2(3) NULL,
    DeadlineAt datetime2(3) NULL,
    StartedAt datetime2(3) NULL,
    FinishedAt datetime2(3) NULL,
    Error nvarchar(2000) NULL,
    TokensIn bigint NOT NULL CONSTRAINT DF_ai_AgentRun_TokensIn DEFAULT (0),
    TokensOut bigint NOT NULL CONSTRAINT DF_ai_AgentRun_TokensOut DEFAULT (0),
    Cost decimal(19,4) NOT NULL CONSTRAINT DF_ai_AgentRun_Cost DEFAULT (0),
    ToolCalls int NOT NULL CONSTRAINT DF_ai_AgentRun_ToolCalls DEFAULT (0),
    ToolFailures int NOT NULL CONSTRAINT DF_ai_AgentRun_ToolFailures DEFAULT (0),
    HumanIntervention bit NOT NULL CONSTRAINT DF_ai_AgentRun_HumanIntervention DEFAULT (0),
    InjectionSuspected bit NOT NULL CONSTRAINT DF_ai_AgentRun_InjectionSuspected DEFAULT (0),
    IsDryRun bit NOT NULL CONSTRAINT DF_ai_AgentRun_IsDryRun DEFAULT (0),
    Feedback nvarchar(20) NULL,
    FeedbackNote nvarchar(1000) NULL,
    FeedbackBy bigint NULL CONSTRAINT FK_ai_AgentRun_FeedbackBy REFERENCES core.AppUser(Id),
    FeedbackAt datetime2(3) NULL,
    IdempotencyKey nvarchar(200) NOT NULL,
    RequestedBy bigint NULL CONSTRAINT FK_ai_AgentRun_RequestedBy REFERENCES core.AppUser(Id),
    LockedUntil datetime2(3) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_ai_AgentRun_CreatedAt DEFAULT (sysutcdatetime()),
    UpdatedAt datetime2(3) NULL,
    CONSTRAINT CK_ai_AgentRun_Trigger CHECK (TriggerType IN (N'EVENT', N'SCHEDULE', N'MANUAL', N'EVAL', N'DELEGATION')),
    CONSTRAINT CK_ai_AgentRun_Status CHECK (Status IN (N'QUEUED', N'RUNNING', N'WAITING_APPROVAL', N'SUCCEEDED', N'FAILED', N'CANCELLED', N'TIMED_OUT', N'ESCALATED')),
    CONSTRAINT CK_ai_AgentRun_Target CHECK (WorkflowId IS NOT NULL OR AgentId IS NOT NULL),
    CONSTRAINT CK_ai_AgentRun_Feedback CHECK (Feedback IS NULL OR Feedback IN (N'CORRECT', N'INCORRECT', N'HALLUCINATION'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ai_AgentRun_Key' AND object_id = OBJECT_ID(N'ai.AgentRun'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_ai_AgentRun_Key ON ai.AgentRun (TenantId, IdempotencyKey);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_AgentRun_Queue' AND object_id = OBJECT_ID(N'ai.AgentRun'))
    CREATE NONCLUSTERED INDEX IX_ai_AgentRun_Queue ON ai.AgentRun (Status, NextAttemptAt, Id) WHERE Status IN (N'QUEUED', N'RUNNING', N'WAITING_APPROVAL');
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_AgentRun_EventId' AND object_id = OBJECT_ID(N'ai.AgentRun'))
    CREATE NONCLUSTERED INDEX IX_ai_AgentRun_EventId ON ai.AgentRun (EventId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_AgentRun_SubscriptionId' AND object_id = OBJECT_ID(N'ai.AgentRun'))
    CREATE NONCLUSTERED INDEX IX_ai_AgentRun_SubscriptionId ON ai.AgentRun (SubscriptionId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_AgentRun_WorkflowId' AND object_id = OBJECT_ID(N'ai.AgentRun'))
    CREATE NONCLUSTERED INDEX IX_ai_AgentRun_WorkflowId ON ai.AgentRun (WorkflowId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_AgentRun_AgentId' AND object_id = OBJECT_ID(N'ai.AgentRun'))
    CREATE NONCLUSTERED INDEX IX_ai_AgentRun_AgentId ON ai.AgentRun (AgentId, CreatedAt);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_AgentRun_AgentVersionId' AND object_id = OBJECT_ID(N'ai.AgentRun'))
    CREATE NONCLUSTERED INDEX IX_ai_AgentRun_AgentVersionId ON ai.AgentRun (AgentVersionId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_AgentRun_ParentRunId' AND object_id = OBJECT_ID(N'ai.AgentRun'))
    CREATE NONCLUSTERED INDEX IX_ai_AgentRun_ParentRunId ON ai.AgentRun (ParentRunId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_AgentRun_FeedbackBy' AND object_id = OBJECT_ID(N'ai.AgentRun'))
    CREATE NONCLUSTERED INDEX IX_ai_AgentRun_FeedbackBy ON ai.AgentRun (FeedbackBy);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_AgentRun_RequestedBy' AND object_id = OBJECT_ID(N'ai.AgentRun'))
    CREATE NONCLUSTERED INDEX IX_ai_AgentRun_RequestedBy ON ai.AgentRun (RequestedBy);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_AgentRun_TenantCreated' AND object_id = OBJECT_ID(N'ai.AgentRun'))
    CREATE NONCLUSTERED INDEX IX_ai_AgentRun_TenantCreated ON ai.AgentRun (TenantId, CreatedAt DESC) INCLUDE (Status, AgentId, WorkflowId, Cost);
GO

IF OBJECT_ID(N'ai.AgentRunStep', N'U') IS NULL
CREATE TABLE ai.AgentRunStep (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ai_AgentRunStep PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_ai_AgentRunStep_TenantId REFERENCES core.Tenant(Id),
    RunId bigint NOT NULL CONSTRAINT FK_ai_AgentRunStep_RunId REFERENCES ai.AgentRun(Id),
    StepNo int NOT NULL,
    StepKey nvarchar(50) NOT NULL,
    StepType nvarchar(20) NOT NULL,
    AgentId bigint NULL CONSTRAINT FK_ai_AgentRunStep_AgentId REFERENCES ai.Agent(Id),
    AgentVersionId bigint NULL CONSTRAINT FK_ai_AgentRunStep_AgentVersionId REFERENCES ai.AgentVersion(Id),
    Status nvarchar(20) NOT NULL,
    InputJson nvarchar(max) NULL,
    OutputJson nvarchar(max) NULL,
    Error nvarchar(2000) NULL,
    Attempt int NOT NULL CONSTRAINT DF_ai_AgentRunStep_Attempt DEFAULT (1),
    Model nvarchar(100) NULL,
    LlmCalls int NOT NULL CONSTRAINT DF_ai_AgentRunStep_LlmCalls DEFAULT (0),
    CacheHits int NOT NULL CONSTRAINT DF_ai_AgentRunStep_CacheHits DEFAULT (0),
    TokensIn bigint NOT NULL CONSTRAINT DF_ai_AgentRunStep_TokensIn DEFAULT (0),
    TokensOut bigint NOT NULL CONSTRAINT DF_ai_AgentRunStep_TokensOut DEFAULT (0),
    Cost decimal(19,4) NOT NULL CONSTRAINT DF_ai_AgentRunStep_Cost DEFAULT (0),
    StartedAt datetime2(3) NOT NULL CONSTRAINT DF_ai_AgentRunStep_StartedAt DEFAULT (sysutcdatetime()),
    FinishedAt datetime2(3) NULL,
    CONSTRAINT CK_ai_AgentRunStep_Type CHECK (StepType IN (N'AGENT', N'TOOL', N'CONDITION', N'APPROVAL', N'NOTIFY')),
    CONSTRAINT CK_ai_AgentRunStep_Status CHECK (Status IN (N'RUNNING', N'SUCCEEDED', N'FAILED', N'SKIPPED', N'WAITING_APPROVAL'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_AgentRunStep_RunId' AND object_id = OBJECT_ID(N'ai.AgentRunStep'))
    CREATE NONCLUSTERED INDEX IX_ai_AgentRunStep_RunId ON ai.AgentRunStep (RunId, StepNo);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_AgentRunStep_AgentId' AND object_id = OBJECT_ID(N'ai.AgentRunStep'))
    CREATE NONCLUSTERED INDEX IX_ai_AgentRunStep_AgentId ON ai.AgentRunStep (AgentId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_AgentRunStep_AgentVersionId' AND object_id = OBJECT_ID(N'ai.AgentRunStep'))
    CREATE NONCLUSTERED INDEX IX_ai_AgentRunStep_AgentVersionId ON ai.AgentRunStep (AgentVersionId);
GO

-- ------------------------------------------------------------------ tool registry
IF OBJECT_ID(N'ai.Tool', N'U') IS NULL
CREATE TABLE ai.Tool (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ai_Tool PRIMARY KEY CLUSTERED,
    ToolCode nvarchar(80) NOT NULL CONSTRAINT UQ_ai_Tool_Code UNIQUE,
    ToolName nvarchar(255) NOT NULL,
    Description nvarchar(2000) NOT NULL,
    Domain nvarchar(30) NOT NULL,
    InputSchema nvarchar(max) NOT NULL,
    OutputSchema nvarchar(max) NULL,
    RequiredPermission nvarchar(150) NULL,
    RiskLevel nvarchar(10) NOT NULL,
    ActionCategory nvarchar(30) NOT NULL,
    SupportsDryRun bit NOT NULL CONSTRAINT DF_ai_Tool_SupportsDryRun DEFAULT (1),
    IsActive bit NOT NULL CONSTRAINT DF_ai_Tool_IsActive DEFAULT (1),
    UpdatedAt datetime2(3) NOT NULL CONSTRAINT DF_ai_Tool_UpdatedAt DEFAULT (sysutcdatetime()),
    CONSTRAINT CK_ai_Tool_Risk CHECK (RiskLevel IN (N'READ', N'LOW', N'MEDIUM', N'HIGH')),
    -- prohibited categories can never be registered as executable tools
    CONSTRAINT CK_ai_Tool_Category CHECK (ActionCategory IN (N'QUERY', N'DRAFT', N'NOTIFY', N'MEMORY', N'DELEGATE', N'RESULT'))
);
GO
IF OBJECT_ID(N'ai.ToolSetting', N'U') IS NULL
CREATE TABLE ai.ToolSetting (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ai_ToolSetting PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_ai_ToolSetting_TenantId REFERENCES core.Tenant(Id),
    ToolId bigint NOT NULL CONSTRAINT FK_ai_ToolSetting_ToolId REFERENCES ai.Tool(Id),
    IsEnabled bit NOT NULL CONSTRAINT DF_ai_ToolSetting_IsEnabled DEFAULT (1),
    AlwaysRequireApproval bit NOT NULL CONSTRAINT DF_ai_ToolSetting_AlwaysRequireApproval DEFAULT (0),
    MaxCallsPerHour int NULL,
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL,
    CONSTRAINT UQ_ai_ToolSetting UNIQUE (TenantId, ToolId),
    CONSTRAINT CK_ai_ToolSetting_Rate CHECK (MaxCallsPerHour IS NULL OR MaxCallsPerHour BETWEEN 1 AND 100000)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_ToolSetting_ToolId' AND object_id = OBJECT_ID(N'ai.ToolSetting'))
    CREATE NONCLUSTERED INDEX IX_ai_ToolSetting_ToolId ON ai.ToolSetting (ToolId);
GO

IF OBJECT_ID(N'ai.ToolExecution', N'U') IS NULL
CREATE TABLE ai.ToolExecution (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ai_ToolExecution PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_ai_ToolExecution_TenantId REFERENCES core.Tenant(Id),
    RunId bigint NULL CONSTRAINT FK_ai_ToolExecution_RunId REFERENCES ai.AgentRun(Id),
    StepId bigint NULL CONSTRAINT FK_ai_ToolExecution_StepId REFERENCES ai.AgentRunStep(Id),
    AgentId bigint NULL CONSTRAINT FK_ai_ToolExecution_AgentId REFERENCES ai.Agent(Id),
    ExecutedBy bigint NULL CONSTRAINT FK_ai_ToolExecution_ExecutedBy REFERENCES core.AppUser(Id),
    ToolCode nvarchar(80) NOT NULL,
    InputJson nvarchar(max) NOT NULL,
    OutputJson nvarchar(max) NULL,
    Status nvarchar(20) NOT NULL,
    PolicyDecision nvarchar(30) NOT NULL,
    PolicyReason nvarchar(500) NULL,
    ProposalId bigint NULL CONSTRAINT FK_ai_ToolExecution_ProposalId REFERENCES ai.ActionProposal(Id),
    IdempotencyKey nvarchar(200) NULL,
    DurationMs int NOT NULL CONSTRAINT DF_ai_ToolExecution_DurationMs DEFAULT (0),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_ai_ToolExecution_CreatedAt DEFAULT (sysutcdatetime()),
    CONSTRAINT CK_ai_ToolExecution_Status CHECK (Status IN (N'SUCCEEDED', N'FAILED', N'DENIED', N'PENDING_APPROVAL', N'SIMULATED'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ai_ToolExecution_Key' AND object_id = OBJECT_ID(N'ai.ToolExecution'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_ai_ToolExecution_Key ON ai.ToolExecution (TenantId, IdempotencyKey) WHERE IdempotencyKey IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_ToolExecution_RunId' AND object_id = OBJECT_ID(N'ai.ToolExecution'))
    CREATE NONCLUSTERED INDEX IX_ai_ToolExecution_RunId ON ai.ToolExecution (RunId, Id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_ToolExecution_StepId' AND object_id = OBJECT_ID(N'ai.ToolExecution'))
    CREATE NONCLUSTERED INDEX IX_ai_ToolExecution_StepId ON ai.ToolExecution (StepId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_ToolExecution_AgentId' AND object_id = OBJECT_ID(N'ai.ToolExecution'))
    CREATE NONCLUSTERED INDEX IX_ai_ToolExecution_AgentId ON ai.ToolExecution (AgentId, ToolCode, CreatedAt);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_ToolExecution_ExecutedBy' AND object_id = OBJECT_ID(N'ai.ToolExecution'))
    CREATE NONCLUSTERED INDEX IX_ai_ToolExecution_ExecutedBy ON ai.ToolExecution (ExecutedBy);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_ToolExecution_ProposalId' AND object_id = OBJECT_ID(N'ai.ToolExecution'))
    CREATE NONCLUSTERED INDEX IX_ai_ToolExecution_ProposalId ON ai.ToolExecution (ProposalId);
GO

-- ------------------------------------------------------------------ human approval center: proposals raised by agents
IF COL_LENGTH(N'ai.ActionProposal', N'RunId') IS NULL
    ALTER TABLE ai.ActionProposal ADD
        RunId bigint NULL CONSTRAINT FK_ai_ActionProposal_RunId REFERENCES ai.AgentRun(Id),
        StepId bigint NULL CONSTRAINT FK_ai_ActionProposal_StepId REFERENCES ai.AgentRunStep(Id),
        AgentId bigint NULL CONSTRAINT FK_ai_ActionProposal_AgentId REFERENCES ai.Agent(Id),
        ToolCode nvarchar(80) NULL,
        RiskLevel nvarchar(10) NULL,
        PolicyReason nvarchar(500) NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_ActionProposal_RunId' AND object_id = OBJECT_ID(N'ai.ActionProposal'))
    CREATE NONCLUSTERED INDEX IX_ai_ActionProposal_RunId ON ai.ActionProposal (RunId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_ActionProposal_StepId' AND object_id = OBJECT_ID(N'ai.ActionProposal'))
    CREATE NONCLUSTERED INDEX IX_ai_ActionProposal_StepId ON ai.ActionProposal (StepId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_ActionProposal_AgentId' AND object_id = OBJECT_ID(N'ai.ActionProposal'))
    CREATE NONCLUSTERED INDEX IX_ai_ActionProposal_AgentId ON ai.ActionProposal (AgentId);
GO

-- ------------------------------------------------------------------ cost attribution
IF COL_LENGTH(N'ai.UsageLog', N'AgentId') IS NULL
    ALTER TABLE ai.UsageLog ADD
        AgentId bigint NULL CONSTRAINT FK_ai_UsageLog_AgentId REFERENCES ai.Agent(Id),
        RunId bigint NULL CONSTRAINT FK_ai_UsageLog_RunId REFERENCES ai.AgentRun(Id),
        ProjectId bigint NULL,
        DepartmentId bigint NULL,
        CacheHit bit NOT NULL CONSTRAINT DF_ai_UsageLog_CacheHit DEFAULT (0);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_UsageLog_AgentId' AND object_id = OBJECT_ID(N'ai.UsageLog'))
    CREATE NONCLUSTERED INDEX IX_ai_UsageLog_AgentId ON ai.UsageLog (AgentId, CreatedAt) INCLUDE (TokensIn, TokensOut, Cost);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_UsageLog_RunId' AND object_id = OBJECT_ID(N'ai.UsageLog'))
    CREATE NONCLUSTERED INDEX IX_ai_UsageLog_RunId ON ai.UsageLog (RunId);
GO

-- ------------------------------------------------------------------ memory & knowledge
IF OBJECT_ID(N'ai.AgentMemory', N'U') IS NULL
CREATE TABLE ai.AgentMemory (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ai_AgentMemory PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_ai_AgentMemory_TenantId REFERENCES core.Tenant(Id),
    AgentId bigint NOT NULL CONSTRAINT FK_ai_AgentMemory_AgentId REFERENCES ai.Agent(Id),
    Scope nvarchar(20) NOT NULL,
    ScopeKey nvarchar(100) NOT NULL CONSTRAINT DF_ai_AgentMemory_ScopeKey DEFAULT (N''),
    MemoryKey nvarchar(150) NOT NULL,
    Content nvarchar(4000) NOT NULL,
    SourceRunId bigint NULL CONSTRAINT FK_ai_AgentMemory_SourceRunId REFERENCES ai.AgentRun(Id),
    ExpiresAt datetime2(3) NOT NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_ai_AgentMemory_CreatedAt DEFAULT (sysutcdatetime()),
    UpdatedAt datetime2(3) NULL,
    IsDeleted bit NOT NULL CONSTRAINT DF_ai_AgentMemory_IsDeleted DEFAULT (0),
    CONSTRAINT CK_ai_AgentMemory_Scope CHECK (Scope IN (N'AGENT', N'PROJECT', N'ENTITY'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ai_AgentMemory_Key' AND object_id = OBJECT_ID(N'ai.AgentMemory'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_ai_AgentMemory_Key ON ai.AgentMemory (AgentId, Scope, ScopeKey, MemoryKey) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_AgentMemory_SourceRunId' AND object_id = OBJECT_ID(N'ai.AgentMemory'))
    CREATE NONCLUSTERED INDEX IX_ai_AgentMemory_SourceRunId ON ai.AgentMemory (SourceRunId);
GO

IF OBJECT_ID(N'ai.KnowledgeDocument', N'U') IS NULL
CREATE TABLE ai.KnowledgeDocument (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ai_KnowledgeDocument PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_ai_KnowledgeDocument_TenantId REFERENCES core.Tenant(Id),
    Title nvarchar(255) NOT NULL,
    Domain nvarchar(30) NOT NULL,
    Content nvarchar(max) NOT NULL,
    Tags nvarchar(500) NULL,
    IsActive bit NOT NULL CONSTRAINT DF_ai_KnowledgeDocument_IsActive DEFAULT (1),
    VersionNo int NOT NULL CONSTRAINT DF_ai_KnowledgeDocument_VersionNo DEFAULT (1),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_ai_KnowledgeDocument_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL,
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL,
    IsDeleted bit NOT NULL CONSTRAINT DF_ai_KnowledgeDocument_IsDeleted DEFAULT (0),
    RowVersion rowversion NOT NULL
);
GO
IF OBJECT_ID(N'ai.KnowledgeChunk', N'U') IS NULL
CREATE TABLE ai.KnowledgeChunk (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ai_KnowledgeChunk PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_ai_KnowledgeChunk_TenantId REFERENCES core.Tenant(Id),
    DocumentId bigint NOT NULL CONSTRAINT FK_ai_KnowledgeChunk_DocumentId REFERENCES ai.KnowledgeDocument(Id),
    ChunkNo int NOT NULL,
    Content nvarchar(4000) NOT NULL,
    CONSTRAINT UQ_ai_KnowledgeChunk UNIQUE (DocumentId, ChunkNo)
);
GO

-- ------------------------------------------------------------------ evaluation
IF OBJECT_ID(N'ai.EvalSuite', N'U') IS NULL
CREATE TABLE ai.EvalSuite (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ai_EvalSuite PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_ai_EvalSuite_TenantId REFERENCES core.Tenant(Id),
    AgentId bigint NOT NULL CONSTRAINT FK_ai_EvalSuite_AgentId REFERENCES ai.Agent(Id),
    SuiteName nvarchar(255) NOT NULL,
    Description nvarchar(1000) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_ai_EvalSuite_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL,
    IsDeleted bit NOT NULL CONSTRAINT DF_ai_EvalSuite_IsDeleted DEFAULT (0)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_EvalSuite_AgentId' AND object_id = OBJECT_ID(N'ai.EvalSuite'))
    CREATE NONCLUSTERED INDEX IX_ai_EvalSuite_AgentId ON ai.EvalSuite (AgentId);
GO
IF OBJECT_ID(N'ai.EvalCase', N'U') IS NULL
CREATE TABLE ai.EvalCase (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ai_EvalCase PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_ai_EvalCase_TenantId REFERENCES core.Tenant(Id),
    SuiteId bigint NOT NULL CONSTRAINT FK_ai_EvalCase_SuiteId REFERENCES ai.EvalSuite(Id),
    CaseName nvarchar(255) NOT NULL,
    InputJson nvarchar(max) NOT NULL,
    ExpectedJson nvarchar(max) NOT NULL,
    IsActive bit NOT NULL CONSTRAINT DF_ai_EvalCase_IsActive DEFAULT (1),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_ai_EvalCase_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL,
    IsDeleted bit NOT NULL CONSTRAINT DF_ai_EvalCase_IsDeleted DEFAULT (0)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_EvalCase_SuiteId' AND object_id = OBJECT_ID(N'ai.EvalCase'))
    CREATE NONCLUSTERED INDEX IX_ai_EvalCase_SuiteId ON ai.EvalCase (SuiteId);
GO
IF OBJECT_ID(N'ai.EvalRun', N'U') IS NULL
CREATE TABLE ai.EvalRun (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ai_EvalRun PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_ai_EvalRun_TenantId REFERENCES core.Tenant(Id),
    SuiteId bigint NOT NULL CONSTRAINT FK_ai_EvalRun_SuiteId REFERENCES ai.EvalSuite(Id),
    AgentId bigint NOT NULL CONSTRAINT FK_ai_EvalRun_AgentId REFERENCES ai.Agent(Id),
    AgentVersionId bigint NOT NULL CONSTRAINT FK_ai_EvalRun_AgentVersionId REFERENCES ai.AgentVersion(Id),
    Status nvarchar(20) NOT NULL,
    Cases int NOT NULL CONSTRAINT DF_ai_EvalRun_Cases DEFAULT (0),
    Passed int NOT NULL CONSTRAINT DF_ai_EvalRun_Passed DEFAULT (0),
    Accuracy decimal(5,4) NULL,
    TaskCompletionRate decimal(5,4) NULL,
    ToolSuccessRate decimal(5,4) NULL,
    HallucinationRate decimal(5,4) NULL,
    ExceptionRate decimal(5,4) NULL,
    TokensIn bigint NOT NULL CONSTRAINT DF_ai_EvalRun_TokensIn DEFAULT (0),
    TokensOut bigint NOT NULL CONSTRAINT DF_ai_EvalRun_TokensOut DEFAULT (0),
    TotalCost decimal(19,4) NOT NULL CONSTRAINT DF_ai_EvalRun_TotalCost DEFAULT (0),
    AvgDurationMs int NULL,
    MeetsThresholds bit NOT NULL CONSTRAINT DF_ai_EvalRun_MeetsThresholds DEFAULT (0),
    Error nvarchar(2000) NULL,
    RequestedBy bigint NULL CONSTRAINT FK_ai_EvalRun_RequestedBy REFERENCES core.AppUser(Id),
    StartedAt datetime2(3) NOT NULL CONSTRAINT DF_ai_EvalRun_StartedAt DEFAULT (sysutcdatetime()),
    FinishedAt datetime2(3) NULL,
    CONSTRAINT CK_ai_EvalRun_Status CHECK (Status IN (N'RUNNING', N'COMPLETED', N'FAILED'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_EvalRun_SuiteId' AND object_id = OBJECT_ID(N'ai.EvalRun'))
    CREATE NONCLUSTERED INDEX IX_ai_EvalRun_SuiteId ON ai.EvalRun (SuiteId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_EvalRun_AgentId' AND object_id = OBJECT_ID(N'ai.EvalRun'))
    CREATE NONCLUSTERED INDEX IX_ai_EvalRun_AgentId ON ai.EvalRun (AgentId, Id DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_EvalRun_AgentVersionId' AND object_id = OBJECT_ID(N'ai.EvalRun'))
    CREATE NONCLUSTERED INDEX IX_ai_EvalRun_AgentVersionId ON ai.EvalRun (AgentVersionId, Id DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_EvalRun_RequestedBy' AND object_id = OBJECT_ID(N'ai.EvalRun'))
    CREATE NONCLUSTERED INDEX IX_ai_EvalRun_RequestedBy ON ai.EvalRun (RequestedBy);
GO
IF OBJECT_ID(N'ai.EvalResult', N'U') IS NULL
CREATE TABLE ai.EvalResult (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ai_EvalResult PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_ai_EvalResult_TenantId REFERENCES core.Tenant(Id),
    EvalRunId bigint NOT NULL CONSTRAINT FK_ai_EvalResult_EvalRunId REFERENCES ai.EvalRun(Id),
    CaseId bigint NOT NULL CONSTRAINT FK_ai_EvalResult_CaseId REFERENCES ai.EvalCase(Id),
    AgentRunId bigint NULL CONSTRAINT FK_ai_EvalResult_AgentRunId REFERENCES ai.AgentRun(Id),
    Passed bit NOT NULL,
    Completed bit NOT NULL,
    Hallucination bit NOT NULL,
    IsException bit NOT NULL,
    ToolCalls int NOT NULL,
    ToolFailures int NOT NULL,
    TokensIn bigint NOT NULL,
    TokensOut bigint NOT NULL,
    Cost decimal(19,4) NOT NULL,
    DurationMs int NOT NULL,
    DetailsJson nvarchar(max) NULL
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_EvalResult_EvalRunId' AND object_id = OBJECT_ID(N'ai.EvalResult'))
    CREATE NONCLUSTERED INDEX IX_ai_EvalResult_EvalRunId ON ai.EvalResult (EvalRunId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_EvalResult_CaseId' AND object_id = OBJECT_ID(N'ai.EvalResult'))
    CREATE NONCLUSTERED INDEX IX_ai_EvalResult_CaseId ON ai.EvalResult (CaseId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_EvalResult_AgentRunId' AND object_id = OBJECT_ID(N'ai.EvalResult'))
    CREATE NONCLUSTERED INDEX IX_ai_EvalResult_AgentRunId ON ai.EvalResult (AgentRunId);
GO

-- ------------------------------------------------------------------ LLM response cache (read-only steps only)
IF OBJECT_ID(N'ai.LlmCache', N'U') IS NULL
CREATE TABLE ai.LlmCache (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ai_LlmCache PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_ai_LlmCache_TenantId REFERENCES core.Tenant(Id),
    CacheKey char(64) NOT NULL,
    ResponseJson nvarchar(max) NOT NULL,
    Hits int NOT NULL CONSTRAINT DF_ai_LlmCache_Hits DEFAULT (0),
    ExpiresAt datetime2(3) NOT NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_ai_LlmCache_CreatedAt DEFAULT (sysutcdatetime()),
    CONSTRAINT UQ_ai_LlmCache UNIQUE (TenantId, CacheKey)
);
GO

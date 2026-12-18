-- V088: Work Management phase 5 – AI assistance as DRAFTS ONLY. Reuses the existing AI gateway (ai.Provider, ai.UsageBudget, ai.UsageLog,
-- ai.Setting kill switch): no second gateway. Adds
--   * ai.Setting.WorkAssistEnabled – per-tenant switch of the Work Management AI drafts (NULL = follow the AI default: available whenever the
--     tenant has an active provider and a budget; 0 = off; 1 = on). The tenant kill switch still stops it.
--   * ai.WorkDraft – one AI draft (task breakdown, status update, weekly project report, priority/date review): who asked, for which project/task,
--     the prompt template version, the facts the server computed and sent (sources), the model output after server validation, and the
--     lifecycle DRAFT → APPLIED (by whom, what exactly was applied) | DISCARDED. Nothing is ever applied without a person confirming it; the apply
--     runs through the normal task services with that person's own permissions.
-- ai.ActionProposal is NOT reused on purpose: it is the tenant-wide approval queue whose generic confirm executes the payload as is; drafts here
-- are private to their author, are edited item by item before applying, and record the prompt template version and the facts they were built on.
-- Rollback: database/rollback/V088__work_management_ai.down.sql (refuses once drafts exist or a tenant has set the switch).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'ai.Setting', N'WorkAssistEnabled') IS NULL
ALTER TABLE ai.Setting ADD WorkAssistEnabled bit NULL;
GO
IF OBJECT_ID(N'ai.WorkDraft', N'U') IS NULL
CREATE TABLE ai.WorkDraft (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ai_WorkDraft PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_ai_WorkDraft_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_ai_WorkDraft_CompanyId FOREIGN KEY REFERENCES core.Company (Id),
    ProjectId bigint NOT NULL CONSTRAINT FK_ai_WorkDraft_ProjectId FOREIGN KEY REFERENCES prj.Project (Id),
    TaskId bigint NULL CONSTRAINT FK_ai_WorkDraft_TaskId FOREIGN KEY REFERENCES prj.ProjectTask (Id),
    DraftType nvarchar(30) NOT NULL,
    PromptVersion nvarchar(20) NOT NULL,
    FactsJson nvarchar(max) NOT NULL,
    OutputJson nvarchar(max) NOT NULL,
    WarningsJson nvarchar(max) NULL,
    Status nvarchar(20) NOT NULL CONSTRAINT DF_ai_WorkDraft_Status DEFAULT (N'DRAFT'),
    ProviderId bigint NULL CONSTRAINT FK_ai_WorkDraft_ProviderId FOREIGN KEY REFERENCES ai.Provider (Id),
    Model nvarchar(100) NULL,
    TokensIn int NOT NULL CONSTRAINT DF_ai_WorkDraft_TokensIn DEFAULT (0),
    TokensOut int NOT NULL CONSTRAINT DF_ai_WorkDraft_TokensOut DEFAULT (0),
    CreatedBy bigint NOT NULL CONSTRAINT FK_ai_WorkDraft_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_ai_WorkDraft_CreatedAt DEFAULT (SYSUTCDATETIME()),
    AppliedBy bigint NULL CONSTRAINT FK_ai_WorkDraft_AppliedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    AppliedAt datetime2(3) NULL,
    AppliedJson nvarchar(max) NULL,
    DiscardedBy bigint NULL CONSTRAINT FK_ai_WorkDraft_DiscardedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    DiscardedAt datetime2(3) NULL,
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_ai_WorkDraft_Type CHECK (DraftType IN (N'TASK_BREAKDOWN', N'STATUS_UPDATE', N'WEEKLY_REPORT', N'SCHEDULE_REVIEW')),
    CONSTRAINT CK_ai_WorkDraft_Status CHECK (Status IN (N'DRAFT', N'APPLIED', N'DISCARDED')),
    CONSTRAINT CK_ai_WorkDraft_Task CHECK (DraftType NOT IN (N'TASK_BREAKDOWN', N'STATUS_UPDATE') OR TaskId IS NOT NULL),
    CONSTRAINT CK_ai_WorkDraft_Applied CHECK (Status <> N'APPLIED' OR (AppliedBy IS NOT NULL AND AppliedAt IS NOT NULL AND AppliedJson IS NOT NULL)),
    CONSTRAINT CK_ai_WorkDraft_Discarded CHECK (Status <> N'DISCARDED' OR (DiscardedBy IS NOT NULL AND DiscardedAt IS NOT NULL))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_WorkDraft_Owner' AND object_id = OBJECT_ID(N'ai.WorkDraft'))
    CREATE NONCLUSTERED INDEX IX_ai_WorkDraft_Owner ON ai.WorkDraft (TenantId, CreatedBy, CreatedAt DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_WorkDraft_ProjectId' AND object_id = OBJECT_ID(N'ai.WorkDraft'))
    CREATE NONCLUSTERED INDEX IX_ai_WorkDraft_ProjectId ON ai.WorkDraft (ProjectId, DraftType);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_WorkDraft_TaskId' AND object_id = OBJECT_ID(N'ai.WorkDraft'))
    CREATE NONCLUSTERED INDEX IX_ai_WorkDraft_TaskId ON ai.WorkDraft (TaskId) WHERE TaskId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_WorkDraft_ProviderId' AND object_id = OBJECT_ID(N'ai.WorkDraft'))
    CREATE NONCLUSTERED INDEX IX_ai_WorkDraft_ProviderId ON ai.WorkDraft (ProviderId) WHERE ProviderId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_WorkDraft_AppliedBy' AND object_id = OBJECT_ID(N'ai.WorkDraft'))
    CREATE NONCLUSTERED INDEX IX_ai_WorkDraft_AppliedBy ON ai.WorkDraft (AppliedBy) WHERE AppliedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_WorkDraft_DiscardedBy' AND object_id = OBJECT_ID(N'ai.WorkDraft'))
    CREATE NONCLUSTERED INDEX IX_ai_WorkDraft_DiscardedBy ON ai.WorkDraft (DiscardedBy) WHERE DiscardedBy IS NOT NULL;
GO

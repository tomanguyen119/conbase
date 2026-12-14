-- Report Studio Phase 4: AI report / dashboard generator.
-- The model only proposes a definition (measure / dimension codes, filters, layout) from the part of the semantic model the requesting user may
-- see. The server validates it with that user's rights, previews it as that user (rpt.QueryLog origin AI) and returns it as a draft: nothing is
-- saved as a report or dashboard until the user saves it through the normal builder API. Every request is kept here (AI action history).
IF OBJECT_ID(N'rpt.AiGeneration', N'U') IS NULL
CREATE TABLE rpt.AiGeneration (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_rpt_AiGeneration PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL,
    UserId bigint NOT NULL,
    TargetKind nvarchar(20) NOT NULL,          -- REPORT · DASHBOARD
    Mode nvarchar(20) NOT NULL,                -- CREATE · REFINE (incremental change of the builder's current definition)
    Prompt nvarchar(2000) NOT NULL,
    BaseDefinitionJson nvarchar(max) NULL,     -- REFINE: the definition the change applies to
    ResultDefinitionJson nvarchar(max) NULL,   -- only when the proposal passed validation
    Status nvarchar(20) NOT NULL,              -- OK · INVALID · NO_PROVIDER · BUDGET · REFUSED · ERROR
    Message nvarchar(1000) NULL,
    WarningsJson nvarchar(max) NULL,
    Model nvarchar(100) NULL,
    Attempts int NOT NULL CONSTRAINT DF_rpt_AiGeneration_Attempts DEFAULT (0),
    TokensIn int NOT NULL CONSTRAINT DF_rpt_AiGeneration_TokensIn DEFAULT (0),
    TokensOut int NOT NULL CONSTRAINT DF_rpt_AiGeneration_TokensOut DEFAULT (0),
    DurationMs int NOT NULL CONSTRAINT DF_rpt_AiGeneration_DurationMs DEFAULT (0),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_rpt_AiGeneration_CreatedAt DEFAULT (sysutcdatetime()),
    CONSTRAINT FK_rpt_AiGeneration_Tenant FOREIGN KEY (TenantId) REFERENCES core.Tenant (Id),
    CONSTRAINT FK_rpt_AiGeneration_User FOREIGN KEY (UserId) REFERENCES core.AppUser (Id),
    CONSTRAINT CK_rpt_AiGeneration_Kind CHECK (TargetKind IN (N'REPORT', N'DASHBOARD')),
    CONSTRAINT CK_rpt_AiGeneration_Mode CHECK (Mode IN (N'CREATE', N'REFINE')),
    CONSTRAINT CK_rpt_AiGeneration_Status CHECK (Status IN (N'OK', N'INVALID', N'NO_PROVIDER', N'BUDGET', N'REFUSED', N'ERROR')),
    CONSTRAINT CK_rpt_AiGeneration_Result CHECK (Status <> N'OK' OR ResultDefinitionJson IS NOT NULL),
    CONSTRAINT CK_rpt_AiGeneration_Base CHECK (Mode = N'CREATE' OR BaseDefinitionJson IS NOT NULL)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_AiGeneration_User' AND object_id = OBJECT_ID(N'rpt.AiGeneration'))
    CREATE NONCLUSTERED INDEX IX_rpt_AiGeneration_User ON rpt.AiGeneration (TenantId, UserId, CreatedAt DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_AiGeneration_UserId' AND object_id = OBJECT_ID(N'rpt.AiGeneration'))
    CREATE NONCLUSTERED INDEX IX_rpt_AiGeneration_UserId ON rpt.AiGeneration (UserId);
GO

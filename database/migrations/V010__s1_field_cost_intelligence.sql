-- =============================================================================
-- CONBASE – V010 strategic phase S1: Field Intelligence + Cost Intelligence (see docs/10-strategic-audit.md)
--   ops.FieldIssue      – one issue register for the site (delay, shortage, quality, design, clash, safety, equipment,
--                         extra quantity, subcontractor); links to NCR / incident instead of copying them.
--   ops.SitePhoto       – existing table brought into use: issue photos (before / after) and offline idempotency.
--   fin.CostAnomaly     – rule-based cost anomalies with evidence (the ledger stays the only source of cost).
--   fin.ProfitSnapshot  – periodic picture of revenue at completion, EAC, projected profit and earned value.
--   ai.BusinessEvent    – schema version, correlation id, retry with back-off and a dead-letter state.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- ------------------------------------------------------------------ field issues
IF OBJECT_ID(N'ops.FieldIssue', N'U') IS NULL
CREATE TABLE ops.FieldIssue (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ops_FieldIssue PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_ops_FieldIssue_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_ops_FieldIssue_CompanyId REFERENCES core.Company(Id),
    ProjectId bigint NOT NULL CONSTRAINT FK_ops_FieldIssue_ProjectId REFERENCES prj.Project(Id),
    IssueNo nvarchar(30) NOT NULL,
    IssueType nvarchar(30) NOT NULL,
    Title nvarchar(255) NOT NULL,
    Description nvarchar(max) NOT NULL,
    Location nvarchar(255) NULL,
    WbsItemId bigint NULL CONSTRAINT FK_ops_FieldIssue_WbsItemId REFERENCES prj.WbsItem(Id),
    Severity nvarchar(10) NOT NULL,
    Status nvarchar(20) NOT NULL CONSTRAINT DF_ops_FieldIssue_Status DEFAULT (N'OPEN'),
    ObservedAt datetime2(3) NOT NULL,
    AssigneeUserId bigint NULL CONSTRAINT FK_ops_FieldIssue_AssigneeUserId REFERENCES core.AppUser(Id),
    ResponsiblePartnerId bigint NULL CONSTRAINT FK_ops_FieldIssue_ResponsiblePartnerId REFERENCES core.Partner(Id),
    DueDate date NULL,
    RootCause nvarchar(4000) NULL,
    Resolution nvarchar(4000) NULL,
    ResolvedAt datetime2(3) NULL,
    ResolvedBy bigint NULL CONSTRAINT FK_ops_FieldIssue_ResolvedBy REFERENCES core.AppUser(Id),
    VerifiedAt datetime2(3) NULL,
    VerifiedBy bigint NULL CONSTRAINT FK_ops_FieldIssue_VerifiedBy REFERENCES core.AppUser(Id),
    StatusNote nvarchar(1000) NULL,
    NcrId bigint NULL CONSTRAINT FK_ops_FieldIssue_NcrId REFERENCES ops.NonConformance(Id),
    IncidentId bigint NULL CONSTRAINT FK_ops_FieldIssue_IncidentId REFERENCES ops.Incident(Id),
    SiteDiaryId bigint NULL CONSTRAINT FK_ops_FieldIssue_SiteDiaryId REFERENCES ops.SiteDiary(Id),
    Latitude decimal(9,6) NULL,
    Longitude decimal(9,6) NULL,
    ClientRequestId nvarchar(64) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_ops_FieldIssue_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NOT NULL CONSTRAINT FK_ops_FieldIssue_CreatedBy REFERENCES core.AppUser(Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_ops_FieldIssue_UpdatedBy REFERENCES core.AppUser(Id),
    IsDeleted bit NOT NULL CONSTRAINT DF_ops_FieldIssue_IsDeleted DEFAULT (0),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_ops_FieldIssue_Type CHECK (IssueType IN (N'DELAY', N'MATERIAL_SHORTAGE', N'QUALITY', N'DESIGN_ERROR', N'CLASH', N'SAFETY',
        N'EQUIPMENT_DAMAGE', N'EXTRA_QUANTITY', N'SUBCONTRACTOR', N'OTHER')),
    CONSTRAINT CK_ops_FieldIssue_Severity CHECK (Severity IN (N'LOW', N'MEDIUM', N'HIGH', N'CRITICAL')),
    CONSTRAINT CK_ops_FieldIssue_Status CHECK (Status IN (N'OPEN', N'IN_PROGRESS', N'RESOLVED', N'VERIFIED', N'CANCELLED')),
    -- a resolved issue always says what was done and by whom
    CONSTRAINT CK_ops_FieldIssue_Resolved CHECK (Status NOT IN (N'RESOLVED', N'VERIFIED') OR (Resolution IS NOT NULL AND ResolvedBy IS NOT NULL AND ResolvedAt IS NOT NULL)),
    -- four-eyes held by the database: the verifier is never the person who resolved the issue
    CONSTRAINT CK_ops_FieldIssue_FourEyes CHECK (Status <> N'VERIFIED' OR (VerifiedBy IS NOT NULL AND VerifiedAt IS NOT NULL AND VerifiedBy <> ResolvedBy)),
    CONSTRAINT CK_ops_FieldIssue_Cancelled CHECK (Status <> N'CANCELLED' OR StatusNote IS NOT NULL),
    CONSTRAINT CK_ops_FieldIssue_Geo CHECK ((Latitude IS NULL AND Longitude IS NULL) OR (Latitude BETWEEN -90 AND 90 AND Longitude BETWEEN -180 AND 180))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_ops_FieldIssue_No' AND object_id = OBJECT_ID(N'ops.FieldIssue'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_ops_FieldIssue_No ON ops.FieldIssue (CompanyId, IssueNo);
-- offline drafts are sent again until the device sees the answer: the same client request id never creates a second issue
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_ops_FieldIssue_ClientRequest' AND object_id = OBJECT_ID(N'ops.FieldIssue'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_ops_FieldIssue_ClientRequest ON ops.FieldIssue (TenantId, ClientRequestId) WHERE ClientRequestId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ops_FieldIssue_Project' AND object_id = OBJECT_ID(N'ops.FieldIssue'))
    CREATE NONCLUSTERED INDEX IX_ops_FieldIssue_Project ON ops.FieldIssue (ProjectId, Status) INCLUDE (Severity, DueDate, IssueType);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ops_FieldIssue_CompanyId' AND object_id = OBJECT_ID(N'ops.FieldIssue'))
    CREATE NONCLUSTERED INDEX IX_ops_FieldIssue_CompanyId ON ops.FieldIssue (CompanyId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ops_FieldIssue_WbsItemId' AND object_id = OBJECT_ID(N'ops.FieldIssue'))
    CREATE NONCLUSTERED INDEX IX_ops_FieldIssue_WbsItemId ON ops.FieldIssue (WbsItemId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ops_FieldIssue_AssigneeUserId' AND object_id = OBJECT_ID(N'ops.FieldIssue'))
    CREATE NONCLUSTERED INDEX IX_ops_FieldIssue_AssigneeUserId ON ops.FieldIssue (AssigneeUserId) WHERE AssigneeUserId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ops_FieldIssue_ResponsiblePartnerId' AND object_id = OBJECT_ID(N'ops.FieldIssue'))
    CREATE NONCLUSTERED INDEX IX_ops_FieldIssue_ResponsiblePartnerId ON ops.FieldIssue (ResponsiblePartnerId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ops_FieldIssue_ResolvedBy' AND object_id = OBJECT_ID(N'ops.FieldIssue'))
    CREATE NONCLUSTERED INDEX IX_ops_FieldIssue_ResolvedBy ON ops.FieldIssue (ResolvedBy);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ops_FieldIssue_VerifiedBy' AND object_id = OBJECT_ID(N'ops.FieldIssue'))
    CREATE NONCLUSTERED INDEX IX_ops_FieldIssue_VerifiedBy ON ops.FieldIssue (VerifiedBy);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ops_FieldIssue_NcrId' AND object_id = OBJECT_ID(N'ops.FieldIssue'))
    CREATE NONCLUSTERED INDEX IX_ops_FieldIssue_NcrId ON ops.FieldIssue (NcrId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ops_FieldIssue_IncidentId' AND object_id = OBJECT_ID(N'ops.FieldIssue'))
    CREATE NONCLUSTERED INDEX IX_ops_FieldIssue_IncidentId ON ops.FieldIssue (IncidentId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ops_FieldIssue_SiteDiaryId' AND object_id = OBJECT_ID(N'ops.FieldIssue'))
    CREATE NONCLUSTERED INDEX IX_ops_FieldIssue_SiteDiaryId ON ops.FieldIssue (SiteDiaryId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ops_FieldIssue_CreatedBy' AND object_id = OBJECT_ID(N'ops.FieldIssue'))
    CREATE NONCLUSTERED INDEX IX_ops_FieldIssue_CreatedBy ON ops.FieldIssue (CreatedBy);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ops_FieldIssue_UpdatedBy' AND object_id = OBJECT_ID(N'ops.FieldIssue'))
    CREATE NONCLUSTERED INDEX IX_ops_FieldIssue_UpdatedBy ON ops.FieldIssue (UpdatedBy);
GO

-- ------------------------------------------------------------------ site photos (existing table)
IF COL_LENGTH(N'ops.SitePhoto', N'FieldIssueId') IS NULL
    ALTER TABLE ops.SitePhoto ADD
        FieldIssueId bigint NULL CONSTRAINT FK_ops_SitePhoto_FieldIssueId REFERENCES ops.FieldIssue(Id),
        Stage nvarchar(10) NOT NULL CONSTRAINT DF_ops_SitePhoto_Stage DEFAULT (N'GENERAL'),
        ClientRequestId nvarchar(64) NULL,
        CONSTRAINT CK_ops_SitePhoto_Stage CHECK (Stage IN (N'BEFORE', N'AFTER', N'GENERAL')),
        CONSTRAINT CK_ops_SitePhoto_Geo CHECK ((Latitude IS NULL AND Longitude IS NULL) OR (Latitude BETWEEN -90 AND 90 AND Longitude BETWEEN -180 AND 180));
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ops_SitePhoto_FieldIssueId' AND object_id = OBJECT_ID(N'ops.SitePhoto'))
    CREATE NONCLUSTERED INDEX IX_ops_SitePhoto_FieldIssueId ON ops.SitePhoto (FieldIssueId) WHERE FieldIssueId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_ops_SitePhoto_ClientRequest' AND object_id = OBJECT_ID(N'ops.SitePhoto'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_ops_SitePhoto_ClientRequest ON ops.SitePhoto (TenantId, ClientRequestId) WHERE ClientRequestId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ops_SitePhoto_WbsItemId' AND object_id = OBJECT_ID(N'ops.SitePhoto'))
    CREATE NONCLUSTERED INDEX IX_ops_SitePhoto_WbsItemId ON ops.SitePhoto (WbsItemId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ops_SitePhoto_SiteDiaryId' AND object_id = OBJECT_ID(N'ops.SitePhoto'))
    CREATE NONCLUSTERED INDEX IX_ops_SitePhoto_SiteDiaryId ON ops.SitePhoto (SiteDiaryId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ops_SitePhoto_IncidentId' AND object_id = OBJECT_ID(N'ops.SitePhoto'))
    CREATE NONCLUSTERED INDEX IX_ops_SitePhoto_IncidentId ON ops.SitePhoto (IncidentId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ops_SitePhoto_CreatedBy' AND object_id = OBJECT_ID(N'ops.SitePhoto'))
    CREATE NONCLUSTERED INDEX IX_ops_SitePhoto_CreatedBy ON ops.SitePhoto (CreatedBy);
GO

-- ------------------------------------------------------------------ cost anomalies
IF OBJECT_ID(N'fin.CostAnomaly', N'U') IS NULL
CREATE TABLE fin.CostAnomaly (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_fin_CostAnomaly PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_fin_CostAnomaly_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_fin_CostAnomaly_CompanyId REFERENCES core.Company(Id),
    ProjectId bigint NOT NULL CONSTRAINT FK_fin_CostAnomaly_ProjectId REFERENCES prj.Project(Id),
    RuleCode nvarchar(40) NOT NULL,
    Severity nvarchar(10) NOT NULL,
    Confidence decimal(4,3) NOT NULL,
    Title nvarchar(300) NOT NULL,
    Explanation nvarchar(2000) NOT NULL,
    Suggestion nvarchar(2000) NOT NULL,
    ActualValue decimal(19,4) NULL,
    ExpectedValue decimal(19,4) NULL,
    DeviationPct decimal(12,2) NULL,
    AmountAtRisk decimal(19,4) NULL,
    SourceType nvarchar(50) NOT NULL,
    SourceId bigint NULL,
    SourceRef nvarchar(100) NULL,
    EvidenceJson nvarchar(max) NOT NULL,
    Fingerprint nvarchar(200) NOT NULL,
    Status nvarchar(20) NOT NULL CONSTRAINT DF_fin_CostAnomaly_Status DEFAULT (N'OPEN'),
    FirstDetectedAt datetime2(3) NOT NULL,
    LastDetectedAt datetime2(3) NOT NULL,
    ResolutionNote nvarchar(1000) NULL,
    ResolvedBy bigint NULL CONSTRAINT FK_fin_CostAnomaly_ResolvedBy REFERENCES core.AppUser(Id),
    ResolvedAt datetime2(3) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_fin_CostAnomaly_CreatedAt DEFAULT (sysutcdatetime()),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_fin_CostAnomaly_Rule CHECK (RuleCode IN (N'PRICE_ABOVE_HISTORY', N'DUPLICATE_INVOICE', N'OVER_BUDGET', N'UNALLOCATED_COST',
        N'MATERIAL_OVER_NORM', N'COST_AHEAD_OF_PROGRESS', N'PAYABLE_EXCEEDS_CONTRACT')),
    CONSTRAINT CK_fin_CostAnomaly_Severity CHECK (Severity IN (N'LOW', N'MEDIUM', N'HIGH')),
    CONSTRAINT CK_fin_CostAnomaly_Confidence CHECK (Confidence BETWEEN 0 AND 1),
    CONSTRAINT CK_fin_CostAnomaly_Status CHECK (Status IN (N'OPEN', N'ACKNOWLEDGED', N'RESOLVED', N'DISMISSED', N'CLEARED')),
    CONSTRAINT CK_fin_CostAnomaly_Note CHECK (Status NOT IN (N'RESOLVED', N'DISMISSED') OR (ResolutionNote IS NOT NULL AND ResolvedBy IS NOT NULL))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_fin_CostAnomaly_Fingerprint' AND object_id = OBJECT_ID(N'fin.CostAnomaly'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_fin_CostAnomaly_Fingerprint ON fin.CostAnomaly (TenantId, Fingerprint);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_CostAnomaly_Project' AND object_id = OBJECT_ID(N'fin.CostAnomaly'))
    CREATE NONCLUSTERED INDEX IX_fin_CostAnomaly_Project ON fin.CostAnomaly (ProjectId, Status);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_CostAnomaly_CompanyId' AND object_id = OBJECT_ID(N'fin.CostAnomaly'))
    CREATE NONCLUSTERED INDEX IX_fin_CostAnomaly_CompanyId ON fin.CostAnomaly (CompanyId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_CostAnomaly_ResolvedBy' AND object_id = OBJECT_ID(N'fin.CostAnomaly'))
    CREATE NONCLUSTERED INDEX IX_fin_CostAnomaly_ResolvedBy ON fin.CostAnomaly (ResolvedBy);
GO

-- ------------------------------------------------------------------ profit snapshots
IF OBJECT_ID(N'fin.ProfitSnapshot', N'U') IS NULL
CREATE TABLE fin.ProfitSnapshot (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_fin_ProfitSnapshot PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_fin_ProfitSnapshot_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_fin_ProfitSnapshot_CompanyId REFERENCES core.Company(Id),
    ProjectId bigint NOT NULL CONSTRAINT FK_fin_ProfitSnapshot_ProjectId REFERENCES prj.Project(Id),
    SnapshotDate date NOT NULL,
    Source nvarchar(20) NOT NULL,
    RevenueAtCompletion decimal(19,4) NULL,
    RevenueSource nvarchar(20) NOT NULL,
    Budget decimal(19,4) NOT NULL,
    Committed decimal(19,4) NOT NULL,
    Incurred decimal(19,4) NOT NULL,
    Settled decimal(19,4) NOT NULL,
    EstimateAtCompletion decimal(19,4) NOT NULL,
    ProjectedProfit decimal(19,4) NULL,
    MarginPct decimal(9,4) NULL,
    ProgressPercent decimal(5,2) NOT NULL,
    EarnedValue decimal(19,4) NULL,
    PlannedValue decimal(19,4) NULL,
    Cpi decimal(9,4) NULL,
    Spi decimal(9,4) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_fin_ProfitSnapshot_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_fin_ProfitSnapshot_CreatedBy REFERENCES core.AppUser(Id),
    CONSTRAINT UQ_fin_ProfitSnapshot_Day UNIQUE (ProjectId, SnapshotDate),
    CONSTRAINT CK_fin_ProfitSnapshot_Source CHECK (Source IN (N'SCHEDULED', N'MANUAL')),
    CONSTRAINT CK_fin_ProfitSnapshot_Revenue CHECK (RevenueSource IN (N'CONTRACT', N'PROJECT', N'NONE')),
    CONSTRAINT CK_fin_ProfitSnapshot_Ev CHECK ((Cpi IS NULL OR EarnedValue IS NOT NULL) AND (Spi IS NULL OR PlannedValue IS NOT NULL))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_ProfitSnapshot_CompanyId' AND object_id = OBJECT_ID(N'fin.ProfitSnapshot'))
    CREATE NONCLUSTERED INDEX IX_fin_ProfitSnapshot_CompanyId ON fin.ProfitSnapshot (CompanyId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_ProfitSnapshot_CreatedBy' AND object_id = OBJECT_ID(N'fin.ProfitSnapshot'))
    CREATE NONCLUSTERED INDEX IX_fin_ProfitSnapshot_CreatedBy ON fin.ProfitSnapshot (CreatedBy);
GO

-- ------------------------------------------------------------------ event bus hardening
IF COL_LENGTH(N'ai.BusinessEvent', N'SchemaVersion') IS NULL
    ALTER TABLE ai.BusinessEvent ADD
        SchemaVersion int NOT NULL CONSTRAINT DF_ai_BusinessEvent_SchemaVersion DEFAULT (1),
        CorrelationId nvarchar(64) NULL,
        NextAttemptAt datetime2(3) NULL;
GO
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_ai_BusinessEvent_Status'
           AND definition NOT LIKE N'%DEAD_LETTER%')
BEGIN
    ALTER TABLE ai.BusinessEvent DROP CONSTRAINT CK_ai_BusinessEvent_Status;
    ALTER TABLE ai.BusinessEvent ADD CONSTRAINT CK_ai_BusinessEvent_Status
        CHECK (Status IN (N'PENDING', N'DISPATCHED', N'NO_SUBSCRIBER', N'SUPPRESSED', N'FAILED', N'DEAD_LETTER'));
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_BusinessEvent_Pending' AND object_id = OBJECT_ID(N'ai.BusinessEvent'))
    CREATE NONCLUSTERED INDEX IX_ai_BusinessEvent_Pending ON ai.BusinessEvent (NextAttemptAt, Id) WHERE Status = N'PENDING';
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_BusinessEvent_Correlation' AND object_id = OBJECT_ID(N'ai.BusinessEvent'))
    CREATE NONCLUSTERED INDEX IX_ai_BusinessEvent_Correlation ON ai.BusinessEvent (TenantId, CorrelationId) WHERE CorrelationId IS NOT NULL;
GO

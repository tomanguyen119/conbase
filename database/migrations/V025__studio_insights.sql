-- Report Studio Phase 7: advanced BI intelligence (forecast, anomaly detection, period variance, cross-module analysis with recommendations).
-- Every analysis is computed by the server from semantic queries run with the requesting user's rights (origin INSIGHT in rpt.QueryLog); nothing
-- here stores business data. rpt.InsightRun is the history of the analyses a user ran (request, counts, the deterministic summary and, when asked,
-- the AI narrative with its status) – the AI only rewrites facts the server computed and never sees rows, SQL or other tenants.
IF OBJECT_ID(N'rpt.InsightRun', N'U') IS NULL
CREATE TABLE rpt.InsightRun (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_rpt_InsightRun PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL,
    CompanyId bigint NOT NULL,
    UserId bigint NOT NULL,
    Kind nvarchar(20) NOT NULL,                -- FORECAST · ANOMALY · VARIANCE · CROSS_MODULE
    MeasureCode nvarchar(60) NULL,
    DimensionCode nvarchar(60) NULL,
    RequestJson nvarchar(max) NOT NULL,
    Status nvarchar(20) NOT NULL,              -- OK · INSUFFICIENT (not enough data: said so, no numbers invented)
    FindingCount int NOT NULL CONSTRAINT DF_rpt_InsightRun_FindingCount DEFAULT (0),
    AnomalyCount int NOT NULL CONSTRAINT DF_rpt_InsightRun_AnomalyCount DEFAULT (0),
    RecommendationCount int NOT NULL CONSTRAINT DF_rpt_InsightRun_RecommendationCount DEFAULT (0),
    Summary nvarchar(max) NULL,                -- deterministic summary built from the computed facts
    NarrativeStatus nvarchar(20) NULL,         -- NULL (not asked) · OK · NO_PERMISSION · NO_PROVIDER · BUDGET · REFUSED · ERROR · EMPTY
    Narrative nvarchar(max) NULL,
    Model nvarchar(100) NULL,
    TokensIn int NOT NULL CONSTRAINT DF_rpt_InsightRun_TokensIn DEFAULT (0),
    TokensOut int NOT NULL CONSTRAINT DF_rpt_InsightRun_TokensOut DEFAULT (0),
    DurationMs int NOT NULL CONSTRAINT DF_rpt_InsightRun_DurationMs DEFAULT (0),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_rpt_InsightRun_CreatedAt DEFAULT (sysutcdatetime()),
    CONSTRAINT FK_rpt_InsightRun_Tenant FOREIGN KEY (TenantId) REFERENCES core.Tenant (Id),
    CONSTRAINT FK_rpt_InsightRun_User FOREIGN KEY (UserId) REFERENCES core.AppUser (Id),
    CONSTRAINT CK_rpt_InsightRun_Kind CHECK (Kind IN (N'FORECAST', N'ANOMALY', N'VARIANCE', N'CROSS_MODULE')),
    CONSTRAINT CK_rpt_InsightRun_Status CHECK (Status IN (N'OK', N'INSUFFICIENT')),
    CONSTRAINT CK_rpt_InsightRun_Narrative CHECK (NarrativeStatus IS NULL
        OR NarrativeStatus IN (N'OK', N'NO_PERMISSION', N'NO_PROVIDER', N'BUDGET', N'REFUSED', N'ERROR', N'EMPTY')),
    CONSTRAINT CK_rpt_InsightRun_NarrativeText CHECK (NarrativeStatus = N'OK' OR Narrative IS NULL)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_InsightRun_User' AND object_id = OBJECT_ID(N'rpt.InsightRun'))
    CREATE NONCLUSTERED INDEX IX_rpt_InsightRun_User ON rpt.InsightRun (UserId, TenantId, CreatedAt DESC);
GO
-- New query origin for the analyses (same read-only engine, same log).
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_rpt_QueryLog_Origin')
    ALTER TABLE rpt.QueryLog DROP CONSTRAINT CK_rpt_QueryLog_Origin;
GO
ALTER TABLE rpt.QueryLog ADD CONSTRAINT CK_rpt_QueryLog_Origin
    CHECK (Origin IN (N'EXPLORE', N'REPORT', N'WIDGET', N'AI', N'SCHEDULE', N'EXPORT', N'INSIGHT'));
GO

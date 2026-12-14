-- Report Studio Phase 2: report builder on the semantic layer, reusing rpt.Report (sharing, visibility, audit) instead of a parallel table.
-- 1) rpt.Report gains ReportKind: SOURCE (phase-6 single-source report: DataSourceId + QueryJson) or STUDIO (multi-section definition over the
--    semantic layer: DefinitionJson), plus CurrentVersion. Existing reports are SOURCE and keep working unchanged.
-- 2) rpt.ReportVersion: immutable snapshot of every saved STUDIO definition (restore = new version from an old snapshot).
-- The definition stores only measure / dimension codes, report calculations (formula text) and filters – never SQL; it is re-validated and
-- permission-checked on every run for the user who runs it.

-- ---------------------------------------------------------------- 1) rpt.Report kinds
IF COL_LENGTH(N'rpt.Report', N'ReportKind') IS NULL
    ALTER TABLE rpt.Report ADD ReportKind nvarchar(20) NOT NULL CONSTRAINT DF_rpt_Report_ReportKind DEFAULT (N'SOURCE'),
        DefinitionJson nvarchar(max) NULL,
        CurrentVersion int NOT NULL CONSTRAINT DF_rpt_Report_CurrentVersion DEFAULT (1);
GO
IF EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID(N'rpt.Report') AND name = N'DataSourceId' AND is_nullable = 0)
BEGIN
    DROP INDEX IX_rpt_Report_DataSourceId ON rpt.Report;
    ALTER TABLE rpt.Report ALTER COLUMN DataSourceId bigint NULL;
    CREATE NONCLUSTERED INDEX IX_rpt_Report_DataSourceId ON rpt.Report (DataSourceId);
END
GO
IF EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID(N'rpt.Report') AND name = N'QueryJson' AND is_nullable = 0)
    ALTER TABLE rpt.Report ALTER COLUMN QueryJson nvarchar(max) NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_rpt_Report_Kind')
    ALTER TABLE rpt.Report ADD CONSTRAINT CK_rpt_Report_Kind CHECK (
        (ReportKind = N'SOURCE' AND DataSourceId IS NOT NULL AND QueryJson IS NOT NULL)
        OR (ReportKind = N'STUDIO' AND DefinitionJson IS NOT NULL AND DataSourceId IS NULL));
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_rpt_Report_CurrentVersion')
    ALTER TABLE rpt.Report ADD CONSTRAINT CK_rpt_Report_CurrentVersion CHECK (CurrentVersion >= 1);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_Report_Kind' AND object_id = OBJECT_ID(N'rpt.Report'))
    CREATE NONCLUSTERED INDEX IX_rpt_Report_Kind ON rpt.Report (TenantId, ReportKind) WHERE IsDeleted = 0;
GO

-- ---------------------------------------------------------------- 2) version history
IF OBJECT_ID(N'rpt.ReportVersion', N'U') IS NULL
CREATE TABLE rpt.ReportVersion (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_rpt_ReportVersion PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL,
    ReportId bigint NOT NULL,
    Version int NOT NULL,
    ReportName nvarchar(255) NOT NULL,
    DefinitionJson nvarchar(max) NOT NULL,
    ChangeNote nvarchar(500) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_rpt_ReportVersion_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NOT NULL,
    CONSTRAINT FK_rpt_ReportVersion_Tenant FOREIGN KEY (TenantId) REFERENCES core.Tenant (Id),
    CONSTRAINT FK_rpt_ReportVersion_Report FOREIGN KEY (ReportId) REFERENCES rpt.Report (Id),
    CONSTRAINT FK_rpt_ReportVersion_CreatedBy FOREIGN KEY (CreatedBy) REFERENCES core.AppUser (Id),
    CONSTRAINT UX_rpt_ReportVersion UNIQUE (ReportId, Version),
    CONSTRAINT CK_rpt_ReportVersion_Version CHECK (Version >= 1)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_ReportVersion_TenantId' AND object_id = OBJECT_ID(N'rpt.ReportVersion'))
    CREATE NONCLUSTERED INDEX IX_rpt_ReportVersion_TenantId ON rpt.ReportVersion (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_ReportVersion_CreatedBy' AND object_id = OBJECT_ID(N'rpt.ReportVersion'))
    CREATE NONCLUSTERED INDEX IX_rpt_ReportVersion_CreatedBy ON rpt.ReportVersion (CreatedBy);
GO

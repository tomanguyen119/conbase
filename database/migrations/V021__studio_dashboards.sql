-- Report Studio Phase 3: dashboard builder on the semantic layer, reusing rpt.Dashboard (sharing, visibility, audit) instead of a parallel table.
-- 1) rpt.Dashboard gains DashboardKind: SOURCE (phase-6 board whose widgets live in rpt.Widget) or STUDIO (definition over the semantic layer:
--    widgets, global filters, cross-filter and drill settings in DefinitionJson), plus CurrentVersion. Existing boards are SOURCE, unchanged.
-- 2) rpt.DashboardVersion: immutable snapshot of every saved STUDIO definition (restore = new version from an old snapshot).
-- 3) rpt.DashboardRole: a STUDIO dashboard proposed as the home dashboard of a role. It never widens data access: every widget still runs
--    with the rights of the person who opens it.
-- The definition stores only measure / dimension codes, calculation formulas and filters – never SQL.

-- ---------------------------------------------------------------- 1) rpt.Dashboard kinds
IF COL_LENGTH(N'rpt.Dashboard', N'DashboardKind') IS NULL
    ALTER TABLE rpt.Dashboard ADD DashboardKind nvarchar(20) NOT NULL CONSTRAINT DF_rpt_Dashboard_DashboardKind DEFAULT (N'SOURCE'),
        DefinitionJson nvarchar(max) NULL,
        CurrentVersion int NOT NULL CONSTRAINT DF_rpt_Dashboard_CurrentVersion DEFAULT (1);
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_rpt_Dashboard_Kind')
    ALTER TABLE rpt.Dashboard ADD CONSTRAINT CK_rpt_Dashboard_Kind CHECK (
        (DashboardKind = N'SOURCE' AND DefinitionJson IS NULL) OR (DashboardKind = N'STUDIO' AND DefinitionJson IS NOT NULL));
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_rpt_Dashboard_CurrentVersion')
    ALTER TABLE rpt.Dashboard ADD CONSTRAINT CK_rpt_Dashboard_CurrentVersion CHECK (CurrentVersion >= 1);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_Dashboard_Kind' AND object_id = OBJECT_ID(N'rpt.Dashboard'))
    CREATE NONCLUSTERED INDEX IX_rpt_Dashboard_Kind ON rpt.Dashboard (TenantId, DashboardKind) WHERE IsDeleted = 0;
GO

-- ---------------------------------------------------------------- 2) version history
IF OBJECT_ID(N'rpt.DashboardVersion', N'U') IS NULL
CREATE TABLE rpt.DashboardVersion (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_rpt_DashboardVersion PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL,
    DashboardId bigint NOT NULL,
    Version int NOT NULL,
    DashboardName nvarchar(255) NOT NULL,
    DefinitionJson nvarchar(max) NOT NULL,
    ChangeNote nvarchar(500) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_rpt_DashboardVersion_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NOT NULL,
    CONSTRAINT FK_rpt_DashboardVersion_Tenant FOREIGN KEY (TenantId) REFERENCES core.Tenant (Id),
    CONSTRAINT FK_rpt_DashboardVersion_Dashboard FOREIGN KEY (DashboardId) REFERENCES rpt.Dashboard (Id),
    CONSTRAINT FK_rpt_DashboardVersion_CreatedBy FOREIGN KEY (CreatedBy) REFERENCES core.AppUser (Id),
    CONSTRAINT UX_rpt_DashboardVersion UNIQUE (DashboardId, Version),
    CONSTRAINT CK_rpt_DashboardVersion_Version CHECK (Version >= 1)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_DashboardVersion_TenantId' AND object_id = OBJECT_ID(N'rpt.DashboardVersion'))
    CREATE NONCLUSTERED INDEX IX_rpt_DashboardVersion_TenantId ON rpt.DashboardVersion (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_DashboardVersion_CreatedBy' AND object_id = OBJECT_ID(N'rpt.DashboardVersion'))
    CREATE NONCLUSTERED INDEX IX_rpt_DashboardVersion_CreatedBy ON rpt.DashboardVersion (CreatedBy);
GO

-- ---------------------------------------------------------------- 3) home dashboard per role
IF OBJECT_ID(N'rpt.DashboardRole', N'U') IS NULL
CREATE TABLE rpt.DashboardRole (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_rpt_DashboardRole PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL,
    DashboardId bigint NOT NULL,
    RoleId bigint NOT NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_rpt_DashboardRole_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NOT NULL,
    CONSTRAINT FK_rpt_DashboardRole_Tenant FOREIGN KEY (TenantId) REFERENCES core.Tenant (Id),
    CONSTRAINT FK_rpt_DashboardRole_Dashboard FOREIGN KEY (DashboardId) REFERENCES rpt.Dashboard (Id),
    CONSTRAINT FK_rpt_DashboardRole_Role FOREIGN KEY (RoleId) REFERENCES core.Role (Id),
    CONSTRAINT FK_rpt_DashboardRole_CreatedBy FOREIGN KEY (CreatedBy) REFERENCES core.AppUser (Id),
    CONSTRAINT UX_rpt_DashboardRole UNIQUE (DashboardId, RoleId)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_DashboardRole_TenantId' AND object_id = OBJECT_ID(N'rpt.DashboardRole'))
    CREATE NONCLUSTERED INDEX IX_rpt_DashboardRole_TenantId ON rpt.DashboardRole (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_DashboardRole_RoleId' AND object_id = OBJECT_ID(N'rpt.DashboardRole'))
    CREATE NONCLUSTERED INDEX IX_rpt_DashboardRole_RoleId ON rpt.DashboardRole (RoleId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_DashboardRole_CreatedBy' AND object_id = OBJECT_ID(N'rpt.DashboardRole'))
    CREATE NONCLUSTERED INDEX IX_rpt_DashboardRole_CreatedBy ON rpt.DashboardRole (CreatedBy);
GO

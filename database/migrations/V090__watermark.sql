-- V090: Watermark Management (spec N §35–§37, §40, §43). One versioned watermark policy per tenant plus the system defaults:
--   sec.WatermarkPolicy          head row per tenant (TenantId NULL = system defaults, written only by migrations – Conbase has no platform-admin
--                                role, so no API can change it); points to the current version; rowversion for optimistic concurrency
--   sec.WatermarkPolicyVersion   every save is a new IMMUTABLE version (history; the resolved version number goes into the export audit log)
--   sec.WatermarkTemplate        designer settings of a version (text with {VARIABLES}, logo, font, size, colour, opacity, rotation, position…)
--   sec.WatermarkRule            scope (SYSTEM/TENANT/ROLE/USER/MODULE/DOCUMENT_TYPE/CLASSIFICATION) × format × purpose with tri-state toggles
--                                (NULL = inherit); the most specific matching rule wins per toggle
--   sec.WatermarkAsset           logos (PNG/JPG checked by magic bytes, ≤ 1 MB) kept in file storage; immutable, so old versions keep rendering
-- Names follow the existing `sec` schema (singular PascalCase) instead of Security_WatermarkPolicies & co. Export policies, document classifications
-- and the export audit log belong to the Export Security Pipeline (separate migration).
-- DEFAULT = OFF: the system defaults disable every watermark, so all exports stay byte-identical until a tenant admin turns it on.
-- Rollback: database/rollback/V090__watermark.down.sql (refuses once a tenant saved a watermark policy or uploaded a logo).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF SCHEMA_ID(N'sec') IS NULL EXEC(N'CREATE SCHEMA [sec]');
GO
IF OBJECT_ID(N'sec.WatermarkAsset', N'U') IS NULL
CREATE TABLE sec.WatermarkAsset (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_sec_WatermarkAsset PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_sec_WatermarkAsset_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    AssetName nvarchar(150) NOT NULL,
    AssetKind nvarchar(20) NOT NULL CONSTRAINT DF_sec_WatermarkAsset_Kind DEFAULT (N'COMPANY_LOGO'),
    ContentType nvarchar(50) NOT NULL,
    FileSize int NOT NULL,
    Width int NOT NULL,
    Height int NOT NULL,
    Sha256 char(64) NOT NULL,
    StorageKey nvarchar(400) NOT NULL,
    IsArchived bit NOT NULL CONSTRAINT DF_sec_WatermarkAsset_Archived DEFAULT (0),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_sec_WatermarkAsset_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy bigint NULL CONSTRAINT FK_sec_WatermarkAsset_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_sec_WatermarkAsset_Kind CHECK (AssetKind IN (N'COMPANY_LOGO', N'CONBASE_LOGO')),
    CONSTRAINT CK_sec_WatermarkAsset_Type CHECK (ContentType IN (N'image/png', N'image/jpeg')),
    CONSTRAINT CK_sec_WatermarkAsset_Size CHECK (FileSize BETWEEN 1 AND 1048576 AND Width BETWEEN 1 AND 4096 AND Height BETWEEN 1 AND 4096)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_WatermarkAsset_TenantId' AND object_id = OBJECT_ID(N'sec.WatermarkAsset'))
    CREATE NONCLUSTERED INDEX IX_sec_WatermarkAsset_TenantId ON sec.WatermarkAsset (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_WatermarkAsset_CreatedBy' AND object_id = OBJECT_ID(N'sec.WatermarkAsset'))
    CREATE NONCLUSTERED INDEX IX_sec_WatermarkAsset_CreatedBy ON sec.WatermarkAsset (CreatedBy) WHERE CreatedBy IS NOT NULL;
GO
IF OBJECT_ID(N'sec.WatermarkPolicy', N'U') IS NULL
CREATE TABLE sec.WatermarkPolicy (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_sec_WatermarkPolicy PRIMARY KEY CLUSTERED,
    TenantId bigint NULL CONSTRAINT FK_sec_WatermarkPolicy_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),   -- NULL = system defaults
    CurrentVersionNo int NOT NULL CONSTRAINT DF_sec_WatermarkPolicy_Version DEFAULT (0),
    UpdatedAt datetime2(3) NOT NULL CONSTRAINT DF_sec_WatermarkPolicy_UpdatedAt DEFAULT (SYSUTCDATETIME()),
    UpdatedBy bigint NULL CONSTRAINT FK_sec_WatermarkPolicy_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_sec_WatermarkPolicy_Version CHECK (CurrentVersionNo >= 0)
);
GO
-- one policy per tenant and exactly one system row (a unique index allows a single NULL)
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_sec_WatermarkPolicy_TenantId' AND object_id = OBJECT_ID(N'sec.WatermarkPolicy'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_sec_WatermarkPolicy_TenantId ON sec.WatermarkPolicy (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_WatermarkPolicy_UpdatedBy' AND object_id = OBJECT_ID(N'sec.WatermarkPolicy'))
    CREATE NONCLUSTERED INDEX IX_sec_WatermarkPolicy_UpdatedBy ON sec.WatermarkPolicy (UpdatedBy) WHERE UpdatedBy IS NOT NULL;
GO
IF OBJECT_ID(N'sec.WatermarkPolicyVersion', N'U') IS NULL
CREATE TABLE sec.WatermarkPolicyVersion (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_sec_WatermarkPolicyVersion PRIMARY KEY CLUSTERED,
    PolicyId bigint NOT NULL CONSTRAINT FK_sec_WatermarkPolicyVersion_PolicyId FOREIGN KEY REFERENCES sec.WatermarkPolicy (Id),
    TenantId bigint NULL CONSTRAINT FK_sec_WatermarkPolicyVersion_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    VersionNo int NOT NULL,
    CopyrightText nvarchar(200) NULL,
    AllowUserEmail bit NOT NULL CONSTRAINT DF_sec_WatermarkPolicyVersion_Email DEFAULT (0),
    AllowIpAddress bit NOT NULL CONSTRAINT DF_sec_WatermarkPolicyVersion_Ip DEFAULT (0),
    AllowSessionId bit NOT NULL CONSTRAINT DF_sec_WatermarkPolicyVersion_Session DEFAULT (0),
    UiModules nvarchar(1000) NULL,                        -- screens with the UI watermark: comma list of screen codes, ALL, or NULL = none
    UiTemplateKey nvarchar(40) NULL,
    ChangeNote nvarchar(500) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_sec_WatermarkPolicyVersion_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy bigint NULL CONSTRAINT FK_sec_WatermarkPolicyVersion_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    CONSTRAINT UQ_sec_WatermarkPolicyVersion UNIQUE (PolicyId, VersionNo),
    CONSTRAINT CK_sec_WatermarkPolicyVersion_No CHECK (VersionNo >= 1)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_WatermarkPolicyVersion_TenantId' AND object_id = OBJECT_ID(N'sec.WatermarkPolicyVersion'))
    CREATE NONCLUSTERED INDEX IX_sec_WatermarkPolicyVersion_TenantId ON sec.WatermarkPolicyVersion (TenantId) WHERE TenantId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_WatermarkPolicyVersion_CreatedBy' AND object_id = OBJECT_ID(N'sec.WatermarkPolicyVersion'))
    CREATE NONCLUSTERED INDEX IX_sec_WatermarkPolicyVersion_CreatedBy ON sec.WatermarkPolicyVersion (CreatedBy) WHERE CreatedBy IS NOT NULL;
GO
IF OBJECT_ID(N'sec.WatermarkTemplate', N'U') IS NULL
CREATE TABLE sec.WatermarkTemplate (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_sec_WatermarkTemplate PRIMARY KEY CLUSTERED,
    PolicyVersionId bigint NOT NULL CONSTRAINT FK_sec_WatermarkTemplate_PolicyVersionId FOREIGN KEY REFERENCES sec.WatermarkPolicyVersion (Id),
    TenantId bigint NULL CONSTRAINT FK_sec_WatermarkTemplate_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    TemplateKey nvarchar(40) NOT NULL,
    TemplateName nvarchar(150) NOT NULL,
    ContentText nvarchar(500) NOT NULL,
    HeaderText nvarchar(300) NULL,
    FooterText nvarchar(300) NULL,
    FontFamily nvarchar(60) NOT NULL,
    FontSize decimal(5,1) NOT NULL,
    ColorHex char(7) NOT NULL,
    Opacity decimal(4,2) NOT NULL,
    RotationDegrees decimal(5,1) NOT NULL,
    Position nvarchar(30) NOT NULL,
    SpacingX decimal(7,1) NOT NULL,
    SpacingY decimal(7,1) NOT NULL,
    LogoAssetId bigint NULL CONSTRAINT FK_sec_WatermarkTemplate_LogoAssetId FOREIGN KEY REFERENCES sec.WatermarkAsset (Id),
    Layer nvarchar(20) NOT NULL CONSTRAINT DF_sec_WatermarkTemplate_Layer DEFAULT (N'OVERLAY'),
    CONSTRAINT UQ_sec_WatermarkTemplate_Key UNIQUE (PolicyVersionId, TemplateKey),
    CONSTRAINT CK_sec_WatermarkTemplate_Position CHECK (Position IN (N'CENTER', N'TOP_LEFT', N'TOP_RIGHT', N'BOTTOM_LEFT', N'BOTTOM_RIGHT', N'DIAGONAL_REPEAT', N'FULL_PAGE_PATTERN')),
    CONSTRAINT CK_sec_WatermarkTemplate_Layer CHECK (Layer IN (N'OVERLAY', N'BACKGROUND')),
    CONSTRAINT CK_sec_WatermarkTemplate_Ranges CHECK (FontSize BETWEEN 6 AND 144 AND Opacity BETWEEN 0.02 AND 1 AND RotationDegrees BETWEEN -90 AND 90
        AND SpacingX BETWEEN 40 AND 2000 AND SpacingY BETWEEN 40 AND 2000)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_WatermarkTemplate_TenantId' AND object_id = OBJECT_ID(N'sec.WatermarkTemplate'))
    CREATE NONCLUSTERED INDEX IX_sec_WatermarkTemplate_TenantId ON sec.WatermarkTemplate (TenantId) WHERE TenantId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_WatermarkTemplate_LogoAssetId' AND object_id = OBJECT_ID(N'sec.WatermarkTemplate'))
    CREATE NONCLUSTERED INDEX IX_sec_WatermarkTemplate_LogoAssetId ON sec.WatermarkTemplate (LogoAssetId) WHERE LogoAssetId IS NOT NULL;
GO
IF OBJECT_ID(N'sec.WatermarkRule', N'U') IS NULL
CREATE TABLE sec.WatermarkRule (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_sec_WatermarkRule PRIMARY KEY CLUSTERED,
    PolicyVersionId bigint NOT NULL CONSTRAINT FK_sec_WatermarkRule_PolicyVersionId FOREIGN KEY REFERENCES sec.WatermarkPolicyVersion (Id),
    TenantId bigint NULL CONSTRAINT FK_sec_WatermarkRule_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    SortOrder int NOT NULL,
    ScopeType nvarchar(20) NOT NULL,
    ScopeValue nvarchar(100) NULL,          -- role id or TENANT_ADMIN · user id · module code · document type · classification
    Format nvarchar(10) NULL,               -- NULL = every format
    Purpose nvarchar(10) NULL,              -- NULL = every purpose (UI, PREVIEW, EXPORT, PRINT, DOWNLOAD)
    EnableWatermark bit NULL,               -- NULL = inherit from the less specific rule
    EnableUi bit NULL,
    EnableDocument bit NULL,
    EnableExport bit NULL,
    EnablePrint bit NULL,
    EnableDynamic bit NULL,
    EnableInvisible bit NULL,
    EnableConfidential bit NULL,
    EnableAudit bit NULL,
    TemplateKey nvarchar(40) NULL,
    Note nvarchar(200) NULL,
    CONSTRAINT CK_sec_WatermarkRule_Scope CHECK (ScopeType IN (N'SYSTEM', N'TENANT', N'ROLE', N'USER', N'MODULE', N'DOCUMENT_TYPE', N'CLASSIFICATION')),
    CONSTRAINT CK_sec_WatermarkRule_Value CHECK ((ScopeType IN (N'SYSTEM', N'TENANT') AND ScopeValue IS NULL) OR (ScopeType NOT IN (N'SYSTEM', N'TENANT') AND ScopeValue IS NOT NULL)),
    CONSTRAINT CK_sec_WatermarkRule_System CHECK (ScopeType <> N'SYSTEM' OR TenantId IS NULL),
    CONSTRAINT CK_sec_WatermarkRule_Purpose CHECK (Purpose IS NULL OR Purpose IN (N'UI', N'PREVIEW', N'EXPORT', N'PRINT', N'DOWNLOAD'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_WatermarkRule_PolicyVersionId' AND object_id = OBJECT_ID(N'sec.WatermarkRule'))
    CREATE NONCLUSTERED INDEX IX_sec_WatermarkRule_PolicyVersionId ON sec.WatermarkRule (PolicyVersionId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_WatermarkRule_TenantId' AND object_id = OBJECT_ID(N'sec.WatermarkRule'))
    CREATE NONCLUSTERED INDEX IX_sec_WatermarkRule_TenantId ON sec.WatermarkRule (TenantId) WHERE TenantId IS NOT NULL;
GO
-- system defaults (version 1): everything OFF except audit tracking; built-in classification texts are in the application (spec §40)
IF NOT EXISTS (SELECT 1 FROM sec.WatermarkPolicy WHERE TenantId IS NULL)
BEGIN
    DECLARE @pid bigint, @vid bigint;
    INSERT sec.WatermarkPolicy (TenantId, CurrentVersionNo) VALUES (NULL, 1);
    SET @pid = SCOPE_IDENTITY();
    INSERT sec.WatermarkPolicyVersion (PolicyId, TenantId, VersionNo, CopyrightText, ChangeNote)
    VALUES (@pid, NULL, 1, N'© CONBASE', N'Mặc định hệ thống: tắt watermark');
    SET @vid = SCOPE_IDENTITY();
    INSERT sec.WatermarkRule (PolicyVersionId, TenantId, SortOrder, ScopeType, ScopeValue, EnableWatermark, EnableUi, EnableDocument, EnableExport,
        EnablePrint, EnableDynamic, EnableInvisible, EnableConfidential, EnableAudit, Note)
    VALUES (@vid, NULL, 0, N'SYSTEM', NULL, 0, 0, 0, 0, 0, 1, 0, 1, 1, N'Mặc định hệ thống');
END
GO

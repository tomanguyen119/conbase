-- Report Studio Phase 5: Excel & image template intelligence.
-- A template is an uploaded .xlsx (read as data: no macro, no recalculation, formulas kept as text) or a picture (only its labels, described by
-- the tenant's AI). Its layout (KPI / table / chart blocks) and the column → semantic model mapping (with confidence, editable by the uploader) are
-- kept here; the file itself is kept in file storage for the template-based Excel export. A template is private to its uploader and never holds
-- report data: the draft built from it is validated and previewed with the user's own rights and saved only through the report builder.
IF OBJECT_ID(N'rpt.ReportTemplate', N'U') IS NULL
CREATE TABLE rpt.ReportTemplate (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_rpt_ReportTemplate PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL,
    CreatedBy bigint NOT NULL,
    SourceKind nvarchar(10) NOT NULL,         -- EXCEL · IMAGE
    FileName nvarchar(255) NOT NULL,
    ContentType nvarchar(100) NOT NULL,
    StorageKey nvarchar(400) NOT NULL,
    FileSize bigint NOT NULL,
    Sha256 char(64) NOT NULL,
    LayoutJson nvarchar(max) NOT NULL,
    MappingJson nvarchar(max) NOT NULL,
    Status nvarchar(20) NOT NULL,             -- ANALYZED · FAILED
    Message nvarchar(1000) NULL,
    Model nvarchar(100) NULL,                 -- IMAGE: model that described the layout
    TokensIn int NOT NULL CONSTRAINT DF_rpt_ReportTemplate_TokensIn DEFAULT (0),
    TokensOut int NOT NULL CONSTRAINT DF_rpt_ReportTemplate_TokensOut DEFAULT (0),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_rpt_ReportTemplate_CreatedAt DEFAULT (sysutcdatetime()),
    UpdatedAt datetime2(3) NULL,
    IsDeleted bit NOT NULL CONSTRAINT DF_rpt_ReportTemplate_IsDeleted DEFAULT (0),
    CONSTRAINT FK_rpt_ReportTemplate_Tenant FOREIGN KEY (TenantId) REFERENCES core.Tenant (Id),
    CONSTRAINT FK_rpt_ReportTemplate_User FOREIGN KEY (CreatedBy) REFERENCES core.AppUser (Id),
    CONSTRAINT CK_rpt_ReportTemplate_Kind CHECK (SourceKind IN (N'EXCEL', N'IMAGE')),
    CONSTRAINT CK_rpt_ReportTemplate_Status CHECK (Status IN (N'ANALYZED', N'FAILED')),
    CONSTRAINT CK_rpt_ReportTemplate_Size CHECK (FileSize > 0 AND FileSize <= 10485760),
    CONSTRAINT CK_rpt_ReportTemplate_Layout CHECK (ISJSON(LayoutJson) = 1 AND ISJSON(MappingJson) = 1)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_ReportTemplate_User' AND object_id = OBJECT_ID(N'rpt.ReportTemplate'))
    CREATE NONCLUSTERED INDEX IX_rpt_ReportTemplate_User ON rpt.ReportTemplate (TenantId, CreatedBy, IsDeleted, CreatedAt DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_ReportTemplate_CreatedBy' AND object_id = OBJECT_ID(N'rpt.ReportTemplate'))
    CREATE NONCLUSTERED INDEX IX_rpt_ReportTemplate_CreatedBy ON rpt.ReportTemplate (CreatedBy);
GO

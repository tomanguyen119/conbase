-- V062 WBS Builder (docs/18-project-cost-management.md, step 1).
-- prj.WbsItem gains NodeType (free label of the node: Giai đoạn / Hạng mục / Công việc…, not a fixed list), Status ACTIVE / INACTIVE (an inactive
-- item stays on old documents but cannot take new progress reports or be picked on new documents) and Description. Existing items: ACTIVE, no type,
-- no description – nothing else changes.
-- prj.WbsTemplate / prj.WbsTemplateItem: company WBS templates (tree of codes and names) a project can be built from.
-- prj.WbsBaseline / prj.WbsBaselineItem: frozen copies of a project's WBS ("phiên bản WBS") to compare with the current tree. A baseline item keeps the
-- WbsItemId as a plain value (no foreign key): a snapshot must not block later changes of the live tree.
-- No data is written by this migration.
-- Rollback: database/rollback/V062__wbs_builder.down.sql.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'prj.WbsItem', N'NodeType') IS NULL
    ALTER TABLE prj.WbsItem ADD NodeType nvarchar(30) NULL;
IF COL_LENGTH(N'prj.WbsItem', N'Status') IS NULL
    ALTER TABLE prj.WbsItem ADD Status nvarchar(20) NOT NULL CONSTRAINT DF_prj_WbsItem_Status DEFAULT (N'ACTIVE');
IF COL_LENGTH(N'prj.WbsItem', N'Description') IS NULL
    ALTER TABLE prj.WbsItem ADD Description nvarchar(1000) NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_prj_WbsItem_Status')
    ALTER TABLE prj.WbsItem ADD CONSTRAINT CK_prj_WbsItem_Status CHECK (Status IN (N'ACTIVE', N'INACTIVE'));
GO

IF OBJECT_ID(N'prj.WbsTemplate', N'U') IS NULL
CREATE TABLE prj.WbsTemplate (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_prj_WbsTemplate PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_prj_WbsTemplate_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_prj_WbsTemplate_CompanyId FOREIGN KEY REFERENCES core.Company (Id),
    TemplateCode nvarchar(50) NOT NULL,
    TemplateName nvarchar(255) NOT NULL,
    Description nvarchar(1000) NULL,
    ItemCount int NOT NULL CONSTRAINT DF_prj_WbsTemplate_ItemCount DEFAULT (0),
    IsDeleted bit NOT NULL CONSTRAINT DF_prj_WbsTemplate_IsDeleted DEFAULT (0),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_prj_WbsTemplate_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_prj_WbsTemplate_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_prj_WbsTemplate_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_prj_WbsTemplate_ItemCount CHECK (ItemCount >= 0)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_prj_WbsTemplate_Code' AND object_id = OBJECT_ID(N'prj.WbsTemplate'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_prj_WbsTemplate_Code ON prj.WbsTemplate (CompanyId, TemplateCode) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_WbsTemplate_TenantId' AND object_id = OBJECT_ID(N'prj.WbsTemplate'))
    CREATE NONCLUSTERED INDEX IX_prj_WbsTemplate_TenantId ON prj.WbsTemplate (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_WbsTemplate_CreatedBy' AND object_id = OBJECT_ID(N'prj.WbsTemplate'))
    CREATE NONCLUSTERED INDEX IX_prj_WbsTemplate_CreatedBy ON prj.WbsTemplate (CreatedBy) WHERE CreatedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_WbsTemplate_UpdatedBy' AND object_id = OBJECT_ID(N'prj.WbsTemplate'))
    CREATE NONCLUSTERED INDEX IX_prj_WbsTemplate_UpdatedBy ON prj.WbsTemplate (UpdatedBy) WHERE UpdatedBy IS NOT NULL;
GO

IF OBJECT_ID(N'prj.WbsTemplateItem', N'U') IS NULL
CREATE TABLE prj.WbsTemplateItem (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_prj_WbsTemplateItem PRIMARY KEY CLUSTERED,
    TemplateId bigint NOT NULL CONSTRAINT FK_prj_WbsTemplateItem_TemplateId FOREIGN KEY REFERENCES prj.WbsTemplate (Id),
    ParentItemId bigint NULL CONSTRAINT FK_prj_WbsTemplateItem_ParentItemId FOREIGN KEY REFERENCES prj.WbsTemplateItem (Id),
    WbsCode nvarchar(50) NOT NULL,
    WbsName nvarchar(255) NOT NULL,
    NodeType nvarchar(30) NULL,
    Description nvarchar(1000) NULL,
    Level smallint NOT NULL,
    SortOrder int NOT NULL CONSTRAINT DF_prj_WbsTemplateItem_SortOrder DEFAULT (0),
    Weight decimal(9,4) NOT NULL CONSTRAINT DF_prj_WbsTemplateItem_Weight DEFAULT (1),
    IsMilestone bit NOT NULL CONSTRAINT DF_prj_WbsTemplateItem_IsMilestone DEFAULT (0),
    CONSTRAINT CK_prj_WbsTemplateItem_Level CHECK (Level BETWEEN 1 AND 10),
    CONSTRAINT CK_prj_WbsTemplateItem_Weight CHECK (Weight >= 0)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_prj_WbsTemplateItem_Code' AND object_id = OBJECT_ID(N'prj.WbsTemplateItem'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_prj_WbsTemplateItem_Code ON prj.WbsTemplateItem (TemplateId, WbsCode);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_WbsTemplateItem_ParentItemId' AND object_id = OBJECT_ID(N'prj.WbsTemplateItem'))
    CREATE NONCLUSTERED INDEX IX_prj_WbsTemplateItem_ParentItemId ON prj.WbsTemplateItem (ParentItemId) WHERE ParentItemId IS NOT NULL;
GO

IF OBJECT_ID(N'prj.WbsBaseline', N'U') IS NULL
CREATE TABLE prj.WbsBaseline (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_prj_WbsBaseline PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_prj_WbsBaseline_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    ProjectId bigint NOT NULL CONSTRAINT FK_prj_WbsBaseline_ProjectId FOREIGN KEY REFERENCES prj.Project (Id),
    BaselineNo int NOT NULL,
    BaselineName nvarchar(255) NOT NULL,
    Note nvarchar(1000) NULL,
    ItemCount int NOT NULL,
    ProgressPercent decimal(9,4) NOT NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_prj_WbsBaseline_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_prj_WbsBaseline_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    CONSTRAINT CK_prj_WbsBaseline_No CHECK (BaselineNo >= 1),
    CONSTRAINT CK_prj_WbsBaseline_ItemCount CHECK (ItemCount >= 0)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_prj_WbsBaseline_No' AND object_id = OBJECT_ID(N'prj.WbsBaseline'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_prj_WbsBaseline_No ON prj.WbsBaseline (ProjectId, BaselineNo);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_WbsBaseline_TenantId' AND object_id = OBJECT_ID(N'prj.WbsBaseline'))
    CREATE NONCLUSTERED INDEX IX_prj_WbsBaseline_TenantId ON prj.WbsBaseline (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_WbsBaseline_CreatedBy' AND object_id = OBJECT_ID(N'prj.WbsBaseline'))
    CREATE NONCLUSTERED INDEX IX_prj_WbsBaseline_CreatedBy ON prj.WbsBaseline (CreatedBy) WHERE CreatedBy IS NOT NULL;
GO

IF OBJECT_ID(N'prj.WbsBaselineItem', N'U') IS NULL
CREATE TABLE prj.WbsBaselineItem (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_prj_WbsBaselineItem PRIMARY KEY CLUSTERED,
    BaselineId bigint NOT NULL CONSTRAINT FK_prj_WbsBaselineItem_BaselineId FOREIGN KEY REFERENCES prj.WbsBaseline (Id),
    WbsItemId bigint NOT NULL,
    ParentWbsItemId bigint NULL,
    WbsCode nvarchar(50) NOT NULL,
    WbsName nvarchar(255) NOT NULL,
    NodeType nvarchar(30) NULL,
    Level smallint NOT NULL,
    SortOrder int NOT NULL,
    PlannedStart date NULL,
    PlannedEnd date NULL,
    Weight decimal(9,4) NOT NULL,
    ProgressPercent decimal(9,4) NOT NULL,
    Status nvarchar(20) NOT NULL,
    IsMilestone bit NOT NULL
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_prj_WbsBaselineItem_Item' AND object_id = OBJECT_ID(N'prj.WbsBaselineItem'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_prj_WbsBaselineItem_Item ON prj.WbsBaselineItem (BaselineId, WbsItemId);
GO

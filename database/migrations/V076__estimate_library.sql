-- V076 Construction estimation – phase 3: the estimating library (docs/19-construction-estimation.md §5.3–§5.5, decisions 2 and 4 of §11).
--   est.LegalDocument: legal documents (luật, nghị định, thông tư, quyết định, công bố địa phương) with issue / effective / expiry dates, the document that
--     replaces or amends them, and who verified the entry against the official text. Validity is derived from the dates at a given day (decision 4),
--     never from a status typed by hand.
--   est.Resource: estimating resources (vật liệu, nhân công, máy, nhiên liệu, vật tư phụ, khác), optionally linked to the purchasing material catalogue.
--   est.NormSet / est.Norm / est.NormComponent: norm books from 4 sources (GOVERNMENT, LOCAL, ENTERPRISE, PROJECT); an enterprise / project book can be
--     made from another one (its norms are copied, each keeping SourceNormId). A PUBLISHED or RETIRED GOVERNMENT / LOCAL book is read-only: the service
--     refuses and the triggers below make the database refuse too.
--   est.PriceSet / est.ResourcePrice: price books of 5 kinds (GOV_PUBLISHED, MARKET_SURVEY, SUPPLIER_QUOTE, ENTERPRISE_PLANNED, PROJECT_INTERNAL), by
--     province / area and period; a PUBLISHED or ARCHIVED book is read-only (service + trigger).
-- Units are kept as written in the source (UomText, e.g. "100m3") and linked to mat.Uom when they match. No data is written: norms and prices come only from
-- files the enterprise imports (decision 2). No existing table is changed.
-- Rollback: database/rollback/V076__estimate_library.down.sql (refused while any library row exists).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'est.LegalDocument', N'U') IS NULL
CREATE TABLE est.LegalDocument (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_est_LegalDocument PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_est_LegalDocument_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    DocNo nvarchar(100) NOT NULL,
    Title nvarchar(500) NOT NULL,
    DocKind nvarchar(30) NOT NULL,
    Issuer nvarchar(255) NULL,
    Province nvarchar(100) NULL,
    IssuedDate date NULL,
    EffectiveFrom date NULL,
    EffectiveTo date NULL,
    ReplacedById bigint NULL CONSTRAINT FK_est_LegalDocument_ReplacedById FOREIGN KEY REFERENCES est.LegalDocument (Id),
    AmendsId bigint NULL CONSTRAINT FK_est_LegalDocument_AmendsId FOREIGN KEY REFERENCES est.LegalDocument (Id),
    DocumentId bigint NULL CONSTRAINT FK_est_LegalDocument_DocumentId FOREIGN KEY REFERENCES doc.Document (Id),
    Note nvarchar(2000) NULL,
    VerifiedBy bigint NULL CONSTRAINT FK_est_LegalDocument_VerifiedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    VerifiedAt datetime2(3) NULL,
    VerificationNote nvarchar(1000) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_est_LegalDocument_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_est_LegalDocument_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_est_LegalDocument_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    IsDeleted bit NOT NULL CONSTRAINT DF_est_LegalDocument_IsDeleted DEFAULT (0),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_est_LegalDocument_DocKind CHECK (DocKind IN (N'LAW', N'DECREE', N'CIRCULAR', N'DECISION', N'LOCAL_PUBLICATION', N'OTHER')),
    CONSTRAINT CK_est_LegalDocument_Dates CHECK (EffectiveTo IS NULL OR EffectiveFrom IS NULL OR EffectiveTo >= EffectiveFrom),
    CONSTRAINT CK_est_LegalDocument_NotSelf CHECK ((ReplacedById IS NULL OR ReplacedById <> Id) AND (AmendsId IS NULL OR AmendsId <> Id))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_est_LegalDocument_DocNo' AND object_id = OBJECT_ID(N'est.LegalDocument'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_est_LegalDocument_DocNo ON est.LegalDocument (TenantId, DocNo) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_LegalDocument_ReplacedById' AND object_id = OBJECT_ID(N'est.LegalDocument'))
    CREATE NONCLUSTERED INDEX IX_est_LegalDocument_ReplacedById ON est.LegalDocument (ReplacedById);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_LegalDocument_AmendsId' AND object_id = OBJECT_ID(N'est.LegalDocument'))
    CREATE NONCLUSTERED INDEX IX_est_LegalDocument_AmendsId ON est.LegalDocument (AmendsId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_LegalDocument_DocumentId' AND object_id = OBJECT_ID(N'est.LegalDocument'))
    CREATE NONCLUSTERED INDEX IX_est_LegalDocument_DocumentId ON est.LegalDocument (DocumentId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_LegalDocument_VerifiedBy' AND object_id = OBJECT_ID(N'est.LegalDocument'))
    CREATE NONCLUSTERED INDEX IX_est_LegalDocument_VerifiedBy ON est.LegalDocument (VerifiedBy);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_LegalDocument_CreatedBy' AND object_id = OBJECT_ID(N'est.LegalDocument'))
    CREATE NONCLUSTERED INDEX IX_est_LegalDocument_CreatedBy ON est.LegalDocument (CreatedBy);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_LegalDocument_UpdatedBy' AND object_id = OBJECT_ID(N'est.LegalDocument'))
    CREATE NONCLUSTERED INDEX IX_est_LegalDocument_UpdatedBy ON est.LegalDocument (UpdatedBy);
GO

IF OBJECT_ID(N'est.Resource', N'U') IS NULL
CREATE TABLE est.Resource (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_est_Resource PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_est_Resource_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    ResourceCode nvarchar(50) NOT NULL,
    ResourceName nvarchar(500) NOT NULL,
    ResourceType nvarchar(20) NOT NULL,
    UomText nvarchar(30) NOT NULL,
    UomId bigint NULL CONSTRAINT FK_est_Resource_UomId FOREIGN KEY REFERENCES mat.Uom (Id),
    MaterialId bigint NULL CONSTRAINT FK_est_Resource_MaterialId FOREIGN KEY REFERENCES mat.Material (Id),
    Grade nvarchar(50) NULL,
    Specification nvarchar(500) NULL,
    FuelResourceId bigint NULL CONSTRAINT FK_est_Resource_FuelResourceId FOREIGN KEY REFERENCES est.Resource (Id),
    FuelPerShift decimal(19,6) NULL,
    SearchKey nvarchar(700) NOT NULL,
    IsActive bit NOT NULL CONSTRAINT DF_est_Resource_IsActive DEFAULT (1),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_est_Resource_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_est_Resource_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_est_Resource_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_est_Resource_Type CHECK (ResourceType IN (N'MATERIAL', N'LABOR', N'EQUIPMENT', N'FUEL', N'SUPPLY', N'OTHER')),
    CONSTRAINT CK_est_Resource_Fuel CHECK ((FuelResourceId IS NULL AND FuelPerShift IS NULL) OR (ResourceType = N'EQUIPMENT' AND FuelResourceId IS NOT NULL AND FuelPerShift >= 0))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_est_Resource_Code' AND object_id = OBJECT_ID(N'est.Resource'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_est_Resource_Code ON est.Resource (TenantId, ResourceCode);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_Resource_UomId' AND object_id = OBJECT_ID(N'est.Resource'))
    CREATE NONCLUSTERED INDEX IX_est_Resource_UomId ON est.Resource (UomId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_Resource_MaterialId' AND object_id = OBJECT_ID(N'est.Resource'))
    CREATE NONCLUSTERED INDEX IX_est_Resource_MaterialId ON est.Resource (MaterialId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_Resource_FuelResourceId' AND object_id = OBJECT_ID(N'est.Resource'))
    CREATE NONCLUSTERED INDEX IX_est_Resource_FuelResourceId ON est.Resource (FuelResourceId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_Resource_CreatedBy' AND object_id = OBJECT_ID(N'est.Resource'))
    CREATE NONCLUSTERED INDEX IX_est_Resource_CreatedBy ON est.Resource (CreatedBy);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_Resource_UpdatedBy' AND object_id = OBJECT_ID(N'est.Resource'))
    CREATE NONCLUSTERED INDEX IX_est_Resource_UpdatedBy ON est.Resource (UpdatedBy);
GO

IF OBJECT_ID(N'est.NormSet', N'U') IS NULL
CREATE TABLE est.NormSet (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_est_NormSet PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_est_NormSet_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    SetCode nvarchar(50) NOT NULL,
    SetName nvarchar(255) NOT NULL,
    SourceType nvarchar(20) NOT NULL,
    LegalDocumentId bigint NULL CONSTRAINT FK_est_NormSet_LegalDocumentId FOREIGN KEY REFERENCES est.LegalDocument (Id),
    VersionLabel nvarchar(50) NULL,
    Province nvarchar(100) NULL,
    EffectiveFrom date NULL,
    EffectiveTo date NULL,
    ParentSetId bigint NULL CONSTRAINT FK_est_NormSet_ParentSetId FOREIGN KEY REFERENCES est.NormSet (Id),
    ProjectId bigint NULL CONSTRAINT FK_est_NormSet_ProjectId FOREIGN KEY REFERENCES prj.Project (Id),
    Description nvarchar(2000) NULL,
    Status nvarchar(20) NOT NULL CONSTRAINT DF_est_NormSet_Status DEFAULT (N'DRAFT'),
    LegalOverrideReason nvarchar(1000) NULL,
    PublishedAt datetime2(3) NULL,
    PublishedBy bigint NULL CONSTRAINT FK_est_NormSet_PublishedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_est_NormSet_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_est_NormSet_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_est_NormSet_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    IsDeleted bit NOT NULL CONSTRAINT DF_est_NormSet_IsDeleted DEFAULT (0),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_est_NormSet_Source CHECK (SourceType IN (N'GOVERNMENT', N'LOCAL', N'ENTERPRISE', N'PROJECT')),
    CONSTRAINT CK_est_NormSet_Status CHECK (Status IN (N'DRAFT', N'PUBLISHED', N'RETIRED')),
    CONSTRAINT CK_est_NormSet_Project CHECK ((SourceType = N'PROJECT' AND ProjectId IS NOT NULL) OR (SourceType <> N'PROJECT' AND ProjectId IS NULL)),
    CONSTRAINT CK_est_NormSet_Dates CHECK (EffectiveTo IS NULL OR EffectiveFrom IS NULL OR EffectiveTo >= EffectiveFrom)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_est_NormSet_Code' AND object_id = OBJECT_ID(N'est.NormSet'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_est_NormSet_Code ON est.NormSet (TenantId, SetCode) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_NormSet_LegalDocumentId' AND object_id = OBJECT_ID(N'est.NormSet'))
    CREATE NONCLUSTERED INDEX IX_est_NormSet_LegalDocumentId ON est.NormSet (LegalDocumentId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_NormSet_ParentSetId' AND object_id = OBJECT_ID(N'est.NormSet'))
    CREATE NONCLUSTERED INDEX IX_est_NormSet_ParentSetId ON est.NormSet (ParentSetId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_NormSet_ProjectId' AND object_id = OBJECT_ID(N'est.NormSet'))
    CREATE NONCLUSTERED INDEX IX_est_NormSet_ProjectId ON est.NormSet (ProjectId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_NormSet_PublishedBy' AND object_id = OBJECT_ID(N'est.NormSet'))
    CREATE NONCLUSTERED INDEX IX_est_NormSet_PublishedBy ON est.NormSet (PublishedBy);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_NormSet_CreatedBy' AND object_id = OBJECT_ID(N'est.NormSet'))
    CREATE NONCLUSTERED INDEX IX_est_NormSet_CreatedBy ON est.NormSet (CreatedBy);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_NormSet_UpdatedBy' AND object_id = OBJECT_ID(N'est.NormSet'))
    CREATE NONCLUSTERED INDEX IX_est_NormSet_UpdatedBy ON est.NormSet (UpdatedBy);
GO

IF OBJECT_ID(N'est.Norm', N'U') IS NULL
CREATE TABLE est.Norm (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_est_Norm PRIMARY KEY CLUSTERED,
    NormSetId bigint NOT NULL CONSTRAINT FK_est_Norm_NormSetId FOREIGN KEY REFERENCES est.NormSet (Id),
    NormCode nvarchar(50) NOT NULL,
    WorkName nvarchar(1000) NOT NULL,
    UomText nvarchar(30) NOT NULL,
    UomId bigint NULL CONSTRAINT FK_est_Norm_UomId FOREIGN KEY REFERENCES mat.Uom (Id),
    Chapter nvarchar(255) NULL,
    WorkContent nvarchar(4000) NULL,
    TechNote nvarchar(2000) NULL,
    SourceNormId bigint NULL CONSTRAINT FK_est_Norm_SourceNormId FOREIGN KEY REFERENCES est.Norm (Id),
    SearchKey nvarchar(1300) NOT NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_est_Norm_CreatedAt DEFAULT (sysutcdatetime()),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_est_Norm_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_est_Norm_Code' AND object_id = OBJECT_ID(N'est.Norm'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_est_Norm_Code ON est.Norm (NormSetId, NormCode);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_Norm_NormCode' AND object_id = OBJECT_ID(N'est.Norm'))
    CREATE NONCLUSTERED INDEX IX_est_Norm_NormCode ON est.Norm (NormCode) INCLUDE (NormSetId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_Norm_UomId' AND object_id = OBJECT_ID(N'est.Norm'))
    CREATE NONCLUSTERED INDEX IX_est_Norm_UomId ON est.Norm (UomId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_Norm_SourceNormId' AND object_id = OBJECT_ID(N'est.Norm'))
    CREATE NONCLUSTERED INDEX IX_est_Norm_SourceNormId ON est.Norm (SourceNormId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_Norm_UpdatedBy' AND object_id = OBJECT_ID(N'est.Norm'))
    CREATE NONCLUSTERED INDEX IX_est_Norm_UpdatedBy ON est.Norm (UpdatedBy);
GO

IF OBJECT_ID(N'est.NormComponent', N'U') IS NULL
CREATE TABLE est.NormComponent (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_est_NormComponent PRIMARY KEY CLUSTERED,
    NormId bigint NOT NULL CONSTRAINT FK_est_NormComponent_NormId FOREIGN KEY REFERENCES est.Norm (Id),
    ResourceId bigint NOT NULL CONSTRAINT FK_est_NormComponent_ResourceId FOREIGN KEY REFERENCES est.Resource (Id),
    ComponentType nvarchar(20) NOT NULL,
    Consumption decimal(19,6) NOT NULL,
    SortOrder int NOT NULL CONSTRAINT DF_est_NormComponent_SortOrder DEFAULT (0),
    Note nvarchar(255) NULL,
    CONSTRAINT CK_est_NormComponent_Type CHECK (ComponentType IN (N'MATERIAL', N'LABOR', N'EQUIPMENT')),
    CONSTRAINT CK_est_NormComponent_Consumption CHECK (Consumption >= 0)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_est_NormComponent_Resource' AND object_id = OBJECT_ID(N'est.NormComponent'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_est_NormComponent_Resource ON est.NormComponent (NormId, ResourceId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_NormComponent_ResourceId' AND object_id = OBJECT_ID(N'est.NormComponent'))
    CREATE NONCLUSTERED INDEX IX_est_NormComponent_ResourceId ON est.NormComponent (ResourceId);
GO

IF OBJECT_ID(N'est.PriceSet', N'U') IS NULL
CREATE TABLE est.PriceSet (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_est_PriceSet PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_est_PriceSet_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    SetCode nvarchar(50) NOT NULL,
    SetName nvarchar(255) NOT NULL,
    SourceType nvarchar(30) NOT NULL,
    Province nvarchar(100) NULL,
    Area nvarchar(100) NULL,
    PeriodFrom date NULL,
    PeriodTo date NULL,
    PublishedDate date NULL,
    LegalDocumentId bigint NULL CONSTRAINT FK_est_PriceSet_LegalDocumentId FOREIGN KEY REFERENCES est.LegalDocument (Id),
    ProjectId bigint NULL CONSTRAINT FK_est_PriceSet_ProjectId FOREIGN KEY REFERENCES prj.Project (Id),
    PartnerId bigint NULL CONSTRAINT FK_est_PriceSet_PartnerId FOREIGN KEY REFERENCES core.Partner (Id),
    CurrencyId bigint NOT NULL CONSTRAINT FK_est_PriceSet_CurrencyId FOREIGN KEY REFERENCES core.Currency (Id),
    Description nvarchar(2000) NULL,
    Status nvarchar(20) NOT NULL CONSTRAINT DF_est_PriceSet_Status DEFAULT (N'DRAFT'),
    LegalOverrideReason nvarchar(1000) NULL,
    PublishedAt datetime2(3) NULL,
    PublishedBy bigint NULL CONSTRAINT FK_est_PriceSet_PublishedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_est_PriceSet_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_est_PriceSet_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_est_PriceSet_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    IsDeleted bit NOT NULL CONSTRAINT DF_est_PriceSet_IsDeleted DEFAULT (0),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_est_PriceSet_Source CHECK (SourceType IN (N'GOV_PUBLISHED', N'MARKET_SURVEY', N'SUPPLIER_QUOTE', N'ENTERPRISE_PLANNED', N'PROJECT_INTERNAL')),
    CONSTRAINT CK_est_PriceSet_Status CHECK (Status IN (N'DRAFT', N'PUBLISHED', N'ARCHIVED')),
    CONSTRAINT CK_est_PriceSet_Project CHECK ((SourceType = N'PROJECT_INTERNAL' AND ProjectId IS NOT NULL) OR (SourceType <> N'PROJECT_INTERNAL' AND ProjectId IS NULL)),
    CONSTRAINT CK_est_PriceSet_Partner CHECK (PartnerId IS NULL OR SourceType = N'SUPPLIER_QUOTE'),
    CONSTRAINT CK_est_PriceSet_Dates CHECK (PeriodTo IS NULL OR PeriodFrom IS NULL OR PeriodTo >= PeriodFrom)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_est_PriceSet_Code' AND object_id = OBJECT_ID(N'est.PriceSet'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_est_PriceSet_Code ON est.PriceSet (TenantId, SetCode) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_PriceSet_LegalDocumentId' AND object_id = OBJECT_ID(N'est.PriceSet'))
    CREATE NONCLUSTERED INDEX IX_est_PriceSet_LegalDocumentId ON est.PriceSet (LegalDocumentId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_PriceSet_ProjectId' AND object_id = OBJECT_ID(N'est.PriceSet'))
    CREATE NONCLUSTERED INDEX IX_est_PriceSet_ProjectId ON est.PriceSet (ProjectId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_PriceSet_PartnerId' AND object_id = OBJECT_ID(N'est.PriceSet'))
    CREATE NONCLUSTERED INDEX IX_est_PriceSet_PartnerId ON est.PriceSet (PartnerId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_PriceSet_CurrencyId' AND object_id = OBJECT_ID(N'est.PriceSet'))
    CREATE NONCLUSTERED INDEX IX_est_PriceSet_CurrencyId ON est.PriceSet (CurrencyId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_PriceSet_PublishedBy' AND object_id = OBJECT_ID(N'est.PriceSet'))
    CREATE NONCLUSTERED INDEX IX_est_PriceSet_PublishedBy ON est.PriceSet (PublishedBy);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_PriceSet_CreatedBy' AND object_id = OBJECT_ID(N'est.PriceSet'))
    CREATE NONCLUSTERED INDEX IX_est_PriceSet_CreatedBy ON est.PriceSet (CreatedBy);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_PriceSet_UpdatedBy' AND object_id = OBJECT_ID(N'est.PriceSet'))
    CREATE NONCLUSTERED INDEX IX_est_PriceSet_UpdatedBy ON est.PriceSet (UpdatedBy);
GO

IF OBJECT_ID(N'est.ResourcePrice', N'U') IS NULL
CREATE TABLE est.ResourcePrice (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_est_ResourcePrice PRIMARY KEY CLUSTERED,
    PriceSetId bigint NOT NULL CONSTRAINT FK_est_ResourcePrice_PriceSetId FOREIGN KEY REFERENCES est.PriceSet (Id),
    ResourceId bigint NOT NULL CONSTRAINT FK_est_ResourcePrice_ResourceId FOREIGN KEY REFERENCES est.Resource (Id),
    UnitPrice decimal(19,4) NOT NULL,
    VatPct decimal(9,4) NULL,
    Note nvarchar(255) NULL,
    UpdatedAt datetime2(3) NOT NULL CONSTRAINT DF_est_ResourcePrice_UpdatedAt DEFAULT (sysutcdatetime()),
    UpdatedBy bigint NULL CONSTRAINT FK_est_ResourcePrice_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    CONSTRAINT CK_est_ResourcePrice_Price CHECK (UnitPrice >= 0),
    CONSTRAINT CK_est_ResourcePrice_Vat CHECK (VatPct IS NULL OR (VatPct >= 0 AND VatPct <= 100))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_est_ResourcePrice_Resource' AND object_id = OBJECT_ID(N'est.ResourcePrice'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_est_ResourcePrice_Resource ON est.ResourcePrice (PriceSetId, ResourceId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_ResourcePrice_ResourceId' AND object_id = OBJECT_ID(N'est.ResourcePrice'))
    CREATE NONCLUSTERED INDEX IX_est_ResourcePrice_ResourceId ON est.ResourcePrice (ResourceId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_ResourcePrice_UpdatedBy' AND object_id = OBJECT_ID(N'est.ResourcePrice'))
    CREATE NONCLUSTERED INDEX IX_est_ResourcePrice_UpdatedBy ON est.ResourcePrice (UpdatedBy);
GO

-- Read-only books, enforced by the database as well as the service: a published / retired GOVERNMENT or LOCAL norm book, a published / archived price book.
CREATE OR ALTER TRIGGER est.TR_est_Norm_ReadOnly ON est.Norm AFTER INSERT, UPDATE, DELETE AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM (SELECT NormSetId FROM inserted UNION SELECT NormSetId FROM deleted) x
               JOIN est.NormSet s ON s.Id = x.NormSetId
               WHERE s.SourceType IN (N'GOVERNMENT', N'LOCAL') AND s.Status <> N'DRAFT')
        THROW 50076, N'Bộ định mức Nhà nước / địa phương đã phát hành là chỉ đọc.', 1;
END;
GO
CREATE OR ALTER TRIGGER est.TR_est_NormComponent_ReadOnly ON est.NormComponent AFTER INSERT, UPDATE, DELETE AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM (SELECT NormId FROM inserted UNION SELECT NormId FROM deleted) x
               JOIN est.Norm n ON n.Id = x.NormId JOIN est.NormSet s ON s.Id = n.NormSetId
               WHERE s.SourceType IN (N'GOVERNMENT', N'LOCAL') AND s.Status <> N'DRAFT')
        THROW 50076, N'Bộ định mức Nhà nước / địa phương đã phát hành là chỉ đọc.', 1;
END;
GO
CREATE OR ALTER TRIGGER est.TR_est_ResourcePrice_ReadOnly ON est.ResourcePrice AFTER INSERT, UPDATE, DELETE AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM (SELECT PriceSetId FROM inserted UNION SELECT PriceSetId FROM deleted) x
               JOIN est.PriceSet s ON s.Id = x.PriceSetId WHERE s.Status <> N'DRAFT')
        THROW 50076, N'Bộ giá đã phát hành là chỉ đọc.', 1;
END;
GO

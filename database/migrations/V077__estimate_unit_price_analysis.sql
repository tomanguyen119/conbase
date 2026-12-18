-- V077 Construction estimation – phase 4: unit price analysis and cost summary templates (docs/19-construction-estimation.md §5.6, §5.7).
--   est.BoqItem: PriceSource (MANUAL | ANALYSIS), the norm the analysis came from (NormId, a snapshot reference – no FK, the norm may later be changed or
--     removed from its book), unit cost split (MaterialCost / LaborCost / EquipmentCost) and coefficients per cost element. A line priced by analysis gets
--     its UnitPrice from its components; the sheet refuses a hand-typed price on it.
--   est.BoqItemResource: the components of a line (snapshot of resource code / name / unit, norm consumption, consumption used, unit price and where it came
--     from: a price book (PRICESET) or typed by hand (MANUAL, with a reason)). PriceSetId is a snapshot reference (no FK) for the same reason as NormId.
--   est.BoqPriceSource: the price books applied to a BOQ version, in priority order (the first book that has a price for a resource wins).
--   est.CalcTemplate / est.CalcTemplateLine: cost summary templates (khoản chi phí, công thức, tỷ lệ, làm tròn). No rate is written by the system: a template is
--     a skeleton whose rates the estimator fills from a verified legal document, or the rates are given when calculating. A template used by an estimate is
--     not edited: a new version is made.
--   est.Estimate: CalcTemplateId and the inputs of the calculation (CalcInputs JSON, InputHash); est.EstimateCostLine: the cost summary lines as calculated
--     (snapshot – re-running a calculation creates a new estimate, an approved estimate never changes).
-- No existing row is changed: existing lines stay MANUAL with coefficient 1; existing estimates keep their numbers (CalcTemplateId NULL = calculated with
-- the former fixed formula, which the "Mặc định (tương thích)" template reproduces exactly).
-- Rollback: database/rollback/V077__estimate_unit_price_analysis.down.sql (refused while analysis, price sources, own templates or cost lines exist).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- est.BoqItem: price source, norm, unit cost split, coefficients
IF COL_LENGTH(N'est.BoqItem', N'PriceSource') IS NULL
    ALTER TABLE est.BoqItem ADD PriceSource nvarchar(10) NOT NULL CONSTRAINT DF_est_BoqItem_PriceSource DEFAULT (N'MANUAL');
IF COL_LENGTH(N'est.BoqItem', N'NormId') IS NULL
    ALTER TABLE est.BoqItem ADD NormId bigint NULL;
IF COL_LENGTH(N'est.BoqItem', N'MaterialCost') IS NULL
    ALTER TABLE est.BoqItem ADD MaterialCost decimal(19,4) NULL;
IF COL_LENGTH(N'est.BoqItem', N'LaborCost') IS NULL
    ALTER TABLE est.BoqItem ADD LaborCost decimal(19,4) NULL;
IF COL_LENGTH(N'est.BoqItem', N'EquipmentCost') IS NULL
    ALTER TABLE est.BoqItem ADD EquipmentCost decimal(19,4) NULL;
IF COL_LENGTH(N'est.BoqItem', N'CoefMaterial') IS NULL
    ALTER TABLE est.BoqItem ADD CoefMaterial decimal(9,4) NOT NULL CONSTRAINT DF_est_BoqItem_CoefMaterial DEFAULT (1);
IF COL_LENGTH(N'est.BoqItem', N'CoefLabor') IS NULL
    ALTER TABLE est.BoqItem ADD CoefLabor decimal(9,4) NOT NULL CONSTRAINT DF_est_BoqItem_CoefLabor DEFAULT (1);
IF COL_LENGTH(N'est.BoqItem', N'CoefEquipment') IS NULL
    ALTER TABLE est.BoqItem ADD CoefEquipment decimal(9,4) NOT NULL CONSTRAINT DF_est_BoqItem_CoefEquipment DEFAULT (1);
GO
IF OBJECT_ID(N'est.CK_est_BoqItem_PriceSource', N'C') IS NULL
    ALTER TABLE est.BoqItem ADD CONSTRAINT CK_est_BoqItem_PriceSource CHECK (PriceSource IN (N'MANUAL', N'ANALYSIS'));
IF OBJECT_ID(N'est.CK_est_BoqItem_Coefficients', N'C') IS NULL
    ALTER TABLE est.BoqItem ADD CONSTRAINT CK_est_BoqItem_Coefficients CHECK (CoefMaterial >= 0 AND CoefLabor >= 0 AND CoefEquipment >= 0);
GO

IF OBJECT_ID(N'est.BoqItemResource', N'U') IS NULL
CREATE TABLE est.BoqItemResource (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_est_BoqItemResource PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_est_BoqItemResource_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    BoqItemId bigint NOT NULL CONSTRAINT FK_est_BoqItemResource_BoqItemId FOREIGN KEY REFERENCES est.BoqItem (Id),
    ResourceId bigint NOT NULL CONSTRAINT FK_est_BoqItemResource_ResourceId FOREIGN KEY REFERENCES est.Resource (Id),
    ComponentType nvarchar(20) NOT NULL,
    ResourceCode nvarchar(50) NOT NULL,
    ResourceName nvarchar(500) NOT NULL,
    UomText nvarchar(50) NOT NULL,
    NormConsumption decimal(19,6) NULL,
    Consumption decimal(19,6) NOT NULL,
    UnitPrice decimal(19,4) NOT NULL,
    PriceMode nvarchar(10) NOT NULL,
    PriceSetId bigint NULL,
    PriceSetCode nvarchar(50) NULL,
    ManualReason nvarchar(500) NULL,
    AdjustReason nvarchar(500) NULL,
    SortOrder int NOT NULL CONSTRAINT DF_est_BoqItemResource_SortOrder DEFAULT (0),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_est_BoqItemResource_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_est_BoqItemResource_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_est_BoqItemResource_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    CONSTRAINT CK_est_BoqItemResource_Type CHECK (ComponentType IN (N'MATERIAL', N'LABOR', N'EQUIPMENT')),
    CONSTRAINT CK_est_BoqItemResource_Mode CHECK (PriceMode IN (N'PRICESET', N'MANUAL')),
    CONSTRAINT CK_est_BoqItemResource_Values CHECK (Consumption >= 0 AND UnitPrice >= 0 AND (NormConsumption IS NULL OR NormConsumption >= 0)),
    CONSTRAINT CK_est_BoqItemResource_PriceSet CHECK ((PriceMode = N'PRICESET' AND PriceSetId IS NOT NULL) OR (PriceMode = N'MANUAL' AND PriceSetId IS NULL))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_est_BoqItemResource_Resource' AND object_id = OBJECT_ID(N'est.BoqItemResource'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_est_BoqItemResource_Resource ON est.BoqItemResource (BoqItemId, ResourceId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_BoqItemResource_TenantId' AND object_id = OBJECT_ID(N'est.BoqItemResource'))
    CREATE NONCLUSTERED INDEX IX_est_BoqItemResource_TenantId ON est.BoqItemResource (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_BoqItemResource_ResourceId' AND object_id = OBJECT_ID(N'est.BoqItemResource'))
    CREATE NONCLUSTERED INDEX IX_est_BoqItemResource_ResourceId ON est.BoqItemResource (ResourceId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_BoqItemResource_CreatedBy' AND object_id = OBJECT_ID(N'est.BoqItemResource'))
    CREATE NONCLUSTERED INDEX IX_est_BoqItemResource_CreatedBy ON est.BoqItemResource (CreatedBy);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_BoqItemResource_UpdatedBy' AND object_id = OBJECT_ID(N'est.BoqItemResource'))
    CREATE NONCLUSTERED INDEX IX_est_BoqItemResource_UpdatedBy ON est.BoqItemResource (UpdatedBy);
GO

IF OBJECT_ID(N'est.BoqPriceSource', N'U') IS NULL
CREATE TABLE est.BoqPriceSource (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_est_BoqPriceSource PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_est_BoqPriceSource_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    BoqId bigint NOT NULL CONSTRAINT FK_est_BoqPriceSource_BoqId FOREIGN KEY REFERENCES est.Boq (Id),
    PriceSetId bigint NOT NULL CONSTRAINT FK_est_BoqPriceSource_PriceSetId FOREIGN KEY REFERENCES est.PriceSet (Id),
    Priority int NOT NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_est_BoqPriceSource_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_est_BoqPriceSource_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    CONSTRAINT CK_est_BoqPriceSource_Priority CHECK (Priority BETWEEN 1 AND 50)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_est_BoqPriceSource_Set' AND object_id = OBJECT_ID(N'est.BoqPriceSource'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_est_BoqPriceSource_Set ON est.BoqPriceSource (BoqId, PriceSetId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_est_BoqPriceSource_Priority' AND object_id = OBJECT_ID(N'est.BoqPriceSource'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_est_BoqPriceSource_Priority ON est.BoqPriceSource (BoqId, Priority);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_BoqPriceSource_TenantId' AND object_id = OBJECT_ID(N'est.BoqPriceSource'))
    CREATE NONCLUSTERED INDEX IX_est_BoqPriceSource_TenantId ON est.BoqPriceSource (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_BoqPriceSource_PriceSetId' AND object_id = OBJECT_ID(N'est.BoqPriceSource'))
    CREATE NONCLUSTERED INDEX IX_est_BoqPriceSource_PriceSetId ON est.BoqPriceSource (PriceSetId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_BoqPriceSource_CreatedBy' AND object_id = OBJECT_ID(N'est.BoqPriceSource'))
    CREATE NONCLUSTERED INDEX IX_est_BoqPriceSource_CreatedBy ON est.BoqPriceSource (CreatedBy);
GO

IF OBJECT_ID(N'est.CalcTemplate', N'U') IS NULL
CREATE TABLE est.CalcTemplate (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_est_CalcTemplate PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_est_CalcTemplate_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    TemplateCode nvarchar(50) NOT NULL,
    TemplateName nvarchar(255) NOT NULL,
    VersionNo int NOT NULL CONSTRAINT DF_est_CalcTemplate_VersionNo DEFAULT (1),
    PreviousVersionId bigint NULL CONSTRAINT FK_est_CalcTemplate_PreviousVersionId FOREIGN KEY REFERENCES est.CalcTemplate (Id),
    FileType nvarchar(20) NULL,
    LegalDocumentId bigint NULL CONSTRAINT FK_est_CalcTemplate_LegalDocumentId FOREIGN KEY REFERENCES est.LegalDocument (Id),
    DefaultRoundDecimals tinyint NULL,
    Description nvarchar(2000) NULL,
    Status nvarchar(20) NOT NULL CONSTRAINT DF_est_CalcTemplate_Status DEFAULT (N'DRAFT'),
    IsCompat bit NOT NULL CONSTRAINT DF_est_CalcTemplate_IsCompat DEFAULT (0),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_est_CalcTemplate_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_est_CalcTemplate_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_est_CalcTemplate_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    IsDeleted bit NOT NULL CONSTRAINT DF_est_CalcTemplate_IsDeleted DEFAULT (0),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_est_CalcTemplate_Status CHECK (Status IN (N'DRAFT', N'ACTIVE', N'RETIRED')),
    CONSTRAINT CK_est_CalcTemplate_Round CHECK (DefaultRoundDecimals IS NULL OR DefaultRoundDecimals <= 6),
    CONSTRAINT CK_est_CalcTemplate_Version CHECK (VersionNo >= 1)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_est_CalcTemplate_Code' AND object_id = OBJECT_ID(N'est.CalcTemplate'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_est_CalcTemplate_Code ON est.CalcTemplate (TenantId, TemplateCode, VersionNo) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_est_CalcTemplate_Compat' AND object_id = OBJECT_ID(N'est.CalcTemplate'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_est_CalcTemplate_Compat ON est.CalcTemplate (TenantId) WHERE IsCompat = 1 AND IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_CalcTemplate_PreviousVersionId' AND object_id = OBJECT_ID(N'est.CalcTemplate'))
    CREATE NONCLUSTERED INDEX IX_est_CalcTemplate_PreviousVersionId ON est.CalcTemplate (PreviousVersionId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_CalcTemplate_LegalDocumentId' AND object_id = OBJECT_ID(N'est.CalcTemplate'))
    CREATE NONCLUSTERED INDEX IX_est_CalcTemplate_LegalDocumentId ON est.CalcTemplate (LegalDocumentId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_CalcTemplate_CreatedBy' AND object_id = OBJECT_ID(N'est.CalcTemplate'))
    CREATE NONCLUSTERED INDEX IX_est_CalcTemplate_CreatedBy ON est.CalcTemplate (CreatedBy);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_CalcTemplate_UpdatedBy' AND object_id = OBJECT_ID(N'est.CalcTemplate'))
    CREATE NONCLUSTERED INDEX IX_est_CalcTemplate_UpdatedBy ON est.CalcTemplate (UpdatedBy);
GO

IF OBJECT_ID(N'est.CalcTemplateLine', N'U') IS NULL
CREATE TABLE est.CalcTemplateLine (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_est_CalcTemplateLine PRIMARY KEY CLUSTERED,
    TemplateId bigint NOT NULL CONSTRAINT FK_est_CalcTemplateLine_TemplateId FOREIGN KEY REFERENCES est.CalcTemplate (Id),
    SortOrder int NOT NULL,
    LineCode nvarchar(20) NOT NULL,
    LineName nvarchar(300) NOT NULL,
    Formula nvarchar(500) NOT NULL,
    RatePct decimal(9,4) NULL,
    RoundDecimals tinyint NULL,
    IsVisible bit NOT NULL CONSTRAINT DF_est_CalcTemplateLine_IsVisible DEFAULT (1),
    Note nvarchar(500) NULL,
    CONSTRAINT CK_est_CalcTemplateLine_Rate CHECK (RatePct IS NULL OR (RatePct >= 0 AND RatePct <= 1000)),
    CONSTRAINT CK_est_CalcTemplateLine_Round CHECK (RoundDecimals IS NULL OR RoundDecimals <= 6)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_est_CalcTemplateLine_Code' AND object_id = OBJECT_ID(N'est.CalcTemplateLine'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_est_CalcTemplateLine_Code ON est.CalcTemplateLine (TemplateId, LineCode);
GO

-- est.Estimate: template and inputs of the calculation
IF COL_LENGTH(N'est.Estimate', N'CalcTemplateId') IS NULL
    ALTER TABLE est.Estimate ADD CalcTemplateId bigint NULL CONSTRAINT FK_est_Estimate_CalcTemplateId FOREIGN KEY REFERENCES est.CalcTemplate (Id);
IF COL_LENGTH(N'est.Estimate', N'CalcInputs') IS NULL
    ALTER TABLE est.Estimate ADD CalcInputs nvarchar(max) NULL;
IF COL_LENGTH(N'est.Estimate', N'InputHash') IS NULL
    ALTER TABLE est.Estimate ADD InputHash nvarchar(64) NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_Estimate_CalcTemplateId' AND object_id = OBJECT_ID(N'est.Estimate'))
    CREATE NONCLUSTERED INDEX IX_est_Estimate_CalcTemplateId ON est.Estimate (CalcTemplateId);
GO

IF OBJECT_ID(N'est.EstimateCostLine', N'U') IS NULL
CREATE TABLE est.EstimateCostLine (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_est_EstimateCostLine PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_est_EstimateCostLine_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    EstimateId bigint NOT NULL CONSTRAINT FK_est_EstimateCostLine_EstimateId FOREIGN KEY REFERENCES est.Estimate (Id),
    SortOrder int NOT NULL,
    LineCode nvarchar(20) NOT NULL,
    LineName nvarchar(300) NOT NULL,
    Formula nvarchar(500) NOT NULL,
    RatePct decimal(9,4) NULL,
    Amount decimal(19,4) NOT NULL,
    IsVisible bit NOT NULL
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_est_EstimateCostLine_Code' AND object_id = OBJECT_ID(N'est.EstimateCostLine'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_est_EstimateCostLine_Code ON est.EstimateCostLine (EstimateId, LineCode);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_EstimateCostLine_TenantId' AND object_id = OBJECT_ID(N'est.EstimateCostLine'))
    CREATE NONCLUSTERED INDEX IX_est_EstimateCostLine_TenantId ON est.EstimateCostLine (TenantId);
GO

-- V075 Construction estimation – phase 2: estimate dossiers, variants / versions, quantity takeoff (docs/19-construction-estimation.md §5, §9).
--   est.EstimateFile: the estimate dossier (hồ sơ dự toán) of a project or a tender package: type (DESIGN, INVESTMENT, TENDER, CONTRACT, INTERNAL,
--     ADJUSTMENT, SETTLEMENT), work item, investor, location, funding source, work type / grade, prepared / checked / approved by.
--   est.EstimateTypeConfig: per-tenant switch and labels for each dossier type (no row = code default; INVESTMENT is off by default).
--   est.Boq gains EstimateFileId + VariantCode/VariantName (phương án) + RevisionNote: a version of a variant of a dossier IS an est.Boq row, so every
--     module that reads est.Boq / est.BoqItem keeps working unchanged. QuantityDecimals = rounding of quantities from takeoff (default 3).
--     ContentRevision is bumped on every item change, so an estimate made on an older content is detectable as stale (risk R1).
--     BoqType gains DESIGN, INVESTMENT and SETTLEMENT (dossier types without an existing BOQ type).
--   est.BoqItem gains WorkCode (mã hiệu công việc / định mức), QuantitySource (MANUAL or TAKEOFF) and Note.
--   est.Estimate gains BoqContentRevision: the ContentRevision of the BOQ the estimate was calculated on (NULL for estimates made before V075).
--   est.TakeoffLine: the quantity takeoff (diễn giải khối lượng) of a BOQ item: dimensions D1/D2/D3, count N, or a formula over them; deduction lines.
-- No existing row is changed except the new columns, which get their defaults (no figure changes). No data is written.
-- Rollback: database/rollback/V075__estimate_files_takeoff.down.sql (refused while dossiers, takeoff lines or BOQs of the new types exist).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'est.EstimateFile', N'U') IS NULL
CREATE TABLE est.EstimateFile (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_est_EstimateFile PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_est_EstimateFile_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_est_EstimateFile_CompanyId FOREIGN KEY REFERENCES core.Company (Id),
    FileNo nvarchar(50) NOT NULL,
    FileName nvarchar(255) NOT NULL,
    FileType nvarchar(20) NOT NULL,
    ProjectId bigint NULL CONSTRAINT FK_est_EstimateFile_ProjectId FOREIGN KEY REFERENCES prj.Project (Id),
    TenderPackageId bigint NULL CONSTRAINT FK_est_EstimateFile_TenderPackageId FOREIGN KEY REFERENCES tnd.TenderPackage (Id),
    WorkItemName nvarchar(255) NULL,
    InvestorPartnerId bigint NULL CONSTRAINT FK_est_EstimateFile_InvestorPartnerId FOREIGN KEY REFERENCES core.Partner (Id),
    InvestorName nvarchar(255) NULL,
    Location nvarchar(500) NULL,
    FundingSource nvarchar(255) NULL,
    WorkType nvarchar(100) NULL,
    WorkGrade nvarchar(50) NULL,
    CurrencyId bigint NOT NULL CONSTRAINT FK_est_EstimateFile_CurrencyId FOREIGN KEY REFERENCES core.Currency (Id),
    PreparedBy nvarchar(150) NULL,
    CheckedBy nvarchar(150) NULL,
    ApproverUserId bigint NULL CONSTRAINT FK_est_EstimateFile_ApproverUserId FOREIGN KEY REFERENCES core.AppUser (Id),
    PreparedDate date NULL,
    Description nvarchar(2000) NULL,
    Status nvarchar(20) NOT NULL CONSTRAINT DF_est_EstimateFile_Status DEFAULT (N'ACTIVE'),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_est_EstimateFile_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_est_EstimateFile_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_est_EstimateFile_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    IsDeleted bit NOT NULL CONSTRAINT DF_est_EstimateFile_IsDeleted DEFAULT (0),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_est_EstimateFile_FileType CHECK (FileType IN (N'DESIGN', N'INVESTMENT', N'TENDER', N'CONTRACT', N'INTERNAL', N'ADJUSTMENT', N'SETTLEMENT')),
    CONSTRAINT CK_est_EstimateFile_Status CHECK (Status IN (N'ACTIVE', N'ARCHIVED')),
    CONSTRAINT CK_est_EstimateFile_Target CHECK (ProjectId IS NOT NULL OR TenderPackageId IS NOT NULL)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_est_EstimateFile_FileNo' AND object_id = OBJECT_ID(N'est.EstimateFile'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_est_EstimateFile_FileNo ON est.EstimateFile (CompanyId, FileNo) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_EstimateFile_TenantId' AND object_id = OBJECT_ID(N'est.EstimateFile'))
    CREATE NONCLUSTERED INDEX IX_est_EstimateFile_TenantId ON est.EstimateFile (TenantId, CompanyId, IsDeleted) INCLUDE (FileType, Status);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_EstimateFile_ProjectId' AND object_id = OBJECT_ID(N'est.EstimateFile'))
    CREATE NONCLUSTERED INDEX IX_est_EstimateFile_ProjectId ON est.EstimateFile (ProjectId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_EstimateFile_TenderPackageId' AND object_id = OBJECT_ID(N'est.EstimateFile'))
    CREATE NONCLUSTERED INDEX IX_est_EstimateFile_TenderPackageId ON est.EstimateFile (TenderPackageId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_EstimateFile_InvestorPartnerId' AND object_id = OBJECT_ID(N'est.EstimateFile'))
    CREATE NONCLUSTERED INDEX IX_est_EstimateFile_InvestorPartnerId ON est.EstimateFile (InvestorPartnerId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_EstimateFile_CurrencyId' AND object_id = OBJECT_ID(N'est.EstimateFile'))
    CREATE NONCLUSTERED INDEX IX_est_EstimateFile_CurrencyId ON est.EstimateFile (CurrencyId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_EstimateFile_ApproverUserId' AND object_id = OBJECT_ID(N'est.EstimateFile'))
    CREATE NONCLUSTERED INDEX IX_est_EstimateFile_ApproverUserId ON est.EstimateFile (ApproverUserId);
GO

IF OBJECT_ID(N'est.EstimateTypeConfig', N'U') IS NULL
CREATE TABLE est.EstimateTypeConfig (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_est_EstimateTypeConfig PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_est_EstimateTypeConfig_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    FileType nvarchar(20) NOT NULL,
    IsEnabled bit NOT NULL,
    DisplayName nvarchar(150) NULL,
    Description nvarchar(1000) NULL,
    ShowTakeoff bit NOT NULL CONSTRAINT DF_est_EstimateTypeConfig_ShowTakeoff DEFAULT (1),
    AllowVariants bit NOT NULL CONSTRAINT DF_est_EstimateTypeConfig_AllowVariants DEFAULT (1),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_est_EstimateTypeConfig_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_est_EstimateTypeConfig_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_est_EstimateTypeConfig_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_est_EstimateTypeConfig_FileType CHECK (FileType IN (N'DESIGN', N'INVESTMENT', N'TENDER', N'CONTRACT', N'INTERNAL', N'ADJUSTMENT', N'SETTLEMENT'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_est_EstimateTypeConfig_1' AND object_id = OBJECT_ID(N'est.EstimateTypeConfig'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_est_EstimateTypeConfig_1 ON est.EstimateTypeConfig (TenantId, FileType);
GO

-- est.Boq: dossier / variant / version
IF COL_LENGTH(N'est.Boq', N'EstimateFileId') IS NULL
    ALTER TABLE est.Boq ADD EstimateFileId bigint NULL CONSTRAINT FK_est_Boq_EstimateFileId FOREIGN KEY REFERENCES est.EstimateFile (Id);
IF COL_LENGTH(N'est.Boq', N'VariantCode') IS NULL
    ALTER TABLE est.Boq ADD VariantCode nvarchar(10) NULL;
IF COL_LENGTH(N'est.Boq', N'VariantName') IS NULL
    ALTER TABLE est.Boq ADD VariantName nvarchar(150) NULL;
IF COL_LENGTH(N'est.Boq', N'RevisionNote') IS NULL
    ALTER TABLE est.Boq ADD RevisionNote nvarchar(1000) NULL;
IF COL_LENGTH(N'est.Boq', N'QuantityDecimals') IS NULL
    ALTER TABLE est.Boq ADD QuantityDecimals tinyint NOT NULL CONSTRAINT DF_est_Boq_QuantityDecimals DEFAULT (3);
IF COL_LENGTH(N'est.Boq', N'ContentRevision') IS NULL
    ALTER TABLE est.Boq ADD ContentRevision int NOT NULL CONSTRAINT DF_est_Boq_ContentRevision DEFAULT (0);
GO
IF OBJECT_ID(N'est.CK_est_Boq_Variant', N'C') IS NULL
    ALTER TABLE est.Boq ADD CONSTRAINT CK_est_Boq_Variant CHECK ((EstimateFileId IS NULL AND VariantCode IS NULL) OR (EstimateFileId IS NOT NULL AND VariantCode IS NOT NULL));
IF OBJECT_ID(N'est.CK_est_Boq_QuantityDecimals', N'C') IS NULL
    ALTER TABLE est.Boq ADD CONSTRAINT CK_est_Boq_QuantityDecimals CHECK (QuantityDecimals BETWEEN 0 AND 6);
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_est_Boq_BoqType' AND definition NOT LIKE N'%SETTLEMENT%')
    ALTER TABLE est.Boq DROP CONSTRAINT CK_est_Boq_BoqType;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_est_Boq_BoqType')
    ALTER TABLE est.Boq ADD CONSTRAINT CK_est_Boq_BoqType
        CHECK (BoqType IN (N'TENDER', N'CONTRACT', N'BASELINE', N'VARIATION', N'CONSTRUCTION', N'DESIGN', N'INVESTMENT', N'SETTLEMENT'));
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_est_Boq_FileVariantVersion' AND object_id = OBJECT_ID(N'est.Boq'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_est_Boq_FileVariantVersion ON est.Boq (EstimateFileId, VariantCode, VersionNo) WHERE EstimateFileId IS NOT NULL AND IsDeleted = 0;
GO

-- est.BoqItem: work code, quantity source, note
IF COL_LENGTH(N'est.BoqItem', N'WorkCode') IS NULL
    ALTER TABLE est.BoqItem ADD WorkCode nvarchar(50) NULL;
IF COL_LENGTH(N'est.BoqItem', N'QuantitySource') IS NULL
    ALTER TABLE est.BoqItem ADD QuantitySource nvarchar(10) NOT NULL CONSTRAINT DF_est_BoqItem_QuantitySource DEFAULT (N'MANUAL');
IF COL_LENGTH(N'est.BoqItem', N'Note') IS NULL
    ALTER TABLE est.BoqItem ADD Note nvarchar(1000) NULL;
GO
IF OBJECT_ID(N'est.CK_est_BoqItem_QuantitySource', N'C') IS NULL
    ALTER TABLE est.BoqItem ADD CONSTRAINT CK_est_BoqItem_QuantitySource CHECK (QuantitySource IN (N'MANUAL', N'TAKEOFF'));
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_BoqItem_Sheet' AND object_id = OBJECT_ID(N'est.BoqItem'))
    CREATE NONCLUSTERED INDEX IX_est_BoqItem_Sheet ON est.BoqItem (BoqId, SortOrder, Id);
GO

-- est.Estimate: content revision the estimate was calculated on
IF COL_LENGTH(N'est.Estimate', N'BoqContentRevision') IS NULL
    ALTER TABLE est.Estimate ADD BoqContentRevision int NULL;
GO

IF OBJECT_ID(N'est.TakeoffLine', N'U') IS NULL
CREATE TABLE est.TakeoffLine (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_est_TakeoffLine PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_est_TakeoffLine_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    BoqItemId bigint NOT NULL CONSTRAINT FK_est_TakeoffLine_BoqItemId FOREIGN KEY REFERENCES est.BoqItem (Id),
    SortOrder int NOT NULL CONSTRAINT DF_est_TakeoffLine_SortOrder DEFAULT (0),
    Description nvarchar(500) NULL,
    Formula nvarchar(500) NULL,
    D1 decimal(19,6) NULL,
    D2 decimal(19,6) NULL,
    D3 decimal(19,6) NULL,
    [Count] decimal(19,6) NULL,
    Result decimal(19,6) NOT NULL,
    IsDeduction bit NOT NULL CONSTRAINT DF_est_TakeoffLine_IsDeduction DEFAULT (0),
    Floor nvarchar(100) NULL,
    Zone nvarchar(100) NULL,
    SubZone nvarchar(100) NULL,
    ComponentType nvarchar(100) NULL,
    DrawingRef nvarchar(255) NULL,
    Note nvarchar(1000) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_est_TakeoffLine_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_est_TakeoffLine_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_est_TakeoffLine_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_est_TakeoffLine_Result CHECK (Result >= 0),
    CONSTRAINT CK_est_TakeoffLine_Count CHECK ([Count] IS NULL OR [Count] >= 0)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_TakeoffLine_BoqItemId' AND object_id = OBJECT_ID(N'est.TakeoffLine'))
    CREATE NONCLUSTERED INDEX IX_est_TakeoffLine_BoqItemId ON est.TakeoffLine (BoqItemId, SortOrder, Id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_TakeoffLine_TenantId' AND object_id = OBJECT_ID(N'est.TakeoffLine'))
    CREATE NONCLUSTERED INDEX IX_est_TakeoffLine_TenantId ON est.TakeoffLine (TenantId);
GO

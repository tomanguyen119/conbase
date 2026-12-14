-- =============================================================================
-- CONBASE – V016 strategic phase S7: Sustainability & Carbon Intelligence (see docs/10-strategic-audit.md, §3.8)
--   eqp.Equipment (+)       – FuelType: what the machine burns; without it, fuel logged for the machine cannot be converted to emissions.
--   esg.EmissionFactor      – emission factors ENTERED BY THE COMPANY with source, year, version, unit, method and boundary. Nothing is
--                             pre-installed: the system never invents a factor. Factors are immutable once created (a correction is a new
--                             version that supersedes the old one); they start UNVERIFIED and only a person with esg.data.verify can mark
--                             them VERIFIED, with a supporting document.
--   esg.ActivityRecord      – activity data per project: material issued/returned (from posted stock documents), fuel burnt (from equipment
--                             usage logs), and typed-in records (electricity, water, transport, waste, subcontractor, rented equipment,
--                             generators) with quantity, unit, period, area, data quality and the supporting document. Each record carries
--                             the CURRENT result of the calculation: CALCULATED, or why it is not (missing factor, unit mismatch, missing data)
--                             – a missing factor is never counted as zero.
--   esg.EmissionRecord      – append-only history of calculations: activity × factor (with the factor value and unit conversion used).
--   esg.Target              – reduction targets (absolute or per m²) per company / project and year.
--   esg.Report              – ESG report DRAFTS: a frozen snapshot with assumptions, data completeness and the factors used. A report can only be
--                             DRAFT or ARCHIVED – the system never issues a final / certified ESG statement.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF SCHEMA_ID(N'esg') IS NULL EXEC(N'CREATE SCHEMA esg AUTHORIZATION dbo');
GO

-- ------------------------------------------------------------------ equipment fuel type
IF COL_LENGTH(N'eqp.Equipment', N'FuelType') IS NULL ALTER TABLE eqp.Equipment ADD FuelType nvarchar(20) NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_eqp_Equipment_FuelType')
    ALTER TABLE eqp.Equipment ADD CONSTRAINT CK_eqp_Equipment_FuelType
        CHECK (FuelType IS NULL OR FuelType IN (N'DIESEL', N'GASOLINE', N'LPG', N'NATURAL_GAS', N'BIODIESEL', N'ELECTRIC', N'NONE'));
GO

-- ------------------------------------------------------------------ emission factors
IF OBJECT_ID(N'esg.EmissionFactor', N'U') IS NULL
CREATE TABLE esg.EmissionFactor (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_esg_EmissionFactor PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_esg_EmissionFactor_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_esg_EmissionFactor_CompanyId REFERENCES core.Company(Id),
    FactorCode nvarchar(50) NOT NULL,
    Name nvarchar(255) NOT NULL,
    ActivityType nvarchar(20) NOT NULL,
    -- what the factor applies to (exactly one kind of key, depending on the activity type)
    MaterialId bigint NULL CONSTRAINT FK_esg_EmissionFactor_MaterialId REFERENCES mat.Material(Id),
    MaterialCategoryId bigint NULL CONSTRAINT FK_esg_EmissionFactor_MaterialCategoryId REFERENCES mat.Category(Id),
    FuelType nvarchar(20) NULL,
    SubType nvarchar(50) NULL,
    Unit nvarchar(20) NOT NULL,              -- the activity unit the factor is expressed per (kg CO2e per Unit)
    Value decimal(28,10) NOT NULL,
    GasBasis nvarchar(10) NOT NULL CONSTRAINT DF_esg_EmissionFactor_GasBasis DEFAULT (N'CO2E'),
    Source nvarchar(500) NOT NULL,           -- publisher / document the factor comes from
    SourceYear int NOT NULL,
    VersionLabel nvarchar(50) NOT NULL,
    Method nvarchar(1000) NOT NULL,
    Boundary nvarchar(20) NOT NULL,          -- the calculation boundary ("phạm vi") of the factor
    Region nvarchar(100) NULL,
    ValidFrom date NOT NULL,
    ValidTo date NULL,
    VerificationStatus nvarchar(12) NOT NULL CONSTRAINT DF_esg_EmissionFactor_Verification DEFAULT (N'UNVERIFIED'),
    VerifiedBy bigint NULL CONSTRAINT FK_esg_EmissionFactor_VerifiedBy REFERENCES core.AppUser(Id),
    VerifiedAt datetime2(3) NULL,
    VerificationDocumentId bigint NULL CONSTRAINT FK_esg_EmissionFactor_VerificationDocumentId REFERENCES doc.Document(Id),
    VerificationNote nvarchar(1000) NULL,
    Status nvarchar(10) NOT NULL CONSTRAINT DF_esg_EmissionFactor_Status DEFAULT (N'ACTIVE'),
    RetiredReason nvarchar(500) NULL,
    SupersedesId bigint NULL CONSTRAINT FK_esg_EmissionFactor_SupersedesId REFERENCES esg.EmissionFactor(Id),
    Note nvarchar(1000) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_esg_EmissionFactor_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NOT NULL CONSTRAINT FK_esg_EmissionFactor_CreatedBy REFERENCES core.AppUser(Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL,
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_esg_EmissionFactor_ActivityType CHECK (ActivityType IN (N'MATERIAL', N'FUEL', N'ELECTRICITY', N'WATER', N'TRANSPORT', N'WASTE',
        N'SUBCONTRACT', N'EQUIPMENT_RENTAL', N'OTHER')),
    CONSTRAINT CK_esg_EmissionFactor_Key CHECK (
        (ActivityType = N'MATERIAL' AND FuelType IS NULL AND SubType IS NULL
            AND ((MaterialId IS NOT NULL AND MaterialCategoryId IS NULL) OR (MaterialId IS NULL AND MaterialCategoryId IS NOT NULL)))
        OR (ActivityType = N'FUEL' AND FuelType IS NOT NULL AND MaterialId IS NULL AND MaterialCategoryId IS NULL AND SubType IS NULL)
        OR (ActivityType NOT IN (N'MATERIAL', N'FUEL') AND SubType IS NOT NULL AND MaterialId IS NULL AND MaterialCategoryId IS NULL AND FuelType IS NULL)),
    CONSTRAINT CK_esg_EmissionFactor_FuelType CHECK (FuelType IS NULL OR FuelType IN (N'DIESEL', N'GASOLINE', N'LPG', N'NATURAL_GAS', N'BIODIESEL')),
    CONSTRAINT CK_esg_EmissionFactor_Value CHECK (Value >= 0),
    CONSTRAINT CK_esg_EmissionFactor_GasBasis CHECK (GasBasis IN (N'CO2E', N'CO2')),
    CONSTRAINT CK_esg_EmissionFactor_Year CHECK (SourceYear BETWEEN 1990 AND 2100),
    CONSTRAINT CK_esg_EmissionFactor_Boundary CHECK (Boundary IN (N'COMBUSTION', N'WELL_TO_WHEEL', N'CRADLE_TO_GATE', N'CRADLE_TO_SITE',
        N'GRID_AVERAGE', N'WASTE_TREATMENT', N'SPEND_BASED', N'OTHER')),
    CONSTRAINT CK_esg_EmissionFactor_Validity CHECK (ValidTo IS NULL OR ValidTo >= ValidFrom),
    CONSTRAINT CK_esg_EmissionFactor_Verification CHECK (
        (VerificationStatus = N'UNVERIFIED' AND VerifiedBy IS NULL AND VerifiedAt IS NULL AND VerificationDocumentId IS NULL)
        OR (VerificationStatus = N'VERIFIED' AND VerifiedBy IS NOT NULL AND VerifiedAt IS NOT NULL AND VerificationDocumentId IS NOT NULL)),
    CONSTRAINT CK_esg_EmissionFactor_Status CHECK ((Status = N'ACTIVE' AND RetiredReason IS NULL) OR (Status = N'RETIRED' AND RetiredReason IS NOT NULL))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_esg_EmissionFactor_Code' AND object_id = OBJECT_ID(N'esg.EmissionFactor'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_esg_EmissionFactor_Code ON esg.EmissionFactor (TenantId, CompanyId, FactorCode);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_esg_EmissionFactor_Lookup' AND object_id = OBJECT_ID(N'esg.EmissionFactor'))
    CREATE NONCLUSTERED INDEX IX_esg_EmissionFactor_Lookup ON esg.EmissionFactor (TenantId, CompanyId, ActivityType, Status) INCLUDE (ValidFrom, ValidTo);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_esg_EmissionFactor_Material' AND object_id = OBJECT_ID(N'esg.EmissionFactor'))
    CREATE NONCLUSTERED INDEX IX_esg_EmissionFactor_Material ON esg.EmissionFactor (MaterialId) WHERE MaterialId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_esg_EmissionFactor_MaterialCategory' AND object_id = OBJECT_ID(N'esg.EmissionFactor'))
    CREATE NONCLUSTERED INDEX IX_esg_EmissionFactor_MaterialCategory ON esg.EmissionFactor (MaterialCategoryId) WHERE MaterialCategoryId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_esg_EmissionFactor_VerifiedBy' AND object_id = OBJECT_ID(N'esg.EmissionFactor'))
    CREATE NONCLUSTERED INDEX IX_esg_EmissionFactor_VerifiedBy ON esg.EmissionFactor (VerifiedBy) WHERE VerifiedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_esg_EmissionFactor_VerificationDocument' AND object_id = OBJECT_ID(N'esg.EmissionFactor'))
    CREATE NONCLUSTERED INDEX IX_esg_EmissionFactor_VerificationDocument ON esg.EmissionFactor (VerificationDocumentId) WHERE VerificationDocumentId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_esg_EmissionFactor_Supersedes' AND object_id = OBJECT_ID(N'esg.EmissionFactor'))
    CREATE NONCLUSTERED INDEX IX_esg_EmissionFactor_Supersedes ON esg.EmissionFactor (SupersedesId) WHERE SupersedesId IS NOT NULL;
GO

-- ------------------------------------------------------------------ activity data
IF OBJECT_ID(N'esg.ActivityRecord', N'U') IS NULL
CREATE TABLE esg.ActivityRecord (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_esg_ActivityRecord PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_esg_ActivityRecord_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_esg_ActivityRecord_CompanyId REFERENCES core.Company(Id),
    ProjectId bigint NOT NULL CONSTRAINT FK_esg_ActivityRecord_ProjectId REFERENCES prj.Project(Id),
    RecordNo nvarchar(30) NOT NULL,
    ActivityType nvarchar(20) NOT NULL,
    Scope tinyint NOT NULL,
    ScopeCategory nvarchar(30) NOT NULL,
    SourceType nvarchar(20) NOT NULL,        -- MANUAL, STOCK_ISSUE, STOCK_RETURN, EQUIPMENT_USAGE
    SourceId bigint NULL,                    -- inv.StockDocumentLine.Id / eqp.UsageLog.Id for records taken from ERP documents
    SourceRef nvarchar(100) NULL,            -- document number shown to users (stock document no., equipment code)
    ActivityDate date NOT NULL,
    PeriodFrom date NULL,
    PeriodTo date NULL,
    Quantity decimal(28,6) NOT NULL,
    Unit nvarchar(20) NOT NULL,
    Hours decimal(18,4) NULL,                -- operating hours (fuel records): consumption rate = Quantity / Hours
    MaterialId bigint NULL CONSTRAINT FK_esg_ActivityRecord_MaterialId REFERENCES mat.Material(Id),
    EquipmentId bigint NULL CONSTRAINT FK_esg_ActivityRecord_EquipmentId REFERENCES eqp.Equipment(Id),
    PartnerId bigint NULL CONSTRAINT FK_esg_ActivityRecord_PartnerId REFERENCES core.Partner(Id),
    FuelType nvarchar(20) NULL,
    SubType nvarchar(50) NULL,
    WbsItemId bigint NULL CONSTRAINT FK_esg_ActivityRecord_WbsItemId REFERENCES prj.WbsItem(Id),
    Location nvarchar(255) NULL,
    Description nvarchar(500) NULL,
    DocumentId bigint NULL CONSTRAINT FK_esg_ActivityRecord_DocumentId REFERENCES doc.Document(Id),
    DataQuality nvarchar(12) NOT NULL,       -- MEASURED (meter / weighbridge), INVOICED (bill / delivery note), ESTIMATED
    -- current result of the calculation (history in esg.EmissionRecord)
    CalcStatus nvarchar(15) NOT NULL CONSTRAINT DF_esg_ActivityRecord_CalcStatus DEFAULT (N'PENDING'),
    CalcNote nvarchar(500) NULL,
    FactorId bigint NULL CONSTRAINT FK_esg_ActivityRecord_FactorId REFERENCES esg.EmissionFactor(Id),
    EmissionKg decimal(28,6) NULL,
    CalculatedAt datetime2(3) NULL,
    VerificationStatus nvarchar(12) NOT NULL CONSTRAINT DF_esg_ActivityRecord_Verification DEFAULT (N'UNVERIFIED'),
    VerifiedBy bigint NULL CONSTRAINT FK_esg_ActivityRecord_VerifiedBy REFERENCES core.AppUser(Id),
    VerifiedAt datetime2(3) NULL,
    Status nvarchar(10) NOT NULL CONSTRAINT DF_esg_ActivityRecord_Status DEFAULT (N'ACTIVE'),
    VoidReason nvarchar(500) NULL,
    VoidedBy bigint NULL CONSTRAINT FK_esg_ActivityRecord_VoidedBy REFERENCES core.AppUser(Id),
    VoidedAt datetime2(3) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_esg_ActivityRecord_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_esg_ActivityRecord_CreatedBy REFERENCES core.AppUser(Id), -- NULL = taken from an ERP document by the system
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL,
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_esg_ActivityRecord_ActivityType CHECK (ActivityType IN (N'MATERIAL', N'FUEL', N'ELECTRICITY', N'WATER', N'TRANSPORT', N'WASTE',
        N'SUBCONTRACT', N'EQUIPMENT_RENTAL', N'OTHER')),
    CONSTRAINT CK_esg_ActivityRecord_Scope CHECK (Scope IN (1, 2, 3)),
    CONSTRAINT CK_esg_ActivityRecord_SourceType CHECK (SourceType IN (N'MANUAL', N'STOCK_ISSUE', N'STOCK_RETURN', N'EQUIPMENT_USAGE')),
    CONSTRAINT CK_esg_ActivityRecord_Source CHECK ((SourceType = N'MANUAL' AND SourceId IS NULL) OR (SourceType <> N'MANUAL' AND SourceId IS NOT NULL)),
    -- only a material return to stock is negative; every other quantity is positive
    CONSTRAINT CK_esg_ActivityRecord_Quantity CHECK ((SourceType = N'STOCK_RETURN' AND Quantity < 0) OR (SourceType <> N'STOCK_RETURN' AND Quantity > 0)),
    CONSTRAINT CK_esg_ActivityRecord_Period CHECK (PeriodFrom IS NULL OR PeriodTo IS NULL OR PeriodTo >= PeriodFrom),
    CONSTRAINT CK_esg_ActivityRecord_Hours CHECK (Hours IS NULL OR Hours >= 0),
    CONSTRAINT CK_esg_ActivityRecord_DataQuality CHECK (DataQuality IN (N'MEASURED', N'INVOICED', N'ESTIMATED')),
    CONSTRAINT CK_esg_ActivityRecord_CalcStatus CHECK (CalcStatus IN (N'PENDING', N'CALCULATED', N'MISSING_FACTOR', N'UNIT_MISMATCH', N'MISSING_DATA')),
    -- a value exists only for a calculated record: a missing factor is never stored as zero
    CONSTRAINT CK_esg_ActivityRecord_Calc CHECK ((CalcStatus = N'CALCULATED' AND EmissionKg IS NOT NULL AND FactorId IS NOT NULL)
                                              OR (CalcStatus <> N'CALCULATED' AND EmissionKg IS NULL)),
    CONSTRAINT CK_esg_ActivityRecord_Verification CHECK ((VerificationStatus = N'UNVERIFIED' AND VerifiedBy IS NULL)
                                                      OR (VerificationStatus = N'VERIFIED' AND VerifiedBy IS NOT NULL AND VerifiedAt IS NOT NULL)),
    CONSTRAINT CK_esg_ActivityRecord_Status CHECK ((Status = N'ACTIVE' AND VoidReason IS NULL) OR (Status = N'VOID' AND VoidReason IS NOT NULL AND VoidedAt IS NOT NULL))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_esg_ActivityRecord_No' AND object_id = OBJECT_ID(N'esg.ActivityRecord'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_esg_ActivityRecord_No ON esg.ActivityRecord (TenantId, CompanyId, RecordNo);
-- one activity per ERP source line: the synchronisation can never count a stock line or a usage log twice
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_esg_ActivityRecord_Source' AND object_id = OBJECT_ID(N'esg.ActivityRecord'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_esg_ActivityRecord_Source ON esg.ActivityRecord (TenantId, SourceType, SourceId) WHERE SourceId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_esg_ActivityRecord_Project' AND object_id = OBJECT_ID(N'esg.ActivityRecord'))
    CREATE NONCLUSTERED INDEX IX_esg_ActivityRecord_Project ON esg.ActivityRecord (ProjectId, Status, ActivityDate) INCLUDE (Scope, CalcStatus, EmissionKg);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_esg_ActivityRecord_Company' AND object_id = OBJECT_ID(N'esg.ActivityRecord'))
    CREATE NONCLUSTERED INDEX IX_esg_ActivityRecord_Company ON esg.ActivityRecord (TenantId, CompanyId, Status, ActivityType);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_esg_ActivityRecord_Material' AND object_id = OBJECT_ID(N'esg.ActivityRecord'))
    CREATE NONCLUSTERED INDEX IX_esg_ActivityRecord_Material ON esg.ActivityRecord (MaterialId) WHERE MaterialId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_esg_ActivityRecord_Equipment' AND object_id = OBJECT_ID(N'esg.ActivityRecord'))
    CREATE NONCLUSTERED INDEX IX_esg_ActivityRecord_Equipment ON esg.ActivityRecord (EquipmentId) WHERE EquipmentId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_esg_ActivityRecord_Partner' AND object_id = OBJECT_ID(N'esg.ActivityRecord'))
    CREATE NONCLUSTERED INDEX IX_esg_ActivityRecord_Partner ON esg.ActivityRecord (PartnerId) WHERE PartnerId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_esg_ActivityRecord_Wbs' AND object_id = OBJECT_ID(N'esg.ActivityRecord'))
    CREATE NONCLUSTERED INDEX IX_esg_ActivityRecord_Wbs ON esg.ActivityRecord (WbsItemId) WHERE WbsItemId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_esg_ActivityRecord_Document' AND object_id = OBJECT_ID(N'esg.ActivityRecord'))
    CREATE NONCLUSTERED INDEX IX_esg_ActivityRecord_Document ON esg.ActivityRecord (DocumentId) WHERE DocumentId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_esg_ActivityRecord_Factor' AND object_id = OBJECT_ID(N'esg.ActivityRecord'))
    CREATE NONCLUSTERED INDEX IX_esg_ActivityRecord_Factor ON esg.ActivityRecord (FactorId) WHERE FactorId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_esg_ActivityRecord_VerifiedBy' AND object_id = OBJECT_ID(N'esg.ActivityRecord'))
    CREATE NONCLUSTERED INDEX IX_esg_ActivityRecord_VerifiedBy ON esg.ActivityRecord (VerifiedBy) WHERE VerifiedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_esg_ActivityRecord_VoidedBy' AND object_id = OBJECT_ID(N'esg.ActivityRecord'))
    CREATE NONCLUSTERED INDEX IX_esg_ActivityRecord_VoidedBy ON esg.ActivityRecord (VoidedBy) WHERE VoidedBy IS NOT NULL;
GO

-- ------------------------------------------------------------------ calculation history (append-only)
IF OBJECT_ID(N'esg.EmissionRecord', N'U') IS NULL
CREATE TABLE esg.EmissionRecord (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_esg_EmissionRecord PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_esg_EmissionRecord_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_esg_EmissionRecord_CompanyId REFERENCES core.Company(Id),
    ActivityId bigint NOT NULL CONSTRAINT FK_esg_EmissionRecord_ActivityId REFERENCES esg.ActivityRecord(Id),
    FactorId bigint NOT NULL CONSTRAINT FK_esg_EmissionRecord_FactorId REFERENCES esg.EmissionFactor(Id),
    Scope tinyint NOT NULL,
    Quantity decimal(28,6) NOT NULL,
    Unit nvarchar(20) NOT NULL,
    ConversionFactor decimal(28,10) NOT NULL,   -- activity unit → factor unit
    FactorUnit nvarchar(20) NOT NULL,
    FactorValue decimal(28,10) NOT NULL,
    EmissionKg decimal(28,6) NOT NULL,
    Method nvarchar(500) NOT NULL,
    IsCurrent bit NOT NULL,
    CalculatedAt datetime2(3) NOT NULL CONSTRAINT DF_esg_EmissionRecord_CalculatedAt DEFAULT (sysutcdatetime()),
    CalculatedBy bigint NULL CONSTRAINT FK_esg_EmissionRecord_CalculatedBy REFERENCES core.AppUser(Id), -- NULL = scheduled run
    CONSTRAINT CK_esg_EmissionRecord_Scope CHECK (Scope IN (1, 2, 3)),
    CONSTRAINT CK_esg_EmissionRecord_Conversion CHECK (ConversionFactor > 0)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_esg_EmissionRecord_Activity' AND object_id = OBJECT_ID(N'esg.EmissionRecord'))
    CREATE NONCLUSTERED INDEX IX_esg_EmissionRecord_Activity ON esg.EmissionRecord (ActivityId, Id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_esg_EmissionRecord_Current' AND object_id = OBJECT_ID(N'esg.EmissionRecord'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_esg_EmissionRecord_Current ON esg.EmissionRecord (ActivityId) WHERE IsCurrent = 1;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_esg_EmissionRecord_Factor' AND object_id = OBJECT_ID(N'esg.EmissionRecord'))
    CREATE NONCLUSTERED INDEX IX_esg_EmissionRecord_Factor ON esg.EmissionRecord (FactorId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_esg_EmissionRecord_CalculatedBy' AND object_id = OBJECT_ID(N'esg.EmissionRecord'))
    CREATE NONCLUSTERED INDEX IX_esg_EmissionRecord_CalculatedBy ON esg.EmissionRecord (CalculatedBy) WHERE CalculatedBy IS NOT NULL;
GO

-- ------------------------------------------------------------------ targets
IF OBJECT_ID(N'esg.Target', N'U') IS NULL
CREATE TABLE esg.Target (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_esg_Target PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_esg_Target_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_esg_Target_CompanyId REFERENCES core.Company(Id),
    ProjectId bigint NULL CONSTRAINT FK_esg_Target_ProjectId REFERENCES prj.Project(Id),   -- NULL = whole company
    TargetYear int NOT NULL,
    Scope tinyint NULL,                                                                    -- NULL = all scopes
    TargetType nvarchar(12) NOT NULL,                                                      -- ABSOLUTE (t CO2e) / INTENSITY (kg CO2e per m²)
    TargetValue decimal(28,6) NOT NULL,
    BaselineValue decimal(28,6) NULL,
    BaselineYear int NULL,
    Note nvarchar(1000) NULL,
    Status nvarchar(10) NOT NULL CONSTRAINT DF_esg_Target_Status DEFAULT (N'ACTIVE'),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_esg_Target_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NOT NULL CONSTRAINT FK_esg_Target_CreatedBy REFERENCES core.AppUser(Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL,
    CONSTRAINT CK_esg_Target_Year CHECK (TargetYear BETWEEN 2000 AND 2100 AND (BaselineYear IS NULL OR BaselineYear BETWEEN 1990 AND 2100)),
    CONSTRAINT CK_esg_Target_Scope CHECK (Scope IS NULL OR Scope IN (1, 2, 3)),
    CONSTRAINT CK_esg_Target_Type CHECK (TargetType IN (N'ABSOLUTE', N'INTENSITY')),
    CONSTRAINT CK_esg_Target_Value CHECK (TargetValue >= 0 AND (BaselineValue IS NULL OR BaselineValue >= 0)),
    CONSTRAINT CK_esg_Target_Status CHECK (Status IN (N'ACTIVE', N'ARCHIVED'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_esg_Target_Company' AND object_id = OBJECT_ID(N'esg.Target'))
    CREATE NONCLUSTERED INDEX IX_esg_Target_Company ON esg.Target (TenantId, CompanyId, TargetYear);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_esg_Target_Project' AND object_id = OBJECT_ID(N'esg.Target'))
    CREATE NONCLUSTERED INDEX IX_esg_Target_Project ON esg.Target (ProjectId) WHERE ProjectId IS NOT NULL;
GO

-- ------------------------------------------------------------------ ESG report drafts
IF OBJECT_ID(N'esg.Report', N'U') IS NULL
CREATE TABLE esg.Report (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_esg_Report PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_esg_Report_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_esg_Report_CompanyId REFERENCES core.Company(Id),
    ReportNo nvarchar(30) NOT NULL,
    Title nvarchar(255) NOT NULL,
    ProjectId bigint NULL CONSTRAINT FK_esg_Report_ProjectId REFERENCES prj.Project(Id),
    PeriodFrom date NOT NULL,
    PeriodTo date NOT NULL,
    Content nvarchar(max) NOT NULL,
    Status nvarchar(10) NOT NULL CONSTRAINT DF_esg_Report_Status DEFAULT (N'DRAFT'),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_esg_Report_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NOT NULL CONSTRAINT FK_esg_Report_CreatedBy REFERENCES core.AppUser(Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL,
    -- a generated report is a draft for people to review; the system never issues a final / certified ESG statement
    CONSTRAINT CK_esg_Report_Status CHECK (Status IN (N'DRAFT', N'ARCHIVED')),
    CONSTRAINT CK_esg_Report_Period CHECK (PeriodTo >= PeriodFrom),
    CONSTRAINT CK_esg_Report_Json CHECK (ISJSON(Content) = 1)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_esg_Report_No' AND object_id = OBJECT_ID(N'esg.Report'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_esg_Report_No ON esg.Report (TenantId, CompanyId, ReportNo);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_esg_Report_Project' AND object_id = OBJECT_ID(N'esg.Report'))
    CREATE NONCLUSTERED INDEX IX_esg_Report_Project ON esg.Report (ProjectId) WHERE ProjectId IS NOT NULL;
GO

-- ------------------------------------------------------------------ AI OS: sustainability agent domain
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_ai_Agent_Domain'
           AND definition NOT LIKE N'%SUSTAINABILITY%')
BEGIN
    ALTER TABLE ai.Agent DROP CONSTRAINT CK_ai_Agent_Domain;
    ALTER TABLE ai.Agent ADD CONSTRAINT CK_ai_Agent_Domain CHECK (BusinessDomain IN (N'PROCUREMENT', N'MATERIAL', N'FINANCE', N'SUPPLIER', N'DATA',
        N'WORKFLOW', N'DOCUMENT', N'PROJECT', N'CONTRACT', N'TENDER', N'BIM', N'BENCHMARK', N'SUSTAINABILITY', N'GENERAL'));
END
GO

-- =============================================================================
-- CONBASE – V014 strategic phase S5: Project Digital Twin (see docs/10-strategic-audit.md, §3.1)
--   bim.Model            – a BIM model of a project (one discipline: kiến trúc, kết cấu, MEP …); points at its current processed version.
--   bim.ModelVersion     – one uploaded IFC file (IFC2X3 / IFC4 / IFC4X3) stored in the document store; PENDING → PROCESSING → READY / FAILED.
--   bim.ProcessingJob    – the background queue: an IFC file is NEVER parsed inside the HTTP request that uploads it.
--   bim.Storey           – building storeys of a version (floor navigation, grouping).
--   bim.Element          – the business view of each element of a version: IFC GlobalId, type, name, tag, storey, type name, material, quantities,
--                          and a signature used to compare versions. The ERP never uses GlobalId as a primary key: every table keeps its own Id.
--   bim.ElementProperty  – property sets / quantities of the elements (for search and quantity checks; capped per version, see BimOptions).
--   bim.ElementMapping   – many-to-many link between an element (by GlobalId, at MODEL level so it survives new versions) and an ERP record
--                          (WBS, BOQ item, cost code, material, PO, contract, document, field issue, quality inspection, acceptance, variation).
--                          A new version carries mappings over by GlobalId; a GlobalId that disappeared turns the mapping ORPHANED (never deleted).
--   bim.MappingChange    – history of every mapping (created, orphaned, restored, remapped, removed) with the version that caused it.
--   bim.Viewpoint        – saved camera + visibility/section state of a version.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF SCHEMA_ID(N'bim') IS NULL EXEC(N'CREATE SCHEMA bim AUTHORIZATION dbo');
GO

-- ------------------------------------------------------------------ model + versions + queue
IF OBJECT_ID(N'bim.Model', N'U') IS NULL
CREATE TABLE bim.Model (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_bim_Model PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_bim_Model_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_bim_Model_CompanyId REFERENCES core.Company(Id),
    ProjectId bigint NOT NULL CONSTRAINT FK_bim_Model_ProjectId REFERENCES prj.Project(Id),
    ModelCode nvarchar(50) NOT NULL,
    ModelName nvarchar(255) NOT NULL,
    Discipline nvarchar(20) NOT NULL,
    Description nvarchar(1000) NULL,
    Status nvarchar(20) NOT NULL CONSTRAINT DF_bim_Model_Status DEFAULT (N'ACTIVE'),
    CurrentVersionId bigint NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_bim_Model_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NOT NULL CONSTRAINT FK_bim_Model_CreatedBy REFERENCES core.AppUser(Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL,
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_bim_Model_Discipline CHECK (Discipline IN (N'ARCHITECTURE', N'STRUCTURE', N'MEP', N'CIVIL', N'COORDINATION', N'OTHER')),
    CONSTRAINT CK_bim_Model_Status CHECK (Status IN (N'ACTIVE', N'ARCHIVED'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_bim_Model_Code' AND object_id = OBJECT_ID(N'bim.Model'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_bim_Model_Code ON bim.Model (ProjectId, ModelCode);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_bim_Model_Company' AND object_id = OBJECT_ID(N'bim.Model'))
    CREATE NONCLUSTERED INDEX IX_bim_Model_Company ON bim.Model (TenantId, CompanyId, Status);
GO

IF OBJECT_ID(N'bim.ModelVersion', N'U') IS NULL
CREATE TABLE bim.ModelVersion (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_bim_ModelVersion PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_bim_ModelVersion_TenantId REFERENCES core.Tenant(Id),
    ModelId bigint NOT NULL CONSTRAINT FK_bim_ModelVersion_ModelId REFERENCES bim.Model(Id),
    VersionNo int NOT NULL,
    DocumentId bigint NOT NULL CONSTRAINT FK_bim_ModelVersion_DocumentId REFERENCES doc.Document(Id),
    FileName nvarchar(255) NOT NULL,
    FileSize bigint NOT NULL,
    IfcSchema nvarchar(10) NULL,
    LengthUnit nvarchar(20) NULL,
    Status nvarchar(20) NOT NULL CONSTRAINT DF_bim_ModelVersion_Status DEFAULT (N'PENDING'),
    EntityCount bigint NOT NULL CONSTRAINT DF_bim_ModelVersion_EntityCount DEFAULT (0),
    ElementCount int NOT NULL CONSTRAINT DF_bim_ModelVersion_ElementCount DEFAULT (0),
    StoreyCount int NOT NULL CONSTRAINT DF_bim_ModelVersion_StoreyCount DEFAULT (0),
    PropertyCount bigint NOT NULL CONSTRAINT DF_bim_ModelVersion_PropertyCount DEFAULT (0),
    Warnings nvarchar(max) NULL,
    Error nvarchar(2000) NULL,
    ChangeNote nvarchar(1000) NULL,
    ProcessedAt datetime2(3) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_bim_ModelVersion_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NOT NULL CONSTRAINT FK_bim_ModelVersion_CreatedBy REFERENCES core.AppUser(Id),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_bim_ModelVersion_Status CHECK (Status IN (N'PENDING', N'PROCESSING', N'READY', N'FAILED')),
    CONSTRAINT CK_bim_ModelVersion_Schema CHECK (IfcSchema IS NULL OR IfcSchema IN (N'IFC2X3', N'IFC4', N'IFC4X3')),
    CONSTRAINT CK_bim_ModelVersion_Counts CHECK (EntityCount >= 0 AND ElementCount >= 0 AND StoreyCount >= 0 AND PropertyCount >= 0 AND FileSize > 0),
    -- a failed version always says why
    CONSTRAINT CK_bim_ModelVersion_Error CHECK (Status <> N'FAILED' OR Error IS NOT NULL)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_bim_ModelVersion_No' AND object_id = OBJECT_ID(N'bim.ModelVersion'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_bim_ModelVersion_No ON bim.ModelVersion (ModelId, VersionNo);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_bim_ModelVersion_DocumentId' AND object_id = OBJECT_ID(N'bim.ModelVersion'))
    CREATE NONCLUSTERED INDEX IX_bim_ModelVersion_DocumentId ON bim.ModelVersion (DocumentId);
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_bim_Model_CurrentVersionId')
    ALTER TABLE bim.Model ADD CONSTRAINT FK_bim_Model_CurrentVersionId FOREIGN KEY (CurrentVersionId) REFERENCES bim.ModelVersion(Id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_bim_Model_CurrentVersionId' AND object_id = OBJECT_ID(N'bim.Model'))
    CREATE NONCLUSTERED INDEX IX_bim_Model_CurrentVersionId ON bim.Model (CurrentVersionId) WHERE CurrentVersionId IS NOT NULL;
GO

IF OBJECT_ID(N'bim.ProcessingJob', N'U') IS NULL
CREATE TABLE bim.ProcessingJob (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_bim_ProcessingJob PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_bim_ProcessingJob_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_bim_ProcessingJob_CompanyId REFERENCES core.Company(Id),
    VersionId bigint NOT NULL CONSTRAINT FK_bim_ProcessingJob_VersionId REFERENCES bim.ModelVersion(Id),
    Status nvarchar(20) NOT NULL CONSTRAINT DF_bim_ProcessingJob_Status DEFAULT (N'QUEUED'),
    Attempts int NOT NULL CONSTRAINT DF_bim_ProcessingJob_Attempts DEFAULT (0),
    NextAttemptAt datetime2(3) NULL,
    LockedUntil datetime2(3) NULL,
    StartedAt datetime2(3) NULL,
    FinishedAt datetime2(3) NULL,
    Stage nvarchar(30) NULL,
    Error nvarchar(2000) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_bim_ProcessingJob_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NOT NULL CONSTRAINT FK_bim_ProcessingJob_CreatedBy REFERENCES core.AppUser(Id),
    CONSTRAINT CK_bim_ProcessingJob_Status CHECK (Status IN (N'QUEUED', N'RUNNING', N'SUCCEEDED', N'FAILED')),
    CONSTRAINT CK_bim_ProcessingJob_Attempts CHECK (Attempts >= 0)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_bim_ProcessingJob_Queue' AND object_id = OBJECT_ID(N'bim.ProcessingJob'))
    CREATE NONCLUSTERED INDEX IX_bim_ProcessingJob_Queue ON bim.ProcessingJob (Status, NextAttemptAt) INCLUDE (LockedUntil);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_bim_ProcessingJob_VersionId' AND object_id = OBJECT_ID(N'bim.ProcessingJob'))
    CREATE NONCLUSTERED INDEX IX_bim_ProcessingJob_VersionId ON bim.ProcessingJob (VersionId);
GO

-- ------------------------------------------------------------------ business view of a version
IF OBJECT_ID(N'bim.Storey', N'U') IS NULL
CREATE TABLE bim.Storey (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_bim_Storey PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_bim_Storey_TenantId REFERENCES core.Tenant(Id),
    VersionId bigint NOT NULL CONSTRAINT FK_bim_Storey_VersionId REFERENCES bim.ModelVersion(Id),
    ExpressId int NOT NULL,
    GlobalId varchar(22) COLLATE Latin1_General_100_BIN2 NOT NULL,
    Name nvarchar(255) NULL,
    Elevation decimal(19,6) NULL,
    SortOrder int NOT NULL
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_bim_Storey_Express' AND object_id = OBJECT_ID(N'bim.Storey'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_bim_Storey_Express ON bim.Storey (VersionId, ExpressId);
GO

IF OBJECT_ID(N'bim.Element', N'U') IS NULL
CREATE TABLE bim.Element (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_bim_Element PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_bim_Element_TenantId REFERENCES core.Tenant(Id),
    VersionId bigint NOT NULL CONSTRAINT FK_bim_Element_VersionId REFERENCES bim.ModelVersion(Id),
    ExpressId int NOT NULL,
    -- IFC GlobalId is case-sensitive base-64: binary collation
    GlobalId varchar(22) COLLATE Latin1_General_100_BIN2 NOT NULL,
    IfcType varchar(64) NOT NULL,
    Name nvarchar(255) NULL,
    ObjectType nvarchar(255) NULL,
    Tag nvarchar(100) NULL,
    StoreyId bigint NULL CONSTRAINT FK_bim_Element_StoreyId REFERENCES bim.Storey(Id),
    TypeName nvarchar(255) NULL,
    Material nvarchar(255) NULL,
    Length decimal(19,6) NULL,
    Area decimal(19,6) NULL,
    Volume decimal(19,6) NULL,
    Weight decimal(19,6) NULL,
    Quantity decimal(19,6) NULL,
    Signature binary(16) NOT NULL
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_bim_Element_GlobalId' AND object_id = OBJECT_ID(N'bim.Element'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_bim_Element_GlobalId ON bim.Element (VersionId, GlobalId) INCLUDE (IfcType, StoreyId, Signature);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_bim_Element_Express' AND object_id = OBJECT_ID(N'bim.Element'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_bim_Element_Express ON bim.Element (VersionId, ExpressId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_bim_Element_Type' AND object_id = OBJECT_ID(N'bim.Element'))
    CREATE NONCLUSTERED INDEX IX_bim_Element_Type ON bim.Element (VersionId, IfcType);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_bim_Element_StoreyId' AND object_id = OBJECT_ID(N'bim.Element'))
    CREATE NONCLUSTERED INDEX IX_bim_Element_StoreyId ON bim.Element (StoreyId) WHERE StoreyId IS NOT NULL;
GO

IF OBJECT_ID(N'bim.ElementProperty', N'U') IS NULL
CREATE TABLE bim.ElementProperty (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_bim_ElementProperty PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_bim_ElementProperty_TenantId REFERENCES core.Tenant(Id),
    VersionId bigint NOT NULL CONSTRAINT FK_bim_ElementProperty_VersionId REFERENCES bim.ModelVersion(Id),
    ExpressId int NOT NULL,
    SetName nvarchar(255) NOT NULL,
    Name nvarchar(255) NOT NULL,
    Value nvarchar(1000) NULL,
    NumericValue decimal(19,6) NULL,
    Kind char(1) NOT NULL,
    CONSTRAINT CK_bim_ElementProperty_Kind CHECK (Kind IN ('P', 'T', 'Q'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_bim_ElementProperty_Element' AND object_id = OBJECT_ID(N'bim.ElementProperty'))
    CREATE NONCLUSTERED INDEX IX_bim_ElementProperty_Element ON bim.ElementProperty (VersionId, ExpressId);
GO

-- ------------------------------------------------------------------ mapping element ↔ ERP
IF OBJECT_ID(N'bim.ElementMapping', N'U') IS NULL
CREATE TABLE bim.ElementMapping (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_bim_ElementMapping PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_bim_ElementMapping_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_bim_ElementMapping_CompanyId REFERENCES core.Company(Id),
    ProjectId bigint NOT NULL CONSTRAINT FK_bim_ElementMapping_ProjectId REFERENCES prj.Project(Id),
    ModelId bigint NOT NULL CONSTRAINT FK_bim_ElementMapping_ModelId REFERENCES bim.Model(Id),
    GlobalId varchar(22) COLLATE Latin1_General_100_BIN2 NOT NULL,
    TargetType nvarchar(20) NOT NULL,
    TargetId bigint NOT NULL,
    Status nvarchar(20) NOT NULL CONSTRAINT DF_bim_ElementMapping_Status DEFAULT (N'ACTIVE'),
    Note nvarchar(500) NULL,
    ValidFromVersionId bigint NOT NULL CONSTRAINT FK_bim_ElementMapping_ValidFromVersionId REFERENCES bim.ModelVersion(Id),
    LastSeenVersionId bigint NOT NULL CONSTRAINT FK_bim_ElementMapping_LastSeenVersionId REFERENCES bim.ModelVersion(Id),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_bim_ElementMapping_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NOT NULL CONSTRAINT FK_bim_ElementMapping_CreatedBy REFERENCES core.AppUser(Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL,
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_bim_ElementMapping_TargetType CHECK (TargetType IN (N'WBS', N'BOQ_ITEM', N'COST_CODE', N'MATERIAL', N'PO', N'CONTRACT', N'DOCUMENT',
        N'ISSUE', N'QUALITY', N'ACCEPTANCE', N'VARIATION')),
    CONSTRAINT CK_bim_ElementMapping_Status CHECK (Status IN (N'ACTIVE', N'ORPHANED', N'REMOVED')),
    CONSTRAINT CK_bim_ElementMapping_GlobalId CHECK (LEN(GlobalId) = 22)
);
GO
-- one live link per element and ERP record (removed links stay as history)
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_bim_ElementMapping_Link' AND object_id = OBJECT_ID(N'bim.ElementMapping'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_bim_ElementMapping_Link ON bim.ElementMapping (ModelId, GlobalId, TargetType, TargetId) WHERE Status <> N'REMOVED';
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_bim_ElementMapping_Target' AND object_id = OBJECT_ID(N'bim.ElementMapping'))
    CREATE NONCLUSTERED INDEX IX_bim_ElementMapping_Target ON bim.ElementMapping (TenantId, TargetType, TargetId) INCLUDE (ModelId, GlobalId, Status);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_bim_ElementMapping_Model' AND object_id = OBJECT_ID(N'bim.ElementMapping'))
    CREATE NONCLUSTERED INDEX IX_bim_ElementMapping_Model ON bim.ElementMapping (ModelId, Status) INCLUDE (GlobalId, TargetType, TargetId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_bim_ElementMapping_ProjectId' AND object_id = OBJECT_ID(N'bim.ElementMapping'))
    CREATE NONCLUSTERED INDEX IX_bim_ElementMapping_ProjectId ON bim.ElementMapping (ProjectId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_bim_ElementMapping_ValidFrom' AND object_id = OBJECT_ID(N'bim.ElementMapping'))
    CREATE NONCLUSTERED INDEX IX_bim_ElementMapping_ValidFrom ON bim.ElementMapping (ValidFromVersionId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_bim_ElementMapping_LastSeen' AND object_id = OBJECT_ID(N'bim.ElementMapping'))
    CREATE NONCLUSTERED INDEX IX_bim_ElementMapping_LastSeen ON bim.ElementMapping (LastSeenVersionId);
GO

IF OBJECT_ID(N'bim.MappingChange', N'U') IS NULL
CREATE TABLE bim.MappingChange (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_bim_MappingChange PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_bim_MappingChange_TenantId REFERENCES core.Tenant(Id),
    MappingId bigint NOT NULL CONSTRAINT FK_bim_MappingChange_MappingId REFERENCES bim.ElementMapping(Id),
    VersionId bigint NULL CONSTRAINT FK_bim_MappingChange_VersionId REFERENCES bim.ModelVersion(Id),
    Action nvarchar(20) NOT NULL,
    OldGlobalId varchar(22) COLLATE Latin1_General_100_BIN2 NULL,
    NewGlobalId varchar(22) COLLATE Latin1_General_100_BIN2 NULL,
    Note nvarchar(500) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_bim_MappingChange_CreatedAt DEFAULT (sysutcdatetime()),
    -- NULL = the processing job (a new version orphaned / restored the mapping)
    CreatedBy bigint NULL CONSTRAINT FK_bim_MappingChange_CreatedBy REFERENCES core.AppUser(Id),
    CONSTRAINT CK_bim_MappingChange_Action CHECK (Action IN (N'CREATED', N'ORPHANED', N'RESTORED', N'REMAPPED', N'REMOVED'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_bim_MappingChange_MappingId' AND object_id = OBJECT_ID(N'bim.MappingChange'))
    CREATE NONCLUSTERED INDEX IX_bim_MappingChange_MappingId ON bim.MappingChange (MappingId, CreatedAt);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_bim_MappingChange_VersionId' AND object_id = OBJECT_ID(N'bim.MappingChange'))
    CREATE NONCLUSTERED INDEX IX_bim_MappingChange_VersionId ON bim.MappingChange (VersionId) WHERE VersionId IS NOT NULL;
GO

IF OBJECT_ID(N'bim.Viewpoint', N'U') IS NULL
CREATE TABLE bim.Viewpoint (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_bim_Viewpoint PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_bim_Viewpoint_TenantId REFERENCES core.Tenant(Id),
    ModelId bigint NOT NULL CONSTRAINT FK_bim_Viewpoint_ModelId REFERENCES bim.Model(Id),
    VersionId bigint NOT NULL CONSTRAINT FK_bim_Viewpoint_VersionId REFERENCES bim.ModelVersion(Id),
    Name nvarchar(255) NOT NULL,
    Camera nvarchar(1000) NOT NULL,
    State nvarchar(max) NULL,
    IsDeleted bit NOT NULL CONSTRAINT DF_bim_Viewpoint_IsDeleted DEFAULT (0),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_bim_Viewpoint_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NOT NULL CONSTRAINT FK_bim_Viewpoint_CreatedBy REFERENCES core.AppUser(Id),
    CONSTRAINT CK_bim_Viewpoint_Camera CHECK (ISJSON(Camera) = 1),
    CONSTRAINT CK_bim_Viewpoint_State CHECK (State IS NULL OR ISJSON(State) = 1)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_bim_Viewpoint_ModelId' AND object_id = OBJECT_ID(N'bim.Viewpoint'))
    CREATE NONCLUSTERED INDEX IX_bim_Viewpoint_ModelId ON bim.Viewpoint (ModelId, IsDeleted);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_bim_Viewpoint_VersionId' AND object_id = OBJECT_ID(N'bim.Viewpoint'))
    CREATE NONCLUSTERED INDEX IX_bim_Viewpoint_VersionId ON bim.Viewpoint (VersionId);
GO

-- 4D: a dependency between two WBS items of the SAME project, at most once (prj.WbsDependency existed since V002 without these rules)
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_prj_WbsDependency_Pair' AND object_id = OBJECT_ID(N'prj.WbsDependency'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_prj_WbsDependency_Pair ON prj.WbsDependency (PredecessorId, SuccessorId);
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_prj_WbsDependency_Type2')
    ALTER TABLE prj.WbsDependency ADD CONSTRAINT CK_prj_WbsDependency_Type2 CHECK (DependencyType IN (N'FS', N'SS', N'FF', N'SF') AND LagDays BETWEEN -365 AND 365);
GO

-- S5 agent domain: BIM (the digital twin agent is read-only; see DigitalTwinPilotService)
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_ai_Agent_Domain'
           AND definition NOT LIKE N'%BIM%')
BEGIN
    ALTER TABLE ai.Agent DROP CONSTRAINT CK_ai_Agent_Domain;
    ALTER TABLE ai.Agent ADD CONSTRAINT CK_ai_Agent_Domain CHECK (BusinessDomain IN (N'PROCUREMENT', N'MATERIAL', N'FINANCE', N'SUPPLIER', N'DATA',
        N'WORKFLOW', N'DOCUMENT', N'PROJECT', N'CONTRACT', N'TENDER', N'BIM', N'GENERAL'));
END
GO

-- V066: separate commercial structure (contract BOQ of the investor) from construction structure (construction BOQ / WBS) and link them.
-- est.Boq.BoqType gains CONSTRUCTION: the construction BOQ of a project; its lines can point to a WBS item (est.BoqItem.WbsItemId, existing column),
--   construction estimates (est.Estimate BUDGET / REVISED) are made on it and the budget can be taken from such an estimate (V064).
-- est.BoqMapping: a version of the link between commercial BOQ lines and construction BOQ lines / WBS items of a project
--   (DRAFT → PENDING_APPROVAL → APPROVED; an approved version supersedes the previous one; never edited once submitted).
-- est.BoqMappingLine: many-to-many lines – a commercial line → a construction line or a WBS item, by VALUE, RATIO (%) or QUANTITY.
-- Contract values, BOQs, estimates and budgets are never rewritten by a mapping. No existing data is changed.
-- Rollback: database/rollback/V066__boq_mapping.down.sql (refused while construction BOQs exist).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_est_Boq_BoqType'
           AND definition NOT LIKE N'%CONSTRUCTION%')
    ALTER TABLE est.Boq DROP CONSTRAINT CK_est_Boq_BoqType;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_est_Boq_BoqType')
    ALTER TABLE est.Boq ADD CONSTRAINT CK_est_Boq_BoqType CHECK (BoqType IN (N'TENDER', N'CONTRACT', N'BASELINE', N'VARIATION', N'CONSTRUCTION'));
GO

IF OBJECT_ID(N'est.BoqMapping', N'U') IS NULL
CREATE TABLE est.BoqMapping (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_est_BoqMapping PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_est_BoqMapping_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_est_BoqMapping_CompanyId FOREIGN KEY REFERENCES core.Company (Id),
    ProjectId bigint NOT NULL CONSTRAINT FK_est_BoqMapping_ProjectId FOREIGN KEY REFERENCES prj.Project (Id),
    VersionNo int NOT NULL,
    Status nvarchar(20) NOT NULL CONSTRAINT DF_est_BoqMapping_Status DEFAULT (N'DRAFT'),
    EffectiveDate date NULL,
    Reason nvarchar(1000) NULL,
    WorkflowInstanceId bigint NULL CONSTRAINT FK_est_BoqMapping_WorkflowInstanceId FOREIGN KEY REFERENCES wf.WorkflowInstance (Id),
    ApprovedAt datetime2(3) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_est_BoqMapping_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_est_BoqMapping_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_est_BoqMapping_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_est_BoqMapping_Status CHECK (Status IN (N'DRAFT', N'PENDING_APPROVAL', N'APPROVED', N'SUPERSEDED', N'CANCELLED')),
    CONSTRAINT CK_est_BoqMapping_Version CHECK (VersionNo >= 1),
    CONSTRAINT CK_est_BoqMapping_Approved CHECK ((Status IN (N'APPROVED', N'SUPERSEDED')) OR ApprovedAt IS NULL)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_est_BoqMapping_ProjectVersion' AND object_id = OBJECT_ID(N'est.BoqMapping'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_est_BoqMapping_ProjectVersion ON est.BoqMapping (ProjectId, VersionNo);
-- at most one version in force, and at most one being prepared (draft or waiting for approval) per project
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_est_BoqMapping_Approved' AND object_id = OBJECT_ID(N'est.BoqMapping'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_est_BoqMapping_Approved ON est.BoqMapping (ProjectId) WHERE Status = N'APPROVED';
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_est_BoqMapping_Open' AND object_id = OBJECT_ID(N'est.BoqMapping'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_est_BoqMapping_Open ON est.BoqMapping (ProjectId) WHERE Status IN (N'DRAFT', N'PENDING_APPROVAL');
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_BoqMapping_TenantId' AND object_id = OBJECT_ID(N'est.BoqMapping'))
    CREATE NONCLUSTERED INDEX IX_est_BoqMapping_TenantId ON est.BoqMapping (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_BoqMapping_CompanyId' AND object_id = OBJECT_ID(N'est.BoqMapping'))
    CREATE NONCLUSTERED INDEX IX_est_BoqMapping_CompanyId ON est.BoqMapping (CompanyId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_BoqMapping_WorkflowInstanceId' AND object_id = OBJECT_ID(N'est.BoqMapping'))
    CREATE NONCLUSTERED INDEX IX_est_BoqMapping_WorkflowInstanceId ON est.BoqMapping (WorkflowInstanceId) WHERE WorkflowInstanceId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_BoqMapping_CreatedBy' AND object_id = OBJECT_ID(N'est.BoqMapping'))
    CREATE NONCLUSTERED INDEX IX_est_BoqMapping_CreatedBy ON est.BoqMapping (CreatedBy) WHERE CreatedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_BoqMapping_UpdatedBy' AND object_id = OBJECT_ID(N'est.BoqMapping'))
    CREATE NONCLUSTERED INDEX IX_est_BoqMapping_UpdatedBy ON est.BoqMapping (UpdatedBy) WHERE UpdatedBy IS NOT NULL;
GO

IF OBJECT_ID(N'est.BoqMappingLine', N'U') IS NULL
CREATE TABLE est.BoqMappingLine (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_est_BoqMappingLine PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_est_BoqMappingLine_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    MappingId bigint NOT NULL CONSTRAINT FK_est_BoqMappingLine_MappingId FOREIGN KEY REFERENCES est.BoqMapping (Id),
    CommercialBoqItemId bigint NOT NULL CONSTRAINT FK_est_BoqMappingLine_CommercialBoqItemId FOREIGN KEY REFERENCES est.BoqItem (Id),
    ConstructionBoqItemId bigint NULL CONSTRAINT FK_est_BoqMappingLine_ConstructionBoqItemId FOREIGN KEY REFERENCES est.BoqItem (Id),
    WbsItemId bigint NULL CONSTRAINT FK_est_BoqMappingLine_WbsItemId FOREIGN KEY REFERENCES prj.WbsItem (Id),
    Method nvarchar(10) NOT NULL,
    Rate decimal(9,4) NULL,
    Value decimal(19,4) NULL,
    Quantity decimal(19,6) NULL,
    Note nvarchar(500) NULL,
    SortOrder int NOT NULL CONSTRAINT DF_est_BoqMappingLine_SortOrder DEFAULT (0),
    CONSTRAINT CK_est_BoqMappingLine_Target CHECK ((ConstructionBoqItemId IS NULL AND WbsItemId IS NOT NULL) OR (ConstructionBoqItemId IS NOT NULL AND WbsItemId IS NULL)),
    CONSTRAINT CK_est_BoqMappingLine_Method CHECK (
        (Method = N'RATIO' AND Rate > 0 AND Rate <= 100 AND Value IS NULL AND Quantity IS NULL)
        OR (Method = N'VALUE' AND Value > 0 AND Rate IS NULL AND Quantity IS NULL)
        OR (Method = N'QUANTITY' AND Quantity > 0 AND Rate IS NULL AND Value IS NULL))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_BoqMappingLine_MappingId' AND object_id = OBJECT_ID(N'est.BoqMappingLine'))
    CREATE NONCLUSTERED INDEX IX_est_BoqMappingLine_MappingId ON est.BoqMappingLine (MappingId)
        INCLUDE (CommercialBoqItemId, ConstructionBoqItemId, WbsItemId, Method, Rate, Value, Quantity);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_BoqMappingLine_TenantId' AND object_id = OBJECT_ID(N'est.BoqMappingLine'))
    CREATE NONCLUSTERED INDEX IX_est_BoqMappingLine_TenantId ON est.BoqMappingLine (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_BoqMappingLine_CommercialBoqItemId' AND object_id = OBJECT_ID(N'est.BoqMappingLine'))
    CREATE NONCLUSTERED INDEX IX_est_BoqMappingLine_CommercialBoqItemId ON est.BoqMappingLine (CommercialBoqItemId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_BoqMappingLine_ConstructionBoqItemId' AND object_id = OBJECT_ID(N'est.BoqMappingLine'))
    CREATE NONCLUSTERED INDEX IX_est_BoqMappingLine_ConstructionBoqItemId ON est.BoqMappingLine (ConstructionBoqItemId) WHERE ConstructionBoqItemId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_BoqMappingLine_WbsItemId' AND object_id = OBJECT_ID(N'est.BoqMappingLine'))
    CREATE NONCLUSTERED INDEX IX_est_BoqMappingLine_WbsItemId ON est.BoqMappingLine (WbsItemId) WHERE WbsItemId IS NOT NULL;
GO

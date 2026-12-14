-- =============================================================================
-- CONBASE – V012 strategic phase S3: Cashflow & Financing Intelligence (see docs/10-strategic-audit.md, §3.6)
-- The forecast itself is NOT stored: it is computed on request from the records that already exist (bank accounts and confirmed
-- transactions, payables / receivables, weekly payment plans, payment orders, contracts + payment terms, purchase orders, budgets and
-- the cost ledger, WBS schedule and progress). Every forecast line carries its data type and its source record. Only what has no
-- source elsewhere is stored here:
--   fin.CashflowItem               – expected cash in / out entered by a person (tax, overhead, financing, other income…), one-off or
--                                    recurring. Never created by AI.
--   fin.CashflowScenario           – a named what-if (e.g. "chủ đầu tư trả chậm 30 ngày").
--   fin.CashflowScenarioAdjustment – the declarative adjustments of a scenario; they are applied to a copy of the forecast and are never
--                                    written to any ledger.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'fin.CashflowItem', N'U') IS NULL
CREATE TABLE fin.CashflowItem (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_fin_CashflowItem PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_fin_CashflowItem_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_fin_CashflowItem_CompanyId REFERENCES core.Company(Id),
    ProjectId bigint NULL CONSTRAINT FK_fin_CashflowItem_ProjectId REFERENCES prj.Project(Id),
    Direction nvarchar(3) NOT NULL,
    Category nvarchar(20) NOT NULL,
    Description nvarchar(500) NOT NULL,
    Amount decimal(19,4) NOT NULL,
    StartDate date NOT NULL,
    Recurrence nvarchar(10) NOT NULL CONSTRAINT DF_fin_CashflowItem_Recurrence DEFAULT (N'NONE'),
    EndDate date NULL,
    Status nvarchar(10) NOT NULL CONSTRAINT DF_fin_CashflowItem_Status DEFAULT (N'ACTIVE'),
    StatusNote nvarchar(500) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_fin_CashflowItem_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NOT NULL CONSTRAINT FK_fin_CashflowItem_CreatedBy REFERENCES core.AppUser(Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_fin_CashflowItem_UpdatedBy REFERENCES core.AppUser(Id),
    IsDeleted bit NOT NULL CONSTRAINT DF_fin_CashflowItem_IsDeleted DEFAULT (0),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_fin_CashflowItem_Direction CHECK (Direction IN (N'IN', N'OUT')),
    CONSTRAINT CK_fin_CashflowItem_Category CHECK (Category IN (N'CUSTOMER', N'OTHER_INCOME', N'FINANCING_IN', N'LABOR', N'EQUIPMENT', N'SITE',
                                                                N'TAX', N'OVERHEAD', N'FINANCING_OUT', N'OTHER')),
    CONSTRAINT CK_fin_CashflowItem_DirCategory CHECK ((Direction = N'IN' AND Category IN (N'CUSTOMER', N'OTHER_INCOME', N'FINANCING_IN'))
                                                   OR (Direction = N'OUT' AND Category IN (N'LABOR', N'EQUIPMENT', N'SITE', N'TAX', N'OVERHEAD', N'FINANCING_OUT', N'OTHER'))),
    CONSTRAINT CK_fin_CashflowItem_Amount CHECK (Amount > 0),
    CONSTRAINT CK_fin_CashflowItem_Recurrence CHECK (Recurrence IN (N'NONE', N'MONTHLY', N'QUARTERLY')),
    CONSTRAINT CK_fin_CashflowItem_EndDate CHECK (Recurrence = N'NONE' AND EndDate IS NULL OR Recurrence <> N'NONE' AND EndDate IS NOT NULL AND EndDate >= StartDate),
    CONSTRAINT CK_fin_CashflowItem_Status CHECK (Status IN (N'ACTIVE', N'CANCELLED')),
    CONSTRAINT CK_fin_CashflowItem_Cancelled CHECK (Status = N'ACTIVE' OR StatusNote IS NOT NULL)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_CashflowItem_Company' AND object_id = OBJECT_ID(N'fin.CashflowItem'))
    CREATE NONCLUSTERED INDEX IX_fin_CashflowItem_Company ON fin.CashflowItem (TenantId, CompanyId, Status) INCLUDE (ProjectId, StartDate, EndDate)
    WHERE IsDeleted = 0;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_CashflowItem_ProjectId' AND object_id = OBJECT_ID(N'fin.CashflowItem'))
    CREATE NONCLUSTERED INDEX IX_fin_CashflowItem_ProjectId ON fin.CashflowItem (ProjectId) WHERE ProjectId IS NOT NULL;
GO

IF OBJECT_ID(N'fin.CashflowScenario', N'U') IS NULL
CREATE TABLE fin.CashflowScenario (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_fin_CashflowScenario PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_fin_CashflowScenario_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_fin_CashflowScenario_CompanyId REFERENCES core.Company(Id),
    ScenarioName nvarchar(150) NOT NULL,
    Description nvarchar(1000) NULL,
    Status nvarchar(10) NOT NULL CONSTRAINT DF_fin_CashflowScenario_Status DEFAULT (N'ACTIVE'),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_fin_CashflowScenario_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NOT NULL CONSTRAINT FK_fin_CashflowScenario_CreatedBy REFERENCES core.AppUser(Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_fin_CashflowScenario_UpdatedBy REFERENCES core.AppUser(Id),
    IsDeleted bit NOT NULL CONSTRAINT DF_fin_CashflowScenario_IsDeleted DEFAULT (0),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_fin_CashflowScenario_Status CHECK (Status IN (N'ACTIVE', N'ARCHIVED'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_fin_CashflowScenario_Name' AND object_id = OBJECT_ID(N'fin.CashflowScenario'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_fin_CashflowScenario_Name ON fin.CashflowScenario (CompanyId, ScenarioName) WHERE IsDeleted = 0;
GO

IF OBJECT_ID(N'fin.CashflowScenarioAdjustment', N'U') IS NULL
CREATE TABLE fin.CashflowScenarioAdjustment (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_fin_CashflowScenarioAdjustment PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_fin_CashflowScenarioAdjustment_TenantId REFERENCES core.Tenant(Id),
    ScenarioId bigint NOT NULL CONSTRAINT FK_fin_CashflowScenarioAdjustment_ScenarioId REFERENCES fin.CashflowScenario(Id),
    [LineNo] int NOT NULL,
    AdjustmentType nvarchar(30) NOT NULL,
    ProjectId bigint NULL CONSTRAINT FK_fin_CashflowScenarioAdjustment_ProjectId REFERENCES prj.Project(Id),
    Days int NULL,
    [Percent] decimal(9,4) NULL,
    Amount decimal(19,4) NULL,
    EffectiveDate date NULL,
    Note nvarchar(500) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_fin_CashflowScenarioAdjustment_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NOT NULL CONSTRAINT FK_fin_CashflowScenarioAdjustment_CreatedBy REFERENCES core.AppUser(Id),
    CONSTRAINT UQ_fin_CashflowScenarioAdjustment_Line UNIQUE (ScenarioId, [LineNo]),
    CONSTRAINT CK_fin_CashflowScenarioAdjustment_Type CHECK (AdjustmentType IN (N'CUSTOMER_DELAY', N'MATERIAL_PRICE', N'PROGRESS_DELAY',
                                                                                 N'SUBCONTRACTOR_EARLY', N'EXTRA_COST')),
    CONSTRAINT CK_fin_CashflowScenarioAdjustment_Values CHECK (
           (AdjustmentType IN (N'CUSTOMER_DELAY', N'PROGRESS_DELAY', N'SUBCONTRACTOR_EARLY') AND Days BETWEEN 1 AND 365)
        OR (AdjustmentType = N'MATERIAL_PRICE' AND [Percent] BETWEEN -50 AND 200 AND [Percent] <> 0)
        OR (AdjustmentType = N'EXTRA_COST' AND Amount > 0 AND EffectiveDate IS NOT NULL))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_CashflowScenarioAdjustment_ProjectId' AND object_id = OBJECT_ID(N'fin.CashflowScenarioAdjustment'))
    CREATE NONCLUSTERED INDEX IX_fin_CashflowScenarioAdjustment_ProjectId ON fin.CashflowScenarioAdjustment (ProjectId) WHERE ProjectId IS NOT NULL;
GO

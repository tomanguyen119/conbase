-- =============================================================================
-- CONBASE – V013 strategic phase S4: Tender Intelligence (see docs/10-strategic-audit.md, §3.3)
--   tnd.DocumentAnalysis    – one reading of one tender document version (PDF / Word / Excel / text): source, pages, model, counts.
--   tnd.DocumentPage        – the text of each page / section / sheet exactly as extracted: the evidence base for citations.
--   tnd.Requirement         – requirements of the invitation to bid with a VERBATIM quote + page; AI_EXTRACTED → USER_CONFIRMED / REJECTED.
--                             Confirmed requirements form the compliance checklist (MET / PARTIAL / NOT_MET …).
--   tnd.BidCriterion        – the company's Bid/No-Bid criteria and weights (configurable, active weights sum to 100).
--   tnd.BidEvaluation       – one Bid/No-Bid assessment of a package: scores given by people, the computed recommendation with
--   tnd.BidEvaluationScore    its reasons, and the decision recorded by an authorised person (the system never decides).
--   tnd.PricingScenario     – bid price structure (competitive / target / safe / risk) with cost components, percentages and
--   tnd.PricingScenarioLine   computed cost, price, margin; a scenario never sets the bid price – that still goes through price approval.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- ------------------------------------------------------------------ document analysis + page text
IF OBJECT_ID(N'tnd.DocumentAnalysis', N'U') IS NULL
CREATE TABLE tnd.DocumentAnalysis (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_tnd_DocumentAnalysis PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_tnd_DocumentAnalysis_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_tnd_DocumentAnalysis_CompanyId REFERENCES core.Company(Id),
    TenderPackageId bigint NOT NULL CONSTRAINT FK_tnd_DocumentAnalysis_TenderPackageId REFERENCES tnd.TenderPackage(Id),
    DocumentId bigint NOT NULL CONSTRAINT FK_tnd_DocumentAnalysis_DocumentId REFERENCES doc.Document(Id),
    DocumentVersionId bigint NOT NULL CONSTRAINT FK_tnd_DocumentAnalysis_DocumentVersionId REFERENCES doc.DocumentVersion(Id),
    VersionNo int NOT NULL,
    FileName nvarchar(255) NOT NULL,
    TextSource nvarchar(20) NOT NULL,
    PageCount int NOT NULL CONSTRAINT DF_tnd_DocumentAnalysis_PageCount DEFAULT (0),
    CharCount int NOT NULL CONSTRAINT DF_tnd_DocumentAnalysis_CharCount DEFAULT (0),
    Status nvarchar(20) NOT NULL,
    Model nvarchar(100) NULL,
    TokensIn int NOT NULL CONSTRAINT DF_tnd_DocumentAnalysis_TokensIn DEFAULT (0),
    TokensOut int NOT NULL CONSTRAINT DF_tnd_DocumentAnalysis_TokensOut DEFAULT (0),
    ProposedCount int NOT NULL CONSTRAINT DF_tnd_DocumentAnalysis_ProposedCount DEFAULT (0),
    KeptCount int NOT NULL CONSTRAINT DF_tnd_DocumentAnalysis_KeptCount DEFAULT (0),
    DiscardedCount int NOT NULL CONSTRAINT DF_tnd_DocumentAnalysis_DiscardedCount DEFAULT (0),
    Message nvarchar(1000) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_tnd_DocumentAnalysis_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NOT NULL CONSTRAINT FK_tnd_DocumentAnalysis_CreatedBy REFERENCES core.AppUser(Id),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_tnd_DocumentAnalysis_TextSource CHECK (TextSource IN (N'PDF_TEXT', N'DOCX', N'XLSX', N'TEXT', N'NONE')),
    CONSTRAINT CK_tnd_DocumentAnalysis_Status CHECK (Status IN (N'ANALYZED', N'TEXT_ONLY', N'NO_TEXT', N'FAILED')),
    CONSTRAINT CK_tnd_DocumentAnalysis_Counts CHECK (ProposedCount >= 0 AND KeptCount >= 0 AND DiscardedCount >= 0 AND KeptCount + DiscardedCount <= ProposedCount)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_tnd_DocumentAnalysis_TenderPackageId' AND object_id = OBJECT_ID(N'tnd.DocumentAnalysis'))
    CREATE NONCLUSTERED INDEX IX_tnd_DocumentAnalysis_TenderPackageId ON tnd.DocumentAnalysis (TenderPackageId, CreatedAt DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_tnd_DocumentAnalysis_DocumentId' AND object_id = OBJECT_ID(N'tnd.DocumentAnalysis'))
    CREATE NONCLUSTERED INDEX IX_tnd_DocumentAnalysis_DocumentId ON tnd.DocumentAnalysis (DocumentId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_tnd_DocumentAnalysis_DocumentVersionId' AND object_id = OBJECT_ID(N'tnd.DocumentAnalysis'))
    CREATE NONCLUSTERED INDEX IX_tnd_DocumentAnalysis_DocumentVersionId ON tnd.DocumentAnalysis (DocumentVersionId);
GO

IF OBJECT_ID(N'tnd.DocumentPage', N'U') IS NULL
CREATE TABLE tnd.DocumentPage (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_tnd_DocumentPage PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_tnd_DocumentPage_TenantId REFERENCES core.Tenant(Id),
    AnalysisId bigint NOT NULL CONSTRAINT FK_tnd_DocumentPage_AnalysisId REFERENCES tnd.DocumentAnalysis(Id),
    PageNo int NOT NULL,
    Content nvarchar(max) NOT NULL,
    CONSTRAINT CK_tnd_DocumentPage_PageNo CHECK (PageNo >= 1)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_tnd_DocumentPage_Page' AND object_id = OBJECT_ID(N'tnd.DocumentPage'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_tnd_DocumentPage_Page ON tnd.DocumentPage (AnalysisId, PageNo);
GO

-- ------------------------------------------------------------------ requirements (checklist)
IF OBJECT_ID(N'tnd.Requirement', N'U') IS NULL
CREATE TABLE tnd.Requirement (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_tnd_Requirement PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_tnd_Requirement_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_tnd_Requirement_CompanyId REFERENCES core.Company(Id),
    TenderPackageId bigint NOT NULL CONSTRAINT FK_tnd_Requirement_TenderPackageId REFERENCES tnd.TenderPackage(Id),
    AnalysisId bigint NULL CONSTRAINT FK_tnd_Requirement_AnalysisId REFERENCES tnd.DocumentAnalysis(Id),
    PageNo int NULL,
    Category nvarchar(30) NOT NULL,
    Title nvarchar(255) NOT NULL,
    Quote nvarchar(4000) NULL,
    Summary nvarchar(2000) NULL,
    Value decimal(19,4) NULL,
    Unit nvarchar(20) NULL,
    Confidence decimal(5,4) NULL,
    IsMandatory bit NOT NULL CONSTRAINT DF_tnd_Requirement_IsMandatory DEFAULT (0),
    Source nvarchar(10) NOT NULL,
    Status nvarchar(20) NOT NULL,
    CheckNote nvarchar(500) NULL,
    ReviewNote nvarchar(1000) NULL,
    ReviewedBy bigint NULL CONSTRAINT FK_tnd_Requirement_ReviewedBy REFERENCES core.AppUser(Id),
    ReviewedAt datetime2(3) NULL,
    Compliance nvarchar(20) NOT NULL CONSTRAINT DF_tnd_Requirement_Compliance DEFAULT (N'UNASSESSED'),
    ComplianceNote nvarchar(1000) NULL,
    ResponsibleUserId bigint NULL CONSTRAINT FK_tnd_Requirement_ResponsibleUserId REFERENCES core.AppUser(Id),
    DueDate date NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_tnd_Requirement_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NOT NULL CONSTRAINT FK_tnd_Requirement_CreatedBy REFERENCES core.AppUser(Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL,
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_tnd_Requirement_Category CHECK (Category IN (N'PACKAGE_INFO', N'INVESTOR', N'LOCATION', N'SCOPE', N'DURATION', N'QUALIFICATION',
        N'TECHNICAL', N'PERSONNEL', N'EQUIPMENT', N'BID_SECURITY', N'PERFORMANCE_BOND', N'PAYMENT', N'WARRANTY', N'PENALTY', N'ACCEPTANCE',
        N'EVALUATION', N'SUBMISSION', N'OTHER')),
    CONSTRAINT CK_tnd_Requirement_Unit CHECK (Unit IS NULL OR Unit IN (N'PERCENT', N'DAYS', N'MONTHS', N'YEARS', N'AMOUNT', N'COUNT')),
    CONSTRAINT CK_tnd_Requirement_Value CHECK ((Value IS NULL AND Unit IS NULL) OR (Value IS NOT NULL AND Unit IS NOT NULL AND Value >= 0)),
    CONSTRAINT CK_tnd_Requirement_Confidence CHECK (Confidence IS NULL OR Confidence BETWEEN 0 AND 1),
    CONSTRAINT CK_tnd_Requirement_Source CHECK (Source IN (N'AI', N'USER')),
    CONSTRAINT CK_tnd_Requirement_Status CHECK (Status IN (N'AI_EXTRACTED', N'USER_CONFIRMED', N'REJECTED')),
    -- an AI requirement always carries its evidence
    CONSTRAINT CK_tnd_Requirement_Evidence CHECK (Source = N'USER' OR (AnalysisId IS NOT NULL AND PageNo IS NOT NULL AND Quote IS NOT NULL)),
    CONSTRAINT CK_tnd_Requirement_Compliance CHECK (Compliance IN (N'UNASSESSED', N'MET', N'PARTIAL', N'NOT_MET', N'NOT_APPLICABLE'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_tnd_Requirement_TenderPackageId' AND object_id = OBJECT_ID(N'tnd.Requirement'))
    CREATE NONCLUSTERED INDEX IX_tnd_Requirement_TenderPackageId ON tnd.Requirement (TenderPackageId, Status, Category);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_tnd_Requirement_AnalysisId' AND object_id = OBJECT_ID(N'tnd.Requirement'))
    CREATE NONCLUSTERED INDEX IX_tnd_Requirement_AnalysisId ON tnd.Requirement (AnalysisId) WHERE AnalysisId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_tnd_Requirement_ReviewedBy' AND object_id = OBJECT_ID(N'tnd.Requirement'))
    CREATE NONCLUSTERED INDEX IX_tnd_Requirement_ReviewedBy ON tnd.Requirement (ReviewedBy) WHERE ReviewedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_tnd_Requirement_ResponsibleUserId' AND object_id = OBJECT_ID(N'tnd.Requirement'))
    CREATE NONCLUSTERED INDEX IX_tnd_Requirement_ResponsibleUserId ON tnd.Requirement (ResponsibleUserId) WHERE ResponsibleUserId IS NOT NULL;
GO

-- ------------------------------------------------------------------ Bid / No-Bid
IF OBJECT_ID(N'tnd.BidCriterion', N'U') IS NULL
CREATE TABLE tnd.BidCriterion (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_tnd_BidCriterion PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_tnd_BidCriterion_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_tnd_BidCriterion_CompanyId REFERENCES core.Company(Id),
    Code nvarchar(40) NOT NULL,
    Name nvarchar(255) NOT NULL,
    Guidance nvarchar(1000) NULL,
    Weight decimal(9,4) NOT NULL,
    IsKnockout bit NOT NULL CONSTRAINT DF_tnd_BidCriterion_IsKnockout DEFAULT (0),
    SortOrder int NOT NULL CONSTRAINT DF_tnd_BidCriterion_SortOrder DEFAULT (0),
    IsActive bit NOT NULL CONSTRAINT DF_tnd_BidCriterion_IsActive DEFAULT (1),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_tnd_BidCriterion_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NOT NULL CONSTRAINT FK_tnd_BidCriterion_CreatedBy REFERENCES core.AppUser(Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL,
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_tnd_BidCriterion_Weight CHECK (Weight >= 0 AND Weight <= 100)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_tnd_BidCriterion_Code' AND object_id = OBJECT_ID(N'tnd.BidCriterion'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_tnd_BidCriterion_Code ON tnd.BidCriterion (CompanyId, Code);
GO

IF OBJECT_ID(N'tnd.BidEvaluation', N'U') IS NULL
CREATE TABLE tnd.BidEvaluation (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_tnd_BidEvaluation PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_tnd_BidEvaluation_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_tnd_BidEvaluation_CompanyId REFERENCES core.Company(Id),
    TenderPackageId bigint NOT NULL CONSTRAINT FK_tnd_BidEvaluation_TenderPackageId REFERENCES tnd.TenderPackage(Id),
    EvaluationNo int NOT NULL,
    Status nvarchar(20) NOT NULL,
    Score decimal(9,4) NULL,
    AssessedWeightPct decimal(9,4) NOT NULL CONSTRAINT DF_tnd_BidEvaluation_AssessedWeightPct DEFAULT (0),
    Recommendation nvarchar(30) NULL,
    Rationale nvarchar(max) NULL,
    Conditions nvarchar(2000) NULL,
    Decision nvarchar(10) NULL,
    DecisionNote nvarchar(1000) NULL,
    DecidedBy bigint NULL CONSTRAINT FK_tnd_BidEvaluation_DecidedBy REFERENCES core.AppUser(Id),
    DecidedAt datetime2(3) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_tnd_BidEvaluation_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NOT NULL CONSTRAINT FK_tnd_BidEvaluation_CreatedBy REFERENCES core.AppUser(Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL,
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_tnd_BidEvaluation_Status CHECK (Status IN (N'DRAFT', N'DECIDED', N'SUPERSEDED')),
    CONSTRAINT CK_tnd_BidEvaluation_Recommendation CHECK (Recommendation IS NULL OR Recommendation IN (N'BID', N'CONDITIONAL_BID', N'NO_BID', N'INSUFFICIENT_DATA')),
    CONSTRAINT CK_tnd_BidEvaluation_Decision CHECK (Decision IS NULL OR Decision IN (N'BID', N'NO_BID')),
    CONSTRAINT CK_tnd_BidEvaluation_Decided CHECK ((Status = N'DECIDED' AND Decision IS NOT NULL AND DecidedBy IS NOT NULL AND DecidedAt IS NOT NULL)
        OR (Status = N'DRAFT' AND Decision IS NULL) OR Status = N'SUPERSEDED')
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_tnd_BidEvaluation_No' AND object_id = OBJECT_ID(N'tnd.BidEvaluation'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_tnd_BidEvaluation_No ON tnd.BidEvaluation (TenderPackageId, EvaluationNo);
-- at most one open (draft) assessment per package
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_tnd_BidEvaluation_Draft' AND object_id = OBJECT_ID(N'tnd.BidEvaluation'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_tnd_BidEvaluation_Draft ON tnd.BidEvaluation (TenderPackageId) WHERE Status = N'DRAFT';
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_tnd_BidEvaluation_DecidedBy' AND object_id = OBJECT_ID(N'tnd.BidEvaluation'))
    CREATE NONCLUSTERED INDEX IX_tnd_BidEvaluation_DecidedBy ON tnd.BidEvaluation (DecidedBy) WHERE DecidedBy IS NOT NULL;
GO

IF OBJECT_ID(N'tnd.BidEvaluationScore', N'U') IS NULL
CREATE TABLE tnd.BidEvaluationScore (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_tnd_BidEvaluationScore PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_tnd_BidEvaluationScore_TenantId REFERENCES core.Tenant(Id),
    EvaluationId bigint NOT NULL CONSTRAINT FK_tnd_BidEvaluationScore_EvaluationId REFERENCES tnd.BidEvaluation(Id),
    CriterionId bigint NOT NULL CONSTRAINT FK_tnd_BidEvaluationScore_CriterionId REFERENCES tnd.BidCriterion(Id),
    -- the criterion as it was when the assessment was made (weights may change later)
    CriterionCode nvarchar(40) NOT NULL,
    CriterionName nvarchar(255) NOT NULL,
    Weight decimal(9,4) NOT NULL,
    IsKnockout bit NOT NULL,
    SortOrder int NOT NULL,
    Score tinyint NULL,
    SuggestedScore tinyint NULL,
    Facts nvarchar(2000) NULL,
    Note nvarchar(1000) NULL,
    CONSTRAINT CK_tnd_BidEvaluationScore_Score CHECK (Score IS NULL OR Score <= 5),
    CONSTRAINT CK_tnd_BidEvaluationScore_Suggested CHECK (SuggestedScore IS NULL OR SuggestedScore <= 5)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_tnd_BidEvaluationScore_Criterion' AND object_id = OBJECT_ID(N'tnd.BidEvaluationScore'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_tnd_BidEvaluationScore_Criterion ON tnd.BidEvaluationScore (EvaluationId, CriterionId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_tnd_BidEvaluationScore_CriterionId' AND object_id = OBJECT_ID(N'tnd.BidEvaluationScore'))
    CREATE NONCLUSTERED INDEX IX_tnd_BidEvaluationScore_CriterionId ON tnd.BidEvaluationScore (CriterionId);
GO

-- ------------------------------------------------------------------ pricing scenarios
IF OBJECT_ID(N'tnd.PricingScenario', N'U') IS NULL
CREATE TABLE tnd.PricingScenario (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_tnd_PricingScenario PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_tnd_PricingScenario_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_tnd_PricingScenario_CompanyId REFERENCES core.Company(Id),
    TenderPackageId bigint NOT NULL CONSTRAINT FK_tnd_PricingScenario_TenderPackageId REFERENCES tnd.TenderPackage(Id),
    ScenarioName nvarchar(150) NOT NULL,
    ScenarioType nvarchar(20) NOT NULL,
    EstimateId bigint NULL CONSTRAINT FK_tnd_PricingScenario_EstimateId REFERENCES est.Estimate(Id),
    CompanyOverheadPct decimal(9,4) NOT NULL CONSTRAINT DF_tnd_PricingScenario_CompanyOverheadPct DEFAULT (0),
    ContingencyPct decimal(9,4) NOT NULL CONSTRAINT DF_tnd_PricingScenario_ContingencyPct DEFAULT (0),
    InsurancePct decimal(9,4) NOT NULL CONSTRAINT DF_tnd_PricingScenario_InsurancePct DEFAULT (0),
    ProfitPct decimal(9,4) NOT NULL CONSTRAINT DF_tnd_PricingScenario_ProfitPct DEFAULT (0),
    VatPct decimal(9,4) NOT NULL CONSTRAINT DF_tnd_PricingScenario_VatPct DEFAULT (0),
    CostBase decimal(19,4) NOT NULL CONSTRAINT DF_tnd_PricingScenario_CostBase DEFAULT (0),
    TotalCost decimal(19,4) NOT NULL CONSTRAINT DF_tnd_PricingScenario_TotalCost DEFAULT (0),
    ProfitAmount decimal(19,4) NOT NULL CONSTRAINT DF_tnd_PricingScenario_ProfitAmount DEFAULT (0),
    PriceExclVat decimal(19,4) NOT NULL CONSTRAINT DF_tnd_PricingScenario_PriceExclVat DEFAULT (0),
    VatAmount decimal(19,4) NOT NULL CONSTRAINT DF_tnd_PricingScenario_VatAmount DEFAULT (0),
    BidPrice decimal(19,4) NOT NULL CONSTRAINT DF_tnd_PricingScenario_BidPrice DEFAULT (0),
    Note nvarchar(1000) NULL,
    Status nvarchar(20) NOT NULL CONSTRAINT DF_tnd_PricingScenario_Status DEFAULT (N'ACTIVE'),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_tnd_PricingScenario_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NOT NULL CONSTRAINT FK_tnd_PricingScenario_CreatedBy REFERENCES core.AppUser(Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL,
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_tnd_PricingScenario_Type CHECK (ScenarioType IN (N'COMPETITIVE', N'TARGET', N'SAFE', N'RISK')),
    CONSTRAINT CK_tnd_PricingScenario_Status CHECK (Status IN (N'ACTIVE', N'ARCHIVED')),
    CONSTRAINT CK_tnd_PricingScenario_Pct CHECK (CompanyOverheadPct BETWEEN 0 AND 100 AND ContingencyPct BETWEEN 0 AND 100 AND InsurancePct BETWEEN 0 AND 100
        AND ProfitPct BETWEEN -50 AND 100 AND VatPct BETWEEN 0 AND 100),
    CONSTRAINT CK_tnd_PricingScenario_Amounts CHECK (CostBase >= 0 AND TotalCost >= 0 AND BidPrice >= 0)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_tnd_PricingScenario_Name' AND object_id = OBJECT_ID(N'tnd.PricingScenario'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_tnd_PricingScenario_Name ON tnd.PricingScenario (TenderPackageId, ScenarioName);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_tnd_PricingScenario_EstimateId' AND object_id = OBJECT_ID(N'tnd.PricingScenario'))
    CREATE NONCLUSTERED INDEX IX_tnd_PricingScenario_EstimateId ON tnd.PricingScenario (EstimateId) WHERE EstimateId IS NOT NULL;
GO

IF OBJECT_ID(N'tnd.PricingScenarioLine', N'U') IS NULL
CREATE TABLE tnd.PricingScenarioLine (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_tnd_PricingScenarioLine PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_tnd_PricingScenarioLine_TenantId REFERENCES core.Tenant(Id),
    ScenarioId bigint NOT NULL CONSTRAINT FK_tnd_PricingScenarioLine_ScenarioId REFERENCES tnd.PricingScenario(Id),
    Component nvarchar(20) NOT NULL,
    Amount decimal(19,4) NOT NULL,
    Basis nvarchar(20) NOT NULL,
    Note nvarchar(500) NULL,
    CONSTRAINT CK_tnd_PricingScenarioLine_Component CHECK (Component IN (N'MATERIAL', N'LABOR', N'EQUIPMENT', N'SUBCONTRACT', N'TRANSPORT', N'SITE_OVERHEAD', N'OTHER')),
    CONSTRAINT CK_tnd_PricingScenarioLine_Amount CHECK (Amount >= 0),
    CONSTRAINT CK_tnd_PricingScenarioLine_Basis CHECK (Basis IN (N'ESTIMATE', N'BOQ', N'MANUAL'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_tnd_PricingScenarioLine_Component' AND object_id = OBJECT_ID(N'tnd.PricingScenarioLine'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_tnd_PricingScenarioLine_Component ON tnd.PricingScenarioLine (ScenarioId, Component);
GO

-- S4 agent domain: TENDER (the tender agent is read-only; see TenderPilotService)
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_ai_Agent_Domain'
           AND definition NOT LIKE N'%TENDER%')
BEGIN
    ALTER TABLE ai.Agent DROP CONSTRAINT CK_ai_Agent_Domain;
    ALTER TABLE ai.Agent ADD CONSTRAINT CK_ai_Agent_Domain CHECK (BusinessDomain IN (N'PROCUREMENT', N'MATERIAL', N'FINANCE', N'SUPPLIER', N'DATA',
        N'WORKFLOW', N'DOCUMENT', N'PROJECT', N'CONTRACT', N'TENDER', N'GENERAL'));
END
GO

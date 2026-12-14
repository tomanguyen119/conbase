-- =============================================================================
-- CONBASE – V011 strategic phase S2: Contract & Claim Intelligence (see docs/10-strategic-audit.md, §3.3–3.4)
--   ctr.ContractAnalysis – one reading of one contract document version: text source, pages, model, counts.
--   ctr.ContractPage     – the text of each page (or section for Word/text files) exactly as extracted: the evidence base.
--   ctr.Clause           – clauses with a VERBATIM quote and page; AI_EXTRACTED → USER_CONFIRMED / REJECTED. Only confirmed
--                          clauses feed business data (obligations, notice deadlines, claim evidence).
--   ctr.Obligation       – what each party must do and by when (from a confirmed clause or entered by a person).
--   prj.Milestone        – existing table linked to the contract / clause it comes from.
--   ctr.ContractEvent    – events that may ground a claim (employer delay, design change, suspension…) with the notice deadline.
--   ctr.Claim            – contractual claims (time / cost). AI may only prepare a DRAFT; approval runs through the workflow and
--                          sending it to the counterparty is always recorded by an authorised person.
--   ctr.ClaimEvidence    – the evidence a claim relies on (confirmed clauses, events, documents, field issues).
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- ------------------------------------------------------------------ analysis + page text
IF OBJECT_ID(N'ctr.ContractAnalysis', N'U') IS NULL
CREATE TABLE ctr.ContractAnalysis (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ctr_ContractAnalysis PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_ctr_ContractAnalysis_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_ctr_ContractAnalysis_CompanyId REFERENCES core.Company(Id),
    ContractId bigint NOT NULL CONSTRAINT FK_ctr_ContractAnalysis_ContractId REFERENCES ctr.Contract(Id),
    DocumentId bigint NOT NULL CONSTRAINT FK_ctr_ContractAnalysis_DocumentId REFERENCES doc.Document(Id),
    DocumentVersionId bigint NOT NULL CONSTRAINT FK_ctr_ContractAnalysis_DocumentVersionId REFERENCES doc.DocumentVersion(Id),
    VersionNo int NOT NULL,
    FileName nvarchar(255) NOT NULL,
    TextSource nvarchar(20) NOT NULL,
    PageCount int NOT NULL CONSTRAINT DF_ctr_ContractAnalysis_PageCount DEFAULT (0),
    CharCount int NOT NULL CONSTRAINT DF_ctr_ContractAnalysis_CharCount DEFAULT (0),
    Status nvarchar(20) NOT NULL,
    Model nvarchar(100) NULL,
    TokensIn int NOT NULL CONSTRAINT DF_ctr_ContractAnalysis_TokensIn DEFAULT (0),
    TokensOut int NOT NULL CONSTRAINT DF_ctr_ContractAnalysis_TokensOut DEFAULT (0),
    ProposedCount int NOT NULL CONSTRAINT DF_ctr_ContractAnalysis_ProposedCount DEFAULT (0),
    KeptCount int NOT NULL CONSTRAINT DF_ctr_ContractAnalysis_KeptCount DEFAULT (0),
    DiscardedCount int NOT NULL CONSTRAINT DF_ctr_ContractAnalysis_DiscardedCount DEFAULT (0),
    Message nvarchar(1000) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_ctr_ContractAnalysis_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NOT NULL CONSTRAINT FK_ctr_ContractAnalysis_CreatedBy REFERENCES core.AppUser(Id),
    FinishedAt datetime2(3) NULL,
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_ctr_ContractAnalysis_TextSource CHECK (TextSource IN (N'PDF_TEXT', N'DOCX', N'TEXT', N'NONE')),
    -- NO_TEXT: scanned PDF without a text layer (OCR is not done silently); TEXT_ONLY: text kept, AI not available / not asked
    CONSTRAINT CK_ctr_ContractAnalysis_Status CHECK (Status IN (N'ANALYZED', N'TEXT_ONLY', N'NO_TEXT', N'FAILED')),
    CONSTRAINT CK_ctr_ContractAnalysis_Counts CHECK (ProposedCount >= 0 AND KeptCount >= 0 AND DiscardedCount >= 0 AND KeptCount + DiscardedCount <= ProposedCount)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_ContractAnalysis_ContractId' AND object_id = OBJECT_ID(N'ctr.ContractAnalysis'))
    CREATE NONCLUSTERED INDEX IX_ctr_ContractAnalysis_ContractId ON ctr.ContractAnalysis (ContractId, CreatedAt DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_ContractAnalysis_DocumentId' AND object_id = OBJECT_ID(N'ctr.ContractAnalysis'))
    CREATE NONCLUSTERED INDEX IX_ctr_ContractAnalysis_DocumentId ON ctr.ContractAnalysis (DocumentId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_ContractAnalysis_DocumentVersionId' AND object_id = OBJECT_ID(N'ctr.ContractAnalysis'))
    CREATE NONCLUSTERED INDEX IX_ctr_ContractAnalysis_DocumentVersionId ON ctr.ContractAnalysis (DocumentVersionId);
GO

IF OBJECT_ID(N'ctr.ContractPage', N'U') IS NULL
CREATE TABLE ctr.ContractPage (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ctr_ContractPage PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_ctr_ContractPage_TenantId REFERENCES core.Tenant(Id),
    AnalysisId bigint NOT NULL CONSTRAINT FK_ctr_ContractPage_AnalysisId REFERENCES ctr.ContractAnalysis(Id),
    PageNo int NOT NULL,
    Content nvarchar(max) NOT NULL,
    CONSTRAINT CK_ctr_ContractPage_PageNo CHECK (PageNo >= 1)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_ctr_ContractPage_Page' AND object_id = OBJECT_ID(N'ctr.ContractPage'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_ctr_ContractPage_Page ON ctr.ContractPage (AnalysisId, PageNo);
GO

-- ------------------------------------------------------------------ clauses
IF OBJECT_ID(N'ctr.Clause', N'U') IS NULL
CREATE TABLE ctr.Clause (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ctr_Clause PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_ctr_Clause_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_ctr_Clause_CompanyId REFERENCES core.Company(Id),
    ContractId bigint NOT NULL CONSTRAINT FK_ctr_Clause_ContractId REFERENCES ctr.Contract(Id),
    AnalysisId bigint NULL CONSTRAINT FK_ctr_Clause_AnalysisId REFERENCES ctr.ContractAnalysis(Id),
    PageNo int NULL,
    ClauseRef nvarchar(50) NULL,
    ClauseType nvarchar(30) NOT NULL,
    Title nvarchar(255) NOT NULL,
    Quote nvarchar(4000) NULL,
    Summary nvarchar(2000) NULL,
    ValueNumber decimal(19,4) NULL,
    ValueUnit nvarchar(10) NULL,
    Confidence decimal(5,4) NULL,
    Source nvarchar(10) NOT NULL,
    Status nvarchar(20) NOT NULL,
    CheckNote nvarchar(500) NULL,
    ReviewNote nvarchar(1000) NULL,
    ReviewedBy bigint NULL CONSTRAINT FK_ctr_Clause_ReviewedBy REFERENCES core.AppUser(Id),
    ReviewedAt datetime2(3) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_ctr_Clause_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NOT NULL CONSTRAINT FK_ctr_Clause_CreatedBy REFERENCES core.AppUser(Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_ctr_Clause_UpdatedBy REFERENCES core.AppUser(Id),
    IsDeleted bit NOT NULL CONSTRAINT DF_ctr_Clause_IsDeleted DEFAULT (0),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_ctr_Clause_Type CHECK (ClauseType IN (N'PAYMENT_TERM', N'ADVANCE', N'RETENTION', N'WARRANTY', N'DELAY_PENALTY', N'NOTICE_PERIOD',
        N'COMPLETION_TIME', N'PERFORMANCE_BOND', N'INSURANCE', N'VARIATION', N'PRICE_ADJUSTMENT', N'TERMINATION', N'DISPUTE', N'OTHER')),
    CONSTRAINT CK_ctr_Clause_Unit CHECK (ValueUnit IN (N'PERCENT', N'DAYS', N'MONTHS', N'AMOUNT')),
    CONSTRAINT CK_ctr_Clause_ValuePair CHECK ((ValueNumber IS NULL AND ValueUnit IS NULL) OR (ValueNumber IS NOT NULL AND ValueUnit IS NOT NULL AND ValueNumber >= 0)),
    CONSTRAINT CK_ctr_Clause_Confidence CHECK (Confidence IS NULL OR Confidence BETWEEN 0 AND 1),
    CONSTRAINT CK_ctr_Clause_Source CHECK (Source IN (N'AI', N'MANUAL')),
    CONSTRAINT CK_ctr_Clause_Status CHECK (Status IN (N'AI_EXTRACTED', N'USER_CONFIRMED', N'REJECTED')),
    -- an AI clause is nothing without its verbatim citation and the reading it came from
    CONSTRAINT CK_ctr_Clause_AiCites CHECK (Source <> N'AI' OR (Quote IS NOT NULL AND PageNo IS NOT NULL AND AnalysisId IS NOT NULL)),
    -- a person confirmed it (AI never confirms), a manual clause is confirmed by the person who entered it
    CONSTRAINT CK_ctr_Clause_Confirmed CHECK (Status <> N'USER_CONFIRMED' OR (ReviewedBy IS NOT NULL AND ReviewedAt IS NOT NULL)),
    CONSTRAINT CK_ctr_Clause_Rejected CHECK (Status <> N'REJECTED' OR ReviewNote IS NOT NULL)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_Clause_ContractId' AND object_id = OBJECT_ID(N'ctr.Clause'))
    CREATE NONCLUSTERED INDEX IX_ctr_Clause_ContractId ON ctr.Clause (ContractId, Status) INCLUDE (ClauseType, ValueNumber, ValueUnit) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_Clause_AnalysisId' AND object_id = OBJECT_ID(N'ctr.Clause'))
    CREATE NONCLUSTERED INDEX IX_ctr_Clause_AnalysisId ON ctr.Clause (AnalysisId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_Clause_ReviewedBy' AND object_id = OBJECT_ID(N'ctr.Clause'))
    CREATE NONCLUSTERED INDEX IX_ctr_Clause_ReviewedBy ON ctr.Clause (ReviewedBy);
GO

-- ------------------------------------------------------------------ obligations
IF OBJECT_ID(N'ctr.Obligation', N'U') IS NULL
CREATE TABLE ctr.Obligation (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ctr_Obligation PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_ctr_Obligation_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_ctr_Obligation_CompanyId REFERENCES core.Company(Id),
    ContractId bigint NOT NULL CONSTRAINT FK_ctr_Obligation_ContractId REFERENCES ctr.Contract(Id),
    ProjectId bigint NOT NULL CONSTRAINT FK_ctr_Obligation_ProjectId REFERENCES prj.Project(Id),
    ClauseId bigint NULL CONSTRAINT FK_ctr_Obligation_ClauseId REFERENCES ctr.Clause(Id),
    Title nvarchar(255) NOT NULL,
    Description nvarchar(2000) NULL,
    Party nvarchar(20) NOT NULL,
    DueDate date NULL,
    ResponsibleUserId bigint NULL CONSTRAINT FK_ctr_Obligation_ResponsibleUserId REFERENCES core.AppUser(Id),
    Status nvarchar(10) NOT NULL CONSTRAINT DF_ctr_Obligation_Status DEFAULT (N'OPEN'),
    StatusNote nvarchar(1000) NULL,
    CompletedAt datetime2(3) NULL,
    CompletedBy bigint NULL CONSTRAINT FK_ctr_Obligation_CompletedBy REFERENCES core.AppUser(Id),
    LastRemindedOn date NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_ctr_Obligation_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NOT NULL CONSTRAINT FK_ctr_Obligation_CreatedBy REFERENCES core.AppUser(Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_ctr_Obligation_UpdatedBy REFERENCES core.AppUser(Id),
    IsDeleted bit NOT NULL CONSTRAINT DF_ctr_Obligation_IsDeleted DEFAULT (0),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_ctr_Obligation_Party CHECK (Party IN (N'OURS', N'COUNTERPARTY')),
    CONSTRAINT CK_ctr_Obligation_Status CHECK (Status IN (N'OPEN', N'DONE', N'WAIVED')),
    CONSTRAINT CK_ctr_Obligation_Closed CHECK (Status = N'OPEN' OR (CompletedBy IS NOT NULL AND CompletedAt IS NOT NULL)),
    CONSTRAINT CK_ctr_Obligation_Waived CHECK (Status <> N'WAIVED' OR StatusNote IS NOT NULL)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_Obligation_ContractId' AND object_id = OBJECT_ID(N'ctr.Obligation'))
    CREATE NONCLUSTERED INDEX IX_ctr_Obligation_ContractId ON ctr.Obligation (ContractId, Status) INCLUDE (DueDate) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_Obligation_ProjectId' AND object_id = OBJECT_ID(N'ctr.Obligation'))
    CREATE NONCLUSTERED INDEX IX_ctr_Obligation_ProjectId ON ctr.Obligation (ProjectId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_Obligation_ClauseId' AND object_id = OBJECT_ID(N'ctr.Obligation'))
    CREATE NONCLUSTERED INDEX IX_ctr_Obligation_ClauseId ON ctr.Obligation (ClauseId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_Obligation_ResponsibleUserId' AND object_id = OBJECT_ID(N'ctr.Obligation'))
    CREATE NONCLUSTERED INDEX IX_ctr_Obligation_ResponsibleUserId ON ctr.Obligation (ResponsibleUserId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_Obligation_CompletedBy' AND object_id = OBJECT_ID(N'ctr.Obligation'))
    CREATE NONCLUSTERED INDEX IX_ctr_Obligation_CompletedBy ON ctr.Obligation (CompletedBy);
-- the reminder job scans open obligations by due date
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_Obligation_Due' AND object_id = OBJECT_ID(N'ctr.Obligation'))
    CREATE NONCLUSTERED INDEX IX_ctr_Obligation_Due ON ctr.Obligation (TenantId, DueDate) WHERE Status = N'OPEN' AND IsDeleted = 0 AND DueDate IS NOT NULL;
GO

-- ------------------------------------------------------------------ milestones from the contract
IF COL_LENGTH(N'prj.Milestone', N'ContractId') IS NULL
    ALTER TABLE prj.Milestone ADD
        ContractId bigint NULL CONSTRAINT FK_prj_Milestone_ContractId REFERENCES ctr.Contract(Id),
        ClauseId bigint NULL CONSTRAINT FK_prj_Milestone_ClauseId REFERENCES ctr.Clause(Id),
        Note nvarchar(1000) NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_Milestone_ContractId' AND object_id = OBJECT_ID(N'prj.Milestone'))
    CREATE NONCLUSTERED INDEX IX_prj_Milestone_ContractId ON prj.Milestone (ContractId) WHERE ContractId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_Milestone_ClauseId' AND object_id = OBJECT_ID(N'prj.Milestone'))
    CREATE NONCLUSTERED INDEX IX_prj_Milestone_ClauseId ON prj.Milestone (ClauseId) WHERE ClauseId IS NOT NULL;
GO

-- ------------------------------------------------------------------ contract events
IF OBJECT_ID(N'ctr.ContractEvent', N'U') IS NULL
CREATE TABLE ctr.ContractEvent (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ctr_ContractEvent PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_ctr_ContractEvent_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_ctr_ContractEvent_CompanyId REFERENCES core.Company(Id),
    ContractId bigint NOT NULL CONSTRAINT FK_ctr_ContractEvent_ContractId REFERENCES ctr.Contract(Id),
    ProjectId bigint NOT NULL CONSTRAINT FK_ctr_ContractEvent_ProjectId REFERENCES prj.Project(Id),
    EventNo nvarchar(30) NOT NULL,
    EventType nvarchar(30) NOT NULL,
    Title nvarchar(255) NOT NULL,
    Description nvarchar(4000) NOT NULL,
    EventDate date NOT NULL,
    ImpactDays int NULL,
    ImpactAmount decimal(19,4) NULL,
    NoticeClauseId bigint NULL CONSTRAINT FK_ctr_ContractEvent_NoticeClauseId REFERENCES ctr.Clause(Id),
    NoticeDueDate date NULL,
    FieldIssueId bigint NULL CONSTRAINT FK_ctr_ContractEvent_FieldIssueId REFERENCES ops.FieldIssue(Id),
    Status nvarchar(10) NOT NULL CONSTRAINT DF_ctr_ContractEvent_Status DEFAULT (N'RECORDED'),
    NotifiedOn date NULL,
    NotifiedBy bigint NULL CONSTRAINT FK_ctr_ContractEvent_NotifiedBy REFERENCES core.AppUser(Id),
    NoticeReference nvarchar(255) NULL,
    StatusNote nvarchar(1000) NULL,
    LastRemindedOn date NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_ctr_ContractEvent_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NOT NULL CONSTRAINT FK_ctr_ContractEvent_CreatedBy REFERENCES core.AppUser(Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_ctr_ContractEvent_UpdatedBy REFERENCES core.AppUser(Id),
    IsDeleted bit NOT NULL CONSTRAINT DF_ctr_ContractEvent_IsDeleted DEFAULT (0),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_ctr_ContractEvent_Type CHECK (EventType IN (N'EMPLOYER_DELAY', N'LATE_PAYMENT', N'DESIGN_CHANGE', N'SITE_ACCESS', N'SUSPENSION',
        N'FORCE_MAJEURE', N'ADDITIONAL_WORK', N'COUNTERPARTY_DEFAULT', N'OTHER')),
    CONSTRAINT CK_ctr_ContractEvent_Status CHECK (Status IN (N'RECORDED', N'NOTIFIED', N'CLOSED')),
    CONSTRAINT CK_ctr_ContractEvent_Impact CHECK ((ImpactDays IS NULL OR ImpactDays >= 0) AND (ImpactAmount IS NULL OR ImpactAmount >= 0)),
    -- a notice is a legal act: who sent it, when and under which reference is always recorded by a person
    CONSTRAINT CK_ctr_ContractEvent_Notified CHECK (NotifiedOn IS NULL OR (NotifiedBy IS NOT NULL AND NoticeReference IS NOT NULL)),
    CONSTRAINT CK_ctr_ContractEvent_NotifiedStatus CHECK (Status <> N'NOTIFIED' OR NotifiedOn IS NOT NULL),
    CONSTRAINT CK_ctr_ContractEvent_Closed CHECK (Status <> N'CLOSED' OR StatusNote IS NOT NULL)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_ctr_ContractEvent_No' AND object_id = OBJECT_ID(N'ctr.ContractEvent'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_ctr_ContractEvent_No ON ctr.ContractEvent (CompanyId, EventNo);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_ContractEvent_ContractId' AND object_id = OBJECT_ID(N'ctr.ContractEvent'))
    CREATE NONCLUSTERED INDEX IX_ctr_ContractEvent_ContractId ON ctr.ContractEvent (ContractId, Status) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_ContractEvent_ProjectId' AND object_id = OBJECT_ID(N'ctr.ContractEvent'))
    CREATE NONCLUSTERED INDEX IX_ctr_ContractEvent_ProjectId ON ctr.ContractEvent (ProjectId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_ContractEvent_NoticeClauseId' AND object_id = OBJECT_ID(N'ctr.ContractEvent'))
    CREATE NONCLUSTERED INDEX IX_ctr_ContractEvent_NoticeClauseId ON ctr.ContractEvent (NoticeClauseId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_ContractEvent_FieldIssueId' AND object_id = OBJECT_ID(N'ctr.ContractEvent'))
    CREATE NONCLUSTERED INDEX IX_ctr_ContractEvent_FieldIssueId ON ctr.ContractEvent (FieldIssueId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_ContractEvent_NotifiedBy' AND object_id = OBJECT_ID(N'ctr.ContractEvent'))
    CREATE NONCLUSTERED INDEX IX_ctr_ContractEvent_NotifiedBy ON ctr.ContractEvent (NotifiedBy);
GO

-- ------------------------------------------------------------------ claims
IF OBJECT_ID(N'ctr.Claim', N'U') IS NULL
CREATE TABLE ctr.Claim (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ctr_Claim PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_ctr_Claim_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_ctr_Claim_CompanyId REFERENCES core.Company(Id),
    ContractId bigint NOT NULL CONSTRAINT FK_ctr_Claim_ContractId REFERENCES ctr.Contract(Id),
    ProjectId bigint NOT NULL CONSTRAINT FK_ctr_Claim_ProjectId REFERENCES prj.Project(Id),
    ClaimNo nvarchar(30) NOT NULL,
    ClaimType nvarchar(20) NOT NULL,
    Title nvarchar(255) NOT NULL,
    Basis nvarchar(max) NOT NULL,
    ClaimedAmount decimal(19,4) NULL,
    ClaimedDays int NULL,
    Status nvarchar(20) NOT NULL CONSTRAINT DF_ctr_Claim_Status DEFAULT (N'DRAFT'),
    AiDrafted bit NOT NULL CONSTRAINT DF_ctr_Claim_AiDrafted DEFAULT (0),
    WorkflowInstanceId bigint NULL CONSTRAINT FK_ctr_Claim_WorkflowInstanceId REFERENCES wf.WorkflowInstance(Id),
    SubmittedOn date NULL,
    SubmittedBy bigint NULL CONSTRAINT FK_ctr_Claim_SubmittedBy REFERENCES core.AppUser(Id),
    SubmissionReference nvarchar(255) NULL,
    AwardedAmount decimal(19,4) NULL,
    AwardedDays int NULL,
    DecidedOn date NULL,
    DecidedBy bigint NULL CONSTRAINT FK_ctr_Claim_DecidedBy REFERENCES core.AppUser(Id),
    StatusNote nvarchar(2000) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_ctr_Claim_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NOT NULL CONSTRAINT FK_ctr_Claim_CreatedBy REFERENCES core.AppUser(Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_ctr_Claim_UpdatedBy REFERENCES core.AppUser(Id),
    IsDeleted bit NOT NULL CONSTRAINT DF_ctr_Claim_IsDeleted DEFAULT (0),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_ctr_Claim_Type CHECK (ClaimType IN (N'TIME', N'COST', N'TIME_AND_COST')),
    CONSTRAINT CK_ctr_Claim_Status CHECK (Status IN (N'DRAFT', N'PENDING_APPROVAL', N'APPROVED', N'SUBMITTED', N'ACCEPTED', N'PARTIALLY_ACCEPTED',
        N'REJECTED', N'WITHDRAWN', N'CANCELLED')),
    CONSTRAINT CK_ctr_Claim_Claimed CHECK (
        (ClaimType = N'TIME' AND ClaimedDays > 0 AND ClaimedAmount IS NULL)
        OR (ClaimType = N'COST' AND ClaimedAmount > 0 AND ClaimedDays IS NULL)
        OR (ClaimType = N'TIME_AND_COST' AND ClaimedDays > 0 AND ClaimedAmount > 0)),
    -- sending the claim to the counterparty is a legal act recorded by a person – never assumed, never done by AI
    CONSTRAINT CK_ctr_Claim_Submitted CHECK (Status NOT IN (N'SUBMITTED', N'ACCEPTED', N'PARTIALLY_ACCEPTED', N'REJECTED')
        OR (SubmittedOn IS NOT NULL AND SubmittedBy IS NOT NULL AND SubmissionReference IS NOT NULL)),
    CONSTRAINT CK_ctr_Claim_Decided CHECK (Status NOT IN (N'ACCEPTED', N'PARTIALLY_ACCEPTED', N'REJECTED')
        OR (DecidedOn IS NOT NULL AND DecidedBy IS NOT NULL AND StatusNote IS NOT NULL)),
    CONSTRAINT CK_ctr_Claim_Awarded CHECK ((AwardedAmount IS NULL OR (AwardedAmount >= 0 AND AwardedAmount <= ISNULL(ClaimedAmount, 0)))
        AND (AwardedDays IS NULL OR (AwardedDays >= 0 AND AwardedDays <= ISNULL(ClaimedDays, 0)))),
    CONSTRAINT CK_ctr_Claim_Closed CHECK (Status NOT IN (N'WITHDRAWN', N'CANCELLED') OR StatusNote IS NOT NULL)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_ctr_Claim_No' AND object_id = OBJECT_ID(N'ctr.Claim'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_ctr_Claim_No ON ctr.Claim (CompanyId, ClaimNo);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_Claim_ContractId' AND object_id = OBJECT_ID(N'ctr.Claim'))
    CREATE NONCLUSTERED INDEX IX_ctr_Claim_ContractId ON ctr.Claim (ContractId, Status) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_Claim_ProjectId' AND object_id = OBJECT_ID(N'ctr.Claim'))
    CREATE NONCLUSTERED INDEX IX_ctr_Claim_ProjectId ON ctr.Claim (ProjectId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_Claim_WorkflowInstanceId' AND object_id = OBJECT_ID(N'ctr.Claim'))
    CREATE NONCLUSTERED INDEX IX_ctr_Claim_WorkflowInstanceId ON ctr.Claim (WorkflowInstanceId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_Claim_SubmittedBy' AND object_id = OBJECT_ID(N'ctr.Claim'))
    CREATE NONCLUSTERED INDEX IX_ctr_Claim_SubmittedBy ON ctr.Claim (SubmittedBy);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_Claim_DecidedBy' AND object_id = OBJECT_ID(N'ctr.Claim'))
    CREATE NONCLUSTERED INDEX IX_ctr_Claim_DecidedBy ON ctr.Claim (DecidedBy);
GO

IF OBJECT_ID(N'ctr.ClaimEvidence', N'U') IS NULL
CREATE TABLE ctr.ClaimEvidence (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ctr_ClaimEvidence PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_ctr_ClaimEvidence_TenantId REFERENCES core.Tenant(Id),
    ClaimId bigint NOT NULL CONSTRAINT FK_ctr_ClaimEvidence_ClaimId REFERENCES ctr.Claim(Id),
    EvidenceType nvarchar(20) NOT NULL,
    ClauseId bigint NULL CONSTRAINT FK_ctr_ClaimEvidence_ClauseId REFERENCES ctr.Clause(Id),
    EventId bigint NULL CONSTRAINT FK_ctr_ClaimEvidence_EventId REFERENCES ctr.ContractEvent(Id),
    DocumentId bigint NULL CONSTRAINT FK_ctr_ClaimEvidence_DocumentId REFERENCES doc.Document(Id),
    FieldIssueId bigint NULL CONSTRAINT FK_ctr_ClaimEvidence_FieldIssueId REFERENCES ops.FieldIssue(Id),
    Note nvarchar(1000) NULL,
    RefId AS (COALESCE(ClauseId, EventId, DocumentId, FieldIssueId)) PERSISTED,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_ctr_ClaimEvidence_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NOT NULL CONSTRAINT FK_ctr_ClaimEvidence_CreatedBy REFERENCES core.AppUser(Id),
    CONSTRAINT CK_ctr_ClaimEvidence_Type CHECK (
        (EvidenceType = N'CLAUSE' AND ClauseId IS NOT NULL AND EventId IS NULL AND DocumentId IS NULL AND FieldIssueId IS NULL)
        OR (EvidenceType = N'EVENT' AND EventId IS NOT NULL AND ClauseId IS NULL AND DocumentId IS NULL AND FieldIssueId IS NULL)
        OR (EvidenceType = N'DOCUMENT' AND DocumentId IS NOT NULL AND ClauseId IS NULL AND EventId IS NULL AND FieldIssueId IS NULL)
        OR (EvidenceType = N'FIELD_ISSUE' AND FieldIssueId IS NOT NULL AND ClauseId IS NULL AND EventId IS NULL AND DocumentId IS NULL))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_ctr_ClaimEvidence_Ref' AND object_id = OBJECT_ID(N'ctr.ClaimEvidence'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_ctr_ClaimEvidence_Ref ON ctr.ClaimEvidence (ClaimId, EvidenceType, RefId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_ClaimEvidence_ClauseId' AND object_id = OBJECT_ID(N'ctr.ClaimEvidence'))
    CREATE NONCLUSTERED INDEX IX_ctr_ClaimEvidence_ClauseId ON ctr.ClaimEvidence (ClauseId) WHERE ClauseId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_ClaimEvidence_EventId' AND object_id = OBJECT_ID(N'ctr.ClaimEvidence'))
    CREATE NONCLUSTERED INDEX IX_ctr_ClaimEvidence_EventId ON ctr.ClaimEvidence (EventId) WHERE EventId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_ClaimEvidence_DocumentId' AND object_id = OBJECT_ID(N'ctr.ClaimEvidence'))
    CREATE NONCLUSTERED INDEX IX_ctr_ClaimEvidence_DocumentId ON ctr.ClaimEvidence (DocumentId) WHERE DocumentId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_ClaimEvidence_FieldIssueId' AND object_id = OBJECT_ID(N'ctr.ClaimEvidence'))
    CREATE NONCLUSTERED INDEX IX_ctr_ClaimEvidence_FieldIssueId ON ctr.ClaimEvidence (FieldIssueId) WHERE FieldIssueId IS NOT NULL;
GO

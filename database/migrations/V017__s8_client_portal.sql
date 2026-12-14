-- =============================================================================
-- CONBASE – V017 strategic phase S8: Client Portal (see docs/10-strategic-audit.md, §3.9)
-- The investor ("chủ đầu tư") gets its own accounts (core.AppUser.UserType = CLIENT, PartnerId = the investor partner) and reads ONLY what the
-- contractor published for it. Internal tables are never queried by the portal except through the explicit, column-listed read model of the
-- client-portal repository (no cost, budget, margin, purchase price, supplier or tender data).
--   cpt.ProjectSetting      – portal switch per project + which live sections are published (confirmed progress, milestones, investor
--                             acceptances, revenue-side contract & payments).
--   cpt.ProjectAccess       – which client account sees which project, with which role (VIEWER / REVIEWER / APPROVER) and whether it may see
--                             the contract & payment section. Only accounts of the project's own investor can be granted.
--   cpt.Publication         – items the contractor deliberately published: documents (pinned versions), site photos, field issues, BIM models;
--                             plus documents the client uploaded (Origin = CLIENT). Withdrawn, never deleted.
--   cpt.PublicationVersion  – document versions published over time (the client sees exactly those versions).
--   cpt.Report              – weekly / monthly progress reports: contractor narrative + a frozen snapshot of confirmed figures.
--   cpt.Thread / cpt.Message– comments, clarification requests and feedback between the client and the contractor.
--   cpt.Approval (+ Item, History) – packages the contractor submits for the client's decision (approve / reject / request information),
--                             decided by an APPROVER after re-entering their password; every step is kept.
--   cpt.ActivityLog         – what client accounts and contractor staff did on the portal of a project (append-only).
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF SCHEMA_ID(N'cpt') IS NULL EXEC(N'CREATE SCHEMA cpt AUTHORIZATION dbo');
GO

-- ------------------------------------------------------------------ client accounts
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_core_AppUser_UserType' AND definition NOT LIKE N'%CLIENT%')
BEGIN
    ALTER TABLE core.AppUser DROP CONSTRAINT CK_core_AppUser_UserType;
    ALTER TABLE core.AppUser ADD CONSTRAINT CK_core_AppUser_UserType CHECK ([UserType] IN (N'INTERNAL', N'SUPPLIER', N'SUBCONTRACTOR', N'CLIENT', N'SYSTEM'));
END
GO
-- a client account is never a tenant administrator
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_core_AppUser_ClientNotAdmin')
    ALTER TABLE core.AppUser ADD CONSTRAINT CK_core_AppUser_ClientNotAdmin CHECK (UserType <> N'CLIENT' OR IsTenantAdmin = 0);
GO

-- ------------------------------------------------------------------ project settings
IF OBJECT_ID(N'cpt.ProjectSetting', N'U') IS NULL
CREATE TABLE cpt.ProjectSetting (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_cpt_ProjectSetting PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_cpt_ProjectSetting_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_cpt_ProjectSetting_CompanyId REFERENCES core.Company(Id),
    ProjectId bigint NOT NULL CONSTRAINT FK_cpt_ProjectSetting_ProjectId REFERENCES prj.Project(Id),
    IsEnabled bit NOT NULL CONSTRAINT DF_cpt_ProjectSetting_IsEnabled DEFAULT (0),
    ShowProgress bit NOT NULL CONSTRAINT DF_cpt_ProjectSetting_ShowProgress DEFAULT (1),
    ShowMilestones bit NOT NULL CONSTRAINT DF_cpt_ProjectSetting_ShowMilestones DEFAULT (1),
    ShowAcceptances bit NOT NULL CONSTRAINT DF_cpt_ProjectSetting_ShowAcceptances DEFAULT (1),
    ShowFinance bit NOT NULL CONSTRAINT DF_cpt_ProjectSetting_ShowFinance DEFAULT (0),
    WelcomeNote nvarchar(1000) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_cpt_ProjectSetting_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NOT NULL CONSTRAINT FK_cpt_ProjectSetting_CreatedBy REFERENCES core.AppUser(Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_cpt_ProjectSetting_Project' AND object_id = OBJECT_ID(N'cpt.ProjectSetting'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_cpt_ProjectSetting_Project ON cpt.ProjectSetting (ProjectId);
GO

-- ------------------------------------------------------------------ project access
IF OBJECT_ID(N'cpt.ProjectAccess', N'U') IS NULL
CREATE TABLE cpt.ProjectAccess (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_cpt_ProjectAccess PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_cpt_ProjectAccess_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_cpt_ProjectAccess_CompanyId REFERENCES core.Company(Id),
    ProjectId bigint NOT NULL CONSTRAINT FK_cpt_ProjectAccess_ProjectId REFERENCES prj.Project(Id),
    UserId bigint NOT NULL CONSTRAINT FK_cpt_ProjectAccess_UserId REFERENCES core.AppUser(Id),
    PartnerId bigint NOT NULL CONSTRAINT FK_cpt_ProjectAccess_PartnerId REFERENCES core.Partner(Id),
    AccessRole nvarchar(10) NOT NULL,
    CanViewFinance bit NOT NULL CONSTRAINT DF_cpt_ProjectAccess_CanViewFinance DEFAULT (0),
    ValidFrom date NULL,
    ValidTo date NULL,
    Status nvarchar(10) NOT NULL CONSTRAINT DF_cpt_ProjectAccess_Status DEFAULT (N'ACTIVE'),
    GrantedAt datetime2(3) NOT NULL CONSTRAINT DF_cpt_ProjectAccess_GrantedAt DEFAULT (sysutcdatetime()),
    GrantedBy bigint NOT NULL CONSTRAINT FK_cpt_ProjectAccess_GrantedBy REFERENCES core.AppUser(Id),
    RevokedAt datetime2(3) NULL,
    RevokedBy bigint NULL CONSTRAINT FK_cpt_ProjectAccess_RevokedBy REFERENCES core.AppUser(Id),
    RevokeReason nvarchar(500) NULL,
    CONSTRAINT CK_cpt_ProjectAccess_Role CHECK (AccessRole IN (N'VIEWER', N'REVIEWER', N'APPROVER')),
    CONSTRAINT CK_cpt_ProjectAccess_Status CHECK (Status IN (N'ACTIVE', N'REVOKED')),
    CONSTRAINT CK_cpt_ProjectAccess_Validity CHECK (ValidTo IS NULL OR ValidFrom IS NULL OR ValidTo >= ValidFrom),
    CONSTRAINT CK_cpt_ProjectAccess_Revoked CHECK (Status = N'ACTIVE' OR (RevokedAt IS NOT NULL AND RevokedBy IS NOT NULL))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_cpt_ProjectAccess_Active' AND object_id = OBJECT_ID(N'cpt.ProjectAccess'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_cpt_ProjectAccess_Active ON cpt.ProjectAccess (ProjectId, UserId) WHERE Status = N'ACTIVE';
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_cpt_ProjectAccess_User' AND object_id = OBJECT_ID(N'cpt.ProjectAccess'))
    CREATE NONCLUSTERED INDEX IX_cpt_ProjectAccess_User ON cpt.ProjectAccess (UserId, Status) INCLUDE (ProjectId, AccessRole, CanViewFinance);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_cpt_ProjectAccess_Partner' AND object_id = OBJECT_ID(N'cpt.ProjectAccess'))
    CREATE NONCLUSTERED INDEX IX_cpt_ProjectAccess_Partner ON cpt.ProjectAccess (PartnerId);
GO

-- ------------------------------------------------------------------ publications
IF OBJECT_ID(N'cpt.Publication', N'U') IS NULL
CREATE TABLE cpt.Publication (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_cpt_Publication PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_cpt_Publication_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_cpt_Publication_CompanyId REFERENCES core.Company(Id),
    ProjectId bigint NOT NULL CONSTRAINT FK_cpt_Publication_ProjectId REFERENCES prj.Project(Id),
    ItemType nvarchar(12) NOT NULL,
    Origin nvarchar(10) NOT NULL CONSTRAINT DF_cpt_Publication_Origin DEFAULT (N'CONTRACTOR'),
    -- exactly one source, matching the item type
    DocumentId bigint NULL CONSTRAINT FK_cpt_Publication_DocumentId REFERENCES doc.Document(Id),
    SitePhotoId bigint NULL CONSTRAINT FK_cpt_Publication_SitePhotoId REFERENCES ops.SitePhoto(Id),
    FieldIssueId bigint NULL CONSTRAINT FK_cpt_Publication_FieldIssueId REFERENCES ops.FieldIssue(Id),
    BimModelId bigint NULL CONSTRAINT FK_cpt_Publication_BimModelId REFERENCES bim.Model(Id),
    BimVersionId bigint NULL CONSTRAINT FK_cpt_Publication_BimVersionId REFERENCES bim.ModelVersion(Id),
    Category nvarchar(12) NOT NULL CONSTRAINT DF_cpt_Publication_Category DEFAULT (N'OTHER'),
    Title nvarchar(255) NOT NULL,
    Note nvarchar(1000) NULL,
    Status nvarchar(10) NOT NULL CONSTRAINT DF_cpt_Publication_Status DEFAULT (N'ACTIVE'),
    PublishedAt datetime2(3) NOT NULL CONSTRAINT DF_cpt_Publication_PublishedAt DEFAULT (sysutcdatetime()),
    PublishedBy bigint NOT NULL CONSTRAINT FK_cpt_Publication_PublishedBy REFERENCES core.AppUser(Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL,
    WithdrawnAt datetime2(3) NULL,
    WithdrawnBy bigint NULL CONSTRAINT FK_cpt_Publication_WithdrawnBy REFERENCES core.AppUser(Id),
    WithdrawReason nvarchar(500) NULL,
    CONSTRAINT CK_cpt_Publication_ItemType CHECK (ItemType IN (N'DOCUMENT', N'PHOTO', N'FIELD_ISSUE', N'BIM_MODEL')),
    CONSTRAINT CK_cpt_Publication_Origin CHECK (Origin IN (N'CONTRACTOR', N'CLIENT')),
    CONSTRAINT CK_cpt_Publication_Category CHECK (Category IN (N'DESIGN', N'DRAWING', N'ACCEPTANCE', N'MINUTES', N'QUALITY', N'PAYMENT', N'HANDOVER', N'PHOTO', N'ISSUE', N'BIM', N'OTHER')),
    CONSTRAINT CK_cpt_Publication_Status CHECK (Status IN (N'ACTIVE', N'WITHDRAWN')),
    CONSTRAINT CK_cpt_Publication_Source CHECK (
        (ItemType = N'DOCUMENT' AND DocumentId IS NOT NULL AND SitePhotoId IS NULL AND FieldIssueId IS NULL AND BimModelId IS NULL)
        OR (ItemType = N'PHOTO' AND SitePhotoId IS NOT NULL AND DocumentId IS NULL AND FieldIssueId IS NULL AND BimModelId IS NULL)
        OR (ItemType = N'FIELD_ISSUE' AND FieldIssueId IS NOT NULL AND DocumentId IS NULL AND SitePhotoId IS NULL AND BimModelId IS NULL)
        OR (ItemType = N'BIM_MODEL' AND BimModelId IS NOT NULL AND BimVersionId IS NOT NULL AND DocumentId IS NULL AND SitePhotoId IS NULL AND FieldIssueId IS NULL)),
    -- only documents can come from the client; everything else is published by the contractor
    CONSTRAINT CK_cpt_Publication_ClientOrigin CHECK (Origin = N'CONTRACTOR' OR ItemType = N'DOCUMENT'),
    CONSTRAINT CK_cpt_Publication_Withdrawn CHECK (Status = N'ACTIVE' OR (WithdrawnAt IS NOT NULL AND WithdrawnBy IS NOT NULL))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_cpt_Publication_Project' AND object_id = OBJECT_ID(N'cpt.Publication'))
    CREATE NONCLUSTERED INDEX IX_cpt_Publication_Project ON cpt.Publication (ProjectId, ItemType, Status);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_cpt_Publication_Document' AND object_id = OBJECT_ID(N'cpt.Publication'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_cpt_Publication_Document ON cpt.Publication (ProjectId, DocumentId) WHERE DocumentId IS NOT NULL AND Status = N'ACTIVE';
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_cpt_Publication_Photo' AND object_id = OBJECT_ID(N'cpt.Publication'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_cpt_Publication_Photo ON cpt.Publication (ProjectId, SitePhotoId) WHERE SitePhotoId IS NOT NULL AND Status = N'ACTIVE';
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_cpt_Publication_Issue' AND object_id = OBJECT_ID(N'cpt.Publication'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_cpt_Publication_Issue ON cpt.Publication (ProjectId, FieldIssueId) WHERE FieldIssueId IS NOT NULL AND Status = N'ACTIVE';
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_cpt_Publication_Bim' AND object_id = OBJECT_ID(N'cpt.Publication'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_cpt_Publication_Bim ON cpt.Publication (ProjectId, BimModelId) WHERE BimModelId IS NOT NULL AND Status = N'ACTIVE';
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_cpt_Publication_SitePhoto' AND object_id = OBJECT_ID(N'cpt.Publication'))
    CREATE NONCLUSTERED INDEX IX_cpt_Publication_SitePhoto ON cpt.Publication (SitePhotoId) WHERE SitePhotoId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_cpt_Publication_FieldIssue' AND object_id = OBJECT_ID(N'cpt.Publication'))
    CREATE NONCLUSTERED INDEX IX_cpt_Publication_FieldIssue ON cpt.Publication (FieldIssueId) WHERE FieldIssueId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_cpt_Publication_BimVersion' AND object_id = OBJECT_ID(N'cpt.Publication'))
    CREATE NONCLUSTERED INDEX IX_cpt_Publication_BimVersion ON cpt.Publication (BimVersionId) WHERE BimVersionId IS NOT NULL;
GO

IF OBJECT_ID(N'cpt.PublicationVersion', N'U') IS NULL
CREATE TABLE cpt.PublicationVersion (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_cpt_PublicationVersion PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_cpt_PublicationVersion_TenantId REFERENCES core.Tenant(Id),
    PublicationId bigint NOT NULL CONSTRAINT FK_cpt_PublicationVersion_PublicationId REFERENCES cpt.Publication(Id),
    VersionNo int NOT NULL,
    Note nvarchar(500) NULL,
    PublishedAt datetime2(3) NOT NULL CONSTRAINT DF_cpt_PublicationVersion_PublishedAt DEFAULT (sysutcdatetime()),
    PublishedBy bigint NOT NULL CONSTRAINT FK_cpt_PublicationVersion_PublishedBy REFERENCES core.AppUser(Id),
    CONSTRAINT CK_cpt_PublicationVersion_No CHECK (VersionNo >= 1)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_cpt_PublicationVersion' AND object_id = OBJECT_ID(N'cpt.PublicationVersion'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_cpt_PublicationVersion ON cpt.PublicationVersion (PublicationId, VersionNo);
GO

-- ------------------------------------------------------------------ weekly / monthly reports
IF OBJECT_ID(N'cpt.Report', N'U') IS NULL
CREATE TABLE cpt.Report (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_cpt_Report PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_cpt_Report_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_cpt_Report_CompanyId REFERENCES core.Company(Id),
    ProjectId bigint NOT NULL CONSTRAINT FK_cpt_Report_ProjectId REFERENCES prj.Project(Id),
    ReportNo nvarchar(30) NOT NULL,
    ReportType nvarchar(10) NOT NULL,
    PeriodFrom date NOT NULL,
    PeriodTo date NOT NULL,
    Title nvarchar(255) NOT NULL,
    Summary nvarchar(4000) NOT NULL,
    NextSteps nvarchar(2000) NULL,
    Snapshot nvarchar(max) NOT NULL,
    Status nvarchar(10) NOT NULL CONSTRAINT DF_cpt_Report_Status DEFAULT (N'DRAFT'),
    PublishedAt datetime2(3) NULL,
    PublishedBy bigint NULL CONSTRAINT FK_cpt_Report_PublishedBy REFERENCES core.AppUser(Id),
    WithdrawnAt datetime2(3) NULL,
    WithdrawnBy bigint NULL CONSTRAINT FK_cpt_Report_WithdrawnBy REFERENCES core.AppUser(Id),
    WithdrawReason nvarchar(500) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_cpt_Report_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NOT NULL CONSTRAINT FK_cpt_Report_CreatedBy REFERENCES core.AppUser(Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL,
    CONSTRAINT CK_cpt_Report_Type CHECK (ReportType IN (N'WEEKLY', N'MONTHLY')),
    CONSTRAINT CK_cpt_Report_Status CHECK (Status IN (N'DRAFT', N'PUBLISHED', N'WITHDRAWN')),
    CONSTRAINT CK_cpt_Report_Period CHECK (PeriodTo >= PeriodFrom),
    CONSTRAINT CK_cpt_Report_Json CHECK (ISJSON(Snapshot) = 1),
    CONSTRAINT CK_cpt_Report_Published CHECK (Status = N'DRAFT' OR (PublishedAt IS NOT NULL AND PublishedBy IS NOT NULL))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_cpt_Report_No' AND object_id = OBJECT_ID(N'cpt.Report'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_cpt_Report_No ON cpt.Report (TenantId, CompanyId, ReportNo);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_cpt_Report_Project' AND object_id = OBJECT_ID(N'cpt.Report'))
    CREATE NONCLUSTERED INDEX IX_cpt_Report_Project ON cpt.Report (ProjectId, Status, PeriodTo);
GO

-- ------------------------------------------------------------------ comments / clarifications / feedback
IF OBJECT_ID(N'cpt.Thread', N'U') IS NULL
CREATE TABLE cpt.Thread (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_cpt_Thread PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_cpt_Thread_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_cpt_Thread_CompanyId REFERENCES core.Company(Id),
    ProjectId bigint NOT NULL CONSTRAINT FK_cpt_Thread_ProjectId REFERENCES prj.Project(Id),
    Kind nvarchar(14) NOT NULL,
    Subject nvarchar(255) NOT NULL,
    TargetType nvarchar(12) NOT NULL CONSTRAINT DF_cpt_Thread_TargetType DEFAULT (N'PROJECT'),
    TargetId bigint NULL,
    Status nvarchar(10) NOT NULL CONSTRAINT DF_cpt_Thread_Status DEFAULT (N'OPEN'),
    CreatedSide nvarchar(10) NOT NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_cpt_Thread_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NOT NULL CONSTRAINT FK_cpt_Thread_CreatedBy REFERENCES core.AppUser(Id),
    LastMessageAt datetime2(3) NOT NULL CONSTRAINT DF_cpt_Thread_LastMessageAt DEFAULT (sysutcdatetime()),
    ClosedAt datetime2(3) NULL,
    ClosedBy bigint NULL CONSTRAINT FK_cpt_Thread_ClosedBy REFERENCES core.AppUser(Id),
    CONSTRAINT CK_cpt_Thread_Kind CHECK (Kind IN (N'COMMENT', N'CLARIFICATION', N'FEEDBACK')),
    CONSTRAINT CK_cpt_Thread_TargetType CHECK (TargetType IN (N'PROJECT', N'PUBLICATION', N'REPORT', N'APPROVAL', N'MILESTONE', N'WBS')),
    CONSTRAINT CK_cpt_Thread_Target CHECK (TargetType = N'PROJECT' OR TargetId IS NOT NULL),
    CONSTRAINT CK_cpt_Thread_Status CHECK (Status IN (N'OPEN', N'ANSWERED', N'CLOSED')),
    CONSTRAINT CK_cpt_Thread_Side CHECK (CreatedSide IN (N'CLIENT', N'CONTRACTOR'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_cpt_Thread_Project' AND object_id = OBJECT_ID(N'cpt.Thread'))
    CREATE NONCLUSTERED INDEX IX_cpt_Thread_Project ON cpt.Thread (ProjectId, Status, LastMessageAt);
GO

IF OBJECT_ID(N'cpt.Message', N'U') IS NULL
CREATE TABLE cpt.Message (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_cpt_Message PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_cpt_Message_TenantId REFERENCES core.Tenant(Id),
    ThreadId bigint NOT NULL CONSTRAINT FK_cpt_Message_ThreadId REFERENCES cpt.Thread(Id),
    AuthorUserId bigint NOT NULL CONSTRAINT FK_cpt_Message_AuthorUserId REFERENCES core.AppUser(Id),
    AuthorSide nvarchar(10) NOT NULL,
    Body nvarchar(4000) NOT NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_cpt_Message_CreatedAt DEFAULT (sysutcdatetime()),
    CONSTRAINT CK_cpt_Message_Side CHECK (AuthorSide IN (N'CLIENT', N'CONTRACTOR')),
    CONSTRAINT CK_cpt_Message_Body CHECK (LEN(Body) > 0)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_cpt_Message_Thread' AND object_id = OBJECT_ID(N'cpt.Message'))
    CREATE NONCLUSTERED INDEX IX_cpt_Message_Thread ON cpt.Message (ThreadId, Id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_cpt_Message_Author' AND object_id = OBJECT_ID(N'cpt.Message'))
    CREATE NONCLUSTERED INDEX IX_cpt_Message_Author ON cpt.Message (AuthorUserId);
GO

-- ------------------------------------------------------------------ client approvals
IF OBJECT_ID(N'cpt.Approval', N'U') IS NULL
CREATE TABLE cpt.Approval (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_cpt_Approval PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_cpt_Approval_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_cpt_Approval_CompanyId REFERENCES core.Company(Id),
    ProjectId bigint NOT NULL CONSTRAINT FK_cpt_Approval_ProjectId REFERENCES prj.Project(Id),
    ApprovalNo nvarchar(30) NOT NULL,
    RequestType nvarchar(12) NOT NULL,
    Title nvarchar(255) NOT NULL,
    Description nvarchar(4000) NULL,
    MilestoneId bigint NULL CONSTRAINT FK_cpt_Approval_MilestoneId REFERENCES prj.Milestone(Id),
    DueDate date NULL,
    Status nvarchar(10) NOT NULL CONSTRAINT DF_cpt_Approval_Status DEFAULT (N'PENDING'),
    Round int NOT NULL CONSTRAINT DF_cpt_Approval_Round DEFAULT (1),
    SubmittedAt datetime2(3) NOT NULL CONSTRAINT DF_cpt_Approval_SubmittedAt DEFAULT (sysutcdatetime()),
    SubmittedBy bigint NOT NULL CONSTRAINT FK_cpt_Approval_SubmittedBy REFERENCES core.AppUser(Id),
    DecidedAt datetime2(3) NULL,
    DecidedBy bigint NULL CONSTRAINT FK_cpt_Approval_DecidedBy REFERENCES core.AppUser(Id),
    DecisionComment nvarchar(2000) NULL,
    CancelledAt datetime2(3) NULL,
    CancelledBy bigint NULL CONSTRAINT FK_cpt_Approval_CancelledBy REFERENCES core.AppUser(Id),
    UpdatedAt datetime2(3) NULL,
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_cpt_Approval_Type CHECK (RequestType IN (N'DESIGN', N'SUBMITTAL', N'ACCEPTANCE', N'PAYMENT', N'MILESTONE', N'HANDOVER', N'OTHER')),
    CONSTRAINT CK_cpt_Approval_Status CHECK (Status IN (N'PENDING', N'APPROVED', N'REJECTED', N'NEEDS_INFO', N'CANCELLED')),
    CONSTRAINT CK_cpt_Approval_Milestone CHECK (RequestType <> N'MILESTONE' OR MilestoneId IS NOT NULL),
    CONSTRAINT CK_cpt_Approval_Decided CHECK (Status NOT IN (N'APPROVED', N'REJECTED') OR (DecidedAt IS NOT NULL AND DecidedBy IS NOT NULL)),
    CONSTRAINT CK_cpt_Approval_Round CHECK (Round >= 1)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_cpt_Approval_No' AND object_id = OBJECT_ID(N'cpt.Approval'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_cpt_Approval_No ON cpt.Approval (TenantId, CompanyId, ApprovalNo);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_cpt_Approval_Project' AND object_id = OBJECT_ID(N'cpt.Approval'))
    CREATE NONCLUSTERED INDEX IX_cpt_Approval_Project ON cpt.Approval (ProjectId, Status);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_cpt_Approval_Milestone' AND object_id = OBJECT_ID(N'cpt.Approval'))
    CREATE NONCLUSTERED INDEX IX_cpt_Approval_Milestone ON cpt.Approval (MilestoneId) WHERE MilestoneId IS NOT NULL;
GO

IF OBJECT_ID(N'cpt.ApprovalItem', N'U') IS NULL
CREATE TABLE cpt.ApprovalItem (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_cpt_ApprovalItem PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_cpt_ApprovalItem_TenantId REFERENCES core.Tenant(Id),
    ApprovalId bigint NOT NULL CONSTRAINT FK_cpt_ApprovalItem_ApprovalId REFERENCES cpt.Approval(Id),
    PublicationId bigint NOT NULL CONSTRAINT FK_cpt_ApprovalItem_PublicationId REFERENCES cpt.Publication(Id),
    VersionNo int NULL,
    Round int NOT NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_cpt_ApprovalItem_CreatedAt DEFAULT (sysutcdatetime())
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_cpt_ApprovalItem' AND object_id = OBJECT_ID(N'cpt.ApprovalItem'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_cpt_ApprovalItem ON cpt.ApprovalItem (ApprovalId, PublicationId, Round);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_cpt_ApprovalItem_Publication' AND object_id = OBJECT_ID(N'cpt.ApprovalItem'))
    CREATE NONCLUSTERED INDEX IX_cpt_ApprovalItem_Publication ON cpt.ApprovalItem (PublicationId);
GO

IF OBJECT_ID(N'cpt.ApprovalHistory', N'U') IS NULL
CREATE TABLE cpt.ApprovalHistory (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_cpt_ApprovalHistory PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_cpt_ApprovalHistory_TenantId REFERENCES core.Tenant(Id),
    ApprovalId bigint NOT NULL CONSTRAINT FK_cpt_ApprovalHistory_ApprovalId REFERENCES cpt.Approval(Id),
    Action nvarchar(14) NOT NULL,
    Round int NOT NULL,
    ActorUserId bigint NOT NULL CONSTRAINT FK_cpt_ApprovalHistory_ActorUserId REFERENCES core.AppUser(Id),
    ActorSide nvarchar(10) NOT NULL,
    Comment nvarchar(2000) NULL,
    Reauthenticated bit NOT NULL CONSTRAINT DF_cpt_ApprovalHistory_Reauth DEFAULT (0),
    IpAddress nvarchar(64) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_cpt_ApprovalHistory_CreatedAt DEFAULT (sysutcdatetime()),
    CONSTRAINT CK_cpt_ApprovalHistory_Action CHECK (Action IN (N'SUBMIT', N'RESUBMIT', N'APPROVE', N'REJECT', N'REQUEST_INFO', N'CANCEL')),
    CONSTRAINT CK_cpt_ApprovalHistory_Side CHECK (ActorSide IN (N'CLIENT', N'CONTRACTOR')),
    -- a client decision is only recorded after the approver re-entered their password
    CONSTRAINT CK_cpt_ApprovalHistory_Decision CHECK (Action NOT IN (N'APPROVE', N'REJECT', N'REQUEST_INFO') OR (ActorSide = N'CLIENT' AND Reauthenticated = 1))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_cpt_ApprovalHistory_Approval' AND object_id = OBJECT_ID(N'cpt.ApprovalHistory'))
    CREATE NONCLUSTERED INDEX IX_cpt_ApprovalHistory_Approval ON cpt.ApprovalHistory (ApprovalId, Id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_cpt_ApprovalHistory_Actor' AND object_id = OBJECT_ID(N'cpt.ApprovalHistory'))
    CREATE NONCLUSTERED INDEX IX_cpt_ApprovalHistory_Actor ON cpt.ApprovalHistory (ActorUserId);
GO

-- ------------------------------------------------------------------ activity log
IF OBJECT_ID(N'cpt.ActivityLog', N'U') IS NULL
CREATE TABLE cpt.ActivityLog (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_cpt_ActivityLog PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_cpt_ActivityLog_TenantId REFERENCES core.Tenant(Id),
    ProjectId bigint NOT NULL CONSTRAINT FK_cpt_ActivityLog_ProjectId REFERENCES prj.Project(Id),
    UserId bigint NOT NULL CONSTRAINT FK_cpt_ActivityLog_UserId REFERENCES core.AppUser(Id),
    Side nvarchar(10) NOT NULL,
    Action nvarchar(40) NOT NULL,
    TargetType nvarchar(20) NULL,
    TargetId bigint NULL,
    Detail nvarchar(500) NULL,
    IpAddress nvarchar(64) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_cpt_ActivityLog_CreatedAt DEFAULT (sysutcdatetime()),
    CONSTRAINT CK_cpt_ActivityLog_Side CHECK (Side IN (N'CLIENT', N'CONTRACTOR'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_cpt_ActivityLog_Project' AND object_id = OBJECT_ID(N'cpt.ActivityLog'))
    CREATE NONCLUSTERED INDEX IX_cpt_ActivityLog_Project ON cpt.ActivityLog (ProjectId, Id DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_cpt_ActivityLog_User' AND object_id = OBJECT_ID(N'cpt.ActivityLog'))
    CREATE NONCLUSTERED INDEX IX_cpt_ActivityLog_User ON cpt.ActivityLog (UserId, Id DESC);
GO

-- ------------------------------------------------------------------ indexes on actor / source foreign keys
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_cpt_ProjectAccess_GrantedBy' AND object_id = OBJECT_ID(N'cpt.ProjectAccess'))
    CREATE NONCLUSTERED INDEX IX_cpt_ProjectAccess_GrantedBy ON cpt.ProjectAccess (GrantedBy) WHERE GrantedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_cpt_ProjectAccess_RevokedBy' AND object_id = OBJECT_ID(N'cpt.ProjectAccess'))
    CREATE NONCLUSTERED INDEX IX_cpt_ProjectAccess_RevokedBy ON cpt.ProjectAccess (RevokedBy) WHERE RevokedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_cpt_Publication_DocumentId' AND object_id = OBJECT_ID(N'cpt.Publication'))
    CREATE NONCLUSTERED INDEX IX_cpt_Publication_DocumentId ON cpt.Publication (DocumentId) WHERE DocumentId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_cpt_Publication_BimModelId' AND object_id = OBJECT_ID(N'cpt.Publication'))
    CREATE NONCLUSTERED INDEX IX_cpt_Publication_BimModelId ON cpt.Publication (BimModelId) WHERE BimModelId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_cpt_Publication_PublishedBy' AND object_id = OBJECT_ID(N'cpt.Publication'))
    CREATE NONCLUSTERED INDEX IX_cpt_Publication_PublishedBy ON cpt.Publication (PublishedBy) WHERE PublishedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_cpt_Publication_WithdrawnBy' AND object_id = OBJECT_ID(N'cpt.Publication'))
    CREATE NONCLUSTERED INDEX IX_cpt_Publication_WithdrawnBy ON cpt.Publication (WithdrawnBy) WHERE WithdrawnBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_cpt_PublicationVersion_PublishedBy' AND object_id = OBJECT_ID(N'cpt.PublicationVersion'))
    CREATE NONCLUSTERED INDEX IX_cpt_PublicationVersion_PublishedBy ON cpt.PublicationVersion (PublishedBy) WHERE PublishedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_cpt_Report_PublishedBy' AND object_id = OBJECT_ID(N'cpt.Report'))
    CREATE NONCLUSTERED INDEX IX_cpt_Report_PublishedBy ON cpt.Report (PublishedBy) WHERE PublishedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_cpt_Report_WithdrawnBy' AND object_id = OBJECT_ID(N'cpt.Report'))
    CREATE NONCLUSTERED INDEX IX_cpt_Report_WithdrawnBy ON cpt.Report (WithdrawnBy) WHERE WithdrawnBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_cpt_Thread_ClosedBy' AND object_id = OBJECT_ID(N'cpt.Thread'))
    CREATE NONCLUSTERED INDEX IX_cpt_Thread_ClosedBy ON cpt.Thread (ClosedBy) WHERE ClosedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_cpt_Approval_SubmittedBy' AND object_id = OBJECT_ID(N'cpt.Approval'))
    CREATE NONCLUSTERED INDEX IX_cpt_Approval_SubmittedBy ON cpt.Approval (SubmittedBy) WHERE SubmittedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_cpt_Approval_DecidedBy' AND object_id = OBJECT_ID(N'cpt.Approval'))
    CREATE NONCLUSTERED INDEX IX_cpt_Approval_DecidedBy ON cpt.Approval (DecidedBy) WHERE DecidedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_cpt_Approval_CancelledBy' AND object_id = OBJECT_ID(N'cpt.Approval'))
    CREATE NONCLUSTERED INDEX IX_cpt_Approval_CancelledBy ON cpt.Approval (CancelledBy) WHERE CancelledBy IS NOT NULL;
GO

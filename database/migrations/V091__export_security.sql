-- V091: Export Security Pipeline – export control / data-leakage prevention (spec "PHẦN N", §39 steps 2–9, §41, §42, §43).
-- Every file Conbase hands out passes one pipeline (IExportSecurityPipeline): classification → export policy → watermark → audit.
--   sec.DocumentClassificationRule  module (+ document type) → PUBLIC · INTERNAL · CONFIDENTIAL · HIGHLY_CONFIDENTIAL. TenantId NULL = system level
--                                   (maintained by the operator, read-only for tenants). No rule = INTERNAL (today's behaviour).
--   sec.ExportPolicy                ALLOW · DENY · REQUIRE_MFA · REQUIRE_APPROVAL · MAX_ROWS · MAX_FILE_SIZE, scoped by role / module / document type /
--                                   classification / format / purpose (NULL = any). Versioned (VersionNo) with full history. No policy = everything allowed.
--   sec.ExportPolicyChange          history of every change of a classification rule or an export policy (snapshot JSON per version).
--   sec.ExportApprovalRequest       an export waiting for / granted by the EXISTING workflow engine (document type EXPORT_REQUEST); an approved grant is
--                                   valid for a limited time and one download of exactly that export scope (Fingerprint).
--   sec.ExportAuditLog              append-only, queryable export log (who, what, when, where, which policy/watermark version, result, SHA-256 of the
--                                   delivered file). NEVER document content. The runtime login may not update or delete it.
--   sec.UserSession.StepUpMethod    how the latest step-up was confirmed (PASSWORD / TOTP …), so "MFA before export" needs a real second factor.
-- Rollback: database/rollback/V091__export_security.down.sql (refuses once rules, policies, approval requests or audit rows exist).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'sec.UserSession', N'StepUpMethod') IS NULL
ALTER TABLE sec.UserSession ADD StepUpMethod nvarchar(20) NULL;
GO
IF OBJECT_ID(N'sec.DocumentClassificationRule', N'U') IS NULL
CREATE TABLE sec.DocumentClassificationRule (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_sec_DocumentClassificationRule PRIMARY KEY CLUSTERED,
    TenantId bigint NULL CONSTRAINT FK_sec_DocumentClassificationRule_Tenant FOREIGN KEY REFERENCES core.Tenant (Id),
    Module nvarchar(40) NOT NULL,
    DocumentType nvarchar(60) NULL,           -- NULL: every document type of the module
    Classification nvarchar(20) NOT NULL,
    Note nvarchar(500) NULL,
    IsActive bit NOT NULL CONSTRAINT DF_sec_DocumentClassificationRule_Active DEFAULT (1),
    IsDeleted bit NOT NULL CONSTRAINT DF_sec_DocumentClassificationRule_Deleted DEFAULT (0),
    VersionNo int NOT NULL CONSTRAINT DF_sec_DocumentClassificationRule_Version DEFAULT (1),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_sec_DocumentClassificationRule_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_sec_DocumentClassificationRule_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_sec_DocumentClassificationRule_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_sec_DocumentClassificationRule_Class CHECK (Classification IN (N'PUBLIC', N'INTERNAL', N'CONFIDENTIAL', N'HIGHLY_CONFIDENTIAL'))
);
GO
-- one live rule per (tenant or system, module, document type)
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_sec_DocumentClassificationRule_Key' AND object_id = OBJECT_ID(N'sec.DocumentClassificationRule'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_sec_DocumentClassificationRule_Key
        ON sec.DocumentClassificationRule (TenantId, Module, DocumentType) WHERE IsDeleted = 0;
GO
IF OBJECT_ID(N'sec.ExportPolicy', N'U') IS NULL
CREATE TABLE sec.ExportPolicy (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_sec_ExportPolicy PRIMARY KEY CLUSTERED,
    TenantId bigint NULL CONSTRAINT FK_sec_ExportPolicy_Tenant FOREIGN KEY REFERENCES core.Tenant (Id),
    PolicyName nvarchar(200) NOT NULL,
    PolicyAction nvarchar(20) NOT NULL,
    RoleId bigint NULL CONSTRAINT FK_sec_ExportPolicy_Role FOREIGN KEY REFERENCES core.Role (Id),
    Module nvarchar(40) NULL,
    DocumentType nvarchar(60) NULL,
    Classification nvarchar(20) NULL,
    ExportFormat nvarchar(10) NULL,
    Purpose nvarchar(20) NULL,
    LimitValue bigint NULL,                   -- MAX_ROWS: rows · MAX_FILE_SIZE: bytes
    Note nvarchar(500) NULL,
    IsActive bit NOT NULL CONSTRAINT DF_sec_ExportPolicy_Active DEFAULT (1),
    IsDeleted bit NOT NULL CONSTRAINT DF_sec_ExportPolicy_Deleted DEFAULT (0),
    VersionNo int NOT NULL CONSTRAINT DF_sec_ExportPolicy_Version DEFAULT (1),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_sec_ExportPolicy_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_sec_ExportPolicy_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_sec_ExportPolicy_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_sec_ExportPolicy_Action CHECK (PolicyAction IN (N'ALLOW', N'DENY', N'REQUIRE_MFA', N'REQUIRE_APPROVAL', N'MAX_ROWS', N'MAX_FILE_SIZE')),
    CONSTRAINT CK_sec_ExportPolicy_Class CHECK (Classification IS NULL OR Classification IN (N'PUBLIC', N'INTERNAL', N'CONFIDENTIAL', N'HIGHLY_CONFIDENTIAL')),
    CONSTRAINT CK_sec_ExportPolicy_Purpose CHECK (Purpose IS NULL OR Purpose IN (N'EXPORT', N'PRINT', N'DOWNLOAD', N'PREVIEW')),
    CONSTRAINT CK_sec_ExportPolicy_Limit CHECK ((PolicyAction IN (N'MAX_ROWS', N'MAX_FILE_SIZE') AND LimitValue > 0)
                                                OR (PolicyAction NOT IN (N'MAX_ROWS', N'MAX_FILE_SIZE') AND LimitValue IS NULL))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_ExportPolicy_Tenant' AND object_id = OBJECT_ID(N'sec.ExportPolicy'))
    CREATE NONCLUSTERED INDEX IX_sec_ExportPolicy_Tenant ON sec.ExportPolicy (TenantId, IsDeleted, IsActive);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_ExportPolicy_Role' AND object_id = OBJECT_ID(N'sec.ExportPolicy'))
    CREATE NONCLUSTERED INDEX IX_sec_ExportPolicy_Role ON sec.ExportPolicy (RoleId) WHERE RoleId IS NOT NULL;
GO
IF OBJECT_ID(N'sec.ExportPolicyChange', N'U') IS NULL
CREATE TABLE sec.ExportPolicyChange (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_sec_ExportPolicyChange PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_sec_ExportPolicyChange_Tenant FOREIGN KEY REFERENCES core.Tenant (Id),
    EntityType nvarchar(20) NOT NULL,         -- CLASSIFICATION · POLICY
    EntityId bigint NOT NULL,
    VersionNo int NOT NULL,
    ChangeType nvarchar(20) NOT NULL,         -- CREATE · UPDATE · DELETE
    SnapshotJson nvarchar(max) NOT NULL,
    ChangedBy bigint NULL CONSTRAINT FK_sec_ExportPolicyChange_ChangedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    ChangedAt datetime2(3) NOT NULL CONSTRAINT DF_sec_ExportPolicyChange_ChangedAt DEFAULT (sysutcdatetime()),
    CONSTRAINT CK_sec_ExportPolicyChange_Entity CHECK (EntityType IN (N'CLASSIFICATION', N'POLICY')),
    CONSTRAINT CK_sec_ExportPolicyChange_Type CHECK (ChangeType IN (N'CREATE', N'UPDATE', N'DELETE'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_ExportPolicyChange_Entity' AND object_id = OBJECT_ID(N'sec.ExportPolicyChange'))
    CREATE NONCLUSTERED INDEX IX_sec_ExportPolicyChange_Entity ON sec.ExportPolicyChange (TenantId, EntityType, EntityId, VersionNo DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_ExportPolicyChange_ChangedBy' AND object_id = OBJECT_ID(N'sec.ExportPolicyChange'))
    CREATE NONCLUSTERED INDEX IX_sec_ExportPolicyChange_ChangedBy ON sec.ExportPolicyChange (ChangedBy) WHERE ChangedBy IS NOT NULL;
GO
IF OBJECT_ID(N'sec.ExportApprovalRequest', N'U') IS NULL
CREATE TABLE sec.ExportApprovalRequest (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_sec_ExportApprovalRequest PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_sec_ExportApprovalRequest_Tenant FOREIGN KEY REFERENCES core.Tenant (Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_sec_ExportApprovalRequest_Company FOREIGN KEY REFERENCES core.Company (Id),
    RequestNo nvarchar(30) NOT NULL,
    RequestedBy bigint NOT NULL CONSTRAINT FK_sec_ExportApprovalRequest_RequestedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    Fingerprint char(64) NOT NULL,            -- SHA-256 of the exact export scope (user, module, type, format, purpose, entity, code, classification)
    Module nvarchar(40) NOT NULL,
    DocumentType nvarchar(60) NOT NULL,
    ExportFormat nvarchar(10) NOT NULL,
    Purpose nvarchar(20) NOT NULL,
    Classification nvarchar(20) NOT NULL,
    FileName nvarchar(260) NOT NULL,
    DocumentCode nvarchar(100) NULL,
    EntityName nvarchar(100) NULL,
    EntityId bigint NULL,
    ProjectId bigint NULL,
    RowCountHint int NULL,
    Status nvarchar(20) NOT NULL CONSTRAINT DF_sec_ExportApprovalRequest_Status DEFAULT (N'PENDING'),
    WorkflowInstanceId bigint NULL CONSTRAINT FK_sec_ExportApprovalRequest_Workflow FOREIGN KEY REFERENCES wf.WorkflowInstance (Id),
    DecidedAt datetime2(3) NULL,
    ExpiresAt datetime2(3) NULL,              -- approved grant valid until
    UsedAt datetime2(3) NULL,                 -- the one download the grant allows
    UsedAuditId bigint NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_sec_ExportApprovalRequest_CreatedAt DEFAULT (sysutcdatetime()),
    UpdatedAt datetime2(3) NULL,
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_sec_ExportApprovalRequest_Status CHECK (Status IN (N'PENDING', N'APPROVED', N'REJECTED', N'RETURNED', N'CANCELLED')),
    CONSTRAINT UQ_sec_ExportApprovalRequest_No UNIQUE (TenantId, RequestNo)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_ExportApprovalRequest_Fingerprint' AND object_id = OBJECT_ID(N'sec.ExportApprovalRequest'))
    CREATE NONCLUSTERED INDEX IX_sec_ExportApprovalRequest_Fingerprint ON sec.ExportApprovalRequest (TenantId, Fingerprint, Status) INCLUDE (ExpiresAt, UsedAt);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_ExportApprovalRequest_RequestedBy' AND object_id = OBJECT_ID(N'sec.ExportApprovalRequest'))
    CREATE NONCLUSTERED INDEX IX_sec_ExportApprovalRequest_RequestedBy ON sec.ExportApprovalRequest (RequestedBy, CreatedAt DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_ExportApprovalRequest_Workflow' AND object_id = OBJECT_ID(N'sec.ExportApprovalRequest'))
    CREATE NONCLUSTERED INDEX IX_sec_ExportApprovalRequest_Workflow ON sec.ExportApprovalRequest (WorkflowInstanceId) WHERE WorkflowInstanceId IS NOT NULL;
GO
IF OBJECT_ID(N'sec.ExportAuditLog', N'U') IS NULL
CREATE TABLE sec.ExportAuditLog (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_sec_ExportAuditLog PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_sec_ExportAuditLog_Tenant FOREIGN KEY REFERENCES core.Tenant (Id),
    CompanyId bigint NULL,
    UserId bigint NULL,                       -- the person the file is for (NULL: anonymous system actor)
    ActorType nvarchar(10) NOT NULL,          -- USER · SYSTEM (background job, e.g. scheduled report distribution)
    ActorDetail nvarchar(300) NULL,           -- SYSTEM: what ran it (schedule, recipient) – never secrets
    Module nvarchar(40) NOT NULL,
    DocumentType nvarchar(60) NOT NULL,
    ExportFormat nvarchar(10) NOT NULL,
    Purpose nvarchar(20) NOT NULL,
    Classification nvarchar(20) NOT NULL,
    FileName nvarchar(260) NOT NULL,
    DocumentCode nvarchar(100) NULL,
    EntityName nvarchar(100) NULL,
    EntityId bigint NULL,
    ProjectId bigint NULL,
    Result nvarchar(20) NOT NULL,
    ReasonCode nvarchar(40) NULL,
    ExportPolicyId bigint NULL,               -- deciding export policy (deny / limit / requirement)
    ExportPolicyVersion int NULL,
    WatermarkPolicyId bigint NULL,
    WatermarkPolicyVersion int NULL,
    WatermarkTemplateId bigint NULL,
    Watermarked bit NOT NULL CONSTRAINT DF_sec_ExportAuditLog_Watermarked DEFAULT (0),
    RowCountValue int NULL,
    FileSize bigint NULL,
    FileSha256 char(64) NULL,                 -- of the file actually delivered (after watermark / zip)
    ApprovalRequestId bigint NULL,
    Notes nvarchar(1000) NULL,
    IpAddress nvarchar(64) NULL,
    UserAgent nvarchar(500) NULL,
    DeviceName nvarchar(200) NULL,
    SessionId uniqueidentifier NULL,
    CorrelationId nvarchar(64) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_sec_ExportAuditLog_CreatedAt DEFAULT (sysutcdatetime()),
    CONSTRAINT CK_sec_ExportAuditLog_Result CHECK (Result IN (N'SUCCESS', N'DENIED', N'FAILED', N'PENDING_APPROVAL')),
    CONSTRAINT CK_sec_ExportAuditLog_Actor CHECK (ActorType IN (N'USER', N'SYSTEM'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_ExportAuditLog_Tenant' AND object_id = OBJECT_ID(N'sec.ExportAuditLog'))
    CREATE NONCLUSTERED INDEX IX_sec_ExportAuditLog_Tenant ON sec.ExportAuditLog (TenantId, CreatedAt DESC)
        INCLUDE (UserId, Module, DocumentType, ExportFormat, Classification, Result);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_ExportAuditLog_User' AND object_id = OBJECT_ID(N'sec.ExportAuditLog'))
    CREATE NONCLUSTERED INDEX IX_sec_ExportAuditLog_User ON sec.ExportAuditLog (TenantId, UserId, CreatedAt DESC);
GO
-- append-only for the application (like core.AuditLog and sec.SecurityEvent)
IF DATABASE_PRINCIPAL_ID(N'conbase_runtime') IS NOT NULL
    DENY UPDATE, DELETE ON OBJECT::sec.ExportAuditLog TO conbase_runtime;
GO

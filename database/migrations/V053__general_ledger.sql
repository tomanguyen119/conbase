-- V053 General ledger (sổ cái kế toán, TT99/2025) with automatic double-entry posting from the documents already in the system.
-- 1) gl.Account: chart of accounts per company (seeded by the application from its default list, then maintained by the chief accountant).
-- 2) gl.AccountRole: which account each posting role uses (CASH, BANK, AR, AP, VAT_IN, VAT_OUT, REVENUE, ...) – the posting rules name roles,
--    never account numbers, so a company can re-map an account without touching code.
-- 3) gl.Setting: automatic posting is OFF until the company enables it from a preview (StartDate = first day covered). Nothing is posted
--    by this migration and nothing runs on migrate.
-- 4) gl.JournalEntry / gl.JournalLine: balanced entries. An automatic entry carries its source (type, id, key) and is unique on it, so
--    running the posting again never posts a document twice; a cancelled document gets a reversal entry (key CANCEL).
-- 5) gl.PostingRun / gl.PostingIssue: history of runs and documents that could not be posted (missing account, closed period, unbalanced).
-- Existing tables are not changed. Rollback: database/rollback/V053__general_ledger.down.sql (refuses while journal entries exist).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF SCHEMA_ID(N'gl') IS NULL EXEC(N'CREATE SCHEMA [gl]');
GO
IF OBJECT_ID(N'gl.Account', N'U') IS NULL
CREATE TABLE gl.Account (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_gl_Account PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_gl_Account_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_gl_Account_CompanyId FOREIGN KEY REFERENCES core.Company (Id),
    Code nvarchar(20) NOT NULL,
    Name nvarchar(250) NOT NULL,
    ParentCode nvarchar(20) NULL,
    Nature nvarchar(6) NOT NULL,
    IsPostable bit NOT NULL CONSTRAINT DF_gl_Account_IsPostable DEFAULT (1),
    IsActive bit NOT NULL CONSTRAINT DF_gl_Account_IsActive DEFAULT (1),
    IsSystem bit NOT NULL CONSTRAINT DF_gl_Account_IsSystem DEFAULT (0),
    TrackPartner bit NOT NULL CONSTRAINT DF_gl_Account_TrackPartner DEFAULT (0),
    TrackProject bit NOT NULL CONSTRAINT DF_gl_Account_TrackProject DEFAULT (0),
    Note nvarchar(500) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_gl_Account_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_gl_Account_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_gl_Account_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_gl_Account_Code CHECK (LEN(Code) BETWEEN 3 AND 20 AND Code NOT LIKE N'%[^0-9A-Za-z_.-]%'),
    CONSTRAINT CK_gl_Account_Nature CHECK (Nature IN (N'DEBIT', N'CREDIT', N'BOTH')),
    CONSTRAINT CK_gl_Account_Parent CHECK (ParentCode IS NULL OR (ParentCode <> Code AND LEFT(Code, LEN(ParentCode)) = ParentCode))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_gl_Account_Code' AND object_id = OBJECT_ID(N'gl.Account'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_gl_Account_Code ON gl.Account (CompanyId, Code);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_Account_TenantId' AND object_id = OBJECT_ID(N'gl.Account'))
    CREATE NONCLUSTERED INDEX IX_gl_Account_TenantId ON gl.Account (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_Account_CreatedBy' AND object_id = OBJECT_ID(N'gl.Account'))
    CREATE NONCLUSTERED INDEX IX_gl_Account_CreatedBy ON gl.Account (CreatedBy) WHERE CreatedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_Account_UpdatedBy' AND object_id = OBJECT_ID(N'gl.Account'))
    CREATE NONCLUSTERED INDEX IX_gl_Account_UpdatedBy ON gl.Account (UpdatedBy) WHERE UpdatedBy IS NOT NULL;
GO
IF OBJECT_ID(N'gl.AccountRole', N'U') IS NULL
CREATE TABLE gl.AccountRole (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_gl_AccountRole PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_gl_AccountRole_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_gl_AccountRole_CompanyId FOREIGN KEY REFERENCES core.Company (Id),
    RoleCode nvarchar(30) NOT NULL,
    AccountId bigint NOT NULL CONSTRAINT FK_gl_AccountRole_AccountId FOREIGN KEY REFERENCES gl.Account (Id),
    UpdatedAt datetime2(3) NOT NULL CONSTRAINT DF_gl_AccountRole_UpdatedAt DEFAULT (sysutcdatetime()),
    UpdatedBy bigint NULL CONSTRAINT FK_gl_AccountRole_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    CONSTRAINT CK_gl_AccountRole_Code CHECK (RoleCode NOT LIKE N'%[^A-Z0-9_]%' AND LEN(RoleCode) >= 2)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_gl_AccountRole_Role' AND object_id = OBJECT_ID(N'gl.AccountRole'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_gl_AccountRole_Role ON gl.AccountRole (CompanyId, RoleCode);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_AccountRole_TenantId' AND object_id = OBJECT_ID(N'gl.AccountRole'))
    CREATE NONCLUSTERED INDEX IX_gl_AccountRole_TenantId ON gl.AccountRole (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_AccountRole_AccountId' AND object_id = OBJECT_ID(N'gl.AccountRole'))
    CREATE NONCLUSTERED INDEX IX_gl_AccountRole_AccountId ON gl.AccountRole (AccountId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_AccountRole_UpdatedBy' AND object_id = OBJECT_ID(N'gl.AccountRole'))
    CREATE NONCLUSTERED INDEX IX_gl_AccountRole_UpdatedBy ON gl.AccountRole (UpdatedBy) WHERE UpdatedBy IS NOT NULL;
GO
IF OBJECT_ID(N'gl.Setting', N'U') IS NULL
CREATE TABLE gl.Setting (
    CompanyId bigint NOT NULL CONSTRAINT PK_gl_Setting PRIMARY KEY CLUSTERED CONSTRAINT FK_gl_Setting_CompanyId FOREIGN KEY REFERENCES core.Company (Id),
    TenantId bigint NOT NULL CONSTRAINT FK_gl_Setting_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    Regime nvarchar(10) NOT NULL CONSTRAINT DF_gl_Setting_Regime DEFAULT (N'TT99'),
    Enabled bit NOT NULL CONSTRAINT DF_gl_Setting_Enabled DEFAULT (0),
    StartDate date NULL,
    EnabledAt datetime2(3) NULL,
    EnabledBy bigint NULL CONSTRAINT FK_gl_Setting_EnabledBy FOREIGN KEY REFERENCES core.AppUser (Id),
    LastRunAt datetime2(3) NULL,
    UpdatedAt datetime2(3) NOT NULL CONSTRAINT DF_gl_Setting_UpdatedAt DEFAULT (sysutcdatetime()),
    UpdatedBy bigint NULL CONSTRAINT FK_gl_Setting_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_gl_Setting_Regime CHECK (Regime IN (N'TT99')),
    CONSTRAINT CK_gl_Setting_Enabled CHECK (Enabled = 0 OR (StartDate IS NOT NULL AND EnabledAt IS NOT NULL))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_Setting_TenantId' AND object_id = OBJECT_ID(N'gl.Setting'))
    CREATE NONCLUSTERED INDEX IX_gl_Setting_TenantId ON gl.Setting (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_Setting_EnabledBy' AND object_id = OBJECT_ID(N'gl.Setting'))
    CREATE NONCLUSTERED INDEX IX_gl_Setting_EnabledBy ON gl.Setting (EnabledBy) WHERE EnabledBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_Setting_UpdatedBy' AND object_id = OBJECT_ID(N'gl.Setting'))
    CREATE NONCLUSTERED INDEX IX_gl_Setting_UpdatedBy ON gl.Setting (UpdatedBy) WHERE UpdatedBy IS NOT NULL;
GO
IF OBJECT_ID(N'gl.PostingRun', N'U') IS NULL
CREATE TABLE gl.PostingRun (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_gl_PostingRun PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_gl_PostingRun_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_gl_PostingRun_CompanyId FOREIGN KEY REFERENCES core.Company (Id),
    Mode nvarchar(10) NOT NULL,
    StartedAt datetime2(3) NOT NULL,
    FinishedAt datetime2(3) NULL,
    Status nvarchar(10) NOT NULL,
    EntryCount int NOT NULL CONSTRAINT DF_gl_PostingRun_EntryCount DEFAULT (0),
    IssueCount int NOT NULL CONSTRAINT DF_gl_PostingRun_IssueCount DEFAULT (0),
    TotalDebit decimal(19,4) NOT NULL CONSTRAINT DF_gl_PostingRun_TotalDebit DEFAULT (0),
    Message nvarchar(1000) NULL,
    CreatedBy bigint NULL CONSTRAINT FK_gl_PostingRun_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    CONSTRAINT CK_gl_PostingRun_Mode CHECK (Mode IN (N'HISTORY', N'AUTO', N'MANUAL')),
    CONSTRAINT CK_gl_PostingRun_Status CHECK (Status IN (N'RUNNING', N'DONE', N'FAILED')),
    CONSTRAINT CK_gl_PostingRun_Counts CHECK (EntryCount >= 0 AND IssueCount >= 0 AND TotalDebit >= 0)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_PostingRun_CompanyId' AND object_id = OBJECT_ID(N'gl.PostingRun'))
    CREATE NONCLUSTERED INDEX IX_gl_PostingRun_CompanyId ON gl.PostingRun (CompanyId, StartedAt);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_PostingRun_TenantId' AND object_id = OBJECT_ID(N'gl.PostingRun'))
    CREATE NONCLUSTERED INDEX IX_gl_PostingRun_TenantId ON gl.PostingRun (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_PostingRun_CreatedBy' AND object_id = OBJECT_ID(N'gl.PostingRun'))
    CREATE NONCLUSTERED INDEX IX_gl_PostingRun_CreatedBy ON gl.PostingRun (CreatedBy) WHERE CreatedBy IS NOT NULL;
GO
IF OBJECT_ID(N'gl.JournalEntry', N'U') IS NULL
CREATE TABLE gl.JournalEntry (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_gl_JournalEntry PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_gl_JournalEntry_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_gl_JournalEntry_CompanyId FOREIGN KEY REFERENCES core.Company (Id),
    EntryNo nvarchar(30) NOT NULL,
    EntryDate date NOT NULL,
    Kind nvarchar(10) NOT NULL,
    SourceType nvarchar(40) NULL,
    SourceId bigint NULL,
    SourceKey nvarchar(20) NULL,
    SourceNo nvarchar(60) NULL,
    Description nvarchar(500) NOT NULL,
    TotalAmount decimal(19,4) NOT NULL,
    ReversesId bigint NULL CONSTRAINT FK_gl_JournalEntry_ReversesId FOREIGN KEY REFERENCES gl.JournalEntry (Id),
    RunId bigint NULL CONSTRAINT FK_gl_JournalEntry_RunId FOREIGN KEY REFERENCES gl.PostingRun (Id),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_gl_JournalEntry_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_gl_JournalEntry_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    CONSTRAINT CK_gl_JournalEntry_Kind CHECK (Kind IN (N'AUTO', N'REVERSAL', N'OPENING', N'MANUAL', N'CLOSING')),
    CONSTRAINT CK_gl_JournalEntry_Source CHECK ((SourceType IS NULL AND SourceId IS NULL AND SourceKey IS NULL)
        OR (SourceType IS NOT NULL AND SourceId IS NOT NULL AND SourceKey IS NOT NULL)),
    CONSTRAINT CK_gl_JournalEntry_AutoSource CHECK (Kind NOT IN (N'AUTO') OR SourceType IS NOT NULL),
    CONSTRAINT CK_gl_JournalEntry_Reversal CHECK (Kind <> N'REVERSAL' OR ReversesId IS NOT NULL),
    CONSTRAINT CK_gl_JournalEntry_Total CHECK (TotalAmount > 0)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_gl_JournalEntry_Source' AND object_id = OBJECT_ID(N'gl.JournalEntry'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_gl_JournalEntry_Source ON gl.JournalEntry (CompanyId, SourceType, SourceId, SourceKey) WHERE SourceType IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_gl_JournalEntry_No' AND object_id = OBJECT_ID(N'gl.JournalEntry'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_gl_JournalEntry_No ON gl.JournalEntry (CompanyId, EntryNo);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_gl_JournalEntry_Reverses' AND object_id = OBJECT_ID(N'gl.JournalEntry'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_gl_JournalEntry_Reverses ON gl.JournalEntry (ReversesId) WHERE ReversesId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_JournalEntry_Date' AND object_id = OBJECT_ID(N'gl.JournalEntry'))
    CREATE NONCLUSTERED INDEX IX_gl_JournalEntry_Date ON gl.JournalEntry (CompanyId, EntryDate) INCLUDE (Kind);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_JournalEntry_TenantId' AND object_id = OBJECT_ID(N'gl.JournalEntry'))
    CREATE NONCLUSTERED INDEX IX_gl_JournalEntry_TenantId ON gl.JournalEntry (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_JournalEntry_RunId' AND object_id = OBJECT_ID(N'gl.JournalEntry'))
    CREATE NONCLUSTERED INDEX IX_gl_JournalEntry_RunId ON gl.JournalEntry (RunId) WHERE RunId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_JournalEntry_CreatedBy' AND object_id = OBJECT_ID(N'gl.JournalEntry'))
    CREATE NONCLUSTERED INDEX IX_gl_JournalEntry_CreatedBy ON gl.JournalEntry (CreatedBy) WHERE CreatedBy IS NOT NULL;
GO
IF OBJECT_ID(N'gl.JournalLine', N'U') IS NULL
CREATE TABLE gl.JournalLine (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_gl_JournalLine PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_gl_JournalLine_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    EntryId bigint NOT NULL CONSTRAINT FK_gl_JournalLine_EntryId FOREIGN KEY REFERENCES gl.JournalEntry (Id),
    [LineNo] int NOT NULL,
    AccountId bigint NOT NULL CONSTRAINT FK_gl_JournalLine_AccountId FOREIGN KEY REFERENCES gl.Account (Id),
    Debit decimal(19,4) NOT NULL CONSTRAINT DF_gl_JournalLine_Debit DEFAULT (0),
    Credit decimal(19,4) NOT NULL CONSTRAINT DF_gl_JournalLine_Credit DEFAULT (0),
    PartnerId bigint NULL CONSTRAINT FK_gl_JournalLine_PartnerId FOREIGN KEY REFERENCES core.Partner (Id),
    ProjectId bigint NULL CONSTRAINT FK_gl_JournalLine_ProjectId FOREIGN KEY REFERENCES prj.Project (Id),
    BankAccountId bigint NULL CONSTRAINT FK_gl_JournalLine_BankAccountId FOREIGN KEY REFERENCES pay.BankAccount (Id),
    Description nvarchar(500) NULL,
    CONSTRAINT CK_gl_JournalLine_Amount CHECK (Debit >= 0 AND Credit >= 0 AND ((Debit > 0 AND Credit = 0) OR (Credit > 0 AND Debit = 0)))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_gl_JournalLine_Entry' AND object_id = OBJECT_ID(N'gl.JournalLine'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_gl_JournalLine_Entry ON gl.JournalLine (EntryId, [LineNo]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_JournalLine_AccountId' AND object_id = OBJECT_ID(N'gl.JournalLine'))
    CREATE NONCLUSTERED INDEX IX_gl_JournalLine_AccountId ON gl.JournalLine (AccountId) INCLUDE (EntryId, Debit, Credit, PartnerId, ProjectId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_JournalLine_TenantId' AND object_id = OBJECT_ID(N'gl.JournalLine'))
    CREATE NONCLUSTERED INDEX IX_gl_JournalLine_TenantId ON gl.JournalLine (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_JournalLine_PartnerId' AND object_id = OBJECT_ID(N'gl.JournalLine'))
    CREATE NONCLUSTERED INDEX IX_gl_JournalLine_PartnerId ON gl.JournalLine (PartnerId) WHERE PartnerId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_JournalLine_ProjectId' AND object_id = OBJECT_ID(N'gl.JournalLine'))
    CREATE NONCLUSTERED INDEX IX_gl_JournalLine_ProjectId ON gl.JournalLine (ProjectId) WHERE ProjectId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_JournalLine_BankAccountId' AND object_id = OBJECT_ID(N'gl.JournalLine'))
    CREATE NONCLUSTERED INDEX IX_gl_JournalLine_BankAccountId ON gl.JournalLine (BankAccountId) WHERE BankAccountId IS NOT NULL;
GO
IF OBJECT_ID(N'gl.PostingIssue', N'U') IS NULL
CREATE TABLE gl.PostingIssue (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_gl_PostingIssue PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_gl_PostingIssue_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_gl_PostingIssue_CompanyId FOREIGN KEY REFERENCES core.Company (Id),
    SourceType nvarchar(40) NOT NULL,
    SourceId bigint NOT NULL,
    SourceKey nvarchar(20) NOT NULL,
    SourceNo nvarchar(60) NULL,
    EntryDate date NULL,
    Code nvarchar(30) NOT NULL,
    Message nvarchar(500) NOT NULL,
    FirstSeenAt datetime2(3) NOT NULL,
    LastSeenAt datetime2(3) NOT NULL,
    RunId bigint NULL CONSTRAINT FK_gl_PostingIssue_RunId FOREIGN KEY REFERENCES gl.PostingRun (Id)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_gl_PostingIssue_Source' AND object_id = OBJECT_ID(N'gl.PostingIssue'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_gl_PostingIssue_Source ON gl.PostingIssue (CompanyId, SourceType, SourceId, SourceKey);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_PostingIssue_TenantId' AND object_id = OBJECT_ID(N'gl.PostingIssue'))
    CREATE NONCLUSTERED INDEX IX_gl_PostingIssue_TenantId ON gl.PostingIssue (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_PostingIssue_RunId' AND object_id = OBJECT_ID(N'gl.PostingIssue'))
    CREATE NONCLUSTERED INDEX IX_gl_PostingIssue_RunId ON gl.PostingIssue (RunId) WHERE RunId IS NOT NULL;
GO

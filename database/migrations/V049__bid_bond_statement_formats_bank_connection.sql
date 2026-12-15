-- 1) Bid bonds on tender packages (bảo lãnh dự thầu): a guarantee of a tender package has TenderPackageId and no ContractId (the columns and the
--    FK exist since V002). New checks: a guarantee without contract must be a BID guarantee, and a guarantee belongs to a contract OR to a tender
--    package, never both. Existing rows all have a contract (no row is changed).
-- 2) Statement files: pay.BankStatement.Format – XLSX / XLS / CSV / MT940 / API (fetched through a bank connection). Existing statements get
--    CSV when the file name ends with .csv, otherwise XLSX (the only formats accepted before V049).
-- 3) Bank connections (khung kết nối API ngân hàng): pay.BankConnection – one per bank account: provider code, base URL, client id, the secret
--    encrypted by the application (AES-GCM, key outside the database – never readable through the API), optional schedule, last result;
--    pay.BankConnectionRun – one row per fetch (manual or scheduled) with the period, counts, the statement created and the error message.
--    Nothing is enabled by this migration: a connection exists only when a user creates it, scheduled fetches only when they set an interval.
-- Rollback: database/rollback/V049__bid_bond_statement_formats_bank_connection.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'ctr.CK_ctr_Guarantee_TenderBid', N'C') IS NULL
    ALTER TABLE ctr.Guarantee ADD CONSTRAINT CK_ctr_Guarantee_TenderBid CHECK (ContractId IS NOT NULL OR GuaranteeType = N'BID');
IF OBJECT_ID(N'ctr.CK_ctr_Guarantee_OneOwner', N'C') IS NULL
    ALTER TABLE ctr.Guarantee ADD CONSTRAINT CK_ctr_Guarantee_OneOwner CHECK (ContractId IS NULL OR TenderPackageId IS NULL);
GO
IF COL_LENGTH(N'pay.BankStatement', N'Format') IS NULL
    ALTER TABLE pay.BankStatement ADD Format nvarchar(10) NOT NULL CONSTRAINT DF_pay_BankStatement_Format DEFAULT (N'XLSX');
GO
UPDATE pay.BankStatement SET Format = N'CSV' WHERE Format = N'XLSX' AND FileName LIKE N'%.csv';
IF OBJECT_ID(N'pay.CK_pay_BankStatement_Format', N'C') IS NULL
    ALTER TABLE pay.BankStatement ADD CONSTRAINT CK_pay_BankStatement_Format CHECK (Format IN (N'XLSX', N'XLS', N'CSV', N'MT940', N'API'));
GO
IF OBJECT_ID(N'pay.BankConnection', N'U') IS NULL
CREATE TABLE pay.BankConnection (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_pay_BankConnection PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_pay_BankConnection_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_pay_BankConnection_CompanyId FOREIGN KEY REFERENCES core.Company (Id),
    BankAccountId bigint NOT NULL CONSTRAINT FK_pay_BankConnection_BankAccountId FOREIGN KEY REFERENCES pay.BankAccount (Id),
    ProviderCode nvarchar(30) NOT NULL,
    BaseUrl nvarchar(500) NULL,
    ClientId nvarchar(200) NULL,
    SecretEncrypted nvarchar(2000) NULL,
    SyncIntervalMinutes int NULL,
    LookbackDays int NOT NULL CONSTRAINT DF_pay_BankConnection_LookbackDays DEFAULT (3),
    IsActive bit NOT NULL CONSTRAINT DF_pay_BankConnection_IsActive DEFAULT (0),
    LastSyncAt datetime2(3) NULL,
    LastSyncStatus nvarchar(10) NULL,
    LastSyncMessage nvarchar(500) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_pay_BankConnection_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_pay_BankConnection_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_pay_BankConnection_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_pay_BankConnection_Provider CHECK (LEN(ProviderCode) > 0),
    CONSTRAINT CK_pay_BankConnection_Interval CHECK (SyncIntervalMinutes IS NULL OR SyncIntervalMinutes BETWEEN 60 AND 10080),
    CONSTRAINT CK_pay_BankConnection_Lookback CHECK (LookbackDays BETWEEN 0 AND 31),
    CONSTRAINT CK_pay_BankConnection_LastStatus CHECK (LastSyncStatus IS NULL OR LastSyncStatus IN (N'OK', N'NO_NEW', N'FAILED'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_pay_BankConnection_BankAccountId' AND object_id = OBJECT_ID(N'pay.BankConnection'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_pay_BankConnection_BankAccountId ON pay.BankConnection (BankAccountId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_BankConnection_Due' AND object_id = OBJECT_ID(N'pay.BankConnection'))
    CREATE NONCLUSTERED INDEX IX_pay_BankConnection_Due ON pay.BankConnection (IsActive, LastSyncAt) INCLUDE (SyncIntervalMinutes, TenantId, CompanyId)
        WHERE SyncIntervalMinutes IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_BankConnection_TenantId' AND object_id = OBJECT_ID(N'pay.BankConnection'))
    CREATE NONCLUSTERED INDEX IX_pay_BankConnection_TenantId ON pay.BankConnection (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_BankConnection_CompanyId' AND object_id = OBJECT_ID(N'pay.BankConnection'))
    CREATE NONCLUSTERED INDEX IX_pay_BankConnection_CompanyId ON pay.BankConnection (CompanyId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_BankConnection_CreatedBy' AND object_id = OBJECT_ID(N'pay.BankConnection'))
    CREATE NONCLUSTERED INDEX IX_pay_BankConnection_CreatedBy ON pay.BankConnection (CreatedBy);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_BankConnection_UpdatedBy' AND object_id = OBJECT_ID(N'pay.BankConnection'))
    CREATE NONCLUSTERED INDEX IX_pay_BankConnection_UpdatedBy ON pay.BankConnection (UpdatedBy);
GO
IF OBJECT_ID(N'pay.BankConnectionRun', N'U') IS NULL
CREATE TABLE pay.BankConnectionRun (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_pay_BankConnectionRun PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_pay_BankConnectionRun_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    ConnectionId bigint NOT NULL CONSTRAINT FK_pay_BankConnectionRun_ConnectionId FOREIGN KEY REFERENCES pay.BankConnection (Id),
    TriggerKind nvarchar(10) NOT NULL,
    StartedAt datetime2(3) NOT NULL,
    FinishedAt datetime2(3) NULL,
    Status nvarchar(10) NOT NULL,
    FromDate date NOT NULL,
    ToDate date NOT NULL,
    LineCount int NOT NULL CONSTRAINT DF_pay_BankConnectionRun_LineCount DEFAULT (0),
    Duplicates int NOT NULL CONSTRAINT DF_pay_BankConnectionRun_Duplicates DEFAULT (0),
    Matched int NOT NULL CONSTRAINT DF_pay_BankConnectionRun_Matched DEFAULT (0),
    StatementId bigint NULL CONSTRAINT FK_pay_BankConnectionRun_StatementId FOREIGN KEY REFERENCES pay.BankStatement (Id),
    Message nvarchar(500) NULL,
    CreatedBy bigint NULL CONSTRAINT FK_pay_BankConnectionRun_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    CONSTRAINT CK_pay_BankConnectionRun_Trigger CHECK (TriggerKind IN (N'MANUAL', N'SCHEDULE')),
    CONSTRAINT CK_pay_BankConnectionRun_Status CHECK (Status IN (N'RUNNING', N'OK', N'NO_NEW', N'FAILED')),
    CONSTRAINT CK_pay_BankConnectionRun_Dates CHECK (ToDate >= FromDate),
    CONSTRAINT CK_pay_BankConnectionRun_Counts CHECK (LineCount >= 0 AND Duplicates >= 0 AND Matched >= 0)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_BankConnectionRun_ConnectionId' AND object_id = OBJECT_ID(N'pay.BankConnectionRun'))
    CREATE NONCLUSTERED INDEX IX_pay_BankConnectionRun_ConnectionId ON pay.BankConnectionRun (ConnectionId, StartedAt);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_BankConnectionRun_TenantId' AND object_id = OBJECT_ID(N'pay.BankConnectionRun'))
    CREATE NONCLUSTERED INDEX IX_pay_BankConnectionRun_TenantId ON pay.BankConnectionRun (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_BankConnectionRun_StatementId' AND object_id = OBJECT_ID(N'pay.BankConnectionRun'))
    CREATE NONCLUSTERED INDEX IX_pay_BankConnectionRun_StatementId ON pay.BankConnectionRun (StatementId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_BankConnectionRun_CreatedBy' AND object_id = OBJECT_ID(N'pay.BankConnectionRun'))
    CREATE NONCLUSTERED INDEX IX_pay_BankConnectionRun_CreatedBy ON pay.BankConnectionRun (CreatedBy);
GO

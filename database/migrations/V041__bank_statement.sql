-- Bank statement import and matching (đối chiếu sao kê).
--   * pay.BankStatement: one imported statement file (Excel / CSV) of one company bank account or cash fund.
--   * pay.BankStatementLine: its lines (date, IN / OUT, amount, bank reference, description, counterparty). A line is UNMATCHED until it is matched to
--     exactly one posted bank transaction already in Conbase (by reference, or by date + amount), or recorded as a new receipt voucher / manual
--     transaction straight from the line; or IGNORED with a reason. One transaction matches at most one line (filtered unique index).
--   * Matching sets the existing pay.BankTransaction.IsReconciled flag (unused until now); unmatching clears it.
-- No existing table changes shape and no existing row changes meaning (IsReconciled was 0 everywhere).
-- Rollback: database/rollback/V041__bank_statement.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'pay.BankStatement', N'U') IS NULL
CREATE TABLE pay.BankStatement (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_pay_BankStatement PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL,
    CompanyId bigint NOT NULL,
    BankAccountId bigint NOT NULL,
    FileName nvarchar(255) NOT NULL,
    FromDate date NOT NULL,
    ToDate date NOT NULL,
    LineCount int NOT NULL,
    SkippedDuplicates int NOT NULL CONSTRAINT DF_pay_BankStatement_SkippedDuplicates DEFAULT (0),
    Note nvarchar(500) NULL,
    ImportedAt datetime2(3) NOT NULL CONSTRAINT DF_pay_BankStatement_ImportedAt DEFAULT (sysutcdatetime()),
    ImportedBy bigint NULL,
    CONSTRAINT CK_pay_BankStatement_Dates CHECK (ToDate >= FromDate),
    CONSTRAINT CK_pay_BankStatement_Counts CHECK (LineCount >= 0 AND SkippedDuplicates >= 0),
    CONSTRAINT FK_pay_BankStatement_CompanyId FOREIGN KEY (CompanyId) REFERENCES core.Company (Id),
    CONSTRAINT FK_pay_BankStatement_BankAccountId FOREIGN KEY (BankAccountId) REFERENCES pay.BankAccount (Id),
    CONSTRAINT FK_pay_BankStatement_ImportedBy FOREIGN KEY (ImportedBy) REFERENCES core.AppUser (Id)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_BankStatement_List' AND object_id = OBJECT_ID(N'pay.BankStatement'))
    CREATE NONCLUSTERED INDEX IX_pay_BankStatement_List ON pay.BankStatement (TenantId, CompanyId, ImportedAt);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_BankStatement_CompanyId' AND object_id = OBJECT_ID(N'pay.BankStatement'))
    CREATE NONCLUSTERED INDEX IX_pay_BankStatement_CompanyId ON pay.BankStatement (CompanyId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_BankStatement_BankAccountId' AND object_id = OBJECT_ID(N'pay.BankStatement'))
    CREATE NONCLUSTERED INDEX IX_pay_BankStatement_BankAccountId ON pay.BankStatement (BankAccountId, ToDate);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_BankStatement_ImportedBy' AND object_id = OBJECT_ID(N'pay.BankStatement'))
    CREATE NONCLUSTERED INDEX IX_pay_BankStatement_ImportedBy ON pay.BankStatement (ImportedBy) WHERE ImportedBy IS NOT NULL;
GO
IF OBJECT_ID(N'pay.BankStatementLine', N'U') IS NULL
CREATE TABLE pay.BankStatementLine (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_pay_BankStatementLine PRIMARY KEY CLUSTERED,
    StatementId bigint NOT NULL,
    BankAccountId bigint NOT NULL,
    RowNo int NOT NULL,
    TxnDate date NOT NULL,
    Direction nvarchar(3) NOT NULL,
    Amount decimal(19,4) NOT NULL,
    Reference nvarchar(100) NULL,
    Description nvarchar(1000) NULL,
    CounterpartyName nvarchar(255) NULL,
    CounterpartyAccount nvarchar(50) NULL,
    Status nvarchar(10) NOT NULL CONSTRAINT DF_pay_BankStatementLine_Status DEFAULT (N'UNMATCHED'),
    BankTransactionId bigint NULL,
    MatchMethod nvarchar(10) NULL,
    IgnoreReason nvarchar(500) NULL,
    ResolvedAt datetime2(3) NULL,
    ResolvedBy bigint NULL,
    CONSTRAINT CK_pay_BankStatementLine_Direction CHECK (Direction IN (N'IN', N'OUT')),
    CONSTRAINT CK_pay_BankStatementLine_Amount CHECK (Amount > 0),
    CONSTRAINT CK_pay_BankStatementLine_Status CHECK (
        (Status = N'UNMATCHED' AND BankTransactionId IS NULL AND MatchMethod IS NULL AND IgnoreReason IS NULL)
        OR (Status = N'MATCHED' AND BankTransactionId IS NOT NULL AND MatchMethod IN (N'REF', N'DATE_AMT', N'MANUAL', N'CREATED') AND IgnoreReason IS NULL)
        OR (Status = N'IGNORED' AND BankTransactionId IS NULL AND MatchMethod IS NULL AND IgnoreReason IS NOT NULL)),
    CONSTRAINT FK_pay_BankStatementLine_StatementId FOREIGN KEY (StatementId) REFERENCES pay.BankStatement (Id),
    CONSTRAINT FK_pay_BankStatementLine_BankAccountId FOREIGN KEY (BankAccountId) REFERENCES pay.BankAccount (Id),
    CONSTRAINT FK_pay_BankStatementLine_BankTransactionId FOREIGN KEY (BankTransactionId) REFERENCES pay.BankTransaction (Id),
    CONSTRAINT FK_pay_BankStatementLine_ResolvedBy FOREIGN KEY (ResolvedBy) REFERENCES core.AppUser (Id)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_BankStatementLine_StatementId' AND object_id = OBJECT_ID(N'pay.BankStatementLine'))
    CREATE NONCLUSTERED INDEX IX_pay_BankStatementLine_StatementId ON pay.BankStatementLine (StatementId, Status) INCLUDE (Direction, Amount);
-- duplicate detection on import: same account + reference, or same account + date + amount
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_BankStatementLine_BankAccountId' AND object_id = OBJECT_ID(N'pay.BankStatementLine'))
    CREATE NONCLUSTERED INDEX IX_pay_BankStatementLine_BankAccountId ON pay.BankStatementLine (BankAccountId, TxnDate, Amount) INCLUDE (Direction, Reference);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_pay_BankStatementLine_BankTransactionId' AND object_id = OBJECT_ID(N'pay.BankStatementLine'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_pay_BankStatementLine_BankTransactionId ON pay.BankStatementLine (BankTransactionId) WHERE BankTransactionId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_BankStatementLine_ResolvedBy' AND object_id = OBJECT_ID(N'pay.BankStatementLine'))
    CREATE NONCLUSTERED INDEX IX_pay_BankStatementLine_ResolvedBy ON pay.BankStatementLine (ResolvedBy) WHERE ResolvedBy IS NOT NULL;
GO

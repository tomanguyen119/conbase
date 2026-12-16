-- V054 Period-end closing of the general ledger (kết chuyển cuối kỳ) for the financial statements B01/B02/B03-DN.
-- gl.Closing: one row per closing a company posts for a period. Its journal entries (gl.JournalEntry Kind CLOSING, SourceType GL_CLOSING,
-- SourceId = Closing.Id, one SourceKey per step) transfer project cost to cost of sales (154 → 632), offset input against output VAT
-- (33311 / 1331), record corporate income tax (8211 / 3334), close revenue and expense accounts to 911, the result to 4212 and – at year end,
-- when asked – 4212 to 4211 on the first day of the next year. Cancelling a closing posts reversal entries; nothing is ever deleted.
-- No data is written by this migration; closing only happens when a user with fin.gl.manage previews and confirms it.
-- Rollback: database/rollback/V054__gl_closing.down.sql (refuses while a closing exists).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'gl.Closing', N'U') IS NULL
CREATE TABLE gl.Closing (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_gl_Closing PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_gl_Closing_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_gl_Closing_CompanyId FOREIGN KEY REFERENCES core.Company (Id),
    PeriodFrom date NOT NULL,
    PeriodTo date NOT NULL,
    CogsAmount decimal(19,4) NOT NULL CONSTRAINT DF_gl_Closing_CogsAmount DEFAULT (0),
    VatOffsetAmount decimal(19,4) NOT NULL CONSTRAINT DF_gl_Closing_VatOffsetAmount DEFAULT (0),
    CitAmount decimal(19,4) NOT NULL CONSTRAINT DF_gl_Closing_CitAmount DEFAULT (0),
    ProfitBeforeTax decimal(19,4) NOT NULL CONSTRAINT DF_gl_Closing_ProfitBeforeTax DEFAULT (0),
    NetProfit decimal(19,4) NOT NULL CONSTRAINT DF_gl_Closing_NetProfit DEFAULT (0),
    CarryForward bit NOT NULL CONSTRAINT DF_gl_Closing_CarryForward DEFAULT (0),
    EntryCount int NOT NULL CONSTRAINT DF_gl_Closing_EntryCount DEFAULT (0),
    Status nvarchar(10) NOT NULL CONSTRAINT DF_gl_Closing_Status DEFAULT (N'POSTED'),
    Note nvarchar(500) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_gl_Closing_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_gl_Closing_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    CancelledAt datetime2(3) NULL,
    CancelledBy bigint NULL CONSTRAINT FK_gl_Closing_CancelledBy FOREIGN KEY REFERENCES core.AppUser (Id),
    CancelReason nvarchar(400) NULL,
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_gl_Closing_Period CHECK (PeriodTo >= PeriodFrom),
    CONSTRAINT CK_gl_Closing_Status CHECK (Status IN (N'POSTED', N'CANCELLED')),
    CONSTRAINT CK_gl_Closing_Cancel CHECK (Status <> N'CANCELLED' OR (CancelledAt IS NOT NULL AND CancelReason IS NOT NULL)),
    CONSTRAINT CK_gl_Closing_Amounts CHECK (CogsAmount >= 0 AND VatOffsetAmount >= 0 AND CitAmount >= 0 AND EntryCount >= 0),
    CONSTRAINT CK_gl_Closing_Carry CHECK (CarryForward = 0 OR (MONTH(PeriodTo) = 12 AND DAY(PeriodTo) = 31))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_Closing_Company' AND object_id = OBJECT_ID(N'gl.Closing'))
    CREATE NONCLUSTERED INDEX IX_gl_Closing_Company ON gl.Closing (CompanyId, PeriodTo) INCLUDE (Status);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_Closing_TenantId' AND object_id = OBJECT_ID(N'gl.Closing'))
    CREATE NONCLUSTERED INDEX IX_gl_Closing_TenantId ON gl.Closing (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_Closing_CreatedBy' AND object_id = OBJECT_ID(N'gl.Closing'))
    CREATE NONCLUSTERED INDEX IX_gl_Closing_CreatedBy ON gl.Closing (CreatedBy) WHERE CreatedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_Closing_CancelledBy' AND object_id = OBJECT_ID(N'gl.Closing'))
    CREATE NONCLUSTERED INDEX IX_gl_Closing_CancelledBy ON gl.Closing (CancelledBy) WHERE CancelledBy IS NOT NULL;
GO

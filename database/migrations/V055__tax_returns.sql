-- V055 Tax returns prepared from the application's own data (tờ khai thuế): 01/GTGT (VAT, monthly or quarterly), the quarterly corporate income
-- tax provisional calculation (TNDN_Q – there is no quarterly CIT return since TT80/2021, only the payment) and the annual 03/TNDN worksheet.
-- gl.TaxReturn: one row per return (the first return of a period has SupplementNo 0, each supplementary return the next number); status
-- DRAFT (figures recomputed on each save) → FINAL (figures frozen, what the accountant files through HTKK / the tax portal) → CANCELLED.
-- gl.TaxReturnLine: the figure of each indicator (chỉ tiêu) of a return; IsManual marks the ones the accountant typed.
-- Filing is never done by the application (no XML until the official schema is supplied). No data is written by this migration.
-- Rollback: database/rollback/V055__tax_returns.down.sql (refuses while a finalized return exists).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'gl.TaxReturn', N'U') IS NULL
CREATE TABLE gl.TaxReturn (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_gl_TaxReturn PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_gl_TaxReturn_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_gl_TaxReturn_CompanyId FOREIGN KEY REFERENCES core.Company (Id),
    FormCode nvarchar(10) NOT NULL,
    PeriodKind nchar(1) NOT NULL,
    PeriodYear int NOT NULL,
    PeriodNo int NOT NULL,
    PeriodFrom date NOT NULL,
    PeriodTo date NOT NULL,
    SupplementNo int NOT NULL CONSTRAINT DF_gl_TaxReturn_SupplementNo DEFAULT (0),
    Status nvarchar(10) NOT NULL CONSTRAINT DF_gl_TaxReturn_Status DEFAULT (N'DRAFT'),
    TaxRate decimal(5,2) NULL,
    PayableAmount decimal(19,4) NOT NULL CONSTRAINT DF_gl_TaxReturn_PayableAmount DEFAULT (0),
    CarryForwardAmount decimal(19,4) NOT NULL CONSTRAINT DF_gl_TaxReturn_CarryForwardAmount DEFAULT (0),
    Note nvarchar(500) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_gl_TaxReturn_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_gl_TaxReturn_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_gl_TaxReturn_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    FinalizedAt datetime2(3) NULL,
    FinalizedBy bigint NULL CONSTRAINT FK_gl_TaxReturn_FinalizedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    CancelledAt datetime2(3) NULL,
    CancelledBy bigint NULL CONSTRAINT FK_gl_TaxReturn_CancelledBy FOREIGN KEY REFERENCES core.AppUser (Id),
    CancelReason nvarchar(400) NULL,
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_gl_TaxReturn_Form CHECK (FormCode IN (N'01/GTGT', N'TNDN_Q', N'03/TNDN')),
    CONSTRAINT CK_gl_TaxReturn_Kind CHECK ((FormCode = N'01/GTGT' AND PeriodKind IN (N'M', N'Q')) OR (FormCode = N'TNDN_Q' AND PeriodKind = N'Q')
        OR (FormCode = N'03/TNDN' AND PeriodKind = N'Y')),
    CONSTRAINT CK_gl_TaxReturn_No CHECK ((PeriodKind = N'M' AND PeriodNo BETWEEN 1 AND 12) OR (PeriodKind = N'Q' AND PeriodNo BETWEEN 1 AND 4)
        OR (PeriodKind = N'Y' AND PeriodNo = 1)),
    CONSTRAINT CK_gl_TaxReturn_Period CHECK (PeriodTo >= PeriodFrom AND YEAR(PeriodFrom) = PeriodYear AND PeriodYear BETWEEN 2000 AND 2200),
    CONSTRAINT CK_gl_TaxReturn_Supplement CHECK (SupplementNo BETWEEN 0 AND 99),
    CONSTRAINT CK_gl_TaxReturn_Status CHECK (Status IN (N'DRAFT', N'FINAL', N'CANCELLED')),
    CONSTRAINT CK_gl_TaxReturn_Final CHECK (Status = N'DRAFT' OR FinalizedAt IS NOT NULL OR Status = N'CANCELLED'),
    CONSTRAINT CK_gl_TaxReturn_Cancel CHECK (Status <> N'CANCELLED' OR (CancelledAt IS NOT NULL AND CancelReason IS NOT NULL)),
    CONSTRAINT CK_gl_TaxReturn_Rate CHECK (TaxRate IS NULL OR (TaxRate >= 0 AND TaxRate <= 50)),
    CONSTRAINT CK_gl_TaxReturn_Amounts CHECK (PayableAmount >= 0 AND CarryForwardAmount >= 0)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_gl_TaxReturn_Period' AND object_id = OBJECT_ID(N'gl.TaxReturn'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_gl_TaxReturn_Period ON gl.TaxReturn (CompanyId, FormCode, PeriodFrom, PeriodTo, SupplementNo) WHERE Status <> N'CANCELLED';
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_TaxReturn_Company' AND object_id = OBJECT_ID(N'gl.TaxReturn'))
    CREATE NONCLUSTERED INDEX IX_gl_TaxReturn_Company ON gl.TaxReturn (CompanyId, PeriodYear, FormCode) INCLUDE (Status, PeriodTo);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_TaxReturn_TenantId' AND object_id = OBJECT_ID(N'gl.TaxReturn'))
    CREATE NONCLUSTERED INDEX IX_gl_TaxReturn_TenantId ON gl.TaxReturn (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_TaxReturn_CreatedBy' AND object_id = OBJECT_ID(N'gl.TaxReturn'))
    CREATE NONCLUSTERED INDEX IX_gl_TaxReturn_CreatedBy ON gl.TaxReturn (CreatedBy) WHERE CreatedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_TaxReturn_UpdatedBy' AND object_id = OBJECT_ID(N'gl.TaxReturn'))
    CREATE NONCLUSTERED INDEX IX_gl_TaxReturn_UpdatedBy ON gl.TaxReturn (UpdatedBy) WHERE UpdatedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_TaxReturn_FinalizedBy' AND object_id = OBJECT_ID(N'gl.TaxReturn'))
    CREATE NONCLUSTERED INDEX IX_gl_TaxReturn_FinalizedBy ON gl.TaxReturn (FinalizedBy) WHERE FinalizedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_TaxReturn_CancelledBy' AND object_id = OBJECT_ID(N'gl.TaxReturn'))
    CREATE NONCLUSTERED INDEX IX_gl_TaxReturn_CancelledBy ON gl.TaxReturn (CancelledBy) WHERE CancelledBy IS NOT NULL;
GO
IF OBJECT_ID(N'gl.TaxReturnLine', N'U') IS NULL
CREATE TABLE gl.TaxReturnLine (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_gl_TaxReturnLine PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_gl_TaxReturnLine_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    ReturnId bigint NOT NULL CONSTRAINT FK_gl_TaxReturnLine_ReturnId FOREIGN KEY REFERENCES gl.TaxReturn (Id),
    Code nvarchar(10) NOT NULL,
    Amount decimal(19,4) NOT NULL,
    IsManual bit NOT NULL CONSTRAINT DF_gl_TaxReturnLine_IsManual DEFAULT (0),
    CONSTRAINT CK_gl_TaxReturnLine_Code CHECK (LEN(Code) BETWEEN 1 AND 10 AND Code NOT LIKE N'%[^0-9A-Za-z]%')
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_gl_TaxReturnLine_Code' AND object_id = OBJECT_ID(N'gl.TaxReturnLine'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_gl_TaxReturnLine_Code ON gl.TaxReturnLine (ReturnId, Code);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_TaxReturnLine_TenantId' AND object_id = OBJECT_ID(N'gl.TaxReturnLine'))
    CREATE NONCLUSTERED INDEX IX_gl_TaxReturnLine_TenantId ON gl.TaxReturnLine (TenantId);
GO

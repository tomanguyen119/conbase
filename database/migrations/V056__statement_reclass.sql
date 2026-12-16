-- V056 Long-term reclassification for the statement of financial position (B01-DN – phân loại dài hạn).
-- The ledger does not know when a receivable, payable or loan falls due, so B01 puts every balance in the short-term line. The chief accountant
-- records, for a statement date, how much of a short-term line is long-term (due after 12 months / after the normal operating cycle); B01 then
-- moves that amount to the matching long-term line (131→211, 132→212, 135→215, 136→216, 141→241, 151→261, 311→331, 312→332, 315→333,
-- 318→336, 319→337, 320→338, 321→342). Presentation only: no journal entry, no ledger balance changes.
-- No data is written by this migration.
-- Rollback: database/rollback/V056__statement_reclass.down.sql (drops the table; the reclassifications entered are lost – statements go back to
-- short-term only).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'gl.StatementReclass', N'U') IS NULL
CREATE TABLE gl.StatementReclass (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_gl_StatementReclass PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_gl_StatementReclass_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_gl_StatementReclass_CompanyId FOREIGN KEY REFERENCES core.Company (Id),
    AsOfDate date NOT NULL,
    LineCode nvarchar(4) NOT NULL,
    Amount decimal(19,4) NOT NULL,
    Note nvarchar(300) NULL,
    UpdatedAt datetime2(3) NOT NULL CONSTRAINT DF_gl_StatementReclass_UpdatedAt DEFAULT (sysutcdatetime()),
    UpdatedBy bigint NULL CONSTRAINT FK_gl_StatementReclass_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    CONSTRAINT CK_gl_StatementReclass_Line CHECK (LineCode IN (N'131', N'132', N'135', N'136', N'141', N'151', N'311', N'312', N'315', N'318', N'319', N'320', N'321')),
    CONSTRAINT CK_gl_StatementReclass_Amount CHECK (Amount > 0 AND Amount = ROUND(Amount, 0)),
    CONSTRAINT CK_gl_StatementReclass_Date CHECK (YEAR(AsOfDate) BETWEEN 2000 AND 2200)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_gl_StatementReclass_Line' AND object_id = OBJECT_ID(N'gl.StatementReclass'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_gl_StatementReclass_Line ON gl.StatementReclass (CompanyId, AsOfDate, LineCode);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_StatementReclass_TenantId' AND object_id = OBJECT_ID(N'gl.StatementReclass'))
    CREATE NONCLUSTERED INDEX IX_gl_StatementReclass_TenantId ON gl.StatementReclass (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gl_StatementReclass_UpdatedBy' AND object_id = OBJECT_ID(N'gl.StatementReclass'))
    CREATE NONCLUSTERED INDEX IX_gl_StatementReclass_UpdatedBy ON gl.StatementReclass (UpdatedBy) WHERE UpdatedBy IS NOT NULL;
GO

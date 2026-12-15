-- 1) Project allocation of other payments (phân bổ phí ngân hàng / lãi vay / thuế / chi khác cho dự án):
--   * pay.CashVoucherAllocation: parts of a posted payment voucher (phiếu chi khác) charged to projects, with an optional cost code. Each part is
--     posted to the project ledger as COST INCURRED + SETTLED (source CASH_VOUCHER, source line = the allocation). Re-allocating reverses the earlier
--     postings and posts the new ones; cancelling the voucher reverses them. The rest of the voucher stays a company-level cost.
-- 2) Cash count (biên bản kiểm kê quỹ, mẫu 08a-TT):
--   * pay.CashCount: one count of a cash fund at a date – book balance at the end of that date (computed by the application), counted amount,
--     team, reason for the difference and conclusion; a difference is settled by an other receipt / payment voucher (SettlementVoucherId).
--   * pay.CashCountLine: notes / coins counted (denomination × quantity).
-- Only new tables: no existing row is modified.
-- Rollback: database/rollback/V044__cash_allocation_count.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'pay.CashVoucherAllocation', N'U') IS NULL
CREATE TABLE pay.CashVoucherAllocation (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_pay_CashVoucherAllocation PRIMARY KEY CLUSTERED,
    VoucherId bigint NOT NULL,
    ProjectId bigint NOT NULL,
    CostCodeId bigint NULL,
    Amount decimal(19,4) NOT NULL,
    Note nvarchar(500) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_pay_CashVoucherAllocation_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL,
    CONSTRAINT CK_pay_CashVoucherAllocation_Amount CHECK (Amount > 0),
    CONSTRAINT FK_pay_CashVoucherAllocation_VoucherId FOREIGN KEY (VoucherId) REFERENCES pay.CashVoucher (Id),
    CONSTRAINT FK_pay_CashVoucherAllocation_ProjectId FOREIGN KEY (ProjectId) REFERENCES prj.Project (Id),
    CONSTRAINT FK_pay_CashVoucherAllocation_CostCodeId FOREIGN KEY (CostCodeId) REFERENCES est.CostCode (Id),
    CONSTRAINT FK_pay_CashVoucherAllocation_CreatedBy FOREIGN KEY (CreatedBy) REFERENCES core.AppUser (Id)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_CashVoucherAllocation_VoucherId' AND object_id = OBJECT_ID(N'pay.CashVoucherAllocation'))
    CREATE NONCLUSTERED INDEX IX_pay_CashVoucherAllocation_VoucherId ON pay.CashVoucherAllocation (VoucherId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_CashVoucherAllocation_ProjectId' AND object_id = OBJECT_ID(N'pay.CashVoucherAllocation'))
    CREATE NONCLUSTERED INDEX IX_pay_CashVoucherAllocation_ProjectId ON pay.CashVoucherAllocation (ProjectId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_CashVoucherAllocation_CostCodeId' AND object_id = OBJECT_ID(N'pay.CashVoucherAllocation'))
    CREATE NONCLUSTERED INDEX IX_pay_CashVoucherAllocation_CostCodeId ON pay.CashVoucherAllocation (CostCodeId) WHERE CostCodeId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_CashVoucherAllocation_CreatedBy' AND object_id = OBJECT_ID(N'pay.CashVoucherAllocation'))
    CREATE NONCLUSTERED INDEX IX_pay_CashVoucherAllocation_CreatedBy ON pay.CashVoucherAllocation (CreatedBy) WHERE CreatedBy IS NOT NULL;
GO
IF OBJECT_ID(N'pay.CashCount', N'U') IS NULL
CREATE TABLE pay.CashCount (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_pay_CashCount PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL,
    CompanyId bigint NOT NULL,
    CountNo nvarchar(50) NOT NULL,
    BankAccountId bigint NOT NULL,
    CountDate date NOT NULL,
    BookBalance decimal(19,4) NOT NULL,
    ActualAmount decimal(19,4) NOT NULL,
    Difference AS (ActualAmount - BookBalance) PERSISTED,
    Members nvarchar(1000) NULL,
    CashierName nvarchar(255) NULL,
    Reason nvarchar(1000) NULL,
    Conclusion nvarchar(1000) NULL,
    SettlementVoucherId bigint NULL,
    Status nvarchar(20) NOT NULL CONSTRAINT DF_pay_CashCount_Status DEFAULT (N'RECORDED'),
    CancelReason nvarchar(1000) NULL,
    CancelledAt datetime2(3) NULL,
    CancelledBy bigint NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_pay_CashCount_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL,
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL,
    IsDeleted bit NOT NULL CONSTRAINT DF_pay_CashCount_IsDeleted DEFAULT (0),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_pay_CashCount_Status CHECK (Status IN (N'RECORDED', N'CANCELLED')),
    CONSTRAINT CK_pay_CashCount_Actual CHECK (ActualAmount >= 0),
    CONSTRAINT CK_pay_CashCount_Cancel CHECK (Status <> N'CANCELLED' OR (CancelReason IS NOT NULL AND CancelledAt IS NOT NULL)),
    CONSTRAINT FK_pay_CashCount_TenantId FOREIGN KEY (TenantId) REFERENCES core.Tenant (Id),
    CONSTRAINT FK_pay_CashCount_CompanyId FOREIGN KEY (CompanyId) REFERENCES core.Company (Id),
    CONSTRAINT FK_pay_CashCount_BankAccountId FOREIGN KEY (BankAccountId) REFERENCES pay.BankAccount (Id),
    CONSTRAINT FK_pay_CashCount_SettlementVoucherId FOREIGN KEY (SettlementVoucherId) REFERENCES pay.CashVoucher (Id),
    CONSTRAINT FK_pay_CashCount_CancelledBy FOREIGN KEY (CancelledBy) REFERENCES core.AppUser (Id),
    CONSTRAINT FK_pay_CashCount_CreatedBy FOREIGN KEY (CreatedBy) REFERENCES core.AppUser (Id),
    CONSTRAINT FK_pay_CashCount_UpdatedBy FOREIGN KEY (UpdatedBy) REFERENCES core.AppUser (Id)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_pay_CashCount_No' AND object_id = OBJECT_ID(N'pay.CashCount'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_pay_CashCount_No ON pay.CashCount (CompanyId, CountNo);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_CashCount_List' AND object_id = OBJECT_ID(N'pay.CashCount'))
    CREATE NONCLUSTERED INDEX IX_pay_CashCount_List ON pay.CashCount (TenantId, CompanyId, CountDate DESC) INCLUDE (Status, BankAccountId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_CashCount_BankAccountId' AND object_id = OBJECT_ID(N'pay.CashCount'))
    CREATE NONCLUSTERED INDEX IX_pay_CashCount_BankAccountId ON pay.CashCount (BankAccountId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_CashCount_CompanyId' AND object_id = OBJECT_ID(N'pay.CashCount'))
    CREATE NONCLUSTERED INDEX IX_pay_CashCount_CompanyId ON pay.CashCount (CompanyId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_pay_CashCount_SettlementVoucherId' AND object_id = OBJECT_ID(N'pay.CashCount'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_pay_CashCount_SettlementVoucherId ON pay.CashCount (SettlementVoucherId) WHERE SettlementVoucherId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_CashCount_CancelledBy' AND object_id = OBJECT_ID(N'pay.CashCount'))
    CREATE NONCLUSTERED INDEX IX_pay_CashCount_CancelledBy ON pay.CashCount (CancelledBy) WHERE CancelledBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_CashCount_CreatedBy' AND object_id = OBJECT_ID(N'pay.CashCount'))
    CREATE NONCLUSTERED INDEX IX_pay_CashCount_CreatedBy ON pay.CashCount (CreatedBy) WHERE CreatedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_CashCount_UpdatedBy' AND object_id = OBJECT_ID(N'pay.CashCount'))
    CREATE NONCLUSTERED INDEX IX_pay_CashCount_UpdatedBy ON pay.CashCount (UpdatedBy) WHERE UpdatedBy IS NOT NULL;
GO
IF OBJECT_ID(N'pay.CashCountLine', N'U') IS NULL
CREATE TABLE pay.CashCountLine (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_pay_CashCountLine PRIMARY KEY CLUSTERED,
    CountId bigint NOT NULL,
    Denomination decimal(19,4) NOT NULL,
    Quantity int NOT NULL,
    CONSTRAINT CK_pay_CashCountLine_Denomination CHECK (Denomination > 0),
    CONSTRAINT CK_pay_CashCountLine_Quantity CHECK (Quantity >= 0),
    CONSTRAINT FK_pay_CashCountLine_CountId FOREIGN KEY (CountId) REFERENCES pay.CashCount (Id)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_pay_CashCountLine_Denomination' AND object_id = OBJECT_ID(N'pay.CashCountLine'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_pay_CashCountLine_Denomination ON pay.CashCountLine (CountId, Denomination);
GO

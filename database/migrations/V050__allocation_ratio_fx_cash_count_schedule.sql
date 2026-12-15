-- V050
-- 1) Allocation by ratio (phân bổ theo tỷ lệ) of an other payment to projects: the voucher keeps the basis the user chose (entered percentages,
--    project cost or revenue incurred in a period, contract value) and each allocation line its ratio. Amounts and ledger postings are unchanged
--    in kind: the proposal is computed by the application and saved through the existing allocation (V044).
--      * pay.CashVoucher: AllocationBasis, AllocationFrom, AllocationTo.
--      * pay.CashVoucherAllocation: Ratio.
-- 2) Foreign currency cash count (bảng kiểm kê quỹ ngoại tệ, mẫu 08b-TT): pay.CashCount keeps the fund's currency and, for a foreign currency,
--    the exchange rate used to show the VND equivalent. Existing counts get the currency of their fund.
-- 3) Periodic cash counts (nhắc lịch kiểm kê định kỳ): pay.CashCountSchedule – per cash fund a frequency (month / quarter / year end), the person
--    in charge and the last reminder sent. Reminders are notifications only; nothing is counted or posted automatically.
-- Existing rows keep their values (new columns are NULL or defaulted). Rollback: database/rollback/V050__allocation_ratio_fx_cash_count_schedule.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH('pay.CashVoucher', 'AllocationBasis') IS NULL
    ALTER TABLE pay.CashVoucher ADD AllocationBasis nvarchar(20) NULL, AllocationFrom date NULL, AllocationTo date NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_pay_CashVoucher_AllocationBasis')
    ALTER TABLE pay.CashVoucher ADD CONSTRAINT CK_pay_CashVoucher_AllocationBasis
        CHECK (AllocationBasis IS NULL OR AllocationBasis IN (N'MANUAL', N'PERCENT', N'COST', N'REVENUE', N'CONTRACT_VALUE'));
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_pay_CashVoucher_AllocationPeriod')
    ALTER TABLE pay.CashVoucher ADD CONSTRAINT CK_pay_CashVoucher_AllocationPeriod
        CHECK ((AllocationFrom IS NULL AND AllocationTo IS NULL) OR (AllocationFrom IS NOT NULL AND AllocationTo IS NOT NULL AND AllocationTo >= AllocationFrom));
GO
IF COL_LENGTH('pay.CashVoucherAllocation', 'Ratio') IS NULL
    ALTER TABLE pay.CashVoucherAllocation ADD Ratio decimal(9,6) NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_pay_CashVoucherAllocation_Ratio')
    ALTER TABLE pay.CashVoucherAllocation ADD CONSTRAINT CK_pay_CashVoucherAllocation_Ratio CHECK (Ratio IS NULL OR (Ratio > 0 AND Ratio <= 1));
GO
IF COL_LENGTH('pay.CashCount', 'CurrencyCode') IS NULL
    ALTER TABLE pay.CashCount ADD CurrencyCode nvarchar(3) NOT NULL CONSTRAINT DF_pay_CashCount_CurrencyCode DEFAULT (N'VND'), ExchangeRate decimal(19,6) NULL;
GO
UPDATE c SET CurrencyCode = cur.CurrencyCode
FROM pay.CashCount c JOIN pay.BankAccount b ON b.Id = c.BankAccountId JOIN core.Currency cur ON cur.Id = b.CurrencyId
WHERE c.CurrencyCode <> cur.CurrencyCode;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_pay_CashCount_ExchangeRate')
    ALTER TABLE pay.CashCount ADD CONSTRAINT CK_pay_CashCount_ExchangeRate
        CHECK (ExchangeRate IS NULL OR (ExchangeRate > 0 AND CurrencyCode <> N'VND'));
GO
IF OBJECT_ID(N'pay.CashCountSchedule', N'U') IS NULL
CREATE TABLE pay.CashCountSchedule (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_pay_CashCountSchedule PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL,
    CompanyId bigint NOT NULL,
    BankAccountId bigint NOT NULL,
    Frequency nvarchar(20) NOT NULL,
    ResponsibleUserId bigint NULL,
    IsActive bit NOT NULL CONSTRAINT DF_pay_CashCountSchedule_IsActive DEFAULT (1),
    EffectiveFrom date NOT NULL,
    LastReminderPeriodEnd date NULL,
    LastReminderStage nvarchar(10) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_pay_CashCountSchedule_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL,
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL,
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_pay_CashCountSchedule_Frequency CHECK (Frequency IN (N'MONTHLY', N'QUARTERLY', N'YEARLY')),
    CONSTRAINT CK_pay_CashCountSchedule_Stage CHECK (LastReminderStage IS NULL OR LastReminderStage IN (N'DUE', N'OVERDUE')),
    CONSTRAINT FK_pay_CashCountSchedule_TenantId FOREIGN KEY (TenantId) REFERENCES core.Tenant (Id),
    CONSTRAINT FK_pay_CashCountSchedule_CompanyId FOREIGN KEY (CompanyId) REFERENCES core.Company (Id),
    CONSTRAINT FK_pay_CashCountSchedule_BankAccountId FOREIGN KEY (BankAccountId) REFERENCES pay.BankAccount (Id),
    CONSTRAINT FK_pay_CashCountSchedule_ResponsibleUserId FOREIGN KEY (ResponsibleUserId) REFERENCES core.AppUser (Id),
    CONSTRAINT FK_pay_CashCountSchedule_CreatedBy FOREIGN KEY (CreatedBy) REFERENCES core.AppUser (Id),
    CONSTRAINT FK_pay_CashCountSchedule_UpdatedBy FOREIGN KEY (UpdatedBy) REFERENCES core.AppUser (Id)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_pay_CashCountSchedule_BankAccountId' AND object_id = OBJECT_ID(N'pay.CashCountSchedule'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_pay_CashCountSchedule_BankAccountId ON pay.CashCountSchedule (BankAccountId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_CashCountSchedule_Active' AND object_id = OBJECT_ID(N'pay.CashCountSchedule'))
    CREATE NONCLUSTERED INDEX IX_pay_CashCountSchedule_Active ON pay.CashCountSchedule (TenantId, CompanyId) WHERE IsActive = 1;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_CashCountSchedule_CompanyId' AND object_id = OBJECT_ID(N'pay.CashCountSchedule'))
    CREATE NONCLUSTERED INDEX IX_pay_CashCountSchedule_CompanyId ON pay.CashCountSchedule (CompanyId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_CashCountSchedule_ResponsibleUserId' AND object_id = OBJECT_ID(N'pay.CashCountSchedule'))
    CREATE NONCLUSTERED INDEX IX_pay_CashCountSchedule_ResponsibleUserId ON pay.CashCountSchedule (ResponsibleUserId) WHERE ResponsibleUserId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_CashCountSchedule_CreatedBy' AND object_id = OBJECT_ID(N'pay.CashCountSchedule'))
    CREATE NONCLUSTERED INDEX IX_pay_CashCountSchedule_CreatedBy ON pay.CashCountSchedule (CreatedBy) WHERE CreatedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_CashCountSchedule_UpdatedBy' AND object_id = OBJECT_ID(N'pay.CashCountSchedule'))
    CREATE NONCLUSTERED INDEX IX_pay_CashCountSchedule_UpdatedBy ON pay.CashCountSchedule (UpdatedBy) WHERE UpdatedBy IS NOT NULL;
GO

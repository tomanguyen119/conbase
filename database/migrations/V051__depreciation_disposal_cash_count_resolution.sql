-- V051
-- 1) Periodic depreciation (trích khấu hao theo kỳ): eqp.DepreciationRun – one posted run per company and fiscal period. The existing (unused)
--    eqp.Depreciation keeps one row per asset and run (amount of the period, accumulated after it); eqp.DepreciationAllocation splits an asset's
--    amount over the projects it was assigned to in the period (by days). With "post to projects" each split is a project cost (fin.ProjectLedger
--    COST INCURRED, source EQUIPMENT_DEPRECIATION, source = the run, source line = the allocation). Cancelling a run reverses those postings and
--    keeps its rows for history (only posted runs count).
--      * eqp.Depreciation: RunId; the unique key (EquipmentId, FiscalPeriodId) becomes (RunId, EquipmentId) so a cancelled run can be redone.
-- 2) Disposal money (tiền thanh lý): pay.CashVoucher.EquipmentDisposalId – the other receipt (ASSET_SALE) that collects the proceeds of a disposal,
--    or the other payment (OTHER_OUT) of its cost.
-- 3) Asset count follow-up (xử lý chênh lệch kiểm kê tài sản): eqp.AssetCountLine keeps how a difference was handled (transfer, condition, disposal
--    as lost, or no action with a note) – the asset itself is changed by the usual equipment actions.
-- Existing rows keep their values (new columns are NULL). Rollback: database/rollback/V051__depreciation_disposal_cash_count_resolution.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'eqp.DepreciationRun', N'U') IS NULL
CREATE TABLE eqp.DepreciationRun (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_eqp_DepreciationRun PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL,
    CompanyId bigint NOT NULL,
    FiscalPeriodId bigint NOT NULL,
    PostToProjects bit NOT NULL CONSTRAINT DF_eqp_DepreciationRun_PostToProjects DEFAULT (0),
    AssetCount int NOT NULL,
    TotalAmount decimal(19,4) NOT NULL,
    ProjectAmount decimal(19,4) NOT NULL CONSTRAINT DF_eqp_DepreciationRun_ProjectAmount DEFAULT (0),
    Status nvarchar(20) NOT NULL CONSTRAINT DF_eqp_DepreciationRun_Status DEFAULT (N'POSTED'),
    Note nvarchar(500) NULL,
    CancelReason nvarchar(1000) NULL,
    CancelledAt datetime2(3) NULL,
    CancelledBy bigint NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_eqp_DepreciationRun_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL,
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_eqp_DepreciationRun_Status CHECK (Status IN (N'POSTED', N'CANCELLED')),
    CONSTRAINT CK_eqp_DepreciationRun_Amounts CHECK (AssetCount >= 0 AND TotalAmount >= 0 AND ProjectAmount >= 0 AND ProjectAmount <= TotalAmount),
    CONSTRAINT CK_eqp_DepreciationRun_Cancel CHECK (Status <> N'CANCELLED' OR (CancelReason IS NOT NULL AND CancelledAt IS NOT NULL)),
    CONSTRAINT FK_eqp_DepreciationRun_TenantId FOREIGN KEY (TenantId) REFERENCES core.Tenant (Id),
    CONSTRAINT FK_eqp_DepreciationRun_CompanyId FOREIGN KEY (CompanyId) REFERENCES core.Company (Id),
    CONSTRAINT FK_eqp_DepreciationRun_FiscalPeriodId FOREIGN KEY (FiscalPeriodId) REFERENCES core.FiscalPeriod (Id),
    CONSTRAINT FK_eqp_DepreciationRun_CancelledBy FOREIGN KEY (CancelledBy) REFERENCES core.AppUser (Id),
    CONSTRAINT FK_eqp_DepreciationRun_CreatedBy FOREIGN KEY (CreatedBy) REFERENCES core.AppUser (Id)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_eqp_DepreciationRun_Posted' AND object_id = OBJECT_ID(N'eqp.DepreciationRun'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_eqp_DepreciationRun_Posted ON eqp.DepreciationRun (CompanyId, FiscalPeriodId) WHERE Status = N'POSTED';
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_DepreciationRun_TenantId' AND object_id = OBJECT_ID(N'eqp.DepreciationRun'))
    CREATE NONCLUSTERED INDEX IX_eqp_DepreciationRun_TenantId ON eqp.DepreciationRun (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_DepreciationRun_FiscalPeriodId' AND object_id = OBJECT_ID(N'eqp.DepreciationRun'))
    CREATE NONCLUSTERED INDEX IX_eqp_DepreciationRun_FiscalPeriodId ON eqp.DepreciationRun (FiscalPeriodId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_DepreciationRun_CancelledBy' AND object_id = OBJECT_ID(N'eqp.DepreciationRun'))
    CREATE NONCLUSTERED INDEX IX_eqp_DepreciationRun_CancelledBy ON eqp.DepreciationRun (CancelledBy) WHERE CancelledBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_DepreciationRun_CreatedBy' AND object_id = OBJECT_ID(N'eqp.DepreciationRun'))
    CREATE NONCLUSTERED INDEX IX_eqp_DepreciationRun_CreatedBy ON eqp.DepreciationRun (CreatedBy) WHERE CreatedBy IS NOT NULL;
GO
IF COL_LENGTH('eqp.Depreciation', 'RunId') IS NULL
    ALTER TABLE eqp.Depreciation ADD RunId bigint NULL CONSTRAINT FK_eqp_Depreciation_RunId FOREIGN KEY REFERENCES eqp.DepreciationRun (Id);
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_eqp_Depreciation_1' AND object_id = OBJECT_ID(N'eqp.Depreciation'))
    DROP INDEX UX_eqp_Depreciation_1 ON eqp.Depreciation;
-- rows written before V051 (none are written by the application) keep one row per asset and period
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_eqp_Depreciation_Legacy' AND object_id = OBJECT_ID(N'eqp.Depreciation'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_eqp_Depreciation_Legacy ON eqp.Depreciation (EquipmentId, FiscalPeriodId) WHERE RunId IS NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_eqp_Depreciation_Run' AND object_id = OBJECT_ID(N'eqp.Depreciation'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_eqp_Depreciation_Run ON eqp.Depreciation (RunId, EquipmentId) WHERE RunId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_Depreciation_EquipmentId' AND object_id = OBJECT_ID(N'eqp.Depreciation'))
    CREATE NONCLUSTERED INDEX IX_eqp_Depreciation_EquipmentId ON eqp.Depreciation (EquipmentId) INCLUDE (RunId, Amount);
GO
IF OBJECT_ID(N'eqp.DepreciationAllocation', N'U') IS NULL
CREATE TABLE eqp.DepreciationAllocation (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_eqp_DepreciationAllocation PRIMARY KEY CLUSTERED,
    DepreciationId bigint NOT NULL,
    ProjectId bigint NOT NULL,
    Days int NOT NULL,
    Amount decimal(19,4) NOT NULL,
    CONSTRAINT CK_eqp_DepreciationAllocation_Values CHECK (Days > 0 AND Amount > 0),
    CONSTRAINT FK_eqp_DepreciationAllocation_DepreciationId FOREIGN KEY (DepreciationId) REFERENCES eqp.Depreciation (Id),
    CONSTRAINT FK_eqp_DepreciationAllocation_ProjectId FOREIGN KEY (ProjectId) REFERENCES prj.Project (Id)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_eqp_DepreciationAllocation_Project' AND object_id = OBJECT_ID(N'eqp.DepreciationAllocation'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_eqp_DepreciationAllocation_Project ON eqp.DepreciationAllocation (DepreciationId, ProjectId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_DepreciationAllocation_ProjectId' AND object_id = OBJECT_ID(N'eqp.DepreciationAllocation'))
    CREATE NONCLUSTERED INDEX IX_eqp_DepreciationAllocation_ProjectId ON eqp.DepreciationAllocation (ProjectId);
GO
IF COL_LENGTH('pay.CashVoucher', 'EquipmentDisposalId') IS NULL
    ALTER TABLE pay.CashVoucher ADD EquipmentDisposalId bigint NULL CONSTRAINT FK_pay_CashVoucher_EquipmentDisposalId FOREIGN KEY REFERENCES eqp.Disposal (Id);
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_pay_CashVoucher_Disposal')
    ALTER TABLE pay.CashVoucher ADD CONSTRAINT CK_pay_CashVoucher_Disposal
        CHECK (EquipmentDisposalId IS NULL OR (Direction = N'IN' AND Category = N'ASSET_SALE') OR (Direction = N'OUT' AND Category = N'OTHER_OUT'));
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_CashVoucher_EquipmentDisposalId' AND object_id = OBJECT_ID(N'pay.CashVoucher'))
    CREATE NONCLUSTERED INDEX IX_pay_CashVoucher_EquipmentDisposalId ON pay.CashVoucher (EquipmentDisposalId) WHERE EquipmentDisposalId IS NOT NULL;
GO
IF COL_LENGTH('eqp.AssetCountLine', 'ResolvedAction') IS NULL
    ALTER TABLE eqp.AssetCountLine ADD ResolvedAction nvarchar(20) NULL, ResolutionNote nvarchar(500) NULL, ResolvedAt datetime2(3) NULL,
        ResolvedBy bigint NULL CONSTRAINT FK_eqp_AssetCountLine_ResolvedBy FOREIGN KEY REFERENCES core.AppUser (Id);
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_eqp_AssetCountLine_Resolved')
    ALTER TABLE eqp.AssetCountLine ADD CONSTRAINT CK_eqp_AssetCountLine_Resolved
        CHECK ((ResolvedAction IS NULL AND ResolvedAt IS NULL) OR
               (ResolvedAction IN (N'TRANSFER', N'CONDITION', N'DISPOSE', N'NO_ACTION') AND ResolvedAt IS NOT NULL AND Result IS NOT NULL));
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_AssetCountLine_ResolvedBy' AND object_id = OBJECT_ID(N'eqp.AssetCountLine'))
    CREATE NONCLUSTERED INDEX IX_eqp_AssetCountLine_ResolvedBy ON eqp.AssetCountLine (ResolvedBy) WHERE ResolvedBy IS NOT NULL;
GO

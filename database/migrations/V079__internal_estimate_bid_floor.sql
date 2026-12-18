-- V079: internal construction estimate taken from the contract estimate, planned margin; tender pricing commercial discount and internal bid floor
-- (docs/19 §5.8, giai đoạn 6).
--   est.Boq.ContractBoqId / est.BoqItem.ContractItemId: an INTERNAL estimate (BoqType CONSTRUCTION) copied from a contract estimate version keeps the
--     contract BOQ version and, per line, the contract line it came from (references only, no FK: the contract estimate is never changed by the copy
--     and its draft lines stay editable). New versions of the internal estimate keep both references.
--   est.Boq.TargetCost: the target cost set by the estimator for an internal estimate (null = none).
--   tnd.PricingScenario.CommercialDiscountPct / DiscountAmount: commercial discount on the price before VAT; profit and margin are after the discount.
--   tnd.BidFloor: internal floor price of a tender package (FLOOR) and exceptions to it (EXCEPTION: the lowest price allowed below the floor). Requested
--     by one person, approved or rejected by another with tnd.bidfloor.approve. A price below the approved floor cannot be sent to price approval without
--     an approved exception covering it. Amounts are VAT-inclusive, like the bid price of a price revision.
-- No existing figure changes: the new columns are null / 0 on existing rows (discount 0 = previous computation).
-- Rollback: database/rollback/V079__internal_estimate_bid_floor.down.sql (refused while any of these is used).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF COL_LENGTH(N'est.Boq', N'ContractBoqId') IS NULL ALTER TABLE est.Boq ADD ContractBoqId bigint NULL;
IF COL_LENGTH(N'est.Boq', N'TargetCost') IS NULL ALTER TABLE est.Boq ADD TargetCost decimal(19,4) NULL;
IF COL_LENGTH(N'est.BoqItem', N'ContractItemId') IS NULL ALTER TABLE est.BoqItem ADD ContractItemId bigint NULL;
GO
IF OBJECT_ID(N'est.CK_est_Boq_TargetCost', N'C') IS NULL
    ALTER TABLE est.Boq ADD CONSTRAINT CK_est_Boq_TargetCost CHECK (TargetCost IS NULL OR TargetCost >= 0);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_Boq_ContractBoqId' AND object_id = OBJECT_ID(N'est.Boq'))
    CREATE NONCLUSTERED INDEX IX_est_Boq_ContractBoqId ON est.Boq (ContractBoqId) WHERE ContractBoqId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_BoqItem_ContractItemId' AND object_id = OBJECT_ID(N'est.BoqItem'))
    CREATE NONCLUSTERED INDEX IX_est_BoqItem_ContractItemId ON est.BoqItem (ContractItemId) WHERE ContractItemId IS NOT NULL;
GO

IF COL_LENGTH(N'tnd.PricingScenario', N'CommercialDiscountPct') IS NULL
    ALTER TABLE tnd.PricingScenario ADD CommercialDiscountPct decimal(9,4) NOT NULL CONSTRAINT DF_tnd_PricingScenario_CommercialDiscountPct DEFAULT (0);
IF COL_LENGTH(N'tnd.PricingScenario', N'DiscountAmount') IS NULL
    ALTER TABLE tnd.PricingScenario ADD DiscountAmount decimal(19,4) NOT NULL CONSTRAINT DF_tnd_PricingScenario_DiscountAmount DEFAULT (0);
GO
IF OBJECT_ID(N'tnd.CK_tnd_PricingScenario_Discount', N'C') IS NULL
    ALTER TABLE tnd.PricingScenario ADD CONSTRAINT CK_tnd_PricingScenario_Discount CHECK (CommercialDiscountPct BETWEEN 0 AND 50 AND DiscountAmount >= 0);
GO

IF OBJECT_ID(N'tnd.BidFloor', N'U') IS NULL
CREATE TABLE tnd.BidFloor (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_tnd_BidFloor PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_tnd_BidFloor_TenantId REFERENCES core.Tenant (Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_tnd_BidFloor_CompanyId REFERENCES core.Company (Id),
    TenderPackageId bigint NOT NULL CONSTRAINT FK_tnd_BidFloor_TenderPackageId REFERENCES tnd.TenderPackage (Id),
    Kind nvarchar(10) NOT NULL,
    FloorId bigint NULL CONSTRAINT FK_tnd_BidFloor_FloorId REFERENCES tnd.BidFloor (Id),
    Amount decimal(19,4) NOT NULL,
    Basis nvarchar(1000) NOT NULL,
    ScenarioId bigint NULL CONSTRAINT FK_tnd_BidFloor_ScenarioId REFERENCES tnd.PricingScenario (Id),
    Status nvarchar(20) NOT NULL CONSTRAINT DF_tnd_BidFloor_Status DEFAULT (N'PENDING'),
    RequestedBy bigint NOT NULL CONSTRAINT FK_tnd_BidFloor_RequestedBy REFERENCES core.AppUser (Id),
    RequestedAt datetime2(3) NOT NULL CONSTRAINT DF_tnd_BidFloor_RequestedAt DEFAULT (sysutcdatetime()),
    DecidedBy bigint NULL CONSTRAINT FK_tnd_BidFloor_DecidedBy REFERENCES core.AppUser (Id),
    DecidedAt datetime2(3) NULL,
    DecisionNote nvarchar(1000) NULL,
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_tnd_BidFloor_Kind CHECK ((Kind = N'FLOOR' AND FloorId IS NULL) OR (Kind = N'EXCEPTION' AND FloorId IS NOT NULL)),
    CONSTRAINT CK_tnd_BidFloor_Amount CHECK (Amount > 0),
    CONSTRAINT CK_tnd_BidFloor_Status CHECK (Status IN (N'PENDING', N'APPROVED', N'REJECTED', N'SUPERSEDED', N'CANCELLED')),
    -- four eyes: the person who asked does not decide
    CONSTRAINT CK_tnd_BidFloor_Decision CHECK (
        (Status = N'PENDING' AND DecidedBy IS NULL AND DecidedAt IS NULL)
        OR (Status = N'CANCELLED')
        OR (Status IN (N'APPROVED', N'REJECTED', N'SUPERSEDED') AND DecidedBy IS NOT NULL AND DecidedAt IS NOT NULL AND DecidedBy <> RequestedBy))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_tnd_BidFloor_Package' AND object_id = OBJECT_ID(N'tnd.BidFloor'))
    CREATE NONCLUSTERED INDEX IX_tnd_BidFloor_Package ON tnd.BidFloor (TenderPackageId, Kind, Status);
-- one floor in force and one floor request waiting per package
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_tnd_BidFloor_Approved' AND object_id = OBJECT_ID(N'tnd.BidFloor'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_tnd_BidFloor_Approved ON tnd.BidFloor (TenderPackageId) WHERE Kind = N'FLOOR' AND Status = N'APPROVED';
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_tnd_BidFloor_Pending' AND object_id = OBJECT_ID(N'tnd.BidFloor'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_tnd_BidFloor_Pending ON tnd.BidFloor (TenderPackageId) WHERE Kind = N'FLOOR' AND Status = N'PENDING';
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_tnd_BidFloor_TenantId' AND object_id = OBJECT_ID(N'tnd.BidFloor'))
    CREATE NONCLUSTERED INDEX IX_tnd_BidFloor_TenantId ON tnd.BidFloor (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_tnd_BidFloor_CompanyId' AND object_id = OBJECT_ID(N'tnd.BidFloor'))
    CREATE NONCLUSTERED INDEX IX_tnd_BidFloor_CompanyId ON tnd.BidFloor (CompanyId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_tnd_BidFloor_FloorId' AND object_id = OBJECT_ID(N'tnd.BidFloor'))
    CREATE NONCLUSTERED INDEX IX_tnd_BidFloor_FloorId ON tnd.BidFloor (FloorId) WHERE FloorId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_tnd_BidFloor_ScenarioId' AND object_id = OBJECT_ID(N'tnd.BidFloor'))
    CREATE NONCLUSTERED INDEX IX_tnd_BidFloor_ScenarioId ON tnd.BidFloor (ScenarioId) WHERE ScenarioId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_tnd_BidFloor_RequestedBy' AND object_id = OBJECT_ID(N'tnd.BidFloor'))
    CREATE NONCLUSTERED INDEX IX_tnd_BidFloor_RequestedBy ON tnd.BidFloor (RequestedBy);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_tnd_BidFloor_DecidedBy' AND object_id = OBJECT_ID(N'tnd.BidFloor'))
    CREATE NONCLUSTERED INDEX IX_tnd_BidFloor_DecidedBy ON tnd.BidFloor (DecidedBy) WHERE DecidedBy IS NOT NULL;
GO

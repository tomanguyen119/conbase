-- Procurement: purchase plan with buyer assignment, framework (price-list) supply contracts, delivery warehouse of purchase orders.
--   pur.PurchasePlan / pur.PurchasePlanLine (created in V002, unused until now) get the columns of a buyer-assignment plan:
--     each line is one approved purchase-request line handed to a buyer with a sourcing method (RFQ / FRAMEWORK / DIRECT).
--     Status gains CANCELLED (DRAFT -> APPROVED "issued to buyers" -> CLOSED, or CANCELLED).
--   pur.BuyerRule: default buyer per material category (suggestion only, the plan can override it).
--   ctr.Contract.IsFramework / FrameworkCeiling + ctr.ContractPriceItem: a SUPPLY contract signed as a price list ("hợp đồng nguyên tắc").
--     A framework contract carries no value of its own (OriginalValue = 0, nothing posted to the ledger); purchase orders that reference it
--     (pur.PurchaseOrder.ContractId, existing column) take its prices and are the commitments.
--   pur.PurchaseOrder.DeliveryWarehouseId (existing column) is now filled by the application; nothing else changes in that table.
-- Every new column is NULL or has a default: no existing row is modified.
-- Rollback: database/rollback/V032__procurement_plan_framework.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON; -- filtered indexes below
GO
-- ---- purchase plan -------------------------------------------------------------------------------------------------------
IF COL_LENGTH(N'pur.PurchasePlan', N'Title') IS NULL ALTER TABLE pur.PurchasePlan ADD Title nvarchar(255) NULL;
IF COL_LENGTH(N'pur.PurchasePlan', N'Note') IS NULL ALTER TABLE pur.PurchasePlan ADD Note nvarchar(1000) NULL;
IF COL_LENGTH(N'pur.PurchasePlan', N'IssuedAt') IS NULL ALTER TABLE pur.PurchasePlan ADD IssuedAt datetime2(3) NULL;
IF COL_LENGTH(N'pur.PurchasePlan', N'IssuedBy') IS NULL
    ALTER TABLE pur.PurchasePlan ADD IssuedBy bigint NULL CONSTRAINT FK_pur_PurchasePlan_IssuedBy FOREIGN KEY REFERENCES core.AppUser (Id);
GO
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_pur_PurchasePlan_Status'
           AND definition NOT LIKE N'%CANCELLED%')
    ALTER TABLE pur.PurchasePlan DROP CONSTRAINT CK_pur_PurchasePlan_Status;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_pur_PurchasePlan_Status')
    ALTER TABLE pur.PurchasePlan ADD CONSTRAINT CK_pur_PurchasePlan_Status CHECK ([Status] IN (N'DRAFT', N'APPROVED', N'CLOSED', N'CANCELLED'));
GO
IF COL_LENGTH(N'pur.PurchasePlanLine', N'LineNo') IS NULL ALTER TABLE pur.PurchasePlanLine ADD [LineNo] int NULL;
IF COL_LENGTH(N'pur.PurchasePlanLine', N'PrLineId') IS NULL
    ALTER TABLE pur.PurchasePlanLine ADD PrLineId bigint NULL CONSTRAINT FK_pur_PurchasePlanLine_PrLineId FOREIGN KEY REFERENCES pur.PurchaseRequestLine (Id);
IF COL_LENGTH(N'pur.PurchasePlanLine', N'BuyerUserId') IS NULL
    ALTER TABLE pur.PurchasePlanLine ADD BuyerUserId bigint NULL CONSTRAINT FK_pur_PurchasePlanLine_BuyerUserId FOREIGN KEY REFERENCES core.AppUser (Id);
IF COL_LENGTH(N'pur.PurchasePlanLine', N'Method') IS NULL
    ALTER TABLE pur.PurchasePlanLine ADD Method nvarchar(20) NULL
        CONSTRAINT CK_pur_PurchasePlanLine_Method CHECK (Method IN (N'RFQ', N'FRAMEWORK', N'DIRECT'));
IF COL_LENGTH(N'pur.PurchasePlanLine', N'ContractId') IS NULL
    ALTER TABLE pur.PurchasePlanLine ADD ContractId bigint NULL CONSTRAINT FK_pur_PurchasePlanLine_ContractId FOREIGN KEY REFERENCES ctr.Contract (Id);
IF COL_LENGTH(N'pur.PurchasePlanLine', N'Note') IS NULL ALTER TABLE pur.PurchasePlanLine ADD Note nvarchar(500) NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_PurchasePlanLine_PrLineId' AND object_id = OBJECT_ID(N'pur.PurchasePlanLine'))
    CREATE NONCLUSTERED INDEX IX_pur_PurchasePlanLine_PrLineId ON pur.PurchasePlanLine (PrLineId) WHERE PrLineId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_PurchasePlanLine_BuyerUserId' AND object_id = OBJECT_ID(N'pur.PurchasePlanLine'))
    CREATE NONCLUSTERED INDEX IX_pur_PurchasePlanLine_BuyerUserId ON pur.PurchasePlanLine (BuyerUserId) WHERE BuyerUserId IS NOT NULL;
GO
IF OBJECT_ID(N'pur.BuyerRule', N'U') IS NULL
CREATE TABLE pur.BuyerRule (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_pur_BuyerRule PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_pur_BuyerRule_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_pur_BuyerRule_CompanyId FOREIGN KEY REFERENCES core.Company (Id),
    CategoryId bigint NOT NULL CONSTRAINT FK_pur_BuyerRule_CategoryId FOREIGN KEY REFERENCES mat.Category (Id),
    BuyerUserId bigint NOT NULL CONSTRAINT FK_pur_BuyerRule_BuyerUserId FOREIGN KEY REFERENCES core.AppUser (Id),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_pur_BuyerRule_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL,
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL,
    CONSTRAINT UX_pur_BuyerRule_1 UNIQUE (CompanyId, CategoryId)
);
GO
-- ---- framework contracts -------------------------------------------------------------------------------------------------
IF COL_LENGTH(N'ctr.Contract', N'IsFramework') IS NULL
    ALTER TABLE ctr.Contract ADD IsFramework bit NOT NULL CONSTRAINT DF_ctr_Contract_IsFramework DEFAULT (0);
IF COL_LENGTH(N'ctr.Contract', N'FrameworkCeiling') IS NULL ALTER TABLE ctr.Contract ADD FrameworkCeiling decimal(19,4) NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_ctr_Contract_Framework')
    ALTER TABLE ctr.Contract ADD CONSTRAINT CK_ctr_Contract_Framework
        CHECK (IsFramework = 0 OR (ContractType = N'SUPPLY' AND OriginalValue = 0 AND (FrameworkCeiling IS NULL OR FrameworkCeiling > 0)));
GO
IF OBJECT_ID(N'ctr.ContractPriceItem', N'U') IS NULL
CREATE TABLE ctr.ContractPriceItem (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ctr_ContractPriceItem PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_ctr_ContractPriceItem_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    ContractId bigint NOT NULL CONSTRAINT FK_ctr_ContractPriceItem_ContractId FOREIGN KEY REFERENCES ctr.Contract (Id),
    [LineNo] int NOT NULL,
    MaterialId bigint NOT NULL CONSTRAINT FK_ctr_ContractPriceItem_MaterialId FOREIGN KEY REFERENCES mat.Material (Id),
    UomId bigint NOT NULL CONSTRAINT FK_ctr_ContractPriceItem_UomId FOREIGN KEY REFERENCES mat.Uom (Id),
    UnitPrice decimal(19,4) NOT NULL,
    VatRate decimal(9,4) NOT NULL CONSTRAINT DF_ctr_ContractPriceItem_VatRate DEFAULT (0),
    MaxQuantity decimal(19,6) NULL,
    Note nvarchar(500) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_ctr_ContractPriceItem_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL,
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL,
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_ctr_ContractPriceItem_1 CHECK (UnitPrice >= 0),
    CONSTRAINT CK_ctr_ContractPriceItem_2 CHECK (VatRate BETWEEN 0 AND 100),
    CONSTRAINT CK_ctr_ContractPriceItem_3 CHECK (MaxQuantity IS NULL OR MaxQuantity > 0),
    CONSTRAINT UX_ctr_ContractPriceItem_1 UNIQUE (ContractId, MaterialId)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_Contract_Framework' AND object_id = OBJECT_ID(N'ctr.Contract'))
    CREATE NONCLUSTERED INDEX IX_ctr_Contract_Framework ON ctr.Contract (CompanyId, PartnerId) WHERE IsFramework = 1;
GO
-- every foreign key column is indexed (SchemaGuardTests)
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_PurchasePlan_IssuedBy' AND object_id = OBJECT_ID(N'pur.PurchasePlan'))
    CREATE NONCLUSTERED INDEX IX_pur_PurchasePlan_IssuedBy ON pur.PurchasePlan (IssuedBy) WHERE IssuedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_PurchasePlanLine_ContractId' AND object_id = OBJECT_ID(N'pur.PurchasePlanLine'))
    CREATE NONCLUSTERED INDEX IX_pur_PurchasePlanLine_ContractId ON pur.PurchasePlanLine (ContractId) WHERE ContractId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_BuyerRule_CategoryId' AND object_id = OBJECT_ID(N'pur.BuyerRule'))
    CREATE NONCLUSTERED INDEX IX_pur_BuyerRule_CategoryId ON pur.BuyerRule (CategoryId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_BuyerRule_BuyerUserId' AND object_id = OBJECT_ID(N'pur.BuyerRule'))
    CREATE NONCLUSTERED INDEX IX_pur_BuyerRule_BuyerUserId ON pur.BuyerRule (BuyerUserId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_ContractPriceItem_MaterialId' AND object_id = OBJECT_ID(N'ctr.ContractPriceItem'))
    CREATE NONCLUSTERED INDEX IX_ctr_ContractPriceItem_MaterialId ON ctr.ContractPriceItem (MaterialId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_ContractPriceItem_UomId' AND object_id = OBJECT_ID(N'ctr.ContractPriceItem'))
    CREATE NONCLUSTERED INDEX IX_ctr_ContractPriceItem_UomId ON ctr.ContractPriceItem (UomId);
GO

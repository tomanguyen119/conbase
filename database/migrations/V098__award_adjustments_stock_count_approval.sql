-- V098: nhóm Mua hàng – Thầu phụ – Kho. Additive only.
--   ctr.ContractAdjustment / pur.PurchaseOrderAdjustment: "dòng điều chỉnh" of a contract / purchase order drawn up from an approved RFQ award –
--     the quotation's discount (DISCOUNT, negative), shipping (SHIPPING) and other costs (OTHER) that the quotation adds after VAT. The quoted unit
--     prices stay untouched on the lines; each adjustment keeps the amount as quoted (GrossAmount, VAT included) and its value excluding VAT
--     (Amount = GrossAmount / (1 + VatRate%), rounded to the currency) so that value + VAT of the document equals the approved award total.
--     The document's value (contract OriginalValue, PO SubtotalAmount) and therefore its COMMITTED ledger entries include the adjustments.
--   acp.Acceptance.AdjustmentAmount: share of the contract adjustments carried by a measured (unit-price) acceptance – cumulative accepted line
--     value × adjustments / contract line value, so the last acceptance closes exactly on the contract adjustments. TotalAmount includes it.
--   inv.StockCount: a count with differences goes through the approval workflow (document type STOCK_COUNT) before the ADJUSTMENT document is
--     posted – new status PENDING_APPROVAL and WorkflowInstanceId. A rejected / returned count goes back to COUNTING (recount allowed).
-- Rollback: database/rollback/V098__award_adjustments_stock_count_approval.down.sql (refused while data of these features exists).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'ctr.ContractAdjustment', N'U') IS NULL
CREATE TABLE ctr.ContractAdjustment (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ctr_ContractAdjustment PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_ctr_ContractAdjustment_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    ContractId bigint NOT NULL CONSTRAINT FK_ctr_ContractAdjustment_ContractId FOREIGN KEY REFERENCES ctr.Contract (Id),
    [LineNo] int NOT NULL,
    AdjustmentType nvarchar(20) NOT NULL,
    Description nvarchar(500) NOT NULL,
    VatRate decimal(9,4) NOT NULL CONSTRAINT DF_ctr_ContractAdjustment_VatRate DEFAULT (0),
    GrossAmount decimal(19,4) NOT NULL,
    Amount decimal(19,4) NOT NULL,
    QuotationId bigint NULL CONSTRAINT FK_ctr_ContractAdjustment_QuotationId FOREIGN KEY REFERENCES pur.Quotation (Id),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_ctr_ContractAdjustment_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_ctr_ContractAdjustment_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    CONSTRAINT CK_ctr_ContractAdjustment_Type CHECK (AdjustmentType IN (N'DISCOUNT', N'SHIPPING', N'OTHER')),
    CONSTRAINT CK_ctr_ContractAdjustment_Sign CHECK (AdjustmentType = N'DISCOUNT' AND GrossAmount <= 0 AND Amount <= 0
                                                    OR AdjustmentType <> N'DISCOUNT' AND GrossAmount >= 0 AND Amount >= 0),
    CONSTRAINT CK_ctr_ContractAdjustment_VatRate CHECK (VatRate >= 0 AND VatRate <= 100)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ctr_ContractAdjustment_Line' AND object_id = OBJECT_ID(N'ctr.ContractAdjustment'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_ctr_ContractAdjustment_Line ON ctr.ContractAdjustment (ContractId, [LineNo]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_ContractAdjustment_QuotationId' AND object_id = OBJECT_ID(N'ctr.ContractAdjustment'))
    CREATE NONCLUSTERED INDEX IX_ctr_ContractAdjustment_QuotationId ON ctr.ContractAdjustment (QuotationId) WHERE QuotationId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_ContractAdjustment_TenantId' AND object_id = OBJECT_ID(N'ctr.ContractAdjustment'))
    CREATE NONCLUSTERED INDEX IX_ctr_ContractAdjustment_TenantId ON ctr.ContractAdjustment (TenantId);
GO

IF OBJECT_ID(N'pur.PurchaseOrderAdjustment', N'U') IS NULL
CREATE TABLE pur.PurchaseOrderAdjustment (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_pur_PurchaseOrderAdjustment PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_pur_PurchaseOrderAdjustment_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    PoId bigint NOT NULL CONSTRAINT FK_pur_PurchaseOrderAdjustment_PoId FOREIGN KEY REFERENCES pur.PurchaseOrder (Id),
    [LineNo] int NOT NULL,
    AdjustmentType nvarchar(20) NOT NULL,
    Description nvarchar(500) NOT NULL,
    VatRate decimal(9,4) NOT NULL CONSTRAINT DF_pur_PurchaseOrderAdjustment_VatRate DEFAULT (0),
    GrossAmount decimal(19,4) NOT NULL,
    Amount decimal(19,4) NOT NULL,
    QuotationId bigint NULL CONSTRAINT FK_pur_PurchaseOrderAdjustment_QuotationId FOREIGN KEY REFERENCES pur.Quotation (Id),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_pur_PurchaseOrderAdjustment_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_pur_PurchaseOrderAdjustment_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    CONSTRAINT CK_pur_PurchaseOrderAdjustment_Type CHECK (AdjustmentType IN (N'DISCOUNT', N'SHIPPING', N'OTHER')),
    CONSTRAINT CK_pur_PurchaseOrderAdjustment_Sign CHECK (AdjustmentType = N'DISCOUNT' AND GrossAmount <= 0 AND Amount <= 0
                                                         OR AdjustmentType <> N'DISCOUNT' AND GrossAmount >= 0 AND Amount >= 0),
    CONSTRAINT CK_pur_PurchaseOrderAdjustment_VatRate CHECK (VatRate >= 0 AND VatRate <= 100)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_pur_PurchaseOrderAdjustment_Line' AND object_id = OBJECT_ID(N'pur.PurchaseOrderAdjustment'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_pur_PurchaseOrderAdjustment_Line ON pur.PurchaseOrderAdjustment (PoId, [LineNo]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_PurchaseOrderAdjustment_QuotationId' AND object_id = OBJECT_ID(N'pur.PurchaseOrderAdjustment'))
    CREATE NONCLUSTERED INDEX IX_pur_PurchaseOrderAdjustment_QuotationId ON pur.PurchaseOrderAdjustment (QuotationId) WHERE QuotationId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_PurchaseOrderAdjustment_TenantId' AND object_id = OBJECT_ID(N'pur.PurchaseOrderAdjustment'))
    CREATE NONCLUSTERED INDEX IX_pur_PurchaseOrderAdjustment_TenantId ON pur.PurchaseOrderAdjustment (TenantId);
GO

IF COL_LENGTH(N'acp.Acceptance', N'AdjustmentAmount') IS NULL
    ALTER TABLE acp.Acceptance ADD AdjustmentAmount decimal(19,4) NOT NULL CONSTRAINT DF_acp_Acceptance_AdjustmentAmount DEFAULT (0);
GO

-- stock count approval
IF COL_LENGTH(N'inv.StockCount', N'WorkflowInstanceId') IS NULL
    ALTER TABLE inv.StockCount ADD WorkflowInstanceId bigint NULL CONSTRAINT FK_inv_StockCount_WorkflowInstanceId FOREIGN KEY REFERENCES wf.WorkflowInstance (Id);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_inv_StockCount_WorkflowInstanceId' AND object_id = OBJECT_ID(N'inv.StockCount'))
    CREATE NONCLUSTERED INDEX IX_inv_StockCount_WorkflowInstanceId ON inv.StockCount (WorkflowInstanceId) WHERE WorkflowInstanceId IS NOT NULL;
GO
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_inv_StockCount_Status' AND parent_object_id = OBJECT_ID(N'inv.StockCount')
           AND definition NOT LIKE N'%''PENDING_APPROVAL''%')
    ALTER TABLE inv.StockCount DROP CONSTRAINT CK_inv_StockCount_Status;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_inv_StockCount_Status' AND parent_object_id = OBJECT_ID(N'inv.StockCount'))
    ALTER TABLE inv.StockCount ADD CONSTRAINT CK_inv_StockCount_Status
        CHECK (Status IN (N'DRAFT', N'COUNTING', N'PENDING_APPROVAL', N'COMPLETED', N'ADJUSTED'));
GO

-- Procurement, part 2: goods-receipt discrepancy record and supplier advance / payment / settlement requests per purchase order.
--   inv.ReceiptDiscrepancy / inv.ReceiptDiscrepancyLine ("biên bản sai lệch giao nhận"): the storekeeper records a short, over, defective or
--     wrong delivery against a purchase order (optionally against the goods receipt it came with). Purchasing then decides per line:
--     RETURN (send back / supplier will not deliver), REDELIVER (supplier delivers again), DISCOUNT (keep the goods at a lower price) or ACCEPT.
--     A resolved DISCOUNT lowers what may be invoiced on the order; quantities and stock are never changed by the record itself
--     (physical returns still go through the existing "trả hàng nhà cung cấp" stock document).
--   fin.SupplierPaymentRequest / fin.SupplierPaymentRequestItem ("đề nghị tạm ứng / thanh toán / quyết toán nhà cung cấp"), one purchase order each,
--     approved through workflow document type SUPPLIER_PAYMENT:
--       ADVANCE    -> on approval creates one ADVANCE payable (fin.Payable.SupplierPaymentRequestId).
--       PAYMENT    -> lists posted supplier-invoice payables of the order; on approval the advance recovery is offset against them
--                     (non-cash, recorded per payable in SupplierPaymentRequestItem.Recovery). Cash still goes out through the payment plan.
--       SETTLEMENT -> final figures of the order (ordered / received / discount / invoiced / advance / paid); on approval it recovers the rest
--                     of the advance and closes the order (no more invoices, advances or receipts).
-- Every new column is NULL: no existing row is modified.
-- Rollback: database/rollback/V033__receipt_discrepancy_supplier_payment.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON; -- filtered indexes below
GO
-- ---- receipt discrepancy -------------------------------------------------------------------------------------------------
IF OBJECT_ID(N'inv.ReceiptDiscrepancy', N'U') IS NULL
CREATE TABLE inv.ReceiptDiscrepancy (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_inv_ReceiptDiscrepancy PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_inv_ReceiptDiscrepancy_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_inv_ReceiptDiscrepancy_CompanyId FOREIGN KEY REFERENCES core.Company (Id),
    DiscrepancyNo nvarchar(50) NOT NULL,
    PoId bigint NOT NULL CONSTRAINT FK_inv_ReceiptDiscrepancy_PoId FOREIGN KEY REFERENCES pur.PurchaseOrder (Id),
    StockDocumentId bigint NULL CONSTRAINT FK_inv_ReceiptDiscrepancy_StockDocumentId FOREIGN KEY REFERENCES inv.StockDocument (Id),
    ProjectId bigint NOT NULL CONSTRAINT FK_inv_ReceiptDiscrepancy_ProjectId FOREIGN KEY REFERENCES prj.Project (Id),
    PartnerId bigint NOT NULL CONSTRAINT FK_inv_ReceiptDiscrepancy_PartnerId FOREIGN KEY REFERENCES core.Partner (Id),
    WarehouseId bigint NULL CONSTRAINT FK_inv_ReceiptDiscrepancy_WarehouseId FOREIGN KEY REFERENCES inv.Warehouse (Id),
    RecordDate date NOT NULL,
    DeliveryNoteNo nvarchar(50) NULL,
    SupplierRepName nvarchar(150) NULL,
    Note nvarchar(1000) NULL,
    Status nvarchar(20) NOT NULL CONSTRAINT DF_inv_ReceiptDiscrepancy_Status DEFAULT (N'DRAFT'),
    ConfirmedAt datetime2(3) NULL,
    ConfirmedBy bigint NULL CONSTRAINT FK_inv_ReceiptDiscrepancy_ConfirmedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    ResolvedAt datetime2(3) NULL,
    ResolvedBy bigint NULL CONSTRAINT FK_inv_ReceiptDiscrepancy_ResolvedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    ResolutionNote nvarchar(1000) NULL,
    CancelReason nvarchar(1000) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_inv_ReceiptDiscrepancy_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL,
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL,
    IsDeleted bit NOT NULL CONSTRAINT DF_inv_ReceiptDiscrepancy_IsDeleted DEFAULT (0),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_inv_ReceiptDiscrepancy_Status CHECK (Status IN (N'DRAFT', N'CONFIRMED', N'RESOLVED', N'CANCELLED')),
    CONSTRAINT UX_inv_ReceiptDiscrepancy_No UNIQUE (TenantId, DiscrepancyNo)
);
GO
IF OBJECT_ID(N'inv.ReceiptDiscrepancyLine', N'U') IS NULL
CREATE TABLE inv.ReceiptDiscrepancyLine (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_inv_ReceiptDiscrepancyLine PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL,
    DiscrepancyId bigint NOT NULL CONSTRAINT FK_inv_ReceiptDiscrepancyLine_DiscrepancyId FOREIGN KEY REFERENCES inv.ReceiptDiscrepancy (Id),
    [LineNo] int NOT NULL,
    PoLineId bigint NOT NULL CONSTRAINT FK_inv_ReceiptDiscrepancyLine_PoLineId FOREIGN KEY REFERENCES pur.PurchaseOrderLine (Id),
    MaterialId bigint NOT NULL CONSTRAINT FK_inv_ReceiptDiscrepancyLine_MaterialId FOREIGN KEY REFERENCES mat.Material (Id),
    IssueType nvarchar(20) NOT NULL,
    OrderedQuantity decimal(19,6) NOT NULL,
    DeliveredQuantity decimal(19,6) NOT NULL,
    ActualQuantity decimal(19,6) NOT NULL,
    AcceptedQuantity decimal(19,6) NOT NULL,
    IssueQuantity decimal(19,6) NOT NULL,
    UnitPrice decimal(19,4) NOT NULL,
    Resolution nvarchar(20) NULL,
    DiscountAmount decimal(19,4) NOT NULL CONSTRAINT DF_inv_ReceiptDiscrepancyLine_DiscountAmount DEFAULT (0),
    Note nvarchar(500) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_inv_ReceiptDiscrepancyLine_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL,
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL,
    CONSTRAINT CK_inv_ReceiptDiscrepancyLine_IssueType CHECK (IssueType IN (N'SHORT', N'OVER', N'DEFECT', N'WRONG_ITEM')),
    CONSTRAINT CK_inv_ReceiptDiscrepancyLine_Resolution CHECK (Resolution IS NULL OR Resolution IN (N'RETURN', N'REDELIVER', N'DISCOUNT', N'ACCEPT')),
    CONSTRAINT CK_inv_ReceiptDiscrepancyLine_Qty CHECK (DeliveredQuantity >= 0 AND ActualQuantity >= 0 AND AcceptedQuantity >= 0 AND AcceptedQuantity <= ActualQuantity
                                                        AND IssueQuantity > 0 AND UnitPrice >= 0),
    CONSTRAINT CK_inv_ReceiptDiscrepancyLine_Discount CHECK (DiscountAmount >= 0 AND (Resolution = N'DISCOUNT' OR DiscountAmount = 0)
                                                             AND (Resolution IS NULL OR Resolution <> N'DISCOUNT' OR DiscountAmount > 0)),
    CONSTRAINT UX_inv_ReceiptDiscrepancyLine_1 UNIQUE (DiscrepancyId, [LineNo])
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_inv_ReceiptDiscrepancy_PoId' AND object_id = OBJECT_ID(N'inv.ReceiptDiscrepancy'))
    CREATE NONCLUSTERED INDEX IX_inv_ReceiptDiscrepancy_PoId ON inv.ReceiptDiscrepancy (PoId) INCLUDE (Status);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_inv_ReceiptDiscrepancy_StockDocumentId' AND object_id = OBJECT_ID(N'inv.ReceiptDiscrepancy'))
    CREATE NONCLUSTERED INDEX IX_inv_ReceiptDiscrepancy_StockDocumentId ON inv.ReceiptDiscrepancy (StockDocumentId) WHERE StockDocumentId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_inv_ReceiptDiscrepancy_ProjectId' AND object_id = OBJECT_ID(N'inv.ReceiptDiscrepancy'))
    CREATE NONCLUSTERED INDEX IX_inv_ReceiptDiscrepancy_ProjectId ON inv.ReceiptDiscrepancy (ProjectId, Status);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_inv_ReceiptDiscrepancy_PartnerId' AND object_id = OBJECT_ID(N'inv.ReceiptDiscrepancy'))
    CREATE NONCLUSTERED INDEX IX_inv_ReceiptDiscrepancy_PartnerId ON inv.ReceiptDiscrepancy (PartnerId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_inv_ReceiptDiscrepancy_WarehouseId' AND object_id = OBJECT_ID(N'inv.ReceiptDiscrepancy'))
    CREATE NONCLUSTERED INDEX IX_inv_ReceiptDiscrepancy_WarehouseId ON inv.ReceiptDiscrepancy (WarehouseId) WHERE WarehouseId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_inv_ReceiptDiscrepancy_ConfirmedBy' AND object_id = OBJECT_ID(N'inv.ReceiptDiscrepancy'))
    CREATE NONCLUSTERED INDEX IX_inv_ReceiptDiscrepancy_ConfirmedBy ON inv.ReceiptDiscrepancy (ConfirmedBy) WHERE ConfirmedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_inv_ReceiptDiscrepancy_ResolvedBy' AND object_id = OBJECT_ID(N'inv.ReceiptDiscrepancy'))
    CREATE NONCLUSTERED INDEX IX_inv_ReceiptDiscrepancy_ResolvedBy ON inv.ReceiptDiscrepancy (ResolvedBy) WHERE ResolvedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_inv_ReceiptDiscrepancyLine_PoLineId' AND object_id = OBJECT_ID(N'inv.ReceiptDiscrepancyLine'))
    CREATE NONCLUSTERED INDEX IX_inv_ReceiptDiscrepancyLine_PoLineId ON inv.ReceiptDiscrepancyLine (PoLineId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_inv_ReceiptDiscrepancyLine_MaterialId' AND object_id = OBJECT_ID(N'inv.ReceiptDiscrepancyLine'))
    CREATE NONCLUSTERED INDEX IX_inv_ReceiptDiscrepancyLine_MaterialId ON inv.ReceiptDiscrepancyLine (MaterialId);
GO
-- ---- supplier payment requests -------------------------------------------------------------------------------------------
IF OBJECT_ID(N'fin.SupplierPaymentRequest', N'U') IS NULL
CREATE TABLE fin.SupplierPaymentRequest (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_fin_SupplierPaymentRequest PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_fin_SupplierPaymentRequest_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_fin_SupplierPaymentRequest_CompanyId FOREIGN KEY REFERENCES core.Company (Id),
    RequestNo nvarchar(50) NOT NULL,
    RequestType nvarchar(20) NOT NULL,
    PoId bigint NOT NULL CONSTRAINT FK_fin_SupplierPaymentRequest_PoId FOREIGN KEY REFERENCES pur.PurchaseOrder (Id),
    ProjectId bigint NOT NULL CONSTRAINT FK_fin_SupplierPaymentRequest_ProjectId FOREIGN KEY REFERENCES prj.Project (Id),
    PartnerId bigint NOT NULL CONSTRAINT FK_fin_SupplierPaymentRequest_PartnerId FOREIGN KEY REFERENCES core.Partner (Id),
    ContractId bigint NULL CONSTRAINT FK_fin_SupplierPaymentRequest_ContractId FOREIGN KEY REFERENCES ctr.Contract (Id),
    RequestDate date NOT NULL,
    DueDate date NULL,
    Description nvarchar(1000) NULL,
    GrossAmount decimal(19,4) NOT NULL,
    AdvanceRecovery decimal(19,4) NOT NULL CONSTRAINT DF_fin_SupplierPaymentRequest_AdvanceRecovery DEFAULT (0),
    NetAmount AS CAST(GrossAmount - AdvanceRecovery AS decimal(19,4)) PERSISTED,
    -- settlement snapshot (SETTLEMENT only; NULL otherwise)
    OrderedValue decimal(19,4) NULL,
    ReceivedValue decimal(19,4) NULL,
    DiscountValue decimal(19,4) NULL,
    InvoicedValue decimal(19,4) NULL,
    AdvancePaid decimal(19,4) NULL,
    PaidValue decimal(19,4) NULL,
    Status nvarchar(30) NOT NULL CONSTRAINT DF_fin_SupplierPaymentRequest_Status DEFAULT (N'DRAFT'),
    WorkflowInstanceId bigint NULL CONSTRAINT FK_fin_SupplierPaymentRequest_WorkflowInstanceId FOREIGN KEY REFERENCES wf.WorkflowInstance (Id),
    PayableId bigint NULL CONSTRAINT FK_fin_SupplierPaymentRequest_PayableId FOREIGN KEY REFERENCES fin.Payable (Id),
    ApprovedAt datetime2(3) NULL,
    CancelReason nvarchar(1000) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_fin_SupplierPaymentRequest_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL,
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL,
    IsDeleted bit NOT NULL CONSTRAINT DF_fin_SupplierPaymentRequest_IsDeleted DEFAULT (0),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_fin_SupplierPaymentRequest_Type CHECK (RequestType IN (N'ADVANCE', N'PAYMENT', N'SETTLEMENT')),
    CONSTRAINT CK_fin_SupplierPaymentRequest_Status CHECK (Status IN (N'DRAFT', N'PENDING_APPROVAL', N'APPROVED', N'REJECTED', N'CANCELLED')),
    CONSTRAINT CK_fin_SupplierPaymentRequest_Amounts CHECK (GrossAmount >= 0 AND AdvanceRecovery >= 0 AND AdvanceRecovery <= GrossAmount
                                                            AND (RequestType <> N'ADVANCE' OR (GrossAmount > 0 AND AdvanceRecovery = 0))),
    CONSTRAINT UX_fin_SupplierPaymentRequest_No UNIQUE (TenantId, RequestNo)
);
GO
IF OBJECT_ID(N'fin.SupplierPaymentRequestItem', N'U') IS NULL
CREATE TABLE fin.SupplierPaymentRequestItem (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_fin_SupplierPaymentRequestItem PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL,
    RequestId bigint NOT NULL CONSTRAINT FK_fin_SupplierPaymentRequestItem_RequestId FOREIGN KEY REFERENCES fin.SupplierPaymentRequest (Id),
    PayableId bigint NOT NULL CONSTRAINT FK_fin_SupplierPaymentRequestItem_PayableId FOREIGN KEY REFERENCES fin.Payable (Id),
    Amount decimal(19,4) NOT NULL,
    Recovery decimal(19,4) NOT NULL CONSTRAINT DF_fin_SupplierPaymentRequestItem_Recovery DEFAULT (0),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_fin_SupplierPaymentRequestItem_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL,
    CONSTRAINT CK_fin_SupplierPaymentRequestItem_1 CHECK (Amount > 0 AND Recovery >= 0 AND Recovery <= Amount),
    CONSTRAINT UX_fin_SupplierPaymentRequestItem_1 UNIQUE (RequestId, PayableId)
);
GO
IF COL_LENGTH(N'fin.Payable', N'SupplierPaymentRequestId') IS NULL
    ALTER TABLE fin.Payable ADD SupplierPaymentRequestId bigint NULL
        CONSTRAINT FK_fin_Payable_SupplierPaymentRequestId FOREIGN KEY REFERENCES fin.SupplierPaymentRequest (Id);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_SupplierPaymentRequest_PoId' AND object_id = OBJECT_ID(N'fin.SupplierPaymentRequest'))
    CREATE NONCLUSTERED INDEX IX_fin_SupplierPaymentRequest_PoId ON fin.SupplierPaymentRequest (PoId) INCLUDE (RequestType, Status);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_SupplierPaymentRequest_ProjectId' AND object_id = OBJECT_ID(N'fin.SupplierPaymentRequest'))
    CREATE NONCLUSTERED INDEX IX_fin_SupplierPaymentRequest_ProjectId ON fin.SupplierPaymentRequest (ProjectId, Status);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_SupplierPaymentRequest_PartnerId' AND object_id = OBJECT_ID(N'fin.SupplierPaymentRequest'))
    CREATE NONCLUSTERED INDEX IX_fin_SupplierPaymentRequest_PartnerId ON fin.SupplierPaymentRequest (PartnerId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_SupplierPaymentRequest_ContractId' AND object_id = OBJECT_ID(N'fin.SupplierPaymentRequest'))
    CREATE NONCLUSTERED INDEX IX_fin_SupplierPaymentRequest_ContractId ON fin.SupplierPaymentRequest (ContractId) WHERE ContractId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_SupplierPaymentRequest_WorkflowInstanceId' AND object_id = OBJECT_ID(N'fin.SupplierPaymentRequest'))
    CREATE NONCLUSTERED INDEX IX_fin_SupplierPaymentRequest_WorkflowInstanceId ON fin.SupplierPaymentRequest (WorkflowInstanceId) WHERE WorkflowInstanceId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_SupplierPaymentRequest_PayableId' AND object_id = OBJECT_ID(N'fin.SupplierPaymentRequest'))
    CREATE NONCLUSTERED INDEX IX_fin_SupplierPaymentRequest_PayableId ON fin.SupplierPaymentRequest (PayableId) WHERE PayableId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_SupplierPaymentRequestItem_PayableId' AND object_id = OBJECT_ID(N'fin.SupplierPaymentRequestItem'))
    CREATE NONCLUSTERED INDEX IX_fin_SupplierPaymentRequestItem_PayableId ON fin.SupplierPaymentRequestItem (PayableId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_Payable_SupplierPaymentRequestId' AND object_id = OBJECT_ID(N'fin.Payable'))
    CREATE NONCLUSTERED INDEX IX_fin_Payable_SupplierPaymentRequestId ON fin.Payable (SupplierPaymentRequestId) WHERE SupplierPaymentRequestId IS NOT NULL;
GO

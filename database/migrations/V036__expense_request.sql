-- Expense payment request ("phiếu yêu cầu thanh toán chi phí"): electricity, water, telecom, rent, fuel, transport, office supplies,
-- small repairs, fees and other costs that do not go through a purchase order or a contract.
--   fin.ExpenseRequest: one bill / one payee each, for a project or for the company (ProjectId NULL = overhead), approved through
--     workflow document type EXPENSE_REQUEST. On approval one EXPENSE payable is created (fin.Payable.ExpenseRequestId) and, for a project,
--     the amount before VAT is posted INCURRED in the project cost ledger at the expense date (source EXPENSE). Cash still goes out through
--     the payment plan and payment orders. An approved request whose payable is not planned or paid can be cancelled: the payable is cancelled
--     and the ledger posting reversed.
--   The same supplier invoice (payee + series + number) cannot be both a supplier invoice and an expense request, nor two live requests
--   (checked by the application under lock; IX_fin_ExpenseRequest_Invoice supports it).
-- Only new objects plus one NULL column on fin.Payable: no existing row is modified.
-- Rollback: database/rollback/V036__expense_request.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON; -- filtered indexes below
GO
IF OBJECT_ID(N'fin.ExpenseRequest', N'U') IS NULL
CREATE TABLE fin.ExpenseRequest (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_fin_ExpenseRequest PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_fin_ExpenseRequest_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_fin_ExpenseRequest_CompanyId FOREIGN KEY REFERENCES core.Company (Id),
    RequestNo nvarchar(50) NOT NULL,
    ProjectId bigint NULL CONSTRAINT FK_fin_ExpenseRequest_ProjectId FOREIGN KEY REFERENCES prj.Project (Id),
    PartnerId bigint NOT NULL CONSTRAINT FK_fin_ExpenseRequest_PartnerId FOREIGN KEY REFERENCES core.Partner (Id),
    Category nvarchar(20) NOT NULL,
    CostCodeId bigint NULL CONSTRAINT FK_fin_ExpenseRequest_CostCodeId FOREIGN KEY REFERENCES est.CostCode (Id),
    RequestDate date NOT NULL,
    ExpenseDate date NOT NULL,
    PeriodFrom date NULL,
    PeriodTo date NULL,
    DueDate date NULL,
    InvoiceSeries nvarchar(20) NULL,
    InvoiceNo nvarchar(50) NULL,
    InvoiceDate date NULL,
    Description nvarchar(1000) NOT NULL,
    SubtotalAmount decimal(19,4) NOT NULL,
    VatAmount decimal(19,4) NOT NULL CONSTRAINT DF_fin_ExpenseRequest_VatAmount DEFAULT (0),
    TotalAmount AS CAST(SubtotalAmount + VatAmount AS decimal(19,4)) PERSISTED,
    Status nvarchar(30) NOT NULL CONSTRAINT DF_fin_ExpenseRequest_Status DEFAULT (N'DRAFT'),
    WorkflowInstanceId bigint NULL CONSTRAINT FK_fin_ExpenseRequest_WorkflowInstanceId FOREIGN KEY REFERENCES wf.WorkflowInstance (Id),
    PayableId bigint NULL CONSTRAINT FK_fin_ExpenseRequest_PayableId FOREIGN KEY REFERENCES fin.Payable (Id),
    ApprovedAt datetime2(3) NULL,
    CancelReason nvarchar(1000) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_fin_ExpenseRequest_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL,
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL,
    IsDeleted bit NOT NULL CONSTRAINT DF_fin_ExpenseRequest_IsDeleted DEFAULT (0),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_fin_ExpenseRequest_Category CHECK (Category IN (N'ELECTRICITY', N'WATER', N'TELECOM', N'RENT', N'FUEL', N'TRANSPORT', N'OFFICE',
                                                                  N'REPAIR', N'FEE', N'OTHER')),
    CONSTRAINT CK_fin_ExpenseRequest_Status CHECK (Status IN (N'DRAFT', N'PENDING_APPROVAL', N'APPROVED', N'REJECTED', N'CANCELLED')),
    CONSTRAINT CK_fin_ExpenseRequest_Amounts CHECK (SubtotalAmount > 0 AND VatAmount >= 0),
    CONSTRAINT CK_fin_ExpenseRequest_Period CHECK (PeriodFrom IS NULL OR PeriodTo IS NULL OR PeriodFrom <= PeriodTo),
    CONSTRAINT CK_fin_ExpenseRequest_Invoice CHECK (InvoiceNo IS NOT NULL OR (InvoiceSeries IS NULL AND InvoiceDate IS NULL)),
    CONSTRAINT CK_fin_ExpenseRequest_Approved CHECK (Status <> N'APPROVED' OR PayableId IS NOT NULL),
    CONSTRAINT UX_fin_ExpenseRequest_No UNIQUE (TenantId, RequestNo)
);
GO
IF COL_LENGTH(N'fin.Payable', N'ExpenseRequestId') IS NULL
    ALTER TABLE fin.Payable ADD ExpenseRequestId bigint NULL
        CONSTRAINT FK_fin_Payable_ExpenseRequestId FOREIGN KEY REFERENCES fin.ExpenseRequest (Id);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_ExpenseRequest_Company' AND object_id = OBJECT_ID(N'fin.ExpenseRequest'))
    CREATE NONCLUSTERED INDEX IX_fin_ExpenseRequest_Company ON fin.ExpenseRequest (TenantId, CompanyId, Status, RequestDate);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_ExpenseRequest_ProjectId' AND object_id = OBJECT_ID(N'fin.ExpenseRequest'))
    CREATE NONCLUSTERED INDEX IX_fin_ExpenseRequest_ProjectId ON fin.ExpenseRequest (ProjectId, Status) WHERE ProjectId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_ExpenseRequest_Invoice' AND object_id = OBJECT_ID(N'fin.ExpenseRequest'))
    CREATE NONCLUSTERED INDEX IX_fin_ExpenseRequest_Invoice ON fin.ExpenseRequest (PartnerId, InvoiceNo) INCLUDE (InvoiceSeries, Status);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_ExpenseRequest_CostCodeId' AND object_id = OBJECT_ID(N'fin.ExpenseRequest'))
    CREATE NONCLUSTERED INDEX IX_fin_ExpenseRequest_CostCodeId ON fin.ExpenseRequest (CostCodeId) WHERE CostCodeId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_ExpenseRequest_WorkflowInstanceId' AND object_id = OBJECT_ID(N'fin.ExpenseRequest'))
    CREATE NONCLUSTERED INDEX IX_fin_ExpenseRequest_WorkflowInstanceId ON fin.ExpenseRequest (WorkflowInstanceId) WHERE WorkflowInstanceId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_ExpenseRequest_PayableId' AND object_id = OBJECT_ID(N'fin.ExpenseRequest'))
    CREATE NONCLUSTERED INDEX IX_fin_ExpenseRequest_PayableId ON fin.ExpenseRequest (PayableId) WHERE PayableId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_fin_Payable_ExpenseRequestId' AND object_id = OBJECT_ID(N'fin.Payable'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_fin_Payable_ExpenseRequestId ON fin.Payable (ExpenseRequestId) WHERE ExpenseRequestId IS NOT NULL;
GO

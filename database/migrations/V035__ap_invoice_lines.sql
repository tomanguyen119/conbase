-- Supplier invoice lines and their matching to purchase-order lines.
--   fin.ApInvoiceLine: the lines exactly as printed on the supplier's invoice (description, unit as text, quantity, unit price, VAT rate, amount).
--     Invoices rarely use the buyer's names, units or grouping, so a line is NOT tied to a material: it is optional (an invoice may still be recorded
--     with totals only) and may be negative (commercial discount line). When lines are entered their amounts add up to the invoice header.
--   fin.ApInvoiceLineMatch: many-to-many matching of invoice lines to purchase-order lines of the invoice's order: one invoice line spread over several
--     order lines (grouped items), several invoice lines on one order line (split deliveries), with the quantity in the ORDER's unit (converted by the
--     user when the invoice uses another unit) and the part of the line amount. Matching changes no money and may be done after the invoice is posted.
-- Only new tables: no existing row or column is modified. pur.PurchaseOrderLine.InvoicedQuantity (V002) stays unused.
-- Rollback: database/rollback/V035__ap_invoice_lines.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'fin.ApInvoiceLine', N'U') IS NULL
CREATE TABLE fin.ApInvoiceLine (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_fin_ApInvoiceLine PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_fin_ApInvoiceLine_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    ApInvoiceId bigint NOT NULL CONSTRAINT FK_fin_ApInvoiceLine_ApInvoiceId FOREIGN KEY REFERENCES fin.ApInvoice (Id),
    [LineNo] int NOT NULL,
    Description nvarchar(500) NOT NULL,
    UomText nvarchar(30) NULL,
    Quantity decimal(19,6) NULL,
    UnitPrice decimal(19,4) NULL,
    VatRate decimal(5,2) NULL,
    Amount decimal(19,4) NOT NULL,
    VatAmount decimal(19,4) NOT NULL CONSTRAINT DF_fin_ApInvoiceLine_VatAmount DEFAULT (0),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_fin_ApInvoiceLine_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_fin_ApInvoiceLine_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    CONSTRAINT CK_fin_ApInvoiceLine_Amount CHECK (Amount <> 0),
    CONSTRAINT CK_fin_ApInvoiceLine_Quantity CHECK (Quantity IS NULL OR Quantity > 0),
    CONSTRAINT CK_fin_ApInvoiceLine_UnitPrice CHECK (UnitPrice IS NULL OR UnitPrice >= 0),
    CONSTRAINT CK_fin_ApInvoiceLine_VatRate CHECK (VatRate IS NULL OR (VatRate >= 0 AND VatRate <= 100))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_fin_ApInvoiceLine_LineNo' AND object_id = OBJECT_ID(N'fin.ApInvoiceLine'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_fin_ApInvoiceLine_LineNo ON fin.ApInvoiceLine (ApInvoiceId, [LineNo]);
GO
IF OBJECT_ID(N'fin.ApInvoiceLineMatch', N'U') IS NULL
CREATE TABLE fin.ApInvoiceLineMatch (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_fin_ApInvoiceLineMatch PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_fin_ApInvoiceLineMatch_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    InvoiceLineId bigint NOT NULL CONSTRAINT FK_fin_ApInvoiceLineMatch_InvoiceLineId FOREIGN KEY REFERENCES fin.ApInvoiceLine (Id),
    PoLineId bigint NOT NULL CONSTRAINT FK_fin_ApInvoiceLineMatch_PoLineId FOREIGN KEY REFERENCES pur.PurchaseOrderLine (Id),
    Quantity decimal(19,6) NOT NULL,
    Amount decimal(19,4) NOT NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_fin_ApInvoiceLineMatch_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_fin_ApInvoiceLineMatch_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    CONSTRAINT CK_fin_ApInvoiceLineMatch_Quantity CHECK (Quantity > 0),
    CONSTRAINT CK_fin_ApInvoiceLineMatch_Amount CHECK (Amount > 0)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_fin_ApInvoiceLineMatch_Line_PoLine' AND object_id = OBJECT_ID(N'fin.ApInvoiceLineMatch'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_fin_ApInvoiceLineMatch_Line_PoLine ON fin.ApInvoiceLineMatch (InvoiceLineId, PoLineId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_ApInvoiceLineMatch_PoLineId' AND object_id = OBJECT_ID(N'fin.ApInvoiceLineMatch'))
    CREATE NONCLUSTERED INDEX IX_fin_ApInvoiceLineMatch_PoLineId ON fin.ApInvoiceLineMatch (PoLineId) INCLUDE (Quantity, Amount, InvoiceLineId);
GO

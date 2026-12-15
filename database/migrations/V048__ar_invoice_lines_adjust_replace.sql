-- Sales invoices (hóa đơn bán ra), round 2:
-- 1) Several lines per invoice: fin.ArInvoiceLine – description, unit, quantity, unit price, amount, VAT rate code (0 / 5 / 8 / 10 %,
--    KCT = không chịu thuế, KKKNT = không kê khai nộp thuế, KHAC = other / VAT entered by hand) and VAT. The header keeps SubtotalAmount /
--    VatAmount = the sums of its lines (TotalAmount stays the computed column), so every existing query keeps working.
-- 2) Adjustment and replacement invoices (hóa đơn điều chỉnh / thay thế, Nghị định 123/2020): fin.ArInvoice.InvoiceKind
--    (ORIGINAL / ADJUSTMENT / REPLACEMENT) and OriginalInvoiceId (the invoice adjusted or replaced), AdjustmentReason and AgreementRef (the
--    agreement with the buyer). An adjustment carries signed amounts (a decrease is negative). Posting a replacement moves the original to the new
--    status REPLACED. One open replacement per original (filtered unique index).
-- 3) The output VAT register (bảng kê hóa đơn bán ra) is read from these tables; no new table.
-- Existing invoices get InvoiceKind ORIGINAL and one line each (backfill below: amount = SubtotalAmount, VAT = VatAmount, the rate code the
-- amounts match – 10 / 8 / 5 / 0 – else KHAC). No existing amount or status is changed.
-- Rollback: database/rollback/V048__ar_invoice_lines_adjust_replace.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'fin.ArInvoice', N'InvoiceKind') IS NULL
    ALTER TABLE fin.ArInvoice ADD InvoiceKind nvarchar(20) NOT NULL CONSTRAINT DF_fin_ArInvoice_InvoiceKind DEFAULT (N'ORIGINAL');
IF COL_LENGTH(N'fin.ArInvoice', N'OriginalInvoiceId') IS NULL
    ALTER TABLE fin.ArInvoice ADD OriginalInvoiceId bigint NULL;
IF COL_LENGTH(N'fin.ArInvoice', N'AdjustmentReason') IS NULL
    ALTER TABLE fin.ArInvoice ADD AdjustmentReason nvarchar(1000) NULL;
IF COL_LENGTH(N'fin.ArInvoice', N'AgreementRef') IS NULL
    ALTER TABLE fin.ArInvoice ADD AgreementRef nvarchar(200) NULL;
GO
IF OBJECT_ID(N'fin.CK_fin_ArInvoice_Kind', N'C') IS NULL
    ALTER TABLE fin.ArInvoice ADD CONSTRAINT CK_fin_ArInvoice_Kind CHECK (InvoiceKind IN (N'ORIGINAL', N'ADJUSTMENT', N'REPLACEMENT')
        AND (InvoiceKind = N'ORIGINAL' AND OriginalInvoiceId IS NULL OR InvoiceKind <> N'ORIGINAL' AND OriginalInvoiceId IS NOT NULL));
IF OBJECT_ID(N'fin.FK_fin_ArInvoice_OriginalInvoiceId', N'F') IS NULL
    ALTER TABLE fin.ArInvoice ADD CONSTRAINT FK_fin_ArInvoice_OriginalInvoiceId FOREIGN KEY (OriginalInvoiceId) REFERENCES fin.ArInvoice (Id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_ArInvoice_OriginalInvoiceId' AND object_id = OBJECT_ID(N'fin.ArInvoice'))
    CREATE NONCLUSTERED INDEX IX_fin_ArInvoice_OriginalInvoiceId ON fin.ArInvoice (OriginalInvoiceId) INCLUDE (InvoiceKind, Status, SubtotalAmount, VatAmount)
        WHERE OriginalInvoiceId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_fin_ArInvoice_Replacement' AND object_id = OBJECT_ID(N'fin.ArInvoice'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_fin_ArInvoice_Replacement ON fin.ArInvoice (OriginalInvoiceId)
        WHERE InvoiceKind = N'REPLACEMENT' AND Status IN (N'DRAFT', N'POSTED', N'REPLACED') AND IsDeleted = 0;
GO
-- status REPLACED
IF OBJECT_ID(N'fin.CK_fin_ArInvoice_Status', N'C') IS NOT NULL
   AND CHARINDEX(N'REPLACED', (SELECT definition FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'fin.CK_fin_ArInvoice_Status'))) = 0
    ALTER TABLE fin.ArInvoice DROP CONSTRAINT CK_fin_ArInvoice_Status;
IF OBJECT_ID(N'fin.CK_fin_ArInvoice_Status', N'C') IS NULL
    ALTER TABLE fin.ArInvoice ADD CONSTRAINT CK_fin_ArInvoice_Status CHECK (Status IN (N'DRAFT', N'POSTED', N'CANCELLED', N'REPLACED'));
GO
-- an adjustment carries signed amounts (not both zero); other invoices keep the V038 rule
IF OBJECT_ID(N'fin.CK_fin_ArInvoice_Amounts', N'C') IS NOT NULL
   AND CHARINDEX(N'ADJUSTMENT', (SELECT definition FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'fin.CK_fin_ArInvoice_Amounts'))) = 0
    ALTER TABLE fin.ArInvoice DROP CONSTRAINT CK_fin_ArInvoice_Amounts;
IF OBJECT_ID(N'fin.CK_fin_ArInvoice_Amounts', N'C') IS NULL
    ALTER TABLE fin.ArInvoice ADD CONSTRAINT CK_fin_ArInvoice_Amounts CHECK (
        InvoiceKind <> N'ADJUSTMENT' AND SubtotalAmount > 0 AND VatAmount >= 0 AND VatAmount <= SubtotalAmount
        OR InvoiceKind = N'ADJUSTMENT' AND (SubtotalAmount <> 0 OR VatAmount <> 0));
GO
IF OBJECT_ID(N'fin.ArInvoiceLine', N'U') IS NULL
CREATE TABLE fin.ArInvoiceLine (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_fin_ArInvoiceLine PRIMARY KEY,
    TenantId bigint NOT NULL,
    InvoiceId bigint NOT NULL CONSTRAINT FK_fin_ArInvoiceLine_InvoiceId REFERENCES fin.ArInvoice (Id),
    LineNumber int NOT NULL,
    Description nvarchar(500) NOT NULL,
    UomName nvarchar(50) NULL,
    Quantity decimal(18,4) NULL,
    UnitPrice decimal(18,2) NULL,
    Amount decimal(18,2) NOT NULL,
    VatRateCode nvarchar(10) NOT NULL,
    VatAmount decimal(18,2) NOT NULL,
    CONSTRAINT CK_fin_ArInvoiceLine_VatRate CHECK (VatRateCode IN (N'0', N'5', N'8', N'10', N'KCT', N'KKKNT', N'KHAC')),
    CONSTRAINT CK_fin_ArInvoiceLine_NoVat CHECK (VatRateCode NOT IN (N'0', N'KCT', N'KKKNT') OR VatAmount = 0),
    CONSTRAINT CK_fin_ArInvoiceLine_LineNo CHECK (LineNumber > 0)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_fin_ArInvoiceLine_InvoiceLine' AND object_id = OBJECT_ID(N'fin.ArInvoiceLine'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_fin_ArInvoiceLine_InvoiceLine ON fin.ArInvoiceLine (InvoiceId, LineNumber)
        INCLUDE (Amount, VatRateCode, VatAmount);
GO
-- backfill: one line per existing invoice (idempotent: only invoices without lines)
INSERT fin.ArInvoiceLine (TenantId, InvoiceId, LineNumber, Description, Amount, VatRateCode, VatAmount)
SELECT i.TenantId, i.Id, 1, LEFT(ISNULL(NULLIF(LTRIM(RTRIM(i.Description)), N''), N'Hàng hóa, dịch vụ'), 500), i.SubtotalAmount,
       CASE WHEN i.VatAmount = ROUND(i.SubtotalAmount * 0.10, 0) AND i.VatAmount > 0 THEN N'10'
            WHEN i.VatAmount = ROUND(i.SubtotalAmount * 0.08, 0) AND i.VatAmount > 0 THEN N'8'
            WHEN i.VatAmount = ROUND(i.SubtotalAmount * 0.05, 0) AND i.VatAmount > 0 THEN N'5'
            WHEN i.VatAmount = 0 THEN N'0'
            ELSE N'KHAC' END,
       i.VatAmount
FROM fin.ArInvoice i
WHERE NOT EXISTS (SELECT 1 FROM fin.ArInvoiceLine l WHERE l.InvoiceId = i.Id);
GO

-- Procurement, part 3: price-adjustment appendices of framework contracts and delivery schedules of purchase orders.
--   ctr.Appendix (existing, AppendixType PRICE_ADJUSTMENT) + new ctr.AppendixPriceItem ("phụ lục điều chỉnh giá"): a framework supply contract's
--     price list is changed by an approved appendix (workflow document type CONTRACT_APPENDIX) with an EffectiveDate. The original price list
--     (ctr.ContractPriceItem) is never edited after approval; the price that applies to an order is the one of the latest approved appendix whose
--     EffectiveDate <= the order date, else the original one: see ctr.fn_FrameworkPrices. Orders already approved keep the prices they were placed at.
--     An appendix may also add materials, change the maximum quantity, extend the expiry date (NewExpiryDate) or change the ceiling (NewCeiling).
--   pur.Delivery (existing since V002, unused until now) + new pur.DeliveryLine ("theo dõi đợt giao hàng"): planned deliveries of an order with
--     the quantity of each order line, the promised date (OriginalDate, kept when the date is moved) and the status
--     SCHEDULED -> IN_TRANSIT -> DELIVERED (when a goods receipt linked through inv.StockDocument.DeliveryId is posted), or DELAYED / CANCELLED.
-- New columns are NULL or have a default; the Appendix status check only gains CANCELLED: no existing row is modified.
-- Rollback: database/rollback/V034__price_appendix_deliveries.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
-- ---- price-adjustment appendix -------------------------------------------------------------------------------------------
IF COL_LENGTH(N'ctr.Appendix', N'EffectiveDate') IS NULL ALTER TABLE ctr.Appendix ADD EffectiveDate date NULL;
IF COL_LENGTH(N'ctr.Appendix', N'NewCeiling') IS NULL ALTER TABLE ctr.Appendix ADD NewCeiling decimal(19,4) NULL;
IF COL_LENGTH(N'ctr.Appendix', N'CancelReason') IS NULL ALTER TABLE ctr.Appendix ADD CancelReason nvarchar(500) NULL;
IF COL_LENGTH(N'ctr.Appendix', N'ApprovedAt') IS NULL ALTER TABLE ctr.Appendix ADD ApprovedAt datetime2(3) NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_ctr_Appendix_Status' AND definition LIKE N'%CANCELLED%')
BEGIN
    IF OBJECT_ID(N'ctr.CK_ctr_Appendix_Status', N'C') IS NOT NULL ALTER TABLE ctr.Appendix DROP CONSTRAINT CK_ctr_Appendix_Status;
    ALTER TABLE ctr.Appendix ADD CONSTRAINT CK_ctr_Appendix_Status CHECK (Status IN (N'DRAFT', N'PENDING_APPROVAL', N'APPROVED', N'REJECTED', N'CANCELLED'));
END
IF OBJECT_ID(N'ctr.CK_ctr_Appendix_NewCeiling', N'C') IS NULL
    ALTER TABLE ctr.Appendix ADD CONSTRAINT CK_ctr_Appendix_NewCeiling CHECK (NewCeiling IS NULL OR NewCeiling > 0);
GO
IF OBJECT_ID(N'ctr.AppendixPriceItem', N'U') IS NULL
CREATE TABLE ctr.AppendixPriceItem (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ctr_AppendixPriceItem PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_ctr_AppendixPriceItem_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    AppendixId bigint NOT NULL CONSTRAINT FK_ctr_AppendixPriceItem_AppendixId FOREIGN KEY REFERENCES ctr.Appendix (Id),
    [LineNo] int NOT NULL,
    MaterialId bigint NOT NULL CONSTRAINT FK_ctr_AppendixPriceItem_MaterialId FOREIGN KEY REFERENCES mat.Material (Id),
    UomId bigint NOT NULL CONSTRAINT FK_ctr_AppendixPriceItem_UomId FOREIGN KEY REFERENCES mat.Uom (Id),
    OldUnitPrice decimal(19,4) NULL,   -- price in force when the appendix was drafted (NULL: material added by the appendix)
    OldVatRate decimal(5,2) NULL,
    UnitPrice decimal(19,4) NOT NULL,
    VatRate decimal(5,2) NOT NULL,
    MaxQuantity decimal(19,4) NULL,    -- new cumulative maximum (NULL: no maximum)
    Note nvarchar(500) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_ctr_AppendixPriceItem_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_ctr_AppendixPriceItem_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    CONSTRAINT CK_ctr_AppendixPriceItem_UnitPrice CHECK (UnitPrice >= 0),
    CONSTRAINT CK_ctr_AppendixPriceItem_VatRate CHECK (VatRate BETWEEN 0 AND 100),
    CONSTRAINT CK_ctr_AppendixPriceItem_MaxQuantity CHECK (MaxQuantity IS NULL OR MaxQuantity > 0)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ctr_AppendixPriceItem_Material' AND object_id = OBJECT_ID(N'ctr.AppendixPriceItem'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_ctr_AppendixPriceItem_Material ON ctr.AppendixPriceItem (AppendixId, MaterialId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_AppendixPriceItem_MaterialId' AND object_id = OBJECT_ID(N'ctr.AppendixPriceItem'))
    CREATE NONCLUSTERED INDEX IX_ctr_AppendixPriceItem_MaterialId ON ctr.AppendixPriceItem (MaterialId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_AppendixPriceItem_UomId' AND object_id = OBJECT_ID(N'ctr.AppendixPriceItem'))
    CREATE NONCLUSTERED INDEX IX_ctr_AppendixPriceItem_UomId ON ctr.AppendixPriceItem (UomId);
GO
-- Price list of a framework contract in force on a date: per material the latest approved price appendix effective on that date, else the
-- original price list. Materials added by an appendix appear only from its effective date.
CREATE OR ALTER FUNCTION ctr.fn_FrameworkPrices (@contractId bigint, @onDate date)
RETURNS TABLE
AS RETURN
    SELECT x.MaterialId, x.UomId, x.UnitPrice, x.VatRate, x.MaxQuantity, x.AppendixId, x.AppendixNo, x.EffectiveDate,
           ISNULL(b.[LineNo], 1000 + x.[LineNo]) AS [LineNo]
    FROM (
        SELECT s.*, ROW_NUMBER() OVER (PARTITION BY s.MaterialId ORDER BY s.Rank DESC, s.EffectiveDate DESC, s.AppendixId DESC) AS rn
        FROM (
            SELECT pi.MaterialId, pi.UomId, pi.UnitPrice, pi.VatRate, pi.MaxQuantity, CAST(NULL AS bigint) AS AppendixId, CAST(NULL AS nvarchar(50)) AS AppendixNo,
                   CAST(NULL AS date) AS EffectiveDate, pi.[LineNo], 0 AS Rank
            FROM ctr.ContractPriceItem pi WHERE pi.ContractId = @contractId
            UNION ALL
            SELECT ai.MaterialId, ai.UomId, ai.UnitPrice, ai.VatRate, ai.MaxQuantity, a.Id, a.AppendixNo, a.EffectiveDate, ai.[LineNo], 1
            FROM ctr.AppendixPriceItem ai JOIN ctr.Appendix a ON a.Id = ai.AppendixId
            WHERE a.ContractId = @contractId AND a.AppendixType = N'PRICE_ADJUSTMENT' AND a.Status = N'APPROVED' AND a.EffectiveDate <= @onDate
        ) s
    ) x
    LEFT JOIN ctr.ContractPriceItem b ON b.ContractId = @contractId AND b.MaterialId = x.MaterialId
    WHERE x.rn = 1;
GO
-- ---- delivery schedule ---------------------------------------------------------------------------------------------------
IF COL_LENGTH(N'pur.Delivery', N'OriginalDate') IS NULL ALTER TABLE pur.Delivery ADD OriginalDate date NULL;
IF COL_LENGTH(N'pur.Delivery', N'DelayReason') IS NULL ALTER TABLE pur.Delivery ADD DelayReason nvarchar(500) NULL;
IF COL_LENGTH(N'pur.Delivery', N'CancelReason') IS NULL ALTER TABLE pur.Delivery ADD CancelReason nvarchar(500) NULL;
IF COL_LENGTH(N'pur.Delivery', N'DispatchedAt') IS NULL ALTER TABLE pur.Delivery ADD DispatchedAt datetime2(3) NULL;
IF COL_LENGTH(N'pur.Delivery', N'DispatchedBy') IS NULL ALTER TABLE pur.Delivery ADD DispatchedBy bigint NULL;
IF COL_LENGTH(N'pur.Delivery', N'StockDocumentId') IS NULL ALTER TABLE pur.Delivery ADD StockDocumentId bigint NULL;
GO
IF OBJECT_ID(N'pur.FK_pur_Delivery_DispatchedBy', N'F') IS NULL
    ALTER TABLE pur.Delivery ADD CONSTRAINT FK_pur_Delivery_DispatchedBy FOREIGN KEY (DispatchedBy) REFERENCES core.AppUser (Id);
IF OBJECT_ID(N'pur.FK_pur_Delivery_StockDocumentId', N'F') IS NULL
    ALTER TABLE pur.Delivery ADD CONSTRAINT FK_pur_Delivery_StockDocumentId FOREIGN KEY (StockDocumentId) REFERENCES inv.StockDocument (Id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_Delivery_DispatchedBy' AND object_id = OBJECT_ID(N'pur.Delivery'))
    CREATE NONCLUSTERED INDEX IX_pur_Delivery_DispatchedBy ON pur.Delivery (DispatchedBy) WHERE DispatchedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_Delivery_StockDocumentId' AND object_id = OBJECT_ID(N'pur.Delivery'))
    CREATE NONCLUSTERED INDEX IX_pur_Delivery_StockDocumentId ON pur.Delivery (StockDocumentId) WHERE StockDocumentId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_Delivery_Status_ExpectedDate' AND object_id = OBJECT_ID(N'pur.Delivery'))
    CREATE NONCLUSTERED INDEX IX_pur_Delivery_Status_ExpectedDate ON pur.Delivery (TenantId, Status, ExpectedDate) INCLUDE (PoId);
GO
IF OBJECT_ID(N'pur.DeliveryLine', N'U') IS NULL
CREATE TABLE pur.DeliveryLine (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_pur_DeliveryLine PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_pur_DeliveryLine_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    DeliveryId bigint NOT NULL CONSTRAINT FK_pur_DeliveryLine_DeliveryId FOREIGN KEY REFERENCES pur.Delivery (Id),
    PoLineId bigint NOT NULL CONSTRAINT FK_pur_DeliveryLine_PoLineId FOREIGN KEY REFERENCES pur.PurchaseOrderLine (Id),
    PlannedQuantity decimal(19,4) NOT NULL,
    Note nvarchar(500) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_pur_DeliveryLine_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_pur_DeliveryLine_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    CONSTRAINT CK_pur_DeliveryLine_PlannedQuantity CHECK (PlannedQuantity > 0)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_pur_DeliveryLine_PoLine' AND object_id = OBJECT_ID(N'pur.DeliveryLine'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_pur_DeliveryLine_PoLine ON pur.DeliveryLine (DeliveryId, PoLineId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_DeliveryLine_PoLineId' AND object_id = OBJECT_ID(N'pur.DeliveryLine'))
    CREATE NONCLUSTERED INDEX IX_pur_DeliveryLine_PoLineId ON pur.DeliveryLine (PoLineId);
GO

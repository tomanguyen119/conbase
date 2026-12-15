-- Contract liquidation minutes + tender result history:
--   * ctr.Liquidation gets what the printed "biên bản thanh lý hợp đồng" needs: its number, place of signing and the representatives of both parties
--     (name, title). Figures stay those of the final settlement (acp.FinalSettlement), already copied to the row.
--   * tnd.TenderStatusHistory: every status change of a tender package (prepared, price submitted / approved, bid submitted, opened, won / lost,
--     cancelled) with the time, the user, the bid price at that moment and the note (result note / cancellation reason). Written by the application
--     in the same transaction as the change. Existing packages get a backfilled start row and, when finished, their result row.
-- Rollback: database/rollback/V046__liquidation_tender_history.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'ctr.Liquidation', N'LiquidationNo') IS NULL
ALTER TABLE ctr.Liquidation ADD
    LiquidationNo nvarchar(30) NULL,
    Place nvarchar(255) NULL,
    OwnerRepName nvarchar(150) NULL,
    OwnerRepTitle nvarchar(150) NULL,
    PartnerRepName nvarchar(150) NULL,
    PartnerRepTitle nvarchar(150) NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ctr_Liquidation_No' AND object_id = OBJECT_ID(N'ctr.Liquidation'))
CREATE UNIQUE NONCLUSTERED INDEX UX_ctr_Liquidation_No ON ctr.Liquidation (TenantId, LiquidationNo) WHERE LiquidationNo IS NOT NULL;
GO
IF OBJECT_ID(N'tnd.TenderStatusHistory', N'U') IS NULL
CREATE TABLE tnd.TenderStatusHistory (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_tnd_TenderStatusHistory PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL,
    TenderPackageId bigint NOT NULL,
    FromStatus nvarchar(30) NULL,
    ToStatus nvarchar(30) NOT NULL,
    ResultDate date NULL,
    BidPrice decimal(19,4) NULL,
    Note nvarchar(2000) NULL,
    IsBackfill bit NOT NULL CONSTRAINT DF_tnd_TenderStatusHistory_IsBackfill DEFAULT (0),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_tnd_TenderStatusHistory_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL,
    CONSTRAINT FK_tnd_TenderStatusHistory_TenantId FOREIGN KEY (TenantId) REFERENCES core.Tenant(Id),
    CONSTRAINT FK_tnd_TenderStatusHistory_TenderPackageId FOREIGN KEY (TenderPackageId) REFERENCES tnd.TenderPackage(Id),
    CONSTRAINT FK_tnd_TenderStatusHistory_CreatedBy FOREIGN KEY (CreatedBy) REFERENCES core.AppUser(Id),
    CONSTRAINT CK_tnd_TenderStatusHistory_ToStatus CHECK (ToStatus IN (N'PREPARING', N'PRICE_APPROVAL', N'SUBMITTED', N'OPENED', N'WON', N'LOST', N'CANCELLED'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_tnd_TenderStatusHistory_Package' AND object_id = OBJECT_ID(N'tnd.TenderStatusHistory'))
CREATE NONCLUSTERED INDEX IX_tnd_TenderStatusHistory_Package ON tnd.TenderStatusHistory (TenderPackageId, Id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_tnd_TenderStatusHistory_TenantId' AND object_id = OBJECT_ID(N'tnd.TenderStatusHistory'))
CREATE NONCLUSTERED INDEX IX_tnd_TenderStatusHistory_TenantId ON tnd.TenderStatusHistory (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_tnd_TenderStatusHistory_CreatedBy' AND object_id = OBJECT_ID(N'tnd.TenderStatusHistory'))
CREATE NONCLUSTERED INDEX IX_tnd_TenderStatusHistory_CreatedBy ON tnd.TenderStatusHistory (CreatedBy) WHERE CreatedBy IS NOT NULL;
GO
-- backfill (only packages without history, so a re-run adds nothing)
INSERT tnd.TenderStatusHistory (TenantId, TenderPackageId, FromStatus, ToStatus, Note, IsBackfill, CreatedAt, CreatedBy)
SELECT t.TenantId, t.Id, NULL, N'PREPARING', N'Ghi nhận khi nâng cấp (V046)', 1, t.CreatedAt, t.CreatedBy
FROM tnd.TenderPackage t
WHERE NOT EXISTS (SELECT 1 FROM tnd.TenderStatusHistory h WHERE h.TenderPackageId = t.Id);
INSERT tnd.TenderStatusHistory (TenantId, TenderPackageId, FromStatus, ToStatus, ResultDate, BidPrice, Note, IsBackfill, CreatedAt, CreatedBy)
SELECT t.TenantId, t.Id, NULL, t.Status, t.ResultDate, t.BidPrice, t.ResultNote, 1, COALESCE(t.UpdatedAt, t.CreatedAt), t.UpdatedBy
FROM tnd.TenderPackage t
WHERE t.Status <> N'PREPARING'
  AND NOT EXISTS (SELECT 1 FROM tnd.TenderStatusHistory h WHERE h.TenderPackageId = t.Id AND h.ToStatus = t.Status);
GO

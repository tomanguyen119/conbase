-- V073 Carbon (group D item 15): material delivered straight to site.
--   A purchase-order line that is invoiced (supplier invoice line matched to the order line, invoice POSTED) but never received into a warehouse is
--   material delivered straight to the site: the synchronisation records it as a MATERIAL activity with SourceType DIRECT_DELIVERY
--   (SourceId = fin.ApInvoiceLineMatch.Id, quantity in the material's base unit). As soon as the order line is received into a warehouse the record is
--   voided (the material is then counted when it is issued), so nothing is counted twice.
-- Only the allowed values of esg.ActivityRecord.SourceType change. No data is written.
-- Rollback: database/rollback/V073__carbon_direct_delivery.down.sql (refused while DIRECT_DELIVERY records exist).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_esg_ActivityRecord_SourceType' AND parent_object_id = OBJECT_ID(N'esg.ActivityRecord')
           AND definition NOT LIKE N'%DIRECT_DELIVERY%')
    ALTER TABLE esg.ActivityRecord DROP CONSTRAINT CK_esg_ActivityRecord_SourceType;
GO
IF OBJECT_ID(N'esg.CK_esg_ActivityRecord_SourceType', N'C') IS NULL
    ALTER TABLE esg.ActivityRecord ADD CONSTRAINT CK_esg_ActivityRecord_SourceType
        CHECK (SourceType IN (N'MANUAL', N'STOCK_ISSUE', N'STOCK_RETURN', N'EQUIPMENT_USAGE', N'DIRECT_DELIVERY'));
GO

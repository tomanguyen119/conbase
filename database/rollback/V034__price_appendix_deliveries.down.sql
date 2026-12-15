-- Rollback of V034__price_appendix_deliveries.sql (run with the migration account, after a backup).
-- Drops the price lines of appendices and the delivery lines (data in these tables is lost: export first if needed) and the new columns.
-- Appendix rows (ctr.Appendix) stay, with their status; CANCELLED appendices become REJECTED so the original status check can be restored.
-- Contracts keep the expiry date / ceiling set by approved appendices. Orders keep the prices they were placed at.
-- Delivery rows (pur.Delivery) stay with their status; goods receipts keep inv.StockDocument.DeliveryId (column from V002).
-- Workflow definitions of type CONTRACT_APPENDIX are left in place (inert).
-- After running, delete the V034 row of dbo.SchemaVersion so the migration can be applied again.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'ctr.fn_FrameworkPrices', N'IF') IS NOT NULL DROP FUNCTION ctr.fn_FrameworkPrices;
IF OBJECT_ID(N'ctr.AppendixPriceItem', N'U') IS NOT NULL DROP TABLE ctr.AppendixPriceItem;
IF OBJECT_ID(N'pur.DeliveryLine', N'U') IS NOT NULL DROP TABLE pur.DeliveryLine;
GO
UPDATE ctr.Appendix SET Status = N'REJECTED' WHERE Status = N'CANCELLED';
IF OBJECT_ID(N'ctr.CK_ctr_Appendix_Status', N'C') IS NOT NULL ALTER TABLE ctr.Appendix DROP CONSTRAINT CK_ctr_Appendix_Status;
ALTER TABLE ctr.Appendix ADD CONSTRAINT CK_ctr_Appendix_Status CHECK (Status IN (N'DRAFT', N'PENDING_APPROVAL', N'APPROVED', N'REJECTED'));
IF OBJECT_ID(N'ctr.CK_ctr_Appendix_NewCeiling', N'C') IS NOT NULL ALTER TABLE ctr.Appendix DROP CONSTRAINT CK_ctr_Appendix_NewCeiling;
GO
IF COL_LENGTH(N'ctr.Appendix', N'EffectiveDate') IS NOT NULL ALTER TABLE ctr.Appendix DROP COLUMN EffectiveDate;
IF COL_LENGTH(N'ctr.Appendix', N'NewCeiling') IS NOT NULL ALTER TABLE ctr.Appendix DROP COLUMN NewCeiling;
IF COL_LENGTH(N'ctr.Appendix', N'CancelReason') IS NOT NULL ALTER TABLE ctr.Appendix DROP COLUMN CancelReason;
IF COL_LENGTH(N'ctr.Appendix', N'ApprovedAt') IS NOT NULL ALTER TABLE ctr.Appendix DROP COLUMN ApprovedAt;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_Delivery_Status_ExpectedDate' AND object_id = OBJECT_ID(N'pur.Delivery'))
    DROP INDEX IX_pur_Delivery_Status_ExpectedDate ON pur.Delivery;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_Delivery_StockDocumentId' AND object_id = OBJECT_ID(N'pur.Delivery'))
    DROP INDEX IX_pur_Delivery_StockDocumentId ON pur.Delivery;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_Delivery_DispatchedBy' AND object_id = OBJECT_ID(N'pur.Delivery'))
    DROP INDEX IX_pur_Delivery_DispatchedBy ON pur.Delivery;
IF OBJECT_ID(N'pur.FK_pur_Delivery_StockDocumentId', N'F') IS NOT NULL ALTER TABLE pur.Delivery DROP CONSTRAINT FK_pur_Delivery_StockDocumentId;
IF OBJECT_ID(N'pur.FK_pur_Delivery_DispatchedBy', N'F') IS NOT NULL ALTER TABLE pur.Delivery DROP CONSTRAINT FK_pur_Delivery_DispatchedBy;
GO
IF COL_LENGTH(N'pur.Delivery', N'OriginalDate') IS NOT NULL ALTER TABLE pur.Delivery DROP COLUMN OriginalDate;
IF COL_LENGTH(N'pur.Delivery', N'DelayReason') IS NOT NULL ALTER TABLE pur.Delivery DROP COLUMN DelayReason;
IF COL_LENGTH(N'pur.Delivery', N'CancelReason') IS NOT NULL ALTER TABLE pur.Delivery DROP COLUMN CancelReason;
IF COL_LENGTH(N'pur.Delivery', N'DispatchedAt') IS NOT NULL ALTER TABLE pur.Delivery DROP COLUMN DispatchedAt;
IF COL_LENGTH(N'pur.Delivery', N'DispatchedBy') IS NOT NULL ALTER TABLE pur.Delivery DROP COLUMN DispatchedBy;
IF COL_LENGTH(N'pur.Delivery', N'StockDocumentId') IS NOT NULL ALTER TABLE pur.Delivery DROP COLUMN StockDocumentId;
GO

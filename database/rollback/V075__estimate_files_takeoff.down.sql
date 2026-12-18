-- Rollback of V075. Refused while estimate dossiers, takeoff lines or BOQs of the new types (DESIGN, INVESTMENT, SETTLEMENT) exist, or a BOQ item
-- takes its quantity from takeoff: without the tables / columns that data would be lost. Remove or archive them with the estimators first.
-- Type settings (est.EstimateTypeConfig), work codes and item notes are dropped (they hold no figure).
-- Back up first; run as the migration login; DELETE dbo.SchemaVersion WHERE Version = 75; deploy the application version before V075.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'est.EstimateFile', N'U') IS NOT NULL AND EXISTS (SELECT 1 FROM est.EstimateFile)
    THROW 50075, N'V075 rollback refused: estimate dossiers exist (est.EstimateFile).', 1;
IF OBJECT_ID(N'est.TakeoffLine', N'U') IS NOT NULL AND EXISTS (SELECT 1 FROM est.TakeoffLine)
    THROW 50075, N'V075 rollback refused: quantity takeoff lines exist (est.TakeoffLine).', 1;
IF EXISTS (SELECT 1 FROM est.Boq WHERE BoqType IN (N'DESIGN', N'INVESTMENT', N'SETTLEMENT'))
    THROW 50075, N'V075 rollback refused: BOQs of type DESIGN, INVESTMENT or SETTLEMENT exist (est.Boq).', 1;
GO
IF COL_LENGTH(N'est.BoqItem', N'QuantitySource') IS NOT NULL
   AND EXISTS (SELECT 1 FROM est.BoqItem WHERE QuantitySource <> N'MANUAL')
    THROW 50075, N'V075 rollback refused: BOQ items take their quantity from takeoff (est.BoqItem.QuantitySource).', 1;
GO
IF OBJECT_ID(N'est.TakeoffLine', N'U') IS NOT NULL DROP TABLE est.TakeoffLine;
GO
IF COL_LENGTH(N'est.Estimate', N'BoqContentRevision') IS NOT NULL ALTER TABLE est.Estimate DROP COLUMN BoqContentRevision;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_BoqItem_Sheet' AND object_id = OBJECT_ID(N'est.BoqItem')) DROP INDEX IX_est_BoqItem_Sheet ON est.BoqItem;
IF OBJECT_ID(N'est.CK_est_BoqItem_QuantitySource', N'C') IS NOT NULL ALTER TABLE est.BoqItem DROP CONSTRAINT CK_est_BoqItem_QuantitySource;
IF OBJECT_ID(N'est.DF_est_BoqItem_QuantitySource', N'D') IS NOT NULL ALTER TABLE est.BoqItem DROP CONSTRAINT DF_est_BoqItem_QuantitySource;
IF COL_LENGTH(N'est.BoqItem', N'QuantitySource') IS NOT NULL ALTER TABLE est.BoqItem DROP COLUMN QuantitySource;
IF COL_LENGTH(N'est.BoqItem', N'WorkCode') IS NOT NULL ALTER TABLE est.BoqItem DROP COLUMN WorkCode;
IF COL_LENGTH(N'est.BoqItem', N'Note') IS NOT NULL ALTER TABLE est.BoqItem DROP COLUMN Note;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_est_Boq_FileVariantVersion' AND object_id = OBJECT_ID(N'est.Boq')) DROP INDEX UX_est_Boq_FileVariantVersion ON est.Boq;
IF OBJECT_ID(N'est.CK_est_Boq_Variant', N'C') IS NOT NULL ALTER TABLE est.Boq DROP CONSTRAINT CK_est_Boq_Variant;
IF OBJECT_ID(N'est.CK_est_Boq_QuantityDecimals', N'C') IS NOT NULL ALTER TABLE est.Boq DROP CONSTRAINT CK_est_Boq_QuantityDecimals;
IF OBJECT_ID(N'est.DF_est_Boq_QuantityDecimals', N'D') IS NOT NULL ALTER TABLE est.Boq DROP CONSTRAINT DF_est_Boq_QuantityDecimals;
IF OBJECT_ID(N'est.DF_est_Boq_ContentRevision', N'D') IS NOT NULL ALTER TABLE est.Boq DROP CONSTRAINT DF_est_Boq_ContentRevision;
IF OBJECT_ID(N'est.FK_est_Boq_EstimateFileId', N'F') IS NOT NULL ALTER TABLE est.Boq DROP CONSTRAINT FK_est_Boq_EstimateFileId;
IF COL_LENGTH(N'est.Boq', N'EstimateFileId') IS NOT NULL ALTER TABLE est.Boq DROP COLUMN EstimateFileId, VariantCode, VariantName, RevisionNote, QuantityDecimals, ContentRevision;
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_est_Boq_BoqType' AND definition LIKE N'%SETTLEMENT%')
    ALTER TABLE est.Boq DROP CONSTRAINT CK_est_Boq_BoqType;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_est_Boq_BoqType')
    ALTER TABLE est.Boq ADD CONSTRAINT CK_est_Boq_BoqType CHECK (BoqType IN (N'TENDER', N'CONTRACT', N'BASELINE', N'VARIATION', N'CONSTRUCTION'));
GO
IF OBJECT_ID(N'est.EstimateTypeConfig', N'U') IS NOT NULL DROP TABLE est.EstimateTypeConfig;
IF OBJECT_ID(N'est.EstimateFile', N'U') IS NOT NULL DROP TABLE est.EstimateFile;
GO

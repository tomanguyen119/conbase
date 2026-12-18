-- Rollback of V077. Refused while unit price analysis, applied price books, own cost summary templates or calculated cost lines exist: without the tables /
-- columns that data would be lost (prices of analysed lines could no longer be explained). The automatically created "Mặc định (tương thích)" templates are
-- removed when no estimate uses them.
-- Back up first; run as the migration login; DELETE dbo.SchemaVersion WHERE Version = 77; deploy the application version before V077.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
-- One batch: a refusal (THROW) stops the batch, so nothing is dropped even when run without sqlcmd -b.
IF OBJECT_ID(N'est.BoqItemResource', N'U') IS NOT NULL
BEGIN
    IF EXISTS (SELECT 1 FROM est.BoqItemResource) THROW 50077, N'V077 rollback refused: unit price analysis exists (est.BoqItemResource).', 1;
END;
IF COL_LENGTH(N'est.BoqItem', N'PriceSource') IS NOT NULL
BEGIN
    IF EXISTS (SELECT 1 FROM est.BoqItem WHERE PriceSource <> N'MANUAL' OR CoefMaterial <> 1 OR CoefLabor <> 1 OR CoefEquipment <> 1)
        THROW 50077, N'V077 rollback refused: BOQ lines priced by analysis exist (est.BoqItem.PriceSource).', 1;
END;
IF OBJECT_ID(N'est.BoqPriceSource', N'U') IS NOT NULL
BEGIN
    IF EXISTS (SELECT 1 FROM est.BoqPriceSource) THROW 50077, N'V077 rollback refused: price books applied to BOQs exist (est.BoqPriceSource).', 1;
END;
IF OBJECT_ID(N'est.EstimateCostLine', N'U') IS NOT NULL
BEGIN
    IF EXISTS (SELECT 1 FROM est.EstimateCostLine) THROW 50077, N'V077 rollback refused: calculated cost summaries exist (est.EstimateCostLine).', 1;
END;
IF OBJECT_ID(N'est.CalcTemplate', N'U') IS NOT NULL
BEGIN
    IF EXISTS (SELECT 1 FROM est.CalcTemplate WHERE IsCompat = 0) THROW 50077, N'V077 rollback refused: cost summary templates exist (est.CalcTemplate).', 1;
END;
IF COL_LENGTH(N'est.Estimate', N'CalcTemplateId') IS NOT NULL
BEGIN
    IF EXISTS (SELECT 1 FROM est.Estimate WHERE CalcTemplateId IS NOT NULL) THROW 50077, N'V077 rollback refused: estimates calculated with a template exist.', 1;
END;

IF OBJECT_ID(N'est.EstimateCostLine', N'U') IS NOT NULL DROP TABLE est.EstimateCostLine;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_Estimate_CalcTemplateId' AND object_id = OBJECT_ID(N'est.Estimate'))
    DROP INDEX IX_est_Estimate_CalcTemplateId ON est.Estimate;
IF OBJECT_ID(N'est.FK_est_Estimate_CalcTemplateId', N'F') IS NOT NULL ALTER TABLE est.Estimate DROP CONSTRAINT FK_est_Estimate_CalcTemplateId;
IF COL_LENGTH(N'est.Estimate', N'CalcTemplateId') IS NOT NULL ALTER TABLE est.Estimate DROP COLUMN CalcTemplateId;
IF COL_LENGTH(N'est.Estimate', N'CalcInputs') IS NOT NULL ALTER TABLE est.Estimate DROP COLUMN CalcInputs;
IF COL_LENGTH(N'est.Estimate', N'InputHash') IS NOT NULL ALTER TABLE est.Estimate DROP COLUMN InputHash;
IF OBJECT_ID(N'est.CalcTemplateLine', N'U') IS NOT NULL DROP TABLE est.CalcTemplateLine;
IF OBJECT_ID(N'est.CalcTemplate', N'U') IS NOT NULL DROP TABLE est.CalcTemplate;
IF OBJECT_ID(N'est.BoqPriceSource', N'U') IS NOT NULL DROP TABLE est.BoqPriceSource;
IF OBJECT_ID(N'est.BoqItemResource', N'U') IS NOT NULL DROP TABLE est.BoqItemResource;
IF OBJECT_ID(N'est.CK_est_BoqItem_PriceSource', N'C') IS NOT NULL ALTER TABLE est.BoqItem DROP CONSTRAINT CK_est_BoqItem_PriceSource;
IF OBJECT_ID(N'est.CK_est_BoqItem_Coefficients', N'C') IS NOT NULL ALTER TABLE est.BoqItem DROP CONSTRAINT CK_est_BoqItem_Coefficients;
IF OBJECT_ID(N'est.DF_est_BoqItem_PriceSource', N'D') IS NOT NULL ALTER TABLE est.BoqItem DROP CONSTRAINT DF_est_BoqItem_PriceSource;
IF OBJECT_ID(N'est.DF_est_BoqItem_CoefMaterial', N'D') IS NOT NULL ALTER TABLE est.BoqItem DROP CONSTRAINT DF_est_BoqItem_CoefMaterial;
IF OBJECT_ID(N'est.DF_est_BoqItem_CoefLabor', N'D') IS NOT NULL ALTER TABLE est.BoqItem DROP CONSTRAINT DF_est_BoqItem_CoefLabor;
IF OBJECT_ID(N'est.DF_est_BoqItem_CoefEquipment', N'D') IS NOT NULL ALTER TABLE est.BoqItem DROP CONSTRAINT DF_est_BoqItem_CoefEquipment;
IF COL_LENGTH(N'est.BoqItem', N'PriceSource') IS NOT NULL ALTER TABLE est.BoqItem DROP COLUMN PriceSource;
IF COL_LENGTH(N'est.BoqItem', N'NormId') IS NOT NULL ALTER TABLE est.BoqItem DROP COLUMN NormId;
IF COL_LENGTH(N'est.BoqItem', N'MaterialCost') IS NOT NULL ALTER TABLE est.BoqItem DROP COLUMN MaterialCost;
IF COL_LENGTH(N'est.BoqItem', N'LaborCost') IS NOT NULL ALTER TABLE est.BoqItem DROP COLUMN LaborCost;
IF COL_LENGTH(N'est.BoqItem', N'EquipmentCost') IS NOT NULL ALTER TABLE est.BoqItem DROP COLUMN EquipmentCost;
IF COL_LENGTH(N'est.BoqItem', N'CoefMaterial') IS NOT NULL ALTER TABLE est.BoqItem DROP COLUMN CoefMaterial;
IF COL_LENGTH(N'est.BoqItem', N'CoefLabor') IS NOT NULL ALTER TABLE est.BoqItem DROP COLUMN CoefLabor;
IF COL_LENGTH(N'est.BoqItem', N'CoefEquipment') IS NOT NULL ALTER TABLE est.BoqItem DROP COLUMN CoefEquipment;
GO

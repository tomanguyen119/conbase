-- Rollback of V076. Refused while any library row exists (legal documents, resources, norm books, price books): without the tables that data would be
-- lost, and later phases snapshot it into estimates. Export / remove the library with the estimators first.
-- Back up first; run as the migration login; DELETE dbo.SchemaVersion WHERE Version = 76; deploy the application version before V076.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
-- One batch: a refusal (THROW) stops the batch, so nothing is dropped even when run without sqlcmd -b.
IF OBJECT_ID(N'est.LegalDocument', N'U') IS NOT NULL
BEGIN
    IF EXISTS (SELECT 1 FROM est.LegalDocument) THROW 50076, N'V076 rollback refused: legal documents exist (est.LegalDocument).', 1;
END;
IF OBJECT_ID(N'est.Resource', N'U') IS NOT NULL
BEGIN
    IF EXISTS (SELECT 1 FROM est.Resource) THROW 50076, N'V076 rollback refused: estimating resources exist (est.Resource).', 1;
END;
IF OBJECT_ID(N'est.NormSet', N'U') IS NOT NULL
BEGIN
    IF EXISTS (SELECT 1 FROM est.NormSet) THROW 50076, N'V076 rollback refused: norm books exist (est.NormSet).', 1;
END;
IF OBJECT_ID(N'est.PriceSet', N'U') IS NOT NULL
BEGIN
    IF EXISTS (SELECT 1 FROM est.PriceSet) THROW 50076, N'V076 rollback refused: price books exist (est.PriceSet).', 1;
END;
IF OBJECT_ID(N'est.TR_est_ResourcePrice_ReadOnly', N'TR') IS NOT NULL DROP TRIGGER est.TR_est_ResourcePrice_ReadOnly;
IF OBJECT_ID(N'est.TR_est_NormComponent_ReadOnly', N'TR') IS NOT NULL DROP TRIGGER est.TR_est_NormComponent_ReadOnly;
IF OBJECT_ID(N'est.TR_est_Norm_ReadOnly', N'TR') IS NOT NULL DROP TRIGGER est.TR_est_Norm_ReadOnly;
IF OBJECT_ID(N'est.ResourcePrice', N'U') IS NOT NULL DROP TABLE est.ResourcePrice;
IF OBJECT_ID(N'est.PriceSet', N'U') IS NOT NULL DROP TABLE est.PriceSet;
IF OBJECT_ID(N'est.NormComponent', N'U') IS NOT NULL DROP TABLE est.NormComponent;
IF OBJECT_ID(N'est.Norm', N'U') IS NOT NULL DROP TABLE est.Norm;
IF OBJECT_ID(N'est.NormSet', N'U') IS NOT NULL DROP TABLE est.NormSet;
IF OBJECT_ID(N'est.Resource', N'U') IS NOT NULL DROP TABLE est.Resource;
IF OBJECT_ID(N'est.LegalDocument', N'U') IS NOT NULL DROP TABLE est.LegalDocument;
GO

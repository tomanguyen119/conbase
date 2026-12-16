-- Rollback V066 (commercial ↔ construction mapping, construction BOQ type).
-- Refused while construction BOQs exist: the old BoqType CHECK cannot hold them and deleting a BOQ is a business decision
-- (move / cancel them first). Mapping versions and their lines are LOST; BOQs, estimates, budgets, contracts are kept.
-- Run with the migration login: sqlcmd -b -i V066__boq_mapping.down.sql, then DELETE dbo.SchemaVersion WHERE Version = 66.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF EXISTS (SELECT 1 FROM est.Boq WHERE BoqType = N'CONSTRUCTION')
    THROW 50066, N'V066 rollback refused: construction BOQs exist (est.Boq.BoqType = CONSTRUCTION). Move or remove them first.', 1;
GO
BEGIN TRANSACTION;
IF OBJECT_ID(N'est.BoqMappingLine', N'U') IS NOT NULL DROP TABLE est.BoqMappingLine;
IF OBJECT_ID(N'est.BoqMapping', N'U') IS NOT NULL DROP TABLE est.BoqMapping;
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_est_Boq_BoqType')
    ALTER TABLE est.Boq DROP CONSTRAINT CK_est_Boq_BoqType;
ALTER TABLE est.Boq ADD CONSTRAINT CK_est_Boq_BoqType CHECK (BoqType IN (N'TENDER', N'CONTRACT', N'BASELINE', N'VARIATION'));
COMMIT;
GO

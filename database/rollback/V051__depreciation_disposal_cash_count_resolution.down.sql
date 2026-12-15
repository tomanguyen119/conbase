-- Rollback V051 (run with the migration login, after a backup; then delete the V051 row from dbo.SchemaVersion and go back to the app before V051).
-- Refuses (RAISERROR, nothing changed) while a depreciation run is POSTED: its project postings (fin.ProjectLedger, source EQUIPMENT_DEPRECIATION)
-- would stay without their run. Cancel the runs in the application first (their postings are reversed), or restore the backup taken before V051.
-- Lost when it runs: the depreciation runs and their asset / project rows, the link between other receipts / payments and a disposal (the vouchers
-- stay), and how asset count differences were handled (the asset changes made stay).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
DECLARE @posted int = 0;
IF OBJECT_ID(N'eqp.DepreciationRun', N'U') IS NOT NULL   -- dynamic: the table is gone when the script runs a second time
    EXEC sp_executesql N'SELECT @n = COUNT(*) FROM eqp.DepreciationRun WHERE Status = N''POSTED''', N'@n int OUTPUT', @n = @posted OUTPUT;
IF @posted > 0
BEGIN
    RAISERROR (N'V051 rollback refused: posted depreciation runs exist (eqp.DepreciationRun Status = POSTED). Cancel them first or restore the backup.', 16, 1);
    SET NOEXEC ON;
END
GO
BEGIN TRANSACTION;
IF OBJECT_ID(N'eqp.DepreciationAllocation', N'U') IS NOT NULL DROP TABLE eqp.DepreciationAllocation;
IF COL_LENGTH('eqp.Depreciation', 'RunId') IS NOT NULL
BEGIN
    EXEC (N'DELETE FROM eqp.Depreciation WHERE RunId IS NOT NULL');
    IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_eqp_Depreciation_Run' AND object_id = OBJECT_ID(N'eqp.Depreciation')) DROP INDEX UX_eqp_Depreciation_Run ON eqp.Depreciation;
    IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_eqp_Depreciation_Legacy' AND object_id = OBJECT_ID(N'eqp.Depreciation')) DROP INDEX UX_eqp_Depreciation_Legacy ON eqp.Depreciation;
    IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_Depreciation_EquipmentId' AND object_id = OBJECT_ID(N'eqp.Depreciation')) DROP INDEX IX_eqp_Depreciation_EquipmentId ON eqp.Depreciation;
    IF OBJECT_ID(N'eqp.FK_eqp_Depreciation_RunId', N'F') IS NOT NULL ALTER TABLE eqp.Depreciation DROP CONSTRAINT FK_eqp_Depreciation_RunId;
    ALTER TABLE eqp.Depreciation DROP COLUMN RunId;
    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_eqp_Depreciation_1' AND object_id = OBJECT_ID(N'eqp.Depreciation'))
        CREATE UNIQUE NONCLUSTERED INDEX UX_eqp_Depreciation_1 ON eqp.Depreciation (EquipmentId, FiscalPeriodId);
END
IF OBJECT_ID(N'eqp.DepreciationRun', N'U') IS NOT NULL DROP TABLE eqp.DepreciationRun;

IF COL_LENGTH('pay.CashVoucher', 'EquipmentDisposalId') IS NOT NULL
BEGIN
    IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_pay_CashVoucher_Disposal') ALTER TABLE pay.CashVoucher DROP CONSTRAINT CK_pay_CashVoucher_Disposal;
    IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_CashVoucher_EquipmentDisposalId' AND object_id = OBJECT_ID(N'pay.CashVoucher')) DROP INDEX IX_pay_CashVoucher_EquipmentDisposalId ON pay.CashVoucher;
    IF OBJECT_ID(N'pay.FK_pay_CashVoucher_EquipmentDisposalId', N'F') IS NOT NULL ALTER TABLE pay.CashVoucher DROP CONSTRAINT FK_pay_CashVoucher_EquipmentDisposalId;
    ALTER TABLE pay.CashVoucher DROP COLUMN EquipmentDisposalId;
END

IF COL_LENGTH('eqp.AssetCountLine', 'ResolvedAction') IS NOT NULL
BEGIN
    IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_eqp_AssetCountLine_Resolved') ALTER TABLE eqp.AssetCountLine DROP CONSTRAINT CK_eqp_AssetCountLine_Resolved;
    IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_AssetCountLine_ResolvedBy' AND object_id = OBJECT_ID(N'eqp.AssetCountLine')) DROP INDEX IX_eqp_AssetCountLine_ResolvedBy ON eqp.AssetCountLine;
    IF OBJECT_ID(N'eqp.FK_eqp_AssetCountLine_ResolvedBy', N'F') IS NOT NULL ALTER TABLE eqp.AssetCountLine DROP CONSTRAINT FK_eqp_AssetCountLine_ResolvedBy;
    ALTER TABLE eqp.AssetCountLine DROP COLUMN ResolvedAction, ResolutionNote, ResolvedAt, ResolvedBy;
END
COMMIT TRANSACTION;
GO
SET NOEXEC OFF;
GO

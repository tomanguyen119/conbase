-- Rollback V049: drops bank connections (and their run history), the statement Format column and the two guarantee checks.
-- REFUSES to run (RAISERROR, nothing changed) while a bid bond is recorded on a tender package (guarantee without contract): the application before
-- V049 cannot show it. Release / delete those with an approved plan, or restore the pre-V049 backup.
-- Lost on rollback: bank connection settings (the encrypted secrets – they must be entered again) and the fetch history; statements fetched through
-- a connection stay as ordinary statements (only the Format label is dropped).
-- Back up first; run as the migration login; delete the V049 row from dbo.SchemaVersion; redeploy the application version before V049.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF EXISTS (SELECT 1 FROM ctr.Guarantee WHERE ContractId IS NULL AND TenderPackageId IS NOT NULL)
BEGIN
    RAISERROR(N'V049 rollback stopped: bid bonds on tender packages exist. Nothing was changed.', 16, 1);
    SET NOEXEC ON;
END
GO
IF OBJECT_ID(N'pay.BankConnectionRun', N'U') IS NOT NULL DROP TABLE pay.BankConnectionRun;
IF OBJECT_ID(N'pay.BankConnection', N'U') IS NOT NULL DROP TABLE pay.BankConnection;
GO
IF OBJECT_ID(N'pay.CK_pay_BankStatement_Format', N'C') IS NOT NULL ALTER TABLE pay.BankStatement DROP CONSTRAINT CK_pay_BankStatement_Format;
IF OBJECT_ID(N'pay.DF_pay_BankStatement_Format', N'D') IS NOT NULL ALTER TABLE pay.BankStatement DROP CONSTRAINT DF_pay_BankStatement_Format;
IF COL_LENGTH(N'pay.BankStatement', N'Format') IS NOT NULL ALTER TABLE pay.BankStatement DROP COLUMN Format;
GO
IF OBJECT_ID(N'ctr.CK_ctr_Guarantee_OneOwner', N'C') IS NOT NULL ALTER TABLE ctr.Guarantee DROP CONSTRAINT CK_ctr_Guarantee_OneOwner;
IF OBJECT_ID(N'ctr.CK_ctr_Guarantee_TenderBid', N'C') IS NOT NULL ALTER TABLE ctr.Guarantee DROP CONSTRAINT CK_ctr_Guarantee_TenderBid;
GO
SET NOEXEC OFF;
GO

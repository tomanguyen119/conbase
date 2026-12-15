-- Rollback of V037__guarantee_register.sql (run with the migration account, after a backup).
-- Drops the amendment history (ctr.GuaranteeExtension: export first if needed) and the new columns of ctr.Guarantee. Guarantees keep their
-- current expiry date, amount and status (an extension already applied stays applied; only its history and the release / claim notes are lost).
-- After running, delete the V037 row of dbo.SchemaVersion so the migration can be applied again.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'ctr.GuaranteeExtension', N'U') IS NOT NULL DROP TABLE ctr.GuaranteeExtension;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_Guarantee_Register' AND object_id = OBJECT_ID(N'ctr.Guarantee'))
    DROP INDEX IX_ctr_Guarantee_Register ON ctr.Guarantee;
IF OBJECT_ID(N'ctr.CK_ctr_Guarantee_ReminderStage', N'C') IS NOT NULL
    ALTER TABLE ctr.Guarantee DROP CONSTRAINT CK_ctr_Guarantee_ReminderStage;
IF COL_LENGTH(N'ctr.Guarantee', N'RemindedOn') IS NOT NULL ALTER TABLE ctr.Guarantee DROP COLUMN RemindedOn;
IF COL_LENGTH(N'ctr.Guarantee', N'LastReminderStage') IS NOT NULL ALTER TABLE ctr.Guarantee DROP COLUMN LastReminderStage;
IF COL_LENGTH(N'ctr.Guarantee', N'StatusNote') IS NOT NULL ALTER TABLE ctr.Guarantee DROP COLUMN StatusNote;
IF COL_LENGTH(N'ctr.Guarantee', N'StatusDate') IS NOT NULL ALTER TABLE ctr.Guarantee DROP COLUMN StatusDate;
GO

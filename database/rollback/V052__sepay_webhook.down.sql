-- Rollback V052: drops the webhook history, the webhook key columns, the line ExternalId and the WEBHOOK statement format.
-- REFUSES to run (RAISERROR, nothing changed) while a WEBHOOK statement exists: the application before V052 cannot show that format. Statements and
-- their lines are accounting evidence – decide with an approved plan (or restore the pre-V052 backup); this script never deletes them.
-- Lost on rollback: webhook keys (SePay must be given a new key after re-applying V052), the webhook history and the gateway ids of lines fetched
-- through the SePay API (the lines stay; a later fetch then relies on the bank reference to skip them).
-- Back up first; run as the migration login; delete the V052 row from dbo.SchemaVersion; redeploy the application version before V052.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
DECLARE @webhook int = 0;
IF COL_LENGTH(N'pay.BankStatement', N'Format') IS NOT NULL
    EXEC sp_executesql N'SELECT @n = COUNT(*) FROM pay.BankStatement WHERE Format = N''WEBHOOK''', N'@n int OUTPUT', @n = @webhook OUTPUT;
IF @webhook > 0
BEGIN
    RAISERROR(N'V052 rollback stopped: %d webhook statement(s) exist. Nothing was changed.', 16, 1, @webhook);
    SET NOEXEC ON;
END
GO
IF OBJECT_ID(N'pay.BankWebhookEvent', N'U') IS NOT NULL DROP TABLE pay.BankWebhookEvent;
GO
IF OBJECT_ID(N'pay.CK_pay_BankConnection_WebhookKey', N'C') IS NOT NULL ALTER TABLE pay.BankConnection DROP CONSTRAINT CK_pay_BankConnection_WebhookKey;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_pay_BankConnection_WebhookKeyHash' AND object_id = OBJECT_ID(N'pay.BankConnection'))
    DROP INDEX UX_pay_BankConnection_WebhookKeyHash ON pay.BankConnection;
GO
IF COL_LENGTH(N'pay.BankConnection', N'WebhookKeyHash') IS NOT NULL
    ALTER TABLE pay.BankConnection DROP COLUMN WebhookKeyHash, WebhookKeyHint, WebhookKeyCreatedAt, LastWebhookAt;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_pay_BankStatementLine_ExternalId' AND object_id = OBJECT_ID(N'pay.BankStatementLine'))
    DROP INDEX UX_pay_BankStatementLine_ExternalId ON pay.BankStatementLine;
GO
IF COL_LENGTH(N'pay.BankStatementLine', N'ExternalId') IS NOT NULL ALTER TABLE pay.BankStatementLine DROP COLUMN ExternalId;
GO
IF OBJECT_ID(N'pay.CK_pay_BankStatement_Format', N'C') IS NOT NULL ALTER TABLE pay.BankStatement DROP CONSTRAINT CK_pay_BankStatement_Format;
ALTER TABLE pay.BankStatement ADD CONSTRAINT CK_pay_BankStatement_Format CHECK (Format IN (N'XLSX', N'XLS', N'CSV', N'MT940', N'API'));
GO
SET NOEXEC OFF;
GO

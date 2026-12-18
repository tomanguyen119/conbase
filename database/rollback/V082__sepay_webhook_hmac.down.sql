-- Rollback V082: drops WebhookAuth / WebhookSecretEncrypted from pay.BankConnection.
-- REFUSES to run (THROW 50082, nothing changed) while a connection uses HMAC: before V082 the application would treat its URL id as an API key
-- and SePay's signed webhooks would be refused. Switch those connections to an API key (or revoke the webhook) in Conbase first.
-- Back up first; run as the migration login; then DELETE dbo.SchemaVersion WHERE Version = 82; redeploy the application version before V082.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
DECLARE @hmac int = 0;
IF COL_LENGTH(N'pay.BankConnection', N'WebhookAuth') IS NOT NULL
    EXEC sp_executesql N'SELECT @n = COUNT(*) FROM pay.BankConnection WHERE WebhookAuth = N''HMAC''', N'@n int OUTPUT', @n = @hmac OUTPUT;
IF @hmac > 0
BEGIN
    DECLARE @msg nvarchar(200) = CONCAT(N'V082 rollback stopped: ', @hmac, N' connection(s) use HMAC webhooks. Nothing was changed.');
    THROW 50082, @msg, 1;
END
GO
IF OBJECT_ID(N'pay.CK_pay_BankConnection_WebhookAuth', N'C') IS NOT NULL ALTER TABLE pay.BankConnection DROP CONSTRAINT CK_pay_BankConnection_WebhookAuth;
GO
IF COL_LENGTH(N'pay.BankConnection', N'WebhookAuth') IS NOT NULL
    ALTER TABLE pay.BankConnection DROP COLUMN WebhookAuth, WebhookSecretEncrypted;
GO

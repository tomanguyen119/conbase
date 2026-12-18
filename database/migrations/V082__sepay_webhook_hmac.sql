-- V082: SePay webhook signed with HMAC-SHA256 (SePay's recommended authentication, developer.sepay.vn "Xác thực webhook").
-- 1) pay.BankConnection.WebhookAuth: how the connection's webhooks are authenticated – APIKEY (V052: "Authorization: Apikey <key>", the key's hash finds
--    the connection) or HMAC (headers X-SePay-Signature = sha256=hex(HMAC-SHA256(secret, "{timestamp}.{raw body}")) and X-SePay-Timestamp; the
--    connection is found by the random id in the webhook URL, whose hash is kept in WebhookKeyHash like an API key's).
-- 2) pay.BankConnection.WebhookSecretEncrypted: the HMAC secret, encrypted by the application's secret protector (HMAC needs the secret itself to
--    re-compute the signature; it is never returned after it is issued and never logged). Only for HMAC.
-- Existing keys become APIKEY. Rollback: database/rollback/V082__sepay_webhook_hmac.down.sql (refuses while an HMAC connection exists).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'pay.BankConnection', N'WebhookAuth') IS NULL
    ALTER TABLE pay.BankConnection ADD WebhookAuth nvarchar(10) NULL, WebhookSecretEncrypted nvarchar(max) NULL;
GO
UPDATE pay.BankConnection SET WebhookAuth = N'APIKEY' WHERE WebhookKeyHash IS NOT NULL AND WebhookAuth IS NULL;
GO
IF OBJECT_ID(N'pay.CK_pay_BankConnection_WebhookAuth', N'C') IS NULL
    ALTER TABLE pay.BankConnection ADD CONSTRAINT CK_pay_BankConnection_WebhookAuth CHECK (
        (WebhookAuth IS NULL AND WebhookKeyHash IS NULL AND WebhookSecretEncrypted IS NULL)
        OR (WebhookAuth = N'APIKEY' AND WebhookKeyHash IS NOT NULL AND WebhookSecretEncrypted IS NULL)
        OR (WebhookAuth = N'HMAC' AND WebhookKeyHash IS NOT NULL AND WebhookSecretEncrypted IS NOT NULL));
GO

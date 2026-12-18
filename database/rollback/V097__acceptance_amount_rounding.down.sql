-- Rollback V097 (acceptance line amount rounded to the currency's minor unit).
-- Refused (THROW 50097, nothing changed) once a line has a rounded amount that differs from CurrentQuantity × UnitPrice: going back would change
-- amounts already carried into acceptance totals, payment claims, payables and the ledger.
-- Guard and changes are one batch: a refused guard stops the batch even when the script is run without sqlcmd -b. Idempotent.
-- Run with the migration login: sqlcmd -b -I -i V097__acceptance_amount_rounding.down.sql, then DELETE dbo.SchemaVersion WHERE Version = 97.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF COL_LENGTH(N'acp.AcceptanceLine', N'AmountDecimals') IS NOT NULL
   AND EXISTS (SELECT 1 FROM sys.computed_columns WHERE object_id = OBJECT_ID(N'acp.AcceptanceLine') AND name = N'Amount' AND definition LIKE N'%AmountDecimals%')
BEGIN
    -- dynamic SQL: the batch must also compile once the column is gone (second run)
    DECLARE @differs bit = 0;
    EXEC sp_executesql N'SELECT @d = CASE WHEN EXISTS (SELECT 1 FROM acp.AcceptanceLine
        WHERE AmountDecimals IS NOT NULL AND Amount <> CAST(CurrentQuantity * UnitPrice AS decimal(19,4))) THEN 1 ELSE 0 END', N'@d bit OUTPUT', @d = @differs OUTPUT;
    IF @differs = 1
        THROW 50097, N'V097 rollback refused: acceptance lines carry rounded amounts that differ from quantity × unit price (acp.AcceptanceLine).', 1;
    BEGIN TRANSACTION;
    ALTER TABLE acp.AcceptanceLine DROP COLUMN Amount;
    ALTER TABLE acp.AcceptanceLine ADD Amount AS CAST(CurrentQuantity * UnitPrice AS decimal(19,4)) PERSISTED;
    COMMIT;
END
IF OBJECT_ID(N'acp.CK_acp_AcceptanceLine_AmountDecimals', N'C') IS NOT NULL
    ALTER TABLE acp.AcceptanceLine DROP CONSTRAINT CK_acp_AcceptanceLine_AmountDecimals;
IF COL_LENGTH(N'acp.AcceptanceLine', N'AmountDecimals') IS NOT NULL
    ALTER TABLE acp.AcceptanceLine DROP COLUMN AmountDecimals;
GO

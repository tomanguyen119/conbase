-- V097: acceptance line amount rounded to the minor unit of the contract currency (VND: whole đồng).
-- acp.AcceptanceLine.Amount was CAST(CurrentQuantity * UnitPrice AS decimal(19,4)): a quantity with decimals (12.345 m3 × 123,457) gave fractions of
-- a đồng that flowed into acceptance totals, payment claims, payables and the cost ledger.
-- New column AmountDecimals (tinyint NULL): the number of decimals of the currency, set by the application when the line is written (contract
-- currency, or the project currency for an acceptance without contract). Amount = ROUND(CurrentQuantity * UnitPrice, AmountDecimals) when it is set.
-- History is NOT changed: existing lines keep AmountDecimals NULL and therefore exactly the amount already used by their claims, payables and ledger.
-- Rollback: database/rollback/V097__acceptance_amount_rounding.down.sql (refused once a rounded amount differs from the unrounded one).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF COL_LENGTH(N'acp.AcceptanceLine', N'AmountDecimals') IS NULL
    ALTER TABLE acp.AcceptanceLine ADD AmountDecimals tinyint NULL;
GO
IF OBJECT_ID(N'acp.CK_acp_AcceptanceLine_AmountDecimals', N'C') IS NULL
    ALTER TABLE acp.AcceptanceLine ADD CONSTRAINT CK_acp_AcceptanceLine_AmountDecimals CHECK (AmountDecimals IS NULL OR AmountDecimals <= 4);
GO
-- redefine the computed amount (only when it is still the V002 definition: re-running is a no-op)
IF EXISTS (SELECT 1 FROM sys.computed_columns WHERE object_id = OBJECT_ID(N'acp.AcceptanceLine') AND name = N'Amount'
           AND definition NOT LIKE N'%AmountDecimals%')
BEGIN
    BEGIN TRANSACTION;
    ALTER TABLE acp.AcceptanceLine DROP COLUMN Amount;
    ALTER TABLE acp.AcceptanceLine ADD Amount AS CAST(CASE WHEN AmountDecimals IS NULL THEN CurrentQuantity * UnitPrice
                                                           ELSE ROUND(CurrentQuantity * UnitPrice, AmountDecimals) END AS decimal(19,4)) PERSISTED;
    COMMIT;
END
GO

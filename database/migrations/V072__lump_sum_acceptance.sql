/* V072: acceptance of contracts without BOQ lines (lump-sum, cost-plus).
   A lump-sum acceptance line has no BOQ item and no contract line; it records the value accepted this time for a described stage
   (CurrentQuantity = value, UnitPrice = 1, ContractQuantity = contract value at the time, PreviousQuantity = value accepted before).
   Rollback: database/rollback/V072__lump_sum_acceptance.down.sql (refused while such lines exist). */
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;

IF COL_LENGTH(N'acp.AcceptanceLine', N'Description') IS NULL
    ALTER TABLE acp.AcceptanceLine ADD Description nvarchar(500) NULL;
GO

-- BOQ item becomes optional: the indexes on it are rebuilt around the change
IF EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID(N'acp.AcceptanceLine') AND name = N'BoqItemId' AND is_nullable = 0)
BEGIN
    IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_acp_AcceptanceLine_1' AND object_id = OBJECT_ID(N'acp.AcceptanceLine'))
        DROP INDEX UX_acp_AcceptanceLine_1 ON acp.AcceptanceLine;
    IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_acp_AcceptanceLine_BoqItemId' AND object_id = OBJECT_ID(N'acp.AcceptanceLine'))
        DROP INDEX IX_acp_AcceptanceLine_BoqItemId ON acp.AcceptanceLine;
    ALTER TABLE acp.AcceptanceLine ALTER COLUMN BoqItemId bigint NULL;
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_acp_AcceptanceLine_1' AND object_id = OBJECT_ID(N'acp.AcceptanceLine'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_acp_AcceptanceLine_1 ON acp.AcceptanceLine (AcceptanceId, BoqItemId) WHERE BoqItemId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_acp_AcceptanceLine_BoqItemId' AND object_id = OBJECT_ID(N'acp.AcceptanceLine'))
    CREATE NONCLUSTERED INDEX IX_acp_AcceptanceLine_BoqItemId ON acp.AcceptanceLine (BoqItemId);
-- a line is either a BOQ line or a described lump-sum stage outside any contract line
IF OBJECT_ID(N'acp.CK_acp_AcceptanceLine_LumpSum', N'C') IS NULL
    ALTER TABLE acp.AcceptanceLine ADD CONSTRAINT CK_acp_AcceptanceLine_LumpSum
        CHECK (BoqItemId IS NOT NULL OR (Description IS NOT NULL AND ContractLineId IS NULL AND UnitPrice = 1));
GO

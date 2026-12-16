/* Rollback of V072. Refused while lump-sum acceptance lines exist (they would lose their meaning).
   After running: DELETE dbo.SchemaVersion WHERE Version = 72; and deploy the application version before V072. */
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
IF EXISTS (SELECT 1 FROM acp.AcceptanceLine WHERE BoqItemId IS NULL)
    THROW 50072, N'Còn dòng nghiệm thu trọn gói (không có hạng mục BOQ) – không thể rollback V072.', 1;
GO
IF OBJECT_ID(N'acp.CK_acp_AcceptanceLine_LumpSum', N'C') IS NOT NULL
    ALTER TABLE acp.AcceptanceLine DROP CONSTRAINT CK_acp_AcceptanceLine_LumpSum;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_acp_AcceptanceLine_1' AND object_id = OBJECT_ID(N'acp.AcceptanceLine'))
    DROP INDEX UX_acp_AcceptanceLine_1 ON acp.AcceptanceLine;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_acp_AcceptanceLine_BoqItemId' AND object_id = OBJECT_ID(N'acp.AcceptanceLine'))
    DROP INDEX IX_acp_AcceptanceLine_BoqItemId ON acp.AcceptanceLine;
ALTER TABLE acp.AcceptanceLine ALTER COLUMN BoqItemId bigint NOT NULL;
CREATE UNIQUE NONCLUSTERED INDEX UX_acp_AcceptanceLine_1 ON acp.AcceptanceLine (AcceptanceId, BoqItemId);
CREATE NONCLUSTERED INDEX IX_acp_AcceptanceLine_BoqItemId ON acp.AcceptanceLine (BoqItemId);
IF COL_LENGTH(N'acp.AcceptanceLine', N'Description') IS NOT NULL
    ALTER TABLE acp.AcceptanceLine DROP COLUMN Description;
GO

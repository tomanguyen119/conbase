-- Rollback V080 (review workflow of estimate dossier versions, approval fingerprint).
-- Refused while it is used: a version is pending approval, a version carries a workflow submission or approval (ReviewInstanceId / ReviewApprovedHash), or a
-- workflow instance of document type ESTIMATE_VERSION exists. Those are approval records – remove them only by a decided procedure. The default workflow
-- definition ESTIMATE_VERSION seeded at start-up is configuration and is left in place (the previous application version does not use it).
-- Guards and changes are one batch: a refused guard stops the batch even when the script is run without sqlcmd -b.
-- Run with the migration login: sqlcmd -b -i V080__estimate_version_review.down.sql, then DELETE dbo.SchemaVersion WHERE Version = 80.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF EXISTS (SELECT 1 FROM wf.WorkflowInstance WHERE DocumentType = N'ESTIMATE_VERSION')
    THROW 50080, N'V080 rollback refused: workflow instances of estimate versions exist (wf.WorkflowInstance ESTIMATE_VERSION).', 1;
IF EXISTS (SELECT 1 FROM est.Boq WHERE Status = N'PENDING_APPROVAL')
    THROW 50080, N'V080 rollback refused: estimate versions are pending approval (est.Boq).', 1;
IF COL_LENGTH(N'est.Boq', N'ReviewApprovedHash') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM est.Boq WHERE ReviewApprovedHash IS NOT NULL OR ReviewInstanceId IS NOT NULL OR ReviewApprovedBy IS NOT NULL)
        THROW 50080, N''V080 rollback refused: estimate versions carry a workflow submission or approval (est.Boq).'', 1;');
BEGIN TRANSACTION;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_Boq_ReviewInstanceId' AND object_id = OBJECT_ID(N'est.Boq'))
    DROP INDEX IX_est_Boq_ReviewInstanceId ON est.Boq;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_Boq_ReviewSubmittedBy' AND object_id = OBJECT_ID(N'est.Boq'))
    DROP INDEX IX_est_Boq_ReviewSubmittedBy ON est.Boq;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_Boq_ReviewApprovedBy' AND object_id = OBJECT_ID(N'est.Boq'))
    DROP INDEX IX_est_Boq_ReviewApprovedBy ON est.Boq;
IF OBJECT_ID(N'est.CK_est_Boq_Pending', N'C') IS NOT NULL ALTER TABLE est.Boq DROP CONSTRAINT CK_est_Boq_Pending;
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_est_Boq_Status' AND parent_object_id = OBJECT_ID(N'est.Boq'))
    ALTER TABLE est.Boq DROP CONSTRAINT CK_est_Boq_Status;
ALTER TABLE est.Boq ADD CONSTRAINT CK_est_Boq_Status CHECK (Status IN (N'DRAFT', N'APPROVED', N'LOCKED', N'SUPERSEDED'));
IF OBJECT_ID(N'est.FK_est_Boq_ReviewSubmittedBy', N'F') IS NOT NULL ALTER TABLE est.Boq DROP CONSTRAINT FK_est_Boq_ReviewSubmittedBy;
IF OBJECT_ID(N'est.FK_est_Boq_ReviewApprovedBy', N'F') IS NOT NULL ALTER TABLE est.Boq DROP CONSTRAINT FK_est_Boq_ReviewApprovedBy;
IF COL_LENGTH(N'est.Boq', N'ReviewApprovedHash') IS NOT NULL ALTER TABLE est.Boq DROP COLUMN ReviewApprovedHash;
IF COL_LENGTH(N'est.Boq', N'ReviewApprovedTotal') IS NOT NULL ALTER TABLE est.Boq DROP COLUMN ReviewApprovedTotal;
IF COL_LENGTH(N'est.Boq', N'ReviewApprovedAt') IS NOT NULL ALTER TABLE est.Boq DROP COLUMN ReviewApprovedAt;
IF COL_LENGTH(N'est.Boq', N'ReviewApprovedBy') IS NOT NULL ALTER TABLE est.Boq DROP COLUMN ReviewApprovedBy;
IF COL_LENGTH(N'est.Boq', N'ReviewSubmittedAt') IS NOT NULL ALTER TABLE est.Boq DROP COLUMN ReviewSubmittedAt;
IF COL_LENGTH(N'est.Boq', N'ReviewSubmittedBy') IS NOT NULL ALTER TABLE est.Boq DROP COLUMN ReviewSubmittedBy;
IF COL_LENGTH(N'est.Boq', N'ReviewInstanceId') IS NOT NULL ALTER TABLE est.Boq DROP COLUMN ReviewInstanceId;
COMMIT;
GO

-- V080: review workflow of estimate dossier versions, lock after approval with a content fingerprint (docs/19 §5.9, giai đoạn 7).
--   est.Boq.Status gains PENDING_APPROVAL: a version of an estimate dossier is submitted to the workflow (document type ESTIMATE_VERSION) instead of being
--     approved directly; while pending it cannot be edited. Approval by the workflow sets APPROVED and IsLocked = 1; reject / return / cancel set DRAFT.
--   est.Boq.ReviewInstanceId / ReviewSubmittedBy / ReviewSubmittedAt: the last submission (wf.WorkflowInstance, reference only – the instance keeps its own history).
--   est.Boq.ReviewApprovedBy / ReviewApprovedAt / ReviewApprovedTotal / ReviewApprovedHash: who approved, when, the total and a SHA-256 fingerprint of the lines, the unit price
--     analysis and the quantity takeoff at approval. Reading the version later recomputes the fingerprint: a mismatch shows the content was changed
--     outside the application. The fingerprint is evidence only; nothing is blocked or repaired automatically.
-- BOQs outside estimate dossiers keep their direct approval; no existing row changes (new columns are null, existing statuses stay valid).
-- Rollback: database/rollback/V080__estimate_version_review.down.sql (refused while a version is pending or carries a workflow approval).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF COL_LENGTH(N'est.Boq', N'ReviewInstanceId') IS NULL ALTER TABLE est.Boq ADD ReviewInstanceId bigint NULL;
IF COL_LENGTH(N'est.Boq', N'ReviewSubmittedBy') IS NULL ALTER TABLE est.Boq ADD ReviewSubmittedBy bigint NULL CONSTRAINT FK_est_Boq_ReviewSubmittedBy FOREIGN KEY REFERENCES core.AppUser (Id);
IF COL_LENGTH(N'est.Boq', N'ReviewSubmittedAt') IS NULL ALTER TABLE est.Boq ADD ReviewSubmittedAt datetime2(3) NULL;
IF COL_LENGTH(N'est.Boq', N'ReviewApprovedBy') IS NULL ALTER TABLE est.Boq ADD ReviewApprovedBy bigint NULL CONSTRAINT FK_est_Boq_ReviewApprovedBy FOREIGN KEY REFERENCES core.AppUser (Id);
IF COL_LENGTH(N'est.Boq', N'ReviewApprovedAt') IS NULL ALTER TABLE est.Boq ADD ReviewApprovedAt datetime2(3) NULL;
IF COL_LENGTH(N'est.Boq', N'ReviewApprovedTotal') IS NULL ALTER TABLE est.Boq ADD ReviewApprovedTotal decimal(19,4) NULL;
IF COL_LENGTH(N'est.Boq', N'ReviewApprovedHash') IS NULL ALTER TABLE est.Boq ADD ReviewApprovedHash varbinary(32) NULL;
GO
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_est_Boq_Status' AND parent_object_id = OBJECT_ID(N'est.Boq')
           AND definition NOT LIKE N'%PENDING_APPROVAL%')
    ALTER TABLE est.Boq DROP CONSTRAINT CK_est_Boq_Status;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_est_Boq_Status' AND parent_object_id = OBJECT_ID(N'est.Boq'))
    ALTER TABLE est.Boq ADD CONSTRAINT CK_est_Boq_Status CHECK (Status IN (N'DRAFT', N'PENDING_APPROVAL', N'APPROVED', N'LOCKED', N'SUPERSEDED'));
-- a pending version is always a dossier version with a workflow instance
IF OBJECT_ID(N'est.CK_est_Boq_Pending', N'C') IS NULL
    ALTER TABLE est.Boq ADD CONSTRAINT CK_est_Boq_Pending CHECK (Status <> N'PENDING_APPROVAL' OR (EstimateFileId IS NOT NULL AND ReviewInstanceId IS NOT NULL));
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_Boq_ReviewInstanceId' AND object_id = OBJECT_ID(N'est.Boq'))
    CREATE NONCLUSTERED INDEX IX_est_Boq_ReviewInstanceId ON est.Boq (ReviewInstanceId) WHERE ReviewInstanceId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_Boq_ReviewSubmittedBy' AND object_id = OBJECT_ID(N'est.Boq'))
    CREATE NONCLUSTERED INDEX IX_est_Boq_ReviewSubmittedBy ON est.Boq (ReviewSubmittedBy) WHERE ReviewSubmittedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_Boq_ReviewApprovedBy' AND object_id = OBJECT_ID(N'est.Boq'))
    CREATE NONCLUSTERED INDEX IX_est_Boq_ReviewApprovedBy ON est.Boq (ReviewApprovedBy) WHERE ReviewApprovedBy IS NOT NULL;
GO

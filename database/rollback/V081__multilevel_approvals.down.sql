-- Rollback V081 (every approval through the multi-step workflow).
-- Refused while it is used: a workflow step uses PARENT_DEPARTMENT_HEAD or SkipIfApproved, an AUTO_APPROVE history row exists, a workflow instance of
-- BID_FLOOR / BID_DECISION / COST_ESTIMATE exists, a bid floor or Bid / No-Bid assessment carries a workflow instance, an assessment waits for approval,
-- a BOQ outside an estimate dossier went through the review, or an estimate carries a workflow instance. Those are approval records – remove them only
-- by a decided procedure. Default workflow definitions seeded at start-up are configuration and are left in place.
-- Guards and changes are one batch: a refused guard stops the batch even when the script is run without sqlcmd -b.
-- Run with the migration login: sqlcmd -b -i V081__multilevel_approvals.down.sql, then DELETE dbo.SchemaVersion WHERE Version = 81.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF EXISTS (SELECT 1 FROM wf.WorkflowStep WHERE ApproverType = N'PARENT_DEPARTMENT_HEAD')
    THROW 50081, N'V081 rollback refused: workflow steps use PARENT_DEPARTMENT_HEAD (wf.WorkflowStep).', 1;
IF COL_LENGTH(N'wf.WorkflowStep', N'SkipIfApproved') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM wf.WorkflowStep WHERE SkipIfApproved = 1)
        THROW 50081, N''V081 rollback refused: workflow steps use SkipIfApproved (wf.WorkflowStep).'', 1;');
IF EXISTS (SELECT 1 FROM wf.WorkflowHistory WHERE Action = N'AUTO_APPROVE')
    THROW 50081, N'V081 rollback refused: automatic step approvals exist (wf.WorkflowHistory AUTO_APPROVE).', 1;
IF EXISTS (SELECT 1 FROM wf.WorkflowInstance WHERE DocumentType IN (N'BID_FLOOR', N'BID_DECISION', N'COST_ESTIMATE'))
    THROW 50081, N'V081 rollback refused: workflow instances of bid floors / Bid-No-Bid decisions / cost estimates exist.', 1;
IF EXISTS (SELECT 1 FROM est.Estimate WHERE WorkflowInstanceId IS NOT NULL OR Status = N'PENDING_APPROVAL')
    THROW 50081, N'V081 rollback refused: estimates carry a workflow submission (est.Estimate).', 1;
IF EXISTS (SELECT 1 FROM est.Boq WHERE EstimateFileId IS NULL AND (ReviewInstanceId IS NOT NULL OR Status = N'PENDING_APPROVAL'))
    THROW 50081, N'V081 rollback refused: BOQs outside estimate dossiers went through the review workflow (est.Boq).', 1;
IF COL_LENGTH(N'tnd.BidFloor', N'WorkflowInstanceId') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM tnd.BidFloor WHERE WorkflowInstanceId IS NOT NULL)
        THROW 50081, N''V081 rollback refused: bid floors carry a workflow instance (tnd.BidFloor).'', 1;');
IF COL_LENGTH(N'tnd.BidEvaluation', N'WorkflowInstanceId') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM tnd.BidEvaluation WHERE WorkflowInstanceId IS NOT NULL OR Status = N''PENDING_APPROVAL'')
        THROW 50081, N''V081 rollback refused: Bid / No-Bid assessments carry a workflow instance (tnd.BidEvaluation).'', 1;');
BEGIN TRANSACTION;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_Estimate_WorkflowInstanceId' AND object_id = OBJECT_ID(N'est.Estimate'))
    DROP INDEX IX_est_Estimate_WorkflowInstanceId ON est.Estimate;
IF OBJECT_ID(N'est.CK_est_Boq_Pending', N'C') IS NOT NULL ALTER TABLE est.Boq DROP CONSTRAINT CK_est_Boq_Pending;
ALTER TABLE est.Boq ADD CONSTRAINT CK_est_Boq_Pending CHECK (Status <> N'PENDING_APPROVAL' OR (EstimateFileId IS NOT NULL AND ReviewInstanceId IS NOT NULL));
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_tnd_BidEvaluation_WorkflowInstanceId' AND object_id = OBJECT_ID(N'tnd.BidEvaluation'))
    DROP INDEX IX_tnd_BidEvaluation_WorkflowInstanceId ON tnd.BidEvaluation;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_tnd_BidEvaluation_Draft' AND object_id = OBJECT_ID(N'tnd.BidEvaluation'))
    DROP INDEX UQ_tnd_BidEvaluation_Draft ON tnd.BidEvaluation;
CREATE UNIQUE NONCLUSTERED INDEX UQ_tnd_BidEvaluation_Draft ON tnd.BidEvaluation (TenderPackageId) WHERE Status = N'DRAFT';
IF OBJECT_ID(N'tnd.CK_tnd_BidEvaluation_Decided', N'C') IS NOT NULL ALTER TABLE tnd.BidEvaluation DROP CONSTRAINT CK_tnd_BidEvaluation_Decided;
IF OBJECT_ID(N'tnd.CK_tnd_BidEvaluation_Status', N'C') IS NOT NULL ALTER TABLE tnd.BidEvaluation DROP CONSTRAINT CK_tnd_BidEvaluation_Status;
ALTER TABLE tnd.BidEvaluation ADD CONSTRAINT CK_tnd_BidEvaluation_Status CHECK (Status IN (N'DRAFT', N'DECIDED', N'SUPERSEDED'));
ALTER TABLE tnd.BidEvaluation ADD CONSTRAINT CK_tnd_BidEvaluation_Decided CHECK ((Status = N'DECIDED' AND Decision IS NOT NULL AND DecidedBy IS NOT NULL AND DecidedAt IS NOT NULL)
    OR (Status = N'DRAFT' AND Decision IS NULL) OR Status = N'SUPERSEDED');
IF COL_LENGTH(N'tnd.BidEvaluation', N'WorkflowInstanceId') IS NOT NULL ALTER TABLE tnd.BidEvaluation DROP COLUMN WorkflowInstanceId;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_tnd_BidFloor_WorkflowInstanceId' AND object_id = OBJECT_ID(N'tnd.BidFloor'))
    DROP INDEX IX_tnd_BidFloor_WorkflowInstanceId ON tnd.BidFloor;
IF COL_LENGTH(N'tnd.BidFloor', N'WorkflowInstanceId') IS NOT NULL ALTER TABLE tnd.BidFloor DROP COLUMN WorkflowInstanceId;
IF OBJECT_ID(N'wf.CK_wf_WorkflowHistory_Action', N'C') IS NOT NULL ALTER TABLE wf.WorkflowHistory DROP CONSTRAINT CK_wf_WorkflowHistory_Action;
ALTER TABLE wf.WorkflowHistory ADD CONSTRAINT CK_wf_WorkflowHistory_Action
    CHECK (Action IN (N'SUBMIT', N'APPROVE', N'REJECT', N'RETURN', N'DELEGATE', N'ESCALATE', N'CANCEL', N'COMMENT', N'REMIND'));
IF OBJECT_ID(N'wf.CK_wf_WorkflowStep_ApproverType', N'C') IS NOT NULL ALTER TABLE wf.WorkflowStep DROP CONSTRAINT CK_wf_WorkflowStep_ApproverType;
ALTER TABLE wf.WorkflowStep ADD CONSTRAINT CK_wf_WorkflowStep_ApproverType
    CHECK (ApproverType IN (N'ROLE', N'USER', N'PROJECT_MANAGER', N'DEPARTMENT_HEAD', N'REQUESTER_MANAGER'));
IF OBJECT_ID(N'wf.DF_wf_WorkflowStep_SkipIfApproved', N'D') IS NOT NULL ALTER TABLE wf.WorkflowStep DROP CONSTRAINT DF_wf_WorkflowStep_SkipIfApproved;
IF COL_LENGTH(N'wf.WorkflowStep', N'SkipIfApproved') IS NOT NULL ALTER TABLE wf.WorkflowStep DROP COLUMN SkipIfApproved;
COMMIT;
GO

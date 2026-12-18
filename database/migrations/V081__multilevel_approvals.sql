-- V081: every approval goes through the configurable multi-step workflow (docs/02 §Quy trình phê duyệt).
--   Engine:
--     wf.WorkflowStep.ApproverType gains PARENT_DEPARTMENT_HEAD (head of the parent department of the submitter's department).
--     wf.WorkflowStep.SkipIfApproved: a step whose approver already approved an earlier step of the same request is passed automatically
--       (history action AUTO_APPROVE). Default 0 – existing steps behave exactly as before.
--     REQUESTER_MANAGER now means the submitter's line manager: the head of their department, or – when the submitter is that head – the head of the
--       first parent department with another head (code only; before, such a request stopped with NO_APPROVER).
--   Documents that were approved by one person directly now go through the workflow (default single-step definitions are added at start-up and can be
--   redesigned with several steps in Quy trình phê duyệt):
--     tnd.BidFloor (floor and exception, document type BID_FLOOR): WorkflowInstanceId of the request.
--     tnd.BidEvaluation (Bid / No-Bid, BID_DECISION): status PENDING_APPROVAL carries the proposed decision; WorkflowInstanceId.
--     est.Estimate (COST_ESTIMATE): already has PENDING_APPROVAL and WorkflowInstanceId (V002); unchanged.
--     est.Boq outside an estimate dossier: submitted to ESTIMATE_VERSION like dossier versions – CK_est_Boq_Pending no longer requires EstimateFileId.
-- No existing row changes (new columns are null / 0, existing statuses stay valid).
-- Rollback: database/rollback/V081__multilevel_approvals.down.sql (refused while the new features are in use).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- ---------------------------------------------------------------- engine
IF COL_LENGTH(N'wf.WorkflowStep', N'SkipIfApproved') IS NULL
    ALTER TABLE wf.WorkflowStep ADD SkipIfApproved bit NOT NULL CONSTRAINT DF_wf_WorkflowStep_SkipIfApproved DEFAULT (0);
GO
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_wf_WorkflowStep_ApproverType' AND parent_object_id = OBJECT_ID(N'wf.WorkflowStep')
           AND definition NOT LIKE N'%PARENT_DEPARTMENT_HEAD%')
    ALTER TABLE wf.WorkflowStep DROP CONSTRAINT CK_wf_WorkflowStep_ApproverType;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_wf_WorkflowStep_ApproverType' AND parent_object_id = OBJECT_ID(N'wf.WorkflowStep'))
    ALTER TABLE wf.WorkflowStep ADD CONSTRAINT CK_wf_WorkflowStep_ApproverType
        CHECK (ApproverType IN (N'ROLE', N'USER', N'PROJECT_MANAGER', N'DEPARTMENT_HEAD', N'REQUESTER_MANAGER', N'PARENT_DEPARTMENT_HEAD'));
GO
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_wf_WorkflowHistory_Action' AND parent_object_id = OBJECT_ID(N'wf.WorkflowHistory')
           AND definition NOT LIKE N'%AUTO_APPROVE%')
    ALTER TABLE wf.WorkflowHistory DROP CONSTRAINT CK_wf_WorkflowHistory_Action;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_wf_WorkflowHistory_Action' AND parent_object_id = OBJECT_ID(N'wf.WorkflowHistory'))
    ALTER TABLE wf.WorkflowHistory ADD CONSTRAINT CK_wf_WorkflowHistory_Action
        CHECK (Action IN (N'SUBMIT', N'APPROVE', N'REJECT', N'RETURN', N'DELEGATE', N'ESCALATE', N'CANCEL', N'COMMENT', N'REMIND', N'AUTO_APPROVE'));
GO

-- ---------------------------------------------------------------- bid floor
IF COL_LENGTH(N'tnd.BidFloor', N'WorkflowInstanceId') IS NULL ALTER TABLE tnd.BidFloor ADD WorkflowInstanceId bigint NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_tnd_BidFloor_WorkflowInstanceId' AND object_id = OBJECT_ID(N'tnd.BidFloor'))
    CREATE NONCLUSTERED INDEX IX_tnd_BidFloor_WorkflowInstanceId ON tnd.BidFloor (WorkflowInstanceId) WHERE WorkflowInstanceId IS NOT NULL;
GO

-- ---------------------------------------------------------------- Bid / No-Bid decision
IF COL_LENGTH(N'tnd.BidEvaluation', N'WorkflowInstanceId') IS NULL ALTER TABLE tnd.BidEvaluation ADD WorkflowInstanceId bigint NULL;
GO
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_tnd_BidEvaluation_Status' AND parent_object_id = OBJECT_ID(N'tnd.BidEvaluation')
           AND definition NOT LIKE N'%PENDING_APPROVAL%')
    ALTER TABLE tnd.BidEvaluation DROP CONSTRAINT CK_tnd_BidEvaluation_Status;
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_tnd_BidEvaluation_Decided' AND parent_object_id = OBJECT_ID(N'tnd.BidEvaluation')
           AND definition NOT LIKE N'%PENDING_APPROVAL%')
    ALTER TABLE tnd.BidEvaluation DROP CONSTRAINT CK_tnd_BidEvaluation_Decided;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_tnd_BidEvaluation_Status' AND parent_object_id = OBJECT_ID(N'tnd.BidEvaluation'))
    ALTER TABLE tnd.BidEvaluation ADD CONSTRAINT CK_tnd_BidEvaluation_Status CHECK (Status IN (N'DRAFT', N'PENDING_APPROVAL', N'DECIDED', N'SUPERSEDED'));
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_tnd_BidEvaluation_Decided' AND parent_object_id = OBJECT_ID(N'tnd.BidEvaluation'))
    ALTER TABLE tnd.BidEvaluation ADD CONSTRAINT CK_tnd_BidEvaluation_Decided CHECK (
        (Status = N'DECIDED' AND Decision IS NOT NULL AND DecidedBy IS NOT NULL AND DecidedAt IS NOT NULL)
        OR (Status = N'PENDING_APPROVAL' AND Decision IS NOT NULL AND WorkflowInstanceId IS NOT NULL AND DecidedBy IS NULL)
        OR (Status = N'DRAFT' AND Decision IS NULL) OR Status = N'SUPERSEDED');
GO
-- at most one open (draft or waiting for approval) assessment per package
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_tnd_BidEvaluation_Draft' AND object_id = OBJECT_ID(N'tnd.BidEvaluation')
           AND filter_definition NOT LIKE N'%PENDING_APPROVAL%')
    DROP INDEX UQ_tnd_BidEvaluation_Draft ON tnd.BidEvaluation;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_tnd_BidEvaluation_Draft' AND object_id = OBJECT_ID(N'tnd.BidEvaluation'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_tnd_BidEvaluation_Draft ON tnd.BidEvaluation (TenderPackageId) WHERE Status IN (N'DRAFT', N'PENDING_APPROVAL');
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_tnd_BidEvaluation_WorkflowInstanceId' AND object_id = OBJECT_ID(N'tnd.BidEvaluation'))
    CREATE NONCLUSTERED INDEX IX_tnd_BidEvaluation_WorkflowInstanceId ON tnd.BidEvaluation (WorkflowInstanceId) WHERE WorkflowInstanceId IS NOT NULL;
GO

-- ---------------------------------------------------------------- BOQ outside estimate dossiers
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_est_Boq_Pending' AND parent_object_id = OBJECT_ID(N'est.Boq')
           AND definition LIKE N'%EstimateFileId%')
    ALTER TABLE est.Boq DROP CONSTRAINT CK_est_Boq_Pending;
GO
IF OBJECT_ID(N'est.CK_est_Boq_Pending', N'C') IS NULL
    ALTER TABLE est.Boq ADD CONSTRAINT CK_est_Boq_Pending CHECK (Status <> N'PENDING_APPROVAL' OR ReviewInstanceId IS NOT NULL);
GO

-- ---------------------------------------------------------------- cost estimate
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_Estimate_WorkflowInstanceId' AND object_id = OBJECT_ID(N'est.Estimate'))
    CREATE NONCLUSTERED INDEX IX_est_Estimate_WorkflowInstanceId ON est.Estimate (WorkflowInstanceId) WHERE WorkflowInstanceId IS NOT NULL;
GO

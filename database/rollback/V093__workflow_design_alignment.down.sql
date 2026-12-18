-- Rollback V093 (workflow aligned with the shared workflow-engine design).
-- Refused while a new feature is in use: a step with LINE_MANAGER, QUORUM, a condition, AllowReturn = 0 or RequireCommentOnReject = 0,
-- an instance carrying a condition snapshot, or a SKIP history row. Those belong to approval records – change them only by a decided procedure
-- (e.g. save a new definition version without the feature and let the running requests finish).
-- Guards and changes are one batch: a refused guard stops the batch even when the script is run without sqlcmd -b.
-- Run with the migration login: sqlcmd -b -i V093__workflow_design_alignment.down.sql, then DELETE dbo.SchemaVersion WHERE Version = 93.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF EXISTS (SELECT 1 FROM wf.WorkflowStep WHERE ApproverType = N'LINE_MANAGER' OR ApprovalMode = N'QUORUM')
    THROW 50093, N'V093 rollback refused: workflow steps use LINE_MANAGER or QUORUM (wf.WorkflowStep).', 1;
IF COL_LENGTH(N'wf.WorkflowStep', N'ConditionJson') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM wf.WorkflowStep WHERE ConditionJson IS NOT NULL OR AllowReturn = 0 OR RequireCommentOnReject = 0)
        THROW 50093, N''V093 rollback refused: workflow steps use conditions or step options (wf.WorkflowStep).'', 1;');
IF COL_LENGTH(N'wf.WorkflowInstance', N'SubjectSnapshotJson') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM wf.WorkflowInstance WHERE SubjectSnapshotJson IS NOT NULL)
        THROW 50093, N''V093 rollback refused: workflow instances carry a condition snapshot (wf.WorkflowInstance).'', 1;');
IF EXISTS (SELECT 1 FROM wf.WorkflowHistory WHERE Action = N'SKIP')
    THROW 50093, N'V093 rollback refused: steps were skipped by a condition (wf.WorkflowHistory SKIP).', 1;
BEGIN TRANSACTION;
IF OBJECT_ID(N'wf.CK_wf_WorkflowHistory_Action', N'C') IS NOT NULL ALTER TABLE wf.WorkflowHistory DROP CONSTRAINT CK_wf_WorkflowHistory_Action;
ALTER TABLE wf.WorkflowHistory ADD CONSTRAINT CK_wf_WorkflowHistory_Action
    CHECK (Action IN (N'SUBMIT', N'APPROVE', N'REJECT', N'RETURN', N'DELEGATE', N'ESCALATE', N'CANCEL', N'COMMENT', N'REMIND', N'AUTO_APPROVE'));
IF OBJECT_ID(N'wf.CK_wf_WorkflowInstance_SubjectSnapshotJson', N'C') IS NOT NULL
    ALTER TABLE wf.WorkflowInstance DROP CONSTRAINT CK_wf_WorkflowInstance_SubjectSnapshotJson;
IF COL_LENGTH(N'wf.WorkflowInstance', N'SubjectSnapshotJson') IS NOT NULL ALTER TABLE wf.WorkflowInstance DROP COLUMN SubjectSnapshotJson;
IF OBJECT_ID(N'wf.CK_wf_WorkflowStep_ConditionJson', N'C') IS NOT NULL ALTER TABLE wf.WorkflowStep DROP CONSTRAINT CK_wf_WorkflowStep_ConditionJson;
IF OBJECT_ID(N'wf.CK_wf_WorkflowStep_Quorum', N'C') IS NOT NULL ALTER TABLE wf.WorkflowStep DROP CONSTRAINT CK_wf_WorkflowStep_Quorum;
IF OBJECT_ID(N'wf.CK_wf_WorkflowStep_ManagerLevel', N'C') IS NOT NULL ALTER TABLE wf.WorkflowStep DROP CONSTRAINT CK_wf_WorkflowStep_ManagerLevel;
IF OBJECT_ID(N'wf.CK_wf_WorkflowStep_ApprovalMode', N'C') IS NOT NULL ALTER TABLE wf.WorkflowStep DROP CONSTRAINT CK_wf_WorkflowStep_ApprovalMode;
ALTER TABLE wf.WorkflowStep ADD CONSTRAINT CK_wf_WorkflowStep_ApprovalMode CHECK (ApprovalMode IN (N'ANY', N'ALL'));
IF OBJECT_ID(N'wf.CK_wf_WorkflowStep_ApproverType', N'C') IS NOT NULL ALTER TABLE wf.WorkflowStep DROP CONSTRAINT CK_wf_WorkflowStep_ApproverType;
ALTER TABLE wf.WorkflowStep ADD CONSTRAINT CK_wf_WorkflowStep_ApproverType
    CHECK (ApproverType IN (N'ROLE', N'USER', N'PROJECT_MANAGER', N'DEPARTMENT_HEAD', N'REQUESTER_MANAGER', N'PARENT_DEPARTMENT_HEAD'));
IF OBJECT_ID(N'wf.DF_wf_WorkflowStep_RequireCommentOnReject', N'D') IS NOT NULL ALTER TABLE wf.WorkflowStep DROP CONSTRAINT DF_wf_WorkflowStep_RequireCommentOnReject;
IF COL_LENGTH(N'wf.WorkflowStep', N'RequireCommentOnReject') IS NOT NULL ALTER TABLE wf.WorkflowStep DROP COLUMN RequireCommentOnReject;
IF OBJECT_ID(N'wf.DF_wf_WorkflowStep_AllowReturn', N'D') IS NOT NULL ALTER TABLE wf.WorkflowStep DROP CONSTRAINT DF_wf_WorkflowStep_AllowReturn;
IF COL_LENGTH(N'wf.WorkflowStep', N'AllowReturn') IS NOT NULL ALTER TABLE wf.WorkflowStep DROP COLUMN AllowReturn;
IF COL_LENGTH(N'wf.WorkflowStep', N'ConditionText') IS NOT NULL ALTER TABLE wf.WorkflowStep DROP COLUMN ConditionText;
IF COL_LENGTH(N'wf.WorkflowStep', N'ConditionJson') IS NOT NULL ALTER TABLE wf.WorkflowStep DROP COLUMN ConditionJson;
IF COL_LENGTH(N'wf.WorkflowStep', N'QuorumCount') IS NOT NULL ALTER TABLE wf.WorkflowStep DROP COLUMN QuorumCount;
IF COL_LENGTH(N'wf.WorkflowStep', N'ManagerLevel') IS NOT NULL ALTER TABLE wf.WorkflowStep DROP COLUMN ManagerLevel;
COMMIT;
GO

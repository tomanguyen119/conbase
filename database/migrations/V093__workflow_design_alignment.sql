-- V093: approval workflow aligned with the shared workflow-engine design (HrOnline v2 docs/architecture/WORKFLOW_ARCHITECTURE.md). Additive only.
--   wf.WorkflowStep
--     ApproverType LINE_MANAGER + ManagerLevel 1..5: the n-th distinct line manager of the submitter up the department tree
--       (level 1 = REQUESTER_MANAGER behaviour).
--     ApprovalMode QUORUM + QuorumCount: the step passes once n of its approvers approved.
--     ConditionJson / ConditionText: whitelisted step condition (field, operator, values; AND) validated on save – the step is skipped when false.
--       ConditionText is the readable form stored with the version.
--     AllowReturn (default 1 = today), RequireCommentOnReject (default 1 = today).
--   wf.WorkflowInstance.SubjectSnapshotJson: the values conditions read, captured at submission – only written when the definition has a conditional step.
--   wf.WorkflowHistory action SKIP: a step skipped because its condition was false.
-- Existing rows keep their meaning: new columns are null / defaults that reproduce the current behaviour.
-- Rollback: database/rollback/V093__workflow_design_alignment.down.sql (refused while a new feature is in use).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF COL_LENGTH(N'wf.WorkflowStep', N'ManagerLevel') IS NULL ALTER TABLE wf.WorkflowStep ADD ManagerLevel tinyint NULL;
IF COL_LENGTH(N'wf.WorkflowStep', N'QuorumCount') IS NULL ALTER TABLE wf.WorkflowStep ADD QuorumCount int NULL;
IF COL_LENGTH(N'wf.WorkflowStep', N'ConditionJson') IS NULL ALTER TABLE wf.WorkflowStep ADD ConditionJson nvarchar(4000) NULL;
IF COL_LENGTH(N'wf.WorkflowStep', N'ConditionText') IS NULL ALTER TABLE wf.WorkflowStep ADD ConditionText nvarchar(1000) NULL;
IF COL_LENGTH(N'wf.WorkflowStep', N'AllowReturn') IS NULL
    ALTER TABLE wf.WorkflowStep ADD AllowReturn bit NOT NULL CONSTRAINT DF_wf_WorkflowStep_AllowReturn DEFAULT (1);
IF COL_LENGTH(N'wf.WorkflowStep', N'RequireCommentOnReject') IS NULL
    ALTER TABLE wf.WorkflowStep ADD RequireCommentOnReject bit NOT NULL CONSTRAINT DF_wf_WorkflowStep_RequireCommentOnReject DEFAULT (1);
IF COL_LENGTH(N'wf.WorkflowInstance', N'SubjectSnapshotJson') IS NULL ALTER TABLE wf.WorkflowInstance ADD SubjectSnapshotJson nvarchar(4000) NULL;
GO

-- approver types and modes
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_wf_WorkflowStep_ApproverType' AND parent_object_id = OBJECT_ID(N'wf.WorkflowStep')
           AND definition NOT LIKE N'%LINE_MANAGER%')
    ALTER TABLE wf.WorkflowStep DROP CONSTRAINT CK_wf_WorkflowStep_ApproverType;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_wf_WorkflowStep_ApproverType' AND parent_object_id = OBJECT_ID(N'wf.WorkflowStep'))
    ALTER TABLE wf.WorkflowStep ADD CONSTRAINT CK_wf_WorkflowStep_ApproverType
        CHECK (ApproverType IN (N'ROLE', N'USER', N'PROJECT_MANAGER', N'DEPARTMENT_HEAD', N'REQUESTER_MANAGER', N'PARENT_DEPARTMENT_HEAD', N'LINE_MANAGER'));
GO
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_wf_WorkflowStep_ApprovalMode' AND parent_object_id = OBJECT_ID(N'wf.WorkflowStep')
           AND definition NOT LIKE N'%QUORUM%')
    ALTER TABLE wf.WorkflowStep DROP CONSTRAINT CK_wf_WorkflowStep_ApprovalMode;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_wf_WorkflowStep_ApprovalMode' AND parent_object_id = OBJECT_ID(N'wf.WorkflowStep'))
    ALTER TABLE wf.WorkflowStep ADD CONSTRAINT CK_wf_WorkflowStep_ApprovalMode CHECK (ApprovalMode IN (N'ANY', N'ALL', N'QUORUM'));
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_wf_WorkflowStep_ManagerLevel' AND parent_object_id = OBJECT_ID(N'wf.WorkflowStep'))
    ALTER TABLE wf.WorkflowStep ADD CONSTRAINT CK_wf_WorkflowStep_ManagerLevel
        CHECK ((ManagerLevel IS NULL OR ManagerLevel BETWEEN 1 AND 5) AND (ApproverType <> N'LINE_MANAGER' OR ManagerLevel IS NOT NULL));
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_wf_WorkflowStep_Quorum' AND parent_object_id = OBJECT_ID(N'wf.WorkflowStep'))
    ALTER TABLE wf.WorkflowStep ADD CONSTRAINT CK_wf_WorkflowStep_Quorum
        CHECK ((QuorumCount IS NULL OR QuorumCount BETWEEN 1 AND 50) AND (ApprovalMode <> N'QUORUM' OR QuorumCount IS NOT NULL));
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_wf_WorkflowStep_ConditionJson' AND parent_object_id = OBJECT_ID(N'wf.WorkflowStep'))
    ALTER TABLE wf.WorkflowStep ADD CONSTRAINT CK_wf_WorkflowStep_ConditionJson CHECK (ConditionJson IS NULL OR ISJSON(ConditionJson) = 1);
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_wf_WorkflowInstance_SubjectSnapshotJson' AND parent_object_id = OBJECT_ID(N'wf.WorkflowInstance'))
    ALTER TABLE wf.WorkflowInstance ADD CONSTRAINT CK_wf_WorkflowInstance_SubjectSnapshotJson CHECK (SubjectSnapshotJson IS NULL OR ISJSON(SubjectSnapshotJson) = 1);
GO

-- history: SKIP (condition false)
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_wf_WorkflowHistory_Action' AND parent_object_id = OBJECT_ID(N'wf.WorkflowHistory')
           AND definition NOT LIKE N'%''SKIP''%')
    ALTER TABLE wf.WorkflowHistory DROP CONSTRAINT CK_wf_WorkflowHistory_Action;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_wf_WorkflowHistory_Action' AND parent_object_id = OBJECT_ID(N'wf.WorkflowHistory'))
    ALTER TABLE wf.WorkflowHistory ADD CONSTRAINT CK_wf_WorkflowHistory_Action
        CHECK (Action IN (N'SUBMIT', N'APPROVE', N'REJECT', N'RETURN', N'DELEGATE', N'ESCALATE', N'CANCEL', N'COMMENT', N'REMIND', N'AUTO_APPROVE', N'SKIP'));
GO

-- Rollback V094 (approval workflows drawn as a diagram).
-- Refused while a diagram definition or a routed request exists: those belong to approval records – retire them only by a decided procedure
-- (save the workflow again as a linear definition and let the running requests finish).
-- Guards and changes are one batch: a refused guard stops the batch even when the script is run without sqlcmd -b.
-- Run with the migration login: sqlcmd -b -i V094__workflow_graph_designer.down.sql, then DELETE dbo.SchemaVersion WHERE Version = 94.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF COL_LENGTH(N'wf.WorkflowDefinition', N'GraphJson') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM wf.WorkflowDefinition WHERE GraphJson IS NOT NULL)
        THROW 50094, N''V094 rollback refused: workflow definitions are diagrams (wf.WorkflowDefinition.GraphJson).'', 1;');
IF COL_LENGTH(N'wf.WorkflowInstance', N'RouteJson') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM wf.WorkflowInstance WHERE RouteJson IS NOT NULL)
        THROW 50094, N''V094 rollback refused: workflow instances follow a diagram route (wf.WorkflowInstance.RouteJson).'', 1;');
IF EXISTS (SELECT 1 FROM wf.WorkflowHistory WHERE Action = N'NOTIFY')
    THROW 50094, N'V094 rollback refused: diagram notify nodes are recorded in the approval history (wf.WorkflowHistory NOTIFY).', 1;
BEGIN TRANSACTION;
IF OBJECT_ID(N'wf.CK_wf_WorkflowHistory_Action', N'C') IS NOT NULL ALTER TABLE wf.WorkflowHistory DROP CONSTRAINT CK_wf_WorkflowHistory_Action;
ALTER TABLE wf.WorkflowHistory ADD CONSTRAINT CK_wf_WorkflowHistory_Action
    CHECK (Action IN (N'SUBMIT', N'APPROVE', N'REJECT', N'RETURN', N'DELEGATE', N'ESCALATE', N'CANCEL', N'COMMENT', N'REMIND', N'AUTO_APPROVE', N'SKIP'));
IF OBJECT_ID(N'wf.CK_wf_WorkflowInstance_RouteJson', N'C') IS NOT NULL ALTER TABLE wf.WorkflowInstance DROP CONSTRAINT CK_wf_WorkflowInstance_RouteJson;
IF COL_LENGTH(N'wf.WorkflowInstance', N'RouteJson') IS NOT NULL ALTER TABLE wf.WorkflowInstance DROP COLUMN RouteJson;
IF COL_LENGTH(N'wf.WorkflowStep', N'NodeId') IS NOT NULL ALTER TABLE wf.WorkflowStep DROP COLUMN NodeId;
IF OBJECT_ID(N'wf.CK_wf_WorkflowDefinition_GraphJson', N'C') IS NOT NULL ALTER TABLE wf.WorkflowDefinition DROP CONSTRAINT CK_wf_WorkflowDefinition_GraphJson;
IF COL_LENGTH(N'wf.WorkflowDefinition', N'GraphJson') IS NOT NULL ALTER TABLE wf.WorkflowDefinition DROP COLUMN GraphJson;
COMMIT;
GO

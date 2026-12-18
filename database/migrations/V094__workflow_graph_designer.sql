-- V094: approval workflows drawn as a diagram (shared workflow-engine design, HrOnline v2 WORKFLOW_ARCHITECTURE.md §2.1 "Graph"). Additive only.
--   wf.WorkflowDefinition.GraphJson: the diagram saved by the workflow designer – nodes start / approval / condition / notify / approved / rejected
--     and the edges between them; validated by the API on save (one start, acyclic, every node reachable, one output per node or branch).
--     NULL = a linear definition (every definition before V094 keeps working unchanged).
--   wf.WorkflowStep.NodeId: the approval node a step row belongs to (steps of a diagram are still stored as rows, numbered in diagram order,
--     so the inbox, history, SLA and delegation work as before).
--   wf.WorkflowInstance.RouteJson: the node ids a submission passes, fixed at submission from the condition branches and the subject snapshot.
--   wf.WorkflowHistory action NOTIFY: a notify node of the diagram sent its notification.
-- Rollback: database/rollback/V094__workflow_graph_designer.down.sql (refused while a diagram definition or a routed request exists).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF COL_LENGTH(N'wf.WorkflowDefinition', N'GraphJson') IS NULL ALTER TABLE wf.WorkflowDefinition ADD GraphJson nvarchar(max) NULL;
IF COL_LENGTH(N'wf.WorkflowStep', N'NodeId') IS NULL ALTER TABLE wf.WorkflowStep ADD NodeId nvarchar(40) NULL;
IF COL_LENGTH(N'wf.WorkflowInstance', N'RouteJson') IS NULL ALTER TABLE wf.WorkflowInstance ADD RouteJson nvarchar(4000) NULL;
GO

IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_wf_WorkflowDefinition_GraphJson' AND parent_object_id = OBJECT_ID(N'wf.WorkflowDefinition'))
    ALTER TABLE wf.WorkflowDefinition ADD CONSTRAINT CK_wf_WorkflowDefinition_GraphJson CHECK (GraphJson IS NULL OR ISJSON(GraphJson) = 1);
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_wf_WorkflowInstance_RouteJson' AND parent_object_id = OBJECT_ID(N'wf.WorkflowInstance'))
    ALTER TABLE wf.WorkflowInstance ADD CONSTRAINT CK_wf_WorkflowInstance_RouteJson CHECK (RouteJson IS NULL OR ISJSON(RouteJson) = 1);
GO

-- history: NOTIFY (a notify node of the diagram)
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_wf_WorkflowHistory_Action' AND parent_object_id = OBJECT_ID(N'wf.WorkflowHistory')
           AND definition NOT LIKE N'%''NOTIFY''%')
    ALTER TABLE wf.WorkflowHistory DROP CONSTRAINT CK_wf_WorkflowHistory_Action;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_wf_WorkflowHistory_Action' AND parent_object_id = OBJECT_ID(N'wf.WorkflowHistory'))
    ALTER TABLE wf.WorkflowHistory ADD CONSTRAINT CK_wf_WorkflowHistory_Action
        CHECK (Action IN (N'SUBMIT', N'APPROVE', N'REJECT', N'RETURN', N'DELEGATE', N'ESCALATE', N'CANCEL', N'COMMENT', N'REMIND', N'AUTO_APPROVE', N'SKIP', N'NOTIFY'));
GO

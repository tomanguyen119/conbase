-- Rollback V095 (parallel branches, return to the previous step, e-mail / Web Push notifications).
-- Refused while data of these features exists: parallel diagrams, requests routed with the V095 route format, superseded tasks, RETURN_PREVIOUS
-- history, queued or sent push messages, or registered push devices. Those belong to approval records and to users' devices – retire them only by
-- a decided procedure (save the workflows without parallel branches, let running requests finish, have users turn push off).
-- Guards and changes are one batch: a refused guard stops the batch even when the script is run without sqlcmd -b.
-- Run with the migration login: sqlcmd -b -I -i V095__workflow_parallel_return_push.down.sql, then DELETE dbo.SchemaVersion WHERE Version = 95.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF EXISTS (SELECT 1 FROM wf.WorkflowDefinition WHERE GraphJson LIKE N'%"type":"parallel"%' OR GraphJson LIKE N'%"type":"join"%')
    THROW 50095, N'V095 rollback refused: workflow diagrams use parallel branches (wf.WorkflowDefinition.GraphJson).', 1;
IF EXISTS (SELECT 1 FROM wf.WorkflowInstance WHERE RouteJson IS NOT NULL AND (LEN(RouteJson) > 4000 OR LEFT(LTRIM(RouteJson), 1) = N'{'))
    THROW 50095, N'V095 rollback refused: workflow requests follow a V095 route (wf.WorkflowInstance.RouteJson).', 1;
IF COL_LENGTH(N'wf.WorkflowTask', N'IsSuperseded') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM wf.WorkflowTask WHERE IsSuperseded = 1)
        THROW 50095, N''V095 rollback refused: approval tasks were sent back to a previous step (wf.WorkflowTask.IsSuperseded).'', 1;');
IF EXISTS (SELECT 1 FROM wf.WorkflowHistory WHERE Action = N'RETURN_PREVIOUS')
    THROW 50095, N'V095 rollback refused: the approval history records returns to a previous step (RETURN_PREVIOUS).', 1;
IF EXISTS (SELECT 1 FROM core.OutboxMessage WHERE Channel = N'PUSH')
    THROW 50095, N'V095 rollback refused: push messages exist in core.OutboxMessage.', 1;
IF OBJECT_ID(N'core.PushSubscription', N'U') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM core.PushSubscription)
        THROW 50095, N''V095 rollback refused: devices are registered for push notifications (core.PushSubscription).'', 1;');
BEGIN TRANSACTION;
IF OBJECT_ID(N'core.PushSubscription', N'U') IS NOT NULL DROP TABLE core.PushSubscription;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_OutboxMessage_Pending' AND object_id = OBJECT_ID(N'core.OutboxMessage'))
    DROP INDEX IX_core_OutboxMessage_Pending ON core.OutboxMessage;
IF OBJECT_ID(N'core.CK_core_OutboxMessage_Channel', N'C') IS NOT NULL ALTER TABLE core.OutboxMessage DROP CONSTRAINT CK_core_OutboxMessage_Channel;
ALTER TABLE core.OutboxMessage ADD CONSTRAINT CK_core_OutboxMessage_Channel CHECK (Channel IN (N'EMAIL', N'SMS'));
IF OBJECT_ID(N'wf.CK_wf_WorkflowHistory_Action', N'C') IS NOT NULL ALTER TABLE wf.WorkflowHistory DROP CONSTRAINT CK_wf_WorkflowHistory_Action;
ALTER TABLE wf.WorkflowHistory ADD CONSTRAINT CK_wf_WorkflowHistory_Action
    CHECK (Action IN (N'SUBMIT', N'APPROVE', N'REJECT', N'RETURN', N'DELEGATE', N'ESCALATE', N'CANCEL', N'COMMENT', N'REMIND', N'AUTO_APPROVE', N'SKIP', N'NOTIFY'));
IF OBJECT_ID(N'wf.CK_wf_WorkflowInstance_RouteJson', N'C') IS NOT NULL ALTER TABLE wf.WorkflowInstance DROP CONSTRAINT CK_wf_WorkflowInstance_RouteJson;
ALTER TABLE wf.WorkflowInstance ALTER COLUMN RouteJson nvarchar(4000) NULL;
-- ISJSON is SQL Server 2016+; on SQL Server 2014 the migration prelude's dbo.ConbaseIsJson stands in for it (as in the migrated V095)
IF OBJECT_ID(N'dbo.ConbaseIsJson', N'FN') IS NOT NULL
    EXEC (N'ALTER TABLE wf.WorkflowInstance ADD CONSTRAINT CK_wf_WorkflowInstance_RouteJson CHECK (RouteJson IS NULL OR dbo.ConbaseIsJson(RouteJson) = 1)');
ELSE
    EXEC (N'ALTER TABLE wf.WorkflowInstance ADD CONSTRAINT CK_wf_WorkflowInstance_RouteJson CHECK (RouteJson IS NULL OR ISJSON(RouteJson) = 1)');
IF OBJECT_ID(N'wf.DF_wf_WorkflowTask_IsSuperseded', N'D') IS NOT NULL ALTER TABLE wf.WorkflowTask DROP CONSTRAINT DF_wf_WorkflowTask_IsSuperseded;
IF COL_LENGTH(N'wf.WorkflowTask', N'IsSuperseded') IS NOT NULL ALTER TABLE wf.WorkflowTask DROP COLUMN IsSuperseded;
COMMIT;
GO

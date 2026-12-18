-- V095: parallel branches in approval diagrams, return to the previous approval step, e-mail / Web Push notifications. Additive only.
--   wf.WorkflowInstance.RouteJson -> nvarchar(max): the route of a diagram request is now {nodes, edges, done} (taken edges and the nodes already
--     passed), so parallel branches can wait for each other at a join node. Requests saved by V094 (a plain list of node ids) keep working.
--   wf.WorkflowTask.IsSuperseded: tasks of a step that was sent back (return to the previous step) – kept for the history, no longer counted
--     when deciding whether the step is complete or whether a later "skip if already approved" step applies.
--   wf.WorkflowHistory action RETURN_PREVIOUS: an approver sent the request back to the previous approval step.
--   core.OutboxMessage channel PUSH: a Web Push message for one user (Recipient = the user id; Body = JSON title / body / url, no secrets).
--   core.PushSubscription: the browsers (devices) a user allowed to receive Web Push notifications. Endpoint, P256dh and Auth are the browser's
--     public subscription data (RFC 8030 / RFC 8291) needed to encrypt a message for it – no password, OTP or server key is stored here.
--     A device that stops receiving is revoked (RevokedAt), never deleted.
-- Rollback: database/rollback/V095__workflow_parallel_return_push.down.sql (refused while data of these features exists).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF COL_LENGTH(N'wf.WorkflowTask', N'IsSuperseded') IS NULL
    ALTER TABLE wf.WorkflowTask ADD IsSuperseded bit NOT NULL CONSTRAINT DF_wf_WorkflowTask_IsSuperseded DEFAULT (0);
GO

-- RouteJson: nvarchar(4000) -> nvarchar(max) (the check constraint references the column, so it is dropped and added again)
IF EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID(N'wf.WorkflowInstance') AND name = N'RouteJson' AND max_length <> -1)
BEGIN
    IF OBJECT_ID(N'wf.CK_wf_WorkflowInstance_RouteJson', N'C') IS NOT NULL ALTER TABLE wf.WorkflowInstance DROP CONSTRAINT CK_wf_WorkflowInstance_RouteJson;
    ALTER TABLE wf.WorkflowInstance ALTER COLUMN RouteJson nvarchar(max) NULL;
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_wf_WorkflowInstance_RouteJson' AND parent_object_id = OBJECT_ID(N'wf.WorkflowInstance'))
    ALTER TABLE wf.WorkflowInstance ADD CONSTRAINT CK_wf_WorkflowInstance_RouteJson CHECK (RouteJson IS NULL OR ISJSON(RouteJson) = 1);
GO

-- history: RETURN_PREVIOUS
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_wf_WorkflowHistory_Action' AND parent_object_id = OBJECT_ID(N'wf.WorkflowHistory')
           AND definition NOT LIKE N'%''RETURN_PREVIOUS''%')
    ALTER TABLE wf.WorkflowHistory DROP CONSTRAINT CK_wf_WorkflowHistory_Action;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_wf_WorkflowHistory_Action' AND parent_object_id = OBJECT_ID(N'wf.WorkflowHistory'))
    ALTER TABLE wf.WorkflowHistory ADD CONSTRAINT CK_wf_WorkflowHistory_Action
        CHECK (Action IN (N'SUBMIT', N'APPROVE', N'REJECT', N'RETURN', N'DELEGATE', N'ESCALATE', N'CANCEL', N'COMMENT', N'REMIND', N'AUTO_APPROVE', N'SKIP',
                          N'NOTIFY', N'RETURN_PREVIOUS'));
GO

-- outbox: PUSH
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_core_OutboxMessage_Channel' AND parent_object_id = OBJECT_ID(N'core.OutboxMessage')
           AND definition NOT LIKE N'%''PUSH''%')
    ALTER TABLE core.OutboxMessage DROP CONSTRAINT CK_core_OutboxMessage_Channel;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_core_OutboxMessage_Channel' AND parent_object_id = OBJECT_ID(N'core.OutboxMessage'))
    ALTER TABLE core.OutboxMessage ADD CONSTRAINT CK_core_OutboxMessage_Channel CHECK (Channel IN (N'EMAIL', N'SMS', N'PUSH'));
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_OutboxMessage_Pending' AND object_id = OBJECT_ID(N'core.OutboxMessage'))
    CREATE NONCLUSTERED INDEX IX_core_OutboxMessage_Pending ON core.OutboxMessage (Channel, Status, Id) INCLUDE (NextAttemptAt) WHERE Status = N'PENDING';
GO

IF OBJECT_ID(N'core.PushSubscription', N'U') IS NULL
CREATE TABLE core.PushSubscription (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_core_PushSubscription PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_core_PushSubscription_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    UserId bigint NOT NULL CONSTRAINT FK_core_PushSubscription_UserId FOREIGN KEY REFERENCES core.AppUser (Id),
    Endpoint nvarchar(1000) NOT NULL,
    EndpointHash varbinary(32) NOT NULL,
    P256dh varchar(100) NOT NULL,
    Auth varchar(50) NOT NULL,
    UserAgent nvarchar(300) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_core_PushSubscription_CreatedAt DEFAULT (sysutcdatetime()),
    UpdatedAt datetime2(3) NULL,
    LastSuccessAt datetime2(3) NULL,
    FailCount int NOT NULL CONSTRAINT DF_core_PushSubscription_FailCount DEFAULT (0),
    RevokedAt datetime2(3) NULL,
    RevokeReason nvarchar(30) NULL,
    CONSTRAINT CK_core_PushSubscription_Endpoint CHECK (Endpoint LIKE N'https://%'),
    CONSTRAINT CK_core_PushSubscription_Hash CHECK (DATALENGTH(EndpointHash) = 32),
    CONSTRAINT CK_core_PushSubscription_FailCount CHECK (FailCount >= 0),
    CONSTRAINT CK_core_PushSubscription_RevokeReason CHECK (RevokeReason IS NULL OR RevokeReason IN (N'USER', N'EXPIRED', N'FAILED', N'REPLACED'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_core_PushSubscription_EndpointHash' AND object_id = OBJECT_ID(N'core.PushSubscription'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_core_PushSubscription_EndpointHash ON core.PushSubscription (EndpointHash);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_PushSubscription_UserId' AND object_id = OBJECT_ID(N'core.PushSubscription'))
    CREATE NONCLUSTERED INDEX IX_core_PushSubscription_UserId ON core.PushSubscription (UserId, TenantId) WHERE RevokedAt IS NULL;
GO

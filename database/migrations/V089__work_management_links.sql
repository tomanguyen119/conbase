-- V089: Work Management phase 6 – construction integration. One generic link table between a task (prj.ProjectTask) and an EXISTING business
-- record of the same tenant and project (field issue, NCR, QA inspection, safety record, site diary, progress report, contract, contract
-- obligation, BOQ item, purchase request, purchase order, acceptance). No business data is copied: the link stores only the record's name and id
-- (+ the record status last seen, so a status change is notified once). The application validates on every write that the record exists, is not
-- deleted, belongs to the task's tenant, company and project, and that the user may view it (the module's own view permission + project scope).
-- Task ↔ WBS stays on prj.ProjectTask.WbsItemId (no second WBS). Physical progress is never written from task %: a proposal only creates a DRAFT
-- ops.ProgressEntry through the existing progress flow (submit → verify by another person, ops.progress.verify); the link kind PROGRESS records it.
-- "Tạo công việc" from a record is idempotent by ClientRequestId (filtered unique index): a double click or a retry never creates two tasks.
-- Rollback: database/rollback/V089__work_management_links.down.sql (refuses once links exist).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'prj.TaskLink', N'U') IS NULL
CREATE TABLE prj.TaskLink (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_prj_TaskLink PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_prj_TaskLink_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_prj_TaskLink_CompanyId FOREIGN KEY REFERENCES core.Company (Id),
    ProjectId bigint NOT NULL CONSTRAINT FK_prj_TaskLink_ProjectId FOREIGN KEY REFERENCES prj.Project (Id),
    TaskId bigint NOT NULL CONSTRAINT FK_prj_TaskLink_TaskId FOREIGN KEY REFERENCES prj.ProjectTask (Id),
    EntityName nvarchar(60) NOT NULL,
    EntityId bigint NOT NULL,
    -- RELATED: linked by a user · SOURCE: the task was created from this record · PROGRESS: draft progress report proposed from the task's WBS item
    LinkKind nvarchar(20) NOT NULL CONSTRAINT DF_prj_TaskLink_LinkKind DEFAULT (N'RELATED'),
    ClientRequestId nvarchar(64) NULL,
    LastSeenStatus nvarchar(30) NULL,
    LastSeenAt datetime2(3) NULL,
    -- number of status changes seen so far: part of the notice de-duplication key (same transition re-seen after a crash = same key)
    SeenChanges int NOT NULL CONSTRAINT DF_prj_TaskLink_SeenChanges DEFAULT (0),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_prj_TaskLink_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy bigint NOT NULL CONSTRAINT FK_prj_TaskLink_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    RowVersion rowversion NOT NULL,
    CONSTRAINT UQ_prj_TaskLink UNIQUE (TaskId, EntityName, EntityId),
    CONSTRAINT CK_prj_TaskLink_Entity CHECK (EntityName IN (N'ops.FieldIssue', N'ops.NonConformance', N'ops.QualityInspection', N'ops.SafetyRecord',
        N'ops.SiteDiary', N'ops.ProgressEntry', N'ctr.Contract', N'ctr.Obligation', N'est.BoqItem', N'pur.PurchaseRequest', N'pur.PurchaseOrder',
        N'acp.Acceptance')),
    CONSTRAINT CK_prj_TaskLink_Kind CHECK (LinkKind IN (N'RELATED', N'SOURCE', N'PROGRESS')),
    CONSTRAINT CK_prj_TaskLink_EntityId CHECK (EntityId > 0)
);
GO
-- the tasks of one record (record screens, status watch)
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_TaskLink_Entity' AND object_id = OBJECT_ID(N'prj.TaskLink'))
    CREATE NONCLUSTERED INDEX IX_prj_TaskLink_Entity ON prj.TaskLink (TenantId, EntityName, EntityId) INCLUDE (TaskId, LinkKind);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_TaskLink_ProjectId' AND object_id = OBJECT_ID(N'prj.TaskLink'))
    CREATE NONCLUSTERED INDEX IX_prj_TaskLink_ProjectId ON prj.TaskLink (ProjectId);
-- one task per "Tạo công việc" request, whatever the number of clicks / retries
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_prj_TaskLink_ClientRequest' AND object_id = OBJECT_ID(N'prj.TaskLink'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_prj_TaskLink_ClientRequest ON prj.TaskLink (TenantId, ClientRequestId) WHERE ClientRequestId IS NOT NULL;
GO

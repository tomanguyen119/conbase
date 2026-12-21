-- V123 (D6-03, BAD-030 – thiết kế 06 §2.1, §2.2): Change Request phạm vi / tiến độ và baseline tiến độ có duyệt.
--   prj.WbsBaseline (V062) thêm trạng thái DRAFT / PENDING / APPROVED (duyệt qua wf loại WBS_BASELINE) và cờ IsCurrent (baseline hiện hành).
--     Baseline cũ trong DB được coi là APPROVED (không đổi lịch sử); baseline có số lớn nhất của mỗi dự án là baseline hiện hành.
--     Chỉ một baseline hiện hành mỗi dự án (chỉ mục duy nhất có lọc). Baseline tạo sau migration mặc định DRAFT.
--   prj.ChangeRequest (đầu) + prj.ChangeRequestItem (WBS, ngày cũ / mới, trọng số cũ / mới, khối lượng cũ / mới, chi phí ước tính):
--     thay đổi nội bộ, duyệt qua wf loại PROJECT_CHANGE_REQUEST; khi duyệt, ngày và trọng số mới được áp vào prj.WbsItem.
--     VariationId: liên kết (không sao chép số liệu) tới phát sinh hợp đồng ctr.Variation khi CR có ảnh hưởng hợp đồng.
--   Mọi cột khóa ngoại có chỉ mục (SchemaGuardTests).
-- SQL Server 2014. Rollback: database/rollback/V123__project_change_request_baseline_approval.down.sql
--   (từ chối khi đã có Change Request hoặc baseline chưa duyệt / không phải hiện hành theo quy tắc cũ).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- ---- baseline approval ------------------------------------------------------------------------------------------------------------
IF COL_LENGTH(N'prj.WbsBaseline', N'Status') IS NULL
    ALTER TABLE prj.WbsBaseline ADD Status nvarchar(20) NULL;
IF COL_LENGTH(N'prj.WbsBaseline', N'IsCurrent') IS NULL
    ALTER TABLE prj.WbsBaseline ADD IsCurrent bit NOT NULL CONSTRAINT DF_prj_WbsBaseline_IsCurrent DEFAULT (0);
IF COL_LENGTH(N'prj.WbsBaseline', N'WorkflowInstanceId') IS NULL
    ALTER TABLE prj.WbsBaseline ADD WorkflowInstanceId bigint NULL, SubmittedAt datetime2(3) NULL, ApprovedAt datetime2(3) NULL,
        UpdatedAt datetime2(3) NULL, UpdatedBy bigint NULL CONSTRAINT FK_prj_WbsBaseline_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id);
GO
-- existing baselines keep their meaning: approved, the latest one of each project is the current one
UPDATE prj.WbsBaseline SET Status = N'APPROVED' WHERE Status IS NULL;
UPDATE b SET IsCurrent = 1
FROM prj.WbsBaseline b
WHERE b.Status = N'APPROVED' AND NOT EXISTS (SELECT 1 FROM prj.WbsBaseline x WHERE x.ProjectId = b.ProjectId AND x.Status = N'APPROVED' AND x.BaselineNo > b.BaselineNo)
  AND NOT EXISTS (SELECT 1 FROM prj.WbsBaseline y WHERE y.ProjectId = b.ProjectId AND y.IsCurrent = 1);
GO
ALTER TABLE prj.WbsBaseline ALTER COLUMN Status nvarchar(20) NOT NULL;
GO
IF OBJECT_ID(N'prj.DF_prj_WbsBaseline_Status', N'D') IS NULL
    ALTER TABLE prj.WbsBaseline ADD CONSTRAINT DF_prj_WbsBaseline_Status DEFAULT (N'DRAFT') FOR Status;
IF OBJECT_ID(N'prj.CK_prj_WbsBaseline_Status', N'C') IS NULL
    ALTER TABLE prj.WbsBaseline ADD CONSTRAINT CK_prj_WbsBaseline_Status CHECK (Status IN (N'DRAFT', N'PENDING', N'APPROVED'));
IF OBJECT_ID(N'prj.CK_prj_WbsBaseline_Current', N'C') IS NULL
    ALTER TABLE prj.WbsBaseline ADD CONSTRAINT CK_prj_WbsBaseline_Current CHECK (IsCurrent = 0 OR Status = N'APPROVED');
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_prj_WbsBaseline_Current' AND object_id = OBJECT_ID(N'prj.WbsBaseline'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_prj_WbsBaseline_Current ON prj.WbsBaseline (ProjectId) WHERE IsCurrent = 1;
GO

-- ---- change requests --------------------------------------------------------------------------------------------------------------
IF OBJECT_ID(N'prj.ChangeRequest', N'U') IS NULL
CREATE TABLE prj.ChangeRequest (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_prj_ChangeRequest PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_prj_ChangeRequest_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_prj_ChangeRequest_CompanyId FOREIGN KEY REFERENCES core.Company (Id),
    ProjectId bigint NOT NULL CONSTRAINT FK_prj_ChangeRequest_ProjectId FOREIGN KEY REFERENCES prj.Project (Id),
    RequestNo nvarchar(50) NOT NULL,
    Title nvarchar(255) NOT NULL,
    Reason nvarchar(2000) NULL,
    -- link only: the contract variation keeps its own figures (no copy)
    VariationId bigint NULL CONSTRAINT FK_prj_ChangeRequest_VariationId FOREIGN KEY REFERENCES ctr.Variation (Id),
    Status nvarchar(20) NOT NULL CONSTRAINT DF_prj_ChangeRequest_Status DEFAULT (N'DRAFT'),
    WorkflowInstanceId bigint NULL,
    SubmittedAt datetime2(3) NULL,
    ApprovedAt datetime2(3) NULL,
    CancelledAt datetime2(3) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_prj_ChangeRequest_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_prj_ChangeRequest_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_prj_ChangeRequest_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_prj_ChangeRequest_Status CHECK (Status IN (N'DRAFT', N'PENDING', N'APPROVED', N'CANCELLED'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_prj_ChangeRequest_No' AND object_id = OBJECT_ID(N'prj.ChangeRequest'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_prj_ChangeRequest_No ON prj.ChangeRequest (CompanyId, RequestNo);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_ChangeRequest_ProjectId' AND object_id = OBJECT_ID(N'prj.ChangeRequest'))
    CREATE NONCLUSTERED INDEX IX_prj_ChangeRequest_ProjectId ON prj.ChangeRequest (ProjectId, Status);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_ChangeRequest_VariationId' AND object_id = OBJECT_ID(N'prj.ChangeRequest'))
    CREATE NONCLUSTERED INDEX IX_prj_ChangeRequest_VariationId ON prj.ChangeRequest (VariationId) WHERE VariationId IS NOT NULL;
GO

IF OBJECT_ID(N'prj.ChangeRequestItem', N'U') IS NULL
CREATE TABLE prj.ChangeRequestItem (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_prj_ChangeRequestItem PRIMARY KEY CLUSTERED,
    ChangeRequestId bigint NOT NULL CONSTRAINT FK_prj_ChangeRequestItem_ChangeRequestId FOREIGN KEY REFERENCES prj.ChangeRequest (Id),
    WbsItemId bigint NOT NULL CONSTRAINT FK_prj_ChangeRequestItem_WbsItemId FOREIGN KEY REFERENCES prj.WbsItem (Id),
    SortOrder int NOT NULL CONSTRAINT DF_prj_ChangeRequestItem_SortOrder DEFAULT (0),
    -- the WBS values when the request was saved / submitted (approval refuses to apply when the WBS moved since)
    OldStart date NULL,
    OldEnd date NULL,
    OldWeight decimal(9,4) NOT NULL,
    -- the requested values: NULL = unchanged (a date can only be moved, never cleared, by a request)
    NewStart date NULL,
    NewEnd date NULL,
    NewWeight decimal(9,4) NULL,
    -- scope quantities as the basis of the request (the WBS has no quantity column: BOQ / contract quantities change through their own documents)
    Unit nvarchar(30) NULL,
    OldQuantity decimal(19,6) NULL,
    NewQuantity decimal(19,6) NULL,
    EstimatedCost decimal(19,4) NULL,
    Note nvarchar(500) NULL,
    CONSTRAINT CK_prj_ChangeRequestItem_Dates CHECK (NewStart IS NULL OR NewEnd IS NULL OR NewStart <= NewEnd),
    CONSTRAINT CK_prj_ChangeRequestItem_Weight CHECK (NewWeight IS NULL OR NewWeight BETWEEN 0 AND 100000),
    CONSTRAINT CK_prj_ChangeRequestItem_Quantity CHECK ((OldQuantity IS NULL OR OldQuantity >= 0) AND (NewQuantity IS NULL OR NewQuantity >= 0))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_prj_ChangeRequestItem_Wbs' AND object_id = OBJECT_ID(N'prj.ChangeRequestItem'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_prj_ChangeRequestItem_Wbs ON prj.ChangeRequestItem (ChangeRequestId, WbsItemId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_ChangeRequestItem_WbsItemId' AND object_id = OBJECT_ID(N'prj.ChangeRequestItem'))
    CREATE NONCLUSTERED INDEX IX_prj_ChangeRequestItem_WbsItemId ON prj.ChangeRequestItem (WbsItemId);
GO

-- V124 (D6-03, BAD-030 – thiết kế 06 §2.4): hồ sơ hoàn công và bàn giao.
--   prj.CloseoutChecklist: ProjectId NULL = mẫu checklist của công ty (do công ty tự khai báo); ProjectId có giá trị = checklist của dự án
--     (lập từ mẫu – SourceChecklistId – hoặc trống). Hệ thống KHÔNG cài sẵn danh mục hồ sơ hoàn công (cần xác minh căn cứ pháp lý).
--   prj.CloseoutChecklistItem: mục hồ sơ, gắn WBS (tùy chọn), trạng thái NOT_SUBMITTED / SUBMITTED / APPROVED, tham chiếu tài liệu doc.Document
--     (loại ASBUILT có sẵn – kiểm ở ứng dụng).
--   prj.Handover: biên bản bàn giao – phạm vi WBS (NULL = toàn dự án, một hạng mục = nhánh WBS đó), ngày, bên nhận, thời hạn bảo hành do công ty nhập
--     (WarrantyMonths; NULL = không theo dõi), liên kết mốc HANDOVER (prj.Milestone) và yêu cầu duyệt cổng CĐT (cpt.Approval) có sẵn.
--     WarrantyRemindedOn: đã nhắc giải tỏa bảo lãnh bảo hành (một lần khi hết hạn bảo hành).
--   Mọi cột khóa ngoại có chỉ mục (SchemaGuardTests).
-- SQL Server 2014. Rollback: database/rollback/V124__project_closeout_handover.down.sql (từ chối khi đã có dữ liệu).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'prj.CloseoutChecklist', N'U') IS NULL
CREATE TABLE prj.CloseoutChecklist (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_prj_CloseoutChecklist PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_prj_CloseoutChecklist_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_prj_CloseoutChecklist_CompanyId FOREIGN KEY REFERENCES core.Company (Id),
    -- NULL: a company template
    ProjectId bigint NULL CONSTRAINT FK_prj_CloseoutChecklist_ProjectId FOREIGN KEY REFERENCES prj.Project (Id),
    SourceChecklistId bigint NULL CONSTRAINT FK_prj_CloseoutChecklist_SourceChecklistId FOREIGN KEY REFERENCES prj.CloseoutChecklist (Id),
    ChecklistName nvarchar(255) NOT NULL,
    Description nvarchar(1000) NULL,
    IsDeleted bit NOT NULL CONSTRAINT DF_prj_CloseoutChecklist_IsDeleted DEFAULT (0),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_prj_CloseoutChecklist_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_prj_CloseoutChecklist_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_prj_CloseoutChecklist_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    RowVersion rowversion NOT NULL
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_CloseoutChecklist_ProjectId' AND object_id = OBJECT_ID(N'prj.CloseoutChecklist'))
    CREATE NONCLUSTERED INDEX IX_prj_CloseoutChecklist_ProjectId ON prj.CloseoutChecklist (ProjectId) WHERE ProjectId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_CloseoutChecklist_SourceChecklistId' AND object_id = OBJECT_ID(N'prj.CloseoutChecklist'))
    CREATE NONCLUSTERED INDEX IX_prj_CloseoutChecklist_SourceChecklistId ON prj.CloseoutChecklist (SourceChecklistId) WHERE SourceChecklistId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_CloseoutChecklist_Company' AND object_id = OBJECT_ID(N'prj.CloseoutChecklist'))
    CREATE NONCLUSTERED INDEX IX_prj_CloseoutChecklist_Company ON prj.CloseoutChecklist (CompanyId, ProjectId);
GO

IF OBJECT_ID(N'prj.CloseoutChecklistItem', N'U') IS NULL
CREATE TABLE prj.CloseoutChecklistItem (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_prj_CloseoutChecklistItem PRIMARY KEY CLUSTERED,
    ChecklistId bigint NOT NULL CONSTRAINT FK_prj_CloseoutChecklistItem_ChecklistId FOREIGN KEY REFERENCES prj.CloseoutChecklist (Id),
    ItemName nvarchar(255) NOT NULL,
    Description nvarchar(1000) NULL,
    IsRequired bit NOT NULL CONSTRAINT DF_prj_CloseoutChecklistItem_IsRequired DEFAULT (1),
    SortOrder int NOT NULL CONSTRAINT DF_prj_CloseoutChecklistItem_SortOrder DEFAULT (0),
    WbsItemId bigint NULL CONSTRAINT FK_prj_CloseoutChecklistItem_WbsItemId FOREIGN KEY REFERENCES prj.WbsItem (Id),
    DocumentId bigint NULL CONSTRAINT FK_prj_CloseoutChecklistItem_DocumentId FOREIGN KEY REFERENCES doc.Document (Id),
    Status nvarchar(20) NOT NULL CONSTRAINT DF_prj_CloseoutChecklistItem_Status DEFAULT (N'NOT_SUBMITTED'),
    StatusNote nvarchar(500) NULL,
    SubmittedAt datetime2(3) NULL,
    ApprovedAt datetime2(3) NULL,
    IsDeleted bit NOT NULL CONSTRAINT DF_prj_CloseoutChecklistItem_IsDeleted DEFAULT (0),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_prj_CloseoutChecklistItem_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_prj_CloseoutChecklistItem_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_prj_CloseoutChecklistItem_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_prj_CloseoutChecklistItem_Status CHECK (Status IN (N'NOT_SUBMITTED', N'SUBMITTED', N'APPROVED')),
    -- submitted / approved always points at the document
    CONSTRAINT CK_prj_CloseoutChecklistItem_Document CHECK (Status = N'NOT_SUBMITTED' OR DocumentId IS NOT NULL)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_CloseoutChecklistItem_ChecklistId' AND object_id = OBJECT_ID(N'prj.CloseoutChecklistItem'))
    CREATE NONCLUSTERED INDEX IX_prj_CloseoutChecklistItem_ChecklistId ON prj.CloseoutChecklistItem (ChecklistId, SortOrder);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_CloseoutChecklistItem_WbsItemId' AND object_id = OBJECT_ID(N'prj.CloseoutChecklistItem'))
    CREATE NONCLUSTERED INDEX IX_prj_CloseoutChecklistItem_WbsItemId ON prj.CloseoutChecklistItem (WbsItemId) WHERE WbsItemId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_CloseoutChecklistItem_DocumentId' AND object_id = OBJECT_ID(N'prj.CloseoutChecklistItem'))
    CREATE NONCLUSTERED INDEX IX_prj_CloseoutChecklistItem_DocumentId ON prj.CloseoutChecklistItem (DocumentId) WHERE DocumentId IS NOT NULL;
GO

IF OBJECT_ID(N'prj.Handover', N'U') IS NULL
CREATE TABLE prj.Handover (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_prj_Handover PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_prj_Handover_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_prj_Handover_CompanyId FOREIGN KEY REFERENCES core.Company (Id),
    ProjectId bigint NOT NULL CONSTRAINT FK_prj_Handover_ProjectId FOREIGN KEY REFERENCES prj.Project (Id),
    HandoverNo nvarchar(50) NOT NULL,
    Title nvarchar(255) NOT NULL,
    -- NULL: the whole project; otherwise the WBS item and everything under it
    WbsItemId bigint NULL CONSTRAINT FK_prj_Handover_WbsItemId FOREIGN KEY REFERENCES prj.WbsItem (Id),
    HandoverDate date NOT NULL,
    ReceiverName nvarchar(255) NOT NULL,
    ReceiverPartnerId bigint NULL CONSTRAINT FK_prj_Handover_ReceiverPartnerId FOREIGN KEY REFERENCES core.Partner (Id),
    -- entered by the company (no statutory period is built in)
    WarrantyMonths int NULL,
    WarrantyEndDate date NULL,
    MilestoneId bigint NULL CONSTRAINT FK_prj_Handover_MilestoneId FOREIGN KEY REFERENCES prj.Milestone (Id),
    PortalApprovalId bigint NULL CONSTRAINT FK_prj_Handover_PortalApprovalId FOREIGN KEY REFERENCES cpt.Approval (Id),
    Status nvarchar(20) NOT NULL CONSTRAINT DF_prj_Handover_Status DEFAULT (N'DRAFT'),
    Note nvarchar(2000) NULL,
    ConfirmedAt datetime2(3) NULL,
    CancelledAt datetime2(3) NULL,
    WarrantyRemindedOn date NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_prj_Handover_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_prj_Handover_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_prj_Handover_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_prj_Handover_Status CHECK (Status IN (N'DRAFT', N'CONFIRMED', N'CANCELLED')),
    CONSTRAINT CK_prj_Handover_Warranty CHECK (WarrantyMonths IS NULL OR WarrantyMonths BETWEEN 0 AND 600),
    CONSTRAINT CK_prj_Handover_WarrantyEnd CHECK ((WarrantyMonths IS NULL AND WarrantyEndDate IS NULL) OR (WarrantyMonths IS NOT NULL AND WarrantyEndDate IS NOT NULL))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_prj_Handover_No' AND object_id = OBJECT_ID(N'prj.Handover'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_prj_Handover_No ON prj.Handover (CompanyId, HandoverNo);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_Handover_ProjectId' AND object_id = OBJECT_ID(N'prj.Handover'))
    CREATE NONCLUSTERED INDEX IX_prj_Handover_ProjectId ON prj.Handover (ProjectId, Status);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_Handover_WbsItemId' AND object_id = OBJECT_ID(N'prj.Handover'))
    CREATE NONCLUSTERED INDEX IX_prj_Handover_WbsItemId ON prj.Handover (WbsItemId) WHERE WbsItemId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_Handover_ReceiverPartnerId' AND object_id = OBJECT_ID(N'prj.Handover'))
    CREATE NONCLUSTERED INDEX IX_prj_Handover_ReceiverPartnerId ON prj.Handover (ReceiverPartnerId) WHERE ReceiverPartnerId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_Handover_MilestoneId' AND object_id = OBJECT_ID(N'prj.Handover'))
    CREATE NONCLUSTERED INDEX IX_prj_Handover_MilestoneId ON prj.Handover (MilestoneId) WHERE MilestoneId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_Handover_PortalApprovalId' AND object_id = OBJECT_ID(N'prj.Handover'))
    CREATE NONCLUSTERED INDEX IX_prj_Handover_PortalApprovalId ON prj.Handover (PortalApprovalId) WHERE PortalApprovalId IS NOT NULL;
-- warranty reminders: confirmed handovers whose warranty has ended and was not reminded yet
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_Handover_WarrantyDue' AND object_id = OBJECT_ID(N'prj.Handover'))
    CREATE NONCLUSTERED INDEX IX_prj_Handover_WarrantyDue ON prj.Handover (CompanyId, WarrantyEndDate)
        WHERE Status = N'CONFIRMED' AND WarrantyEndDate IS NOT NULL AND WarrantyRemindedOn IS NULL;
GO

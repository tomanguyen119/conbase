-- V127 (Đợt 6 – D6-05, BAD-030 điểm 3): kế hoạch kiểm tra và thử nghiệm (ITP) / điểm dừng (hold point) – docs/conbase-audit/06_PROJECT_RESOURCES.md §3.4.
--   qa.InspectionTestPlan – một ITP: theo hạng mục WBS của dự án (áp cho hạng mục đó và mọi hạng mục con) và / hoặc theo loại công việc
--     (WorkType = nhãn loại nút của WBS prj.WbsItem.NodeType); ProjectId NULL = ITP dùng chung cả công ty theo loại công việc.
--     DRAFT → ACTIVE (chỉ ITP đang áp dụng mới được xét) → INACTIVE. ActivatedAt: thời điểm áp dụng gần nhất – ITP chỉ xét chứng từ
--     (báo cáo tiến độ, biên bản nghiệm thu) lập từ thời điểm này (không đổi kết quả chứng từ lập trước).
--   qa.ItpItem – bước kiểm: HOLD (điểm dừng) / WITNESS (chứng kiến) / REVIEW (xem xét hồ sơ), bên tham gia (chữ tự do), tiêu chí chấp nhận,
--     ProgressGate: phải đạt trước khi báo cáo tiến độ lũy kế từ X% trở lên (mặc định 100 = trước khi báo cáo hoàn thành).
--   ops.QualityInspection.ItpItemId – phiếu kiểm tra chất lượng sẵn có ghi kết quả cho bước kiểm (không tạo bảng phiếu kiểm thứ hai).
--     Bước kiểm "đạt" với một hạng mục WBS khi phiếu kiểm tra hoàn tất gần nhất của bước đó (trên hạng mục hoặc hạng mục cha) là PASS / CONDITIONAL.
--   Cài đặt công ty quality.itpEnforcement (NONE / WARN / BLOCK, mặc định WARN) lưu ở core.Setting sẵn có – không cần cột / bảng.
-- Không ghi dữ liệu. SQL Server 2014. Rollback: database/rollback/V127__itp_hold_points.down.sql (từ chối khi đã có ITP hoặc phiếu gắn bước kiểm).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF SCHEMA_ID(N'qa') IS NULL EXEC (N'CREATE SCHEMA [qa] AUTHORIZATION dbo');
GO

IF OBJECT_ID(N'qa.InspectionTestPlan', N'U') IS NULL
CREATE TABLE qa.InspectionTestPlan (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_qa_InspectionTestPlan PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_qa_InspectionTestPlan_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_qa_InspectionTestPlan_CompanyId FOREIGN KEY REFERENCES core.Company (Id),
    -- NULL = dùng chung cả công ty (bắt buộc có WorkType)
    ProjectId bigint NULL CONSTRAINT FK_qa_InspectionTestPlan_ProjectId FOREIGN KEY REFERENCES prj.Project (Id),
    WbsItemId bigint NULL CONSTRAINT FK_qa_InspectionTestPlan_WbsItemId FOREIGN KEY REFERENCES prj.WbsItem (Id),
    WorkType nvarchar(30) NULL,
    PlanCode nvarchar(50) NOT NULL,
    PlanName nvarchar(255) NOT NULL,
    Description nvarchar(2000) NULL,
    Status nvarchar(20) NOT NULL CONSTRAINT DF_qa_InspectionTestPlan_Status DEFAULT (N'DRAFT'),
    ActivatedAt datetime2(3) NULL,
    ActivatedBy bigint NULL CONSTRAINT FK_qa_InspectionTestPlan_ActivatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    IsDeleted bit NOT NULL CONSTRAINT DF_qa_InspectionTestPlan_IsDeleted DEFAULT (0),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_qa_InspectionTestPlan_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_qa_InspectionTestPlan_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_qa_InspectionTestPlan_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_qa_InspectionTestPlan_Status CHECK (Status IN (N'DRAFT', N'ACTIVE', N'INACTIVE')),
    CONSTRAINT CK_qa_InspectionTestPlan_Activated CHECK (Status = N'DRAFT' OR ActivatedAt IS NOT NULL),
    CONSTRAINT CK_qa_InspectionTestPlan_Scope CHECK (
        (ProjectId IS NULL AND WbsItemId IS NULL AND WorkType IS NOT NULL)
        OR (ProjectId IS NOT NULL AND (WbsItemId IS NOT NULL OR WorkType IS NOT NULL)))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_qa_InspectionTestPlan_Code' AND object_id = OBJECT_ID(N'qa.InspectionTestPlan'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_qa_InspectionTestPlan_Code ON qa.InspectionTestPlan (CompanyId, PlanCode) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_qa_InspectionTestPlan_TenantId' AND object_id = OBJECT_ID(N'qa.InspectionTestPlan'))
    CREATE NONCLUSTERED INDEX IX_qa_InspectionTestPlan_TenantId ON qa.InspectionTestPlan (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_qa_InspectionTestPlan_CompanyStatus' AND object_id = OBJECT_ID(N'qa.InspectionTestPlan'))
    CREATE NONCLUSTERED INDEX IX_qa_InspectionTestPlan_CompanyStatus ON qa.InspectionTestPlan (CompanyId, Status) INCLUDE (ProjectId, WbsItemId, WorkType)
        WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_qa_InspectionTestPlan_ProjectId' AND object_id = OBJECT_ID(N'qa.InspectionTestPlan'))
    CREATE NONCLUSTERED INDEX IX_qa_InspectionTestPlan_ProjectId ON qa.InspectionTestPlan (ProjectId) WHERE ProjectId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_qa_InspectionTestPlan_WbsItemId' AND object_id = OBJECT_ID(N'qa.InspectionTestPlan'))
    CREATE NONCLUSTERED INDEX IX_qa_InspectionTestPlan_WbsItemId ON qa.InspectionTestPlan (WbsItemId) WHERE WbsItemId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_qa_InspectionTestPlan_ActivatedBy' AND object_id = OBJECT_ID(N'qa.InspectionTestPlan'))
    CREATE NONCLUSTERED INDEX IX_qa_InspectionTestPlan_ActivatedBy ON qa.InspectionTestPlan (ActivatedBy) WHERE ActivatedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_qa_InspectionTestPlan_CreatedBy' AND object_id = OBJECT_ID(N'qa.InspectionTestPlan'))
    CREATE NONCLUSTERED INDEX IX_qa_InspectionTestPlan_CreatedBy ON qa.InspectionTestPlan (CreatedBy);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_qa_InspectionTestPlan_UpdatedBy' AND object_id = OBJECT_ID(N'qa.InspectionTestPlan'))
    CREATE NONCLUSTERED INDEX IX_qa_InspectionTestPlan_UpdatedBy ON qa.InspectionTestPlan (UpdatedBy) WHERE UpdatedBy IS NOT NULL;
GO

IF OBJECT_ID(N'qa.ItpItem', N'U') IS NULL
CREATE TABLE qa.ItpItem (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_qa_ItpItem PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_qa_ItpItem_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    PlanId bigint NOT NULL CONSTRAINT FK_qa_ItpItem_PlanId FOREIGN KEY REFERENCES qa.InspectionTestPlan (Id),
    SeqNo int NOT NULL,
    StepName nvarchar(255) NOT NULL,
    AcceptanceCriteria nvarchar(2000) NULL,
    PointType nvarchar(10) NOT NULL,
    -- bên tham gia (chữ tự do: "TVGS, CĐT, Nhà thầu"…) – không phải danh mục pháp định
    Parties nvarchar(500) NULL,
    ProgressGate decimal(5,2) NOT NULL CONSTRAINT DF_qa_ItpItem_ProgressGate DEFAULT (100),
    IsDeleted bit NOT NULL CONSTRAINT DF_qa_ItpItem_IsDeleted DEFAULT (0),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_qa_ItpItem_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_qa_ItpItem_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_qa_ItpItem_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_qa_ItpItem_PointType CHECK (PointType IN (N'HOLD', N'WITNESS', N'REVIEW')),
    CONSTRAINT CK_qa_ItpItem_ProgressGate CHECK (ProgressGate > 0 AND ProgressGate <= 100),
    CONSTRAINT CK_qa_ItpItem_SeqNo CHECK (SeqNo > 0)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_qa_ItpItem_PlanSeq' AND object_id = OBJECT_ID(N'qa.ItpItem'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_qa_ItpItem_PlanSeq ON qa.ItpItem (PlanId, SeqNo) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_qa_ItpItem_PlanId' AND object_id = OBJECT_ID(N'qa.ItpItem'))
    CREATE NONCLUSTERED INDEX IX_qa_ItpItem_PlanId ON qa.ItpItem (PlanId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_qa_ItpItem_TenantId' AND object_id = OBJECT_ID(N'qa.ItpItem'))
    CREATE NONCLUSTERED INDEX IX_qa_ItpItem_TenantId ON qa.ItpItem (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_qa_ItpItem_CreatedBy' AND object_id = OBJECT_ID(N'qa.ItpItem'))
    CREATE NONCLUSTERED INDEX IX_qa_ItpItem_CreatedBy ON qa.ItpItem (CreatedBy);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_qa_ItpItem_UpdatedBy' AND object_id = OBJECT_ID(N'qa.ItpItem'))
    CREATE NONCLUSTERED INDEX IX_qa_ItpItem_UpdatedBy ON qa.ItpItem (UpdatedBy) WHERE UpdatedBy IS NOT NULL;
GO

-- ---- phiếu kiểm tra chất lượng sẵn có ghi kết quả cho một bước kiểm (tùy chọn; phiếu cũ: NULL) ---------------------------------------------
IF COL_LENGTH(N'ops.QualityInspection', N'ItpItemId') IS NULL
    ALTER TABLE ops.QualityInspection ADD ItpItemId bigint NULL CONSTRAINT FK_ops_QualityInspection_ItpItemId FOREIGN KEY REFERENCES qa.ItpItem (Id);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ops_QualityInspection_ItpItemId' AND object_id = OBJECT_ID(N'ops.QualityInspection'))
    CREATE NONCLUSTERED INDEX IX_ops_QualityInspection_ItpItemId ON ops.QualityInspection (ItpItemId) INCLUDE (WbsItemId, Status, Result, InspectionDate)
        WHERE ItpItemId IS NOT NULL;
GO

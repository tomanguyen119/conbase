-- V125 (D6-04, BAD-030 – thiết kế Đợt 6 §3.3): tổ đội, ca, chấm công hiện trường.
--   res.Shift            ca làm việc theo công ty (mã, tên, giờ, hệ số công).
--   res.Crew             tổ đội: nội bộ hoặc của thầu phụ (PartnerId), tổ trưởng (tên / điện thoại – tối thiểu), HĐ khoán (ContractId, tùy chọn),
--                        đơn giá công khoán của tổ (DailyRate, tùy chọn), mã chi phí nhân công mặc định (tùy chọn).
--   res.CrewMember       thành viên: nhân viên HrOnline (core.HrEmployee) HOẶC người ngoài danh sách (họ tên + số CCCD KHÔNG bắt buộc).
--                        Không có cột ảnh / tệp giấy tờ: hệ thống không lưu ảnh CCCD (bảo vệ dữ liệu cá nhân – lưu tối thiểu).
--   res.CrewAttendance   bảng chấm công một tổ, một ngày, một ca, một dự án (WBS tùy chọn); duyệt qua wf loại CREW_ATTENDANCE.
--                        UnitRate / RateSource / CostAmount: chụp lúc duyệt (chi phí khoán – chỉ khi công ty bật).
--   res.CrewAttendanceLine số công từng thành viên (0 < ManDays ≤ 3).
-- Không bảng nào trùng bảng có sẵn: ops.SiteDiaryManpower giữ nguyên (nhật ký vẫn nhập tay được, chỉ lấy tổng từ chấm công khi có);
-- prj.Timesheet là giờ công người dùng hệ thống theo tuần (công việc văn phòng), không phải công nhân hiện trường.
-- Mọi cột khóa ngoại có chỉ mục (SchemaGuardTests). SQL Server 2014 (không STRING_AGG / JSON / CREATE OR ALTER / DROP IF EXISTS).
-- Rollback: database/rollback/V125__site_crews_attendance.down.sql (từ chối khi đã có dữ liệu tổ đội / chấm công).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF SCHEMA_ID(N'res') IS NULL EXEC(N'CREATE SCHEMA res AUTHORIZATION dbo');
GO

IF OBJECT_ID(N'res.Shift', N'U') IS NULL
CREATE TABLE res.Shift (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_res_Shift PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_res_Shift_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_res_Shift_CompanyId FOREIGN KEY REFERENCES core.Company (Id),
    ShiftCode nvarchar(30) NOT NULL,
    ShiftName nvarchar(100) NOT NULL,
    StartTime time(0) NULL,
    EndTime time(0) NULL,
    -- hệ số công của ca (ca đêm / tăng ca do công ty tự khai báo; không cài sẵn hệ số pháp định)
    Factor decimal(5,2) NOT NULL CONSTRAINT DF_res_Shift_Factor DEFAULT (1),
    IsActive bit NOT NULL CONSTRAINT DF_res_Shift_IsActive DEFAULT (1),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_res_Shift_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy bigint NULL CONSTRAINT FK_res_Shift_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_res_Shift_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    IsDeleted bit NOT NULL CONSTRAINT DF_res_Shift_IsDeleted DEFAULT (0),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_res_Shift_Factor CHECK (Factor > 0 AND Factor <= 5)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_res_Shift_Code' AND object_id = OBJECT_ID(N'res.Shift'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_res_Shift_Code ON res.Shift (CompanyId, ShiftCode) WHERE IsDeleted = 0;
GO

IF OBJECT_ID(N'res.Crew', N'U') IS NULL
CREATE TABLE res.Crew (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_res_Crew PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_res_Crew_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_res_Crew_CompanyId FOREIGN KEY REFERENCES core.Company (Id),
    CrewCode nvarchar(30) NOT NULL,
    CrewName nvarchar(200) NOT NULL,
    CrewType nvarchar(20) NOT NULL,
    PartnerId bigint NULL CONSTRAINT FK_res_Crew_PartnerId FOREIGN KEY REFERENCES core.Partner (Id),
    ContractId bigint NULL CONSTRAINT FK_res_Crew_ContractId FOREIGN KEY REFERENCES ctr.Contract (Id),
    LeaderName nvarchar(150) NULL,
    LeaderPhone nvarchar(30) NULL,
    DailyRate decimal(19,4) NULL,
    CostCodeId bigint NULL CONSTRAINT FK_res_Crew_CostCodeId FOREIGN KEY REFERENCES est.CostCode (Id),
    IsActive bit NOT NULL CONSTRAINT DF_res_Crew_IsActive DEFAULT (1),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_res_Crew_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy bigint NULL CONSTRAINT FK_res_Crew_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_res_Crew_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    IsDeleted bit NOT NULL CONSTRAINT DF_res_Crew_IsDeleted DEFAULT (0),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_res_Crew_Type CHECK (CrewType IN (N'INTERNAL', N'SUBCONTRACTOR')),
    CONSTRAINT CK_res_Crew_Partner CHECK (CrewType = N'INTERNAL' OR PartnerId IS NOT NULL),
    CONSTRAINT CK_res_Crew_Rate CHECK (DailyRate IS NULL OR DailyRate >= 0)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_res_Crew_Code' AND object_id = OBJECT_ID(N'res.Crew'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_res_Crew_Code ON res.Crew (CompanyId, CrewCode) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_res_Crew_PartnerId' AND object_id = OBJECT_ID(N'res.Crew'))
    CREATE NONCLUSTERED INDEX IX_res_Crew_PartnerId ON res.Crew (PartnerId) WHERE PartnerId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_res_Crew_ContractId' AND object_id = OBJECT_ID(N'res.Crew'))
    CREATE NONCLUSTERED INDEX IX_res_Crew_ContractId ON res.Crew (ContractId) WHERE ContractId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_res_Crew_CostCodeId' AND object_id = OBJECT_ID(N'res.Crew'))
    CREATE NONCLUSTERED INDEX IX_res_Crew_CostCodeId ON res.Crew (CostCodeId) WHERE CostCodeId IS NOT NULL;
GO

IF OBJECT_ID(N'res.CrewMember', N'U') IS NULL
CREATE TABLE res.CrewMember (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_res_CrewMember PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_res_CrewMember_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    CrewId bigint NOT NULL CONSTRAINT FK_res_CrewMember_CrewId FOREIGN KEY REFERENCES res.Crew (Id),
    -- nhân viên có hợp đồng lao động (HrOnline): tên đọc từ core.HrEmployee, không sao chép; không sinh chi phí khoán
    HrEmployeeId bigint NULL CONSTRAINT FK_res_CrewMember_HrEmployeeId FOREIGN KEY REFERENCES core.HrEmployee (Id),
    -- người ngoài danh sách: họ tên bắt buộc, CCCD không bắt buộc (không lưu ảnh giấy tờ)
    FullName nvarchar(150) NULL,
    IdNumber nvarchar(20) NULL,
    TradeName nvarchar(100) NULL,
    JoinedOn date NULL,
    LeftOn date NULL,
    IsActive bit NOT NULL CONSTRAINT DF_res_CrewMember_IsActive DEFAULT (1),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_res_CrewMember_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy bigint NULL CONSTRAINT FK_res_CrewMember_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_res_CrewMember_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    IsDeleted bit NOT NULL CONSTRAINT DF_res_CrewMember_IsDeleted DEFAULT (0),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_res_CrewMember_Who CHECK (HrEmployeeId IS NOT NULL OR FullName IS NOT NULL),
    CONSTRAINT CK_res_CrewMember_Dates CHECK (JoinedOn IS NULL OR LeftOn IS NULL OR JoinedOn <= LeftOn)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_res_CrewMember_CrewId' AND object_id = OBJECT_ID(N'res.CrewMember'))
    CREATE NONCLUSTERED INDEX IX_res_CrewMember_CrewId ON res.CrewMember (CrewId) INCLUDE (IsDeleted, IsActive, HrEmployeeId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_res_CrewMember_HrEmployeeId' AND object_id = OBJECT_ID(N'res.CrewMember'))
    CREATE NONCLUSTERED INDEX IX_res_CrewMember_HrEmployeeId ON res.CrewMember (HrEmployeeId) WHERE HrEmployeeId IS NOT NULL;
-- một nhân viên HrOnline chỉ một dòng còn hiệu lực trong một tổ
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_res_CrewMember_Hr' AND object_id = OBJECT_ID(N'res.CrewMember'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_res_CrewMember_Hr ON res.CrewMember (CrewId, HrEmployeeId) WHERE HrEmployeeId IS NOT NULL AND IsDeleted = 0;
GO

IF OBJECT_ID(N'res.CrewAttendance', N'U') IS NULL
CREATE TABLE res.CrewAttendance (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_res_CrewAttendance PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_res_CrewAttendance_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_res_CrewAttendance_CompanyId FOREIGN KEY REFERENCES core.Company (Id),
    AttendanceNo nvarchar(50) NOT NULL,
    ProjectId bigint NOT NULL CONSTRAINT FK_res_CrewAttendance_ProjectId FOREIGN KEY REFERENCES prj.Project (Id),
    CrewId bigint NOT NULL CONSTRAINT FK_res_CrewAttendance_CrewId FOREIGN KEY REFERENCES res.Crew (Id),
    ShiftId bigint NULL CONSTRAINT FK_res_CrewAttendance_ShiftId FOREIGN KEY REFERENCES res.Shift (Id),
    WbsItemId bigint NULL CONSTRAINT FK_res_CrewAttendance_WbsItemId FOREIGN KEY REFERENCES prj.WbsItem (Id),
    WorkDate date NOT NULL,
    TotalManDays decimal(9,2) NOT NULL CONSTRAINT DF_res_CrewAttendance_TotalManDays DEFAULT (0),
    HeadCount int NOT NULL CONSTRAINT DF_res_CrewAttendance_HeadCount DEFAULT (0),
    Note nvarchar(1000) NULL,
    Status nvarchar(20) NOT NULL CONSTRAINT DF_res_CrewAttendance_Status DEFAULT (N'DRAFT'),
    WorkflowInstanceId bigint NULL CONSTRAINT FK_res_CrewAttendance_WorkflowInstanceId FOREIGN KEY REFERENCES wf.WorkflowInstance (Id),
    ApprovedAt datetime2(3) NULL,
    -- chụp lúc duyệt: đơn giá công khoán và nguồn (CREW / CONTRACT), số công tính chi phí (không gồm nhân viên có HĐ lao động), số tiền đã ghi sổ
    UnitRate decimal(19,4) NULL,
    RateSource nvarchar(20) NULL,
    CostedManDays decimal(9,2) NULL,
    CostAmount decimal(19,4) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_res_CrewAttendance_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy bigint NULL CONSTRAINT FK_res_CrewAttendance_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_res_CrewAttendance_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    IsDeleted bit NOT NULL CONSTRAINT DF_res_CrewAttendance_IsDeleted DEFAULT (0),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_res_CrewAttendance_Status CHECK (Status IN (N'DRAFT', N'PENDING_APPROVAL', N'APPROVED', N'REJECTED', N'CANCELLED')),
    CONSTRAINT CK_res_CrewAttendance_RateSource CHECK (RateSource IS NULL OR RateSource IN (N'CREW', N'CONTRACT', N'NONE', N'DISABLED')),
    CONSTRAINT CK_res_CrewAttendance_Totals CHECK (TotalManDays >= 0 AND HeadCount >= 0)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_res_CrewAttendance_No' AND object_id = OBJECT_ID(N'res.CrewAttendance'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_res_CrewAttendance_No ON res.CrewAttendance (CompanyId, AttendanceNo);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_res_CrewAttendance_ProjectId' AND object_id = OBJECT_ID(N'res.CrewAttendance'))
    CREATE NONCLUSTERED INDEX IX_res_CrewAttendance_ProjectId ON res.CrewAttendance (ProjectId, WorkDate) INCLUDE (CrewId, Status, IsDeleted, TotalManDays, HeadCount);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_res_CrewAttendance_CrewId' AND object_id = OBJECT_ID(N'res.CrewAttendance'))
    CREATE NONCLUSTERED INDEX IX_res_CrewAttendance_CrewId ON res.CrewAttendance (CrewId, WorkDate);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_res_CrewAttendance_ShiftId' AND object_id = OBJECT_ID(N'res.CrewAttendance'))
    CREATE NONCLUSTERED INDEX IX_res_CrewAttendance_ShiftId ON res.CrewAttendance (ShiftId) WHERE ShiftId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_res_CrewAttendance_WbsItemId' AND object_id = OBJECT_ID(N'res.CrewAttendance'))
    CREATE NONCLUSTERED INDEX IX_res_CrewAttendance_WbsItemId ON res.CrewAttendance (WbsItemId) WHERE WbsItemId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_res_CrewAttendance_WorkflowInstanceId' AND object_id = OBJECT_ID(N'res.CrewAttendance'))
    CREATE NONCLUSTERED INDEX IX_res_CrewAttendance_WorkflowInstanceId ON res.CrewAttendance (WorkflowInstanceId) WHERE WorkflowInstanceId IS NOT NULL;
GO

IF OBJECT_ID(N'res.CrewAttendanceLine', N'U') IS NULL
CREATE TABLE res.CrewAttendanceLine (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_res_CrewAttendanceLine PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_res_CrewAttendanceLine_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    AttendanceId bigint NOT NULL CONSTRAINT FK_res_CrewAttendanceLine_AttendanceId FOREIGN KEY REFERENCES res.CrewAttendance (Id),
    MemberId bigint NOT NULL CONSTRAINT FK_res_CrewAttendanceLine_MemberId FOREIGN KEY REFERENCES res.CrewMember (Id),
    ManDays decimal(5,2) NOT NULL,
    Note nvarchar(500) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_res_CrewAttendanceLine_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy bigint NULL CONSTRAINT FK_res_CrewAttendanceLine_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    CONSTRAINT UQ_res_CrewAttendanceLine UNIQUE (AttendanceId, MemberId),
    CONSTRAINT CK_res_CrewAttendanceLine_ManDays CHECK (ManDays > 0 AND ManDays <= 3)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_res_CrewAttendanceLine_MemberId' AND object_id = OBJECT_ID(N'res.CrewAttendanceLine'))
    CREATE NONCLUSTERED INDEX IX_res_CrewAttendanceLine_MemberId ON res.CrewAttendanceLine (MemberId);
GO

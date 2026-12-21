-- V115 (Đợt 4 – D4-01): tính giá ca máy / đơn giá nhân công từ số liệu doanh nghiệp khai báo, ghi vào bộ giá (est.ResourcePrice) – không có bảng giá
-- song song: kết quả là đơn giá của tài nguyên trong một bộ giá nháp, kỳ hiệu lực là kỳ áp dụng của bộ giá (PeriodFrom / PeriodTo), tra giá khi phân
-- tích đơn giá đi qua đúng đường tra giá đã có (bộ đã phát hành, còn hiệu lực ở ngày lập giá).
--  * est.ResourcePriceBuildUp: một dòng = cách tính giá của một tài nguyên (máy hoặc nhân công) trong một bộ giá.
--    MACHINE: nguyên giá, giá trị thu hồi, tỷ lệ khấu hao / sửa chữa / chi phí khác (%/năm), số ca/năm, hệ số nhiên liệu phụ (nhiên liệu/ca lấy từ
--    tài nguyên máy – est.Resource.FuelPerShift, giá nhiên liệu lấy trong cùng bộ giá), thợ điều khiển (est.ResourcePriceBuildUpCrew × đơn giá nhân
--    công trong cùng bộ giá). LABOR: mức lương đầu vào (đ/tháng), hệ số cấp bậc, phụ cấp (% và / hoặc đ/tháng), số ngày công/tháng.
--    Các thành phần đã tính (khấu hao, sửa chữa, nhiên liệu, thợ, khác) và đơn giá được lưu để giải thích được.
--  * Mọi tỷ lệ / hệ số / mức lương do doanh nghiệp nhập – hệ thống không ghi giá trị nào.
-- Rollback: database/rollback/V115__resource_price_buildup.down.sql (từ chối khi đã có bảng tính giá).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'est.ResourcePriceBuildUp', N'U') IS NULL
CREATE TABLE est.ResourcePriceBuildUp (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_est_ResourcePriceBuildUp PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_est_ResourcePriceBuildUp_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    PriceSetId bigint NOT NULL CONSTRAINT FK_est_ResourcePriceBuildUp_PriceSetId FOREIGN KEY REFERENCES est.PriceSet (Id),
    ResourceId bigint NOT NULL CONSTRAINT FK_est_ResourcePriceBuildUp_ResourceId FOREIGN KEY REFERENCES est.Resource (Id),
    Kind nvarchar(10) NOT NULL,
    -- MACHINE inputs
    OriginalPrice decimal(19,4) NULL,
    SalvageValue decimal(19,4) NULL,
    DepreciationPct decimal(9,4) NULL,
    RepairPct decimal(9,4) NULL,
    OtherPct decimal(9,4) NULL,
    ShiftsPerYear decimal(9,2) NULL,
    FuelAuxCoef decimal(9,4) NULL,
    -- LABOR inputs
    BaseWage decimal(19,4) NULL,
    GradeCoef decimal(9,4) NULL,
    AllowancePct decimal(9,4) NULL,
    AllowanceAmount decimal(19,4) NULL,
    WorkingDays decimal(9,2) NULL,
    -- computed (server) parts and price
    DepreciationCost decimal(19,4) NULL,
    RepairCost decimal(19,4) NULL,
    FuelCost decimal(19,4) NULL,
    OperatorCost decimal(19,4) NULL,
    OtherCost decimal(19,4) NULL,
    UnitPrice decimal(19,4) NOT NULL,
    LegalDocumentId bigint NULL CONSTRAINT FK_est_ResourcePriceBuildUp_LegalDocumentId FOREIGN KEY REFERENCES est.LegalDocument (Id),
    Note nvarchar(500) NULL,
    ComputedAt datetime2(3) NOT NULL CONSTRAINT DF_est_ResourcePriceBuildUp_ComputedAt DEFAULT (sysutcdatetime()),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_est_ResourcePriceBuildUp_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_est_ResourcePriceBuildUp_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_est_ResourcePriceBuildUp_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_est_ResourcePriceBuildUp_Kind CHECK (Kind IN (N'MACHINE', N'LABOR')),
    CONSTRAINT CK_est_ResourcePriceBuildUp_Machine CHECK (Kind <> N'MACHINE' OR (OriginalPrice >= 0 AND DepreciationPct >= 0 AND RepairPct >= 0
        AND OtherPct >= 0 AND ShiftsPerYear > 0 AND (SalvageValue IS NULL OR (SalvageValue >= 0 AND SalvageValue <= OriginalPrice))
        AND (FuelAuxCoef IS NULL OR FuelAuxCoef > 0) AND BaseWage IS NULL AND GradeCoef IS NULL AND AllowancePct IS NULL AND AllowanceAmount IS NULL
        AND WorkingDays IS NULL)),
    CONSTRAINT CK_est_ResourcePriceBuildUp_Labor CHECK (Kind <> N'LABOR' OR (BaseWage >= 0 AND GradeCoef > 0 AND WorkingDays > 0
        AND (AllowancePct IS NULL OR AllowancePct >= 0) AND (AllowanceAmount IS NULL OR AllowanceAmount >= 0) AND OriginalPrice IS NULL
        AND SalvageValue IS NULL AND DepreciationPct IS NULL AND RepairPct IS NULL AND OtherPct IS NULL AND ShiftsPerYear IS NULL AND FuelAuxCoef IS NULL)),
    CONSTRAINT CK_est_ResourcePriceBuildUp_Price CHECK (UnitPrice >= 0)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_est_ResourcePriceBuildUp_Resource' AND object_id = OBJECT_ID(N'est.ResourcePriceBuildUp'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_est_ResourcePriceBuildUp_Resource ON est.ResourcePriceBuildUp (PriceSetId, ResourceId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_ResourcePriceBuildUp_ResourceId' AND object_id = OBJECT_ID(N'est.ResourcePriceBuildUp'))
    CREATE NONCLUSTERED INDEX IX_est_ResourcePriceBuildUp_ResourceId ON est.ResourcePriceBuildUp (ResourceId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_ResourcePriceBuildUp_LegalDocumentId' AND object_id = OBJECT_ID(N'est.ResourcePriceBuildUp'))
    CREATE NONCLUSTERED INDEX IX_est_ResourcePriceBuildUp_LegalDocumentId ON est.ResourcePriceBuildUp (LegalDocumentId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_ResourcePriceBuildUp_TenantId' AND object_id = OBJECT_ID(N'est.ResourcePriceBuildUp'))
    CREATE NONCLUSTERED INDEX IX_est_ResourcePriceBuildUp_TenantId ON est.ResourcePriceBuildUp (TenantId);
GO

IF OBJECT_ID(N'est.ResourcePriceBuildUpCrew', N'U') IS NULL
CREATE TABLE est.ResourcePriceBuildUpCrew (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_est_ResourcePriceBuildUpCrew PRIMARY KEY CLUSTERED,
    BuildUpId bigint NOT NULL CONSTRAINT FK_est_ResourcePriceBuildUpCrew_BuildUpId FOREIGN KEY REFERENCES est.ResourcePriceBuildUp (Id),
    LaborResourceId bigint NOT NULL CONSTRAINT FK_est_ResourcePriceBuildUpCrew_LaborResourceId FOREIGN KEY REFERENCES est.Resource (Id),
    Quantity decimal(9,4) NOT NULL,
    SortOrder int NOT NULL,
    CONSTRAINT CK_est_ResourcePriceBuildUpCrew_Quantity CHECK (Quantity > 0)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_est_ResourcePriceBuildUpCrew_Labor' AND object_id = OBJECT_ID(N'est.ResourcePriceBuildUpCrew'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_est_ResourcePriceBuildUpCrew_Labor ON est.ResourcePriceBuildUpCrew (BuildUpId, LaborResourceId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_ResourcePriceBuildUpCrew_LaborResourceId' AND object_id = OBJECT_ID(N'est.ResourcePriceBuildUpCrew'))
    CREATE NONCLUSTERED INDEX IX_est_ResourcePriceBuildUpCrew_LaborResourceId ON est.ResourcePriceBuildUpCrew (LaborResourceId);
GO

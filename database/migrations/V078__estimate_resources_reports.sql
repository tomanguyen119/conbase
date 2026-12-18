-- V078 Construction estimation – phase 5: resource summary, report set, Excel / PDF export (docs/19-construction-estimation.md §5.8, §5.10, §15).
--   An estimate is a snapshot: when it is created its direct cost and resources are written with it, and every report and export reads only that snapshot
--   (never the BOQ as it is today, never a recalculation).
--   est.EstimateLine (exists since V002, empty until now): the direct cost of the estimate, one line per BOQ line and cost element – a line priced by
--     analysis gets one line per element (vật liệu / nhân công / máy), a hand-priced line one line. The sum of the lines of a BOQ line is its amount to the
--     last digit (the rounding of the elements is absorbed by the largest element). New snapshot columns: ItemNo, UomText, SortOrder, the top-level
--     section of the line (SectionItemId / SectionNo / SectionName) and the price source. The V064 budget "from estimate" and the cost intelligence /
--     tender readers already read this table.
--   est.EstimateResource (snapshot – BoqItemId, ResourceId, MaterialId, UomId are references without foreign keys): the resources of the estimate (components of the analysed lines × line quantity): resource code / name / type / unit, consumption,
--     quantity, unit price, amount (at the component price, before the element coefficient), the material it is linked to, and the fuel an equipment uses
--     per shift (snapshot from the resource). Grouped by type it is the bảng tổng hợp vật liệu / nhân công / máy / nhiên liệu / vật tư phụ.
--   est.Estimate.SnapshotHash: SHA-256 of the snapshot (direct cost lines, resources, cost summary lines) – printed on every export and checked before it.
--   est.EstimateExport: every file exported (format, report, file name, SHA-256 of the file, snapshot hash, size, who, when).
--   Report Studio: rpt.vw_EstimateResource, rpt.vw_EstimateCost (registered in rpt.DataSource with est.boq.view, project scope, PROJECT relationship).
-- No existing row is changed: estimates made before V078 have no snapshot (SnapshotHash NULL) – their reports say so, and the budget keeps reading their
-- BOQ lines as before.
-- Rollback: database/rollback/V078__estimate_resources_reports.down.sql (refused while snapshots or exports exist).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- est.EstimateLine: snapshot columns
IF COL_LENGTH(N'est.EstimateLine', N'ItemNo') IS NULL
    ALTER TABLE est.EstimateLine ADD ItemNo nvarchar(50) NULL;
IF COL_LENGTH(N'est.EstimateLine', N'UomText') IS NULL
    ALTER TABLE est.EstimateLine ADD UomText nvarchar(50) NULL;
IF COL_LENGTH(N'est.EstimateLine', N'SortOrder') IS NULL
    ALTER TABLE est.EstimateLine ADD SortOrder int NULL;
IF COL_LENGTH(N'est.EstimateLine', N'SectionItemId') IS NULL
    ALTER TABLE est.EstimateLine ADD SectionItemId bigint NULL;
IF COL_LENGTH(N'est.EstimateLine', N'SectionNo') IS NULL
    ALTER TABLE est.EstimateLine ADD SectionNo nvarchar(50) NULL;
IF COL_LENGTH(N'est.EstimateLine', N'SectionName') IS NULL
    ALTER TABLE est.EstimateLine ADD SectionName nvarchar(1000) NULL;
IF COL_LENGTH(N'est.EstimateLine', N'PriceSource') IS NULL
    ALTER TABLE est.EstimateLine ADD PriceSource nvarchar(10) NULL;
GO
IF OBJECT_ID(N'est.CK_est_EstimateLine_PriceSource', N'C') IS NULL
    ALTER TABLE est.EstimateLine ADD CONSTRAINT CK_est_EstimateLine_PriceSource CHECK (PriceSource IS NULL OR PriceSource IN (N'MANUAL', N'ANALYSIS'));
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_EstimateLine_Estimate' AND object_id = OBJECT_ID(N'est.EstimateLine'))
    CREATE NONCLUSTERED INDEX IX_est_EstimateLine_Estimate ON est.EstimateLine (EstimateId, SortOrder, Id);
GO

-- A snapshot line keeps the id of the BOQ line it was taken from as a reference only (as est.BoqItem.NormId in V077): the BOQ stays editable after an
-- estimate (the estimate then becomes stale, R1) and the estimate keeps its numbers. The V002 foreign key would forbid deleting such a BOQ line.
IF OBJECT_ID(N'est.FK_est_EstimateLine_BoqItemId', N'F') IS NOT NULL
    ALTER TABLE est.EstimateLine DROP CONSTRAINT FK_est_EstimateLine_BoqItemId;
GO

-- est.Estimate: snapshot fingerprint
IF COL_LENGTH(N'est.Estimate', N'SnapshotHash') IS NULL
    ALTER TABLE est.Estimate ADD SnapshotHash char(64) NULL;
GO

IF OBJECT_ID(N'est.EstimateResource', N'U') IS NULL
CREATE TABLE est.EstimateResource (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_est_EstimateResource PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_est_EstimateResource_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    EstimateId bigint NOT NULL CONSTRAINT FK_est_EstimateResource_EstimateId FOREIGN KEY REFERENCES est.Estimate (Id),
    BoqItemId bigint NOT NULL,
    ItemNo nvarchar(50) NOT NULL,
    ItemDescription nvarchar(1000) NOT NULL,
    SectionItemId bigint NULL,
    SectionNo nvarchar(50) NULL,
    SectionName nvarchar(1000) NULL,
    ResourceId bigint NOT NULL,
    ComponentType nvarchar(20) NOT NULL,
    ResourceType nvarchar(20) NOT NULL,
    ResourceCode nvarchar(50) NOT NULL,
    ResourceName nvarchar(500) NOT NULL,
    UomText nvarchar(50) NOT NULL,
    UomId bigint NULL,
    MaterialId bigint NULL,
    ItemQuantity decimal(19,6) NOT NULL,
    Consumption decimal(19,6) NOT NULL,
    Quantity decimal(28,6) NOT NULL,
    UnitPrice decimal(19,4) NOT NULL,
    Amount decimal(19,4) NOT NULL,
    Coefficient decimal(9,4) NOT NULL,
    PriceMode nvarchar(10) NOT NULL,
    PriceSetCode nvarchar(50) NULL,
    FuelResourceId bigint NULL,
    FuelCode nvarchar(50) NULL,
    FuelName nvarchar(500) NULL,
    FuelUomText nvarchar(50) NULL,
    FuelPerShift decimal(19,6) NULL,
    SortOrder int NOT NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_est_EstimateResource_CreatedAt DEFAULT (sysutcdatetime()),
    CONSTRAINT CK_est_EstimateResource_Component CHECK (ComponentType IN (N'MATERIAL', N'LABOR', N'EQUIPMENT')),
    CONSTRAINT CK_est_EstimateResource_Type CHECK (ResourceType IN (N'MATERIAL', N'LABOR', N'EQUIPMENT', N'FUEL', N'SUPPLY', N'OTHER')),
    CONSTRAINT CK_est_EstimateResource_Values CHECK (ItemQuantity >= 0 AND Consumption >= 0 AND Quantity >= 0 AND UnitPrice >= 0 AND Amount >= 0
        AND Coefficient >= 0 AND (FuelPerShift IS NULL OR FuelPerShift >= 0)),
    CONSTRAINT CK_est_EstimateResource_Mode CHECK (PriceMode IN (N'PRICESET', N'MANUAL'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_EstimateResource_Estimate' AND object_id = OBJECT_ID(N'est.EstimateResource'))
    CREATE NONCLUSTERED INDEX IX_est_EstimateResource_Estimate ON est.EstimateResource (EstimateId, ResourceType, ResourceCode);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_EstimateResource_TenantId' AND object_id = OBJECT_ID(N'est.EstimateResource'))
    CREATE NONCLUSTERED INDEX IX_est_EstimateResource_TenantId ON est.EstimateResource (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_EstimateResource_BoqItemId' AND object_id = OBJECT_ID(N'est.EstimateResource'))
    CREATE NONCLUSTERED INDEX IX_est_EstimateResource_BoqItemId ON est.EstimateResource (BoqItemId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_EstimateResource_ResourceId' AND object_id = OBJECT_ID(N'est.EstimateResource'))
    CREATE NONCLUSTERED INDEX IX_est_EstimateResource_ResourceId ON est.EstimateResource (ResourceId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_EstimateResource_MaterialId' AND object_id = OBJECT_ID(N'est.EstimateResource'))
    CREATE NONCLUSTERED INDEX IX_est_EstimateResource_MaterialId ON est.EstimateResource (MaterialId) WHERE MaterialId IS NOT NULL;
GO

IF OBJECT_ID(N'est.EstimateExport', N'U') IS NULL
CREATE TABLE est.EstimateExport (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_est_EstimateExport PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_est_EstimateExport_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    EstimateId bigint NOT NULL CONSTRAINT FK_est_EstimateExport_EstimateId FOREIGN KEY REFERENCES est.Estimate (Id),
    Format nvarchar(10) NOT NULL,
    ReportCode nvarchar(30) NOT NULL,
    FileName nvarchar(255) NOT NULL,
    FileSha256 char(64) NOT NULL,
    SnapshotHash char(64) NOT NULL,
    ByteSize int NOT NULL,
    EstimateStatus nvarchar(30) NOT NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_est_EstimateExport_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_est_EstimateExport_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    CONSTRAINT CK_est_EstimateExport_Format CHECK (Format IN (N'XLSX', N'PDF')),
    CONSTRAINT CK_est_EstimateExport_Report CHECK (ReportCode IN (N'FULL', N'SUMMARY', N'DETAIL', N'RESOURCES')),
    CONSTRAINT CK_est_EstimateExport_Size CHECK (ByteSize > 0)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_EstimateExport_Estimate' AND object_id = OBJECT_ID(N'est.EstimateExport'))
    CREATE NONCLUSTERED INDEX IX_est_EstimateExport_Estimate ON est.EstimateExport (EstimateId, Id DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_est_EstimateExport_TenantId' AND object_id = OBJECT_ID(N'est.EstimateExport'))
    CREATE NONCLUSTERED INDEX IX_est_EstimateExport_TenantId ON est.EstimateExport (TenantId);
GO

-- ------------------------------------------------------------------ Report Studio (pattern V019 / V067)
-- Resources of the estimates that have a snapshot (one row = one resource of one BOQ line of one estimate).
CREATE OR ALTER VIEW rpt.vw_EstimateResource AS
SELECT e.TenantId, e.CompanyId, e.ProjectId, p.ProjectCode, p.ProjectName, e.EstimateNo, e.EstimateType, e.Status AS EstimateStatus, e.VersionNo,
       b.BoqNo, CAST(e.CreatedAt AS date) AS EstimateDate, r.SectionName, r.ItemNo, r.ItemDescription, r.ResourceType, r.ResourceCode, r.ResourceName,
       r.UomText, r.Consumption, r.Quantity, r.UnitPrice, r.Amount
FROM est.EstimateResource r
JOIN est.Estimate e ON e.Id = r.EstimateId
JOIN est.Boq b ON b.Id = e.BoqId
LEFT JOIN prj.Project p ON p.Id = e.ProjectId
WHERE e.IsDeleted = 0;
GO
-- Cost summary lines of the estimates (one row = one line of the cost summary of one estimate).
CREATE OR ALTER VIEW rpt.vw_EstimateCost AS
SELECT e.TenantId, e.CompanyId, e.ProjectId, p.ProjectCode, p.ProjectName, e.EstimateNo, e.EstimateType, e.Status AS EstimateStatus, e.VersionNo,
       b.BoqNo, CAST(e.CreatedAt AS date) AS EstimateDate, t.TemplateName, l.SortOrder AS LineOrder, l.LineCode, l.LineName, l.RatePct, l.Amount,
       CAST(CASE WHEN l.SortOrder = (SELECT MAX(x.SortOrder) FROM est.EstimateCostLine x WHERE x.EstimateId = e.Id) THEN 1 ELSE 0 END AS bit) AS IsTotal
FROM est.EstimateCostLine l
JOIN est.Estimate e ON e.Id = l.EstimateId
JOIN est.Boq b ON b.Id = e.BoqId
LEFT JOIN est.CalcTemplate t ON t.Id = e.CalcTemplateId
LEFT JOIN prj.Project p ON p.Id = e.ProjectId
WHERE e.IsDeleted = 0;
GO
DECLARE @sql nvarchar(max) = N'';
SELECT @sql += N'GRANT SELECT ON ' + QUOTENAME(SCHEMA_NAME(v.schema_id)) + N'.' + QUOTENAME(v.name) + N' TO conbase_report_reader;' + CHAR(10)
FROM sys.views v WHERE SCHEMA_NAME(v.schema_id) = N'rpt' AND v.name IN (N'vw_EstimateResource', N'vw_EstimateCost');
IF DATABASE_PRINCIPAL_ID(N'conbase_report_reader') IS NOT NULL EXEC sys.sp_executesql @sql;
GO

MERGE rpt.DataSource AS t
USING (VALUES
    (N'ESTIMATE_RESOURCE', N'Tài nguyên của dự toán (vật liệu, nhân công, máy)', N'rpt.vw_EstimateResource', N'est', N'est.boq.view', 50000),
    (N'ESTIMATE_COST',     N'Tổng hợp kinh phí dự toán',                       N'rpt.vw_EstimateCost',     N'est', N'est.boq.view', 20000)
) AS s(SourceCode, DisplayName, ViewName, ModuleCode, RequiredPermission, MaxRows)
ON t.SourceCode = s.SourceCode
WHEN MATCHED THEN UPDATE SET DisplayName = s.DisplayName, ViewName = s.ViewName, ModuleCode = s.ModuleCode, RequiredPermission = s.RequiredPermission,
    TenantColumn = N'TenantId', CompanyColumn = N'CompanyId', ProjectColumn = N'ProjectId', MaxRows = s.MaxRows, IsActive = 1
WHEN NOT MATCHED THEN INSERT (SourceCode, DisplayName, ViewName, ModuleCode, RequiredPermission, TenantColumn, CompanyColumn, ProjectColumn, MaxRows, IsActive)
    VALUES (s.SourceCode, s.DisplayName, s.ViewName, s.ModuleCode, s.RequiredPermission, N'TenantId', N'CompanyId', N'ProjectId', s.MaxRows, 1);
GO

DECLARE @f TABLE (SourceCode nvarchar(50), FieldCode nvarchar(50), ColumnName nvarchar(128), DisplayName nvarchar(255), DataType nvarchar(30),
                  Aggs nvarchar(100), Filterable bit, Groupable bit, SortOrder int);
INSERT @f VALUES
 (N'ESTIMATE_RESOURCE', N'projectCode', N'ProjectCode', N'Mã dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 1),
 (N'ESTIMATE_RESOURCE', N'projectName', N'ProjectName', N'Tên dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 2),
 (N'ESTIMATE_RESOURCE', N'estimateNo', N'EstimateNo', N'Số dự toán', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 3),
 (N'ESTIMATE_RESOURCE', N'estimateType', N'EstimateType', N'Loại dự toán', N'STRING', N'COUNT', 1, 1, 4),
 (N'ESTIMATE_RESOURCE', N'estimateStatus', N'EstimateStatus', N'Trạng thái dự toán', N'STRING', N'COUNT', 1, 1, 5),
 (N'ESTIMATE_RESOURCE', N'versionNo', N'VersionNo', N'Phiên bản', N'NUMBER', N'MIN,MAX', 1, 1, 6),
 (N'ESTIMATE_RESOURCE', N'boqNo', N'BoqNo', N'Số BOQ', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 7),
 (N'ESTIMATE_RESOURCE', N'estimateDate', N'EstimateDate', N'Ngày lập dự toán', N'DATE', N'MIN,MAX,COUNT', 1, 1, 8),
 (N'ESTIMATE_RESOURCE', N'sectionName', N'SectionName', N'Hạng mục', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 9),
 (N'ESTIMATE_RESOURCE', N'itemNo', N'ItemNo', N'STT dòng', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 10),
 (N'ESTIMATE_RESOURCE', N'itemDescription', N'ItemDescription', N'Công tác', N'STRING', N'COUNT', 1, 1, 11),
 (N'ESTIMATE_RESOURCE', N'resourceType', N'ResourceType', N'Loại tài nguyên', N'STRING', N'COUNT', 1, 1, 12),
 (N'ESTIMATE_RESOURCE', N'resourceCode', N'ResourceCode', N'Mã tài nguyên', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 13),
 (N'ESTIMATE_RESOURCE', N'resourceName', N'ResourceName', N'Tên tài nguyên', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 14),
 (N'ESTIMATE_RESOURCE', N'uomText', N'UomText', N'Đơn vị', N'STRING', N'COUNT', 1, 1, 15),
 (N'ESTIMATE_RESOURCE', N'consumption', N'Consumption', N'Hao phí / đơn vị công tác', N'NUMBER', N'MIN,MAX,AVG', 1, 0, 16),
 (N'ESTIMATE_RESOURCE', N'quantity', N'Quantity', N'Khối lượng tài nguyên', N'NUMBER', N'SUM,MIN,MAX', 1, 0, 17),
 (N'ESTIMATE_RESOURCE', N'unitPrice', N'UnitPrice', N'Đơn giá', N'MONEY', N'MIN,MAX,AVG', 1, 0, 18),
 (N'ESTIMATE_RESOURCE', N'amount', N'Amount', N'Thành tiền', N'MONEY', N'SUM,AVG,MIN,MAX,COUNT', 1, 0, 19),
 (N'ESTIMATE_COST', N'projectCode', N'ProjectCode', N'Mã dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 1),
 (N'ESTIMATE_COST', N'projectName', N'ProjectName', N'Tên dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 2),
 (N'ESTIMATE_COST', N'estimateNo', N'EstimateNo', N'Số dự toán', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 3),
 (N'ESTIMATE_COST', N'estimateType', N'EstimateType', N'Loại dự toán', N'STRING', N'COUNT', 1, 1, 4),
 (N'ESTIMATE_COST', N'estimateStatus', N'EstimateStatus', N'Trạng thái dự toán', N'STRING', N'COUNT', 1, 1, 5),
 (N'ESTIMATE_COST', N'versionNo', N'VersionNo', N'Phiên bản', N'NUMBER', N'MIN,MAX', 1, 1, 6),
 (N'ESTIMATE_COST', N'boqNo', N'BoqNo', N'Số BOQ', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 7),
 (N'ESTIMATE_COST', N'estimateDate', N'EstimateDate', N'Ngày lập dự toán', N'DATE', N'MIN,MAX,COUNT', 1, 1, 8),
 (N'ESTIMATE_COST', N'templateName', N'TemplateName', N'Mẫu tổng hợp kinh phí', N'STRING', N'COUNT', 1, 1, 9),
 (N'ESTIMATE_COST', N'lineOrder', N'LineOrder', N'Thứ tự khoản mục', N'NUMBER', N'MIN,MAX', 1, 1, 10),
 (N'ESTIMATE_COST', N'lineCode', N'LineCode', N'Ký hiệu khoản mục', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 11),
 (N'ESTIMATE_COST', N'lineName', N'LineName', N'Khoản mục chi phí', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 12),
 (N'ESTIMATE_COST', N'ratePct', N'RatePct', N'Tỷ lệ (%)', N'NUMBER', N'MIN,MAX,AVG', 1, 0, 13),
 (N'ESTIMATE_COST', N'amount', N'Amount', N'Giá trị', N'MONEY', N'SUM,AVG,MIN,MAX,COUNT', 1, 0, 14),
 (N'ESTIMATE_COST', N'isTotal', N'IsTotal', N'Dòng tổng cộng', N'BOOL', N'', 1, 1, 15);
MERGE rpt.DataSourceField AS t
USING (SELECT d.Id AS DataSourceId, f.* FROM @f f JOIN rpt.DataSource d ON d.SourceCode = f.SourceCode) AS s
ON t.DataSourceId = s.DataSourceId AND t.FieldCode = s.FieldCode
WHEN MATCHED THEN UPDATE SET ColumnName = s.ColumnName, DisplayName = s.DisplayName, DataType = s.DataType, IsFilterable = s.Filterable,
    IsGroupable = s.Groupable, AllowedAggregates = s.Aggs, SortOrder = s.SortOrder
WHEN NOT MATCHED THEN INSERT (DataSourceId, FieldCode, ColumnName, DisplayName, DataType, IsFilterable, IsGroupable, AllowedAggregates, SortOrder)
    VALUES (s.DataSourceId, s.FieldCode, s.ColumnName, s.DisplayName, s.DataType, s.Filterable, s.Groupable, s.Aggs, s.SortOrder);
GO

UPDATE d SET Description = s.Description, EntityName = s.EntityName, Grain = s.Grain
FROM rpt.DataSource d JOIN (VALUES
    (N'ESTIMATE_RESOURCE', N'EstimateResource', N'Một dòng = một tài nguyên của một dòng công tác trong một dự toán',
     N'Tài nguyên của dự toán theo ảnh chụp lúc lập (hao phí × khối lượng công tác): vật liệu, nhân công, máy thi công, nhiên liệu, vật tư phụ; khối lượng, đơn giá và thành tiền theo giá tài nguyên (chưa nhân hệ số điều chỉnh). Chỉ có ở dự toán lập từ V078.'),
    (N'ESTIMATE_COST', N'EstimateCostLine', N'Một dòng = một khoản mục của bảng tổng hợp kinh phí của một dự toán',
     N'Bảng tổng hợp kinh phí của dự toán như đã tính lúc lập: khoản mục, tỷ lệ, giá trị theo mẫu tổng hợp đã dùng. Dòng cuối của mỗi dự toán là tổng cộng.')
) AS s(SourceCode, EntityName, Grain, Description) ON s.SourceCode = d.SourceCode;
GO
UPDATE f SET FieldRole = CASE
    WHEN f.DataType IN (N'NUMBER', N'MONEY') AND f.IsGroupable = 0 THEN N'MEASURE'
    WHEN f.IsGroupable = 1 AND f.DataType IN (N'STRING', N'DATE', N'DATETIME', N'BOOL') THEN N'DIMENSION'
    ELSE N'ATTRIBUTE' END
FROM rpt.DataSourceField f JOIN rpt.DataSource d ON d.Id = f.DataSourceId
WHERE d.SourceCode IN (N'ESTIMATE_RESOURCE', N'ESTIMATE_COST');
GO
INSERT rpt.DataSourceJoin (LeftSourceId, RightSourceId, LeftFieldId, RightFieldId, JoinType, Cardinality, Description, IsActive)
SELECT l.Id, r.Id, lf.Id, rf.Id, N'LEFT', N'MANY_TO_ONE', l.DisplayName + N' thuộc một dự án (theo mã dự án)', 1
FROM rpt.DataSource l
JOIN rpt.DataSourceField lf ON lf.DataSourceId = l.Id AND lf.FieldCode = N'projectCode'
JOIN rpt.DataSource r ON r.SourceCode = N'PROJECT'
JOIN rpt.DataSourceField rf ON rf.DataSourceId = r.Id AND rf.FieldCode = N'projectCode'
WHERE l.SourceCode IN (N'ESTIMATE_RESOURCE', N'ESTIMATE_COST')
  AND NOT EXISTS (SELECT 1 FROM rpt.DataSourceJoin j WHERE j.LeftSourceId = l.Id AND j.RightSourceId = r.Id);
GO
DECLARE @b TABLE (Dim nvarchar(50), Src nvarchar(50), KeyField nvarchar(50), LabelField nvarchar(50), Note nvarchar(255));
INSERT @b VALUES
 (N'PROJECT', N'ESTIMATE_RESOURCE', N'projectCode', N'projectName', NULL),
 (N'PROJECT', N'ESTIMATE_COST', N'projectCode', N'projectName', NULL),
 (N'TIME', N'ESTIMATE_RESOURCE', N'estimateDate', NULL, N'Ngày lập dự toán'),
 (N'TIME', N'ESTIMATE_COST', N'estimateDate', NULL, N'Ngày lập dự toán');
MERGE rpt.DimensionBinding AS t
USING (
    SELECT d.Id AS DimensionId, s.Id AS DataSourceId, kf.Id AS KeyFieldId, lf.Id AS LabelFieldId, b.Note
    FROM @b b
    JOIN rpt.Dimension d ON d.TenantId IS NULL AND d.DimensionCode = b.Dim
    JOIN rpt.DataSource s ON s.SourceCode = b.Src
    JOIN rpt.DataSourceField kf ON kf.DataSourceId = s.Id AND kf.FieldCode = b.KeyField
    LEFT JOIN rpt.DataSourceField lf ON lf.DataSourceId = s.Id AND lf.FieldCode = b.LabelField
) AS s ON t.DimensionId = s.DimensionId AND t.DataSourceId = s.DataSourceId
WHEN MATCHED THEN UPDATE SET KeyFieldId = s.KeyFieldId, LabelFieldId = s.LabelFieldId, Note = s.Note
WHEN NOT MATCHED THEN INSERT (DimensionId, DataSourceId, KeyFieldId, LabelFieldId, Note) VALUES (s.DimensionId, s.DataSourceId, s.KeyFieldId, s.LabelFieldId, s.Note);
GO

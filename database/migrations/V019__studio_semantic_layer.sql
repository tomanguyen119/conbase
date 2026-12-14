-- Report Studio Phase 1: semantic data layer on top of the phase-6 catalogue (no parallel BI_* tables).
-- 1) Catalogue metadata: source description / business entity / grain; field description, role, default sensitivity; relationship cardinality.
-- 2) New reporting views (approved budget lines, PO lines, WBS items, field issues, tender packages) – same rules as phase 6: TenantId /
--    CompanyId / ProjectId exposed, soft-deleted rows excluded, SELECT granted only to conbase_report_reader.
-- 3) rpt.Dimension + rpt.DimensionBinding: conformed dimensions and the field that carries them in each source.
-- 4) rpt.Measure + rpt.MeasureVersion: the KPI / formula registry. BASE = one aggregate of one field (+ fixed filters); FORMULA = expression over
--    other measures, evaluated after aggregation by the application (never as SQL). System rows have TenantId NULL and are read-only.
-- 5) rpt.FieldPolicy (per-tenant sensitivity override) and rpt.QueryLog (every semantic execution).
-- 6) Approved relationships: every source with a project code → PROJECT (many-to-one).

-- ---------------------------------------------------------------- 1) catalogue metadata
IF COL_LENGTH(N'rpt.DataSource', N'Description') IS NULL
    ALTER TABLE rpt.DataSource ADD Description nvarchar(1000) NULL, EntityName nvarchar(100) NULL, Grain nvarchar(255) NULL;
GO
IF COL_LENGTH(N'rpt.DataSourceField', N'Description') IS NULL
    ALTER TABLE rpt.DataSourceField ADD Description nvarchar(500) NULL,
        FieldRole nvarchar(20) NOT NULL CONSTRAINT DF_rpt_DataSourceField_FieldRole DEFAULT (N'ATTRIBUTE'),
        IsSensitive bit NOT NULL CONSTRAINT DF_rpt_DataSourceField_IsSensitive DEFAULT (0);
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_rpt_DataSourceField_FieldRole')
    ALTER TABLE rpt.DataSourceField ADD CONSTRAINT CK_rpt_DataSourceField_FieldRole CHECK (FieldRole IN (N'DIMENSION', N'MEASURE', N'ATTRIBUTE'));
GO
IF COL_LENGTH(N'rpt.DataSourceJoin', N'Cardinality') IS NULL
    ALTER TABLE rpt.DataSourceJoin ADD Cardinality nvarchar(20) NOT NULL CONSTRAINT DF_rpt_DataSourceJoin_Cardinality DEFAULT (N'MANY_TO_ONE'),
        Description nvarchar(500) NULL,
        IsActive bit NOT NULL CONSTRAINT DF_rpt_DataSourceJoin_IsActive DEFAULT (1);
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_rpt_DataSourceJoin_Cardinality')
    ALTER TABLE rpt.DataSourceJoin ADD CONSTRAINT CK_rpt_DataSourceJoin_Cardinality CHECK (Cardinality IN (N'MANY_TO_ONE', N'ONE_TO_ONE', N'ONE_TO_MANY'));
GO

-- ---------------------------------------------------------------- 2) new reporting views
CREATE OR ALTER VIEW rpt.vw_ProjectBudget AS
SELECT b.TenantId, b.CompanyId, b.ProjectId, p.ProjectCode, p.ProjectName, b.BudgetNo, b.VersionNo, b.BudgetType,
       cc.CostCode, cc.CostName, w.WbsCode, w.WbsName, bl.Description, bl.Amount, CAST(b.ApprovedAt AS date) AS ApprovedDate
FROM fin.Budget b
JOIN fin.BudgetLine bl ON bl.BudgetId = b.Id
JOIN prj.Project p ON p.Id = b.ProjectId
LEFT JOIN est.CostCode cc ON cc.Id = bl.CostCodeId
LEFT JOIN prj.WbsItem w ON w.Id = bl.WbsItemId
WHERE b.IsDeleted = 0 AND b.IsCurrent = 1 AND b.Status = N'APPROVED' AND p.IsDeleted = 0;
GO
CREATE OR ALTER VIEW rpt.vw_PurchaseOrderLine AS
SELECT o.TenantId, o.CompanyId, o.ProjectId, p.ProjectCode, p.ProjectName, o.PoNo, s.PartnerName AS SupplierName, o.OrderDate, o.Status,
       m.MaterialCode, ISNULL(m.MaterialName, l.Description) AS MaterialName, cat.CategoryName, u.UomCode, cc.CostCode, cc.CostName,
       l.Quantity, l.UnitPrice, l.Amount, l.ReceivedQuantity
FROM pur.PurchaseOrderLine l
JOIN pur.PurchaseOrder o ON o.Id = l.PoId
JOIN core.Partner s ON s.Id = o.SupplierPartnerId
LEFT JOIN prj.Project p ON p.Id = o.ProjectId
LEFT JOIN mat.Material m ON m.Id = l.MaterialId
LEFT JOIN mat.Category cat ON cat.Id = m.CategoryId
LEFT JOIN mat.Uom u ON u.Id = l.UomId
LEFT JOIN est.CostCode cc ON cc.Id = l.CostCodeId
WHERE o.IsDeleted = 0;
GO
CREATE OR ALTER VIEW rpt.vw_WbsItem AS
SELECT w.TenantId, p.CompanyId, w.ProjectId, p.ProjectCode, p.ProjectName, w.WbsCode, w.WbsName, w.Level, w.PlannedStart, w.PlannedEnd,
       w.ActualStart, w.ActualEnd, w.Weight, w.ProgressPercent, w.IsMilestone,
       CAST(CASE WHEN EXISTS (SELECT 1 FROM prj.WbsItem c WHERE c.ParentId = w.Id) THEN 0 ELSE 1 END AS bit) AS IsLeaf,
       CAST(CASE WHEN w.PlannedEnd < CAST(SYSDATETIME() AS date) AND w.ProgressPercent < 100
                  AND NOT EXISTS (SELECT 1 FROM prj.WbsItem c WHERE c.ParentId = w.Id) THEN 1 ELSE 0 END AS bit) AS IsOverdue
FROM prj.WbsItem w
JOIN prj.Project p ON p.Id = w.ProjectId
WHERE p.IsDeleted = 0;
GO
CREATE OR ALTER VIEW rpt.vw_FieldIssue AS
SELECT i.TenantId, i.CompanyId, i.ProjectId, p.ProjectCode, p.ProjectName, i.IssueNo, i.IssueType, i.Severity, i.Status,
       CAST(i.ObservedAt AS date) AS ObservedDate, i.DueDate, CAST(i.ResolvedAt AS date) AS ResolvedDate,
       CAST(CASE WHEN i.Status IN (N'OPEN', N'IN_PROGRESS') THEN 1 ELSE 0 END AS bit) AS IsOpen,
       CAST(CASE WHEN i.Status IN (N'OPEN', N'IN_PROGRESS') AND i.DueDate < CAST(SYSDATETIME() AS date) THEN 1 ELSE 0 END AS bit) AS IsOverdue
FROM ops.FieldIssue i
JOIN prj.Project p ON p.Id = i.ProjectId
WHERE i.IsDeleted = 0;
GO
CREATE OR ALTER VIEW rpt.vw_TenderPackage AS
SELECT t.TenantId, t.CompanyId, t.ProjectId, p.ProjectCode, p.ProjectName, t.PackageCode, t.PackageName, inv.PartnerName AS InvestorName,
       t.ContractType, t.EstimatedValue, t.BidPrice, CAST(t.SubmissionDeadline AS date) AS SubmissionDate, t.ResultDate, t.Status
FROM tnd.TenderPackage t
LEFT JOIN core.Partner inv ON inv.Id = t.InvestorPartnerId
LEFT JOIN prj.Project p ON p.Id = t.ProjectId
WHERE t.IsDeleted = 0;
GO
DECLARE @sql nvarchar(max) = N'';
SELECT @sql += N'GRANT SELECT ON ' + QUOTENAME(SCHEMA_NAME(v.schema_id)) + N'.' + QUOTENAME(v.name) + N' TO conbase_report_reader;' + CHAR(10)
FROM sys.views v WHERE SCHEMA_NAME(v.schema_id) = N'rpt' AND v.name LIKE N'vw[_]%';
EXEC sys.sp_executesql @sql;
GO

MERGE rpt.DataSource AS t
USING (VALUES
    (N'PROJECT_BUDGET', N'Ngân sách được duyệt',  N'rpt.vw_ProjectBudget',    N'fin', N'fin.budget.view',    10000),
    (N'PO_LINE',        N'Dòng đơn mua hàng',     N'rpt.vw_PurchaseOrderLine', N'pur', N'pur.order.view',     10000),
    (N'WBS_ITEM',       N'Hạng mục WBS',          N'rpt.vw_WbsItem',          N'prj', N'prj.project.view',   10000),
    (N'FIELD_ISSUE',    N'Vấn đề hiện trường',    N'rpt.vw_FieldIssue',       N'ops', N'prj.project.view',     10000),
    (N'TENDER',         N'Gói thầu',              N'rpt.vw_TenderPackage',    N'tnd', N'tnd.package.view',   10000)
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
 (N'PROJECT_BUDGET', N'projectCode', N'ProjectCode', N'Mã dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 1),
 (N'PROJECT_BUDGET', N'projectName', N'ProjectName', N'Tên dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 2),
 (N'PROJECT_BUDGET', N'budgetNo', N'BudgetNo', N'Số ngân sách', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 3),
 (N'PROJECT_BUDGET', N'budgetType', N'BudgetType', N'Loại ngân sách', N'STRING', N'COUNT', 1, 1, 4),
 (N'PROJECT_BUDGET', N'costCode', N'CostCode', N'Mã chi phí', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 5),
 (N'PROJECT_BUDGET', N'costName', N'CostName', N'Tên mã chi phí', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 6),
 (N'PROJECT_BUDGET', N'wbsCode', N'WbsCode', N'Mã WBS', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 7),
 (N'PROJECT_BUDGET', N'wbsName', N'WbsName', N'Hạng mục WBS', N'STRING', N'COUNT', 1, 1, 8),
 (N'PROJECT_BUDGET', N'amount', N'Amount', N'Ngân sách', N'MONEY', N'SUM,AVG,MIN,MAX,COUNT', 1, 0, 9),
 (N'PROJECT_BUDGET', N'approvedDate', N'ApprovedDate', N'Ngày duyệt', N'DATE', N'MIN,MAX,COUNT', 1, 1, 10),
 (N'PO_LINE', N'projectCode', N'ProjectCode', N'Mã dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 1),
 (N'PO_LINE', N'projectName', N'ProjectName', N'Tên dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 2),
 (N'PO_LINE', N'poNo', N'PoNo', N'Số đơn hàng', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 3),
 (N'PO_LINE', N'supplierName', N'SupplierName', N'Nhà cung cấp', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 4),
 (N'PO_LINE', N'orderDate', N'OrderDate', N'Ngày đặt', N'DATE', N'MIN,MAX,COUNT', 1, 1, 5),
 (N'PO_LINE', N'status', N'Status', N'Trạng thái đơn', N'STRING', N'COUNT', 1, 1, 6),
 (N'PO_LINE', N'materialCode', N'MaterialCode', N'Mã vật tư', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 7),
 (N'PO_LINE', N'materialName', N'MaterialName', N'Vật tư', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 8),
 (N'PO_LINE', N'categoryName', N'CategoryName', N'Nhóm vật tư', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 9),
 (N'PO_LINE', N'uomCode', N'UomCode', N'Đơn vị tính', N'STRING', N'COUNT', 1, 1, 10),
 (N'PO_LINE', N'costCode', N'CostCode', N'Mã chi phí', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 11),
 (N'PO_LINE', N'costName', N'CostName', N'Tên mã chi phí', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 12),
 (N'PO_LINE', N'quantity', N'Quantity', N'Số lượng', N'NUMBER', N'SUM,AVG,MIN,MAX,COUNT', 1, 0, 13),
 (N'PO_LINE', N'unitPrice', N'UnitPrice', N'Đơn giá', N'MONEY', N'AVG,MIN,MAX,COUNT', 1, 0, 14),
 (N'PO_LINE', N'amount', N'Amount', N'Thành tiền (chưa VAT)', N'MONEY', N'SUM,AVG,MIN,MAX,COUNT', 1, 0, 15),
 (N'PO_LINE', N'receivedQuantity', N'ReceivedQuantity', N'Số lượng đã nhận', N'NUMBER', N'SUM,MIN,MAX', 1, 0, 16),
 (N'WBS_ITEM', N'projectCode', N'ProjectCode', N'Mã dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 1),
 (N'WBS_ITEM', N'projectName', N'ProjectName', N'Tên dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 2),
 (N'WBS_ITEM', N'wbsCode', N'WbsCode', N'Mã WBS', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 3),
 (N'WBS_ITEM', N'wbsName', N'WbsName', N'Hạng mục', N'STRING', N'COUNT', 1, 1, 4),
 (N'WBS_ITEM', N'level', N'Level', N'Cấp', N'NUMBER', N'MIN,MAX', 1, 1, 5),
 (N'WBS_ITEM', N'plannedStart', N'PlannedStart', N'Bắt đầu kế hoạch', N'DATE', N'MIN,MAX,COUNT', 1, 1, 6),
 (N'WBS_ITEM', N'plannedEnd', N'PlannedEnd', N'Kết thúc kế hoạch', N'DATE', N'MIN,MAX,COUNT', 1, 1, 7),
 (N'WBS_ITEM', N'progressPercent', N'ProgressPercent', N'Tiến độ đã xác nhận (%)', N'NUMBER', N'AVG,MIN,MAX', 1, 0, 8),
 (N'WBS_ITEM', N'isLeaf', N'IsLeaf', N'Hạng mục lá', N'BOOL', N'', 1, 1, 9),
 (N'WBS_ITEM', N'isOverdue', N'IsOverdue', N'Quá hạn kế hoạch', N'BOOL', N'', 1, 1, 10),
 (N'WBS_ITEM', N'isMilestone', N'IsMilestone', N'Mốc', N'BOOL', N'', 1, 1, 11),
 (N'FIELD_ISSUE', N'projectCode', N'ProjectCode', N'Mã dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 1),
 (N'FIELD_ISSUE', N'projectName', N'ProjectName', N'Tên dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 2),
 (N'FIELD_ISSUE', N'issueNo', N'IssueNo', N'Số vấn đề', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 3),
 (N'FIELD_ISSUE', N'issueType', N'IssueType', N'Loại vấn đề', N'STRING', N'COUNT', 1, 1, 4),
 (N'FIELD_ISSUE', N'severity', N'Severity', N'Mức độ', N'STRING', N'COUNT', 1, 1, 5),
 (N'FIELD_ISSUE', N'status', N'Status', N'Trạng thái', N'STRING', N'COUNT', 1, 1, 6),
 (N'FIELD_ISSUE', N'observedDate', N'ObservedDate', N'Ngày phát hiện', N'DATE', N'MIN,MAX,COUNT', 1, 1, 7),
 (N'FIELD_ISSUE', N'dueDate', N'DueDate', N'Hạn xử lý', N'DATE', N'MIN,MAX,COUNT', 1, 1, 8),
 (N'FIELD_ISSUE', N'isOpen', N'IsOpen', N'Đang mở', N'BOOL', N'', 1, 1, 9),
 (N'FIELD_ISSUE', N'isOverdue', N'IsOverdue', N'Quá hạn xử lý', N'BOOL', N'', 1, 1, 10),
 (N'TENDER', N'projectCode', N'ProjectCode', N'Mã dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 1),
 (N'TENDER', N'packageCode', N'PackageCode', N'Mã gói thầu', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 2),
 (N'TENDER', N'packageName', N'PackageName', N'Tên gói thầu', N'STRING', N'COUNT', 1, 1, 3),
 (N'TENDER', N'investorName', N'InvestorName', N'Chủ đầu tư', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 4),
 (N'TENDER', N'contractType', N'ContractType', N'Loại hợp đồng', N'STRING', N'COUNT', 1, 1, 5),
 (N'TENDER', N'estimatedValue', N'EstimatedValue', N'Giá gói thầu', N'MONEY', N'SUM,AVG,MIN,MAX,COUNT', 1, 0, 6),
 (N'TENDER', N'bidPrice', N'BidPrice', N'Giá dự thầu', N'MONEY', N'SUM,AVG,MIN,MAX,COUNT', 1, 0, 7),
 (N'TENDER', N'submissionDate', N'SubmissionDate', N'Hạn nộp thầu', N'DATE', N'MIN,MAX,COUNT', 1, 1, 8),
 (N'TENDER', N'status', N'Status', N'Trạng thái', N'STRING', N'COUNT', 1, 1, 9);
MERGE rpt.DataSourceField AS t
USING (SELECT d.Id AS DataSourceId, f.* FROM @f f JOIN rpt.DataSource d ON d.SourceCode = f.SourceCode) AS s
ON t.DataSourceId = s.DataSourceId AND t.FieldCode = s.FieldCode
WHEN MATCHED THEN UPDATE SET ColumnName = s.ColumnName, DisplayName = s.DisplayName, DataType = s.DataType, IsFilterable = s.Filterable,
    IsGroupable = s.Groupable, AllowedAggregates = s.Aggs, SortOrder = s.SortOrder
WHEN NOT MATCHED THEN INSERT (DataSourceId, FieldCode, ColumnName, DisplayName, DataType, IsFilterable, IsGroupable, AllowedAggregates, SortOrder)
    VALUES (s.DataSourceId, s.FieldCode, s.ColumnName, s.DisplayName, s.DataType, s.Filterable, s.Groupable, s.Aggs, s.SortOrder);
GO

-- source descriptions (business entity + grain: what one row is, so people and the AI know what COUNT and SUM mean)
UPDATE d SET Description = s.Description, EntityName = s.EntityName, Grain = s.Grain
FROM rpt.DataSource d JOIN (VALUES
    (N'PROJECT', N'Project', N'Một dòng = một dự án', N'Thông tin dự án: chủ đầu tư, chi nhánh, giám đốc dự án, giá trị hợp đồng và ngân sách khai báo, tiến độ đã xác nhận.'),
    (N'PROJECT_LEDGER', N'Expense', N'Một dòng = một bút toán sổ chi phí/doanh thu dự án', N'Sổ chi phí & doanh thu dự án theo 3 giai đoạn: COMMITTED (cam kết: PO, hợp đồng), INCURRED (thực hiện: nhập kho, nghiệm thu, xuất dùng), SETTLED (tiền đã chi/đã thu). Giá trị chưa VAT, trừ SETTLED là tiền thực chi/thu.'),
    (N'PAYABLE', N'Payable', N'Một dòng = một khoản phải trả', N'Công nợ phải trả nhà cung cấp/thầu phụ: số tiền, đã trả, còn lại, hạn và số ngày quá hạn.'),
    (N'RECEIVABLE', N'Receivable', N'Một dòng = một khoản phải thu', N'Công nợ phải thu chủ đầu tư/khách hàng: số tiền, đã thu, còn lại, hạn và số ngày quá hạn.'),
    (N'PURCHASE_ORDER', N'PurchaseOrder', N'Một dòng = một đơn mua hàng', N'Đơn mua hàng: nhà cung cấp, ngày đặt, giá trị, trạng thái.'),
    (N'CONTRACT', N'Contract', N'Một dòng = một hợp đồng', N'Hợp đồng doanh thu và chi phí: đối tác, ngày ký, giá trị gốc, phát sinh đã duyệt, giá trị hiện hành.'),
    (N'STOCK_BALANCE', N'StockBalance', N'Một dòng = tồn của một vật tư tại một kho', N'Tồn kho theo kho và vật tư: số lượng, giá trị theo giá bình quân.'),
    (N'PAYMENT_ORDER', N'PaymentOrder', N'Một dòng = một lệnh chi', N'Lệnh chi tiền cho khoản phải trả; chỉ "đã chi" khi được xác nhận.'),
    (N'ACCEPTANCE', N'Acceptance', N'Một dòng = một biên bản nghiệm thu', N'Nghiệm thu khối lượng (nội bộ, thầu phụ, với chủ đầu tư).'),
    (N'INCIDENT', N'Incident', N'Một dòng = một sự cố', N'Sự cố an toàn/công trường.'),
    (N'PROJECT_BUDGET', N'ProjectBudget', N'Một dòng = một dòng ngân sách của phiên bản đang hiệu lực đã duyệt', N'Ngân sách được duyệt hiện hành của dự án theo mã chi phí/WBS (chỉ phiên bản hiện hành, trạng thái đã duyệt).'),
    (N'PO_LINE', N'PurchaseOrderLine', N'Một dòng = một dòng vật tư của đơn mua hàng', N'Chi tiết đơn mua hàng: vật tư, số lượng, đơn giá, thành tiền chưa VAT, đã nhận.'),
    (N'WBS_ITEM', N'ScheduleTask', N'Một dòng = một hạng mục WBS', N'Hạng mục tiến độ: ngày kế hoạch/thực tế, trọng số trong hạng mục cha, tiến độ đã xác nhận, quá hạn.'),
    (N'FIELD_ISSUE', N'FieldIssue', N'Một dòng = một vấn đề hiện trường', N'Vấn đề hiện trường: loại, mức độ, trạng thái, hạn xử lý.'),
    (N'TENDER', N'TenderPackage', N'Một dòng = một gói thầu', N'Gói thầu: chủ đầu tư, giá gói thầu, giá dự thầu, hạn nộp, kết quả.')
) AS s(SourceCode, EntityName, Grain, Description) ON s.SourceCode = d.SourceCode;
GO
-- field roles from their shape: groupable text/date = dimension, non-groupable numbers = measure, the rest = attribute
UPDATE rpt.DataSourceField SET FieldRole = CASE
    WHEN DataType IN (N'NUMBER', N'MONEY') AND IsGroupable = 0 THEN N'MEASURE'
    WHEN IsGroupable = 1 AND DataType IN (N'STRING', N'DATE', N'DATETIME', N'BOOL') THEN N'DIMENSION'
    ELSE N'ATTRIBUTE' END;
-- unit prices and average stock cost are commercially sensitive by default (each tenant can change it in rpt.FieldPolicy)
UPDATE f SET IsSensitive = 1 FROM rpt.DataSourceField f JOIN rpt.DataSource d ON d.Id = f.DataSourceId
WHERE (d.SourceCode = N'PO_LINE' AND f.FieldCode = N'unitPrice') OR (d.SourceCode = N'TENDER' AND f.FieldCode = N'bidPrice');
GO

-- ---------------------------------------------------------------- 3) dimensions
IF OBJECT_ID(N'rpt.Dimension', N'U') IS NULL
CREATE TABLE rpt.Dimension (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_rpt_Dimension PRIMARY KEY CLUSTERED,
    TenantId bigint NULL,
    DimensionCode nvarchar(50) NOT NULL,
    DisplayName nvarchar(255) NOT NULL,
    Description nvarchar(500) NULL,
    DimensionType nvarchar(20) NOT NULL CONSTRAINT DF_rpt_Dimension_Type DEFAULT (N'ATTRIBUTE'),
    -- the source that owns the dimension (labels and lookups through relationships come from here)
    HomeSourceId bigint NULL,
    Hierarchy nvarchar(200) NULL,
    IsSystem bit NOT NULL CONSTRAINT DF_rpt_Dimension_IsSystem DEFAULT (0),
    IsActive bit NOT NULL CONSTRAINT DF_rpt_Dimension_IsActive DEFAULT (1),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_rpt_Dimension_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL,
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL,
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_rpt_Dimension_Type CHECK (DimensionType IN (N'ATTRIBUTE', N'TIME')),
    CONSTRAINT CK_rpt_Dimension_Code CHECK (DimensionCode NOT LIKE N'%[^A-Z0-9_]%' AND LEN(DimensionCode) >= 2),
    CONSTRAINT CK_rpt_Dimension_System CHECK (IsSystem = 0 OR TenantId IS NULL),
    CONSTRAINT FK_rpt_Dimension_HomeSource FOREIGN KEY (HomeSourceId) REFERENCES rpt.DataSource (Id)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_rpt_Dimension_SystemCode')
    CREATE UNIQUE NONCLUSTERED INDEX UX_rpt_Dimension_SystemCode ON rpt.Dimension (DimensionCode) WHERE TenantId IS NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_rpt_Dimension_TenantCode')
    CREATE UNIQUE NONCLUSTERED INDEX UX_rpt_Dimension_TenantCode ON rpt.Dimension (TenantId, DimensionCode) WHERE TenantId IS NOT NULL;
GO
IF OBJECT_ID(N'rpt.DimensionBinding', N'U') IS NULL
CREATE TABLE rpt.DimensionBinding (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_rpt_DimensionBinding PRIMARY KEY CLUSTERED,
    DimensionId bigint NOT NULL,
    DataSourceId bigint NOT NULL,
    KeyFieldId bigint NOT NULL,
    LabelFieldId bigint NULL,
    Note nvarchar(255) NULL,
    CONSTRAINT FK_rpt_DimensionBinding_Dimension FOREIGN KEY (DimensionId) REFERENCES rpt.Dimension (Id),
    CONSTRAINT FK_rpt_DimensionBinding_Source FOREIGN KEY (DataSourceId) REFERENCES rpt.DataSource (Id),
    CONSTRAINT FK_rpt_DimensionBinding_KeyField FOREIGN KEY (KeyFieldId) REFERENCES rpt.DataSourceField (Id),
    CONSTRAINT FK_rpt_DimensionBinding_LabelField FOREIGN KEY (LabelFieldId) REFERENCES rpt.DataSourceField (Id)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_rpt_DimensionBinding')
    CREATE UNIQUE NONCLUSTERED INDEX UX_rpt_DimensionBinding ON rpt.DimensionBinding (DimensionId, DataSourceId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_DimensionBinding_Source')
    CREATE NONCLUSTERED INDEX IX_rpt_DimensionBinding_Source ON rpt.DimensionBinding (DataSourceId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_DimensionBinding_KeyField')
    CREATE NONCLUSTERED INDEX IX_rpt_DimensionBinding_KeyField ON rpt.DimensionBinding (KeyFieldId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_DimensionBinding_LabelField')
    CREATE NONCLUSTERED INDEX IX_rpt_DimensionBinding_LabelField ON rpt.DimensionBinding (LabelFieldId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_Dimension_HomeSource')
    CREATE NONCLUSTERED INDEX IX_rpt_Dimension_HomeSource ON rpt.Dimension (HomeSourceId);
GO

-- ---------------------------------------------------------------- 4) measures & formulas
IF OBJECT_ID(N'rpt.Measure', N'U') IS NULL
CREATE TABLE rpt.Measure (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_rpt_Measure PRIMARY KEY CLUSTERED,
    TenantId bigint NULL,
    MeasureCode nvarchar(50) NOT NULL,
    DisplayName nvarchar(255) NOT NULL,
    Description nvarchar(1000) NOT NULL,
    Kind nvarchar(10) NOT NULL,
    DataSourceId bigint NULL,
    FieldId bigint NULL,
    Aggregate nvarchar(20) NULL,
    FilterJson nvarchar(2000) NULL,
    Expression nvarchar(1000) NULL,
    Unit nvarchar(20) NOT NULL,
    DecimalPlaces tinyint NOT NULL CONSTRAINT DF_rpt_Measure_Decimals DEFAULT (0),
    NullRule nvarchar(10) NOT NULL CONSTRAINT DF_rpt_Measure_NullRule DEFAULT (N'ZERO'),
    ScopeNote nvarchar(500) NULL,
    OwnerUserId bigint NULL,
    Version int NOT NULL CONSTRAINT DF_rpt_Measure_Version DEFAULT (1),
    Status nvarchar(20) NOT NULL CONSTRAINT DF_rpt_Measure_Status DEFAULT (N'ACTIVE'),
    IsSystem bit NOT NULL CONSTRAINT DF_rpt_Measure_IsSystem DEFAULT (0),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_rpt_Measure_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL,
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL,
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_rpt_Measure_Kind CHECK (Kind IN (N'BASE', N'FORMULA')),
    CONSTRAINT CK_rpt_Measure_Shape CHECK ((Kind = N'BASE' AND DataSourceId IS NOT NULL AND Aggregate IS NOT NULL AND Expression IS NULL)
                                        OR (Kind = N'FORMULA' AND DataSourceId IS NULL AND FieldId IS NULL AND Aggregate IS NULL AND Expression IS NOT NULL)),
    CONSTRAINT CK_rpt_Measure_Aggregate CHECK (Aggregate IS NULL OR Aggregate IN (N'SUM', N'AVG', N'MIN', N'MAX', N'COUNT', N'COUNT_DISTINCT')),
    CONSTRAINT CK_rpt_Measure_Unit CHECK (Unit IN (N'MONEY', N'PERCENT', N'COUNT', N'NUMBER', N'DAYS')),
    CONSTRAINT CK_rpt_Measure_NullRule CHECK (NullRule IN (N'ZERO', N'NULL')),
    CONSTRAINT CK_rpt_Measure_Status CHECK (Status IN (N'ACTIVE', N'RETIRED')),
    CONSTRAINT CK_rpt_Measure_Code CHECK (MeasureCode NOT LIKE N'%[^A-Z0-9_]%' AND LEN(MeasureCode) >= 2),
    CONSTRAINT CK_rpt_Measure_System CHECK (IsSystem = 0 OR TenantId IS NULL),
    CONSTRAINT FK_rpt_Measure_Source FOREIGN KEY (DataSourceId) REFERENCES rpt.DataSource (Id),
    CONSTRAINT FK_rpt_Measure_Field FOREIGN KEY (FieldId) REFERENCES rpt.DataSourceField (Id)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_rpt_Measure_SystemCode')
    CREATE UNIQUE NONCLUSTERED INDEX UX_rpt_Measure_SystemCode ON rpt.Measure (MeasureCode) WHERE TenantId IS NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_rpt_Measure_TenantCode')
    CREATE UNIQUE NONCLUSTERED INDEX UX_rpt_Measure_TenantCode ON rpt.Measure (TenantId, MeasureCode) WHERE TenantId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_Measure_Source')
    CREATE NONCLUSTERED INDEX IX_rpt_Measure_Source ON rpt.Measure (DataSourceId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_Measure_Field')
    CREATE NONCLUSTERED INDEX IX_rpt_Measure_Field ON rpt.Measure (FieldId);
GO
IF OBJECT_ID(N'rpt.MeasureVersion', N'U') IS NULL
CREATE TABLE rpt.MeasureVersion (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_rpt_MeasureVersion PRIMARY KEY CLUSTERED,
    MeasureId bigint NOT NULL,
    Version int NOT NULL,
    DefinitionJson nvarchar(max) NOT NULL,
    ChangeNote nvarchar(500) NULL,
    ChangedAt datetime2(3) NOT NULL CONSTRAINT DF_rpt_MeasureVersion_ChangedAt DEFAULT (sysutcdatetime()),
    ChangedBy bigint NULL,
    CONSTRAINT FK_rpt_MeasureVersion_Measure FOREIGN KEY (MeasureId) REFERENCES rpt.Measure (Id),
    CONSTRAINT UX_rpt_MeasureVersion UNIQUE (MeasureId, Version)
);
GO

-- ---------------------------------------------------------------- 5) field policy + query log
IF OBJECT_ID(N'rpt.FieldPolicy', N'U') IS NULL
CREATE TABLE rpt.FieldPolicy (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_rpt_FieldPolicy PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL,
    FieldId bigint NOT NULL,
    IsSensitive bit NOT NULL,
    Note nvarchar(255) NULL,
    UpdatedAt datetime2(3) NOT NULL CONSTRAINT DF_rpt_FieldPolicy_UpdatedAt DEFAULT (sysutcdatetime()),
    UpdatedBy bigint NULL,
    CONSTRAINT FK_rpt_FieldPolicy_Field FOREIGN KEY (FieldId) REFERENCES rpt.DataSourceField (Id),
    CONSTRAINT UX_rpt_FieldPolicy UNIQUE (TenantId, FieldId)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_FieldPolicy_Field')
    CREATE NONCLUSTERED INDEX IX_rpt_FieldPolicy_Field ON rpt.FieldPolicy (FieldId);
GO
IF OBJECT_ID(N'rpt.QueryLog', N'U') IS NULL
CREATE TABLE rpt.QueryLog (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_rpt_QueryLog PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL,
    CompanyId bigint NOT NULL,
    UserId bigint NOT NULL,
    Origin nvarchar(20) NOT NULL,
    QueryHash char(64) NOT NULL,
    Measures nvarchar(1000) NULL,
    Dimensions nvarchar(500) NULL,
    Sources nvarchar(500) NULL,
    SubQueries int NOT NULL CONSTRAINT DF_rpt_QueryLog_SubQueries DEFAULT (0),
    ResultRows int NOT NULL CONSTRAINT DF_rpt_QueryLog_Rows DEFAULT (0),
    DurationMs int NOT NULL CONSTRAINT DF_rpt_QueryLog_Duration DEFAULT (0),
    Outcome nvarchar(20) NOT NULL,
    ErrorMessage nvarchar(500) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_rpt_QueryLog_CreatedAt DEFAULT (sysutcdatetime()),
    CONSTRAINT CK_rpt_QueryLog_Origin CHECK (Origin IN (N'EXPLORE', N'REPORT', N'WIDGET', N'AI', N'SCHEDULE', N'EXPORT')),
    CONSTRAINT CK_rpt_QueryLog_Outcome CHECK (Outcome IN (N'OK', N'TRUNCATED', N'DENIED', N'INVALID', N'ERROR', N'TIMEOUT'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rpt_QueryLog_TenantDate')
    CREATE NONCLUSTERED INDEX IX_rpt_QueryLog_TenantDate ON rpt.QueryLog (TenantId, CreatedAt) INCLUDE (UserId, Outcome, DurationMs);
GO

-- ---------------------------------------------------------------- 6) approved relationships: <source>.projectCode → PROJECT.projectCode
INSERT rpt.DataSourceJoin (LeftSourceId, RightSourceId, LeftFieldId, RightFieldId, JoinType, Cardinality, Description, IsActive)
SELECT l.Id, r.Id, lf.Id, rf.Id, N'LEFT', N'MANY_TO_ONE', l.DisplayName + N' thuộc một dự án (theo mã dự án)', 1
FROM rpt.DataSource l
JOIN rpt.DataSourceField lf ON lf.DataSourceId = l.Id AND lf.FieldCode = N'projectCode'
JOIN rpt.DataSource r ON r.SourceCode = N'PROJECT'
JOIN rpt.DataSourceField rf ON rf.DataSourceId = r.Id AND rf.FieldCode = N'projectCode'
WHERE l.SourceCode <> N'PROJECT'
  AND NOT EXISTS (SELECT 1 FROM rpt.DataSourceJoin j WHERE j.LeftSourceId = l.Id AND j.RightSourceId = r.Id);
GO

-- ---------------------------------------------------------------- 7) system dimensions + bindings
MERGE rpt.Dimension AS t
USING (VALUES
    (N'PROJECT', N'Công trình / dự án', N'Theo mã dự án; tên dự án là nhãn.', N'ATTRIBUTE', N'PROJECT', NULL),
    (N'TIME', N'Thời gian', N'Theo ngày nghiệp vụ của từng nguồn (ngày ghi sổ, ngày đặt hàng, hạn…); nhóm theo năm, quý, tháng hoặc ngày.', N'TIME', NULL, N'YEAR>QUARTER>MONTH>DAY'),
    (N'COST_CODE', N'Mã chi phí', N'Theo mã chi phí; tên mã chi phí là nhãn.', N'ATTRIBUTE', NULL, NULL),
    (N'PARTNER', N'Đối tác / nhà cung cấp', N'Theo tên đối tác trên chứng từ.', N'ATTRIBUTE', NULL, NULL),
    (N'BRANCH', N'Chi nhánh', N'Chi nhánh quản lý dự án.', N'ATTRIBUTE', N'PROJECT', NULL),
    (N'PROJECT_MANAGER', N'Giám đốc dự án', N'Người quản lý dự án.', N'ATTRIBUTE', N'PROJECT', NULL),
    (N'INVESTOR', N'Chủ đầu tư', N'Chủ đầu tư của dự án.', N'ATTRIBUTE', N'PROJECT', NULL),
    (N'PROJECT_STATUS', N'Trạng thái dự án', N'Trạng thái hiện tại của dự án.', N'ATTRIBUTE', N'PROJECT', NULL),
    (N'MATERIAL', N'Vật tư', N'Theo mã vật tư; tên vật tư là nhãn.', N'ATTRIBUTE', NULL, NULL),
    (N'MATERIAL_CATEGORY', N'Nhóm vật tư', N'Nhóm vật tư trong danh mục.', N'ATTRIBUTE', NULL, NULL)
) AS s(Code, Name, Description, DimType, HomeSource, Hierarchy)
ON t.TenantId IS NULL AND t.DimensionCode = s.Code
WHEN MATCHED THEN UPDATE SET DisplayName = s.Name, Description = s.Description, DimensionType = s.DimType,
    HomeSourceId = (SELECT Id FROM rpt.DataSource WHERE SourceCode = s.HomeSource), Hierarchy = s.Hierarchy, IsSystem = 1, IsActive = 1
WHEN NOT MATCHED THEN INSERT (TenantId, DimensionCode, DisplayName, Description, DimensionType, HomeSourceId, Hierarchy, IsSystem, IsActive)
    VALUES (NULL, s.Code, s.Name, s.Description, s.DimType, (SELECT Id FROM rpt.DataSource WHERE SourceCode = s.HomeSource), s.Hierarchy, 1, 1);
GO
DECLARE @b TABLE (Dim nvarchar(50), Src nvarchar(50), KeyField nvarchar(50), LabelField nvarchar(50), Note nvarchar(255));
INSERT @b VALUES
 (N'PROJECT', N'PROJECT', N'projectCode', N'projectName', NULL),
 (N'PROJECT', N'PROJECT_LEDGER', N'projectCode', N'projectName', NULL),
 (N'PROJECT', N'PAYABLE', N'projectCode', NULL, NULL),
 (N'PROJECT', N'RECEIVABLE', N'projectCode', NULL, NULL),
 (N'PROJECT', N'PURCHASE_ORDER', N'projectCode', NULL, NULL),
 (N'PROJECT', N'CONTRACT', N'projectCode', NULL, NULL),
 (N'PROJECT', N'STOCK_BALANCE', N'projectCode', NULL, NULL),
 (N'PROJECT', N'PAYMENT_ORDER', N'projectCode', NULL, NULL),
 (N'PROJECT', N'ACCEPTANCE', N'projectCode', NULL, NULL),
 (N'PROJECT', N'INCIDENT', N'projectCode', NULL, NULL),
 (N'PROJECT', N'PROJECT_BUDGET', N'projectCode', N'projectName', NULL),
 (N'PROJECT', N'PO_LINE', N'projectCode', N'projectName', NULL),
 (N'PROJECT', N'WBS_ITEM', N'projectCode', N'projectName', NULL),
 (N'PROJECT', N'FIELD_ISSUE', N'projectCode', N'projectName', NULL),
 (N'PROJECT', N'TENDER', N'projectCode', NULL, NULL),
 (N'TIME', N'PROJECT', N'startDate', NULL, N'Ngày bắt đầu dự án'),
 (N'TIME', N'PROJECT_LEDGER', N'entryDate', NULL, N'Ngày ghi sổ'),
 (N'TIME', N'PAYABLE', N'dueDate', NULL, N'Hạn thanh toán'),
 (N'TIME', N'RECEIVABLE', N'dueDate', NULL, N'Hạn thu'),
 (N'TIME', N'PURCHASE_ORDER', N'orderDate', NULL, N'Ngày đặt hàng'),
 (N'TIME', N'CONTRACT', N'signedDate', NULL, N'Ngày ký'),
 (N'TIME', N'PAYMENT_ORDER', N'confirmedDate', NULL, N'Ngày xác nhận chi'),
 (N'TIME', N'ACCEPTANCE', N'acceptanceDate', NULL, N'Ngày nghiệm thu'),
 (N'TIME', N'INCIDENT', N'incidentDate', NULL, N'Ngày xảy ra'),
 (N'TIME', N'PROJECT_BUDGET', N'approvedDate', NULL, N'Ngày duyệt ngân sách'),
 (N'TIME', N'PO_LINE', N'orderDate', NULL, N'Ngày đặt hàng'),
 (N'TIME', N'WBS_ITEM', N'plannedEnd', NULL, N'Ngày kết thúc kế hoạch'),
 (N'TIME', N'FIELD_ISSUE', N'observedDate', NULL, N'Ngày phát hiện'),
 (N'TIME', N'TENDER', N'submissionDate', NULL, N'Hạn nộp thầu'),
 (N'COST_CODE', N'PROJECT_LEDGER', N'costCode', N'costName', NULL),
 (N'COST_CODE', N'PROJECT_BUDGET', N'costCode', N'costName', NULL),
 (N'COST_CODE', N'PO_LINE', N'costCode', N'costName', NULL),
 (N'PARTNER', N'PROJECT_LEDGER', N'partnerName', NULL, NULL),
 (N'PARTNER', N'PAYABLE', N'partnerName', NULL, NULL),
 (N'PARTNER', N'RECEIVABLE', N'partnerName', NULL, NULL),
 (N'PARTNER', N'PURCHASE_ORDER', N'supplierName', NULL, NULL),
 (N'PARTNER', N'PO_LINE', N'supplierName', NULL, NULL),
 (N'PARTNER', N'CONTRACT', N'partnerName', NULL, NULL),
 (N'PARTNER', N'PAYMENT_ORDER', N'partnerName', NULL, NULL),
 (N'PARTNER', N'ACCEPTANCE', N'partnerName', NULL, NULL),
 (N'BRANCH', N'PROJECT', N'branchName', NULL, NULL),
 (N'PROJECT_MANAGER', N'PROJECT', N'projectManagerName', NULL, NULL),
 (N'INVESTOR', N'PROJECT', N'investorName', NULL, NULL),
 (N'INVESTOR', N'TENDER', N'investorName', NULL, NULL),
 (N'PROJECT_STATUS', N'PROJECT', N'status', NULL, NULL),
 (N'MATERIAL', N'PO_LINE', N'materialCode', N'materialName', NULL),
 (N'MATERIAL', N'STOCK_BALANCE', N'materialCode', N'materialName', NULL),
 (N'MATERIAL_CATEGORY', N'PO_LINE', N'categoryName', NULL, NULL),
 (N'MATERIAL_CATEGORY', N'STOCK_BALANCE', N'categoryName', NULL, NULL);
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

-- ---------------------------------------------------------------- 8) system measures (BASE) and KPI formulas (FORMULA)
DECLARE @m TABLE (Code nvarchar(50), Name nvarchar(255), Description nvarchar(1000), Kind nvarchar(10), Src nvarchar(50), Field nvarchar(50),
                  Agg nvarchar(20), Filters nvarchar(2000), Expr nvarchar(1000), Unit nvarchar(20), Decimals tinyint, NullRule nvarchar(10), ScopeNote nvarchar(500));
INSERT @m VALUES
 (N'PROJECT_COUNT', N'Số dự án', N'Số dự án (đếm mã dự án khác nhau).', N'BASE', N'PROJECT', N'projectCode', N'COUNT_DISTINCT', NULL, NULL, N'COUNT', 0, N'ZERO', N'Dự án trong phạm vi được xem, chưa xóa.'),
 (N'PROJECT_DECLARED_VALUE', N'Giá trị hợp đồng (khai báo trên dự án)', N'Giá trị hợp đồng nhập trên hồ sơ dự án – không phải giá trị hợp đồng đã duyệt trong sổ.', N'BASE', N'PROJECT', N'contractValue', N'SUM', NULL, NULL, N'MONEY', 0, N'ZERO', NULL),
 (N'PROJECT_AVG_PROGRESS', N'Tiến độ bình quân (đã xác nhận)', N'Bình quân đơn giản tiến độ đã xác nhận của các dự án (không trọng số).', N'BASE', N'PROJECT', N'progressPercent', N'AVG', NULL, NULL, N'PERCENT', 1, N'NULL', NULL),
 (N'CONTRACT_REVENUE_VALUE', N'Giá trị hợp đồng doanh thu (đã duyệt)', N'Tổng bút toán REVENUE·COMMITTED: hợp đồng với chủ đầu tư và phát sinh đã duyệt, chưa VAT.', N'BASE', N'PROJECT_LEDGER', N'amount', N'SUM', N'[{"field":"category","op":"EQ","value":"REVENUE"},{"field":"stage","op":"EQ","value":"COMMITTED"}]', NULL, N'MONEY', 0, N'ZERO', N'Sổ chi phí dự án.'),
 (N'REVENUE_RECOGNIZED', N'Doanh thu ghi nhận', N'Tổng bút toán REVENUE·INCURRED: giá trị nghiệm thu với chủ đầu tư đã duyệt, chưa VAT.', N'BASE', N'PROJECT_LEDGER', N'amount', N'SUM', N'[{"field":"category","op":"EQ","value":"REVENUE"},{"field":"stage","op":"EQ","value":"INCURRED"}]', NULL, N'MONEY', 0, N'ZERO', N'Sổ chi phí dự án.'),
 (N'CASH_RECEIVED', N'Tiền đã thu', N'Tổng bút toán REVENUE·SETTLED: tiền chủ đầu tư đã trả (đã xác nhận).', N'BASE', N'PROJECT_LEDGER', N'amount', N'SUM', N'[{"field":"category","op":"EQ","value":"REVENUE"},{"field":"stage","op":"EQ","value":"SETTLED"}]', NULL, N'MONEY', 0, N'ZERO', N'Sổ chi phí dự án.'),
 (N'COST_COMMITTED', N'Chi phí cam kết', N'Tổng bút toán COST·COMMITTED: PO và hợp đồng chi phí đã duyệt, chưa VAT.', N'BASE', N'PROJECT_LEDGER', N'amount', N'SUM', N'[{"field":"category","op":"EQ","value":"COST"},{"field":"stage","op":"EQ","value":"COMMITTED"}]', NULL, N'MONEY', 0, N'ZERO', N'Sổ chi phí dự án.'),
 (N'COST_ACTUAL', N'Chi phí thực tế', N'Tổng bút toán COST·INCURRED: chi phí đã phát sinh (xuất dùng, nghiệm thu thầu phụ, chi phí máy, nhân công…), chưa VAT.', N'BASE', N'PROJECT_LEDGER', N'amount', N'SUM', N'[{"field":"category","op":"EQ","value":"COST"},{"field":"stage","op":"EQ","value":"INCURRED"}]', NULL, N'MONEY', 0, N'ZERO', N'Sổ chi phí dự án.'),
 (N'COST_PAID', N'Đã thanh toán', N'Tổng bút toán COST·SETTLED: tiền đã chi thực tế (gồm VAT).', N'BASE', N'PROJECT_LEDGER', N'amount', N'SUM', N'[{"field":"category","op":"EQ","value":"COST"},{"field":"stage","op":"EQ","value":"SETTLED"}]', NULL, N'MONEY', 0, N'ZERO', N'Sổ chi phí dự án.'),
 (N'BUDGET_APPROVED', N'Ngân sách được duyệt', N'Tổng các dòng của phiên bản ngân sách hiện hành đã duyệt.', N'BASE', N'PROJECT_BUDGET', N'amount', N'SUM', NULL, NULL, N'MONEY', 0, N'ZERO', N'Chỉ phiên bản hiện hành, trạng thái đã duyệt.'),
 (N'PAYABLE_OPEN', N'Công nợ phải trả còn lại', N'Số còn phải trả của các khoản phải trả đang mở hoặc trả một phần.', N'BASE', N'PAYABLE', N'openAmount', N'SUM', N'[{"field":"status","op":"IN","values":["OPEN","PARTIALLY_PAID"]}]', NULL, N'MONEY', 0, N'ZERO', NULL),
 (N'PAYABLE_OVERDUE', N'Công nợ phải trả quá hạn', N'Số còn phải trả của các khoản đã quá hạn.', N'BASE', N'PAYABLE', N'openAmount', N'SUM', N'[{"field":"status","op":"IN","values":["OPEN","PARTIALLY_PAID"]},{"field":"overdueDays","op":"GT","value":"0"}]', NULL, N'MONEY', 0, N'ZERO', NULL),
 (N'RECEIVABLE_OPEN', N'Công nợ phải thu còn lại', N'Số còn phải thu của các khoản đang mở hoặc thu một phần.', N'BASE', N'RECEIVABLE', N'openAmount', N'SUM', N'[{"field":"status","op":"IN","values":["OPEN","PARTIALLY_RECEIVED"]}]', NULL, N'MONEY', 0, N'ZERO', NULL),
 (N'RECEIVABLE_OVERDUE', N'Công nợ phải thu quá hạn', N'Số còn phải thu của các khoản đã quá hạn.', N'BASE', N'RECEIVABLE', N'openAmount', N'SUM', N'[{"field":"status","op":"IN","values":["OPEN","PARTIALLY_RECEIVED"]},{"field":"overdueDays","op":"GT","value":"0"}]', NULL, N'MONEY', 0, N'ZERO', NULL),
 (N'PO_VALUE', N'Giá trị đơn mua hàng', N'Giá trị chưa VAT của đơn mua hàng đã duyệt trở đi (không gồm nháp, chờ duyệt, đã hủy).', N'BASE', N'PURCHASE_ORDER', N'subtotalAmount', N'SUM', N'[{"field":"status","op":"IN","values":["APPROVED","SENT","PARTIALLY_RECEIVED","RECEIVED","CLOSED"]}]', NULL, N'MONEY', 0, N'ZERO', NULL),
 (N'PO_LINE_AMOUNT', N'Thành tiền dòng mua hàng', N'Thành tiền chưa VAT các dòng đơn mua hàng đã duyệt trở đi.', N'BASE', N'PO_LINE', N'amount', N'SUM', N'[{"field":"status","op":"IN","values":["APPROVED","SENT","PARTIALLY_RECEIVED","RECEIVED","CLOSED"]}]', NULL, N'MONEY', 0, N'ZERO', NULL),
 (N'PO_LINE_QTY', N'Số lượng mua', N'Tổng số lượng các dòng đơn mua hàng đã duyệt trở đi (chỉ có nghĩa khi cùng vật tư/đơn vị).', N'BASE', N'PO_LINE', N'quantity', N'SUM', N'[{"field":"status","op":"IN","values":["APPROVED","SENT","PARTIALLY_RECEIVED","RECEIVED","CLOSED"]}]', NULL, N'NUMBER', 2, N'ZERO', N'Chỉ cộng số lượng khi phân tích theo vật tư.'),
 (N'STOCK_VALUE', N'Giá trị tồn kho', N'Giá trị tồn theo giá bình quân.', N'BASE', N'STOCK_BALANCE', N'totalValue', N'SUM', NULL, NULL, N'MONEY', 0, N'ZERO', NULL),
 (N'FIELD_ISSUE_OPEN', N'Vấn đề hiện trường đang mở', N'Số vấn đề hiện trường đang mở hoặc đang xử lý.', N'BASE', N'FIELD_ISSUE', NULL, N'COUNT', N'[{"field":"isOpen","op":"EQ","value":"true"}]', NULL, N'COUNT', 0, N'ZERO', NULL),
 (N'FIELD_ISSUE_OVERDUE', N'Vấn đề hiện trường quá hạn', N'Số vấn đề đang mở đã quá hạn xử lý.', N'BASE', N'FIELD_ISSUE', NULL, N'COUNT', N'[{"field":"isOverdue","op":"EQ","value":"true"}]', NULL, N'COUNT', 0, N'ZERO', NULL),
 (N'WBS_OVERDUE_ITEMS', N'Hạng mục quá hạn kế hoạch', N'Số hạng mục WBS lá đã qua ngày kết thúc kế hoạch mà chưa xong.', N'BASE', N'WBS_ITEM', NULL, N'COUNT', N'[{"field":"isOverdue","op":"EQ","value":"true"}]', NULL, N'COUNT', 0, N'ZERO', NULL),
 (N'INCIDENT_COUNT', N'Số sự cố', N'Số sự cố công trường.', N'BASE', N'INCIDENT', NULL, N'COUNT', NULL, NULL, N'COUNT', 0, N'ZERO', NULL),
 (N'TENDER_COUNT', N'Số gói thầu', N'Số gói thầu (không gồm đã hủy).', N'BASE', N'TENDER', NULL, N'COUNT', N'[{"field":"status","op":"NE","value":"CANCELLED"}]', NULL, N'COUNT', 0, N'ZERO', NULL),
 (N'TENDER_WON', N'Gói thầu trúng', N'Số gói thầu trúng.', N'BASE', N'TENDER', NULL, N'COUNT', N'[{"field":"status","op":"EQ","value":"WON"}]', NULL, N'COUNT', 0, N'ZERO', NULL),
 (N'TENDER_DECIDED', N'Gói thầu đã có kết quả', N'Số gói thầu đã có kết quả (trúng hoặc trượt).', N'BASE', N'TENDER', NULL, N'COUNT', N'[{"field":"status","op":"IN","values":["WON","LOST"]}]', NULL, N'COUNT', 0, N'ZERO', NULL),
 (N'GROSS_PROFIT', N'Lợi nhuận gộp (theo doanh thu ghi nhận)', N'Doanh thu ghi nhận − Chi phí thực tế.', N'FORMULA', NULL, NULL, NULL, NULL, N'[REVENUE_RECOGNIZED] - [COST_ACTUAL]', N'MONEY', 0, N'ZERO', N'Tính sau khi gộp ở cùng độ chi tiết.'),
 (N'PROFIT_MARGIN', N'Tỷ suất lợi nhuận gộp', N'Lợi nhuận gộp / Doanh thu ghi nhận × 100%. Không có doanh thu → để trống.', N'FORMULA', NULL, NULL, NULL, NULL, N'PCT([GROSS_PROFIT], [REVENUE_RECOGNIZED])', N'PERCENT', 1, N'NULL', N'Tỷ lệ của tổng, không phải bình quân các tỷ lệ.'),
 (N'BUDGET_VARIANCE', N'Chênh lệch ngân sách', N'Chi phí thực tế − Ngân sách được duyệt. Dương = vượt ngân sách.', N'FORMULA', NULL, NULL, NULL, NULL, N'[COST_ACTUAL] - [BUDGET_APPROVED]', N'MONEY', 0, N'ZERO', NULL),
 (N'BUDGET_USED_PCT', N'Tỷ lệ sử dụng ngân sách', N'Chi phí thực tế / Ngân sách được duyệt × 100%. Không có ngân sách → để trống.', N'FORMULA', NULL, NULL, NULL, NULL, N'PCT([COST_ACTUAL], [BUDGET_APPROVED])', N'PERCENT', 1, N'NULL', NULL),
 (N'COMMITTED_VS_BUDGET_PCT', N'Tỷ lệ cam kết so với ngân sách', N'Chi phí cam kết / Ngân sách được duyệt × 100%.', N'FORMULA', NULL, NULL, NULL, NULL, N'PCT([COST_COMMITTED], [BUDGET_APPROVED])', N'PERCENT', 1, N'NULL', NULL),
 (N'COLLECTION_RATE', N'Tỷ lệ thu tiền', N'Tiền đã thu / Doanh thu ghi nhận × 100%.', N'FORMULA', NULL, NULL, NULL, NULL, N'PCT([CASH_RECEIVED], [REVENUE_RECOGNIZED])', N'PERCENT', 1, N'NULL', NULL),
 (N'NET_CASH', N'Dòng tiền ròng dự án', N'Tiền đã thu − Đã thanh toán.', N'FORMULA', NULL, NULL, NULL, NULL, N'[CASH_RECEIVED] - [COST_PAID]', N'MONEY', 0, N'ZERO', NULL),
 (N'AVG_PURCHASE_PRICE', N'Đơn giá mua bình quân', N'Thành tiền / Số lượng (bình quân gia quyền). Chỉ có nghĩa khi phân tích theo vật tư.', N'FORMULA', NULL, NULL, NULL, NULL, N'DIVIDE([PO_LINE_AMOUNT], [PO_LINE_QTY])', N'MONEY', 0, N'NULL', N'Dùng cùng chiều Vật tư.'),
 (N'TENDER_WIN_RATE', N'Tỷ lệ trúng thầu', N'Gói thầu trúng / Gói thầu đã có kết quả × 100%.', N'FORMULA', NULL, NULL, NULL, NULL, N'PCT([TENDER_WON], [TENDER_DECIDED])', N'PERCENT', 1, N'NULL', NULL);
MERGE rpt.Measure AS t
USING (
    SELECT m.*, s.Id AS SourceId, f.Id AS FieldId
    FROM @m m
    LEFT JOIN rpt.DataSource s ON s.SourceCode = m.Src
    LEFT JOIN rpt.DataSourceField f ON f.DataSourceId = s.Id AND f.FieldCode = m.Field
) AS s ON t.TenantId IS NULL AND t.MeasureCode = s.Code
WHEN MATCHED THEN UPDATE SET DisplayName = s.Name, Description = s.Description, Kind = s.Kind, DataSourceId = s.SourceId, FieldId = s.FieldId,
    Aggregate = s.Agg, FilterJson = s.Filters, Expression = s.Expr, Unit = s.Unit, DecimalPlaces = s.Decimals, NullRule = s.NullRule,
    ScopeNote = s.ScopeNote, IsSystem = 1, Status = N'ACTIVE'
WHEN NOT MATCHED THEN INSERT (TenantId, MeasureCode, DisplayName, Description, Kind, DataSourceId, FieldId, Aggregate, FilterJson, Expression, Unit,
    DecimalPlaces, NullRule, ScopeNote, Version, Status, IsSystem)
    VALUES (NULL, s.Code, s.Name, s.Description, s.Kind, s.SourceId, s.FieldId, s.Agg, s.Filters, s.Expr, s.Unit, s.Decimals, s.NullRule, s.ScopeNote, 1, N'ACTIVE', 1);
GO
INSERT rpt.MeasureVersion (MeasureId, Version, DefinitionJson, ChangeNote)
SELECT m.Id, m.Version,
       (SELECT m.Kind AS kind, m.DataSourceId AS dataSourceId, m.FieldId AS fieldId, m.Aggregate AS aggregate, m.FilterJson AS filterJson,
               m.Expression AS expression, m.Unit AS unit, m.NullRule AS nullRule FOR JSON PATH, WITHOUT_ARRAY_WRAPPER),
       N'Định nghĩa hệ thống ban đầu'
FROM rpt.Measure m
WHERE m.TenantId IS NULL AND NOT EXISTS (SELECT 1 FROM rpt.MeasureVersion v WHERE v.MeasureId = m.Id AND v.Version = m.Version);
GO

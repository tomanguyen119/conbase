-- Phase 6: report builder on whitelisted views + AI gateway.
-- 1) Reporting views rpt.vw_*: the ONLY objects the report engine can read. Each exposes TenantId / CompanyId / ProjectId so the
--    engine can force tenant, company and project data scope; soft-deleted rows are excluded here once for all reports.
-- 2) rpt.DataSource / rpt.DataSourceField: whitelist of views, columns, groupings and aggregates (managed by migrations only –
--    there is no API that creates a data source or accepts a column / table name that is not in this catalogue).
-- 3) conbase_report_reader: database user WITHOUT LOGIN that can only SELECT the reporting views. Report queries run under
--    EXECUTE AS USER = 'conbase_report_reader' as defence in depth: even a defect in the query compiler cannot write or read
--    anything else. The application login must be able to impersonate it (db_owner, or GRANT IMPERSONATE).
-- 4) AI: per-provider token prices (cost budget), proposal execution result.
-- 5) Existing system roles receive phase-6 grants whose codes existed before (rpt.report.view is new and granted by the bootstrapper).

CREATE OR ALTER VIEW rpt.vw_Project AS
SELECT p.TenantId, p.CompanyId, p.Id AS ProjectId, p.ProjectCode, p.ProjectName, inv.PartnerName AS InvestorName, b.BranchName,
       pm.FullName AS ProjectManagerName, p.Location, p.Status, p.StartDate, p.PlannedEndDate, p.ActualEndDate,
       p.ContractValue, p.BudgetAmount, p.ProgressPercent,
       CAST(CASE WHEN p.Status = N'ACTIVE' AND p.PlannedEndDate < CAST(SYSDATETIME() AS date) THEN 1 ELSE 0 END AS bit) AS IsOverdue
FROM prj.Project p
JOIN core.Partner inv ON inv.Id = p.InvestorPartnerId
LEFT JOIN core.Branch b ON b.Id = p.BranchId
LEFT JOIN core.AppUser pm ON pm.Id = p.ProjectManagerUserId
WHERE p.IsDeleted = 0;
GO
CREATE OR ALTER VIEW rpt.vw_ProjectLedger AS
SELECT l.TenantId, l.CompanyId, l.ProjectId, p.ProjectCode, p.ProjectName, l.Category, l.Stage, l.SourceType,
       cc.CostCode, cc.CostName, pt.PartnerName, l.EntryDate, YEAR(l.EntryDate) AS EntryYear, MONTH(l.EntryDate) AS EntryMonth,
       l.Amount, l.Description
FROM fin.ProjectLedger l
JOIN prj.Project p ON p.Id = l.ProjectId
LEFT JOIN est.CostCode cc ON cc.Id = l.CostCodeId
LEFT JOIN core.Partner pt ON pt.Id = l.PartnerId;
GO
CREATE OR ALTER VIEW rpt.vw_Payable AS
SELECT x.TenantId, x.CompanyId, x.ProjectId, p.ProjectCode, p.ProjectName, x.PayableNo, pt.PartnerName, c.ContractNo, x.SourceType,
       x.Amount, x.ScheduledAmount, x.PaidAmount, x.Amount - x.PaidAmount AS OpenAmount, x.DueDate, x.Status,
       CASE WHEN x.Status IN (N'OPEN', N'PARTIALLY_PAID') AND x.DueDate < CAST(SYSDATETIME() AS date)
            THEN DATEDIFF(day, x.DueDate, CAST(SYSDATETIME() AS date)) ELSE 0 END AS OverdueDays
FROM fin.Payable x
JOIN core.Partner pt ON pt.Id = x.PartnerId
LEFT JOIN prj.Project p ON p.Id = x.ProjectId
LEFT JOIN ctr.Contract c ON c.Id = x.ContractId
WHERE x.IsDeleted = 0;
GO
CREATE OR ALTER VIEW rpt.vw_Receivable AS
SELECT x.TenantId, x.CompanyId, x.ProjectId, p.ProjectCode, p.ProjectName, x.ReceivableNo, pt.PartnerName, c.ContractNo, x.SourceType,
       x.Amount, x.ReceivedAmount, x.Amount - x.ReceivedAmount AS OpenAmount, x.DueDate, x.Status,
       CASE WHEN x.Status IN (N'OPEN', N'PARTIALLY_RECEIVED') AND x.DueDate < CAST(SYSDATETIME() AS date)
            THEN DATEDIFF(day, x.DueDate, CAST(SYSDATETIME() AS date)) ELSE 0 END AS OverdueDays
FROM fin.Receivable x
JOIN core.Partner pt ON pt.Id = x.PartnerId
LEFT JOIN prj.Project p ON p.Id = x.ProjectId
LEFT JOIN ctr.Contract c ON c.Id = x.ContractId
WHERE x.IsDeleted = 0;
GO
CREATE OR ALTER VIEW rpt.vw_PurchaseOrder AS
SELECT o.TenantId, o.CompanyId, o.ProjectId, p.ProjectCode, p.ProjectName, o.PoNo, s.PartnerName AS SupplierName, o.OrderDate,
       o.ExpectedDeliveryDate, o.SubtotalAmount, o.VatAmount, o.TotalAmount, o.Status
FROM pur.PurchaseOrder o
JOIN core.Partner s ON s.Id = o.SupplierPartnerId
LEFT JOIN prj.Project p ON p.Id = o.ProjectId
WHERE o.IsDeleted = 0;
GO
CREATE OR ALTER VIEW rpt.vw_Contract AS
SELECT c.TenantId, c.CompanyId, c.ProjectId, p.ProjectCode, p.ProjectName, c.ContractNo, c.ContractName, c.ContractType, c.Direction,
       pt.PartnerName, c.SignedDate, c.ExpiryDate, c.OriginalValue, c.ApprovedVariationValue, c.OriginalValue + c.ApprovedVariationValue AS CurrentValue,
       c.Status
FROM ctr.Contract c
JOIN core.Partner pt ON pt.Id = c.PartnerId
LEFT JOIN prj.Project p ON p.Id = c.ProjectId
WHERE c.IsDeleted = 0;
GO
CREATE OR ALTER VIEW rpt.vw_StockBalance AS
SELECT b.TenantId, w.CompanyId, w.ProjectId, p.ProjectCode, w.WarehouseCode, w.WarehouseName, w.WarehouseType,
       m.MaterialCode, m.MaterialName, cat.CategoryName, u.UomCode, b.Quantity, b.AvgUnitCost, b.TotalValue
FROM inv.StockBalance b
JOIN inv.Warehouse w ON w.Id = b.WarehouseId AND w.IsDeleted = 0
JOIN mat.Material m ON m.Id = b.MaterialId
LEFT JOIN mat.Category cat ON cat.Id = m.CategoryId
LEFT JOIN mat.Uom u ON u.Id = m.BaseUomId
LEFT JOIN prj.Project p ON p.Id = w.ProjectId
WHERE b.Quantity <> 0 OR b.TotalValue <> 0;
GO
CREATE OR ALTER VIEW rpt.vw_PaymentOrder AS
SELECT o.TenantId, o.CompanyId, pb.ProjectId, p.ProjectCode, o.OrderNo, pb.PayableNo, pt.PartnerName, ba.AccountCode AS BankAccountCode,
       ba.BankName, o.Amount, o.Status, CAST(o.ConfirmedAt AS date) AS ConfirmedDate, CAST(o.CreatedAt AS date) AS CreatedDate
FROM pay.PaymentOrder o
JOIN fin.Payable pb ON pb.Id = o.PayableId
JOIN core.Partner pt ON pt.Id = o.PartnerId
JOIN pay.BankAccount ba ON ba.Id = o.BankAccountId
LEFT JOIN prj.Project p ON p.Id = pb.ProjectId
WHERE o.IsDeleted = 0;
GO
CREATE OR ALTER VIEW rpt.vw_Acceptance AS
SELECT a.TenantId, a.CompanyId, a.ProjectId, p.ProjectCode, p.ProjectName, a.AcceptanceNo, a.AcceptanceType, c.ContractNo, pt.PartnerName,
       a.AcceptanceDate, a.TotalAmount, a.Status
FROM acp.Acceptance a
JOIN prj.Project p ON p.Id = a.ProjectId
LEFT JOIN ctr.Contract c ON c.Id = a.ContractId
LEFT JOIN core.Partner pt ON pt.Id = a.PartnerId
WHERE a.IsDeleted = 0;
GO
CREATE OR ALTER VIEW rpt.vw_Incident AS
SELECT i.TenantId, i.CompanyId, i.ProjectId, p.ProjectCode, p.ProjectName, i.IncidentNo, CAST(i.IncidentAt AS date) AS IncidentDate,
       i.IncidentType, i.Severity, i.InjuredCount, i.Status
FROM ops.Incident i
JOIN prj.Project p ON p.Id = i.ProjectId
WHERE i.IsDeleted = 0;
GO

-- ---------------------------------------------------------------- catalogue
MERGE rpt.DataSource AS t
USING (VALUES
    (N'PROJECT',        N'Dự án',                        N'rpt.vw_Project',        N'prj', N'prj.project.view',    N'CompanyId', N'ProjectId', 5000),
    (N'PROJECT_LEDGER', N'Sổ chi phí dự án',              N'rpt.vw_ProjectLedger',  N'fin', N'fin.ledger.view',     N'CompanyId', N'ProjectId', 10000),
    (N'PAYABLE',        N'Công nợ phải trả',              N'rpt.vw_Payable',        N'fin', N'fin.payable.view',    N'CompanyId', N'ProjectId', 10000),
    (N'RECEIVABLE',     N'Công nợ phải thu',              N'rpt.vw_Receivable',     N'fin', N'fin.receivable.view', N'CompanyId', N'ProjectId', 10000),
    (N'PURCHASE_ORDER', N'Đơn mua hàng',                  N'rpt.vw_PurchaseOrder',  N'pur', N'pur.order.view',      N'CompanyId', N'ProjectId', 10000),
    (N'CONTRACT',       N'Hợp đồng',                      N'rpt.vw_Contract',       N'ctr', N'ctr.contract.view',   N'CompanyId', N'ProjectId', 10000),
    (N'STOCK_BALANCE',  N'Tồn kho',                       N'rpt.vw_StockBalance',   N'inv', N'inv.stock.view',      N'CompanyId', N'ProjectId', 10000),
    (N'PAYMENT_ORDER',  N'Lệnh chi',                      N'rpt.vw_PaymentOrder',   N'pay', N'pay.plan.view',       N'CompanyId', N'ProjectId', 10000),
    (N'ACCEPTANCE',     N'Nghiệm thu khối lượng',         N'rpt.vw_Acceptance',     N'acp', N'acp.acceptance.view', N'CompanyId', N'ProjectId', 10000),
    (N'INCIDENT',       N'Sự cố công trường',             N'rpt.vw_Incident',       N'ops', N'prj.project.view',    N'CompanyId', N'ProjectId', 10000)
) AS s(SourceCode, DisplayName, ViewName, ModuleCode, RequiredPermission, CompanyColumn, ProjectColumn, MaxRows)
ON t.SourceCode = s.SourceCode
WHEN MATCHED THEN UPDATE SET DisplayName = s.DisplayName, ViewName = s.ViewName, ModuleCode = s.ModuleCode, RequiredPermission = s.RequiredPermission,
    TenantColumn = N'TenantId', CompanyColumn = s.CompanyColumn, ProjectColumn = s.ProjectColumn, MaxRows = s.MaxRows, IsActive = 1
WHEN NOT MATCHED THEN INSERT (SourceCode, DisplayName, ViewName, ModuleCode, RequiredPermission, TenantColumn, CompanyColumn, ProjectColumn, MaxRows, IsActive)
    VALUES (s.SourceCode, s.DisplayName, s.ViewName, s.ModuleCode, s.RequiredPermission, N'TenantId', s.CompanyColumn, s.ProjectColumn, s.MaxRows, 1);
GO

-- Aggregates: N = SUM,AVG,MIN,MAX,COUNT · D = MIN,MAX,COUNT · S = COUNT,COUNT_DISTINCT. Filterable / groupable flags per field.
DECLARE @f TABLE (SourceCode nvarchar(50), FieldCode nvarchar(50), ColumnName nvarchar(128), DisplayName nvarchar(255), DataType nvarchar(30),
                  Aggs nvarchar(100), Filterable bit, Groupable bit, SortOrder int);
INSERT @f VALUES
 (N'PROJECT', N'projectCode', N'ProjectCode', N'Mã dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 1),
 (N'PROJECT', N'projectName', N'ProjectName', N'Tên dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 2),
 (N'PROJECT', N'investorName', N'InvestorName', N'Chủ đầu tư', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 3),
 (N'PROJECT', N'branchName', N'BranchName', N'Chi nhánh', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 4),
 (N'PROJECT', N'projectManagerName', N'ProjectManagerName', N'Giám đốc dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 5),
 (N'PROJECT', N'status', N'Status', N'Trạng thái', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 6),
 (N'PROJECT', N'startDate', N'StartDate', N'Ngày bắt đầu', N'DATE', N'MIN,MAX,COUNT', 1, 1, 7),
 (N'PROJECT', N'plannedEndDate', N'PlannedEndDate', N'Kết thúc dự kiến', N'DATE', N'MIN,MAX,COUNT', 1, 1, 8),
 (N'PROJECT', N'contractValue', N'ContractValue', N'Giá trị hợp đồng', N'MONEY', N'SUM,AVG,MIN,MAX,COUNT', 1, 0, 9),
 (N'PROJECT', N'budgetAmount', N'BudgetAmount', N'Ngân sách', N'MONEY', N'SUM,AVG,MIN,MAX,COUNT', 1, 0, 10),
 (N'PROJECT', N'progressPercent', N'ProgressPercent', N'Tiến độ %', N'NUMBER', N'SUM,AVG,MIN,MAX,COUNT', 1, 0, 11),
 (N'PROJECT', N'isOverdue', N'IsOverdue', N'Trễ hạn', N'BOOL', N'COUNT', 1, 1, 12),

 (N'PROJECT_LEDGER', N'projectCode', N'ProjectCode', N'Mã dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 1),
 (N'PROJECT_LEDGER', N'projectName', N'ProjectName', N'Tên dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 2),
 (N'PROJECT_LEDGER', N'category', N'Category', N'Loại (chi phí/doanh thu)', N'STRING', N'COUNT', 1, 1, 3),
 (N'PROJECT_LEDGER', N'stage', N'Stage', N'Giai đoạn (cam kết/thực hiện/đã chi)', N'STRING', N'COUNT', 1, 1, 4),
 (N'PROJECT_LEDGER', N'sourceType', N'SourceType', N'Nguồn chứng từ', N'STRING', N'COUNT', 1, 1, 5),
 (N'PROJECT_LEDGER', N'costCode', N'CostCode', N'Mã chi phí', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 6),
 (N'PROJECT_LEDGER', N'costName', N'CostName', N'Tên mã chi phí', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 7),
 (N'PROJECT_LEDGER', N'partnerName', N'PartnerName', N'Đối tác', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 8),
 (N'PROJECT_LEDGER', N'entryDate', N'EntryDate', N'Ngày ghi sổ', N'DATE', N'MIN,MAX,COUNT', 1, 1, 9),
 (N'PROJECT_LEDGER', N'entryYear', N'EntryYear', N'Năm', N'NUMBER', N'MIN,MAX', 1, 1, 10),
 (N'PROJECT_LEDGER', N'entryMonth', N'EntryMonth', N'Tháng', N'NUMBER', N'MIN,MAX', 1, 1, 11),
 (N'PROJECT_LEDGER', N'amount', N'Amount', N'Số tiền', N'MONEY', N'SUM,AVG,MIN,MAX,COUNT', 1, 0, 12),

 (N'PAYABLE', N'projectCode', N'ProjectCode', N'Mã dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 1),
 (N'PAYABLE', N'payableNo', N'PayableNo', N'Số công nợ', N'STRING', N'COUNT', 1, 1, 2),
 (N'PAYABLE', N'partnerName', N'PartnerName', N'Đối tác', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 3),
 (N'PAYABLE', N'contractNo', N'ContractNo', N'Hợp đồng', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 4),
 (N'PAYABLE', N'sourceType', N'SourceType', N'Nguồn', N'STRING', N'COUNT', 1, 1, 5),
 (N'PAYABLE', N'amount', N'Amount', N'Số phải trả', N'MONEY', N'SUM,AVG,MIN,MAX,COUNT', 1, 0, 6),
 (N'PAYABLE', N'paidAmount', N'PaidAmount', N'Đã trả', N'MONEY', N'SUM,AVG,MIN,MAX,COUNT', 1, 0, 7),
 (N'PAYABLE', N'openAmount', N'OpenAmount', N'Còn phải trả', N'MONEY', N'SUM,AVG,MIN,MAX,COUNT', 1, 0, 8),
 (N'PAYABLE', N'dueDate', N'DueDate', N'Hạn thanh toán', N'DATE', N'MIN,MAX,COUNT', 1, 1, 9),
 (N'PAYABLE', N'overdueDays', N'OverdueDays', N'Số ngày quá hạn', N'NUMBER', N'SUM,AVG,MIN,MAX', 1, 0, 10),
 (N'PAYABLE', N'status', N'Status', N'Trạng thái', N'STRING', N'COUNT', 1, 1, 11),

 (N'RECEIVABLE', N'projectCode', N'ProjectCode', N'Mã dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 1),
 (N'RECEIVABLE', N'receivableNo', N'ReceivableNo', N'Số công nợ', N'STRING', N'COUNT', 1, 1, 2),
 (N'RECEIVABLE', N'partnerName', N'PartnerName', N'Đối tác', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 3),
 (N'RECEIVABLE', N'contractNo', N'ContractNo', N'Hợp đồng', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 4),
 (N'RECEIVABLE', N'amount', N'Amount', N'Số phải thu', N'MONEY', N'SUM,AVG,MIN,MAX,COUNT', 1, 0, 5),
 (N'RECEIVABLE', N'receivedAmount', N'ReceivedAmount', N'Đã thu', N'MONEY', N'SUM,AVG,MIN,MAX,COUNT', 1, 0, 6),
 (N'RECEIVABLE', N'openAmount', N'OpenAmount', N'Còn phải thu', N'MONEY', N'SUM,AVG,MIN,MAX,COUNT', 1, 0, 7),
 (N'RECEIVABLE', N'dueDate', N'DueDate', N'Hạn thu', N'DATE', N'MIN,MAX,COUNT', 1, 1, 8),
 (N'RECEIVABLE', N'overdueDays', N'OverdueDays', N'Số ngày quá hạn', N'NUMBER', N'SUM,AVG,MIN,MAX', 1, 0, 9),
 (N'RECEIVABLE', N'status', N'Status', N'Trạng thái', N'STRING', N'COUNT', 1, 1, 10),

 (N'PURCHASE_ORDER', N'projectCode', N'ProjectCode', N'Mã dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 1),
 (N'PURCHASE_ORDER', N'poNo', N'PoNo', N'Số đơn hàng', N'STRING', N'COUNT', 1, 1, 2),
 (N'PURCHASE_ORDER', N'supplierName', N'SupplierName', N'Nhà cung cấp', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 3),
 (N'PURCHASE_ORDER', N'orderDate', N'OrderDate', N'Ngày đặt', N'DATE', N'MIN,MAX,COUNT', 1, 1, 4),
 (N'PURCHASE_ORDER', N'subtotalAmount', N'SubtotalAmount', N'Giá trị chưa VAT', N'MONEY', N'SUM,AVG,MIN,MAX,COUNT', 1, 0, 5),
 (N'PURCHASE_ORDER', N'totalAmount', N'TotalAmount', N'Tổng tiền', N'MONEY', N'SUM,AVG,MIN,MAX,COUNT', 1, 0, 6),
 (N'PURCHASE_ORDER', N'status', N'Status', N'Trạng thái', N'STRING', N'COUNT', 1, 1, 7),

 (N'CONTRACT', N'projectCode', N'ProjectCode', N'Mã dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 1),
 (N'CONTRACT', N'contractNo', N'ContractNo', N'Số hợp đồng', N'STRING', N'COUNT', 1, 1, 2),
 (N'CONTRACT', N'contractType', N'ContractType', N'Loại hợp đồng', N'STRING', N'COUNT', 1, 1, 3),
 (N'CONTRACT', N'direction', N'Direction', N'Chiều (thu/chi)', N'STRING', N'COUNT', 1, 1, 4),
 (N'CONTRACT', N'partnerName', N'PartnerName', N'Đối tác', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 5),
 (N'CONTRACT', N'signedDate', N'SignedDate', N'Ngày ký', N'DATE', N'MIN,MAX,COUNT', 1, 1, 6),
 (N'CONTRACT', N'originalValue', N'OriginalValue', N'Giá trị ban đầu', N'MONEY', N'SUM,AVG,MIN,MAX,COUNT', 1, 0, 7),
 (N'CONTRACT', N'currentValue', N'CurrentValue', N'Giá trị hiện hành', N'MONEY', N'SUM,AVG,MIN,MAX,COUNT', 1, 0, 8),
 (N'CONTRACT', N'status', N'Status', N'Trạng thái', N'STRING', N'COUNT', 1, 1, 9),

 (N'STOCK_BALANCE', N'projectCode', N'ProjectCode', N'Mã dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 1),
 (N'STOCK_BALANCE', N'warehouseName', N'WarehouseName', N'Kho', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 2),
 (N'STOCK_BALANCE', N'warehouseType', N'WarehouseType', N'Loại kho', N'STRING', N'COUNT', 1, 1, 3),
 (N'STOCK_BALANCE', N'materialCode', N'MaterialCode', N'Mã vật tư', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 4),
 (N'STOCK_BALANCE', N'materialName', N'MaterialName', N'Tên vật tư', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 5),
 (N'STOCK_BALANCE', N'categoryName', N'CategoryName', N'Nhóm vật tư', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 6),
 (N'STOCK_BALANCE', N'uomCode', N'UomCode', N'ĐVT', N'STRING', N'COUNT', 1, 1, 7),
 (N'STOCK_BALANCE', N'quantity', N'Quantity', N'Số lượng tồn', N'NUMBER', N'SUM,AVG,MIN,MAX,COUNT', 1, 0, 8),
 (N'STOCK_BALANCE', N'totalValue', N'TotalValue', N'Giá trị tồn', N'MONEY', N'SUM,AVG,MIN,MAX,COUNT', 1, 0, 9),

 (N'PAYMENT_ORDER', N'projectCode', N'ProjectCode', N'Mã dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 1),
 (N'PAYMENT_ORDER', N'orderNo', N'OrderNo', N'Số lệnh chi', N'STRING', N'COUNT', 1, 1, 2),
 (N'PAYMENT_ORDER', N'partnerName', N'PartnerName', N'Thụ hưởng', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 3),
 (N'PAYMENT_ORDER', N'bankAccountCode', N'BankAccountCode', N'Tài khoản chi', N'STRING', N'COUNT', 1, 1, 4),
 (N'PAYMENT_ORDER', N'amount', N'Amount', N'Số tiền', N'MONEY', N'SUM,AVG,MIN,MAX,COUNT', 1, 0, 5),
 (N'PAYMENT_ORDER', N'status', N'Status', N'Trạng thái', N'STRING', N'COUNT', 1, 1, 6),
 (N'PAYMENT_ORDER', N'confirmedDate', N'ConfirmedDate', N'Ngày xác nhận chi', N'DATE', N'MIN,MAX,COUNT', 1, 1, 7),
 (N'PAYMENT_ORDER', N'createdDate', N'CreatedDate', N'Ngày lập', N'DATE', N'MIN,MAX,COUNT', 1, 1, 8),

 (N'ACCEPTANCE', N'projectCode', N'ProjectCode', N'Mã dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 1),
 (N'ACCEPTANCE', N'acceptanceNo', N'AcceptanceNo', N'Số biên bản', N'STRING', N'COUNT', 1, 1, 2),
 (N'ACCEPTANCE', N'acceptanceType', N'AcceptanceType', N'Loại nghiệm thu', N'STRING', N'COUNT', 1, 1, 3),
 (N'ACCEPTANCE', N'contractNo', N'ContractNo', N'Hợp đồng', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 4),
 (N'ACCEPTANCE', N'partnerName', N'PartnerName', N'Đối tác', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 5),
 (N'ACCEPTANCE', N'acceptanceDate', N'AcceptanceDate', N'Ngày nghiệm thu', N'DATE', N'MIN,MAX,COUNT', 1, 1, 6),
 (N'ACCEPTANCE', N'totalAmount', N'TotalAmount', N'Giá trị (chưa VAT)', N'MONEY', N'SUM,AVG,MIN,MAX,COUNT', 1, 0, 7),
 (N'ACCEPTANCE', N'status', N'Status', N'Trạng thái', N'STRING', N'COUNT', 1, 1, 8),

 (N'INCIDENT', N'projectCode', N'ProjectCode', N'Mã dự án', N'STRING', N'COUNT,COUNT_DISTINCT', 1, 1, 1),
 (N'INCIDENT', N'incidentNo', N'IncidentNo', N'Số sự cố', N'STRING', N'COUNT', 1, 1, 2),
 (N'INCIDENT', N'incidentDate', N'IncidentDate', N'Ngày xảy ra', N'DATE', N'MIN,MAX,COUNT', 1, 1, 3),
 (N'INCIDENT', N'incidentType', N'IncidentType', N'Loại sự cố', N'STRING', N'COUNT', 1, 1, 4),
 (N'INCIDENT', N'severity', N'Severity', N'Mức độ', N'STRING', N'COUNT', 1, 1, 5),
 (N'INCIDENT', N'injuredCount', N'InjuredCount', N'Số người bị thương', N'NUMBER', N'SUM,AVG,MIN,MAX,COUNT', 1, 0, 6),
 (N'INCIDENT', N'status', N'Status', N'Trạng thái', N'STRING', N'COUNT', 1, 1, 7);

MERGE rpt.DataSourceField AS t
USING (SELECT d.Id AS DataSourceId, f.* FROM @f f JOIN rpt.DataSource d ON d.SourceCode = f.SourceCode) AS s
ON t.DataSourceId = s.DataSourceId AND t.FieldCode = s.FieldCode
WHEN MATCHED THEN UPDATE SET ColumnName = s.ColumnName, DisplayName = s.DisplayName, DataType = s.DataType, IsFilterable = s.Filterable,
    IsGroupable = s.Groupable, AllowedAggregates = s.Aggs, SortOrder = s.SortOrder
WHEN NOT MATCHED THEN INSERT (DataSourceId, FieldCode, ColumnName, DisplayName, DataType, IsFilterable, IsGroupable, AllowedAggregates, SortOrder)
    VALUES (s.DataSourceId, s.FieldCode, s.ColumnName, s.DisplayName, s.DataType, s.Filterable, s.Groupable, s.Aggs, s.SortOrder);
GO

-- ---------------------------------------------------------------- read-only principal for report queries
IF USER_ID(N'conbase_report_reader') IS NULL CREATE USER conbase_report_reader WITHOUT LOGIN;
GO
DECLARE @sql nvarchar(max) = N'';
SELECT @sql += N'GRANT SELECT ON ' + QUOTENAME(SCHEMA_NAME(v.schema_id)) + N'.' + QUOTENAME(v.name) + N' TO conbase_report_reader;' + CHAR(10)
FROM sys.views v WHERE SCHEMA_NAME(v.schema_id) = N'rpt' AND v.name LIKE N'vw[_]%';
EXEC sys.sp_executesql @sql;
GO

IF COL_LENGTH(N'rpt.Report', N'VisualJson') IS NULL
    ALTER TABLE rpt.Report ADD VisualJson nvarchar(max) NULL;
GO

-- ---------------------------------------------------------------- AI
IF COL_LENGTH(N'ai.Provider', N'InputCostPerMTok') IS NULL
    ALTER TABLE ai.Provider ADD InputCostPerMTok decimal(19,4) NULL, OutputCostPerMTok decimal(19,4) NULL;
GO
IF COL_LENGTH(N'ai.ActionProposal', N'ExecutedAt') IS NULL
    ALTER TABLE ai.ActionProposal ADD ExecutedAt datetime2(3) NULL, ResultJson nvarchar(max) NULL, Title nvarchar(255) NULL, UserId bigint NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_Message_Conversation' AND object_id = OBJECT_ID(N'ai.Message'))
    CREATE NONCLUSTERED INDEX IX_ai_Message_Conversation ON ai.Message (ConversationId, Id);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ai_UsageLog_TenantDate' AND object_id = OBJECT_ID(N'ai.UsageLog'))
    CREATE NONCLUSTERED INDEX IX_ai_UsageLog_TenantDate ON ai.UsageLog (TenantId, CreatedAt) INCLUDE (UserId, TokensIn, TokensOut, Cost);
GO
-- one active provider per tenant: the gateway always knows which one to call
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ai_Provider_Active' AND object_id = OBJECT_ID(N'ai.Provider'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_ai_Provider_Active ON ai.Provider (TenantId) WHERE IsActive = 1 AND IsDeleted = 0;
GO

-- ---------------------------------------------------------------- grants for existing system roles
INSERT core.RolePermission (TenantId, RoleId, PermissionId, CreatedBy)
SELECT r.TenantId, r.Id, p.Id, NULL
FROM core.Role r
JOIN (VALUES (N'DIRECTOR', N'ai.action.confirm'),
             (N'PROJECT_MANAGER', N'rpt.report.manage'), (N'PROJECT_MANAGER', N'rpt.dashboard.manage'),
             (N'ACCOUNTANT', N'rpt.report.manage'), (N'ACCOUNTANT', N'rpt.dashboard.manage'), (N'ACCOUNTANT', N'ai.assistant.use'),
             (N'PROCUREMENT', N'rpt.report.manage'), (N'PROCUREMENT', N'ai.assistant.use')) AS g(RoleCode, PermissionCode) ON g.RoleCode = r.RoleCode
JOIN core.Permission p ON p.PermissionCode = g.PermissionCode
WHERE r.IsSystem = 1 AND r.IsDeleted = 0
  AND NOT EXISTS (SELECT 1 FROM core.RolePermission x WHERE x.RoleId = r.Id AND x.PermissionId = p.Id);
GO

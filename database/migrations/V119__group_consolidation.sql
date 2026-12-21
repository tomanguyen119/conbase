-- V119 (Đợt 7 – D7-01, BAD-015): hợp nhất số liệu tập đoàn (chỉ đọc) và đánh dấu đối tác là công ty trong tập đoàn.
--  * core.Partner.LinkedCompanyId: đối tác này chính là một công ty của cùng tenant (kiểm cùng tenant ở GroupService). NULL mặc định – không điền
--    ngược dữ liệu cũ. Báo cáo hợp nhất dùng cột này để tách số "giao dịch nội bộ" (công nợ, doanh thu, chi phí giữa hai công ty cùng trong phạm vi
--    xem); số loại trừ được hiển thị riêng, không tự sinh bút toán loại trừ trong sổ cái.
--  * Báo cáo hợp nhất đọc đúng các view Report Studio từng công ty đang dùng (rpt.vw_ProjectLedger, rpt.vw_Receivable, rpt.vw_Payable) – không có
--    nguồn số liệu thứ hai. Ba view được NỐI THÊM cột PartnerId ở cuối (các cột cũ giữ nguyên tên và thứ tự) để nhận ra giao dịch nội bộ.
--  * Chỉ mục IX_core_Partner_LinkedCompanyId cho khóa ngoại (SchemaGuardTests: mọi cột FK có chỉ mục).
-- SQL Server 2014. Rollback: database/rollback/V119__group_consolidation.down.sql (từ chối khi đã có đối tác được gắn công ty).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'core.Partner', N'LinkedCompanyId') IS NULL
    ALTER TABLE core.Partner ADD LinkedCompanyId bigint NULL CONSTRAINT FK_core_Partner_LinkedCompanyId FOREIGN KEY REFERENCES core.Company (Id);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_Partner_LinkedCompanyId' AND object_id = OBJECT_ID(N'core.Partner'))
    CREATE NONCLUSTERED INDEX IX_core_Partner_LinkedCompanyId ON core.Partner (LinkedCompanyId) WHERE LinkedCompanyId IS NOT NULL;
GO
ALTER VIEW rpt.vw_ProjectLedger AS
SELECT l.TenantId, l.CompanyId, l.ProjectId, p.ProjectCode, p.ProjectName, l.Category, l.Stage, l.SourceType,
       cc.CostCode, cc.CostName, pt.PartnerName, l.EntryDate, YEAR(l.EntryDate) AS EntryYear, MONTH(l.EntryDate) AS EntryMonth,
       l.Amount, l.Description, l.PartnerId
FROM fin.ProjectLedger l
JOIN prj.Project p ON p.Id = l.ProjectId
LEFT JOIN est.CostCode cc ON cc.Id = l.CostCodeId
LEFT JOIN core.Partner pt ON pt.Id = l.PartnerId;
GO
ALTER VIEW rpt.vw_Payable AS
SELECT x.TenantId, x.CompanyId, x.ProjectId, p.ProjectCode, p.ProjectName, x.PayableNo, pt.PartnerName, c.ContractNo, x.SourceType,
       x.Amount, x.ScheduledAmount, x.PaidAmount, x.Amount - x.PaidAmount AS OpenAmount, x.DueDate, x.Status,
       CASE WHEN x.Status IN (N'OPEN', N'PARTIALLY_PAID') AND x.DueDate < CAST(SYSDATETIME() AS date)
            THEN DATEDIFF(day, x.DueDate, CAST(SYSDATETIME() AS date)) ELSE 0 END AS OverdueDays,
       x.PartnerId
FROM fin.Payable x
JOIN core.Partner pt ON pt.Id = x.PartnerId
LEFT JOIN prj.Project p ON p.Id = x.ProjectId
LEFT JOIN ctr.Contract c ON c.Id = x.ContractId
WHERE x.IsDeleted = 0;
GO
ALTER VIEW rpt.vw_Receivable AS
SELECT x.TenantId, x.CompanyId, x.ProjectId, p.ProjectCode, p.ProjectName, x.ReceivableNo, pt.PartnerName, c.ContractNo, x.SourceType,
       x.Amount, x.ReceivedAmount, x.Amount - x.ReceivedAmount AS OpenAmount, x.DueDate, x.Status,
       CASE WHEN x.Status IN (N'OPEN', N'PARTIALLY_RECEIVED') AND x.DueDate < CAST(SYSDATETIME() AS date)
            THEN DATEDIFF(day, x.DueDate, CAST(SYSDATETIME() AS date)) ELSE 0 END AS OverdueDays,
       x.PartnerId
FROM fin.Receivable x
JOIN core.Partner pt ON pt.Id = x.PartnerId
LEFT JOIN prj.Project p ON p.Id = x.ProjectId
LEFT JOIN ctr.Contract c ON c.Id = x.ContractId
WHERE x.IsDeleted = 0;
GO

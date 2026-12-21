-- Rollback V119 (Đợt 7 – D7-01): bỏ core.Partner.LinkedCompanyId, trả ba view Report Studio về định nghĩa V007 (bỏ cột PartnerId nối thêm).
-- Từ chối (THROW) khi đã có đối tác được gắn công ty trong tập đoàn: gỡ cột làm mất đánh dấu giao dịch nội bộ người dùng đã nhập.
-- Guard and changes are one batch (the THROW stops it). Run with the migration login: sqlcmd -b -I -i V119__group_consolidation.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF COL_LENGTH(N'core.Partner', N'LinkedCompanyId') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM core.Partner WHERE LinkedCompanyId IS NOT NULL)
        THROW 50119, N''V119 rollback refused: partners are linked to group companies (core.Partner.LinkedCompanyId).'', 1;');
BEGIN TRANSACTION;
EXEC (N'ALTER VIEW rpt.vw_ProjectLedger AS
SELECT l.TenantId, l.CompanyId, l.ProjectId, p.ProjectCode, p.ProjectName, l.Category, l.Stage, l.SourceType,
       cc.CostCode, cc.CostName, pt.PartnerName, l.EntryDate, YEAR(l.EntryDate) AS EntryYear, MONTH(l.EntryDate) AS EntryMonth,
       l.Amount, l.Description
FROM fin.ProjectLedger l
JOIN prj.Project p ON p.Id = l.ProjectId
LEFT JOIN est.CostCode cc ON cc.Id = l.CostCodeId
LEFT JOIN core.Partner pt ON pt.Id = l.PartnerId;');
EXEC (N'ALTER VIEW rpt.vw_Payable AS
SELECT x.TenantId, x.CompanyId, x.ProjectId, p.ProjectCode, p.ProjectName, x.PayableNo, pt.PartnerName, c.ContractNo, x.SourceType,
       x.Amount, x.ScheduledAmount, x.PaidAmount, x.Amount - x.PaidAmount AS OpenAmount, x.DueDate, x.Status,
       CASE WHEN x.Status IN (N''OPEN'', N''PARTIALLY_PAID'') AND x.DueDate < CAST(SYSDATETIME() AS date)
            THEN DATEDIFF(day, x.DueDate, CAST(SYSDATETIME() AS date)) ELSE 0 END AS OverdueDays
FROM fin.Payable x
JOIN core.Partner pt ON pt.Id = x.PartnerId
LEFT JOIN prj.Project p ON p.Id = x.ProjectId
LEFT JOIN ctr.Contract c ON c.Id = x.ContractId
WHERE x.IsDeleted = 0;');
EXEC (N'ALTER VIEW rpt.vw_Receivable AS
SELECT x.TenantId, x.CompanyId, x.ProjectId, p.ProjectCode, p.ProjectName, x.ReceivableNo, pt.PartnerName, c.ContractNo, x.SourceType,
       x.Amount, x.ReceivedAmount, x.Amount - x.ReceivedAmount AS OpenAmount, x.DueDate, x.Status,
       CASE WHEN x.Status IN (N''OPEN'', N''PARTIALLY_RECEIVED'') AND x.DueDate < CAST(SYSDATETIME() AS date)
            THEN DATEDIFF(day, x.DueDate, CAST(SYSDATETIME() AS date)) ELSE 0 END AS OverdueDays
FROM fin.Receivable x
JOIN core.Partner pt ON pt.Id = x.PartnerId
LEFT JOIN prj.Project p ON p.Id = x.ProjectId
LEFT JOIN ctr.Contract c ON c.Id = x.ContractId
WHERE x.IsDeleted = 0;');
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_Partner_LinkedCompanyId' AND object_id = OBJECT_ID(N'core.Partner'))
    DROP INDEX IX_core_Partner_LinkedCompanyId ON core.Partner;
IF OBJECT_ID(N'core.FK_core_Partner_LinkedCompanyId', N'F') IS NOT NULL ALTER TABLE core.Partner DROP CONSTRAINT FK_core_Partner_LinkedCompanyId;
IF COL_LENGTH(N'core.Partner', N'LinkedCompanyId') IS NOT NULL ALTER TABLE core.Partner DROP COLUMN LinkedCompanyId;
DELETE dbo.SchemaVersion WHERE Version = 119;
COMMIT;
GO

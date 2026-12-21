-- Rollback V112: bỏ chính sách chất lượng → nghiệm thu theo dự án (fin.ProjectCostPolicy.AcceptanceQualityRule).
-- Mất dữ liệu: lựa chọn OFF / WARN / BLOCK của từng dự án – đã có trong core.AuditLog (UPDATE fin.ProjectCostPolicy).
-- sqlcmd -b -I -i V112__acceptance_quality_policy.down.sql (bằng tài khoản migration).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'fin.CK_fin_ProjectCostPolicy_AcceptanceQualityRule', N'C') IS NOT NULL
    ALTER TABLE fin.ProjectCostPolicy DROP CONSTRAINT CK_fin_ProjectCostPolicy_AcceptanceQualityRule;
IF OBJECT_ID(N'fin.DF_fin_ProjectCostPolicy_AcceptanceQualityRule', N'D') IS NOT NULL
    ALTER TABLE fin.ProjectCostPolicy DROP CONSTRAINT DF_fin_ProjectCostPolicy_AcceptanceQualityRule;
IF COL_LENGTH(N'fin.ProjectCostPolicy', N'AcceptanceQualityRule') IS NOT NULL
    ALTER TABLE fin.ProjectCostPolicy DROP COLUMN AcceptanceQualityRule;
GO
DELETE dbo.SchemaVersion WHERE Version = 112;
GO

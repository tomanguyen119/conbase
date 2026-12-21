-- Rollback V102: bỏ cột lý do / cờ vượt khối lượng hiện trường của biên bản nghiệm thu và chính sách theo dự án.
-- Mất dữ liệu: lý do vượt đã nhập (OverSiteReason) – đã có trong core.AuditLog (CREATE / UPDATE của acp.Acceptance).
-- sqlcmd -b -I -i V102__acceptance_site_quantity_guard.down.sql (bằng tài khoản migration).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'fin.CK_fin_ProjectCostPolicy_AcceptanceOverSiteRule', N'C') IS NOT NULL
    ALTER TABLE fin.ProjectCostPolicy DROP CONSTRAINT CK_fin_ProjectCostPolicy_AcceptanceOverSiteRule;
IF OBJECT_ID(N'fin.DF_fin_ProjectCostPolicy_AcceptanceOverSiteRule', N'D') IS NOT NULL
    ALTER TABLE fin.ProjectCostPolicy DROP CONSTRAINT DF_fin_ProjectCostPolicy_AcceptanceOverSiteRule;
IF COL_LENGTH(N'fin.ProjectCostPolicy', N'AcceptanceOverSiteRule') IS NOT NULL
    ALTER TABLE fin.ProjectCostPolicy DROP COLUMN AcceptanceOverSiteRule;
IF OBJECT_ID(N'acp.DF_acp_Acceptance_OverSiteQuantity', N'D') IS NOT NULL
    ALTER TABLE acp.Acceptance DROP CONSTRAINT DF_acp_Acceptance_OverSiteQuantity;
IF COL_LENGTH(N'acp.Acceptance', N'OverSiteQuantity') IS NOT NULL
    ALTER TABLE acp.Acceptance DROP COLUMN OverSiteQuantity;
IF COL_LENGTH(N'acp.Acceptance', N'OverSiteReason') IS NOT NULL
    ALTER TABLE acp.Acceptance DROP COLUMN OverSiteReason;
GO
DELETE dbo.SchemaVersion WHERE Version = 102;
GO

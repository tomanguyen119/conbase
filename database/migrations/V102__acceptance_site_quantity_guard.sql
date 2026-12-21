-- V102 (Đợt 1 – D1-02): chốt chặn nghiệm thu theo khối lượng hiện trường đã xác nhận (M-08 / Q2).
--   acp.Acceptance.OverSiteReason   – lý do nghiệm thu vượt khối lượng hiện trường đã xác nhận (ops.ProgressEntry VERIFIED) do người lập nhập;
--   acp.Acceptance.OverSiteQuantity – 1 khi biên bản có hạng mục vượt khối lượng hiện trường (tính lại khi lưu / trình / duyệt);
--                                     quy trình duyệt đọc được qua trường điều kiện "overSiteQuantity" (YES / NO).
--   fin.ProjectCostPolicy.AcceptanceOverSiteRule – theo dự án: BLOCK (mặc định, chặn) | SECOND_APPROVER (cho vượt khi có lý do và
--                                     ít nhất 2 người duyệt khác người lập).
-- Không đổi dữ liệu cũ: mọi biên bản cũ OverSiteQuantity = 0, mọi dự án BLOCK.
-- Rollback: database/rollback/V102__acceptance_site_quantity_guard.down.sql.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'acp.Acceptance', N'OverSiteReason') IS NULL
    ALTER TABLE acp.Acceptance ADD OverSiteReason nvarchar(1000) NULL;
IF COL_LENGTH(N'acp.Acceptance', N'OverSiteQuantity') IS NULL
    ALTER TABLE acp.Acceptance ADD OverSiteQuantity bit NOT NULL CONSTRAINT DF_acp_Acceptance_OverSiteQuantity DEFAULT (0);
IF COL_LENGTH(N'fin.ProjectCostPolicy', N'AcceptanceOverSiteRule') IS NULL
    ALTER TABLE fin.ProjectCostPolicy ADD AcceptanceOverSiteRule nvarchar(20) NOT NULL
        CONSTRAINT DF_fin_ProjectCostPolicy_AcceptanceOverSiteRule DEFAULT (N'BLOCK');
GO
IF OBJECT_ID(N'fin.CK_fin_ProjectCostPolicy_AcceptanceOverSiteRule', N'C') IS NULL
    ALTER TABLE fin.ProjectCostPolicy ADD CONSTRAINT CK_fin_ProjectCostPolicy_AcceptanceOverSiteRule
        CHECK (AcceptanceOverSiteRule IN (N'BLOCK', N'SECOND_APPROVER'));
GO

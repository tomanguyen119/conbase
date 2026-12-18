-- Rollback V099: đưa IX_wf_WorkflowTask_InstanceId / IX_wf_WorkflowHistory_InstanceId về chỉ mục một cột (InstanceId) như V003 và bỏ
-- IX_prj_WbsItem_ProjectId, IX_tnd_BidEvaluation_Package,
-- IX_fin_BudgetLine_Budget, IX_acp_AcceptanceLine_Acceptance, IX_ctr_ContractAdjustment_Contract, IX_pur_PurchaseRequestLine_Pr;
-- IX_acp_Acceptance_ContractId, IX_tnd_TenderPackage_OpportunityId bỏ INCLUDE (như V003); IX_est_BoqItem_Sheet bỏ INCLUDE (như V075). Không đụng dữ liệu.
-- Lưu ý: sau rollback, duyệt đồng thời nhiều phiếu có thể lại gặp deadlock (xem V099).
-- Chạy bằng tài khoản migration: sqlcmd -b -I -i V099__concurrency_covering_indexes.down.sql, rồi DELETE dbo.SchemaVersion WHERE Version = 99.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
CREATE NONCLUSTERED INDEX IX_wf_WorkflowTask_InstanceId ON wf.WorkflowTask (InstanceId) WITH (DROP_EXISTING = ON);
GO
CREATE NONCLUSTERED INDEX IX_wf_WorkflowHistory_InstanceId ON wf.WorkflowHistory (InstanceId) WITH (DROP_EXISTING = ON);
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_WbsItem_ProjectId' AND object_id = OBJECT_ID(N'prj.WbsItem')) DROP INDEX IX_prj_WbsItem_ProjectId ON prj.WbsItem;
GO
CREATE NONCLUSTERED INDEX IX_est_BoqItem_Sheet ON est.BoqItem (BoqId, SortOrder, Id) WITH (DROP_EXISTING = ON);
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_tnd_BidEvaluation_Package' AND object_id = OBJECT_ID(N'tnd.BidEvaluation')) DROP INDEX IX_tnd_BidEvaluation_Package ON tnd.BidEvaluation;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_BudgetLine_Budget' AND object_id = OBJECT_ID(N'fin.BudgetLine')) DROP INDEX IX_fin_BudgetLine_Budget ON fin.BudgetLine;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_acp_AcceptanceLine_Acceptance' AND object_id = OBJECT_ID(N'acp.AcceptanceLine')) DROP INDEX IX_acp_AcceptanceLine_Acceptance ON acp.AcceptanceLine;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_ContractAdjustment_Contract' AND object_id = OBJECT_ID(N'ctr.ContractAdjustment')) DROP INDEX IX_ctr_ContractAdjustment_Contract ON ctr.ContractAdjustment;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_PurchaseRequestLine_Pr' AND object_id = OBJECT_ID(N'pur.PurchaseRequestLine')) DROP INDEX IX_pur_PurchaseRequestLine_Pr ON pur.PurchaseRequestLine;
GO
CREATE NONCLUSTERED INDEX IX_acp_Acceptance_ContractId ON acp.Acceptance (ContractId) WITH (DROP_EXISTING = ON);
GO
CREATE NONCLUSTERED INDEX IX_tnd_TenderPackage_OpportunityId ON tnd.TenderPackage (OpportunityId) WITH (DROP_EXISTING = ON);
GO

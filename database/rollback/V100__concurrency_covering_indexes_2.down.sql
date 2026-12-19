-- Rollback V100: bỏ các chỉ mục bao phủ đợt 2. Không đụng dữ liệu. Sau rollback, thao tác đồng thời nhiều dự án có thể lại gặp deadlock (xem V100).
-- Chạy bằng tài khoản migration: sqlcmd -b -I -i V100__concurrency_covering_indexes_2.down.sql, rồi DELETE dbo.SchemaVersion WHERE Version = 100.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_Budget_Project' AND object_id = OBJECT_ID(N'fin.Budget')) DROP INDEX IX_fin_Budget_Project ON fin.Budget;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_ContractLine_Contract' AND object_id = OBJECT_ID(N'ctr.ContractLine')) DROP INDEX IX_ctr_ContractLine_Contract ON ctr.ContractLine;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_PaymentPlanLine_Plan' AND object_id = OBJECT_ID(N'pay.PaymentPlanLine')) DROP INDEX IX_pay_PaymentPlanLine_Plan ON pay.PaymentPlanLine;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_TimeEntry_Sheet' AND object_id = OBJECT_ID(N'prj.TimeEntry')) DROP INDEX IX_prj_TimeEntry_Sheet ON prj.TimeEntry;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_Delivery_Po' AND object_id = OBJECT_ID(N'pur.Delivery')) DROP INDEX IX_pur_Delivery_Po ON pur.Delivery;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ops_ProgressEntry_Project' AND object_id = OBJECT_ID(N'ops.ProgressEntry')) DROP INDEX IX_ops_ProgressEntry_Project ON ops.ProgressEntry;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sub_WorkPackage_Project' AND object_id = OBJECT_ID(N'sub.WorkPackage')) DROP INDEX IX_sub_WorkPackage_Project ON sub.WorkPackage;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sub_WorkPackageItem_Boq' AND object_id = OBJECT_ID(N'sub.WorkPackageItem')) DROP INDEX IX_sub_WorkPackageItem_Boq ON sub.WorkPackageItem;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_RfqAward_Rfq' AND object_id = OBJECT_ID(N'pur.RfqAward')) DROP INDEX IX_pur_RfqAward_Rfq ON pur.RfqAward;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_PurchaseOrderLine_Po' AND object_id = OBJECT_ID(N'pur.PurchaseOrderLine')) DROP INDEX IX_pur_PurchaseOrderLine_Po ON pur.PurchaseOrderLine;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_PurchaseOrderLine_PrLine' AND object_id = OBJECT_ID(N'pur.PurchaseOrderLine')) DROP INDEX IX_pur_PurchaseOrderLine_PrLine ON pur.PurchaseOrderLine;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_DeliveryLine_PoLine' AND object_id = OBJECT_ID(N'pur.DeliveryLine')) DROP INDEX IX_pur_DeliveryLine_PoLine ON pur.DeliveryLine;
GO

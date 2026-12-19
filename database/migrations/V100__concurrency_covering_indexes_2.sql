-- V100: đợt 2 chỉ mục bao phủ chống deadlock (mô phỏng 10 dự án lần 6, sau V099). Chỉ thêm chỉ mục, không đổi dữ liệu.
-- Cùng một kiểu lỗi như V099: bảng con nhỏ được đọc / khóa / tính tổng theo khóa cha mà chỉ mục không bao cột đọc → SQL Server quét PK,
-- chạm dòng đang khóa X của chứng từ khác (dự án khác) → deadlock 1205 → HTTP 500.
--   fin.Budget theo ProjectId: HasOpenDraftAsync (UPDLOCK, HOLDLOCK) + MakeCurrentAsync khi lập / duyệt ngân sách nhiều dự án cùng lúc.
--   ctr.ContractLine theo ContractId: phần điều chỉnh hợp đồng khi lưu nghiệm thu (SUM(ContractQuantity × UnitPrice)).
--   pay.PaymentPlanLine theo PlanId: tổng kế hoạch chi (RecalcPlanAsync).
--   prj.TimeEntry theo TimesheetId: tổng giờ bảng chấm công.
--   pur.Delivery theo PoId: tự đóng đợt giao đã nhận đủ (CloseFulfilledAsync).
--   sub.WorkPackage theo ProjectId: lập gói thầu phụ khóa phạm vi gói của dự án (UPDLOCK, HOLDLOCK) – chỉ có chỉ mục duy nhất có lọc (IsDeleted = 0)
--   nên COUNT(*) quét PK.
--   ops.ProgressEntry theo dự án: tiến độ đã xác nhận mới nhất theo WBS (LatestVerifiedAsync) khi xác nhận tiến độ.
-- (Kèm theo trong mã: FORCESEEK cho cây WBS và vân tay BOQ; INSERT…SELECT sao chép BOQ / bộ giá dùng OPTION (LOOP JOIN) để kiểm tra khóa ngoại
--  bằng seek; cập nhật trạng thái đề nghị mua khóa các đề nghị theo thứ tự Id trước; ghi sổ phiếu nhập theo đơn hàng khóa đầu đơn hàng
--  trước dòng, cùng thứ tự với lập đợt giao hàng.)
-- Rollback: database/rollback/V100__concurrency_covering_indexes_2.down.sql.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_Budget_Project' AND object_id = OBJECT_ID(N'fin.Budget'))
CREATE NONCLUSTERED INDEX IX_fin_Budget_Project ON fin.Budget (ProjectId, Id) INCLUDE (IsDeleted, Status, IsCurrent, VersionNo);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_ContractLine_Contract' AND object_id = OBJECT_ID(N'ctr.ContractLine'))
CREATE NONCLUSTERED INDEX IX_ctr_ContractLine_Contract ON ctr.ContractLine (ContractId, Id) INCLUDE (ContractQuantity, UnitPrice);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pay_PaymentPlanLine_Plan' AND object_id = OBJECT_ID(N'pay.PaymentPlanLine'))
CREATE NONCLUSTERED INDEX IX_pay_PaymentPlanLine_Plan ON pay.PaymentPlanLine (PlanId, Id) INCLUDE (ProposedAmount, ApprovedAmount, Status);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_TimeEntry_Sheet' AND object_id = OBJECT_ID(N'prj.TimeEntry'))
CREATE NONCLUSTERED INDEX IX_prj_TimeEntry_Sheet ON prj.TimeEntry (TimesheetId, Id) INCLUDE (Hours);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_Delivery_Po' AND object_id = OBJECT_ID(N'pur.Delivery'))
CREATE NONCLUSTERED INDEX IX_pur_Delivery_Po ON pur.Delivery (PoId, Id) INCLUDE (Status, StockDocumentId);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ops_ProgressEntry_Project' AND object_id = OBJECT_ID(N'ops.ProgressEntry'))
CREATE NONCLUSTERED INDEX IX_ops_ProgressEntry_Project ON ops.ProgressEntry (ProjectId, WbsItemId, EntryDate, Id) INCLUDE (ProgressPercent, IsDeleted, Status);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sub_WorkPackage_Project' AND object_id = OBJECT_ID(N'sub.WorkPackage'))
CREATE NONCLUSTERED INDEX IX_sub_WorkPackage_Project ON sub.WorkPackage (ProjectId, Id);
GO
-- Mô phỏng lần 9: kiểm tra khối lượng BOQ còn lại khi lập gói thầu phụ (khóa theo hạng mục BOQ) và đề xuất trúng thầu RFQ
-- (đọc / kiểm tra đề xuất theo RFQ) quét khóa chính khi bảng nhỏ → khóa dải chạm gói / đề xuất của dự án khác.
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sub_WorkPackageItem_Boq' AND object_id = OBJECT_ID(N'sub.WorkPackageItem'))
CREATE NONCLUSTERED INDEX IX_sub_WorkPackageItem_Boq ON sub.WorkPackageItem (BoqItemId, Id) INCLUDE (WorkPackageId, Quantity);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_RfqAward_Rfq' AND object_id = OBJECT_ID(N'pur.RfqAward'))
CREATE NONCLUSTERED INDEX IX_pur_RfqAward_Rfq ON pur.RfqAward (RfqId, Id) INCLUDE (IsDeleted, Status, PartnerId);
GO
-- Mô phỏng lần 10: dòng đơn hàng luôn được đọc theo đơn (PoId) hoặc theo dòng đề nghị mua (PrLineId), số lượng đã lên kế hoạch giao theo
-- dòng đơn hàng – các chỉ mục cũ chỉ một cột nên với bảng nhỏ bộ tối ưu quét khóa chính, chạm dòng đang khóa X của đơn khác.
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_PurchaseOrderLine_Po' AND object_id = OBJECT_ID(N'pur.PurchaseOrderLine'))
CREATE NONCLUSTERED INDEX IX_pur_PurchaseOrderLine_Po ON pur.PurchaseOrderLine (PoId, Id) INCLUDE ([LineNo], MaterialId, UomId, Quantity, UnitPrice, VatRate, Amount, PrLineId, AwardLineId, BoqItemId, CostCodeId, ReceivedQuantity, ReturnedQuantity, InvoicedQuantity, BaseFactor, Description);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_PurchaseOrderLine_PrLine' AND object_id = OBJECT_ID(N'pur.PurchaseOrderLine'))
CREATE NONCLUSTERED INDEX IX_pur_PurchaseOrderLine_PrLine ON pur.PurchaseOrderLine (PrLineId, Id) INCLUDE (PoId, Quantity);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_DeliveryLine_PoLine' AND object_id = OBJECT_ID(N'pur.DeliveryLine'))
CREATE NONCLUSTERED INDEX IX_pur_DeliveryLine_PoLine ON pur.DeliveryLine (PoLineId, Id) INCLUDE (DeliveryId, PlannedQuantity);
GO

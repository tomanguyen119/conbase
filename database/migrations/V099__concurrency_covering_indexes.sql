-- V099: chỉ mục bao phủ chống deadlock khi nhiều người làm việc đồng thời (phát hiện khi mô phỏng 10 dự án song song). Chỉ đổi chỉ mục, không đổi dữ liệu.
-- (1) wf.WorkflowTask / wf.WorkflowHistory theo InstanceId:
--   Phát hiện khi mô phỏng toàn luồng (nhiều người duyệt cùng lúc các phiếu khác nhau): IX_*_InstanceId chỉ có khóa InstanceId nên với bảng nhỏ
--   SQL Server quét chỉ mục cụm; giao dịch duyệt (đã cập nhật nhiệm vụ của phiếu A) đọc danh sách nhiệm vụ phiếu A và chạm vào dòng đang khóa của
--   phiếu B (và ngược lại) → deadlock 1205 → HTTP 500. Với chỉ mục bao phủ, mỗi truy vấn chỉ tìm (seek) đúng các dòng của phiếu mình.
--   Cột bao phủ = các cột mà WorkflowRepository đọc theo InstanceId (TaskSelect, chi tiết phiếu, kiểm tra người tham gia, lịch sử).
-- (2) prj.WbsItem theo ProjectId: WbsRowsAsync(forUpdate) đọc WBS của một dự án với UPDLOCK, HOLDLOCK (khóa phạm vi) để tính lại tỷ trọng/tiến độ.
--   Chỉ mục duy nhất có ProjectId (UX_prj_WbsItem_1: ProjectId, WbsCode) không bao các cột đọc → quét PK, khóa phạm vi phủ WBS của mọi dự án →
--   cập nhật tiến độ dự án A và B cùng lúc deadlock (RangeS-U / X trên PK_prj_WbsItem). Chỉ mục mới (ProjectId, Id) bao phủ → khóa chỉ trong dự án.
-- (3) est.BoqItem theo BoqId: tính lại tổng BOQ (SUM(Amount) … WHERE BoqId AND ItemType <> SECTION) sau mỗi lần lưu bảng dự toán quét PK →
--   nhập BOQ theo lô của hai gói thầu cùng lúc deadlock (X trên PK_est_BoqItem). IX_est_BoqItem_Sheet (BoqId, SortOrder, Id) thêm INCLUDE (ItemType, Amount).
-- (4) tnd.BidEvaluation theo gói thầu: "thay thế đánh giá đã quyết định" (UPDATE … WHERE TenderPackageId AND Status) quét PK → đánh giá Bid/No-Bid
--   hai gói cùng lúc deadlock. Chỉ mục mới IX_tnd_BidEvaluation_Package (TenderPackageId, Status). (Khởi tạo bộ tiêu chí mặc định lần đầu được
--   tuần tự theo công ty trong mã ứng dụng – TenderIntelRepository.LockCriteriaAsync.)
-- (5) Phát hiện ở lần mô phỏng thứ 4 (sau khi sửa 1–4): các bảng dòng nhỏ được đọc/tính tổng theo khóa cha nhưng chỉ mục không bao cột đọc → quét PK
--   và chạm dòng đang khóa X của chứng từ khác → deadlock → HTTP 500:
--   fin.BudgetLine theo BudgetId (lấy dự toán vào ngân sách đồng thời nhiều dự án; tổng ngân sách = SUM(Amount); đọc dòng ngân sách);
--   acp.AcceptanceLine theo AcceptanceId và acp.Acceptance theo ContractId (lưu dòng nghiệm thu + tính phần điều chỉnh hợp đồng);
--   ctr.ContractAdjustment theo ContractId (SUM(Amount)); pur.PurchaseRequestLine theo PrId (cập nhật trạng thái đề nghị mua sau khi lập đơn hàng).
--   tnd.TenderPackage theo OpportunityId (ghi kết quả thầu: đã UPDATE gói thầu rồi đọc chi tiết cơ hội – danh sách gói của cơ hội – trong cùng giao dịch).
--   (Ngoài ra lệnh chụp phiên bản WBS đọc prj.WbsItem bằng FORCESEEK theo dự án – sửa trong WbsBuilderRepository.)
-- Rollback: database/rollback/V099__concurrency_covering_indexes.down.sql.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

CREATE NONCLUSTERED INDEX IX_wf_WorkflowTask_InstanceId ON wf.WorkflowTask (InstanceId, StepNo, Id)
    INCLUDE (TenantId, StepId, AssigneeUserId, DelegatedFromUserId, DueAt, ActedAt, Comment, Status, RowVersion, IsSuperseded)
    WITH (DROP_EXISTING = ON);
GO

CREATE NONCLUSTERED INDEX IX_wf_WorkflowHistory_InstanceId ON wf.WorkflowHistory (InstanceId, Id)
    INCLUDE (TenantId, TaskId, Action, ActorUserId, Comment, CreatedAt)
    WITH (DROP_EXISTING = ON);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_WbsItem_ProjectId' AND object_id = OBJECT_ID(N'prj.WbsItem'))
CREATE NONCLUSTERED INDEX IX_prj_WbsItem_ProjectId ON prj.WbsItem (ProjectId, Id)
    INCLUDE (ParentId, WbsCode, [Level], Weight, ProgressPercent, ActualStart, ActualEnd, Status);
GO

CREATE NONCLUSTERED INDEX IX_est_BoqItem_Sheet ON est.BoqItem (BoqId, SortOrder, Id) INCLUDE (ItemType, Amount) WITH (DROP_EXISTING = ON);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_tnd_BidEvaluation_Package' AND object_id = OBJECT_ID(N'tnd.BidEvaluation'))
CREATE NONCLUSTERED INDEX IX_tnd_BidEvaluation_Package ON tnd.BidEvaluation (TenderPackageId, Status);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_fin_BudgetLine_Budget' AND object_id = OBJECT_ID(N'fin.BudgetLine'))
CREATE NONCLUSTERED INDEX IX_fin_BudgetLine_Budget ON fin.BudgetLine (BudgetId, Id) INCLUDE (CostCodeId, WbsItemId, Description, Amount);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_acp_AcceptanceLine_Acceptance' AND object_id = OBJECT_ID(N'acp.AcceptanceLine'))
CREATE NONCLUSTERED INDEX IX_acp_AcceptanceLine_Acceptance ON acp.AcceptanceLine (AcceptanceId, Id)
    INCLUDE (BoqItemId, ContractLineId, CurrentQuantity, UnitPrice, Amount);
GO

CREATE NONCLUSTERED INDEX IX_acp_Acceptance_ContractId ON acp.Acceptance (ContractId) INCLUDE (IsDeleted, Status, AdjustmentAmount) WITH (DROP_EXISTING = ON);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ctr_ContractAdjustment_Contract' AND object_id = OBJECT_ID(N'ctr.ContractAdjustment'))
CREATE NONCLUSTERED INDEX IX_ctr_ContractAdjustment_Contract ON ctr.ContractAdjustment (ContractId) INCLUDE (Amount);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_pur_PurchaseRequestLine_Pr' AND object_id = OBJECT_ID(N'pur.PurchaseRequestLine'))
CREATE NONCLUSTERED INDEX IX_pur_PurchaseRequestLine_Pr ON pur.PurchaseRequestLine (PrId, Id) INCLUDE (Quantity, OrderedQuantity);
GO

CREATE NONCLUSTERED INDEX IX_tnd_TenderPackage_OpportunityId ON tnd.TenderPackage (OpportunityId)
    INCLUDE (PackageCode, PackageName, BidPrice, Status, IsDeleted) WITH (DROP_EXISTING = ON);
GO

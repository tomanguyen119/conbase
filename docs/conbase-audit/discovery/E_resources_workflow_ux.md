# E – Vật tư/Thiết bị/Nguồn lực · Workflow & Data flow · UX/UI
Agent 07 (Material, equipment & resource) · Agent 08 (Workflow, data flow & process intelligence) · Agent 10 (ERP UX/UI & business process guide)

Phạm vi: rà soát READ-ONLY trên mã nguồn thực tế (`src/`, `database/migrations/`, `web/src/`, `tests/`). Không sửa file, không chạy ứng dụng/DB. Mọi kết luận có trích dẫn file:dòng; điểm chưa chắc chắn ghi "cần xác minh".

Quy ước trạng thái: **CÓ ĐỦ** / **MỘT PHẦN** / **CHƯA CÓ**.

---

## A. VẬT TƯ – THIẾT BỊ – NGUỒN LỰC (Agent 07)

### A1. Vật tư & kho

| # | Hạng mục | Trạng thái | Bằng chứng | Khoảng trống |
|---|---|---|---|---|
| 1 | Danh mục vật tư (category/group/brand/manufacturer) | CÓ ĐỦ | `src/Conbase.Application/Materials/Materials.cs:10-66,112-465`; bảng `mat.*` `database/migrations/V002__tables.sql:1243-1418` | – |
| 2 | Mã chuẩn / hệ phân loại | CÓ ĐỦ | `MaterialCodeDto`, `ClassificationSystemDto` `Materials.cs:15,34`; `AddCodeAsync/VerifyCodeAsync` `Materials.cs:211-265`; V101 `material_key_446` | – |
| 3 | Quy cách / thông số kỹ thuật | MỘT PHẦN | `mat.Material.Specification`, `TechnicalSpecification` `V002__tables.sql:1340,1346` | Chỉ là text tự do, không có thuộc tính có cấu trúc (mác, cấp bền…). |
| 4 | Chứng chỉ CO/CQ/thí nghiệm | MỘT PHẦN (chỉ DB) | Bảng `mat.Certificate` `V002__tables.sql:1399-1416` | Không có service/API/UI nào dùng bảng (grep `Certificate` trong `src/Conbase.Application` = 0 kết quả). Không gắn CO/CQ vào phiếu nhập. |
| 5 | ĐVT + quy đổi | CÓ ĐỦ | `UomConverter.cs:17-30` (cặp metric → quy đổi riêng vật tư → quy đổi tenant); `CreateConversionAsync` `Materials.cs:402`; dùng trong PO/nhập kho `Inventory.cs:719` | – |
| 6 | Kho (trung tâm / công trình / chi nhánh) | CÓ ĐỦ | `CK_inv_Warehouse_WarehouseType` (CENTRAL/SITE/BRANCH), kho SITE bắt buộc dự án `V002__tables.sql:2207-2209`; đóng kho có kiểm tra tồn/nháp/kiểm kê `Inventory.cs:304-318` | – |
| 7 | Yêu cầu cấp vật tư từ công trường (đề nghị xuất kho) | CHƯA CÓ | `StockDocType` chỉ có RECEIPT/ISSUE/TRANSFER/ADJUSTMENT/RETURN/DAMAGE `src/Conbase.Domain/Operations.cs:11-32`; menu "Phiếu yêu cầu vật tư" thực chất là đề nghị **mua** (`web/src/layouts/navigation.ts:58` → `/purchase-requests`) | Không có chứng từ "đề nghị cấp vật tư" (site → kho) có duyệt; phiếu xuất lập trực tiếp bởi người có quyền `inv.stock.post`. Cột `inv.StockBalance.ReservedQuantity` (`V002:2326`) không được code nào ghi → không giữ chỗ tồn. |
| 8 | Đề nghị mua hàng (PR) | CÓ ĐỦ | `PurchaseRequests.cs` + `PurchaseRequestHandler` (workflow) `DependencyInjection.cs:101`; kiểm tra tồn/đang đặt/đang đề nghị trước khi mua `PrStockCheckRepository.cs:9-30` | PR gắn BOQ item + cost code (`PurchaseRequests.cs:29`) nhưng **không gắn WBS**. |
| 9 | Nhập kho theo PO / đợt giao | CÓ ĐỦ | `CreateReceiptFromPoAsync` `Inventory.cs:420-452`; khóa dòng PO + cộng `ReceivedQuantity` có điều kiện `InventoryRepository.cs:463-480`; biên bản sai lệch `ReceiptDiscrepancies.cs` | Xem BUG-01 (QC). |
| 10 | Xuất kho cho dự án | CÓ ĐỦ | `ValidateDocAsync` `Inventory.cs:674-694` (bắt buộc dự án, kho công trình chỉ xuất cho dự án của kho, WBS phải thuộc dự án); ghi sổ chi phí dự án INCURRED `Inventory.cs:572-578` | WBS chỉ ở **đầu phiếu** (`StockDocInput.WbsItemId`), không theo dòng; WBS và cost code đều không bắt buộc. |
| 11 | Chuyển kho | CÓ ĐỦ | TRANSFER_OUT tự sinh + ghi sổ TRANSFER_IN cùng giá trị `Inventory.cs:587-601` | Xem BUG-05 (deadlock hai chiều). |
| 12 | Kiểm kê | CÓ ĐỦ | Đóng băng kho khi COUNTING/PENDING_APPROVAL `InventoryRepository.cs:11`; trình duyệt STOCK_COUNT, duyệt mới ghi ADJUSTMENT `Inventory.cs:1076-1100,1103-1146`; V098 bổ sung trạng thái | Kho bị khóa nhập/xuất suốt thời gian chờ duyệt (xem BUG-06). |
| 13 | Hao hụt / hư hỏng | MỘT PHẦN | Phiếu DAMAGE tính vào chi phí dự án nếu là kho công trình `Inventory.cs:679-682`, `Operations.cs:26` | Không có định mức hao hụt cho phép theo vật tư; chỉ có cảnh báo AI "xuất vượt định mức dự toán >10%" `CostIntelligence.cs:107,411-422`. |
| 14 | Tồn kho theo dự án | CÓ ĐỦ | `BalanceQuery.ProjectId` `Inventory.cs:57-63`; tab "Kho" trong dự án `web/src/modules/projects/projectTabs.ts:18`; thẻ kho, tổng hợp N-X-T, đối soát sổ kho vs tồn `Inventory.cs:1027-1053` | Kho trung tâm không phân bổ tồn theo dự án (không có reservation). |
| 15 | Lô / hạn dùng / serial | CÓ ĐỦ | `inv.Lot`, `inv.Serial`, V071; `ValidateSerialsAsync` `Inventory.cs:800-880` | – |
| 16 | Tồn tối thiểu / đặt lại | MỘT PHẦN | `SetMinLevelAsync` `Inventory.cs:321-333`; sự kiện `Inventory.BelowMinimum` `AiOsModels.cs` (catalogue) | Chỉ phát sự kiện cho AI OS, không tự sinh PR. |

**Đồng thời – hai người xuất cùng một tồn (yêu cầu kiểm tra riêng): CÓ ĐỦ**
- `PostDocAsync` chạy trong 1 transaction, khóa đầu phiếu `UPDLOCK,ROWLOCK` và kiểm tra lại trạng thái DRAFT (`Inventory.cs:488-512`, `InventoryRepository.cs:263-267`).
- `PostLinesAsync` khóa **dòng kho** `WITH (UPDLOCK, ROWLOCK)` trước mọi dòng (`Inventory.cs:518`, `InventoryRepository.cs:47-52`) → mọi ghi sổ vào cùng một kho được tuần tự hóa.
- Đọc tồn bằng `UPDLOCK, HOLDLOCK` (`InventoryRepository.cs:494-498`), kiểm tra `qty > onHand → INSUFFICIENT_STOCK` dưới khóa (`Inventory.cs:547-549`).
- Chốt chặn DB: `CK_inv_StockBalance_1 CHECK (Quantity >= 0)` (`V002__tables.sql:2325`), unique `(WarehouseId, MaterialId, LotId)` (`V003__constraints.sql:1187`). `SaveBalanceAsync` là nơi ghi duy nhất vào `inv.StockBalance` (`InventoryRepository.cs:505-516`).
- Kiểm tra tồn ở bước lập nháp chỉ là "early feedback" (`Inventory.cs:784-793`); kiểm tra quyết định nằm ở bước ghi sổ → kịch bản 2 phiếu nháp cùng xuất 10/10 tấn: phiếu thứ 2 bị từ chối INSUFFICIENT_STOCK. Đúng nghiệp vụ.
- Deadlock (1205) được middleware trả 503 `DB_DEADLOCK` có phân biệt đã/chưa commit (`src/Conbase.Api/Infrastructure/Middleware.cs:31-43`).
- **Khoảng trống kiểm thử:** không có integration test xuất kho đồng thời (chỉ có test tuần tự `tests/Conbase.Tests/Integration/OperationsTests.cs:175`; các test `Task.WhenAll` tồn tại cho workflow/finance nhưng không cho kho).

### A2. Thiết bị

| # | Hạng mục | Trạng thái | Bằng chứng | Khoảng trống |
|---|---|---|---|---|
| 1 | Danh mục thiết bị | CÓ ĐỦ | `eqp.Equipment` `V002__tables.sql:2718-2749` (MACHINE/VEHICLE/TOOL, OWNED/RENTED/LEASED); `Equipment.cs:243-300` | – |
| 2 | Liên kết tài sản cố định | CÓ ĐỦ | eqp.Equipment đóng vai sổ TSCĐ: chuyển kho, kiểm kê (`AssetCounts.cs`), thanh lý (`Equipment.cs:325-365`), khấu hao → GL (`GlModel.cs:187`) | Không có module TSCĐ riêng cho tài sản phi thiết bị (văn phòng…) – mọi tài sản phải khai như "thiết bị". |
| 3 | Lịch điều động | MỘT PHẦN | `AssignAsync` `Equipment.cs:390-410`; `ReturnAsync` `412-436` | Không có lịch/kế hoạch: trạng thái `PLANNED` của `eqp.Assignment` (`V002:2766`) không bao giờ được dùng – insert luôn `ACTIVE` (`EquipmentRepository.cs:275-277`). Điều động với `FromDate` tương lai (≤366 ngày, `Equipment.cs:397`) chuyển máy sang IN_USE **ngay hôm nay** → máy bị khóa trước ngày điều động. Không có biểu đồ khả dụng/xung đột. |
| 4 | Bảo dưỡng | MỘT PHẦN | `PlanMaintenanceAsync/CompleteMaintenanceAsync/CancelMaintenanceAsync` `Equipment.cs:457-506` | Không lập lịch theo giờ máy/km; hoàn thành bảo dưỡng không đổi `Condition`; **chi phí bảo dưỡng (`Cost`) không ghi sổ chi phí dự án/GL** (không có lời gọi `ledger` trong `CompleteMaintenanceAsync` 473-490). |
| 5 | Nhiên liệu | MỘT PHẦN | `UsageLog.FuelLiters` `V002:2804`; chi phí FUEL nhập riêng `OperatingCost` `V002:2840` | Lít nhiên liệu không được định giá; tiền nhiên liệu phải nhập tay lần nữa (xem trùng nhập D3). |
| 6 | Giờ máy | CÓ ĐỦ | `LogUsageAsync` `Equipment.cs:438-455` (0–24h, 1 bản ghi/ngày/dự án, unique `UX_eqp_UsageLog_1` `V003:1448`) | Không có định mức giờ/ca máy để so sánh. |
| 7 | Chi phí sử dụng máy | MỘT PHẦN | `AddCostAsync` → ledger INCURRED `Equipment.cs:508-528` | `Assignment.DailyRate` được nhập nhưng **không bao giờ được tính tiền** (chỉ insert/select: `EquipmentRepository.cs:72,275`; không có phép tính nào). Chi phí máy ghi sổ không có CostCode/WBS (`LedgerPosting(..., null, null, ...)` `Equipment.cs:523`). |
| 8 | Khấu hao | CÓ ĐỦ | `Depreciation.cs` – chạy theo kỳ, chia cho dự án theo số ngày điều động (`Depreciation.cs:11-17,68-70`), khóa chống chạy trùng | – |
| 9 | Thiết bị thuê ↔ hợp đồng thuê | CHƯA CÓ liên kết | Menu "Hợp đồng thuê thiết bị" `navigation.ts:73` là `ctr.Contract` loại thuê; không có cột `EquipmentId` nào trong bảng `ctr.*` (grep migrations) | Không liên kết hợp đồng thuê ↔ thiết bị ↔ chi phí RENTAL → rủi ro ghi trùng (D2). |

### A3. Nguồn lực (nhân công, tổ đội, ca, năng suất, định mức)

| # | Hạng mục | Trạng thái | Bằng chứng | Khoảng trống |
|---|---|---|---|---|
| 1 | Lao động | MỘT PHẦN | `core.HrEmployee` đồng bộ HrOnline `V008:32-60`; chi phí nhân công nhập theo lô kỳ `ImportLaborAsync` `Budgets.cs:450-475`; nhật ký công trường ghi số người theo nghề/đơn vị `ops.SiteDiaryManpower` `V002:2431-2444` | Không có danh bạ công nhân công trường, chấm công công nhân, đơn giá nhân công. Chi phí nhân công ghi sổ không CostCode/WBS (`Budgets.cs:468-469`). |
| 2 | Tổ đội | CHƯA CÓ | grep `crew/ToDoi` = 0 | – |
| 3 | Ca làm việc | CHƯA CÓ | "SHIFT" trong `WorkCalendar.cs:25` là chính sách dời ngày lễ, không phải ca | – |
| 4 | Phân bổ nguồn lực | MỘT PHẦN | Timesheet nhân viên văn phòng theo task (`V086` `prj.Timesheet/TimeEntry`, workflow TIMESHEET) | Timesheet không sinh chi phí (không có ledger trong `Timesheets.cs`); không có resource loading trên Gantt. |
| 5 | Năng suất | CHƯA CÓ | – | Không có KL thực hiện / công / giờ máy. |
| 6 | Định mức sử dụng | MỘT PHẦN | Thư viện định mức dự toán (`est-library/norm-sets` `navigation.ts:50`, `est.BoqItemResource` V077, `est.EstimateResource` V078); so sánh xuất thực tế vs dự toán `CostIntelligenceRepository.cs:131-154` | Chỉ là cảnh báo AI chạy định kỳ; không chặn/giới hạn xuất vượt định mức; chỉ so sánh dòng cùng ĐVT cơ sở. |

### A4. Liên kết WBS/CBS/tiến độ của tài nguyên

| Nguồn chi phí | CostCode (CBS) | WBS | Chịu chặn quyết toán/ngân sách | Bằng chứng |
|---|---|---|---|---|
| Phiếu kho (xuất/trả/hư hỏng/điều chỉnh) | theo dòng (tùy chọn) | đầu phiếu (tùy chọn) | Có (Blockable) | `Inventory.cs:572-578`, `CostAllocation.cs:30` |
| Chi phí máy | Không | Không | **Không** | `Equipment.cs:523`, `CostAllocation.cs:25-31` |
| Nhân công HrOnline | Không | Không | **Không** | `Budgets.cs:468`, `CostAllocation.cs:25-31` |
| Khấu hao | Không | Không (chia theo dự án) | Không | `CostAllocation.cs:21-23` |

Chi phí máy/nhân công/khấu hao chỉ có thể gắn WBS **sau** bằng phân bổ chi phí (V063/V069, `CostAllocationRules.SourceTypes` `CostAllocation.cs:21-23`), mặc định hiển thị "chưa phân bổ". Không có liên kết tài nguyên ↔ task Gantt (giờ máy/nhân công không gắn task).

---

## B. WORKFLOW & DATA FLOW (Agent 08)

### B1. Bộ máy phê duyệt (schema `wf`)

| Hạng mục | Trạng thái | Bằng chứng |
|---|---|---|
| Định nghĩa theo phạm vi project → branch → company → all, ưu tiên, ngưỡng giá trị | CÓ ĐỦ | `WorkflowService.cs:270-278,286-288` |
| Phiên bản định nghĩa ghim vào instance | CÓ ĐỦ | `WorkflowService.cs:290` (comment + `DefinitionId`) |
| Sơ đồ đồ thị (nhánh điều kiện, song song, join) | CÓ ĐỦ | V094/V095; `GraphRules.Route` `WorkflowService.cs:293-305`; `WorkflowGraph.cs` |
| Hành động: APPROVE / REJECT / RETURN / RETURN_PREVIOUS / DELEGATE / CANCEL; quorum | CÓ ĐỦ | `WorkflowService.cs:336-400`; `Constants.cs:55-65` |
| Kiểm soát người được thao tác | CÓ ĐỦ | chỉ assignee (`WorkflowService.cs:346,349`), cấm tự duyệt chứng từ mình trình (`352-353`), lý do bắt buộc khi trả lại (`340-341`), AllowReturn/AllowDelegate theo bước (`359-362,374`) |
| Đồng thời 2 người duyệt | CÓ ĐỦ | khóa instance rồi task, update có điều kiện rowversion → 409 TASK_CLOSED (`WorkflowService.cs:330-366`); test `tests/Conbase.Tests/Integration/WorkflowConcurrencyTests.cs` |
| SLA, nhắc, leo thang | CÓ ĐỦ | `WorkflowSlaMonitor` `src/Conbase.Infrastructure/Jobs/BackgroundJobs.cs:90-140` (tối đa 3 lần nhắc, leo thang 1 lần đến EscalateToRoleId) |
| Ủy quyền theo thời gian | CÓ ĐỦ | `DelegationInput` `WorkflowModels.cs:88`; menu `/delegations` |
| Mô phỏng tuyến duyệt | CÓ ĐỦ | `SimulationRequest` `WorkflowModels.cs:63-73`; `web/src/modules/workflow/SimulationDialog.tsx` |
| Hiệu ứng nghiệp vụ khi duyệt chạy trong cùng transaction | CÓ ĐỦ | `IWorkflowDocumentHandler` "Runs inside the workflow transaction" `WorkflowModels.cs:163-178` |
| Quy trình mặc định khi khởi tạo tenant | CHƯA CÓ | Không migration nào INSERT `wf.WorkflowDefinition` (chỉ V002/V003/V094 định nghĩa bảng); thiếu cấu hình → `NO_WORKFLOW` chặn trình duyệt `WorkflowService.cs:287-288` |

**Loại chứng từ đã nối vào phê duyệt (25 handler, `DependencyInjection.cs:36-279`):** PROJECT_ACTIVATION, PURCHASE_REQUEST, PURCHASE_ORDER, PAYMENT_PLAN, QUOTE_AWARD, CONTRACT, BUDGET, ACCEPTANCE, VARIATION, TENDER_PRICE, PAYMENT_CLAIM, FINAL_SETTLEMENT, CONTRACT_CLAIM, SUPPLIER_PAYMENT, CONTRACT_APPENDIX, EXPENSE_REQUEST, BOQ_MAPPING, COST_SETTLEMENT, ESTIMATE_VERSION, BID_FLOOR, BID_DECISION, COST_ESTIMATE, TIMESHEET, EXPORT_REQUEST, STOCK_COUNT.

**Khai báo nhưng không có handler:** `ESTIMATE_ADJUSTMENT` (`src/Conbase.Domain/Constants.cs:85,117`; nhãn UI `web/src/utils/labels.ts:27`) – admin tạo được định nghĩa nhưng không phân hệ nào trình loại này.

**Chứng từ quan trọng KHÔNG qua bộ máy phê duyệt** (dùng trạng thái riêng hoặc ghi sổ trực tiếp):

| Chứng từ | Cơ chế hiện tại | Bằng chứng | Rủi ro |
|---|---|---|---|
| Phiếu nhập/xuất/chuyển/trả/hủy kho | DRAFT→POSTED bởi người có `inv.stock.post`; người lập tự ghi sổ được | `Inventory.cs:402-512` | Không 4 mắt; xuất giá trị lớn không cần duyệt |
| Báo cáo tiến độ | DRAFT→SUBMITTED→VERIFIED/REJECTED, 4 mắt cứng | `Construction.cs:383-443` | Không cấu hình được tuyến duyệt; không có "trả lại" (REJECTED là kết thúc) |
| Nhật ký công trường | DRAFT→SUBMITTED→CONFIRMED / RETURN | `Construction.cs:547-590`, `CK_ops_SiteDiary_Status` | – |
| Kiểm tra chất lượng / NCR / an toàn / sự cố | DRAFT→DONE; NCR status | `Construction.cs:631-800` | Không ràng buộc với nghiệm thu |
| Điều động/thanh lý/chi phí thiết bị | Ghi trực tiếp | `Equipment.cs:325-528` | Thanh lý tài sản không cần duyệt |
| Kết quả thầu (WON/LOST) | Ghi trực tiếp | `Tenders.cs:221-238` | – |
| Hóa đơn AP/AR, phiếu thu/chi | Ngoài phạm vi agent này | – | – |

### B2. Event / outbox
- `core.OutboxMessage` chỉ dùng cho **e-mail** (`BackgroundJobs.cs:37-88`).
- `BusinessEventPublisher` ghi sự kiện trong cùng transaction nghiệp vụ (`src/Conbase.Infrastructure/Services/BusinessEventPublisher.cs:6-19`) nhưng chỉ phục vụ **AI OS** (agent/automation); catalogue tự ghi các sự kiện chưa phát (`AiOsModels.cs` – `Invoice.Uploaded`, `Invoice.MismatchDetected` Emitted=false).
- **Tích hợp giữa các phân hệ là gọi service đồng bộ trong cùng DB transaction** (ví dụ kho → `LedgerPoster.PostAtAsync` `Inventory.cs:582`; duyệt → handler). Rollback = rollback transaction. Ưu: nhất quán mạnh. Nhược: không có cơ chế bù/đồng bộ lại khi một phân hệ thay đổi sau đó (xem dữ liệu bản sao B4).
- Ngoại lệ bất đồng bộ: GL tự động đọc chứng từ nguồn mỗi 5 phút (`GlPostingScheduler` `BackgroundJobs.cs:258-300`, nguồn `GlSource` `GlModel.cs:182-205`); lỗi được log theo công ty, chứng từ lỗi hiện qua mã `GlIssueCode` (ROLE_MISSING, UNBALANCED, PERIOD_CLOSED…).

### B3. Ma trận tích hợp liên phân hệ

| Nguồn → Đích | Dữ liệu | Trigger | Cơ chế đồng bộ | Rollback / lỗi | Đánh giá |
|---|---|---|---|---|---|
| CRM → Gói thầu | OpportunityId, CĐT | Lập gói thầu có `OpportunityId` | Tham chiếu FK | – | CÓ |
| Gói thầu → CRM | Stage WON/LOST | `RecordResultAsync` | gọi `crm.CloseFromTenderAsync` cùng tx `Tenders.cs:232` | **Bỏ qua im lặng nếu cơ hội đã đóng** `Crm.cs:148-150` | MỘT PHẦN – BUG-03 |
| Gói thầu → Dự án | Dự án PLANNING, CĐT, cơ hội | `CreateProjectAsync` (chỉ khi WON) | tạo dự án + gắn gói + `ConvertedProjectId` cùng tx `Tenders.cs:243-260` | rollback tx; chống gắn 2 lần | CÓ ĐỦ |
| Gói thầu → Hợp đồng CĐT | TenderPackageId | Lập HĐ | Kiểm tra gói WON `Contracts.cs:564-568` | ValidationException | CÓ |
| Hợp đồng CĐT → Dự án | `Project.ContractValue` | Gắn HĐ / duyệt HĐ, phát sinh | UPDATE sao chép `ContractRepository.cs:170,179`; sửa dự án không ghi đè `Projects.cs:123` | – | CÓ (bản sao có kiểm soát) |
| Dự toán → Ngân sách | dòng (CostCode×WBS, tiền) | `FromEstimateAsync` (dự toán APPROVED, ngân sách DRAFT) | **Sao chép snapshot** `Budgets.cs:226-263` | rowversion; ESTIMATE_COST_CODE_MISSING | MỘT PHẦN – dự toán điều chỉnh sau không cảnh báo ngân sách lệch |
| WBS → CBS | Ma trận CostCode×WBS | Ngân sách/ledger mang cả hai khóa | Không có ánh xạ WBS→mã chi phí mặc định | – | MỘT PHẦN |
| Ngân sách → Mua sắm/HĐ | Hạn mức | Mọi bút toán COMMITTED nguồn Blockable | `CostPolicyGate.EnsureBudgetAsync` (quy tắc BLOCK cấu hình theo dự án) `CostAllocation.cs:424-490` | BusinessRuleException → rollback | CÓ ĐỦ (cho PO/HĐ/phát sinh); PR không kiểm ngân sách |
| Mua sắm ↔ Hợp đồng | HĐ khung → PO, phụ lục giá | PO có `ContractId` | FK + kiểm tra `PurchaseOrders.cs:39-49` | – | CÓ |
| PO → Kho | SL đã nhận, trạng thái PO, đợt giao | Ghi sổ phiếu nhập | cộng có điều kiện + `RefreshPoStatusAsync` + đóng đợt giao cùng tx `Inventory.cs:505-508,562-603` | rollback tx | CÓ ĐỦ |
| Hợp đồng → Tài chính | COMMITTED, công nợ | Duyệt HĐ/nghiệm thu/hồ sơ TT | handler → `LedgerPoster` / `InsertPayableAsync` `Claims.cs` (~349) | rollback trong tx duyệt | CÓ |
| Kho → Thi công (chi phí dự án) | INCURRED theo dòng, WBS đầu phiếu | Ghi sổ ISSUE/RETURN/DAMAGE/ADJ | `ledger.PostAtAsync` cùng tx `Inventory.cs:572-582` | PERIOD_CLOSED/WBS_SETTLED → rollback | CÓ ĐỦ |
| Thi công → WBS | % hoàn thành, ngày thực tế, % dự án | `VerifyProgressAsync` | cập nhật WBS + `RecomputeAsync` cùng tx `Construction.cs:400-426` | chống lùi %/lùi ngày | CÓ |
| Thi công → Chất lượng | Phiếu KT vật liệu đầu vào gắn phiếu nhập | `CreateInspectionAsync`/`CompleteInspectionAsync` | cập nhật `QcStatus` dòng nhập `Construction.cs:671`, `ConstructionRepository.cs:350-354` | – | MỘT PHẦN – BUG-01 |
| Chất lượng → Nghiệm thu | – | – | **Không có** (Acceptance.cs không tham chiếu inspection/NCR/progress; chỉ `WbsItemId` `Acceptance.cs:55,302`) | – | CHƯA CÓ |
| Nghiệm thu → Tài chính | INCURRED/doanh thu, hồ sơ TT | Duyệt nghiệm thu → hồ sơ thanh toán (mỗi nghiệm thu dùng 1 lần, unique index) | `Acceptance.cs:420-445`, `Claims.cs:95` | rollback tx duyệt | CÓ ĐỦ |
| Thiết bị → Chi phí dự án | Chi phí vận hành, khấu hao | Nhập chi phí / chạy khấu hao | ledger cùng tx | Không chặn quyết toán | MỘT PHẦN |
| Nhân công → Chi phí dự án | Lô HrOnline | `ImportLaborAsync` | ledger cùng tx, unique lô/kỳ | Không chặn quyết toán | MỘT PHẦN |
| Tài chính → Kế toán (GL) | Bút toán tự động | Scheduler 5 phút | đọc nguồn, idempotent theo (type,id,key), đảo khi hủy `GlModel.cs:181-183` | log + GlIssueCode | CÓ (bất đồng bộ) |
| Mọi phân hệ → Báo cáo | View `rpt.*`, semantic layer, Studio | Truy vấn trực tiếp | V007/V019-V025 | – | CÓ |

### B4. Dữ liệu bản sao / có thể lệch nhau

| # | Dữ liệu | Bản A | Bản B | Cơ chế đồng bộ | Kịch bản lệch |
|---|---|---|---|---|---|
| D1 | Kết quả cơ hội vs gói thầu | `crm.Opportunity.Stage` (sửa tay được `Crm.cs:124-147`) | `tnd.TenderPackage.Status` | 1 chiều tender→CRM, bỏ qua nếu CRM đã đóng | BUG-03 |
| D2 | Chi phí thuê máy | HĐ thuê thiết bị (nghiệm thu → INCURRED) | `eqp.OperatingCost` RENTAL (INCURRED) + `Assignment.DailyRate` | Không có | Cùng một khoản thuê ghi 2 lần vào chi phí dự án; không có cảnh báo |
| D3 | Nhiên liệu | `eqp.UsageLog.FuelLiters` | `eqp.OperatingCost` FUEL; `fin.ExpenseRequest` (menu ghi rõ "nhien lieu xang dau" `navigation.ts:59`) | Không có | Nhập 3 nơi, 2 nơi ghi INCURRED → trùng chi phí |
| D4 | Tiến độ | `ops.ProgressEntry` % → `prj.WbsItem` / `prj.Project.ProgressPercent` | Khối lượng nghiệm thu (`fin.Acceptance`) | Không | % tiến độ ≠ % giá trị nghiệm thu, không đối chiếu |
| D5 | Tiến độ/kế hoạch | `prj.WbsItem` (planned/actual) | `prj.ProjectTask` Gantt (có `WbsItemId` `WorkTasks.cs:399`) | Không đồng bộ % / ngày | Hai lịch song song |
| D6 | Ngân sách | `fin.Budget` (từ dự toán, snapshot) | `est.Estimate` đã điều chỉnh; `sub.WorkPackage.BudgetAmount` (tự tính/nhập tay `WorkPackages.cs:185-230`) | Không | Ngân sách gói thầu phụ không đối chiếu với dòng ngân sách |
| D7 | Nhân lực | `ops.SiteDiaryManpower` (số người) | Lô chi phí HrOnline; Timesheet | Không | Không đối chiếu công – tiền |
| D8 | Thiết bị tại công trường | `ops.SiteDiary.EquipmentSummary` (text tự do `V002:2414`) | `eqp.UsageLog`, `eqp.Assignment` | Không | Nhật ký ghi máy không có trong điều động |
| D9 | Chi phí bảo dưỡng | `eqp.Maintenance.Cost` | Không ghi sổ; phải nhập lại thành OperatingCost REPAIR | Không | Bỏ sót hoặc trùng |
| D10 | Tồn kho | `inv.StockBalance` | `inv.StockLedger` | Cùng tx + công cụ đối soát `ReconcileAsync` `Inventory.cs:1045-1049` | Kiểm soát tốt |

---

## C. UX/UI (Agent 10)

### C1. Dashboard theo vai trò

| Vai trò | Trạng thái | Bằng chứng |
|---|---|---|
| Chung (trang chủ) | 1 dashboard chung cho mọi người, chỉ đổi theo quyền xem dự án | `web/src/pages/DashboardPage.tsx:13-40`; `DashboardService` `src/Conbase.Application/Dashboard` |
| HĐQT/CEO | CÓ | tab "CEO 360" `web/src/pages/intelligence/IntelligencePage.tsx:207-222` |
| Tài chính (CFO) | CÓ | tab "Giám đốc tài chính" cùng file |
| Giám đốc dự án/PM | MỘT PHẦN | tab "Giám đốc dự án" (rủi ro, hiệu suất, khuyến nghị) |
| Chỉ huy trưởng | MỘT PHẦN | tab "Chỉ huy trưởng" chỉ hiển thị `MyProjects` (dòng 217) – không có việc hôm nay, nhật ký chưa nộp, NCR mở, tồn kho công trình |
| Kế toán | MỘT PHẦN | tab "Kế toán" = Cash + khuyến nghị công nợ |
| QS / kế hoạch / vật tư / mua hàng / kỹ thuật | CHƯA CÓ dashboard riêng | Chỉ có trang chức năng: "Việc mua hàng của tôi" `navigation.ts:63`, "Đơn hàng chờ nhận" `:79`; có thể tự dựng bằng Report Studio/Bảng điều khiển động `:108-109` |
| Điều hướng theo vai trò | CHƯA CÓ | Tab Intelligence chọn tay qua `?tab=`, không tự mở theo vai trò |

### C2. Hướng dẫn quy trình nghiệp vụ trong UI
| Hạng mục | Trạng thái | Bằng chứng |
|---|---|---|
| Nút "Sơ đồ nghiệp vụ" / process guide theo module | CHƯA CÓ | grep "sơ đồ nghiệp vụ / ProcessGuide / BusinessFlow / Hướng dẫn" trong `web/src` = 0 kết quả liên quan |
| Sơ đồ Mermaid/React Flow nghiệp vụ trong UI | CHƯA CÓ | `@xyflow/react` (`web/package.json:18`) chỉ dùng ở `web/src/pages/admin/WorkflowDesignerPage.tsx` và `web/src/modules/workflow/designer/nodes.tsx` = **thiết kế tuyến phê duyệt**, không phải sơ đồ nghiệp vụ. Mermaid chỉ có trong `docs/01,02,04,19*.md` (không hiển thị trong app) |
| Panel chi tiết bước | CHƯA CÓ | – |
| Trạng thái giao dịch "live" trên sơ đồ | MỘT PHẦN | Chỉ có timeline tuyến duyệt của 1 chứng từ `web/src/modules/workflow/InstanceTimeline.tsx` (bước, người duyệt, lịch sử) – không có sơ đồ chuỗi chứng từ (PR→RFQ→PO→Nhập→Xuất→Chi phí) |
| Trợ giúp ngữ cảnh / tooltip giải thích | CHƯA CÓ (hệ thống) | Không có component help; chỉ thông điệp lỗi nghiệp vụ tiếng Việt rõ ràng từ backend (ví dụ `Inventory.cs:549`) và EmptyState |

### C3. Menu
- Cấu trúc nhóm (`web/src/layouts/navigation.ts:15-139`): Tổng quan · Kinh doanh · Thi công · Thư viện dự toán · Phiếu yêu cầu · Mua hàng · Tài sản · Kho công trình · Kế toán & tài chính · Sổ sách kế toán · Phân tích & AI · Danh mục · Bảo mật · Hệ thống; có tùy chỉnh menu `/settings/menu` (`:138`) và lọc theo quyền (`perms`).
- **Không nhất quán / khó tìm:**
  - Hợp đồng nằm ở 6 mục: `:27,41,65,66,73,95`. Hồ sơ thanh toán ở 3 nhóm: `:30,43,86`.
  - Nhật ký, tiến độ, chất lượng, an toàn, ngân sách, WBS **không có mục menu toàn cục** – chỉ là tab trong trang dự án (`projectTabs.ts:9-21`) → chỉ huy trưởng/QA nhiều dự án phải mở từng dự án; không có danh sách NCR/nhật ký xuyên dự án.
  - Tab dự án không có "Thiết bị" (`projectTabs.ts`) dù thiết bị điều động theo dự án.
  - "Phiếu yêu cầu vật tư" (`:58`) thực chất là đề nghị mua → dễ hiểu nhầm với đề nghị cấp vật tư từ kho.
  - Nhóm "Kho công trình" (`:77`) chứa cả kho trung tâm.

### C4. Điểm nóng nhập liệu trùng
1. Nhiên liệu: nhật ký máy (lít) + chi phí máy FUEL + phiếu yêu cầu thanh toán chi phí (D3).
2. Thuê máy: HĐ thuê + DailyRate + chi phí RENTAL (D2).
3. Thiết bị tại công trường: nhật ký công trường (text) + nhật ký máy (D8).
4. Bảo dưỡng: chi phí trên phiếu bảo dưỡng + nhập lại chi phí REPAIR (D9).
5. Tiến độ: báo cáo tiến độ % + nghiệm thu khối lượng + % task Gantt (D4, D5).
6. Kết quả thầu: ghi kết quả gói thầu + đổi giai đoạn cơ hội tay (D1).

---

## D. BUG ĐÃ XÁC MINH

### BUG-01 – Vật tư không đạt QC vẫn tồn kho và xuất được (High)
- Phiếu nhập gán `QcStatus = PENDING` (`Inventory.cs:768`), nhưng `PostLinesAsync` (`Inventory.cs:516-583`) không đọc `QcStatus`; phiếu kiểm tra chỉ được lập **sau** khi phiếu nhập đã POSTED (`Construction.cs:639-644`). Kết quả FAIL chỉ đổi cờ `QcStatus = FAILED` (`Construction.cs:671`, `ConstructionRepository.cs:350-354`); không có phiếu trả NCC/khóa tồn tự động, và phiếu xuất không kiểm tra cờ này (ngoài dòng 768, `QcStatus` không xuất hiện trong `Inventory.cs`).
- Kịch bản: nhập 50 tấn thép theo PO → ghi sổ → KT vật liệu kết luận FAIL → thủ kho vẫn xuất 50 tấn cho dự án, chi phí INCURRED ghi nhận, PO vẫn ghi đã nhận đủ.

### BUG-02 – Chi phí máy & nhân công vượt qua chặn quyết toán/ngân sách (Medium)
- `CostAllocationRules.Blockable` không chứa `SourceEquipment`, `SourceLabor` (`CostAllocation.cs:25-31`); `EnsureSettlementAsync`/`EnsureBudgetAsync`/`EnsureWbsAsync` chỉ xét nguồn Blockable (`CostAllocation.cs:441-442,469-470,508-509`). `AddCostAsync` còn gọi `ProjectAsync(projectId, requireOpen: false)` (`Equipment.cs:511`).
- Kịch bản: dự án đã quyết toán chi phí toàn dự án → vẫn nhập được chi phí sửa chữa máy 200 triệu hoặc lô nhân công vào dự án; số quyết toán đã duyệt bị lệch (comment code thừa nhận: hiển thị "posted after approval"). Là thiết kế có chủ ý nhưng tạo lỗ hổng kiểm soát.

### BUG-03 – Lệch trạng thái Cơ hội ↔ Gói thầu (Medium)
- `CloseFromTenderAsync` `return` im lặng khi cơ hội đã đóng (`Crm.cs:148-150`); `ChangeStageAsync` cho phép đặt WON/LOST tay không kiểm tra gói thầu liên kết (`Crm.cs:124-147`).
- Kịch bản: sale đặt cơ hội LOST → sau đó gói thầu được ghi WON và tạo dự án → cơ hội vẫn LOST, báo cáo tỉ lệ thắng/pipeline sai; ngược lại cơ hội WON tay trong khi gói thầu còn SUBMITTED.

### BUG-04 – Đơn giá ngày điều động thiết bị không bao giờ được tính (Medium)
- `DailyRate` chỉ được validate/insert/select (`Equipment.cs:394`, `EquipmentRepository.cs:72,275-277`); không có phép tính nào ở `ReturnAsync` (`Equipment.cs:412-436`) hay job.
- Kịch bản: máy đào điều động 30 ngày với đơn giá 3 triệu/ngày → chi phí dự án = 0 trừ khi nhập tay; người dùng tin rằng hệ thống tự tính.

### BUG-05 – Deadlock khi chuyển kho hai chiều đồng thời (Low)
- Phiếu chuyển khóa kho nguồn (`Inventory.cs:518`) rồi mới khóa kho đích khi ghi phiếu nhận (`Inventory.cs:589,599` → `PostLinesAsync`). Không khóa theo thứ tự Id (khác với `CashVouchers.cs:203`).
- Kịch bản: A→B và B→A ghi sổ cùng lúc → SQL 1205, một người nhận 503 `DB_DEADLOCK` phải thử lại. Không mất dữ liệu.

### BUG-06 – Kho bị khóa nhập/xuất suốt thời gian chờ duyệt kiểm kê (Medium – vận hành)
- `IsCounting` = có phiên `COUNTING` **hoặc `PENDING_APPROVAL`** (`InventoryRepository.cs:11`); ghi sổ bị chặn `WAREHOUSE_COUNTING` (`Inventory.cs:520`).
- Kịch bản: kiểm kê kho công trình xong chiều thứ 6, người duyệt nghỉ tới thứ 2 → công trường không xuất được vật tư 3 ngày. Không có cơ chế cut-off (ghi nhận chênh lệch tại ngày kiểm kê mà vẫn cho xuất).

### BUG-07 – Điều động tương lai khóa thiết bị ngay (Low)
- `AssignAsync` cho `FromDate` tới +366 ngày (`Equipment.cs:397`) nhưng đặt `IN_USE` ngay (`Equipment.cs:405`), không dùng trạng thái PLANNED.
- Kịch bản: lên lịch điều động máy cho tháng sau → máy không thể giao cho dự án khác trong tháng này.

### BUG-08 – Hoàn trả vật tư từ công trường có thể ghi giảm chi phí khác giá đã xuất (Low – cần xác minh nghiệp vụ)
- `ReturnFromSite` lấy `l.UnitCost` người nhập, nếu 0 thì giá bình quân hiện tại (`Inventory.cs:536`), không truy về giá của phiếu xuất gốc; số ghi giảm chi phí dự án = `valueIn` (`Inventory.cs:574`).
- Kịch bản: xuất 10 tấn giá BQ 15tr, sau đó BQ tăng 18tr, trả lại 10 tấn → chi phí dự án bị giảm 180tr thay vì 150tr.

### Cần xác minh
- **CX-01**: Truy vấn so sánh định mức (`CostIntelligenceRepository.cs:140-146`) cộng `UNION ALL` cả `est.EstimateLine` (vật tư nhập tay) và `est.EstimateResource` (tài nguyên phân tích) – nếu một vật tư xuất hiện ở cả hai dạng cho cùng hạng mục thì định mức bị cộng gấp đôi, làm mất cảnh báo vượt định mức. Cần đối chiếu cách V078 sinh `EstimateResource`.
- **CX-02**: Kiểm tra "đơn vị chưa có serial" khi ghi sổ (`Inventory.cs:774-780`) chạy trong `ValidateDocAsync` **trước** khi khóa kho (`PostDocAsync` gọi validate ở dòng 500, khóa kho ở `PostLinesAsync` dòng 518) → hai phiếu xuất đồng thời của vật tư quản lý serial có thể cùng vượt qua kiểm tra số đơn vị không serial; tổng số lượng vẫn được chặn bởi `INSUFFICIENT_STOCK`.

### Không phải bug (đã kiểm và loại)
- Sửa dự án ghi đè `ContractValue` đã đồng bộ từ HĐ: được chặn ở `Projects.cs:123`.
- Hai người xuất cùng tồn: xem A1 – an toàn.
- Trạng thái `PENDING_APPROVAL` của kiểm kê: V098 đã cập nhật CHECK (`V098__…sql:83-89`), có rollback `database/rollback/V098__…down.sql`.

---

## E. ƯU TIÊN KHẮC PHỤC ĐỀ XUẤT (gắn với bằng chứng trên)
1. QC nhập kho: chặn xuất (hoặc chuyển "kho chờ kiểm"/khu cách ly) khi `QcStatus` PENDING/FAILED; FAIL → gợi ý phiếu trả NCC (BUG-01).
2. Chứng từ "Đề nghị cấp vật tư" (site → kho) đi qua workflow, có giữ chỗ `ReservedQuantity`, gắn WBS/BOQ và kiểm tra định mức (A1-7, A3-6).
3. Chi phí máy: tính tự động từ `DailyRate`/giờ máy, ghi sổ chi phí bảo dưỡng, liên kết HĐ thuê ↔ thiết bị, cảnh báo trùng FUEL/RENTAL (BUG-04, D2, D3, D9).
4. Đưa Equipment/Labor vào chặn quyết toán (ít nhất cảnh báo cứng) (BUG-02).
5. Đồng bộ 2 chiều/khóa sửa tay Cơ hội khi có gói thầu (BUG-03).
6. Quy trình phê duyệt mặc định theo mô hình doanh nghiệp khi khởi tạo tenant; xử lý `ESTIMATE_ADJUSTMENT` mồ côi.
7. UX: thành phần "Sơ đồ nghiệp vụ" dùng lại `@xyflow/react` (đã có) cho từng module + chuỗi chứng từ có trạng thái thực; dashboard QS/vật tư/mua hàng/chỉ huy trưởng; danh sách xuyên dự án cho nhật ký/NCR/tiến độ.
8. Bổ sung integration test xuất kho đồng thời và chuyển kho hai chiều.

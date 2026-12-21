# Quy tắc nghiệp vụ cấu hình được (Configurable Business Rules)

Định nghĩa: quy tắc mà **doanh nghiệp** được quyết định mà không cần sửa mã – ai duyệt, bao nhiêu cấp, ngưỡng tiền, chặn hay cảnh báo, công thức tổng hợp, phương pháp phân bổ / dự báo.
Cấu hình chỉ được làm **chặt hơn** quy tắc lõi (`core-business-rules.md`), không được nới.

## Quy ước

- Bằng chứng `tệp:dòng` theo mã nguồn hiện tại (Đợt 1, Đợt 2; migration tới V113). `App/` = `src/Conbase.Application/`, `Dom/` = `src/Conbase.Domain/`,
  `Infra/` = `src/Conbase.Infrastructure/`, `mig/` = `database/migrations/`.
- "Có" = cấu hình được qua giao diện / API hiện nay; "Một phần" = có nhưng thiếu phạm vi hoặc thuộc tính; "Chưa có" = không tìm thấy mã. Không trình bày kế hoạch như hiện có.

## 1. Các cơ chế cấu hình đang tồn tại

| # | Cơ chế | Phạm vi lưu | Cấu hình được gì | Bằng chứng |
|---|---|---|---|---|
| M1 | Định nghĩa quy trình duyệt (wf) | Tenant; lọc công ty / chi nhánh / dự án; theo loại chứng từ | Khoảng tiền Min/Max, ưu tiên 0..1000, bước tuyến tính hoặc đồ thị, kiểu người duyệt, ANY/ALL/QUORUM, SLA + leo thang, ủy quyền, trả lại, bắt buộc ghi chú khi từ chối, bỏ qua nếu đã duyệt, điều kiện bước | `App/Workflow/WorkflowModels.cs:11-15`; `WorkflowService.cs:61-150,271-278` |
| M2 | Điều kiện bước / nhánh | Trong định nghĩa | Trường `amount`, `projectId`, `requesterDepartmentId` + trường riêng của loại chứng từ; toán tử eq/ne/gt/ge/lt/le/in; tối đa 10 mệnh đề (AND) | `App/Workflow/WorkflowConditions.cs:11-110` |
| M3 | Ủy quyền duyệt | Người dùng, có thời hạn | Ủy quyền cho người khác, không chồng lấn | `WorkflowService.cs:228-251` (`DELEGATION_OVERLAP`) |
| M4 | Chính sách chi phí dự án | Dự án | Thiếu WBS: ALLOW/WARN/BLOCK (mặc định WARN); vượt ngân sách: NONE/WARN/BLOCK (mặc định NONE); EAC: COMMITTED/BUDGET_REMAINING/CPI | `App/Finance/CostAllocation.cs:13-18,104-107,408-428`; `CostControl.cs:20-29`; `mig/V063:78-82`, `V064:33-36`, `V065` |
| M5 | Chính sách nghiệm thu dự án | Dự án (`fin.budget.manage`) | Vượt KL hiện trường: BLOCK / SECOND_APPROVER (mặc định BLOCK); chất lượng mở: OFF / WARN / BLOCK (mặc định WARN) | `App/Finance/Acceptance.cs:87-106,481-510`; `mig/V102:16-21`, V112 |
| M6 | Phân bổ chi phí | Chứng từ / dự án | Phương pháp VALUE/RATIO/QUANTITY/TIME/FACTOR | `CostAllocation.cs:19` |
| M7 | Loại hồ sơ dự toán | Tenant (`est.config.manage`) | Bật / tắt, đổi nhãn, cho phép phương án | `App/Estimates/EstimateFiles.cs:85-107,144,210` |
| M8 | Mẫu tổng hợp kinh phí | Tenant, tùy chọn theo loại hồ sơ, có phiên bản | Dòng, công thức, tỷ lệ, làm tròn | `App/Estimates/CalcTemplates.cs:26,34`; bắt buộc dùng `Estimates.cs:621-624` |
| M9 | Thư viện định mức / giá | Tenant hoặc dự án (bộ nội bộ) | Bộ định mức, bộ giá, văn bản pháp lý, kỳ hiệu lực | `App/Estimates/Library.cs`; `Infra/Repositories/AnalysisRepository.cs:65` |
| M10 | Quy trình trạng thái công việc | Tenant (`prj.task.config`) | Trạng thái, chuyển trạng thái, giới hạn WIP | `App/Work/WorkTasks.cs:215-244,498-500` |
| M11 | Mẫu mã WBS | Tenant (`prj.wbs.manage`) | Mẫu mã hạng mục; hạng mục nhận / không nhận chi phí (theo dự án) | `App/Construction/WbsBuilder.cs:121-125,146` |
| M12 | Năng lực / lịch làm việc | Tenant (`core.Setting`); lịch công ty | Giờ/ngày, ngày làm việc; ngày nghỉ | `App/Work/WorkPlan.cs:94-96`; `Infra/Repositories/WorkPlanRepository.cs:19-38`; `App/Work/WorkCalendar.cs:17-35` |
| M13 | Vai trò, quyền, phạm vi dữ liệu | Tenant | Vai trò tùy biến, gán quyền, phạm vi dữ liệu theo vai trò | `App/Admin/AdminService.cs:315,401`; `Dom/Constants.cs:3-14` |

Không có: bảng cấu hình doanh nghiệp tập trung (BAD-013 đề xuất), bật/tắt phân hệ, trường tùy biến, cấu hình quy tắc "điều kiện trước" ngoài wf, bộ quy trình mặc định theo mô hình doanh nghiệp (hiện chỉ có 1 bước "Ban lãnh đạo" chung – `Infrastructure/Bootstrap/Bootstrapper.cs:195-245`).

## 2. Phạm vi áp dụng – hiện có

| Phạm vi | wf (M1/M2) | Chính sách dự án (M4/M5) | Danh mục (M7–M11) | Ghi chú |
|---|---|---|---|---|
| Công ty | Có (`CompanyId`) | – | – | – |
| Chi nhánh | **Một phần** – chỉ `PROJECT_ACTIVATION` truyền chi nhánh; 25/26 lần trình truyền `BranchId = null` | – | – | `App/Projects/Projects.cs:225-226` |
| Phòng ban | Một phần – chỉ qua điều kiện `requesterDepartmentId` và kiểu người duyệt trưởng phòng | – | – | `WorkflowConditions.cs:27-32` |
| Dự án | Có (`ProjectId`, điều kiện `projectId`) | Có | Bộ định mức nội bộ dự án | `WorkflowService.cs:271-278` |
| Loại công trình | **Chưa có** – dự án không có thuộc tính loại công trình dùng được trong điều kiện | Chưa có | Chưa có | – |
| Gói thầu | **Chưa có** | Chưa có | – | – |
| Hợp đồng / loại hợp đồng | **Chưa có** trường điều kiện | Chưa có | – | – |
| Loại chứng từ | Có (26 loại, `Dom/Constants.cs:74-120`) | – | Có (loại hồ sơ dự toán) | – |
| Vai trò | Có làm **người duyệt** (ROLE); **chưa có** làm điều kiện (vai trò người trình) | – | – | `WorkflowService.cs:25` |

## 3. Ma trận hỗ trợ / thiếu theo nghiệp vụ

| Nghiệp vụ | Cấu hình được hôm nay | Thiếu | Mức |
|---|---|---|---|
| Mua hàng (DNM / PO) | Tuyến duyệt wf `PURCHASE_REQUEST`, `PURCHASE_ORDER`, `QUOTE_AWARD` theo tiền / dự án / phòng ban | "PO phải có DNM đã duyệt", "≥ N báo giá trên ngưỡng", điều kiện nhóm vật tư / vật tư chính, tách DNM với DNC (`requestType`) | High |
| Duyệt dự toán | wf `ESTIMATE_VERSION`, `COST_ESTIMATE` (+ `estimateType`); mẫu tổng hợp | Điều kiện theo loại hồ sơ dự toán, chặn khi còn lỗi QS | Medium |
| Duyệt hợp đồng | wf `CONTRACT`, `VARIATION` theo tiền / dự án | Điều kiện loại / chiều hợp đồng, % phát sinh so với giá trị HĐ | High |
| Xuất vật tư | wf `PURCHASE_REQUEST` cho DNC | Bắt buộc DNC trước khi xuất, chặn vượt định mức (hiện chỉ cảnh báo), duyệt ghi sổ kho | High |
| Nghiệm thu | wf `ACCEPTANCE` (+ `overSiteQuantity`); M5 | Điều kiện loại nghiệm thu (WORK/STAGE/SUBCONTRACTOR/INVESTOR), bắt buộc HOLD_POINT | Medium |
| Thanh toán | wf `PAYMENT_CLAIM`, `PAYMENT_PLAN`, `SUPPLIER_PAYMENT`, `EXPENSE_REQUEST`; số được duyệt | Duyệt tạm ứng HĐ, hạn mức chi theo vai trò ngoài wf | High |
| Cấp duyệt | Số bước / nút không giới hạn cứng trừ 30 nút duyệt; quản lý trực tiếp tới 5 cấp | Mặc định theo ngành khi khởi tạo | Medium |
| Hạn mức | Min/Max của định nghĩa; MinAmount của bước; điều kiện số tiền | Hạn mức theo người / vai trò (authority matrix) dùng chung nhiều loại chứng từ | Medium |
| Điều kiện chuyển trạng thái | Trạng thái công việc (M10); chính sách M4/M5 | Trạng thái chứng từ khác cố định trong mã (BAD-014 đề xuất cấu hình qua bước wf) | Medium |
| Công thức tổng hợp chi phí | Mẫu tổng hợp kinh phí (M8) | Công thức giá ca máy / nhân công, chỉ số giá | High |
| Phân bổ | M6 (5 phương pháp) | Quy tắc phân bổ mặc định theo loại chi phí / dự án | Low |
| Ngân sách | Vượt ngân sách NONE/WARN/BLOCK; EAC | Ngưỡng % cảnh báo, kiểm ngân sách ở DNM / chi phí thực tế | High |
| Hao hụt | – | **Chưa có** tham số hao hụt | High |
| Phát sinh | wf `VARIATION` | Ngưỡng % phát sinh, phân loại phát sinh, liên kết gia hạn | Medium |
| Tiến độ | Trạng thái công việc; lịch làm việc | Duyệt baseline, kế hoạch tuần, cấp xác nhận tiến độ (bốn mắt cứng) | Medium |

## 4. Quy tắc ưu tiên khi nhiều cấu hình cùng áp dụng (hiện có)

1. Định nghĩa wf: dự án > chi nhánh > công ty > toàn tenant, rồi `Priority` (`WorkflowService.cs:271-278`); lọc trước theo khoảng tiền và `IsActive` (`Infra/Repositories/WorkflowRepository.cs:112-117`).
2. Bước: bỏ qua theo `MinAmount`, rồi theo điều kiện (ghi lịch sử SKIP) (`WorkflowService.cs:597-609`); đồ thị: nhánh đầu tiên khớp, không khớp thì nhánh mặc định (`WorkflowGraph.cs:60,297`).
3. Chính sách dự án (M4/M5) không kế thừa từ công ty – mỗi dự án lấy mặc định migration rồi sửa riêng.

## 5. Khuyến nghị (đề xuất, chưa triển khai)

- Truyền `BranchId` của dự án ở mọi lần trình (sửa 25 điểm gọi) – điều kiện tiên quyết cho phạm vi chi nhánh.
- Thêm trường điều kiện do handler khai báo cho các loại chứng từ chính (xem `business-rule-engine.md` §4).
- Chính sách dự án kế thừa từ mặc định công ty (BAD-013) thay vì mặc định migration.
- Gói quy trình mặc định theo mô hình doanh nghiệp khi khởi tạo tenant (K-01).

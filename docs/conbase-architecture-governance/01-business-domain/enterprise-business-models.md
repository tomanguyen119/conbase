# Mô hình doanh nghiệp xây dựng – mức đáp ứng của ConBase

Đánh giá 16 mô hình trong Master Prompt Agent 11 đối với **mã nguồn hiện tại** (V001–V113). Thiết kế Đợt 5 (`docs/conbase-audit/05_ENTERPRISE_BUSINESS_CONFIGURATION.md`)
và Đợt 7 (`07_GROUP_CONSOLIDATION.md`) **chưa được triển khai**: không có `BusinessModelCatalog`, `ModuleCatalog`, khóa `business.models`, mã lỗi `MODULE_DISABLED`
hay `core.Partner.LinkedCompanyId` trong `src/`, `web/src` và `database/migrations` (đã tìm, không có kết quả).

## 1. Cơ chế phân biệt mô hình hiện có

| Cơ chế | Hiện trạng | Bằng chứng |
|---|---|---|
| Loại hình doanh nghiệp của tenant | **chưa có** | Thiết kế Đợt 5 §2 (lưu `core.Setting` khóa `business.models`) chưa làm |
| Bật / tắt phân hệ | **chưa có** | Thiết kế Đợt 5 §3 chưa làm |
| Loại dự án (công trình) | Có, chỉ là **nhãn**: `prj.Project.ProjectTypeId → core.LookupValue` loại `PROJECT_TYPE` = CIVIL, INDUSTRIAL, INFRASTRUCTURE, TRANSPORT, IRRIGATION, MEP, FITOUT | `V004__reference_data.sql:30-32`; mã chỉ kiểm hợp lệ (`Projects.cs:311`, `Crm.cs:245`), không quy tắc nào đọc loại dự án |
| Chiều hợp đồng | `ctr.Contract.Direction` REVENUE/COST; REVENUE chỉ cho INVESTOR, MAIN_CONTRACTOR | `V002__tables.sql:1987` CHECK cuối bảng |
| Chính sách theo dự án | `fin.ProjectCostPolicy`: MissingWbsRule, BudgetOverrunRule, AcceptanceOverSiteRule, AcceptanceQualityRule | V063:78, V064:34, V102, V112 |
| Ma trận phê duyệt | `wf.WorkflowDefinition` theo loại chứng từ, công ty/chi nhánh/dự án, ngưỡng, điều kiện, đồ thị | `00_DISCOVERY_REPORT.md` §3.1 Agent 01; V081, V093–V095 |
| Vai trò mẫu | DIRECTOR, PROJECT_MANAGER, WAREHOUSE, PROCUREMENT, SALES, QS, ACCOUNTANT, SITE_ENGINEER, VIEWER, ESG_OFFICER và các vai trò AI | `Bootstrapper.cs:37-132`. OWNER_REP, PMU, SUPERVISION_CONSULTANT, DESIGN_CONSULTANT, SITE_COMMANDER, QAQC, HSE, HR: **chưa có** (thiết kế Đợt 5 §4) |
| Đa công ty / tập đoàn | `core.Company.ParentCompanyId` có, chỉ ghi/đọc ở màn hình công ty (`AdminRepository.cs:13-39`); không truy vấn nào hợp nhất theo cây công ty | `07_GROUP_CONSOLIDATION.md` §1 |

Hệ quả: hành vi hệ thống **giống nhau cho mọi tenant**, góc nhìn mặc định là **nhà thầu** (dự án có chủ đầu tư là đối tác `InvestorPartnerId`; hợp đồng doanh thu với CĐT/tổng thầu; chi phí qua thầu phụ, cung cấp, dịch vụ, thuê thiết bị).

## 2. Phân loại nhu cầu (dùng ở cột cuối)

- **Chung**: mọi doanh nghiệp cần, thuộc Core.
- **Mô hình**: chỉ một số mô hình doanh nghiệp cần → bật theo loại hình (Đợt 5).
- **Loại công trình**: phụ thuộc loại dự án → cấu hình theo `ProjectTypeId` (hiện chưa có cơ chế).
- **Chính sách DN**: cùng nghiệp vụ, khác ngưỡng/quy tắc giữa doanh nghiệp → tham số tenant/công ty.
- **Cấp dự án**: khác nhau giữa các dự án → `fin.ProjectCostPolicy` hoặc tương đương.

## 3. Đánh giá từng mô hình

| # | Mô hình | Hệ thống đang hỗ trợ (bằng chứng) | Còn thiếu | Phân loại nhu cầu thiếu |
|---|---|---|---|---|
| 1 | Chủ đầu tư (CĐT) | Có thể quản lý dự án, ngân sách, HĐ chiều COST (loại MAIN_CONTRACTOR, SUBCONTRACT, SERVICE… được phép COST – CHECK V002:1987); nghiệm thu, thanh toán, sổ chi phí | Tổng mức đầu tư (chi phí thiết bị, QLDA, tư vấn, dự phòng, chỉ số giá) **chưa có** (`discovery/C`); vai trò OWNER_REP **chưa có**; cổng `cpt` thiết kế cho CĐT là **khách** của nhà thầu (V017:1-16), không phải CĐT tự vận hành; giai đoạn chuẩn bị đầu tư **chưa có** (`00_DISCOVERY_REPORT.md` §3.1 Agent 02) | Mô hình |
| 2 | Tổng thầu EPC | Như tổng thầu (mục 3); BOQ thương mại tách BOQ thi công + mapping (V066) | Quản lý thiết kế (hồ sơ bản vẽ, phiên bản trình duyệt thiết kế, deliverable) **chưa có** thực thể riêng (chỉ `doc.*`); loại HĐ tư vấn/thiết kế **chưa có** (`discovery/D` mục Phân loại HĐ); mua sắm thiết bị dài hạn theo gói (procurement plan theo tiến độ) chỉ MỘT PHẦN (`discovery/D` A2) | Mô hình |
| 3 | Tổng thầu xây dựng | HĐ doanh thu INVESTOR/MAIN_CONTRACTOR, gói thầu phụ `sub.WorkPackage` → RFQ → HĐ SUBCONTRACT; nghiệm thu thầu phụ + hồ sơ thanh toán; sổ chi phí 3 giai đoạn | Đánh giá thầu phụ sau HĐ: `core.PartnerEvaluation` không có đường ghi (`discovery/D` A14); HSMT cho thầu phụ **chưa có** (A3) | Chung (đánh giá NCC), Mô hình (HSMT) |
| 4 | Nhà thầu chính | Như mục 3 | Như mục 3 | Như mục 3 |
| 5 | Nhà thầu phụ | HĐ doanh thu loại MAIN_CONTRACTOR với bên giao thầu (`MainContractorPartnerId`, `ContractRepository.cs:168-175`); nghiệm thu doanh thu, hồ sơ thanh toán phải thu | Không có gì đặc thù thiếu ở lõi; báo cáo cho tổng thầu qua cổng `cpt` chỉ cho đối tác là CĐT của dự án (V017:7-8) | Mô hình (cổng cho tổng thầu) |
| 6 | Thi công dân dụng | Toàn bộ lõi; `PROJECT_TYPE=CIVIL` là nhãn | Không có cấu hình riêng theo loại công trình | Loại công trình |
| 7 | Thi công công nghiệp | Như 6; `INDUSTRIAL` | Chạy thử / commissioning **chưa có** (tìm `commission` trong `src/Conbase.Application`, migrations: không có) | Loại công trình |
| 8 | Thi công hạ tầng | Như 6; `INFRASTRUCTURE` | Quản lý theo lý trình / tuyến **chưa có** (tìm `chainage`, `lý trình`: không có) | Loại công trình |
| 9 | Thi công giao thông | Như 6; `TRANSPORT` | Như 8 | Loại công trình |
| 10 | Thi công MEP | Như 6; `MEP` | Chạy thử, nghiệm thu hệ thống **chưa có**; danh mục vật tư theo hệ thống MEP chỉ qua `mat.Category`/`MaterialGroup` | Loại công trình |
| 11 | Tư vấn thiết kế | Giờ công theo công việc `prj.Timesheet/TimeEntry` (V086), công việc, tài liệu có phiên bản (`doc.DocumentVersion`), cổng CĐT duyệt gói tài liệu (`cpt.Approval`, V017:14-15) | Loại HĐ tư vấn **chưa có** (phải dùng SERVICE – `discovery/D`); giờ công **không** vào chi phí dự án (V086:8); vai trò DESIGN_CONSULTANT **chưa có** | Mô hình |
| 12 | Giám sát thi công (TVGS) | Kiểm tra chất lượng, NCR, nhật ký có xác nhận, xác nhận tiến độ bốn mắt | Vai trò TVGS **chưa có**; người dùng ngoài chỉ có loại CLIENT/SUPPLIER/SUBCONTRACTOR (V017:27-28); bước "Chờ TVGS ký" chỉ ở thiết kế Đợt 7 §4 | Mô hình |
| 13 | Quản lý dự án (QLDA / Ban QLDA) | Đa dự án, quản lý công việc, Gantt, báo cáo Report Studio, dashboard | Vai trò PMU **chưa có**; chi phí QLDA trong tổng mức **chưa có** | Mô hình |
| 14 | Cung ứng vật tư, thiết bị | Kho công ty (kho không gắn dự án), PO, hóa đơn bán ra "bán khác" ghi doanh thu (`ArInvoices.cs:365`, `Ledger.SourceArInvoice`) | Báo giá bán / đơn bán hàng / giao hàng cho khách **chưa có** (không có bảng sales order; `src/Conbase.Application/Sales` chỉ có Crm, Tenders); HĐ SUPPLY chỉ chiều COST (CHECK V002:1987) | Mô hình |
| 15 | Cho thuê máy xây dựng | Quản lý thiết bị, khấu hao, bảo dưỡng, điều động **vào dự án của mình** (`eqp.Assignment.ProjectId`) | Cho thuê cho khách hàng ngoài **chưa có**: EQUIPMENT_RENTAL chỉ là HĐ chi phí (CHECK V002:1987); doanh thu cho thuê máy không có nguồn sổ riêng; không có trong danh mục loại hình Đợt 5 §2 | Mô hình |
| 16 | Tập đoàn đa công ty | Một tenant nhiều công ty, người dùng gán nhiều công ty (`core.UserCompany`), số chứng từ theo công ty (V096) | Hợp nhất, loại trừ giao dịch nội bộ **chưa có** (`07_GROUP_CONSOLIDATION.md` §1); `ParentCompanyId` không được dùng trong báo cáo; CBS dùng chung cả tenant, không tách theo công ty (`UX_est_CostCode_1`, V061:1) | Mô hình + Chính sách DN |

## 4. Nhận xét về thiết kế Đợt 5 so với 16 mô hình

- Danh mục loại hình Đợt 5 có 9 mã (CĐT, Ban QLDA, Tổng thầu/EPC, NTC, NTP, TVTK, TVGS, Cung ứng VT, Tập đoàn – `05_ENTERPRISE_BUSINESS_CONFIGURATION.md:18`).
  **Thiếu "Cho thuê máy"**; EPC gộp với Tổng thầu. Các mô hình 6–10 (dân dụng, công nghiệp, hạ tầng, giao thông, MEP) là **loại công trình**, không phải loại hình
  doanh nghiệp → nên cấu hình theo `prj.Project.ProjectTypeId`, không đưa vào `business.models`.
- Đợt 5 chỉ đề xuất thêm vai trò, quy trình, danh mục, bật/tắt phân hệ (§1–§5); không thay đổi nghiệp vụ lõi. Các khoảng trống chức năng ở bảng trên (tổng mức đầu tư,
  HĐ tư vấn, bán hàng, cho thuê ra ngoài, lý trình, chạy thử) **không** nằm trong Đợt 5.
- Mọi đề xuất về tỷ lệ, định mức, thuế theo loại hình phải để doanh nghiệp tự khai báo (nguyên tắc Đợt 5 §1.4); quy định pháp luật áp dụng cho từng mô hình **cần xác minh căn cứ**.

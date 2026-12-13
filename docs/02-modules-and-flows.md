# 02 – Phân hệ & luồng nghiệp vụ

Trạng thái: ✅ chạy thật (API + UI + test) · 🗄️ đã có lược đồ CSDL, chờ triển khai API/UI.

| # | Phân hệ | Schema / bảng chính | Trạng thái |
|---|---|---|---|
| M01 | Quản trị hệ thống, RBAC | `core`: Tenant, Company, Branch, Department, AppUser, UserCompany, Role, Permission, RolePermission, UserGroup, RoleAssignment, RefreshToken, LoginLog, AuditLog, FiscalPeriod, NumberSequence, Setting, Lookup*, Notification, OutboxMessage, IntegrationEndpoint, ApiClient | ✅ (trừ màn hình công ty/chi nhánh/kỳ kế toán – có API) |
| M01b | Đối tác dùng chung | `core.Partner`, PartnerContact, PartnerBankAccount, PartnerEvaluation | ✅ (đánh giá NCC 🗄️) |
| M02 | CRM & cơ hội | `crm`: Opportunity, Activity, CapabilityProfile | 🗄️ |
| M03 | Đấu thầu | `tnd`: TenderPackage, TenderTask, PriceRevision, Competitor | 🗄️ |
| M03b | BOQ / Dự toán | `est`: CostCode, Boq, BoqItem, Estimate, EstimateLine | 🗄️ |
| M04 | Cổng nhà cung cấp | `sup`: VendorRegistration, VendorProfile, VendorLegalDocument, VendorMaterial, VendorTrade (+ `core.AppUser.UserType = SUPPLIER`) | 🗄️ |
| M05 | Thầu phụ | `sub`: WorkPackage, WorkPackageItem, Violation, WarrantyClaim | 🗄️ |
| M06 | Dự án (trung tâm dữ liệu) | `prj`: Project, ProjectMember, Phase, WbsItem, WbsDependency, Milestone, ProjectTask, Risk | ✅ Project + Member; WBS/rủi ro 🗄️ |
| M07 | Hợp đồng | `ctr`: Contract, Appendix, PaymentTerm, Guarantee, ContractLine, Variation, VariationLine, Liquidation | 🗄️ |
| M08 | Danh mục vật tư | `mat`: Uom, UomConversion, Category, MaterialGroup, Brand, Manufacturer, Material, ClassificationSystem, MaterialCode, Certificate, PriceHistory | 🗄️ (dữ liệu chuẩn UNSPSC/MasterFormat/OmniClass/Uniclass đã seed) |
| M09 | Mua hàng | `pur`: PurchasePlan, PurchaseRequest, Rfq, RfqInvitation, Quotation, BidEvaluation, RfqAward, PurchaseOrder, Delivery (+ lines) | 🗄️ |
| M10 | Kho | `inv`: Warehouse, Lot, Serial, StockDocument, StockBalance, StockLedger, StockCount, MinStockLevel | 🗄️ |
| M11 | Thi công | `ops`: SiteDiary, SiteDiaryManpower, ProgressEntry, QualityInspection, NonConformance, SafetyRecord, Incident, SitePhoto | 🗄️ |
| M12 | Nghiệm thu & khối lượng | `acp`: Acceptance, AcceptanceLine, PaymentClaim, PaymentClaimAcceptance, FinalSettlement | 🗄️ |
| M13 | Tài chính & chi phí | `fin`: Budget, BudgetLine, ApInvoice, ArInvoice, Payable, Receivable, ProjectLedger, CostForecast, LaborCostImport | 🗄️ |
| M14 | Kế hoạch thanh toán tuần | `pay`: BankAccount, BankTransaction, PaymentPlan, PaymentPlanLine, PaymentOrder, PaymentVoucher | 🗄️ |
| M15 | Thiết bị | `eqp`: Equipment, Assignment, Maintenance, UsageLog, Depreciation, OperatingCost | 🗄️ |
| M16 | Tài liệu | `doc`: Folder, Document, DocumentVersion, DocumentLink, DocumentAccess | ✅ (thư mục/ACL chi tiết 🗄️) |
| M17 | Workflow phê duyệt | `wf`: WorkflowDefinition, WorkflowStep, WorkflowInstance, WorkflowTask, WorkflowHistory, ApprovalDelegation | ✅ engine + hộp duyệt (màn hình cấu hình quy trình: API có, UI 🗄️) |
| M18 | Dashboard & báo cáo động | `rpt`: DataSource, DataSourceField, DataSourceJoin, Dashboard, Widget, Report, Share | Dashboard tổng quan ✅; Report builder 🗄️ |
| AI | AI Gateway & agents | `ai`: Provider, UsageBudget, Conversation, Message, UsageLog, ActionProposal | 🗄️ |

## Luồng đã chạy thật (giai đoạn 1)

### Kích hoạt dự án qua phê duyệt
1. Người có `prj.project.create` tạo dự án → trạng thái `PLANNING`, mã tự sinh `DA-YYYY-#####`; QLDA được thêm làm thành viên.
2. `prj.project.update` trình kích hoạt (yêu cầu có QLDA, ngày khởi công, ngày hoàn thành KH). Engine chọn định nghĩa quy trình theo loại chứng từ, công ty/chi nhánh/dự án, ngưỡng giá trị, độ ưu tiên; nếu bước nào **không có người duyệt hợp lệ** (người trình bị loại trừ) → từ chối trình với lý do `NO_APPROVER`.
3. Người duyệt thấy nhiệm vụ trong **Phê duyệt**; có thể Duyệt / Trả lại / Từ chối (bắt buộc lý do) / Ủy quyền. Chế độ ANY: một người duyệt là đủ, các nhiệm vụ song song chuyển `SKIPPED`; ALL: cần tất cả.
4. Duyệt bước cuối → handler `PROJECT_ACTIVATION` chuyển dự án sang `ACTIVE`, ghi audit trước/sau, thông báo người trình.
5. Chuyển trạng thái thủ công khác chỉ theo ma trận: ACTIVE↔ON_HOLD, ACTIVE→COMPLETED→CLOSED, PLANNING/ON_HOLD→CANCELLED (tạm dừng/hủy bắt buộc lý do). Dự án đã có giao dịch không thể xóa.
6. SLA: job nhắc việc quá hạn (tối đa 3 lần, cách nhau ≥ 4 giờ), ghi lịch sử `REMIND`.

### Tài liệu
Tải lên (whitelist phần mở rộng + kiểm tra magic bytes, ≤ 50 MB, tên lưu trữ do server sinh, SHA-256) → phiên bản mới → tải xuống bất kỳ phiên bản. Mức `RESTRICTED` chỉ người tải lên và người có `doc.document.manage` xem được. Tài liệu gắn dự án kế thừa phạm vi dữ liệu dự án.

## Luồng đích (giai đoạn 2–6) – quy tắc then chốt đã khóa ở CSDL
- **RFQ niêm phong:** NCC chỉ thấy báo giá của chính mình; mở thầu sau hạn; đánh giá → chọn thầu (workflow `QUOTE_AWARD`) → PO. *“Không cho nhà cung cấp xem báo giá của đối thủ.”*
- **Nghiệm thu → thanh toán:** KL nghiệm thu lũy kế ≤ KL hợp đồng + phát sinh (CHECK); một biên bản nghiệm thu chỉ vào một hồ sơ thanh toán (unique).
- **Kế hoạch thanh toán tuần:** chọn công nợ đến hạn, đối chiếu số dư tài khoản ngân hàng; `ScheduledAmount + PaidAmount ≤ Amount`; chi tiền thực tế chỉ được xác nhận qua tích hợp ngân hàng có thẩm quyền hoặc thao tác xác nhận của người dùng – hệ thống **không tự giả định** giao dịch thành công.
- **Sổ chi phí dự án:** PO → COMMITTED, nhập kho/nghiệm thu → INCURRED, chi tiền → SETTLED; điều chỉnh bằng bút toán đảo, không sửa/xóa.
- **AI:** chỉ đề xuất (`ai.ActionProposal`); CHECK bắt buộc `ConfirmedBy` trước khi `CONFIRMED/EXECUTED`; nghiệp vụ tài chính/pháp lý luôn qua workflow phê duyệt.
- **Báo cáo động:** chỉ truy vấn qua `rpt.DataSource` trỏ tới view `rpt.vw_*` đã khai báo (CHECK tên view) – không có SQL tùy ý.

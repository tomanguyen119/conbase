# 02 – Phân hệ & luồng nghiệp vụ

Trạng thái: ✅ chạy thật (API + UI + test) · 🗄️ đã có lược đồ CSDL, chờ triển khai API/UI.

| # | Phân hệ | Schema / bảng chính | Trạng thái |
|---|---|---|---|
| M01 | Quản trị hệ thống, RBAC | `core`: Tenant, Company, Branch, Department, AppUser, UserCompany, Role, Permission, RolePermission, UserGroup, RoleAssignment, RefreshToken, LoginLog, AuditLog, FiscalPeriod, NumberSequence, Setting, Lookup*, Notification, OutboxMessage, IntegrationEndpoint, ApiClient | ✅ (trừ màn hình công ty/chi nhánh/kỳ kế toán – có API) |
| M01b | Đối tác dùng chung | `core.Partner`, PartnerContact, PartnerBankAccount, PartnerEvaluation | ✅ (đánh giá NCC 🗄️) |
| M02 | CRM & cơ hội | `crm`: Opportunity, Activity, CapabilityProfile | ✅ cơ hội, pipeline, hoạt động (hồ sơ năng lực 🗄️) |
| M03 | Đấu thầu | `tnd`: TenderPackage, TenderTask, PriceRevision, Competitor | ✅ |
| M03b | BOQ / Dự toán | `est`: CostCode, Boq, BoqItem, Estimate, EstimateLine | ✅ BOQ phân cấp, phiên bản, đơn giá dự toán (định mức chi tiết EstimateLine 🗄️) |
| M04 | Cổng nhà cung cấp | `sup`: VendorRegistration, VendorProfile, VendorLegalDocument, VendorMaterial, VendorTrade (+ `core.AppUser.UserType = SUPPLIER`) | ✅ (tải tệp đính kèm từ cổng 🗄️) |
| M05 | Thầu phụ | `sub`: WorkPackage, WorkPackageItem, Violation, WarrantyClaim | 🗄️ |
| M06 | Dự án (trung tâm dữ liệu) | `prj`: Project, ProjectMember, Phase, WbsItem, WbsDependency, Milestone, ProjectTask, Risk | ✅ Project + Member; WBS/rủi ro 🗄️ |
| M07 | Hợp đồng | `ctr`: Contract, Appendix, PaymentTerm, Guarantee, ContractLine, Variation, VariationLine, Liquidation | 🗄️ |
| M08 | Danh mục vật tư | `mat`: Uom, UomConversion, Category, MaterialGroup, Brand, Manufacturer, Material, ClassificationSystem, MaterialCode, Certificate, PriceHistory | ✅ (chứng chỉ vật tư, quy đổi ĐVT 🗄️) |
| M09 | Mua hàng | `pur`: PurchasePlan, PurchaseRequest, Rfq, RfqInvitation, Quotation, BidEvaluation, RfqAward, PurchaseOrder, Delivery (+ lines) | ✅ RFQ vật tư → báo giá → so sánh → chọn thầu; PR/PO/giao hàng 🗄️ (giai đoạn 3) |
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

## Luồng đã chạy thật (giai đoạn 2)

### Danh mục vật tư & mã phân loại
1. `mat.material.manage` tạo vật tư (`DRAFT`), mã nội bộ tự sinh theo tiền tố nhóm (`THEP-00001`). Khi nhập tên, hệ thống gợi ý vật tư trùng/tương tự (cùng tên chuẩn hóa + quy cách + ĐVT bị chặn ở CSDL).
2. Kích hoạt (`ACTIVE`) mới được chọn vào RFQ/BOQ; `INACTIVE` giữ lịch sử. Vật tư đã dùng trong chứng từ không xóa được.
3. Mã quốc tế (UNSPSC 8 số, MasterFormat `NN NN NN`, OmniClass `NN-NN NN NN`, Uniclass `Pr_NN_NN_NN_NN`) bắt buộc chọn hệ phân loại và đúng cấu trúc. Mã nội bộ **không bao giờ** được gắn hệ quốc tế (CHECK). Mã mới ở trạng thái *chưa xác minh*; **người khác** có `mat.code.verify` mới xác minh được.
4. Giá tham khảo: nhập tay hoặc tự ghi từ kết quả chọn thầu RFQ đã duyệt (nguồn `RFQ_AWARD`).

### Cổng nhà cung cấp
1. NCC điền hồ sơ công khai (`/vendor-registration`, giới hạn tần suất) – chặn trùng MST với đối tác/hồ sơ đang chờ.
2. `sup.vendor.approve` duyệt → tạo/ghép `core.Partner` (vai trò SUPPLIER), tài khoản cổng `UserType=SUPPLIER` gắn `PartnerId`, mật khẩu tạm hiển thị **một lần**, bắt buộc đổi khi đăng nhập lần đầu (API trả `403 PASSWORD_CHANGE_REQUIRED` cho tới khi đổi).
3. NCC tự cập nhật hồ sơ năng lực, khai báo giấy tờ pháp lý (số, ngày hết hạn); nội bộ xác minh giấy tờ, xếp hạng/đình chỉ NCC; danh sách giấy tờ sắp hết hạn.
4. Người dùng cổng **chỉ** gọi được `/api/portal/*`; mọi API nội bộ trả 403 dù có token hợp lệ.

### RFQ niêm phong (*“Không cho nhà cung cấp xem báo giá của đối thủ.”*)
1. `pur.rfq.manage` tạo RFQ cho một dự án đang hoạt động (theo phạm vi dữ liệu), dòng vật tư ACTIVE, hạn nộp; mời NCC đã duyệt (NCC bị đình chỉ không mời được) → phát hành (`OPEN`), NCC nhận thông báo.
2. NCC xem RFQ được mời, nộp/nộp lại báo giá trước hạn (đơn giá từng dòng, VAT, thời gian giao, hiệu lực) hoặc từ chối. Truy vấn cổng luôn lọc theo `PartnerId` ở SQL; NCC không thấy danh sách NCC khác, số báo giá hay giá của ai khác.
3. Trước khi mở niêm phong, **cả người nội bộ** cũng chỉ thấy “đã nộp”, không thấy giá (API trả `null` cho giá, so sánh trả 422).
4. Đóng nhận báo giá → `pur.rfq.open` (tách khỏi `manage`) mở niêm phong, ghi audit.
5. Bảng so sánh: giá từng dòng, tổng, xếp hạng, điểm tổng (Giá 40% tự tính + năng lực/kinh nghiệm/tiến độ/chất lượng/lịch sử do người đánh giá chấm).
6. Đề xuất chọn (bắt buộc lý do) → workflow `QUOTE_AWARD`; người đề xuất không tự duyệt. Duyệt → RFQ `AWARDED`, giá ghi vào lịch sử giá vật tư, NCC thấy kết quả “Được chọn / Không được chọn” của **riêng mình**.

### CRM → Đấu thầu
1. Cơ hội theo giai đoạn (LEAD → QUALIFIED → PROPOSAL → TENDERING → NEGOTIATION → WON/LOST/CANCELLED; LOST/CANCELLED bắt buộc lý do), pipeline theo giá trị có trọng số xác suất, hoạt động chăm sóc.
2. Từ cơ hội tạo gói thầu (điền sẵn tên, bên mời thầu, giá trị). Gói thầu: phân công nhiệm vụ hồ sơ, đối thủ, giá dự thầu theo phiên bản – mỗi phiên bản trình workflow `TENDER_PRICE`; chỉ phiên bản đã duyệt mới thành giá dự thầu; nộp thầu chỉ khi đã có giá duyệt.
3. Kết quả WON/LOST tự đóng cơ hội liên quan.

### BOQ & dự toán
1. BOQ thuộc dự án hoặc gói thầu (theo phạm vi dữ liệu), dòng phân cấp (nhóm/hạng mục), gắn mã chi phí và vật tư ACTIVE.
2. Đơn giá dự toán = vật liệu + nhân công + máy + chi phí chung % + lợi nhuận % (cùng công thức ở server và giao diện); thành tiền dòng/tổng tự tính lại ở server.
3. `est.estimate.approve` duyệt → `LOCKED` không sửa được; muốn sửa phải tạo phiên bản mới (sao chép toàn bộ cây).

### Giới hạn đã biết (chuyển sang giai đoạn sau)
- RFQ thầu phụ (`SUBCONTRACT`) và gói công việc thầu phụ: giai đoạn 3; RFQ hiện chỉ cho vật tư.
- Chưa có tải tệp đính kèm từ cổng NCC (giấy tờ chỉ khai báo số hiệu/ngày hết hạn; `DocumentId` luôn rỗng).
- Chưa có truy cập RFQ qua đường link cho NCC chưa có tài khoản.
- Định mức chi tiết (`est.EstimateLine`) chưa có giao diện; đơn giá nhập theo 3 thành phần.
- Giao việc hồ sơ thầu nhập tên người phụ trách tự do, chưa có bộ chọn người dùng.
- Tenant tạo trước giai đoạn 2: vai trò DIRECTOR không tự nhận thêm quyền mới (`mat.code.verify`, `pur.rfq.open`…) – quản trị cần gán trong **Vai trò**.

## Luồng đích (giai đoạn 3–6) – quy tắc then chốt đã khóa ở CSDL
- **Chọn thầu → PO:** kết quả `QUOTE_AWARD` đã duyệt là đầu vào duy nhất của đơn mua hàng.
- **Nghiệm thu → thanh toán:** KL nghiệm thu lũy kế ≤ KL hợp đồng + phát sinh (CHECK); một biên bản nghiệm thu chỉ vào một hồ sơ thanh toán (unique).
- **Kế hoạch thanh toán tuần:** chọn công nợ đến hạn, đối chiếu số dư tài khoản ngân hàng; `ScheduledAmount + PaidAmount ≤ Amount`; chi tiền thực tế chỉ được xác nhận qua tích hợp ngân hàng có thẩm quyền hoặc thao tác xác nhận của người dùng – hệ thống **không tự giả định** giao dịch thành công.
- **Sổ chi phí dự án:** PO → COMMITTED, nhập kho/nghiệm thu → INCURRED, chi tiền → SETTLED; điều chỉnh bằng bút toán đảo, không sửa/xóa.
- **AI:** chỉ đề xuất (`ai.ActionProposal`); CHECK bắt buộc `ConfirmedBy` trước khi `CONFIRMED/EXECUTED`; nghiệp vụ tài chính/pháp lý luôn qua workflow phê duyệt.
- **Báo cáo động:** chỉ truy vấn qua `rpt.DataSource` trỏ tới view `rpt.vw_*` đã khai báo (CHECK tên view) – không có SQL tùy ý.

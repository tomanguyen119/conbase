# 02 – Phân hệ & luồng nghiệp vụ

Trạng thái: ✅ chạy thật (API + UI + test) · 🗄️ đã có lược đồ CSDL, chờ triển khai API/UI.

| # | Phân hệ | Schema / bảng chính | Trạng thái |
|---|---|---|---|
| M01 | Quản trị hệ thống, RBAC | `core`: Tenant, Company, Branch, Department, AppUser, UserCompany, Role, Permission, RolePermission, UserGroup, RoleAssignment, RefreshToken, LoginLog, AuditLog, FiscalPeriod, NumberSequence, Setting, Lookup*, Notification, OutboxMessage, IntegrationEndpoint, ApiClient; `HrEmployee`, `IntegrationSyncRun` (V008) | ✅ |
| M01b | Đối tác dùng chung | `core.Partner`, PartnerContact, PartnerBankAccount, PartnerEvaluation | ✅ (đánh giá NCC 🗄️) |
| M02 | CRM & cơ hội | `crm`: Opportunity, Activity, CapabilityProfile | ✅ cơ hội, pipeline, hoạt động (hồ sơ năng lực 🗄️) |
| M03 | Đấu thầu | `tnd`: TenderPackage, TenderTask, PriceRevision, Competitor | ✅ |
| M03b | BOQ / Dự toán | `est`: CostCode, Boq, BoqItem, Estimate, EstimateLine | ✅ BOQ phân cấp, phiên bản, đơn giá dự toán (định mức chi tiết EstimateLine 🗄️) |
| M04 | Cổng nhà cung cấp | `sup`: VendorRegistration, VendorProfile, VendorLegalDocument, VendorMaterial, VendorTrade (+ `core.AppUser.UserType = SUPPLIER`) | ✅ (gồm tải tệp đính kèm, đơn đặt hàng trên cổng) |
| M05 | Thầu phụ | `sub`: WorkPackage, WorkPackageItem, Violation, WarrantyClaim | ✅ gói thầu phụ + RFQ thầu phụ (vi phạm, bảo hành 🗄️) |
| M06 | Dự án (trung tâm dữ liệu) | `prj`: Project, ProjectMember, Phase, WbsItem, WbsDependency, Milestone, ProjectTask, Risk | ✅ Project + Member; WBS/rủi ro 🗄️ |
| M07 | Hợp đồng | `ctr`: Contract, Appendix, PaymentTerm, Guarantee, ContractLine, Variation, VariationLine, Liquidation | ✅ (gồm quyết toán → thanh lý) |
| M08 | Danh mục vật tư | `mat`: Uom, UomConversion, Category, MaterialGroup, Brand, Manufacturer, Material, ClassificationSystem, MaterialCode, Certificate, PriceHistory | ✅ (chứng chỉ vật tư, quy đổi ĐVT 🗄️) |
| M09 | Mua hàng | `pur`: PurchasePlan, PurchaseRequest, Rfq, RfqInvitation, Quotation, BidEvaluation, RfqAward, PurchaseOrder, Delivery (+ lines) | ✅ PR → RFQ → chọn thầu → PO (kế hoạch mua, giao hàng 🗄️ – giao hàng ở giai đoạn 4 cùng kho) |
| M10 | Kho | `inv`: Warehouse, Lot, Serial, StockDocument, StockBalance, StockLedger, StockCount, MinStockLevel | ✅ (serial 🗄️) |
| M11 | Thi công | `ops`: SiteDiary, SiteDiaryManpower, ProgressEntry, QualityInspection, NonConformance, SafetyRecord, Incident, SitePhoto | ✅ |
| M12 | Nghiệm thu & khối lượng | `acp`: Acceptance, AcceptanceLine, PaymentClaim, PaymentClaimAcceptance, FinalSettlement | ✅ |
| M13 | Tài chính & chi phí | `fin`: Budget, BudgetLine, ApInvoice, ArInvoice, Payable, Receivable, ProjectLedger, CostForecast, LaborCostImport | ✅ sổ chi phí COMMITTED/INCURRED/SETTLED, ngân sách phiên bản, công nợ, hóa đơn mua vào, dự báo, chi phí nhân công (hóa đơn bán ra 🗄️) |
| M14 | Kế hoạch thanh toán tuần | `pay`: BankAccount, BankTransaction, PaymentPlan, PaymentPlanLine, PaymentOrder, PaymentVoucher | ✅ (API ngân hàng/sao kê 🗄️) |
| M15 | Thiết bị | `eqp`: Equipment, Assignment, Maintenance, UsageLog, Depreciation, OperatingCost | ✅ (khấu hao 🗄️) |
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
4. Đóng nhận báo giá → `pur.rfq.open` (tách khỏi `manage`) mở niêm phong, ghi audit. **Bốn mắt (V098)**: người lập RFQ không tự mở niêm phong (`RFQ_OPEN_SAME_USER`); màn hình ẩn nút với người lập và báo cần người khác mở.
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
- Chưa có truy cập RFQ qua đường link cho NCC chưa có tài khoản. *Rà soát 18/12/2026: giữ nguyên có chủ đích* – NCC đăng ký qua cổng công khai, được duyệt và có tài khoản riêng (đổi mật khẩu lần đầu) rồi mới xem RFQ; không phát hành đường link vô danh tới dữ liệu báo giá.
- ~~Định mức chi tiết chưa có giao diện~~ Đã có: thư viện định mức (V076) và phân tích đơn giá theo hao phí trên bảng dự toán (V077) – xem docs/19.
- ~~Giao việc hồ sơ thầu nhập tên người phụ trách tự do, chưa có bộ chọn người dùng.~~ Đã có (18/12/2026): bộ chọn người dùng nội bộ (`GET /api/lookups/staff`, chỉ tài khoản nội bộ gọi được) cho việc chuẩn bị gói thầu, người phụ trách nghĩa vụ hợp đồng và người phụ trách hạng mục WBS.
- Tenant tạo trước giai đoạn 2: vai trò DIRECTOR không tự nhận thêm quyền mới (`mat.code.verify`, `pur.rfq.open`…) – quản trị cần gán trong **Vai trò**.

## Luồng đã chạy thật (giai đoạn 3)

### Đề nghị mua → RFQ → chọn thầu → đơn mua hàng
1. `pur.request.create` lập đề nghị mua (PR) cho dự án trong phạm vi: vật tư ACTIVE, số lượng, đơn giá dự kiến, có thể gắn hạng mục BOQ đã duyệt và mã chi phí → trình workflow `PURCHASE_REQUEST` (người trình không tự duyệt).
2. PR đã duyệt → lập RFQ từ PR (dòng RFQ giữ liên kết `PrLineId`, khối lượng còn lại) **hoặc** lập PO trực tiếp từ PR. Khối lượng đã giữ chỗ không vượt khối lượng đề nghị.
3. Chọn thầu (`QUOTE_AWARD`) đã duyệt → PO từ kết quả chọn: **đúng đơn giá đã chọn**, khối lượng còn lại; sửa nháp không được vượt khối lượng chọn thầu (`QTY_EXCEEDS_AWARD`) hay đổi giá. Một kết quả chọn chỉ thành PO **hoặc** hợp đồng, không cả hai (`AWARD_HAS_CONTRACT` / `AWARD_HAS_PO`). Kết quả chọn thầu phụ không lập được PO (`AWARD_IS_SUBCONTRACT`).
4. Trình PO → workflow `PURCHASE_ORDER`. **Khi duyệt**, mỗi dòng PO ghi một bút toán `COST/COMMITTED` (giá trị chưa VAT) vào `fin.ProjectLedger`; unique index chặn ghi trùng. Gửi NCC (`SENT`) → NCC thấy đơn trên cổng.
5. Hủy PO đã duyệt (chưa nhận hàng, bắt buộc lý do) → **bút toán đảo** số âm, không xóa/sửa bút toán cũ; khối lượng trả lại PR/kết quả chọn. Kỳ kế toán đã khóa → không ghi sổ.

### Chiết khấu / vận chuyển / chi phí khác của báo giá → dòng điều chỉnh (V098)
Báo giá tính `tổng = Σ dòng + VAT + vận chuyển + chi phí khác − chiết khấu`; ba khoản sau được cộng **sau VAT**. Trước V098, hợp đồng / đơn mua lập từ kết quả chọn chỉ lấy Σ dòng, nên lệch với tổng đã duyệt. Ví dụ: 1.000 m² × 95.000, VAT 8%, chiết khấu 10 tr → báo giá 92,6 tr, hợp đồng ra 102,6 tr.

Thiết kế đã chọn:
- **Đơn giá dòng giữ nguyên như báo giá.** Hợp đồng / đơn mua có thêm bảng dòng điều chỉnh (`ctr.ContractAdjustment`, `pur.PurchaseOrderAdjustment`), mỗi khoản khác 0 một dòng:
  - `DISCOUNT` mang số âm; `SHIPPING`, `OTHER` mang số dương.
  - Lưu cả số như trên báo giá (`GrossAmount`, coi là **đã gồm VAT** vì được cộng sau VAT) và giá trị chưa VAT `Amount = Gross / (1 + VAT%)`, làm tròn theo tiền tệ (VND 0 số lẻ, khác 2).
  - Không tự đặt thuế suất: dùng thuế suất của chứng từ / dòng.
- **Hợp đồng**: quy về chưa VAT theo thuế suất của hợp đồng.
  - Theo đơn giá: `OriginalValue = Σ dòng + Σ điều chỉnh`.
  - Trọn gói: giá trị trúng đã gồm điều chỉnh.
  - Ví dụ trên: giá trị 85.740.741, dòng chiết khấu −9.259.259; × 1,08 = 92.600.000 = kết quả duyệt.
  - Sửa nháp (kể cả đổi VAT) thì máy chủ tính lại; giá trị sau điều chỉnh âm thì bị từ chối.
- **Đơn mua**:
  - Khoản gộp chia theo nhóm thuế suất của dòng, tỷ lệ theo giá trị; nhóm cuối nhận phần dư.
  - VAT của đơn = Σ VAT dòng + Σ VAT dòng điều chỉnh.
  - Đơn đặt một phần kết quả: phần của đơn = `round(khoản × giá trị đặt lũy kế / giá trị kết quả) − phần các đơn trước đã mang`, nên đơn cuối chốt đúng số báo giá.
  - Dòng điều chỉnh do máy chủ tính lại mỗi lần lưu, không nhận từ client.
- **Sổ cam kết**: duyệt hợp đồng / đơn ghi COMMITTED = giá trị sau điều chỉnh. Đơn mua ghi thêm 1 bút toán cho mỗi dòng điều chỉnh.
- **Nghiệm thu thầu phụ theo đơn giá**: mỗi biên bản gánh `AdjustmentAmount = round(giá trị nghiệm thu lũy kế × Σ điều chỉnh / giá trị dòng HĐ) − phần các biên bản đã duyệt trước`.
  - Phần này được chặn ở Σ điều chỉnh khi đủ khối lượng, và đã gồm trong `TotalAmount`.
  - Hồ sơ thanh toán / quyết toán dựng trên tổng nghiệm thu nên kết thúc đúng giá trị hợp đồng. Ví dụ: 400 m² → −3.703.704; 600 m² → −5.555.555.
- **Chưa làm**: phiếu nhập kho, ghép hóa đơn mua vào, quyết toán NCC vẫn tính theo đơn giá dòng (dòng điều chỉnh của đơn chưa vào đối chiếu 3 chiều). Hợp đồng / đơn lập trước V098 không được bổ sung tự động.

### Gói thầu phụ → RFQ thầu phụ → hợp đồng thầu phụ
1. `sub.package.manage` tạo gói (`GT-001`…) gồm hai loại hạng mục:
   - **Lấy từ dự toán**: hạng mục công việc của BOQ đã duyệt/khóa của dự án (không chọn dòng nhóm). Màn hình liệt kê theo BOQ/nhóm với khối lượng **còn lại** (`GET /api/work-packages/sources`); khối lượng một hạng mục chỉ giao một lần trên các gói còn hiệu lực (`QTY_EXCEEDS_BOQ`). Mô tả, ĐVT, đơn giá lấy từ dự toán, không sửa trên gói.
   - **Hạng mục mới ngoài dự toán** (V029): số hiệu (trống → `PS.1`, `PS.2`…, duy nhất trong gói), mô tả, ĐVT, đơn giá dự kiến, khối lượng. Không làm thay đổi dự toán; muốn đưa vào dự toán thì lập BOQ phát sinh/phiên bản mới ở *Dự toán công trình*.
   Ngân sách mặc định = Σ KL × đơn giá (dự toán hoặc dự kiến).
2. Lập RFQ `SUBCONTRACT` từ gói (gói → `BIDDING`): dòng dự toán giữ liên kết BOQ, dòng hạng mục mới gửi theo mô tả + ĐVT; chỉ mời được đối tác **thầu phụ** đã duyệt; niêm phong như RFQ vật tư.
3. Chọn thầu được duyệt → gói `AWARDED` → hợp đồng thầu phụ từ kết quả chọn: hình thức **đơn giá** (dòng theo hạng mục BOQ, giá đã chọn) hoặc **trọn gói** nếu có dòng không gắn BOQ (gói có hạng mục mới).

### Hợp đồng, phát sinh, bảo lãnh
1. Loại: `MAIN` (doanh thu, đối tác chủ đầu tư/khách hàng, có thể gắn gói thầu đã **trúng**), `SUBCONTRACT`, `SUPPLY`, `SERVICE` (chi phí); vai trò đối tác phải khớp loại. Đơn giá: giá trị = Σ dòng; trọn gói: nhập giá trị. Đợt thanh toán: tổng % ≤ 100, tổng tiền ≤ giá trị.
2. Trình (cần ngày ký, giá trị > 0) → workflow `CONTRACT`; duyệt → `ACTIVE`, ghi `COMMITTED` (doanh thu hoặc chi phí), gói thầu phụ → `CONTRACTED`.
3. Phát sinh (`ADDITION` > 0, `OMISSION` < 0, `ADJUSTMENT`), có thể thay đổi khối lượng dòng và gia hạn; không giảm dưới khối lượng đã nghiệm thu; hạng mục đã có trong HĐ dùng đúng đơn giá dòng HĐ (`VARIATION_PRICE_MISMATCH`), đơn giá mới → hạng mục BOQ riêng; workflow `VARIATION` → duyệt: cập nhật khối lượng/giá trị hiện hành, sinh **phụ lục** `PL-xx`, ghi chênh lệch vào sổ (`VARIATION`).
4. Trạng thái: ACTIVE ↔ SUSPENDED, → COMPLETED, → TERMINATED (cần `ctr.contract.approve` + lý do, không có phát sinh chờ duyệt, chưa nghiệm thu; ghi bút toán đảo). Hợp đồng không xóa qua API.
5. Bảo lãnh (tạm ứng, thực hiện HĐ, bảo hành…): ngân hàng, số, giá trị, hạn; cảnh báo sắp hết hạn; giải tỏa có ghi nhận.

### Sổ chi phí dự án – điều kiện “xong” của giai đoạn
`GET /api/projects/{id}/cost-summary` so khớp sổ `COMMITTED` với chứng từ: Σ bút toán nguồn PO = Σ giá trị chưa VAT của PO đã duyệt trở đi; Σ bút toán HĐ + phát sinh = Σ giá trị hiện hành HĐ đang hiệu lực. Test tích hợp và E2E kiểm tra khớp sau duyệt, hủy, phát sinh, chấm dứt; tab **Chi phí** của dự án hiển thị trạng thái khớp.

### Cổng NCC/thầu phụ (bổ sung)
- **Đơn đặt hàng:** chỉ đơn của chính đối tác, từ trạng thái `SENT` trở đi (nháp/chờ duyệt không hiển thị).
- **Tài liệu:** tải tệp lên (cùng kiểm tra định dạng, ≤ 50 MB), lưu là tài liệu `CONFIDENTIAL` không gắn dự án; chỉ đối tác đó và nội bộ có quyền xem; đối tác khác tải → 404. Có thể đính kèm tệp của mình vào giấy tờ pháp lý (tệp của đối tác khác bị từ chối).

### Giới hạn đã biết giai đoạn 3
- ~~Thanh lý hợp đồng chuyển sang giai đoạn 5~~ Đã có: biên bản thanh lý hợp đồng (V046).
- Sổ chi phí mới ghi giai đoạn `COMMITTED`; `INCURRED` (nhập kho, nghiệm thu) và `SETTLED` (chi tiền) ghi ở giai đoạn 4–5.
- ~~Kế hoạch mua hàng và giao hàng chưa có giao diện~~ Đã có: kế hoạch mua / phân công (V032), theo dõi đợt giao hàng (V034).
- Quyền mới được cấp tự động cho các vai trò mẫu (DIRECTOR, PROCUREMENT…) khi API khởi động; vai trò tự tạo cần quản trị gán trong **Vai trò**.

## Luồng đã chạy thật (giai đoạn 4)

### Kho – điều kiện “xong”: tồn kho = tổng sổ kho
- **Kho**: kho tổng (dùng chung công ty) và kho công trình (thuộc một dự án, theo phạm vi dữ liệu của dự án). Mã tự cấp `KHO-###`. Chỉ đóng được kho đã hết tồn và không còn chứng từ nháp.
- **Chứng từ kho** (lưu nháp → **ghi sổ**; đã ghi sổ thì không sửa/xóa, sai thì lập chứng từ ngược chiều): nhập mua theo PO (`from-po` lập sẵn số còn lại của từng dòng), trả hàng NCC, xuất cho công trình, nhập trả từ công trình, chuyển kho (ghi sổ phiếu xuất tự tạo + ghi sổ phiếu nhận đối ứng), hao hụt/hư hỏng, điều chỉnh (chỉ sinh từ kiểm kê).
- **Ghi sổ**: mỗi dòng tạo một bút toán bất biến trong `inv.StockLedger` và cập nhật `inv.StockBalance` (kho × vật tư × lô) trong cùng giao dịch; giá vốn **bình quân gia quyền di động**; lần xuất lấy hết số lượng lấy toàn bộ giá trị còn lại (không để sót tiền lẻ). Xuất vượt tồn → `INSUFFICIENT_STOCK`.
- **Ràng buộc nhập theo PO**: PO đã duyệt/đã gửi/nhận một phần; đơn vị dòng PO = đơn vị cơ sở của vật tư; lũy kế nhận ≤ số đặt (`QTY_EXCEEDS_PO`), trả ≤ đã nhận (`QTY_EXCEEDS_RECEIVED`); trạng thái PO tự chuyển `PARTIALLY_RECEIVED` / `RECEIVED`.
- **Kho công trình** chỉ xuất cho / nhận trả từ chính dự án của nó.
- **Kiểm kê**: mở phiên chụp số tồn, **kho tạm dừng ghi sổ** (`WAREHOUSE_COUNTING`).
  - Hoàn tất khi không chênh lệch: phiên `COMPLETED`, kho mở lại.
  - **Có chênh lệch (V098)**: phiên chuyển `PENDING_APPROVAL` và trình quy trình `STOCK_COUNT`. Mặc định 1 bước Ban lãnh đạo; người trình không tự duyệt. Kho vẫn khóa ghi sổ và số đếm không sửa được (`COUNT_PENDING_APPROVAL`).
  - **Khi duyệt** mới lập + ghi sổ phiếu điều chỉnh theo giá bình quân (sổ kho, sổ chi phí dự án, định khoản), phiên chuyển `ADJUSTED`, người lập được báo.
  - Từ chối / trả lại / hủy: phiên về `COUNTING` để đếm lại rồi trình lại.
  - Kỳ kế toán đã khóa thì chặn cả khi trình lẫn khi duyệt.
  - Phiếu điều chỉnh: `totalAmount` = Σ |giá trị| (giữ nghĩa cũ), thêm giá trị tăng / giảm / ròng.
- **Báo cáo**: tồn kho (lọc dưới định mức), thẻ kho (số dư chạy), Nhập – Xuất – Tồn theo kỳ, **đối chiếu tồn ↔ sổ kho** (`/api/inventory/reconciliation`, banner trên màn hình Kho).
- **Chi phí phát sinh**: xuất cho công trình, nhập trả, hao hụt, điều chỉnh gắn dự án ghi bút toán `INCURRED` nguồn `STOCK` = giá trị xuất − giá trị nhập; tab **Chi phí** của dự án đối chiếu sổ ↔ chứng từ kho.

### Thi công – điều kiện “xong”: tiến độ dự án tính từ ProgressEntry
- **WBS** dạng cây (tối đa 10 cấp, chống vòng lặp), trọng số, mốc; chỉ xóa hạng mục lá chưa có báo cáo.
- **Báo cáo tiến độ** chỉ cho hạng mục lá: % lũy kế (không thấp hơn % đã xác nhận, ngày không trước lần xác nhận gần nhất), tùy chọn gắn công tác BOQ + khối lượng (lũy kế ≤ khối lượng BOQ). Một hạng mục chỉ có một báo cáo đang chờ (`PROGRESS_PENDING`). **Bốn mắt**: người báo cáo không xác nhận báo cáo của mình (`FOUR_EYES`).
- **Tính tiến độ**: lá = báo cáo đã xác nhận mới nhất; cha/dự án = Σ(trọng số × con)/Σ trọng số (trọng số đều nếu tất cả bằng 0), làm tròn 2 số; `prj.Project.ProgressPercent` được cập nhật khi xác nhận; API trả kèm `computedPercent` và cờ `reconciled`.
- **Nhật ký công trường**: mỗi ngày một nhật ký (thời tiết, nhân lực theo tổ/thầu phụ, máy móc, vướng mắc, chỉ đạo), gửi → xác nhận/trả lại bởi người khác người lập.
- **QA/QC**: phiếu kiểm tra (vật liệu đầu vào gắn phiếu nhập – kết quả cập nhật trạng thái QC của lô; công việc; điểm dừng; nghiệm thu hoàn thành), **NCR** (mở → đang khắc phục → đóng, quá hạn được đánh dấu).
- **An toàn**: hồ sơ (kiểm tra, họp đầu ca, vi phạm, huấn luyện, giấy phép); vi phạm/kiểm tra mở đến khi đóng với biện pháp khắc phục. **Sự cố**: mức Cao/Nghiêm trọng hoặc có người bị thương → thông báo ngay cho quản lý dự án; chuyển *Đã xử lý* bắt buộc nguyên nhân gốc + biện pháp.

### Thiết bị
- Hồ sơ thiết bị (tự có / thuê / thuê tài chính – thuê phải có bên cho thuê), tình trạng, thanh lý (giữ lịch sử).
- Điều động về dự án (chỉ khi *Sẵn sàng*), thu hồi; nhật ký máy (chỉ khi đang điều động, mỗi ngày một dòng); lịch bảo dưỡng → hoàn thành/hủy.
- **Chi phí vận hành** (nhiên liệu, thuê máy, sửa chữa, vận hành, vận chuyển…) chỉ ghi cho dự án mà thiết bị được điều động tới vào ngày chi; ghi ngay `INCURRED` nguồn `EQUIPMENT` (kiểm tra kỳ kế toán của ngày chi); **không sửa – chỉ đảo bút toán**.

### Giới hạn đã biết giai đoạn 4
Xem [docs/08 mục 1a](08-roadmap-risks-deployment.md): chưa có serial, chưa quy đổi ĐVT, chưa khấu hao, đơn giá ngày thiết bị không tự ghi chi phí, chi phí bảo dưỡng không tự vào dự án.

## Luồng đã chạy thật (giai đoạn 5) – điều kiện “xong”: không thể thanh toán trùng; chi tiền chỉ xác nhận qua ngân hàng/người dùng

```mermaid
flowchart LR
  AC[Biên bản nghiệm thu<br/>KL × đơn giá HĐ] -->|duyệt: INCURRED| CL[Hồ sơ thanh toán<br/>tạm ứng · giữ lại · VAT]
  CL -->|duyệt / CĐT xác nhận| DB[Công nợ phải trả / phải thu]
  INV[Hóa đơn mua vào ≤ PO] --> DB
  DB --> PL[Kế hoạch chi tuần<br/>≤ tiền khả dụng]
  PL -->|duyệt| OR[Lệnh chi<br/>giữ chỗ số dư]
  OR -->|người khác người lập + số tham chiếu NH| PV[Phiếu chi + giao dịch NH<br/>SETTLED]
  DB --> ST[Quyết toán → thanh lý HĐ<br/>giữ lại bảo hành → công nợ]
```

- **Nghiệm thu** (`/api/acceptances`): nội bộ (theo BOQ, không giá trị), thầu phụ, với CĐT. Khối lượng lũy kế – **kể cả biên bản đang chờ duyệt** – không vượt khối lượng HĐ + phát sinh đã duyệt (`ACCEPTANCE_EXCEEDS_CONTRACT`). Duyệt → bút toán `INCURRED` nguồn `ACCEPTANCE` (thầu phụ) hoặc doanh thu thực hiện (CĐT). Thu hồi biên bản đã duyệt = đảo bút toán; không thu hồi được biên bản đã vào hồ sơ thanh toán.
- **Tạm ứng** (`POST /api/contracts/{id}/advance`): tối đa % tạm ứng của HĐ, **một lần mỗi HĐ** (`ADVANCE_EXISTS`, unique ở CSDL).
- **Hồ sơ thanh toán** (`/api/payment-claims`): chọn các biên bản đã duyệt chưa thanh toán (**mỗi biên bản một hồ sơ** – `ACCEPTANCE_ALREADY_CLAIMED`); server tính (preview là cùng một hàm): giá trị nghiệm thu − thu hồi tạm ứng (không vượt tạm ứng đã chi còn lại) − giữ lại bảo hành − khấu trừ + VAT. Chiều chi: duyệt → công nợ phải trả. Chiều thu: duyệt nội bộ → *Đã gửi CĐT* → CĐT xác nhận số tiền (`acp.claim.certify`) → công nợ phải thu; CĐT từ chối trả biên bản lại.
- **Công nợ** (`/api/payables`, `/api/receivables`): `ScheduledAmount + PaidAmount ≤ Amount` (CHECK + cập nhật có điều kiện); hủy chỉ khi chưa lên kế hoạch/chưa trả. **Thu tiền** ghi giao dịch ngân hàng có số tham chiếu (không trùng trên cùng tài khoản), không vượt số còn phải thu.
- **Hóa đơn mua vào** (`/api/ap-invoices`): trùng (NCC, ký hiệu, số) bị từ chối; tổng hóa đơn theo PO ≤ giá trị PO; hóa đơn không theo PO ghi `INCURRED`.
- **Tài khoản ngân hàng** (`/api/bank-accounts`): số dư = đầu kỳ + giao dịch đã ghi; khả dụng = số dư − tối thiểu phải giữ − lệnh chi đang xử lý. Giao dịch tay không làm âm khả dụng (`INSUFFICIENT_BALANCE`); hủy giao dịch thủ công bằng bút toán, giao dịch gắn chứng từ không hủy được; không sửa số dư đầu kỳ khi đã có giao dịch.
- **Kế hoạch thanh toán tuần** (`/api/payment-plans`): một kế hoạch mỗi công ty × tuần ISO (`PLAN_WEEK_EXISTS`), không lập cho tuần đã qua. Thêm khoản chi = **giữ chỗ** trên công nợ (`PAYABLE_OVER_SCHEDULED`, một công nợ một dòng mỗi kế hoạch). Người duyệt (khác người lập) chỉnh số duyệt ≤ đề xuất; khi duyệt, tổng duyệt + đã duyệt ở kế hoạch khác ≤ tiền khả dụng (`INSUFFICIENT_FUNDS`). Từ chối/hủy trả lại phần giữ chỗ.
- **Lệnh chi** (`/api/payment-orders`): mỗi dòng chỉ một lệnh đang sống (`ORDER_EXISTS`, khóa dòng – test 5 lệnh song song chỉ 1 thành công); lập lệnh **không** ghi tiền. *Đã gửi NH* vẫn chưa là đã chi. **Xác nhận chi** chỉ bởi người có `pay.order.confirm` **khác người lập lệnh**, bắt buộc số tham chiếu ngân hàng (unique theo tài khoản – `DUPLICATE_BANK_REFERENCE`) → trong một giao dịch: phiếu chi, giao dịch ngân hàng, `PaidAmount` công nợ, `SETTLED` sổ dự án. Xác nhận lần hai → `ALREADY_CONFIRMED` (2 xác nhận song song: một 200, một 409). *Thất bại* (có lý do) mở lại dòng để lập lệnh mới.
- **Ngân sách** (`/api/projects/{id}/budgets`): phiên bản ORIGINAL → REVISED, duyệt qua workflow; phiên bản cũ thành SUPERSEDED, `Project.BudgetAmount` theo phiên bản đã duyệt. **Báo cáo chi phí** (`/cost-report`): ngân sách – cam kết – thực hiện – đã chi theo mã chi phí, dự báo EAC (`/cost-forecasts`).
- **Chi phí nhân công từ HrOnline** (`/api/projects/{id}/labor-costs`): mỗi dự án × kỳ kế toán một lô (`LABOR_BATCH_EXISTS`), kỳ khóa bị từ chối, ghi `INCURRED` nguồn `LABOR`.
- **Quyết toán** (`/api/contracts/{id}/settlement`): lập nháp bất kỳ lúc nào; trình duyệt khi mọi hồ sơ đã thanh toán (`CLAIM_UNPAID`); duyệt → HĐ `LIQUIDATED`, phần giữ lại bảo hành thành công nợ (hạn = hết bảo hành), cam kết = giá trị quyết toán.
- **Đối chiếu**: `GET /api/projects/{id}/cost-summary` bổ sung `settledCost`, `paymentReconciled` (Σ SETTLED = Σ phiếu chi đã xác nhận), `contractReconciled` (HĐ đã thanh lý theo giá trị quyết toán).

## Luồng đã chạy thật (giai đoạn 6) – điều kiện “xong”: không có đường SQL tùy ý; AI không tự thực thi nghiệp vụ rủi ro

### Báo cáo động
- **Danh mục nguồn** (`rpt.DataSource` + `rpt.DataSourceField`): 10 nguồn trỏ tới view `rpt.vw_*` (dự án, sổ chi phí, công nợ phải trả/thu, đơn mua, hợp đồng, tồn kho, lệnh chi, nghiệm thu, sự cố); mỗi nguồn có quyền yêu cầu, cột tenant/công ty/dự án để áp phạm vi, giới hạn dòng; mỗi trường khai báo kiểu, lọc được, nhóm được, phép gộp cho phép.
- **Truy vấn** là một đặc tả có kiểu (cột: trường + phép gộp `SUM/AVG/MIN/MAX/COUNT/COUNT_DISTINCT` hoặc gom theo `DAY/MONTH/QUARTER/YEAR`; bộ lọc theo toán tử cho phép của kiểu dữ liệu; sắp xếp theo chỉ số cột; giới hạn dòng). `QueryValidator` đối chiếu với danh mục, `ReportSql.Compile` sinh SQL **chỉ từ tên đã kiểm duyệt** + tham số; luôn thêm điều kiện tenant, công ty và dự án trong phạm vi người xem.
- **Chạy** trong giao dịch chỉ đọc với `EXECUTE AS USER = 'conbase_report_reader'` (user không login, chỉ có `SELECT` trên `rpt.vw_*`).
- **Báo cáo** lưu đặc tả + kiểu hiển thị, chia sẻ cho cả công ty hoặc người/vai trò cụ thể (quyền xem/sửa); xuất Excel/CSV. Người xem luôn chỉ thấy số liệu trong phạm vi của chính mình, kể cả với báo cáo được chia sẻ.
- **Bảng điều khiển động**: lưới 12 cột, widget = nguồn + đặc tả + kiểu (KPI, tiến độ so mục tiêu, cột, đường, vùng, tròn, vành khuyên, bảng); sắp xếp lại, chia sẻ như báo cáo. Biểu đồ một trục, bảng màu cố định 8 màu (hơn 8 lát gộp thành “Khác”), luôn có nút “Xem dạng bảng”.

### AI Gateway & trợ lý
- **Nhà cung cấp**: Anthropic (Messages API), OpenAI, Azure OpenAI, máy chủ tương thích OpenAI. Một nhà cung cấp hoạt động mỗi tenant; khóa API mã hóa AES-GCM, không bao giờ trả về trình duyệt (chỉ `••••` + 4 ký tự cuối); địa chỉ máy chủ phải `https` (chỉ cho `http` với loopback).
- **Ngân sách theo tháng** (giờ Việt Nam): giới hạn token và/hoặc chi phí USD; kiểm tra **trước mỗi lần gọi**; tháng mới tự kế thừa giới hạn tháng gần nhất; chưa có ngân sách → trợ lý không chạy. Mỗi lần gọi ghi `ai.UsageLog` (người dùng, mô hình, chức năng, token, chi phí).
- **Hội thoại**: tối đa 6 vòng gọi công cụ mỗi câu hỏi; lịch sử 40 tin gần nhất. Công cụ: tìm/xem dự án, liệt kê nguồn dữ liệu, chạy truy vấn báo cáo (cùng bộ kiểm duyệt ở trên, ≤ 200 dòng), việc chờ duyệt của tôi, `propose_action`. **Mọi công cụ chạy với quyền và phạm vi của người hỏi.**
- **Đề xuất** (`ai.ActionProposal`): chỉ hai loại – tạo **phiếu đề nghị mua nháp**, tạo **kế hoạch thanh toán tuần nháp**. Khi lưu đề xuất, payload được chuẩn hóa và kiểm tra người hỏi có quyền + phạm vi dự án. Người có quyền đích bấm **Xác nhận** → trong một giao dịch: `PROPOSED → CONFIRMED → EXECUTED`, gọi đúng service nghiệp vụ như khi nhập tay (chứng từ ở trạng thái **nháp**, vẫn phải trình duyệt theo workflow). Lỗi → rollback, đề xuất vẫn chờ. Xác nhận lần hai → 409; quá 7 ngày → 422 hết hạn. Từ chối kèm lý do tùy chọn.

### Giới hạn đã biết giai đoạn 6
- Biểu đồ chỉ một trục (cố ý); hai đại lượng khác thang đo → hai widget.
- Ngân sách được kiểm tra trước mỗi lần gọi, nên một lần gọi cuối có thể vượt nhẹ giới hạn (không chặn giữa chừng câu trả lời).
- Nếu không cấu hình `Security__SecretKey`, khóa mã hóa API key được dẫn xuất (HKDF) từ `Jwt__SigningKey` – đổi khóa JWT thì phải nhập lại API key.
- Dữ liệu gửi tới nhà cung cấp AI chỉ gồm phần người hỏi được phép xem, nhưng **có rời khỏi hệ thống** – chọn nhà cung cấp/vùng dữ liệu theo chính sách của doanh nghiệp.
- Trợ lý không truy cập tài liệu đính kèm và không gửi e-mail/tin nhắn.

## Luồng đã chạy thật (giai đoạn 7) – điều kiện “xong”: cấu hình hoàn toàn trên giao diện; người nghỉ việc bị khóa ở lần đồng bộ kế tiếp; dữ liệu nhân sự một nguồn

### Cơ cấu tổ chức & kỳ kế toán
1. Quản trị dựng công ty → chi nhánh → phòng ban (cây; chặn vòng lặp cha–con ở cả công ty và phòng ban).
2. Kỳ kế toán: “Tạo 12 kỳ” cho một năm → khóa sổ lần lượt theo tháng (không bỏ qua kỳ trước) → khi cần điều chỉnh, người có `core.period.reopen` mở lại kỳ khóa gần nhất kèm lý do (nhật ký `REOPEN_PERIOD`). Mọi chứng từ tài chính có ngày trong kỳ khóa bị từ chối `PERIOD_CLOSED`.

### Quy trình phê duyệt
1. Thiết kế quy trình theo loại chứng từ + phạm vi (công ty/chi nhánh/dự án) + khoảng giá trị + ưu tiên; mỗi bước: người duyệt (vai trò, người cụ thể, quản lý dự án, trưởng phòng, quản lý trực tiếp của người trình, V081 trưởng đơn vị cấp trên – đi ngược cây phòng ban), ANY/ALL, V081 *tự bỏ qua nếu người duyệt đã duyệt ở bước trước* (lịch sử `AUTO_APPROVE`), ngưỡng giá trị của bước, SLA, vai trò leo thang.
2. Lưu = phiên bản mới; chứng từ đang duyệt giữ phiên bản cũ. Tắt quy trình không ảnh hưởng chứng từ đang duyệt.
3. Quá SLA: nhắc người duyệt (tối đa 3 lần, cách ≥ 4 giờ); quá 2 lần SLA: báo một lần cho vai trò leo thang (lịch sử `ESCALATE`), không tự duyệt.
4. Ủy quyền: trong thời gian ủy quyền (theo loại chứng từ hoặc tất cả), bước duyệt **mới** của người ủy quyền giao cho người nhận (`DelegatedFromUserId`); nếu người nhận chính là người trình thì vẫn giao cho người ủy quyền.

### HrOnline (một nguồn dữ liệu nhân sự)
1. Cấu hình địa chỉ + khóa (mã hóa) + công ty nhận cơ cấu → kiểm tra → đồng bộ (thủ công hoặc theo chu kỳ).
2. Phòng ban/nhân viên của HrOnline được phản chiếu; tài khoản Conbase liên kết theo e-mail hoặc liên kết tay; phòng ban của tài khoản theo HrOnline; trưởng phòng theo HrOnline.
3. Nhân viên nghỉ việc ở HrOnline → lần đồng bộ kế tiếp khóa tài khoản, thu hồi phiên; số việc phê duyệt còn treo của họ được báo để giao lại.
4. Chi phí nhân công: chọn kỳ đang mở → lấy theo dự án từ HrOnline → ghi INCURRED qua nghiệp vụ nhập chi phí nhân công (mỗi lô × dự án một lần; dự án không khớp mã được báo lỗi, không ghi).

### Thay đổi CSDL (migration viết tay `V008__phase7_platform_hr.sql`, không thuộc mô hình tự sinh ở tài liệu 03)
- `core.IntegrationEndpoint` thêm `CompanyId`, `AutoLockLeavers`, `SyncIntervalMinutes` (CHECK 15–10080), `LastSyncAt`, `LastSyncStatus`; unique một kết nối HRONLINE mỗi tenant.
- `core.HrEmployee`: bản sao nhân viên HrOnline (unique `(TenantId, EmployeeRef)`, một tài khoản ↔ một nhân viên); `core.IntegrationSyncRun`: nhật ký mỗi lần đồng bộ (loại, khởi chạy, trạng thái, thống kê).
- Unique `AppUser(TenantId, HrOnlineEmployeeRef)` và `Department(CompanyId, HrOnlineRef)`; `wf.WorkflowTask.EscalatedAt`.

## Luồng đã chạy thật (giai đoạn 8 – AI OS) – điều kiện “xong”: pilot mua hàng chạy đầu–cuối, người xác nhận chứng từ, đo được độ chính xác và chi phí

Chi tiết kiến trúc: [09 – Kiến trúc AI OS](09-ai-os-architecture.md).

### Pilot bổ sung vật tư dưới định mức
1. Quản trị cài pilot (nút “Cài pilot mua hàng”) → 4 agent ở DRAFT + quy trình `PROC_REPLENISH` nháp + bộ đánh giá dựng từ dữ liệu thật.
2. Xem lại, kích hoạt agent và quy trình trên Trung tâm điều hành AI (mức thực thi không đổi khi kích hoạt).
3. Scanner phát `Inventory.BelowMinimum` (một lần/kho×vật tư/tuần, chỉ khi có bên đăng ký) → outbox → worker tạo lượt chạy.
4. MATERIAL_AGENT liệt kê thiếu hụt → điều kiện “có vật tư” → FINANCE_AGENT kiểm tra ngân sách dự án → PROCUREMENT_AGENT gọi `pur.create_request_draft`.
5. Ở mức PROPOSE (và luôn khi vượt ngân sách) lệnh ghi thành **đề xuất** – lượt chạy `WAITING_APPROVAL`. Người có quyền xác nhận ở “Đề xuất AI”: chứng từ **nháp** được tạo với **quyền của người xác nhận**; lượt chạy chạy tiếp bước thông báo và `SUCCEEDED` (không gọi lại mô hình). Từ chối → lượt chạy `CANCELLED`.
6. Gửi duyệt, phê duyệt, đặt hàng, thanh toán vẫn do con người qua quy trình phê duyệt sẵn có.

### Vận hành & kiểm soát
- **Dừng khẩn cấp** (tenant, có lý do) hủy mọi lượt chạy chờ/đang chạy, chặn mọi lệnh gọi mô hình/công cụ; sự kiện mới được ghi `SUPPRESSED`. `AiOs__KillSwitch=true` dừng toàn hệ thống.
- **Đánh giá**: chạy bộ ca ở chế độ giả lập (công cụ đọc thật, công cụ ghi chỉ ghi nhận) → accuracy, tool success, hallucination, chi phí. Đạt ngưỡng chỉ **mở** khả năng chọn EXECUTE cho đúng phiên bản đó, không tự nâng mức.
- **Phản hồi** trên lượt chạy (Đúng / Sai / Bịa dữ liệu, bắt buộc ghi chú khi không đúng) đi vào chỉ số agent.

### Thay đổi CSDL (migration viết tay `V009__phase8_ai_os.sql`)
19 bảng `ai.*` mới: Setting (dừng khẩn cấp theo tenant), Agent, AgentVersion, AutomationWorkflow, AgentSubscription, BusinessEvent (unique `(TenantId, IdempotencyKey)`), AgentRun, AgentRunStep, Tool, ToolSetting, ToolExecution, AgentMemory, KnowledgeDocument, KnowledgeChunk, EvalSuite, EvalCase, EvalRun, EvalResult, LlmCache. `ai.ActionProposal` thêm RunId/StepId/AgentId/ToolCode/RiskLevel/PolicyReason (loại `AGENT_TOOL`, `WORKFLOW_GATE`); `ai.UsageLog` thêm AgentId/RunId/ProjectId/DepartmentId/CacheHit để phân bổ chi phí; `ai.Provider` thêm SmallModel/LargeModel. Danh tính agent là `core.AppUser` loại `SYSTEM` (bị từ chối đăng nhập).

## Luồng đã chạy thật (S1 – Field + Cost Intelligence) – điều kiện “xong”: báo cáo hiện trường không mất/không trùng khi mất mạng, lợi nhuận tách rõ thực tế/kế hoạch/dự báo, bất thường có bằng chứng và do người quyết định

### Vấn đề hiện trường (`ops.FieldIssue`, tab “Hiện trường” của dự án)
1. Kỹ sư báo vấn đề trên điện thoại (loại, mức độ, mô tả, vị trí, hạn, ảnh chụp trực tiếp từ camera, GPS tùy chọn). Báo cáo được **lưu trên máy trước khi gửi** (IndexedDB); mỗi báo cáo và mỗi ảnh mang `clientRequestId` → gửi lại bao nhiêu lần cũng chỉ một bản ghi (cùng khóa khác nội dung → 409 `CLIENT_REQUEST_REUSED`). Mất mạng: báo cáo nằm trong hàng chờ, tự gửi khi có mạng (hoặc nút “Gửi lại”).
2. Ảnh kiểm tra magic bytes (JPG/PNG/WebP), lưu như tài liệu dự án, gắn `ops.SitePhoto` theo giai đoạn TRƯỚC/TRONG/SAU xử lý.
3. Mức HIGH/CRITICAL: phát sự kiện `FieldIssue.Created` (schema v1, có correlation id) → giám đốc dự án được thông báo; agent FIELD_AGENT (nếu kích hoạt) chỉ quan sát.
4. Nhận xử lý → ghi biện pháp + nguyên nhân (bắt buộc với HIGH/CRITICAL) + **ít nhất một ảnh SAU** → `RESOLVED`. Sau khi đã xử lý, nội dung bị khóa (`ISSUE_LOCKED`).
5. Người **khác** người xử lý, có `ops.issue.verify`, xác nhận đạt (`VERIFIED`) hoặc trả lại có lý do (về `IN_PROGRESS`). Bốn mắt được chặn ở dịch vụ (`FOUR_EYES`) và ở CSDL (`CK_ops_FieldIssue_FourEyes`).
6. Tổng hợp hiện trường đếm trực tiếp từ dữ liệu: đang mở, mức cao, quá hạn, chờ xác nhận, thời gian xử lý TB 90 ngày; cảnh báo: quá hạn, vấn đề cao không có ảnh, NCR mở, nhật ký chưa xác nhận.

### Lợi nhuận dự án & bất thường chi phí (tab “Lợi nhuận”, quyền `fin.profit.view`)
- **Nguồn duy nhất** là sổ chi phí `fin.ProjectLedger`. Doanh thu: HĐ chủ đầu tư hiệu lực → nếu chưa có thì giá trị HĐ khai báo trên dự án (kèm cảnh báo) → nếu không có thì không tính lợi nhuận.
- Số liệu chia nhóm **Thực tế** (cam kết, phát sinh, đã chi, chi phí chưa gắn mã) · **Kế hoạch** (doanh thu HĐ, ngân sách gốc/hiện hành, biên kế hoạch) · **Dự báo** (EAC, ETC, lợi nhuận và biên dự kiến). EAC từng mã = phát sinh + ETC; chưa có dự báo thì `max(cam kết, phát sinh)` – phương pháp ghi rõ trên từng dòng.
- **EV/CPI/SPI chỉ tính khi đáng tin**: có ngân sách duyệt, ≥ 90% ngân sách gắn WBS, hạng mục có ngày kế hoạch và có khối lượng đã xác nhận (`ops.ProgressEntry` VERIFIED). Thiếu điều kiện nào → không hiển thị chỉ số, liệt kê lý do.
- **Ảnh chụp lợi nhuận** `fin.ProfitSnapshot`: một dòng/dự án/ngày (job mỗi 6 giờ ghi SCHEDULED, nút “Chụp số liệu” ghi MANUAL, cùng ngày thì cập nhật).
- **Bộ phát hiện bất thường theo quy tắc** (không dùng mô hình, có bằng chứng JSON): giá mua cao hơn trung vị lịch sử > 15% (≥ 3 mẫu, cùng vật tư/ĐVT/tiền tệ, 365 ngày); nghi trùng hóa đơn (cùng NCC, cùng tổng tiền, trong 7 ngày); vượt ngân sách theo mã; chi phí chưa gắn mã; xuất kho vượt dự toán > 10%; chi phí đi trước tiến độ > 15 điểm; công nợ vượt giá trị HĐ (gồm VAT). Mỗi phát hiện có fingerprint → quét lại không tạo trùng; hết phát hiện → `CLEARED`; mới/mở lại → sự kiện `Cost.AnomalyDetected`.
- Người có `fin.anomaly.manage` quyết định: Ghi nhận / Đã xử lý / Bỏ qua (hai trạng thái cuối bắt buộc ghi chú). Quyết định của người được giữ nguyên khi quét lại. **Hệ thống không tự sửa ngân sách, giá HĐ hay chứng từ.**
- Pilot S1 (`POST /api/ai/os/templates/s1-intelligence`): PROFIT_PROTECTION_AGENT (RECOMMEND, nhận bất thường MEDIUM/HIGH) và FIELD_AGENT (OBSERVE) ở trạng thái DRAFT, vai trò chỉ đọc `AI_AGENT_ANALYST`, 4 công cụ chỉ đọc.

### Sự kiện nghiệp vụ bền vững hơn
`ai.BusinessEvent` có `SchemaVersion`, `CorrelationId` (trace id của yêu cầu gốc), thử lại có giãn cách (30s × 2^lần), sau 5 lần → `DEAD_LETTER`; quản trị đưa lại hàng đợi bằng tay (`ai.automation.manage`, có nhật ký).

### Thay đổi CSDL (migration viết tay `V010__s1_field_cost_intelligence.sql`)
3 bảng mới: `ops.FieldIssue`, `fin.CostAnomaly` (unique `(TenantId, ProjectId, Fingerprint)`), `fin.ProfitSnapshot` (unique theo dự án × ngày). `ops.SitePhoto` thêm FieldIssueId, Stage, ClientRequestId; `ai.BusinessEvent` thêm SchemaVersion, CorrelationId, NextAttemptAt, trạng thái `DEAD_LETTER`. Tổng 186 bảng.

## Quy tắc then chốt đã khóa ở CSDL (giai đoạn 5–6)
- **Nghiệm thu → thanh toán:** KL nghiệm thu lũy kế ≤ KL hợp đồng + phát sinh (CHECK); một biên bản nghiệm thu chỉ vào một hồ sơ thanh toán (unique).
- **Kế hoạch thanh toán tuần:** chọn công nợ đến hạn, đối chiếu số dư tài khoản ngân hàng; `ScheduledAmount + PaidAmount ≤ Amount`; chi tiền thực tế chỉ được xác nhận qua tích hợp ngân hàng có thẩm quyền hoặc thao tác xác nhận của người dùng – hệ thống **không tự giả định** giao dịch thành công.
- **Sổ chi phí dự án:** PO/HĐ → COMMITTED (✅ giai đoạn 3), xuất kho/thiết bị → INCURRED (✅ giai đoạn 4), nghiệm thu → INCURRED, chi tiền → SETTLED; điều chỉnh bằng bút toán đảo, không sửa/xóa.
- **AI:** chỉ đề xuất (`ai.ActionProposal`); CHECK bắt buộc `ConfirmedBy` trước khi `CONFIRMED/EXECUTED`; nghiệp vụ tài chính/pháp lý luôn qua workflow phê duyệt.
- **Báo cáo động:** chỉ truy vấn qua `rpt.DataSource` trỏ tới view `rpt.vw_*` đã khai báo (CHECK tên view) – không có SQL tùy ý.

## Luồng đã chạy thật (S2 – Contract & Claim Intelligence) – điều kiện “xong”: mọi số liệu lấy từ hợp đồng có trích dẫn kiểm chứng được và do người xác nhận; AI không gửi, không duyệt

### Đọc hợp đồng (tab “Điều khoản (AI)” của hợp đồng, quyền `ctr.clause.analyze`)
1. Tệp hợp đồng (PDF có lớp chữ, Word .docx, .txt) được tải lên như tài liệu gắn `ctr.Contract`. Bản đọc lấy **phiên bản hiện hành** của tài liệu.
2. Trích chữ theo trang (PdfPig cho PDF; Word tách trang theo ngắt trang; văn bản dài chia đoạn ~3.000 ký tự) → lưu `ctr.ContractAnalysis` + `ctr.ContractPage`. PDF scan không có chữ → `NO_TEXT`, báo cần OCR, **không gọi mô hình**. Chưa cấu hình nhà cung cấp AI → `TEXT_ONLY` (vẫn lưu văn bản để nhập tay).
3. Mô hình nhận văn bản dạng `=== TRANG n ===` (văn bản hợp đồng là DỮ LIỆU, câu lệnh trong văn bản bị bỏ qua) và trả điều khoản qua công cụ `record_clauses`: loại, tiêu đề, **trích dẫn nguyên văn**, trang, giá trị + đơn vị, độ tin cậy.
4. **Máy kiểm tra từng trích dẫn** (`ClauseCheck`): phải có nguyên văn trong văn bản (bỏ qua khác biệt khoảng trắng, dấu nháy, hoa/thường), đủ dài; trang sai được sửa về trang thật; giá trị chỉ giữ khi con số có trong trích dẫn. Trích dẫn không khớp → lưu `REJECTED` kèm lý do “Máy kiểm tra loại: …” (vẫn hiển thị để đối chiếu). Điều khoản trùng với điều khoản đã có không được tạo lại.
5. Điều khoản `AI_EXTRACTED` chờ người: **Xác nhận** (có thể sửa loại/tiêu đề/giá trị – ghi `corrected` vào nhật ký), **Loại** (bắt buộc lý do), hoặc **Nhập tay** (trích dẫn gắn bản đọc phải là nguyên văn). Người dùng xem trang gốc với trích dẫn được tô sáng.
6. **Mâu thuẫn**: cùng loại điều khoản, khác giá trị (vd. thanh toán 30 ngày ở Điều 5.1 và 45 ngày ở Phụ lục) → `CLAUSES_DISAGREE`; điều khoản đã xác nhận khác dữ liệu hợp đồng (bảo hành, giữ lại, tạm ứng) → `CONTRACT_DATA_MISMATCH`. Xác nhận điều khoản mâu thuẫn với điều khoản đã xác nhận cần ghi chú (`CLAUSE_CONFLICT`).
7. **Chỉ điều khoản `USER_CONFIRMED` được dùng** cho nghĩa vụ, mốc, hạn thông báo, căn cứ khiếu nại và công cụ của agent. Điều khoản đang được dùng không thể loại (`CLAUSE_IN_USE`).

### Nghĩa vụ, mốc, sự kiện (tab “Nghĩa vụ & mốc”, “Sự kiện & khiếu nại”)
- Nghĩa vụ (`ctr.Obligation`): bên thực hiện, hạn, người phụ trách, căn cứ điều khoản đã xác nhận; Đã thực hiện / Miễn (lý do) / Mở lại (lý do).
- Mốc hợp đồng dùng chung `prj.Milestone` (thêm `ContractId`, `ClauseId`, loại mốc): ngày đạt không được ở tương lai; Chậm/Hủy cần ghi chú.
- Sự kiện hợp đồng (`ctr.ContractEvent`, chỉ khi hợp đồng đang hiệu lực): hạn thông báo = ngày xảy ra + số ngày của điều khoản `NOTICE_PERIOD` đã xác nhận; chưa có điều khoản → cảnh báo, không tự đoán. Phát sự kiện `Contract.EventRecorded` (khóa idempotency). **Người ghi nhận đã gửi thông báo** (ngày + số công văn).
- Nhắc việc: job hệ thống mỗi 12 giờ (danh tính hệ thống theo từng công ty) nhắc nghĩa vụ đến hạn trong 7 ngày/quá hạn và hạn thông báo sự kiện; mỗi mốc nhắc một lần (`LastRemindedOn`).

### Hồ sơ khiếu nại (`ctr.Claim`, `ctr.ClaimEvidence`)
1. Lập nháp (người, hoặc agent qua `ctr.draft_claim` → `AiDrafted = 1`): loại TIME/COST/TIME_AND_COST, lập luận, số ngày/giá trị, căn cứ (điều khoản đã xác nhận, sự kiện, tài liệu, vấn đề hiện trường **cùng dự án**).
2. Trình duyệt nội bộ cần ≥ 1 điều khoản đã xác nhận (`CLAIM_NEEDS_CLAUSE`) và ≥ 1 sự kiện/tài liệu (`CLAIM_NEEDS_FACT`) → quy trình `CONTRACT_CLAIM` (Ban lãnh đạo) → `APPROVED`.
3. **Gửi cho bên kia luôn là thao tác của người có thẩm quyền ngoài hệ thống**; người dùng có `ctr.claim.submit` chỉ ghi nhận ngày gửi + số công văn (`SUBMITTED`). Ghi kết quả: chấp nhận / một phần (bắt buộc số được chấp nhận) / từ chối. **Kết quả không tự thay đổi giá trị hay thời hạn hợp đồng** – cần lập phát sinh/phụ lục.
4. Hủy/rút cần lý do; không xóa hồ sơ.
- Pilot S2 (`POST /api/ai/os/templates/s2-contract`): CONTRACT_AGENT ở DRAFT, mức OBSERVE, vai trò `AI_AGENT_CONTRACT` (xem hợp đồng/dự án + lập khiếu nại nháp), 2 công cụ: `ctr.contract_brief` (chỉ điều khoản đã xác nhận) và `ctr.draft_claim` (rủi ro cao, chỉ tạo NHÁP qua đề xuất). Không có công cụ duyệt, gửi hay ghi nhận đã gửi.

## Luồng đã chạy thật (S3 – Cashflow & Financing Intelligence) – điều kiện “xong”: mỗi số dư, funding gap đều truy được về chứng từ hoặc người nhập; thiếu dữ liệu thì nói rõ, không tự điền; hệ thống không vay, không cam kết tín dụng, không chuyển tiền
1. **Nguồn dữ liệu** (chỉ đọc, không ghi sổ): số dư tài khoản ngân hàng/quỹ đang hoạt động (đầu kỳ, mức tối thiểu); công nợ phải trả còn mở được tách theo lệnh chi đã lập → kế hoạch chi tuần đã duyệt → phần còn lại theo hạn; công nợ phải thu theo hạn; hợp đồng doanh thu chưa lập công nợ: tạm ứng, mốc thanh toán (`prj.Milestone`), khối lượng phân bổ theo tiến độ WBS kèm độ trễ thanh toán của điều khoản, thu hồi giữ lại – **không đếm trùng phần đã lập công nợ**; đơn mua hàng đã duyệt chưa lập công nợ theo ngày giao + điều khoản; ngân sách còn lại chưa cam kết rải theo tháng theo tiến độ WBS (hoặc ngày dự án); khoản dự kiến do người nhập (`fin.CashflowItem`, một lần/hằng tháng/hằng quý).
2. Mỗi dòng mang **loại dữ liệu**: `ACTUAL` (đã ghi sổ), `USER_CONFIRMED` (người nhập/duyệt), `FORECAST` (suy ra theo quy tắc), `SCENARIO` (giả định) và chứng từ nguồn. Khoản quá hạn, khoản không xác định được ngày nằm ở “Chưa xếp được vào kỳ”, không cộng vào số dư từng kỳ.
3. **Tổng hợp** theo ngày/tuần/tháng/quý (tối đa 730 ngày; theo ngày tối đa 120): đầu kỳ, thu, chi, thuần, cuối kỳ, số dư thấp nhất trong kỳ (đi từng ngày), **funding gap** = mức tối thiểu − số dư thấp nhất (nếu dương) và ngày bắt đầu thiếu. Chưa có tài khoản ngân hàng ⇒ số dư đầu kỳ = `null`, funding gap = `null`, khoảng trống `NO_BANK_ACCOUNT` (CRITICAL). Dự án: “đầu kỳ” = đã thu − đã chi của dự án; gap = số tiền phải ứng để dự án không âm.
4. **Khoảng trống dữ liệu** được liệt kê có số lượng/giá trị: công nợ quá hạn, hợp đồng/PO ngoại tệ (không quy đổi), hợp đồng tạm dừng, thiếu độ trễ thanh toán, PO thiếu ngày giao, thiếu ngân sách, thiếu tiến độ, không có hợp đồng doanh thu…
5. **Kịch bản** (`fin.CashflowScenario` + điều chỉnh, tối đa 20): CĐT thanh toán chậm n ngày, giá vật tư ±%, khối lượng chậm n ngày, NTP đòi thanh toán sớm n ngày, phát sinh ngoài dự toán (số tiền + ngày); có thể giới hạn theo dự án. Áp lên bản sao của dự báo – kế hoạch gốc không đổi; so sánh gốc ↔ kịch bản (thu, chi, số dư thấp nhất, gap, ngày thiếu) kèm nhận xét.
6. **Vốn lưu động**: tiền, phải thu/phải trả mở và quá hạn, tuổi nợ, giữ lại hai chiều, tạm ứng chưa khấu trừ, vốn bị chiếm dụng; **DSO/DPO chỉ tính khi** có ≥ 90 ngày lịch sử công nợ và có phát sinh trong 90 ngày gần nhất – không thì trả `null` kèm lý do.
7. **Màn CEO/CFO**: tiền hiện có/khả dụng, nhu cầu 30/60/90 ngày, tiền theo dự án (dự án âm ≥ 2 tháng liên tiếp được đánh dấu), khoản quá hạn lớn nhất, cảnh báo, khoảng trống dữ liệu. **Gợi ý thứ tự thanh toán** cho công nợ chưa lên kế hoạch (quá hạn, NTP/nhân công, hạn gần…) – chỉ là gợi ý, lập kế hoạch chi vẫn theo quy trình P5.
8. **Cảnh báo thiếu tiền**: job 12 giờ/lần dưới ngữ cảnh hệ thống, mỗi công ty có tài khoản ngân hàng; có gap trong 90 ngày → sự kiện `Cashflow.ShortfallForecast` (khóa chống trùng theo công ty + ngày) và thông báo người có `fin.cashflow.manage`. Không ghi bút toán, không tạo lệnh chi.
- Pilot S3 (`POST /api/ai/os/templates/s3-finance`): FINANCING_AGENT ở DRAFT, mức OBSERVE, vai trò `AI_AGENT_FINANCE` (chỉ đọc dòng tiền, công nợ, tài khoản, kế hoạch chi; phạm vi công ty), nghe `Cashflow.ShortfallForecast`, 3 công cụ đọc: `fin.cashflow_summary`, `fin.working_capital`, `fin.payment_priority`. **Không có công cụ vay vốn, cam kết tín dụng hay chuyển tiền.**

## Luồng đã chạy thật (S4 – Tender Intelligence) – điều kiện “xong”: mọi yêu cầu AI đọc đều có tệp, trang, trích dẫn nguyên văn và chỉ được dùng khi người xác nhận; mỗi kết luận Bid/No-Bid có lý do; không tự áp đơn giá, không tự nộp thầu, không tự xác nhận giá
1. **Đọc hồ sơ mời thầu** (`tab Yêu cầu hồ sơ`): tệp PDF có chữ / Word / Excel (.xlsx) / .txt gắn với gói thầu (`tnd.TenderPackage`) được trích chữ theo trang (`tnd.DocumentAnalysis`, `tnd.DocumentPage`; Excel: mỗi trang tính một trang). Bộ đọc dùng chung `DocumentAiReader` với S2 (gửi theo lô “=== TRANG n ===”, công cụ `record_requirements`). Nội dung tệp là **dữ liệu**, câu lệnh trong hồ sơ không được làm theo. Không có nhà cung cấp AI hoặc tệp scan không có chữ → lưu văn bản (`TEXT_ONLY` / `NO_TEXT`), người nhập yêu cầu tay.
2. **Kiểm tra máy**: mỗi yêu cầu AI đề xuất phải có trang hợp lệ và trích dẫn có **nguyên văn** trên trang đó (so sau khi chuẩn hóa khoảng trắng/dấu ngoặc); con số khai báo phải có trong trích dẫn. Không đạt → lưu `REJECTED` với ghi chú “Máy kiểm tra loại: …” (để đối chiếu, không dùng). Đọc lại cùng phiên bản tệp không tạo trùng. CSDL bắt buộc yêu cầu từ AI có `AnalysisId`, `PageNo`, `Quote` (`CK_tnd_Requirement_Evidence`).
3. **Người xác nhận** (`tnd.requirement.confirm`): `AI_EXTRACTED → USER_CONFIRMED / REJECTED`; sửa giá trị khác số trong trích dẫn phải ghi căn cứ; loại cần lý do. Yêu cầu nhập tay = đã xác nhận, ghi tên người nhập. **Đánh giá đáp ứng** (`tnd.package.manage`): Đáp ứng / Một phần / Chưa đáp ứng / Không áp dụng – ba mức sau cần căn cứ/phương án; người phụ trách, hạn.
4. **Checklist hồ sơ dự thầu** tính lại mỗi lần xem, chỉ từ yêu cầu đã xác nhận: chưa đọc hồ sơ, nhóm bắt buộc chưa có yêu cầu (năng lực, chấm thầu, nộp hồ sơ…), yêu cầu chờ xác nhận, **yêu cầu bắt buộc chưa đáp ứng (Nghiêm trọng)**, chưa đánh giá, hạn nộp ≤ 72 giờ / quá hạn / chưa có hạn.
5. **Bid / No-Bid** (`tnd.bid.evaluate`): tiêu chí có trọng số theo công ty (`tnd.BidCriterion`; mặc định 12 tiêu chí tổng 100, `tnd.criteria.manage` sửa, tổng trọng số phải bằng 100, có tiêu chí loại trực tiếp). Mỗi lượt đánh giá (`tnd.BidEvaluation`, một lượt nháp/gói) điền **dữ kiện hệ thống** cho từng tiêu chí (yêu cầu đã xác nhận, dự án tương tự với CĐT, lịch sử thắng/thua, số dự án đang chạy, công nợ phải thu của CĐT – chỉ số lượng, biên lợi nhuận chỉ khi người xem có `tnd.pricing.view`) và điểm gợi ý; người chấm 0–5 (tiêu chí loại trực tiếp ≤ 1 cần ghi chú). Kết quả: điểm có trọng số, % trọng số đã chấm; **Bid** (≥ 70), **Bid có điều kiện** (≥ 50 hoặc còn yêu cầu bắt buộc chưa đáp ứng – điều kiện được liệt kê), **No-Bid** (< 50 hoặc tiêu chí loại trực tiếp không đạt), **Chưa đủ dữ liệu** (< 70% trọng số được chấm) – luôn kèm danh sách lý do. **Quyết định** dự thầu/không dự thầu do người có `tnd.bid.approve` ghi kèm lý do (sự kiện `Tender.BidDecided`, không sửa được; đánh giá lại tạo lượt mới, lượt cũ `SUPERSEDED`).
6. **AI BOQ** (`/boqs/:id`): **Nhập từ Excel/CSV** tệp gắn với gói thầu/dự án của BOQ: tự tìm dòng tiêu đề và cột (STT, nội dung, đơn vị, khối lượng, đơn giá), nhận dạng đơn vị theo danh mục (mã, tên, bí danh “m3/m³/tấn…”); dòng không có đơn vị → lỗi “Thiếu đơn vị tính.” kèm **gợi ý** (từ nội dung, ví dụ “(tấn)”), nhưng **chỉ được nhập khi người chọn đơn vị**, không thì bị bỏ qua và báo; đơn vị lạ, khối lượng sai/âm cũng bị chặn; hạng mục (dòng không có đơn vị/khối lượng/giá) thành nút cha; trùng số hiệu thêm hậu tố; **đơn giá giữ đúng như tệp – ô trống nhập 0, không lấy giá gợi ý**. **Kiểm tra BOQ**: thiếu đơn vị/khối lượng/đơn giá, trùng số hiệu, chưa gắn mã chi phí, lệch ≥ 25% so với giá lịch sử; khoảng giá thấp/trung vị/cao từ dòng PO 12 tháng và BOQ đã duyệt cùng mã chi phí + đơn vị (trung vị chỉ khi ≥ 3 mẫu). Chỉ đọc – không sửa BOQ.
7. **Kịch bản giá** (`tnd.pricing.view` / `tnd.pricing.manage`): Cạnh tranh / Mục tiêu / An toàn / Theo rủi ro; chi phí trực tiếp lấy từ dự toán của gói (theo nhóm chi phí; khoản nhập tay chỉ cho nhóm dự toán chưa có), quản lý DN %, dự phòng %, bảo hiểm %, lợi nhuận %, VAT % → tổng chi phí, giá chưa/gồm VAT, biên, **giá hòa vốn**, so với giá gói thầu, **độ nhạy** (vật tư ±, toàn bộ chi phí trực tiếp ±, giữ nguyên giá); lưu trữ/khôi phục, không xóa. **Trình giá theo kịch bản** (`tnd.package.manage`) gọi đúng luồng trình giá hiện có (lần trình giá → quy trình `TENDER_PRICE`); giá dự thầu chỉ đổi khi được duyệt; **nộp thầu vẫn là thao tác riêng của người**.
8. **Nhắc hạn nộp**: job 6 giờ/lần dưới ngữ cảnh hệ thống; còn ≤ 7/3/1 ngày → sự kiện `Tender.DeadlineApproaching` (khóa chống trùng theo gói + ngưỡng) và thông báo người phụ trách.
- Pilot S4 (`POST /api/ai/os/templates/s4-tender`): TENDER_AGENT ở DRAFT, mức OBSERVE, vai trò `AI_AGENT_TENDER` (chỉ đọc gói thầu, BOQ, đối tác; **không** có quyền xem giá), nghe `Tender.DeadlineApproaching`, 3 công cụ đọc: `tnd.tender_brief` (chỉ yêu cầu đã xác nhận + checklist), `tnd.bid_assessment`, `est.boq_check`. **Không có công cụ nộp hồ sơ, quyết định dự thầu hay xác nhận giá.**

## Luồng đã chạy thật (S5 – Project Digital Twin) – điều kiện “xong”: tải IFC, xem mô hình, chọn cấu kiện, liên kết ERP, thấy tiến độ và chi phí; không xử lý IFC trong yêu cầu HTTP, không suy tiến độ từ hình dạng mô hình, không ghi trùng chi phí, không mất liên kết khi đổi phiên bản
1. **Mô hình** (`bim.model.manage`, tab `BIM / Digital Twin` của dự án): mã (duy nhất trong dự án), tên, bộ môn (Kiến trúc/Kết cấu/MEP/Hạ tầng/Phối hợp/Khác). Lưu trữ thay vì xóa (`ARCHIVED`).
2. **Tải phiên bản** (`/bim/models/:id`, nút *Tải IFC*): chỉ nhận `.ifc` (IFC2x3, IFC4; Revit `.rvt` bị từ chối – xuất sang IFC trước), tối đa 2 GB, ghi luồng vào kho tài liệu (không đọc cả tệp vào bộ nhớ), kiểm tra đầu tệp `ISO-10303-21`. Yêu cầu HTTP chỉ tạo `bim.ModelVersion` (`PENDING`) + `bim.ProcessingJob` (`QUEUED`) rồi trả về.
3. **Xử lý nền** (`BimProcessingWorker`, 5 giây/lần trong tiến trình API khi `Jobs__Enabled`): nhận việc bằng `UPDLOCK/READPAST` (nhiều instance không nhận trùng), đọc STEP theo luồng (`IfcStepReader`, tự viết, không phụ thuộc thư viện ngoài), lấy tầng, cấu kiện (GlobalId, loại, tên, tag, vật liệu, kiểu), Pset/Qto (giới hạn `Bim:MaxPropertyRows`), đơn vị đo → ghi hàng loạt (`SqlBulkCopy` 20 000 dòng/lô). Tệp lỗi (cắt ngang, không phải IFC, quá nhiều bản ghi hỏng) → `FAILED` kèm thông báo dễ hiểu, **xóa sạch dữ liệu dở**; lỗi tạm thời → thử lại tối đa 3 lần, giãn cách tăng dần; job treo (khóa hết hạn) được nhận lại. Xong → phiên bản `READY`, trở thành phiên bản hiện hành, sự kiện `Bim.VersionProcessed`, thông báo người tải.
   Tệp đọc được nhưng **không có cấu kiện nào** (vd. chỉ xuất dự án/tầng) → phiên bản `FAILED` với lý do (mã `BIM_NO_ELEMENTS`), không ghi dữ liệu, **không** thành phiên bản hiện hành; phiên bản hiện hành và liên kết ERP giữ nguyên.
4. **Chuyển liên kết sang phiên bản mới** (cùng giao dịch với bước 3): liên kết của cấu kiện còn GlobalId → giữ (`LastSeenVersion` cập nhật); không còn → `ORPHANED` (“Mất cấu kiện”, **không xóa**); cấu kiện quay lại ở phiên bản sau → `RESTORED` về `ACTIVE`. Mỗi thay đổi ghi `bim.MappingChange`.
5. **Viewer** (trình duyệt; three.js + web-ifc đọc chính tệp IFC đã lưu): xoay/phóng/di chuyển (chuột, cảm ứng, hoặc nút cho bàn phím), xem toàn bộ, chọn (Ctrl/Shift chọn nhiều), ẩn/cô lập/hiện tất cả, cây theo tầng và theo loại cấu kiện, mặt cắt ngang, đo khoảng cách, tìm cấu kiện (tên, tag, vật liệu, GlobalId – tìm ở máy chủ), bảng thuộc tính, góc nhìn lưu được (camera + ẩn/cô lập + mặt cắt + chế độ màu), chụp ảnh PNG, **x-ray** khi phóng tới cấu kiện nằm trong tường. Tô màu theo trạng thái nghiệp vụ: tiến độ 4D hoặc tình trạng liên kết. Viewer (≈4 MB) chỉ tải khi mở mô hình.
6. **Liên kết ERP** (`bim.mapping.manage`, chỉ trên phiên bản hiện hành): chọn cấu kiện → loại đối tượng (WBS, dòng BOQ, mã chi phí, vật tư, PO, hợp đồng/thầu phụ, tài liệu, vấn đề hiện trường, QA/QC, nghiệm thu, phát sinh) → đối tượng **cùng dự án** (danh sách chỉ gồm loại người dùng được xem). Nhiều–nhiều; gán lại cùng cặp không tạo trùng. Khóa ERP vẫn là `Id` riêng; GlobalId chỉ là khóa so khớp.
7. **Liên kết bị mất** (tab *Liên kết ERP*): mỗi liên kết `ORPHANED` hiện cấu kiện cũ và **gợi ý** (cùng loại, tên, tag, tầng) – người phụ trách chọn **Gán lại** (cấu kiện khác ở phiên bản hiện hành) hoặc **Gỡ liên kết** (bắt buộc lý do; giữ lịch sử). Hệ thống không tự gán lại.
8. **So sánh phiên bản** (tab *Phiên bản*): theo GlobalId – thêm mới, bị xóa, thay đổi (chữ ký gồm loại, tên, tag, tầng, vật liệu, khối lượng), số liên kết ERP trên cấu kiện bị xóa.
9. **4D** (tab *Tiến độ 4D*, tô màu trên viewer): kế hoạch từ WBS (ngày bắt đầu/kết thúc, trọng số), thực tế **chỉ từ báo cáo tiến độ đã được xác nhận (VERIFIED)** tại ngày xem; trạng thái cấu kiện = trạng thái xấu nhất của các hạng mục liên kết (Chậm / Đang thi công / Đến kỳ / Chưa đến kỳ / Hoàn thành / WBS chưa có kế hoạch / Chưa gán WBS). Phụ thuộc FS/SS/FF/SF + độ trễ (`prj.WbsDependency`, chặn vòng lặp), đường găng + thời gian dự trữ (CPM), thanh thời gian kéo theo ngày.
10. **5D** (tab *Chi phí 5D*, cần quyền xem BOQ + ngân sách + sổ chi phí): BOQ (dòng đã duyệt/khóa), ngân sách (bản đã duyệt hiện hành), cam kết/thực chi (sổ chi phí theo WBS + mã chi phí), dự báo = max(cam kết, thực chi), chênh lệch = ngân sách − dự báo; nhóm theo tầng/loại/WBS/cấu kiện. Mỗi khoản phân bổ **một lần** (liên kết trực tiếp → cấu kiện của WBS → “Chưa phân bổ”), tỷ trọng theo thể tích (nếu mọi cấu kiện đều có), rồi diện tích, chiều dài, cuối cùng chia đều; **Đã phân bổ + Chưa phân bổ = Tổng ERP**.
11. **Đối chiếu khối lượng** (tab *Khối lượng*): khối lượng mô hình (Qto theo đơn vị của dòng BOQ) so với BOQ: khớp / mô hình ít hơn / nhiều hơn / không đo được. Chỉ là tham khảo cho QS – **không phải khối lượng nghiệm thu**.
- Pilot S5 (`POST /api/ai/os/templates/s5-digital-twin`): DIGITAL_TWIN_AGENT ở DRAFT, mức OBSERVE, vai trò `AI_AGENT_BIM` (chỉ đọc mô hình, dự án, BOQ, ngân sách, sổ chi phí), nghe `Bim.VersionProcessed`, 4 công cụ đọc: `bim.model_health` (phiên bản, liên kết bị mất + gợi ý), `bim.progress_4d`, `bim.cost_5d`, `bim.quantity_check`. **Không có công cụ ghi**: không tạo/gán lại liên kết, không xác nhận khối lượng, chất lượng kết cấu hay nghiệm thu.

## Luồng đã chạy thật (S6 – Project Benchmark) – điều kiện “xong”: chỉ số chuẩn hóa, chỉ so sánh công trình tương đồng, có số mẫu, có nguồn dữ liệu, bảo vệ quyền riêng tư
1. **Hồ sơ so sánh của dự án** (tab *Benchmark* của dự án, cần `prj.project.update`): loại công trình (thông tin chung của dự án), **diện tích sàn**, số tầng nổi/hầm, vùng (Bắc/Trung/Tây Nguyên/Nam), tỉnh, phương thức thực hiện (tổng thầu thi công/EPC/thiết kế–thi công/chỉ thi công/thầu phụ); hình thức hợp đồng lấy từ hợp đồng doanh thu mới nhất. Có thể **loại dự án khỏi benchmark** (bắt buộc lý do). Ghi nhật ký `BENCHMARK_PROFILE_UPDATE`. Nhóm diện tích A1–A5 (< 1 000, 1 000–5 000, 5 000–20 000, 20 000–50 000, ≥ 50 000 m²) và nhóm giá trị V1–V5 (< 10, 10–50, 50–200, 200–1 000, ≥ 1 000 tỷ) do máy tính.
2. **Bộ dữ liệu** (`bmk.DataSet` + `bmk.Observation`): ảnh chụp mọi chỉ số tại một ngày cho các dự án ACTIVE/ON_HOLD/COMPLETED/CLOSED và các nhà cung cấp/thầu phụ có giao dịch; tính bằng `BenchmarkScheduler` (6 giờ/lần, công ty chưa có bộ dữ liệu hôm nay) hoặc nút *Tính lại* (`bmk.benchmark.manage`). Nguồn: sổ chi phí dự án (`fin.ProjectLedger`, đã trừ bút toán đảo), ngân sách đã duyệt, WBS lá, QA/QC + NCR, nhật ký đã xác nhận (công), nghiệm thu với CĐT, nhật ký thiết bị, phiếu xuất/nhập kho, thu tiền, công nợ phải trả, giao hàng PO, kiểm tra đầu vào, sự cố hiện trường. Mỗi dòng giữ tử số, mẫu số, số chứng từ nguồn, kỳ; **giá trị không tính được lưu `EXCLUDED` với lý do** (chưa có diện tích, dự án chưa hoàn thành, chưa có chi phí thực tế, > 20 % chi phí chưa gắn mã…). Không nhập tay, không số liệu mẫu. Khóa ứng dụng (`sp_getapplock`) chống tính trùng; phát sự kiện `Benchmark.DataSetComputed`.
3. **So sánh** (`/benchmark` hoặc tab dự án): theo một dự án (loại + nhóm quy mô lấy từ dự án) hoặc theo tiêu chí (bắt buộc loại công trình + nhóm diện tích hoặc giá trị; lọc vùng, năm khởi công, hình thức HĐ, phương thức). Thiếu điều kiện tương đồng → 422 `BENCHMARK_NOT_COMPARABLE`. Dự án đang xem không nằm trong mẫu của chính nó. Mỗi chỉ số: số mẫu/mẫu tối thiểu, P25–trung vị–P75, trung bình, min/max, vị trí của dự án (tốt hơn/kém hơn/điển hình theo hướng đánh giá), các dự án cùng nhóm bị loại và lý do. **Thiếu mẫu → “Không đủ mẫu: có N dự án…, cần tối thiểu M”**, không hiện thống kê.
4. **Quyền xem**: nhóm Chi phí và Tài chính cần thêm `fin.ledger.view`, nhóm Nhà cung cấp cần `sup.vendor.view` – thiếu quyền thì nhóm bị ẩn (ghi rõ). Dự án cùng nhóm nằm ngoài phạm vi dự án của người xem vẫn được tính vào số tổng hợp nhưng **ẩn tên và giá trị riêng, ẩn min/max, nâng mẫu tối thiểu lên 5**.
5. **Xếp hạng** (một chỉ số; mỗi dự án chỉ xếp trong nhóm tương đồng của nó), **Rủi ro chi phí** (dự án đang thi công có chi phí phát sinh + cam kết/m² vượt P75 chi phí/m² của dự án tương đồng đã hoàn thành, kèm bằng chứng), **Nhà cung cấp** (đúng hạn giao hàng, chỉ số giá so với trung vị 12 tháng của vật tư có ≥ 2 NCC, tỷ lệ lỗi kiểm tra đầu vào, số sự cố hiện trường; chỉ tính khi ≥ 3 chứng từ; không bao giờ hiển thị cho nhà cung cấp).
6. **Báo cáo so sánh đã lưu** (`bmk.benchmark.manage`, số `BM-…`): lưu tiêu chí + bộ dữ liệu; khi mở lại **tính lại theo quyền của người xem**. Lưu trữ thay vì xóa.
7. **Benchmark ngành và đồng ý** (`bmk.consent.manage`): chính sách phiên bản `2026-12` hiển thị nguyên văn; đồng ý/từ chối/thu hồi **theo từng loại dữ liệu** (chi phí, tiến độ, năng suất, chất lượng, tài chính; nhà cung cấp không bao giờ chia sẻ), lưu lịch sử chỉ thêm. Đồng ý → đóng góp giá trị của bộ dữ liệu hiện hành vào `bmk.IndustryObservation` (không có TenantId/CompanyId/ProjectId – doanh nghiệp và dự án là HMAC-SHA256 với khóa máy chủ `Benchmark:PoolKey`); thu hồi → xóa ngay. Kết quả ngành chỉ cho doanh nghiệp đã đồng ý chính loại đó, chỉ P25/trung vị/P75 và chỉ khi ô so sánh có **≥ 5 doanh nghiệp và ≥ 10 dự án**. Không có khóa → kho ngành tắt.
- Pilot S6 (`POST /api/ai/os/templates/s6-benchmark`): BENCHMARK_AGENT ở DRAFT, mức OBSERVE, vai trò `AI_AGENT_BENCHMARK` (chỉ đọc benchmark, dự án, sổ chi phí, NCC, đối tác), nghe `Benchmark.DataSetComputed`; 4 công cụ đọc `benchmark.project_position`, `benchmark.ranking`, `benchmark.cost_risk`, `benchmark.suppliers` – kết quả được tính với quyền và phạm vi của người/agent yêu cầu.

## Luồng đã chạy thật (S7 – Sustainability & Carbon) – điều kiện “xong”: Phát thải = Dữ liệu hoạt động × Hệ số; hệ số có nguồn; thiếu hệ số không tính bằng 0; dữ liệu chưa xác minh không được gắn nhãn đạt chuẩn
1. **Hệ số phát thải** (`/sustainability` → *Hệ số phát thải*, quyền `esg.factor.manage`): hệ thống **không cài sẵn hệ số**. Mỗi hệ số có mã, loại hoạt động, đối tượng áp dụng (vật tư cụ thể hoặc nhóm vật tư; loại nhiên liệu; loại chi tiết cho điện/nước/vận chuyển/chất thải/thầu phụ/thiết bị thuê), đơn vị dữ liệu hoạt động, giá trị kg CO2e (hoặc CO2) trên một đơn vị, **nguồn, năm, phiên bản, phạm vi tính (boundary), phương pháp**, khu vực, hiệu lực từ–đến. Hệ số chồng hiệu lực với hệ số đang dùng cùng đối tượng → 409 `ESG_FACTOR_OVERLAP`; muốn đổi giá trị dùng *Thay thế* (hệ số cũ hết hiệu lực trước ngày hiệu lực của hệ số mới). Ngừng dùng cần lý do. Mọi thay đổi hệ số tính lại các bản ghi liên quan.
2. **Dữ liệu hoạt động** (tab *Carbon* của dự án, `esg.activity.manage`):
   - **Tự động** (nút *Đồng bộ chứng từ* hoặc `CarbonScheduler` 12 giờ/lần): phiếu xuất kho công trình đã ghi sổ → vật liệu Scope 3 (phiếu trả lại kho → khối lượng âm; phiếu hủy → bản ghi bị hủy); nhật ký thiết bị có `FuelLiters` → nhiên liệu theo loại nhiên liệu khai báo của thiết bị (*Nhiên liệu thiết bị*): máy sở hữu Scope 1, **máy thuê Scope 3**; thiết bị chưa khai báo loại nhiên liệu → “thiếu dữ liệu”. Đồng bộ lặp lại không tạo trùng (khóa nguồn + `sp_getapplock`).
   - **Nhập tay**: điện (Scope 2, công trường/văn phòng), nước, nhiên liệu không qua nhật ký (máy phát cố định Scope 1, máy thuê Scope 3), vận chuyển thuê ngoài, chất thải, nhà thầu phụ (bắt buộc chọn NTP), thiết bị thuê. **Vật liệu không nhập tay** (tránh đếm hai lần). Dữ liệu *Đo đếm* / *Theo hóa đơn* bắt buộc chứng từ; *Ước tính* được tính riêng trong tỷ lệ ước tính. Chỉ sửa/hủy được bản ghi nhập tay, còn hiệu lực, chưa xác minh; hủy cần lý do, vẫn giữ lịch sử.
3. **Tính phát thải** (`CarbonEngine`, thuần): chọn hệ số ACTIVE cùng loại, còn hiệu lực tại ngày phát sinh; vật tư cụ thể ưu tiên hơn nhóm vật tư; hòa → hiệu lực mới nhất. Quy đổi đơn vị: cùng đơn vị, quy đổi chuẩn (L↔M3, KG↔TAN, KWH↔MWH), hoặc quy đổi ĐVT của vật tư. Kết quả: `CALCULATED` (lưu `esg.EmissionRecord`: khối lượng × hệ số quy đổi × giá trị, mã + nguồn + năm + phiên bản + phạm vi của hệ số, chuỗi phương pháp; bản cũ còn lưu, không hiệu lực), hoặc **`MISSING_FACTOR` / `UNIT_MISMATCH` / `MISSING_DATA` với giá trị NULL – không tính bằng 0**, kèm ghi chú lý do. Ghi nhật ký `ESG_SYNC`, phát sự kiện `Carbon.EmissionsCalculated`.
4. **Xác minh** (`esg.data.verify`): mọi hệ số và bản ghi mặc định `UNVERIFIED`. Người nhập **không được tự xác minh** (`ESG_SELF_VERIFY`); hệ số cần tài liệu nguồn; bản ghi nhập tay cần chứng từ đính kèm (bản ghi đồng bộ dùng chứng từ ERP gốc). Bản ghi đã xác minh không sửa được.
5. **Dashboard** (dự án và doanh nghiệp, lọc kỳ): tổng đã tính, Scope 1/2/3, theo nguồn, công trình (kèm cường độ kg/m² khi có diện tích sàn), vật liệu, thiết bị, thầu phụ, theo tháng (biểu đồ + bảng), **mức đầy đủ dữ liệu** (đã tính / đã xác minh / tỷ lệ ước tính), **bảng nhóm thiếu hệ số** (đối tượng, số bản ghi, khối lượng, khoảng ngày), tiến độ mục tiêu, **giả định & phương pháp** và lời miễn trừ: số liệu quản trị nội bộ, chưa kiểm toán, không phải tuyên bố chứng nhận xanh/ESG.
6. **Bất thường & gợi ý** (quy tắc, có bằng chứng): nhiên liệu có mà không có giờ máy; suất tiêu hao > 2× trung vị của chính thiết bị (cần ≥ 5 nhật ký); điện tháng > 1,5× trung bình 3 tháng liền trước. Gợi ý: nhập hệ số còn thiếu, tập trung nguồn lớn nhất, kiểm tra nhiên liệu/điện, giảm chạy không tải, tăng tỷ lệ dữ liệu đo đếm. **So sánh phương án vật liệu**: tính phát thải từng phương án bằng hệ số hiện có; thiếu hệ số → “chưa tính”, không so sánh.
7. **Mục tiêu** (tuyệt đối t CO2e hoặc cường độ kg/m², theo năm và Scope; mục tiêu toàn doanh nghiệp cần phạm vi tất cả dự án) và **Báo cáo ESG nháp** (`esg.report.manage`, số `ESG-…`): ảnh chụp số liệu, hệ số đã dùng (nguồn, năm, trạng thái xác minh), giả định, **khoảng trống dữ liệu**, nội dung chưa bao gồm; trạng thái luôn “BẢN NHÁP – chưa được kiểm toán / xác minh độc lập”. Lưu trữ thay vì xóa.
- Pilot S7 (`POST /api/ai/os/templates/s7-sustainability`): SUSTAINABILITY_AGENT ở DRAFT, mức OBSERVE, vai trò `AI_AGENT_ESG` (chỉ đọc phát thải, dự án, vật tư, thiết bị), nghe `Carbon.EmissionsCalculated`; 4 công cụ đọc `esg.dashboard`, `esg.insights`, `esg.factors`, `esg.material_options`. Agent luôn nêu giả định và mức đầy đủ dữ liệu; không tạo hệ số, không xác minh, không tuyên bố đạt chứng nhận.

## Luồng đã chạy thật (S8 – Client Portal) – điều kiện “xong”: CĐT chỉ thấy lớp công bố của dự án được cấp; đổi projectId → 404; quyết định của CĐT có xác thực lại và lưu vết
1. **Mở cổng** (tab *Cổng CĐT* của dự án, `cpt.portal.manage`): dự án phải có chủ đầu tư; bật cổng và chọn các mục hiển thị trực tiếp (tiến độ đã xác nhận, mốc, nghiệm thu với CĐT, hợp đồng & thanh toán phía doanh thu), lời chào. Dự án đã hủy không bật được. Mọi thay đổi ghi audit + lịch sử cổng.
2. **Tài khoản CĐT**: *Tạo tài khoản* sinh tài khoản loại `CLIENT` gắn đối tác chủ đầu tư, công ty của dự án, mật khẩu tạm (hiện **một lần**, bắt buộc đổi ở lần đăng nhập đầu); hoặc cấp quyền cho tài khoản sẵn có **của cùng chủ đầu tư** (khác CĐT → `CLIENT_PARTNER_MISMATCH`). Vai trò: `VIEWER` xem, `REVIEWER` + góp ý/gửi tài liệu, `APPROVER` + phê duyệt; cờ xem tài chính; hiệu lực từ–đến. Sửa quyền, thu hồi (có lý do), đặt lại mật khẩu, khóa tài khoản (thu hồi mọi quyền, đổi security stamp). Tài khoản CLIENT không thể là quản trị tenant (CHECK).
3. **Công bố** (`cpt.content.publish`): chọn trong danh sách **chỉ gồm nội dung đủ điều kiện** – tài liệu của dự án độ mật PUBLIC/INTERNAL, không thuộc đấu thầu/NCC/thầu phụ, không gắn RFQ/PO/hợp đồng chi phí/công nợ phải trả/nghiệm thu không phải CĐT; ảnh hiện trường; vấn đề hiện trường chưa hủy; mô hình BIM có phiên bản READY. Tài liệu được **ghim theo phiên bản**: tài liệu có phiên bản mới thì nhà thầu phải bấm *Công bố phiên bản mới* thì CĐT mới thấy. *Thu hồi* có lý do, giữ lịch sử.
4. **Báo cáo tuần/tháng**: lập nháp (tuần ≤ 14 ngày, tháng ≤ 63 ngày), khi *Công bố* hệ thống **chốt ảnh số liệu** (tiến độ thực tế/kế hoạch, hạng mục chậm, mốc, nghiệm thu đã duyệt, vấn đề mở/đã xử lý, ảnh, số quyết định) – báo cáo không đổi theo số liệu sau đó.
5. **Phê duyệt** (`cpt.approval.submit`): trình CĐT các tài liệu **đang công bố, đúng phiên bản mới nhất đã công bố** (thiết kế, vật liệu/mẫu, nghiệm thu, thanh toán, bàn giao…) hoặc xác nhận một mốc (mỗi mốc chỉ một yêu cầu mở). Cần cổng đang bật và có ít nhất một tài khoản APPROVER. CĐT (chỉ `APPROVER`) chọn *Phê duyệt / Yêu cầu bổ sung / Từ chối* (hai lựa chọn sau bắt buộc ý kiến) và **nhập lại mật khẩu**: sai → 422 `REAUTH_FAILED`, ghi login log + audit `CLIENT_REAUTH_FAILED`, đủ 5 lần → khóa (`REAUTH_LOCKED`). Đúng → lịch sử vòng (cờ *đã xác thực lại*), audit `CLIENT_APPROVE/REJECT/REQUEST_INFO`, sự kiện `ClientPortal.ApprovalDecided`, thông báo PM/giám đốc/chỉ huy trưởng. Nhà thầu *Trình lại* (vòng +1) hoặc *Hủy*. Nhà thầu **không có thao tác quyết định thay CĐT** và AI không có công cụ phê duyệt.
6. **Phía CĐT** (`/client`): danh sách dự án được cấp (một dự án → vào thẳng); tổng quan (tiến độ thực tế/kế hoạch, chậm, chờ tôi phê duyệt, mốc sắp tới, nghiệm thu, vấn đề mở, ảnh mới, báo cáo mới, tài chính nếu được xem) kèm lời ghi chú nguồn số liệu; Tiến độ (Gantt kế hoạch–thực tế, chuyển dạng bảng, mốc, nghiệm thu); Tài liệu (lọc nhóm, phiên bản, tải – ghi audit `CLIENT_DOWNLOAD`; gửi tài liệu với REVIEWER/APPROVER → lưu vào hồ sơ dự án và công bố với nguồn “Do chủ đầu tư gửi”); Hiện trường; Báo cáo; Phê duyệt; Trao đổi (bình luận / làm rõ / phản hồi gắn với dự án, tài liệu, báo cáo, phê duyệt, mốc, hạng mục – nhà thầu được thông báo và trả lời trong tab *Cổng CĐT*); Mô hình BIM (xem 3D chỉ đọc); Tài chính; Trợ lý; Lịch sử của chính tài khoản.
7. **Trợ lý CĐT** (`POST …/ask`): phân loại câu hỏi bằng từ khóa (không dấu) thành 6 nhóm – % hoàn thành, hạng mục chậm, hồ sơ chờ tôi phê duyệt, vấn đề chưa xử lý, mốc tuần tới, nghiệm thu đã hoàn tất – và trả lời **bằng chính các hàm dịch vụ của cổng với danh tính CĐT đang hỏi** (cùng kiểm tra quyền, cùng lớp công bố, cùng các mục bật/tắt), kèm số liệu, nguồn, ngày số liệu. Câu hỏi ngoài phạm vi (giá vốn, lợi nhuận, giá mua, NCC, dự án khác…) → trả lời phạm vi được hỗ trợ, không có số liệu. Không dùng LLM, không có agent nền với quyền cao hơn người hỏi.

## Luồng đã chạy thật (S9 – Unified Intelligence) – điều kiện “xong”: mọi kết luận có loại dữ liệu, thời điểm, nguồn; người dùng chỉ thấy mảng mình có quyền; quyết định thuộc về người
1. **Thu thập tín hiệu** (`SignalCollector`): với mỗi dự án trong phạm vi người xem, đọc trực tiếp từ dịch vụ/repository của từng phân hệ – WBS và khối lượng đã xác nhận, Cost Intelligence + ảnh chụp lợi nhuận, dòng tiền đã thu/chi + công nợ, Contract Intelligence (nghĩa vụ của ta, hạn thông báo, sự kiện ảnh hưởng chưa khiếu nại, khiếu nại mở), Field Intelligence + QA/QC, cổng CĐT (phê duyệt chờ), BIM, benchmark. Mảng nào người xem không có quyền thì **không đọc** và liệt kê ở `hiddenDomains`.
2. **Đánh giá rủi ro** (`RiskEngine`, thuần, có unit test): 15 yếu tố trong 6 mảng (tiến độ, chi phí & lợi nhuận, dòng tiền, hợp đồng, hiện trường, CĐT), mỗi yếu tố có mức OK / WATCH / HIGH / CRITICAL / INSUFFICIENT, giá trị, **ngưỡng ghi bằng chữ**, giải thích, loại dữ liệu, thời điểm, nguồn + đường dẫn màn hình, và danh sách dữ liệu còn thiếu. Mức tổng = điểm cao nhất có điều chỉnh theo số yếu tố xấu; chỉ tính trên các yếu tố người xem được thấy. Chưa có ngân sách và chưa ghi nhận chi phí → biên lợi nhuận *Thiếu dữ liệu* (không hiển thị biên 100%).
3. **Lưu & theo dõi**: *Tính lại* (thủ công, `intel.insight.view` + phạm vi dự án) hoặc tác vụ nền 5 phút/lần (hàng đợi) và mỗi ngày một lần (toàn bộ) ghi `intel.ProjectRiskSnapshot` (một bản/ngày/dự án, MERGE). Mức tăng so với lần trước → phát sự kiện `Project.RiskEscalated` (một lần, idempotent) + thông báo cho quản lý dự án + audit `INTEL_RISK_REFRESH`. Lần đánh giá định kỳ đầu tiên là mốc nền, không phát cảnh báo.
4. **Khuyến nghị liên phân hệ**: 8 quy tắc (`DELAY_CLAIM`, `NOTICE_DEADLINE`, `MARGIN_ANOMALY`, `MARGIN_SCHEDULE`, `COLLECT_CASH`, `CLIENT_APPROVAL_CASH`, `FIELD_SCHEDULE`, `DATA_GAPS`), mỗi khuyến nghị có căn cứ (các yếu tố đã dùng), mức ưu tiên, đề xuất hành động (bản nháp cho người – không tự gửi, tự duyệt hay tự sửa dữ liệu) và màn hình liên quan. Upsert theo dấu vân tay: tính lại không tạo trùng và **giữ quyết định của người**; dữ liệu hết điều kiện → hệ thống tự chuyển *Đã hết hiệu lực* (RESOLVED); điều kiện quay lại → mở lại.
5. **Người quyết định** (`intel.recommendation.manage`): Nhận xử lý / Bỏ qua (bắt buộc lý do) / Mở lại, có rowversion (409 khi dữ liệu đã đổi), audit; RESOLVED chỉ do hệ thống đặt (400).
6. **CEO 360 & bảng vai trò** (`/intelligence`): danh mục dự án, lợi nhuận dự kiến (Dự báo, từ ảnh chụp lợi nhuận; dự án chưa có cơ sở chi phí bị loại khỏi số dự báo), dòng tiền (tiền hiện có – Thực tế; thiếu hụt 30/90 ngày – Dự báo), rủi ro dự án, hiệu suất tiến độ, khuyến nghị ưu tiên; các tab CFO / Giám đốc dự án / Chỉ huy trưởng (dự án tôi phụ trách) / Kế toán lọc cùng dữ liệu; tab *Hàng đợi sự kiện* cho `ai.automation.manage`.
7. **Hỏi Conbase** (Ctrl+J hoặc nút ✨ trên thanh đầu trang): `CommandParser` (không dấu, quy tắc, không LLM, không SQL) xếp câu hỏi vào 10 ý định (tổng hợp dự án, lợi nhuận, rủi ro hợp đồng, so sánh dự án tương tự, dòng tiền, tiến độ/hiện trường, rủi ro danh mục, carbon, BIM, cổng CĐT) hoặc *chưa hiểu* kèm gợi ý; tìm dự án theo mã/tên trong phạm vi người hỏi (nhiều dự án → danh sách chọn; không có → NEEDS_PROJECT, không lộ tên dự án ngoài phạm vi); trả lời từng dòng có loại dữ liệu/thời điểm/nguồn và mở màn hình dữ liệu (chỉ đường dẫn nội bộ). Lưu `intel.CommandLog`.
8. **Tích hợp theo sự kiện**: `IntelligenceWorker` đọc `ai.BusinessEvent` sau checkpoint (`intel.ConsumerCheckpoint`), chỉ các sự kiện đã ổn định và **dừng ở sự kiện đầu tiên chưa ổn định** để không bỏ sót; gom theo dự án vào `intel.RiskRefresh` (giữ mã truy vết, số sự kiện), xử lý có thử lại lũy tiến, quá số lần → DEAD_LETTER; *Chạy lại* có audit.
9. **Ma trận mức tự chủ** (`ai.AutonomyPolicy`, tab *Mức tự chủ* ở `/ai/os`): giới hạn theo agent × lĩnh vực × công cụ (ô trống = tất cả); mức hiệu lực = thấp nhất của mức agent và mọi giới hạn khớp (ánh xạ L1–L5: Quan sát → Khuyến nghị → Đề xuất → Thực thi có kiểm soát); ToolEngine từ chối kèm lý do “giới hạn bởi ma trận mức tự chủ”. Phê duyệt tài chính, ký hợp đồng, chuyển tiền, quyết định an toàn vẫn luôn cần người ở mọi mức.
10. **Agent tổng hợp mẫu** (`POST /api/intelligence/agent/install`): UNIFIED_INTELLIGENCE_AGENT ở DRAFT, mức OBSERVE, vai trò `AI_AGENT_INTEL` chỉ quyền `.view`, công cụ `intel.project_overview`, `intel.portfolio_risk` (chỉ đọc, chạy bằng quyền của người yêu cầu) + giao việc cho agent chuyên trách; nghe `Project.RiskEscalated`.

## Quản lý công việc (V084 – Phase 1)
1. Người quản lý (`prj.task.manage`) tạo công việc trong dự án đang thực hiện → mã `CV-yyyy-nnnnn`, trạng thái bắt đầu của quy trình doanh nghiệp, người được giao nhận thông báo (một lần).
2. Người thực hiện / phối hợp chuyển trạng thái theo bước chuyển đã cấu hình (WIP theo dự án), cập nhật %, checklist, bình luận, đính kèm.
3. Việc **cần duyệt**: người thực hiện chuyển tới bước kiểm tra; người duyệt (hoặc người quản lý nếu chưa có người duyệt) đưa sang Hoàn thành – không tự duyệt.
4. `TaskReminderScheduler` (15 phút) gửi nhắc theo giờ hẹn và báo quá hạn một lần/ngày; chạy lại không gửi trùng.
5. Báo cáo/dashboard qua Report Studio nguồn `TASK`. Chi tiết: `docs/20-work-management.md`.
6. **Gantt (V085)**: người quản lý nối phụ thuộc (FS/SS/FF/SF + trễ), kéo/giãn thanh hoặc *Sửa ngày* → hệ thống tính thử (dời các việc sau, kiểm tra vòng lặp, báo vi phạm, ngày kết thúc mới) → người dùng xác nhận → server kiểm tra lại với `rowVersion` rồi lưu. Lưu phiên bản kế hoạch (WBS + công việc) để so sánh; đường găng và dự báo tính lại mỗi lần xem.

# A — Cấu hình nghiệp vụ, Kiến trúc, CSDL & Bảo mật (Agent 01 + Agent 09)

Phạm vi: khảo sát CHỈ ĐỌC mã nguồn `/home/user/conbase` (src/, database/migrations V001–V101, database/rollback, web/src, tests/). Mọi kết luận dưới đây có bằng chứng `file:dòng`; điều chưa kiểm chứng được ghi rõ "cần xác minh". Không sửa file nào trong repo.

Quy ước trạng thái: **CÓ ĐỦ** / **MỘT PHẦN** / **CHƯA CÓ**.

---

## 0. Bức tranh kiến trúc (đã kiểm chứng)

- 5 project .NET 8: Api (33 file controller), Application (service + nghiệp vụ), Domain (Permissions), Infrastructure (93 repository Dapper, job nền, bảo mật), Shared. Không dùng EF.
- Tầng nghiệp vụ nằm đúng chỗ: controller mỏng (`src/Conbase.Api/Controllers/Base.cs:9-15`, `[Authorize]` toàn cục); quyền + phạm vi dữ liệu kiểm ở service (`EnsurePermissionAsync` / `EnsureProjectAccessAsync`); SQL chỉ nằm trong repository.
- Giao dịch: `DbSession.InTransactionAsync` (giao dịch lồng nhau gộp vào giao dịch ngoài) — `src/Conbase.Infrastructure/Data/Db.cs:49-72`. Đánh số chứng từ bắt buộc chạy trong giao dịch (`CoreServices.cs:62`).
- Migration: có checksum, script đã phát hành không được sửa (`MigrationRunner.cs:12-13`). Có script rollback `.down.sql` cho V026–V101 (76 file trong `database/rollback/`); **V001–V025 không có rollback**.
- Tách quyền DB: tài khoản runtime có quyền tối thiểu, `DENY UPDATE, DELETE` trên `core.AuditLog` và `sec.ExportAuditLog` (`V027__runtime_least_privilege.sql:17`, `V091__export_security.sql:186`).

---

## 1. Cấu hình theo mô hình kinh doanh (Business-model configuration)

| Hạng mục | Trạng thái | Bằng chứng | Khoảng trống |
|---|---|---|---|
| Chọn loại hình doanh nghiệp khi khởi tạo (CĐT, tổng thầu, nhà thầu chính/phụ, dân dụng, công nghiệp, hạ tầng, MEP, EPC, tư vấn TK/GS, QLDA, cung ứng VT, tập đoàn) | **CHƯA CÓ** | `core.Tenant` chỉ có TenantCode/Name/TaxCode/Status (`V002__tables.sql:9-17`). Không có cột/bảng BusinessType/TenantType nào (grep `BusinessType|TenantType|CompanyType` không ra). Tenant chỉ được tạo bởi `Bootstrapper.SeedFirstTenantAsync` khi DB rỗng (`Bootstrapper.cs:253-277`); không có API/UI đăng ký tenant hay wizard thiết lập ban đầu. | Không có hồ sơ mô hình kinh doanh, không có gói cấu hình mặc định theo loại hình (module, vai trò, quy trình, danh mục). |
| Bật/tắt module theo tenant | **CHƯA CÓ** | Menu cố định trong `web/src/layouts/navigation.ts:15+`, chỉ ẩn theo quyền (`perms`). Không có bảng cấu hình module. Ngoại lệ duy nhất: bật/tắt **loại hồ sơ dự toán** `est.EstimateTypeConfig.IsEnabled` (`V075__estimate_files_takeoff.sql:69-85`). | Doanh nghiệp tư vấn/giám sát vẫn thấy toàn bộ kho, mua hàng, GL… (chỉ ẩn được bằng cách bớt quyền). |
| Menu cấu hình được | **MỘT PHẦN** | "Tùy chỉnh menu" theo **từng người dùng** (`web/src/pages/account/MenuSettingsPage.tsx:21-22`, lưu `core.UserPreference` – V030). | Không có menu mặc định theo tenant/vai trò/mô hình kinh doanh. |
| Trạng thái chứng từ cấu hình được | **MỘT PHẦN** | Chỉ **công việc** (Work Management) có trạng thái + chuyển trạng thái cấu hình: `prj.TaskStatus`, `prj.TaskTransition` (`V084__work_management_core.sql:13,40`). Mọi chứng từ nghiệp vụ dùng CHECK cố định, ví dụ `CK_prj_Project_Status` (`V002__tables.sql:863`), `CK_ctr_Contract_ContractType` (`V002__tables.sql:2024`). | Không thêm được trạng thái/bước nghiệp vụ (vd. "Chờ TVGS ký") cho HĐ, nghiệm thu, thanh toán. |
| Trường tùy biến (custom fields) | **CHƯA CÓ** | Không có bảng/cột kiểu CustomField/ExtraField/EAV (grep rỗng). | |
| Mẫu biểu (form/print templates) | **MỘT PHẦN** | Chỉ có mẫu báo cáo Studio `rpt.ReportTemplate` (`V023__studio_report_templates.sql:7`), mẫu công việc `prj.TaskTemplate` (V087), mẫu tổng hợp kinh phí dự toán (menu `/est-calc-templates`). | Không có mẫu in chứng từ (biên bản nghiệm thu, đề nghị thanh toán, phiếu xuất kho) cấu hình theo tenant. |
| Ma trận phê duyệt cấu hình được | **CÓ ĐỦ** (tốt) | `wf.WorkflowDefinition` theo DocumentType + Company/Branch/Project + MinAmount/MaxAmount + Priority + VersionNo (`V002__tables.sql:538-558`); bước ROLE/USER/PROJECT_MANAGER/DEPARTMENT_HEAD/REQUESTER_MANAGER, ALL/ANY/QUORUM, điều kiện JSON, trả lại, bỏ qua (V081, V093:17-51); sơ đồ graph (V094:14-16); song song/trả về (V095). Không có quy trình phù hợp → từ chối trình (NO_WORKFLOW) chứ không tự duyệt (`WorkflowService.cs:896-900`). Người trình không tự duyệt (`WorkflowService.cs:352`), chống ủy quyền cho chính người trình (`:375`). Quy trình mặc định 1 bước "Ban lãnh đạo" cho từng loại chứng từ (`Bootstrapper.cs:195-215`). | Không có bộ quy trình mẫu theo mô hình kinh doanh. |
| Vai trò mẫu (role templates) | **MỘT PHẦN** | 19 vai trò mẫu cố định trong code (`Bootstrapper.cs:31-136`: DIRECTOR, PROJECT_MANAGER, WAREHOUSE, PROCUREMENT, SALES, QS, ACCOUNTANT, SITE_ENGINEER, ESG_OFFICER, VIEWER, 9 vai trò AI agent). Áp cho mọi tenant như nhau. | Thiếu vai trò cho CĐT/Ban QLDA, TVGS, TV thiết kế, chỉ huy trưởng, an toàn, QA/QC, nhân sự. Không có bộ vai trò theo loại hình. |
| Danh mục (lookup) theo tenant | **MỘT PHẦN** | `core.LookupValue.TenantId NULL` cho phép giá trị riêng tenant (`V002__tables.sql:387-396`); seed PROJECT_TYPE (Dân dụng/Công nghiệp/Hạ tầng/Giao thông/Thủy lợi/MEP/Nội thất), TRADE… (`V004__reference_data.sql:20-40`). API chỉ **đọc** (`AdminControllers.cs:83-90`); không có code INSERT/UPDATE `core.LookupValue` trong src. | Tenant không tự thêm/sửa danh mục được. |
| Tham số hệ thống (core.Setting) | **MỘT PHẦN** | Bảng `core.Setting` (TenantId, CompanyId, Key, Value) (`V002__tables.sql:398-410`) nhưng chỉ dùng cho `work.capacity` (`WorkPlanRepository.cs:19-40`). Các tham số khác nằm rải rác: `gl` options (V074), `fin.ProjectCostPolicy` (ngưỡng vượt ngân sách, phương pháp EAC — `CostAllocation.cs:96-99,393-412`), `cpt.ProjectSetting`. | Không có màn hình "Cấu hình doanh nghiệp" tập trung; định dạng số chứng từ cố định `Prefix-YYYY-00000` (`CoreServices.cs:60-73`), không có UI sửa Prefix/Padding. |
| Hướng nghiệp vụ hệ thống | — | Mô hình dữ liệu hướng **nhà thầu** (HĐ Direction REVENUE/COST, ContractType INVESTOR/MAIN_CONTRACTOR/SUBCONTRACT/SUPPLY/SERVICE/EQUIPMENT_RENTAL — `V002__tables.sql:2024-2025`). CĐT chỉ hiện diện như đối tác + cổng CĐT (S8). | Mô hình CĐT/Ban QLDA (tổng mức đầu tư → kế hoạch vốn → giải ngân → quyết toán vốn), tư vấn (hợp đồng dịch vụ theo giờ/sản phẩm), cung ứng VT (bán hàng/xuất bán) chưa có luồng riêng. |

**Kết luận mục 1: MỘT PHẦN** – mạnh ở ma trận phê duyệt; thiếu hẳn lớp "Business Model Configuration" (loại hình → module → vai trò → quy trình → danh mục mặc định).

---

## 2. Đa công ty / đa dự án / tập đoàn

| Hạng mục | Trạng thái | Bằng chứng | Khoảng trống |
|---|---|---|---|
| Nhiều công ty trong 1 tenant, chuyển ngữ cảnh công ty | **CÓ ĐỦ** | `core.Company`, `core.UserCompany`; header `X-Company-Id` được đối chiếu với danh sách công ty của user, sai → 403 `COMPANY_FORBIDDEN` (`src/Conbase.Api/Infrastructure/Middleware.cs:73-107`). Số chứng từ theo công ty (V096; unique `(CompanyId, …No)`). | |
| Cây công ty mẹ–con | **MỘT PHẦN** | Cột `ParentCompanyId` + FK + kiểm tra vòng lặp (`V002__tables.sql:45`, `V003__constraints.sql:15`, `AdminService.cs:90-92`). | Chỉ lưu; **không được dùng** ở bất kỳ báo cáo/phân quyền nào (grep `ParentCompanyId` chỉ ra Admin CRUD). |
| Hợp nhất số liệu tập đoàn (consolidation) | **CHƯA CÓ** | Grep `consolidat|intercompany` rỗng. Mọi truy vấn nghiệp vụ lọc `CompanyId = @CompanyId` của ngữ cảnh hiện tại, kể cả kiểm tra dự án (`AuthorizationService.cs:107`). | Lãnh đạo tập đoàn không xem được danh mục dự án/công nợ/dòng tiền/lãi lỗ hợp nhất nhiều công ty; phải chuyển từng công ty. |
| Giao dịch nội bộ tập đoàn (inter-company) | **CHƯA CÓ** | `core.Partner` không liên kết `core.Company` (`V002__tables.sql:97-128`). | HĐ giữa công ty mẹ – con, loại trừ nội bộ khi hợp nhất không hỗ trợ. |
| Đa tiền tệ / đa quốc gia | **MỘT PHẦN** | `Company.BaseCurrencyId`, tài khoản ngoại tệ, chênh lệch tỷ giá (V057–V059). Nhưng tiền hạch toán cố định `VND` (`CashVouchers.cs:158`, 17 chỗ `"VND"` trong Application/Infrastructure); múi giờ nghiệp vụ cố định Asia/Ho_Chi_Minh (`CoreServices.cs:10-17`). | Công ty con ở nước khác/đồng tiền khác chưa dùng được. |
| Đa dự án + phạm vi dữ liệu theo dự án | **CÓ ĐỦ** | Xem mục 3. | |

**Kết luận mục 2: MỘT PHẦN** – đa công ty, đa dự án tốt; tập đoàn (hợp nhất, nội bộ, cây công ty có hiệu lực) chưa có.

---

## 3. Cô lập tenant & phạm vi dữ liệu

### 3.1 TenantId lấy từ danh tính đã xác thực — **CÓ ĐỦ**
- `HttpCurrentUser.TenantId` đọc claim JWT (`src/Conbase.Api/Infrastructure/CurrentUser.cs:13`); không controller nào nhận TenantId từ route/body (grep `TenantId` trong Controllers chỉ ra signed-download dùng grant đã ký – `ExportSecurityController.cs:127-133`).
- Mỗi request kiểm tra security stamp + tenant ACTIVE + phiên chưa thu hồi (`Program.cs:66-113`).
- Đăng nhập theo tenant (host → tenant, `TenantSites.cs`; `AuthService.cs:23-32`).
- Tài khoản CLIENT bị chặn mọi API nội bộ (`Middleware.cs:134-155`); SUPPLIER/SUBCONTRACTOR không bao giờ nhận quyền nội bộ (`AuthorizationService.cs:58` chỉ INTERNAL/SYSTEM).

### 3.2 Bộ lọc tenant trong truy vấn — **MỘT PHẦN (thiết kế "kiểm cổng ở service")**
- Mẫu nhất quán: đọc đầu phiếu bằng `TenantId + CompanyId + Id` → `EnsureProjectAccessAsync` → các truy vấn con chỉ theo khóa cha/Id. Ví dụ `ConstructionService.ProgressAccessAsync`/`DiaryAccessAsync` (`Construction.cs:491-497, 615-621`), `CompleteInspectionAsync` (`Construction.cs:659-663`), `AcceptanceService.RowAsync` (`Acceptance.cs:249-255`), `PaymentPlanService` kiểm `line.PlanId == id` sau khi khóa plan (`Payments.cs:171-173`).
- Quét tự động 93 repository: ~818 câu SQL không chứa `TenantId` (đa số là truy vấn bảng con theo khóa cha, ví dụ `AcceptanceRepositories.cs:20, 201, 213, 225`; `FinanceRepositories.cs:608-609`). Các mẫu đã lấy (Acceptance, Construction, Payments, Inventory, Bim, Contracts) đều được bảo vệ ở service.
- **Không có lớp phòng thủ ở DB** (không Row-Level Security / SESSION_CONTEXT — grep rỗng). Một lỗi quên kiểm cổng ở service mới = rò rỉ chéo tenant. Chưa có test tự động quét "mọi endpoint theo Id phải trả 404 với Id của tenant khác" (có `TenantLinkTests.cs` nhưng không bao phủ toàn bộ – cần xác minh phạm vi).

### 3.3 Phạm vi dữ liệu theo dự án — **CÓ ĐỦ (có lưu ý)**
- Quyền + phạm vi đọc từ DB, không tin token; cache 30 s (`AuthorizationService.cs:47-70`, `IdentityModels.cs:13`). Phạm vi tính **theo từng quyền** (`:86-98`).
- Vị từ chung `ScopeSql.ProjectPredicate` (TENANT/COMPANY/BRANCH/PROJECT/ASSIGNED/OWN) (`AuthorizationService.cs:10-21`) được dùng trong list dự án (`ProjectRepository.cs:25,123`), công nợ có/không dự án (`FinanceRepositories.cs:13`), v.v.
- Lưu ý:
  - Scope `DEPARTMENT` bị quy về "dự án được phân công" (`AuthorizationService.cs:97`), dữ liệu không gắn phòng ban (doc 05 thừa nhận).
  - Chứng từ cấp công ty (phiếu thu/chi, quỹ) không lọc theo dự án: ai có `pay.bank.view` ở bất kỳ phạm vi nào thấy toàn bộ phiếu của công ty (`CashVouchers.cs:160-164`). Có thể là chủ ý (thủ quỹ), nhưng cần ghi vào ma trận quyền.
  - **Nhật ký kiểm toán bỏ qua phạm vi công ty/dự án** – xem BUG B-03.

---

## 4. Toàn vẹn dữ liệu

| Hạng mục | Trạng thái | Bằng chứng | Khoảng trống |
|---|---|---|---|
| Khóa ngoại | **CÓ ĐỦ (≈94%)** | Quét migration: 1037 cột `*Id` bigint, 975 có FK; 340 FK `TenantId`. Thiếu FK chủ yếu là cột đa hình (EntityId/SourceId/TargetId) hoặc snapshot có chủ ý (`V078__estimate_resources_reports.sql:9`). | Thiếu FK đáng kể: `est.BoqItem.NormId` (`V077:24`), `est.Boq.ContractBoqId` (`V079:17`), `est.Boq.ReviewInstanceId`, `tnd.BidFloor/BidEvaluation.WorkflowInstanceId` (`V081:42,49`), `prj.WbsBaselineItem.WbsItemId` (snapshot), `core.AuditLog.CompanyId`. |
| Ràng buộc duy nhất | **CÓ ĐỦ** | 301 unique index; số chứng từ theo `(CompanyId, No) WHERE IsDeleted=0` cho Project/PO/Contract/Acceptance/PaymentClaim/PaymentVoucher/Payable…; `UX_acp_PaymentClaim_2 (ContractId, PeriodNo)`; `UX_fin_Budget_2 (ProjectId) WHERE IsCurrent=1`; `UX_fin_Payable_3 (PaymentClaimId)`; `UX_gl_JournalEntry_Source` chống ghi sổ trùng (`V053__general_ledger.sql:147-148`); `UX_wf_WorkflowInstance_1` 1 luồng PENDING/chứng từ. | |
| Khóa lạc quan (rowversion) | **CÓ ĐỦ** | Mọi bảng sinh từ model có `RowVersion rowversion`; 38 service dùng `ParseRowVersion` khi sửa; cập nhật `WHERE RowVersion=@rv` → `CONCURRENCY_CONFLICT` (vd. `Contracts.cs:246-253`). | Phiếu thu/chi không có thao tác sửa (ghi sổ ngay khi lập) nên không cần. |
| Khóa bi quan cho số lượng/tiền | **CÓ ĐỦ** | Tồn kho: `UPDLOCK, HOLDLOCK` + `CHECK (Quantity >= 0)` (`InventoryRepository.cs:496`, `V002__tables.sql:2325-2326`); ghi sổ kho kiểm lại trạng thái trong giao dịch (`Inventory.cs:488-512`). Nghiệm thu: khóa HĐ + dòng HĐ khi trình/duyệt (`Acceptance.cs:185-197, 401-446`). Thanh toán: khóa plan/line/payable/bank (`Payments.cs:140-142, 470-476`). Kỳ kế toán khóa sổ được kiểm khi ghi sổ (`Inventory.cs:496-497`). | Nghiệm thu nội bộ không kiểm lại khi trình/duyệt (BUG B-01). |
| Idempotency key | **MỘT PHẦN** | Có cho sự kiện nghiệp vụ (`ai.BusinessEvent.IdempotencyKey`, `AiOsRepository.cs:568-576`), thực thi tool AI (`:123-137`), webhook ngân hàng (`UX_pay_BankStatementLine_ExternalId`, `V052__sepay_webhook.sql:20`), ghi sổ GL. | **Không có** idempotency key cho POST tạo chứng từ tài chính (phiếu thu/chi, đề nghị thanh toán) – xem B-05. |
| Xóa mềm | **CÓ ĐỦ (đầu phiếu)** | `IsDeleted` + unique lọc `WHERE IsDeleted = 0`. Dòng chi tiết nháp bị xóa cứng rồi chèn lại (`ContractRepository.cs:262`, ~60 câu `DELETE` dòng con) – chỉ khi Nháp (`Contracts.cs:241`). | Lịch sử dòng nháp chỉ còn trong AuditLog. |
| Phiên bản hóa dữ liệu | **CÓ ĐỦ** | Ngân sách VersionNo/IsCurrent, WBS baseline (V062), phiên bản dự toán (V080), phụ lục giá (V034), phiên bản quy trình (VersionNo), BIM model versions. | |
| Audit trail tài chính/HĐ/thanh toán/nghiệm thu | **CÓ ĐỦ** | `AuditService` ghi `core.AuditLog` **trong cùng giao dịch** (`CoreServices.cs:27-55`); runtime bị DENY UPDATE/DELETE (`V027:17`). Quét Application: mọi service có thao tác ghi đều gọi `audit.WriteAsync` (ngoại lệ: Preferences, QrLogin, SePay – SePay ghi qua BankConnectionRun). | `BeforeJson` thường chỉ chứa Status (vd. `Acceptance.cs:175` before = null) → không xem được giá trị cũ của từng trường. |
| Giao dịch bao quanh ghi nhiều bảng | **CÓ ĐỦ (mẫu đã lấy)** | `InTransactionAsync` ở mọi luồng ghi đã lấy mẫu (Acceptance, Inventory, Contracts, Payments, CashVouchers). | |
| Rollback migration | **MỘT PHẦN** | `database/rollback/V026…V101.down.sql`. | V001–V025 (lõi, tài chính phase5, AI…) không có rollback. |

---

## 5. Hiệu năng ở quy mô hàng triệu bản ghi

| Hạng mục | Trạng thái | Bằng chứng / khoảng trống |
|---|---|---|
| Index cho bộ lọc nóng | **CÓ ĐỦ phần lớn** | FK đều có index; covering index V099–V100 (vd. `IX_fin_ProjectLedger_ProjectSource`, `IX_ops_ProgressEntry_Project`, `IX_pay_BankTransaction_Account`). `fin.ProjectLedger` không có index `(ProjectId, EntryDate)` cho báo cáo theo kỳ – cần xác minh kế hoạch truy vấn. |
| Phân trang | **CÓ ĐỦ** | List dùng `OFFSET/FETCH` + `COUNT_BIG(*)`. Các list không TOP chủ yếu là bảng cấu hình nhỏ. |
| Nhật ký kiểm toán | **RỦI RO** | `ListAuditAsync` (`AdminRepository.cs:294-309`): `COUNT_BIG(*)` mỗi trang + `LIKE '%x%'` trên Action/EntityName; index chỉ `(TenantId, EntityName, EntityId)` / `(TenantId, CreatedAt)`. Với hàng chục triệu dòng audit → quét lớn mỗi lần mở trang. Không có chính sách lưu trữ/partition cho `core.AuditLog`, `core.OutboxMessage`, `ai.BusinessEvent`. |
| N+1 | **MỘT PHẦN** | 69 vòng lặp gọi repository từng phần tử trong Application. Ví dụ: nghiệm thu nội bộ 2 truy vấn/dòng (`Acceptance.cs:345-353`); tạo HĐ từ kết quả chọn thầu 1 truy vấn/dòng (`Contracts.cs:228-229`). Ảnh hưởng khi BOQ hàng nghìn dòng. |
| Vị từ phạm vi | Thấp | `IN @ScopeProjectIds` do Dapper bung thành tham số → giới hạn 2100 tham số SQL Server nếu 1 user được gán >2000 dự án theo PROJECT scope (cần xác minh thực tế). |

---

## 6. Job nền, outbox/tích hợp sự kiện, logging

| Hạng mục | Trạng thái | Bằng chứng / khoảng trống |
|---|---|---|
| Job nền | **CÓ ĐỦ** | 12+ `BackgroundService` (Outbox e-mail, SLA phê duyệt, HrOnline, ngân hàng, GL tự động, nhắc HĐ/bảo lãnh, kiểm quỹ, hạn thầu, dòng tiền, benchmark, BIM, AI agent) (`BackgroundJobs.cs`), mỗi tenant/công ty chạy scope riêng dưới `SystemActor`, lỗi một tenant không dừng tenant khác (`:258-300`). |
| Chạy nhiều instance | **MỘT PHẦN** | Một số job claim bằng `UPDLOCK, READPAST` (AgentRun, BIM, ExportJob) hoặc `sp_getapplock`; GL an toàn nhờ unique index. **OutboxDispatcher không claim hàng** (`BackgroundJobs.cs:57-87`) → 2 instance bật job sẽ gửi trùng e-mail. Tài liệu yêu cầu chỉ bật job ở 1 instance (`docs/13-deployment-guide.md:17`) – ràng buộc vận hành, không có chặn kỹ thuật. Cache quyền/công ty (`AuthorizationService.TenantVersions` static, `Middleware.cs:82-90`) cục bộ theo tiến trình: thu hồi quyền có hiệu lực trên instance khác sau tối đa 30 s. |
| Outbox / sự kiện | **MỘT PHẦN** | Outbox giao dịch cho sự kiện nghiệp vụ (`BusinessEventPublisher.cs:6-19`, idempotency, dead-letter `AiOsRepository.cs:587-600`), 22 điểm publish. Chỉ tiêu thụ nội bộ (AI agent/automation). Không có webhook/đẩy sự kiện ra hệ thống ngoài (kế toán, ngân hàng chiều đi, CĐT). `core.OutboxMessage` chỉ EMAIL/SMS (`V002__tables.sql:482-498`). |
| Logging không lộ bí mật | **CÓ ĐỦ** | Không tìm thấy log chứa password/token/secret; middleware lỗi chỉ log exception + TraceId, trả thông điệp nghiệp vụ (`Middleware.cs:19,54`). Rotation khóa bí mật chỉ log số lượng (`SecretRotation.cs:48-50`). `appsettings.json` không chứa bí mật; `appsettings.Development.json` có khóa/mật khẩu dev (sa) – `ConfigurationChecks.cs:31-38` cảnh báo khi dùng giá trị dev. |

---

## 7. LỖI / RỦI RO ĐÃ KIỂM CHỨNG TRONG CODE

| # | Mức | Mô tả | Bằng chứng | Kịch bản lỗi cụ thể |
|---|---|---|---|---|
| B-01 | **Medium** | Nghiệm thu **nội bộ** (không gắn HĐ) chỉ kiểm khối lượng lũy kế ≤ BOQ lúc tạo/sửa, và chỉ đếm biên bản **đã duyệt**; khi trình và khi duyệt không kiểm lại. | `Acceptance.cs:345-353` (kiểm lúc validate, `InternalAcceptedAsync` chỉ đếm `Status = APPROVED` – `AcceptanceRepositories.cs:38-44`); `SubmitAsync` chỉ kiểm khi `row.ContractId is {}` (`Acceptance.cs:187`); `OnApprovedAsync` chỉ kiểm khi `a.ContractId is {}` (`:406`). | BOQ hạng mục X = 100 m³. Kỹ sư A lập NT nội bộ 80 m³, kỹ sư B lập NT nội bộ 70 m³ (cả hai đều Nháp → "đã duyệt trước" = 0 → hợp lệ). Cả hai trình và được duyệt → lũy kế nội bộ 150 m³ > BOQ 100 m³, không cảnh báo. Ảnh hưởng số liệu tiến độ/sản lượng nội bộ, đối chiếu với NT CĐT. |
| B-02 | **Medium** | Phiếu thu/chi buộc **số tiền nguyên** kể cả khi tài khoản nguồn là ngoại tệ. | `CashVouchers.cs:189` (`input.Amount != decimal.Round(input.Amount, 0)` → lỗi "số nguyên đồng"), trong khi số tiền nhận ngoại tệ được phép 2 số lẻ (`:225`). Test FX chỉ bán 40 USD (số nguyên) – `GlFxTransferTests.cs:56`. | Bán 40,25 USD từ tài khoản USD sang VND, hoặc chi 1.250,50 USD trả nhà cung cấp nước ngoài → API từ chối; người dùng phải làm tròn sai số liệu ngân hàng → lệch sao kê/đối chiếu. |
| B-03 | **High** (với doanh nghiệp đa công ty / tập đoàn) | Xem nhật ký kiểm toán chỉ kiểm quyền `core.audit.view`, lọc theo **tenant**, không lọc công ty/dự án; vai trò mẫu DIRECTOR tự có quyền này vì lấy mọi quyền `*.view`. | `AdminService.cs:445-449`; `AdminRepository.cs:294-309` (where chỉ `a.TenantId`); `Bootstrapper.cs:35` (`p.EndsWith(".view")`); `Permissions.cs:20`. | Giám đốc công ty con A (role DIRECTOR, scope COMPANY=A) mở "Nhật ký hệ thống" → thấy `AfterJson` của mọi thay đổi ở công ty B: giá dự thầu, giá trị HĐ, phiếu chi, đơn giá NCC… vượt qua cả phân tách công ty lẫn phạm vi dự án. |
| B-04 | **Low** | Số chứng từ lấy năm theo **ngày hệ thống**, không theo ngày chứng từ. | `CoreServices.cs:63` (`clock.Today.Year`). | Ngày 02/01/2027 lập phiếu nhập kho ngày chứng từ 30/12/2026 → số `NK-2027-00001` cho chứng từ năm 2026; sổ năm 2026 có số của năm 2027, lệch dãy số khi kiểm toán. |
| B-05 | **Medium – cần xác minh UI** | Không có idempotency key cho tạo phiếu thu/chi/đề nghị thanh toán; phiếu thu/chi ghi sổ ngay khi tạo. | `CashVouchers.cs:178-…` (tạo + ghi sổ trong 1 lệnh, không khóa trùng); grep `idempoten` chỉ thấy AI/BusinessEvent. | Mạng chập chờn, client tự retry hoặc người dùng bấm 2 lần → 2 phiếu chi cùng nội dung, số dư quỹ bị trừ 2 lần (thu một phần công nợ vẫn hợp lệ ở lần 2). Cần kiểm tra nút gửi ở web có khóa khi đang gửi không. |
| B-06 | **Low (vận hành)** | OutboxDispatcher không claim hàng → gửi trùng e-mail khi >1 instance bật job. | `BackgroundJobs.cs:57-74`. | Triển khai 2 node sau load balancer quên đặt `Jobs__Enabled=false` → mỗi thông báo phê duyệt gửi 2 lần. |
| B-07 | **Low** | Thu hồi quyền/công ty không lan truyền tức thời giữa các instance. | `AuthorizationService.cs:45, 111` (static dictionary), `Middleware.cs:82-90` (cache 30 s). | Khóa quyền chi tiền của nhân viên nghỉ việc: trên node khác họ vẫn thao tác được tới 30 s (phiên/khóa tài khoản thì bị chặn nhờ security stamp – rủi ro chỉ ở thay đổi vai trò). |
| B-08 | **Low** | Thiếu FK `est.BoqItem.NormId`, `est.Boq.ContractBoqId`. | `V077__estimate_unit_price_analysis.sql:24`, `V079__internal_estimate_bid_floor.sql:17`. | Xóa/thay định mức hoặc BOQ HĐ để lại tham chiếu mồ côi, báo cáo phân tích đơn giá lỗi join. (Cần xác minh có đường xóa `est.Norm` khi đang được tham chiếu – có `DELETE FROM est.Norm` trong LibraryRepository.) |

Không phát hiện lỗi rò rỉ chéo tenant trong các mẫu đã lấy (Acceptance, Construction, Payments, Inventory, BIM, Contracts, Admin); tuy nhiên chỉ kiểm mẫu, không kiểm đủ 93 repository.

---

## 8. TOP 10 KHOẢNG TRỐNG (ưu tiên)

1. **Không có Business Model Configuration**: tenant không chọn loại hình (CĐT/tổng thầu/thầu phụ/EPC/tư vấn/cung ứng…); không có gói cấu hình mặc định.
2. **Không bật/tắt module theo tenant/công ty**; menu cố định, chỉ ẩn theo quyền/người dùng.
3. **Không hợp nhất tập đoàn** và **không giao dịch nội bộ**; `ParentCompanyId` không được dùng.
4. **Trạng thái nghiệp vụ cố định bằng CHECK**; không thêm trạng thái/bước được (trừ Work Management).
5. **Không có custom fields, không có mẫu in chứng từ** cấu hình theo tenant.
6. **Danh mục (lookup) và định dạng số chứng từ không quản trị được qua UI/API.**
7. **Vai trò mẫu hướng nhà thầu**, thiếu vai trò CĐT/Ban QLDA/TVGS/TVTK/QA-QC/HSE/chỉ huy trưởng.
8. **VND + múi giờ VN cố định** → chưa sẵn sàng cho công ty con nước ngoài.
9. **Không có lớp cô lập tenant ở DB (RLS)**; cô lập dựa hoàn toàn vào kiểm cổng ở service.
10. **Idempotency cho chứng từ tài chính, chính sách lưu trữ audit/outbox, rollback V001–V025** chưa có.

# 05 – Bảo mật, phân quyền & phạm vi dữ liệu

## Nguyên tắc
- **Mọi** kiểm tra quyền thực hiện ở service phía server. Giao diện chỉ ẩn nút cho gọn – *“Không cho phép người dùng vượt quyền thông qua API dù giao diện đã ẩn chức năng.”* (có test gọi API trực tiếp).
- Quyền được đọc từ CSDL theo từng request (cache ngắn, vô hiệu hóa ngay khi đổi vai trò/phân quyền), **không** nằm trong token.
- Ngoài phạm vi → trả **404** (không lộ sự tồn tại của bản ghi).

## Xác thực
| Cơ chế | Chi tiết |
|---|---|
| Doanh nghiệp (tenant) khi đăng nhập | (V083) Lấy từ **đường link** – tên miền của yêu cầu tra trong `core.TenantHost`; người dùng không nhập mã doanh nghiệp. `tenantCode` client gửi chỉ được xác nhận, không được ghi đè (khác link → 400). Sau đăng nhập tenant luôn lấy từ token (claim `tid`), không từ client. Link chưa gán → 400, không đoán doanh nghiệp. `/api/auth/site` chỉ trả tên doanh nghiệp, giới hạn tần suất như refresh |
| Mật khẩu | PBKDF2-SHA256, 210.000 vòng, salt riêng; chính sách ≥ 10 ký tự, có hoa/thường/số/ký tự đặc biệt |
| Khóa tài khoản | 5 lần sai → khóa 15 phút; mọi lần đăng nhập ghi `core.LoginLog` |
| Access token | JWT HS256 15 phút, claim `uid, tid, tad, sst` (security stamp); key ≥ 32 byte, API từ chối khởi động nếu thiếu |
| Security stamp | Đổi mật khẩu / khóa / reset → stamp mới → mọi access token cũ bị từ chối (cache 15 giây, token mới luôn hợp lệ ngay) |
| Refresh token | Ngẫu nhiên, lưu **hash SHA-256**, xoay vòng mỗi lần dùng theo `FamilyId`; dùng lại token cũ → thu hồi cả họ |
| Web | Access token chỉ ở bộ nhớ; refresh token ở `sessionStorage`; làm mới đơn luồng (single-flight) |
| Giới hạn tần suất | Đăng nhập 60/phút/IP, refresh 300/phút/IP, toàn cục 600/phút/người dùng (cấu hình `RateLimit:*`) |
| Bắt buộc đổi mật khẩu | Người dùng mới / được reset phải đổi mật khẩu trước khi dùng hệ thống |

## Mô hình phân quyền
```
Quyền hiệu lực = ⋃ (Vai trò × Phạm vi dữ liệu) của các RoleAssignment còn hiệu lực
```
- **Quyền**: `module.feature.action` (ví dụ `prj.project.approve`) – danh mục trong `Conbase.Domain.Permissions`, tự đồng bộ vào `core.Permission` khi khởi động.
- **Vai trò**: tập quyền (tenant tự tạo; vai trò mẫu tạo khi lập doanh nghiệp – xem *Vai trò mẫu* dưới đây; nguồn: `RoleTemplates` trong `Bootstrapper.cs`).
- **Phạm vi** (gán kèm vai trò, có hiệu lực từ–đến):

| Phạm vi | Dữ liệu dự án nhìn thấy |
|---|---|
| TENANT | Mọi công ty trong doanh nghiệp |
| COMPANY | Dự án của công ty chỉ định |
| BRANCH | Dự án của chi nhánh |
| DEPARTMENT | Dự án được phân công (dữ liệu dự án không gắn phòng ban) |
| PROJECT | Đúng một dự án |
| ASSIGNED_PROJECTS | Dự án mà người dùng là thành viên (`prj.ProjectMember`) |
| OWN | Bản ghi do chính mình tạo |

Phạm vi được dịch thành điều kiện SQL tham số hóa (`ScopeSql.ProjectPredicate`) áp vào danh sách, chi tiết, xuất Excel, dashboard và tìm kiếm.

### Vai trò mẫu (cập nhật 18/12/2026 theo mô phỏng toàn luồng)
Vai trò mẫu (`IsSystem`) được tạo **một lần** khi lập doanh nghiệp mới; sau đó quản trị tenant tự sửa. Khi nâng cấp, bước đồng bộ quyền lúc khởi động
(`Bootstrapper.SyncPermissionsAsync`) **chỉ** cấp cho vai trò mẫu các quyền **mới đăng ký lần đầu** trong đợt nâng cấp đó – không bao giờ thêm quyền đã có sẵn,
không cấp lại quyền quản trị đã gỡ. Vì vậy thay đổi dưới đây **chỉ áp cho doanh nghiệp tạo mới**; doanh nghiệp đang chạy (kể cả production) giữ nguyên vai trò
(không migration nào sửa quyền vai trò).

| Vai trò mẫu | Quyền bổ sung (18/12/2026) | Lý do (nghiệp vụ) | Không cấp (giữ tối thiểu quyền) |
|---|---|---|---|
| ACCOUNTANT – Tài chính kế toán (gồm kế toán trưởng) | `ctr.contract.manage`, `core.period.manage` | Lập / gia hạn / giải tỏa bảo lãnh HĐ, lập quyết toán – thanh lý HĐ (các màn này kiểm `ctr.contract.manage`, chưa có quyền hẹp hơn); tạo và khóa kỳ kế toán | `core.period.reopen` (mở lại kỳ – quản trị), mọi quyền `.approve` |
| PROJECT_MANAGER – Giám đốc dự án | `prj.project.create`, `sub.package.manage`, `ctr.contract.manage` | Tạo dự án (kích hoạt vẫn qua `PROJECT_ACTIVATION`), lập gói thầu phụ, lập hợp đồng / phát sinh (duyệt qua `CONTRACT` / `VARIATION`) | `ctr.contract.approve`, `ctr.variation.approve`, `tnd.package.manage` (nên chưa tự *khởi tạo dự án từ gói thầu trúng* – cần cả `tnd.package.manage`) |
| SITE_ENGINEER – Kỹ sư / chỉ huy trưởng | `est.boq.view`, `ctr.contract.view` | Xem BOQ; chọn hợp đồng khi lập biên bản nghiệm thu | Ghi BOQ / HĐ |
| WAREHOUSE – Kho | `est.boq.view` | Xem BOQ (đối chiếu vật tư) | Ghi BOQ |
| PROCUREMENT, SALES | (đã có `ctr.contract.manage`; PROCUREMENT đã có `est.boq.view`) | – | – |
| VIEWER – Chỉ xem | **bỏ** `rpt.sensitive.view` và `sec.*` (`sec.monitor.view`) | Trường nhạy cảm của báo cáo (đơn giá, giá dự thầu) theo cùng nguyên tắc với `tnd.pricing.view` vốn đã loại; giám sát bảo mật là quản trị hệ thống | Mọi quyền không kết thúc `.view` |

**22/12/2026 (BAD-034, BAD-036):**
- `ACCOUNTANT` thêm `eqp.equipment.manage` (khấu hao, thanh lý, kiểm kê, điều chuyển tài sản). Khác các thay đổi trên, quyền này **được cấp cho doanh nghiệp đang chạy**
  bằng migration `V128__accountant_equipment_manage.sql` (chỉ vai trò ACCOUNTANT hệ thống; rollback `database/rollback/V128__accountant_equipment_manage.down.sql`).
- Quyền mới `wf.approval.self` – *Tự duyệt chứng từ của mình*: người trình / người lập được duyệt chứng từ của chính mình khi được gán quyền này qua vai trò, với
  phạm vi bao trùm chứng từ. Không vai trò mẫu nào có sẵn; quản trị viên tenant cũng phải gán qua vai trò (cờ quản trị không tính). Không có quyền → giữ nguyên tách
  người trình khỏi người duyệt.

Lưu ý: `est.boq.view` cho xem cả đơn giá / giá trị BOQ và dự toán (không có chế độ che giá) – kỹ sư/kho thấy giá trị BOQ trong 5D, không thấy ngân sách,
cam kết, chi phí thực tế.

**Hướng dẫn quản trị doanh nghiệp đang chạy tự gán** (*Quản trị → Vai trò*, cần `core.role.manage`; người gán phải đang có quyền đó – chống leo thang):
1. Mở vai trò *Tài chính kế toán* → tích `ctr.contract.manage` (nếu muốn kế toán quản lý bảo lãnh, quyết toán – thanh lý HĐ) và `core.period.manage` (nếu kế toán
   trưởng tự tạo/khóa kỳ). Có thể tạo vai trò riêng *Kế toán trưởng* thay vì sửa vai trò chung.
2. *Giám đốc dự án* → tích `prj.project.create`, `sub.package.manage`, `ctr.contract.manage` nếu GĐDA lập dự án, gói thầu phụ, hợp đồng.
3. *Kỹ sư công trường* → `est.boq.view`, `ctr.contract.view`; *Kho – Thiết bị* → `est.boq.view`.
4. *Chỉ xem* → cân nhắc **bỏ** `rpt.sensitive.view` và `sec.monitor.view`.
5. Lưu; thay đổi ghi `core.AuditLog` (UPDATE `core.Role`). Người dùng đăng nhập lại (hoặc làm mới phiên) để nhận quyền mới.

- **Quản trị tenant** (`IsTenantAdmin`) có toàn quyền trong tenant nhưng **vẫn không** được tự duyệt chứng từ mình trình.
- **Người dùng NCC/thầu phụ** (`UserType`) bắt buộc gắn `PartnerId`; dữ liệu cổng NCC lọc theo đối tác.
  - Vai trò/phạm vi nội bộ **không** áp cho người dùng cổng: họ chỉ gọi được `/api/portal/*` (và `/api/auth/*`); API nội bộ trả 403.
  - Giao diện tách nhánh: người dùng cổng luôn bị chuyển về `/portal`, người dùng nội bộ không vào được `/portal`.

## Quy tắc bảo mật thương mại (giai đoạn 2)
| Quy tắc | Cơ chế | Test |
|---|---|---|
| NCC không thấy giá đối thủ | Truy vấn cổng lọc `PartnerId` ở SQL; DTO cổng không có trường của NCC khác | `SupplierPortalAndSealedRfqTests`, E2E `commercial.e2e.cjs` |
| Giá niêm phong tới khi mở | Trước `OPENED`, API nội bộ trả giá `null`, so sánh trả 422; mở cần `pur.rfq.open` (tách khỏi `pur.rfq.manage`), ghi audit | như trên |
| Không tự duyệt | Chọn thầu (`QUOTE_AWARD`), giá dự thầu (`TENDER_PRICE`), xác minh mã quốc tế, xác minh giấy tờ: người tạo/đề xuất không thể duyệt | `CommercialTests` |
| Mã quốc tế không bịa | Phải chọn hệ phân loại + đúng cấu trúc; mã nội bộ không gắn hệ quốc tế (CHECK CSDL) | `MaterialTests`, `CommercialRuleTests` |
| Đăng ký công khai | Giới hạn tần suất `auth`, chặn trùng MST, không tạo tài khoản trước khi duyệt | `SupplierPortalAndSealedRfqTests` |

Quyền mới: `mat.material.view/manage`, `mat.code.verify`, `sup.vendor.view/manage/approve`, `pur.rfq.view/manage/open`, `crm.opportunity.view/manage`, `crm.activity.manage`, `tnd.package.view/manage`, `tnd.price.approve`, `est.boq.view/manage`, `est.estimate.manage/approve`.

## Quy tắc mua hàng, hợp đồng, sổ chi phí (giai đoạn 3)
| Quy tắc | Cơ chế | Test |
|---|---|---|
| Không tự duyệt PR/PO/HĐ/phát sinh | Workflow `PURCHASE_REQUEST`, `PURCHASE_ORDER`, `CONTRACT`, `VARIATION` loại trừ người trình | `PurchasingTests`, `ContractTests` |
| Giá PO = giá đã chọn thầu | PO từ kết quả chọn khóa đơn giá; khối lượng ≤ còn lại (`QTY_EXCEEDS_AWARD`); một kết quả chọn chỉ thành PO **hoặc** HĐ | `PurchasingTests`, `ContractTests` |
| Sổ chi phí không sửa/xóa | `fin.ProjectLedger` chỉ INSERT; hủy/chấm dứt ghi bút toán đảo; unique chống ghi trùng; chặn ghi vào kỳ đã khóa | `PurchasingTests`, `ContractTests` |
| Chỉ ghi sổ khi đã duyệt | Bút toán được ghi trong handler của workflow (bước duyệt cuối), không ghi khi trình | như trên + E2E `procurement.e2e.cjs` |
| Vượt quyền qua API | Chấm dứt HĐ cần `ctr.contract.approve`; ngoài phạm vi dự án → 404; người dùng cổng gọi API nội bộ → 403 | `ContractTests`, E2E |
| Tệp của NCC không lộ chéo | Truy vấn cổng lọc `PartnerId` + `UserType <> INTERNAL`; tài liệu `CONFIDENTIAL`; đính kèm giấy tờ chỉ được dùng tệp của chính mình | `PortalFileTests`, E2E |
| NCC chỉ thấy đơn của mình | `/api/portal/purchase-orders` lọc theo đối tác và trạng thái ≥ `SENT` | `PurchasingTests`, E2E |

Quyền mới: `pur.request.view/create/approve`, `pur.order.view/manage/approve`, `ctr.contract.view/manage/approve`, `ctr.variation.approve`, `sub.package.view/manage`, `fin.ledger.view`.

## Quy tắc kho & thi công (giai đoạn 4)
| Quy tắc | Cơ chế | Test |
|---|---|---|
| Tồn kho không sửa tay | Chỉ ghi sổ chứng từ mới đổi `inv.StockBalance`; `inv.StockLedger` chỉ INSERT; chứng từ đã ghi sổ không sửa/xóa; đối chiếu tồn ↔ sổ có API | `InventoryTests`, E2E `operations.e2e.cjs` |
| Không xuất âm, không ghi sổ khi kiểm kê | `INSUFFICIENT_STOCK` (khóa dòng số dư khi ghi sổ); `WAREHOUSE_COUNTING` | `InventoryTests` |
| Phạm vi kho công trình | Kho có `ProjectId` lọc theo `ScopeSql.ProjectPredicate`; ngoài phạm vi → 404; kho tổng dùng chung | `InventoryTests` |
| Bốn mắt cho tiến độ & nhật ký | Người báo cáo không xác nhận (`FOUR_EYES`); vai trò Kỹ sư công trường **không có** `ops.progress.verify`/`ops.diary.confirm` | `ConstructionTests`, E2E |
| Chi phí thiết bị bất biến | Không có API sửa; đảo bút toán bằng `fin.ProjectLedger` âm; chỉ ghi khi thiết bị được điều động tới dự án vào ngày chi | `EquipmentTests`, E2E |
| Vượt quyền qua API | Mọi hành động kiểm tra quyền + phạm vi dự án ở server dù giao diện đã ẩn nút | các test trên |

Quyền mới: `inv.warehouse.manage`, `inv.stock.view/post`, `inv.count.manage`; `ops.diary.manage/confirm`, `ops.progress.verify`, `ops.quality.manage`, `ops.safety.manage`, `ops.incident.report`, `prj.wbs.manage`; `eqp.equipment.view/manage`. Vai trò mẫu mới **WAREHOUSE** (“Kho – Thiết bị”). Quyền bổ sung cho vai trò mẫu có sẵn (PM, Kế toán, Kỹ sư công trường) được cấp một lần qua migration `V005__phase4_role_grants.sql`.

## Quy tắc tài chính & thanh toán (giai đoạn 5)
| Quy tắc | Cơ chế | Test |
|---|---|---|
| Không thanh toán trùng | Cập nhật công nợ có điều kiện (`Scheduled + Paid ≤ Amount`); unique: dòng kế hoạch theo công nợ, một lệnh sống mỗi dòng, biên bản ↔ hồ sơ, tạm ứng/giữ lại một lần mỗi HĐ, số tham chiếu ngân hàng theo tài khoản, hóa đơn (NCC, ký hiệu, số); khóa dòng (`UPDLOCK`) khi lập/xác nhận lệnh | `PaymentFlowTests` (gồm test song song), E2E `finance.e2e.cjs` |
| Chi tiền chỉ khi ngân hàng/người dùng xác nhận | Lập lệnh và *Đã gửi NH* không ghi tiền; chỉ `POST /payment-orders/{id}/confirm` với số tham chiếu mới ghi phiếu chi + giao dịch + SETTLED; hệ thống không bao giờ tự giả định thành công | `PaymentFlowTests`, E2E |
| Bốn mắt | Người lập lệnh không xác nhận lệnh của mình (403, nút ẩn trên UI); người lập kế hoạch không chỉnh số duyệt; workflow không cho tự duyệt | `PaymentFlowTests`, E2E |
| Không chi vượt tiền | Duyệt kế hoạch ≤ tiền khả dụng (`INSUFFICIENT_FUNDS`); lệnh chi giữ chỗ trên số dư khả dụng; giao dịch tay không làm âm khả dụng | `PaymentFlowTests` |
| Không xóa dữ liệu đã phát sinh | Không có API xóa chứng từ tài chính; hủy = trạng thái `CANCELLED`/bút toán đảo; giao dịch gắn chứng từ không hủy được; số dư đầu kỳ khóa khi đã có giao dịch | `PaymentFlowTests` |
| Kỳ kế toán | Bút toán vào kỳ đã khóa bị từ chối (nghiệm thu, chi phí nhân công, xác nhận chi) | `BudgetAndInvoiceTests` |
| Vượt quyền qua API | Kỹ sư công trường 403 với mọi API tiền; PM ngoài phạm vi 404; kế toán chỉ đọc kỳ kế toán/mã chi phí qua `/api/finance/*` (không qua API quản trị) | `FinancePermissionTests` |

Quyền mới: `acp.acceptance.view/manage/approve`, `acp.claim.view/manage/certify`; `fin.budget.view/manage/approve`, `fin.payable.view/manage`, `fin.receivable.view/manage`, `fin.report.view`, `fin.cost.import`; `pay.plan.view/manage/approve`, `pay.order.confirm`, `pay.bank.view/manage`. Vai trò mẫu Kế toán có `fin.*`/`pay.*` trừ `.approve`; Ban lãnh đạo có `.view`/`.approve`. Migration `V006__phase5_finance.sql`.

## Quy tắc phân tích & AI (giai đoạn 6)
| Quy tắc | Cơ chế | Test |
|---|---|---|
| Không có SQL tùy ý | Không API nào nhận SQL; nguồn/trường/toán tử/phép gộp phải có trong danh mục (`rpt.DataSource*`), định danh kiểm tra regex + `QUOTENAME`, giá trị luôn là tham số; truy vấn chạy với `EXECUTE AS USER conbase_report_reader` (chỉ `SELECT` trên `rpt.vw_*`) trong giao dịch chỉ đọc | `ReportSqlTests`, `AnalyticsTests`, E2E (chuỗi `; DROP …` → 400) |
| Không vượt phạm vi qua báo cáo | Luôn thêm điều kiện tenant + công ty + dự án trong phạm vi người **xem** (không phải người tạo); thiếu quyền nguồn → không chạy | `AnalyticsTests` |
| AI không tự thực thi | Mô hình chỉ có công cụ đọc + `propose_action`; đề xuất lưu `PROPOSED`, chỉ người có quyền đích xác nhận mới thực thi, qua service nghiệp vụ thường, tạo chứng từ **nháp** (CHECK CSDL bắt buộc `ConfirmedBy`) | `AiTests`, E2E |
| AI dùng đúng quyền người hỏi | Công cụ gọi service với ngữ cảnh người dùng hiện tại → phạm vi dự án/quyền nguồn áp dụng như trên UI | `AiTests` |
| Bí mật nhà cung cấp | API key mã hóa AES-GCM, chỉ trả gợi ý `••••1234`; lỗi nhà cung cấp → 503 không kèm nội dung phản hồi | `SecretProtectorTests`, `AiTests`, E2E |
| Chi phí có giới hạn | Ngân sách token/chi phí theo tháng kiểm tra trước mỗi lần gọi; không có ngân sách → không gọi | `AiTests` |

Quyền mới: `rpt.report.view/manage`, `rpt.dashboard.manage`, `rpt.datasource.manage`; `ai.assistant.use`, `ai.provider.manage`, `ai.action.confirm`. Migration `V007__phase6_analytics_ai.sql` cấp cho vai trò mẫu (Ban lãnh đạo có `ai.action.confirm`; Kế toán/PM/Cung ứng có quyền dựng báo cáo; Người xem chỉ xem báo cáo).

## Quy tắc quản trị nền tảng & tích hợp (giai đoạn 7)
| Quy tắc | Cơ chế | Test |
|---|---|---|
| Khóa sổ không bị lách | Khóa theo thứ tự; mở lại cần quyền riêng `core.period.reopen` + lý do (ghi nhật ký); các phân hệ tài chính kiểm tra `PERIOD_CLOSED` | `PlatformTests`, E2E |
| Không vượt quyền khi cấu hình quy trình | Vai trò/người duyệt/vai trò leo thang/phạm vi phải thuộc tenant; người trình không bao giờ tự duyệt (kể cả khi được ủy quyền) | `PlatformTests` |
| Ủy quyền có kiểm soát | Chỉ ủy quyền của chính mình; thay người khác hoặc xem toàn công ty cần `wf.delegation.manage`; hủy của người khác → 404; danh sách đồng nghiệp chỉ trả tên, không e-mail/điện thoại; người dùng cổng NCC bị từ chối | `PlatformTests`, E2E |
| Người nghỉ việc mất quyền truy cập | Đồng bộ HrOnline khóa tài khoản, đổi security stamp, thu hồi refresh token (lý do `HR_TERMINATED`); không bao giờ khóa người đang thao tác | `HrOnlineTests`, E2E |
| Bí mật tích hợp | Khóa HrOnline mã hóa AES-GCM, không trả về/không ghi nhật ký; chỉ `https://` (hoặc loopback); lỗi HrOnline không lộ nội dung phản hồi | `HrOnlineTests`, E2E |
| Việc nền không mượn danh tính | Đồng bộ theo lịch chạy với `SystemActor` (UserId 0 → mọi kiểm tra quyền đều từ chối, nhật ký ghi hệ thống) | `HrOnlineTests` |

Quyền mới: `core.period.reopen`, `core.integration.manage`, `wf.delegation.manage` (quản trị viên tenant có sẵn; cấp cho vai trò khác ở “Vai trò & quyền”).

## Quy tắc AI OS (giai đoạn 8)
| Quy tắc | Cơ chế | Test |
|---|---|---|
| Agent chỉ làm trong phạm vi được cấp | Mỗi agent một danh tính `SYSTEM` riêng (không đăng nhập được) + vai trò/phạm vi dữ liệu như người dùng; công cụ chạy dưới danh tính đó → mọi kiểm tra quyền/phạm vi hiện có áp dụng nguyên vẹn; danh sách công cụ cho phép theo phiên bản | `AiOsTests` |
| AI không chạy SQL | Không có công cụ SQL; công cụ là mã C# gọi nghiệp vụ có sẵn; tham số kiểm tra theo lược đồ JSON | `AiOsTests` |
| Không tự thực hiện nghiệp vụ rủi ro | Mức OBSERVE/RECOMMEND từ chối công cụ ghi; PROPOSE → đề xuất chờ người xác nhận; công cụ rủi ro HIGH luôn cần duyệt ở mọi mức; không có công cụ duyệt chứng từ, ký hợp đồng, chuyển tiền hay quyết định an toàn công trình | `AiOsTests`, E2E |
| Người xác nhận chịu trách nhiệm | Xác nhận đề xuất chạy công cụ với **quyền của người xác nhận** (thiếu quyền → 403), không phải quyền agent | `AiOsTests`, E2E |
| Không bịa dữ liệu | Policy grounding: id trong tham số công cụ ghi và trong kết quả phải xuất hiện trong dữ liệu sự kiện hoặc kết quả công cụ; vi phạm → từ chối + tính hallucination | `AiOsTests` |
| Không tự nâng quyền tự chủ | Đổi mức cần `ai.agent.manage` + lý do; EXECUTE chỉ khi phiên bản hiện tại đạt đánh giá (`AUTONOMY_GATE`); phiên bản mới tự hạ EXECUTE → PROPOSE | `AiOsTests`, vitest |
| Dừng khẩn cấp | `ai.killswitch.manage` (tenant) hoặc `AiOs__KillSwitch` (toàn hệ thống); kiểm tra trước mỗi lệnh gọi mô hình/công cụ | `AiOsTests`, E2E |
| Dữ liệu cá nhân | Kết quả công cụ che dữ liệu cá nhân/ngân hàng trừ khi danh tính agent có `ai.data.pii` | `ToolEngine` (mã) |
| Quyền tối thiểu cho agent | Vai trò gán cho agent không được chứa quyền quản trị `core.*` (trừ xem đối tác), `*.approve`, `pay.*` (trừ xem), ghi sổ kho, quản trị `ai.*` → 422 `AGENT_ROLE_TOO_BROAD` | `AiOsTests` |
| Chống prompt injection | Dữ liệu sự kiện/tài liệu đưa vào mô hình như **dữ liệu**, không phải chỉ dẫn; dù mô hình làm theo, công cụ ngoài danh sách vẫn bị policy từ chối | eval pilot |

Quyền mới: `ai.agent.view`, `ai.agent.manage`, `ai.run.control`, `ai.automation.manage`, `ai.knowledge.manage`, `ai.eval.run`, `ai.killswitch.manage`, `ai.data.pii` (chỉ cấp cho danh tính agent). Người không có `ai.agent.view` không thấy menu và nhận 403 từ API.

## Quy tắc Field + Cost Intelligence (S1)
| Quy tắc | Cơ chế | Test |
|---|---|---|
| Báo cáo hiện trường không mất, không trùng | Hàng chờ trên máy (IndexedDB) trước khi gửi; `clientRequestId` duy nhất theo tenant cho vấn đề và ảnh; cùng khóa khác nội dung → 409 `CLIENT_REQUEST_REUSED` | `IntelligenceTests`, vitest, E2E (mất mạng) |
| Ảnh là ảnh thật | Whitelist JPG/PNG/WebP + magic bytes; tệp PDF đổi đuôi `.jpg` → 400 | `IntelligenceTests` |
| Bốn mắt khi xác nhận xử lý | Người xác nhận/trả lại ≠ người xử lý (`FOUR_EYES`), khóa thêm bằng CHECK `CK_ops_FieldIssue_FourEyes`; cần `ops.issue.verify` (kỹ sư hiện trường không có) | `IntelligenceTests`, E2E |
| Không đóng vấn đề khi chưa có bằng chứng | HIGH/CRITICAL bắt buộc nguyên nhân; mọi vấn đề cần ảnh SAU trước khi `RESOLVED`; sau `RESOLVED` nội dung bị khóa | `IntelligenceTests`, E2E |
| Lợi nhuận là dữ liệu nhạy cảm | `fin.profit.view` (PM, giám đốc, kế toán…; kỹ sư hiện trường không có → 403 dù gọi thẳng API); quét/chụp/quyết định cần `fin.anomaly.manage`; dữ liệu dự án ngoài phạm vi → 404 | `IntelligenceTests`, E2E |
| Không tính chỉ số khi dữ liệu chưa đáng tin | EV/CPI/SPI chỉ khi đủ 4 điều kiện; trả lý do thay vì số | `CostRuleTests`, `IntelligenceTests` |
| Phát hiện không tự sửa dữ liệu | Bộ quy tắc chỉ ghi `fin.CostAnomaly` + bằng chứng; không có đường ghi vào ngân sách/HĐ/chứng từ; quyết định Đã xử lý/Bỏ qua bắt buộc ghi chú, có nhật ký, không bị quét lại ghi đè | `IntelligenceTests`, E2E |
| Job nền không mượn quyền người dùng | Quét định kỳ chỉ chạy dưới `SystemActor` (UserId 0) đúng tenant; gọi đường hệ thống từ ngữ cảnh người dùng → `ForbiddenException` | `IntelligenceTests` |
| Agent S1 chỉ đọc | Vai trò `AI_AGENT_ANALYST` (chỉ quyền xem), 4 công cụ chỉ đọc, cài ở DRAFT, mức OBSERVE/RECOMMEND | `IntelligenceTests` |
| Sự kiện lỗi không thất lạc | Thử lại giãn cách, `DEAD_LETTER` sau 5 lần; đưa lại hàng đợi cần `ai.automation.manage`, ghi nhật ký | `IntelligenceTests`, vitest |

## Quy tắc Contract & Claim Intelligence (S2)
| Quy tắc | Cơ chế | Test |
|---|---|---|
| AI không bịa điều khoản | Trích dẫn phải có nguyên văn trong văn bản đã đọc (`ClauseCheck.Verify`); không khớp → `REJECTED` + lý do; trang được sửa về trang thật; giá trị chỉ giữ khi có trong trích dẫn | `ContractIntelligenceTests`, `ClauseCheckTests`, E2E |
| Chỉ điều khoản người xác nhận mới thành dữ liệu | Nghĩa vụ/mốc/hạn thông báo/khiếu nại/agent chỉ dùng `USER_CONFIRMED` (`CLAUSE_NOT_CONFIRMED`); CHECK `CK_ctr_Clause_Confirmed` (có người + thời điểm), `CK_ctr_Clause_AiCites` (điều khoản AI phải có trích dẫn + trang) | `ContractIntelligenceTests` |
| Mâu thuẫn không bị che | `CLAUSES_DISAGREE` / `CONTRACT_DATA_MISMATCH` hiển thị; xác nhận điều khoản mâu thuẫn cần ghi chú; sửa giá trị khi xác nhận được ghi nhật ký (`corrected`) | `ContractIntelligenceTests`, E2E |
| Văn bản hợp đồng là dữ liệu | Lời nhắc hệ thống tách văn bản; câu lệnh trong hợp đồng bị bỏ qua; mô hình chỉ ghi bằng công cụ `record_clauses` có schema | E2E (phụ lục chứa câu lệnh) |
| Không tự gửi thông báo/khiếu nại | Không có API hay công cụ AI nào gửi; người có `ctr.event.manage` / `ctr.claim.submit` ghi nhận ngày + số công văn; ghi nhận trước khi duyệt → 422 `CLAIM_NOT_APPROVED`; CHECK `CK_ctr_Claim_Submitted` | `ContractIntelligenceTests`, E2E |
| Khiếu nại không tự đổi hợp đồng | Kết quả chấp nhận chỉ lưu trên `ctr.Claim`; giá trị/thời hạn hợp đồng chỉ đổi qua phát sinh/phụ lục có duyệt | `ContractIntelligenceTests`, E2E |
| Phân quyền S2 | `ctr.clause.analyze`, `ctr.clause.confirm`, `ctr.obligation.manage`, `ctr.event.manage`, `ctr.claim.manage`, `ctr.claim.submit` (PM có đủ; mua hàng/kinh doanh: đọc + xác nhận + nghĩa vụ; kỹ sư hiện trường, người xem: không) – API trả 403 dù giao diện đã ẩn; hợp đồng ngoài phạm vi dự án → 404; căn cứ từ dự án khác → 400 | `ContractIntelligenceTests`, E2E |
| Không lẫn dữ liệu giữa doanh nghiệp | Mọi truy vấn danh sách S2 lọc theo tenant của hợp đồng | `ContractIntelligenceTests` (chuyển dữ liệu sang tenant khác → 404, không còn trong danh sách) |
| Job nhắc việc không mượn quyền người | `RunRemindersAsync` chỉ dưới `SystemActor` (UserId 0) đúng tenant; gọi từ người dùng → `ForbiddenException`; mỗi hạn nhắc một lần | `ContractIntelligenceTests` |
| Agent hợp đồng tối thiểu | Vai trò `AI_AGENT_CONTRACT`, cài DRAFT, mức OBSERVE; `ctr.draft_claim` rủi ro cao → luôn qua đề xuất người xác nhận | `ContractIntelligenceTests` |

## Quy tắc Cashflow & Financing Intelligence (S3)
| Quy tắc | Cách thực thi | Kiểm thử |
|---|---|---|
| Phân quyền S3 | `fin.cashflow.view` (kế toán, giám đốc dự án, ban lãnh đạo, người xem), `fin.cashflow.manage` (kế toán: khoản dự kiến, kịch bản). Xem toàn công ty cần phạm vi tenant/công ty – người chỉ có phạm vi dự án → 403; dự án ngoài phạm vi → 404; ghi khi chỉ có quyền xem → 403 dù giao diện đã ẩn | `CashflowTests`, E2E |
| Không lẫn dữ liệu giữa doanh nghiệp/công ty | Mọi truy vấn lọc theo tenant + công ty đang chọn; công ty mới không thấy số của công ty khác | `CashflowTests` |
| Không tự điền số | Thiếu số dư đầu kỳ ⇒ funding gap `null`; DSO/DPO `null` kèm lý do khi dữ liệu chưa đủ | `CashflowTests`, `CashflowEngineTests` |
| Không ghi sổ, không chuyển tiền | Dự báo/kịch bản/job chỉ đọc; job chạy dưới `SystemActor`, gọi từ người dùng → 403; sự kiện chống trùng theo ngày | `CashflowTests` (số bản ghi sổ/lệnh chi không đổi) |
| Không xóa | Khoản dự kiến chỉ hủy có lý do; kịch bản chỉ lưu trữ/khôi phục; mọi thay đổi có nhật ký và RowVersion (409 khi cũ) | `CashflowTests` |
| Agent tài chính tối thiểu | Vai trò `AI_AGENT_FINANCE` chỉ đọc, cài DRAFT/OBSERVE; 3 công cụ đều là đọc | `CashflowTests` |

Quyền mới: `fin.cashflow.view`, `fin.cashflow.manage`.

Phiếu thu (V039) không thêm quyền: xem cần `fin.receivable.view`, lập / hủy cần `fin.receivable.manage` (nhóm thao tác tài chính bắt buộc MFA). Phạm vi: phiếu chỉ hiện khi người dùng thấy **mọi** dự án của các dòng phân bổ (ngoài phạm vi → 404); lập / hủy cần quyền thao tác trên mọi dự án đó. Quy tắc máy chủ: ngày thu không ở tương lai, số tham chiếu bắt buộc và không trùng trên một tài khoản (409 `DUPLICATE_BANK_REFERENCE`, kể cả của phiếu đã hủy); 1–100 dòng, không trùng công nợ, tiền nguyên đồng; công nợ phải cùng khách hàng (`RECEIVABLE_OTHER_PARTNER`), còn mở (`RECEIVABLE_CLOSED`), không thu vượt số còn lại (`RECEIPT_EXCEEDS_OPEN`) – kiểm tra dưới khóa dòng theo thứ tự Id nên hai phiếu đồng thời không thu trùng; tài khoản đang hoạt động, kỳ kế toán mở. Hủy bắt buộc lý do, kỳ của ngày thu phải mở, số dư tài khoản đủ (`INSUFFICIENT_BALANCE`), tạm ứng đã được hồ sơ thanh toán thu hồi thì không hủy (`ADVANCE_ALREADY_RECOVERED`). Giao dịch ngân hàng của phiếu không hủy riêng (`TXN_LINKED`). Ghi nhật ký `pay.ReceiptVoucher` (CREATE / CANCEL) và từng công nợ (RECEIPT / RECEIPT_CANCEL).

Phiếu thu đợt 2 (V040) không thêm quyền (cùng `fin.receivable.view` / `fin.receivable.manage`, MFA). Quy tắc máy chủ: tiền về (`amount`) nguyên đồng, ≥ tổng các dòng; không có dòng thì được để trống khách hàng (tiền chưa xác định), có dòng thì bắt buộc khách hàng; số tham chiếu bắt buộc với tài khoản ngân hàng, tùy chọn với quỹ tiền mặt (dùng số phiếu). **Phân bổ sau**: phiếu phải `POSTED`; khách hàng lấy từ phiếu, phiếu chưa có thì lấy từ yêu cầu (khác khách hàng của phiếu → 400); tổng không vượt số chưa phân bổ (422 `ALLOCATION_EXCEEDS_UNALLOCATED`); cùng các kiểm tra công nợ như khi lập, dưới khóa dòng; ghi sổ theo ngày hôm nay, kỳ phải mở. **Hoàn trả**: tiền nguyên đồng, ngày không ở tương lai và không trước ngày thu, không vượt số chưa phân bổ (422 `REFUND_EXCEEDS_UNALLOCATED`), số dư đủ (`INSUFFICIENT_BALANCE`), tham chiếu không trùng (409 `DUPLICATE_BANK_REFERENCE`). Giao dịch hoàn trả không hủy riêng (`TXN_LINKED`). Hủy phiếu: hủy cả giao dịch hoàn trả, kiểm tra số dư theo tiền về trừ phần đã hoàn trả. Loại tài khoản (`BANK` / `CASH`) không đổi khi đã có giao dịch (`BANK_ACCOUNT_IN_USE`). Nhật ký: `pay.ReceiptVoucher` ALLOCATE / REFUND.

Đối chiếu sao kê (V041) không thêm quyền: xem cần `pay.bank.view`, nhập / ghép / bỏ qua / xóa cần `pay.bank.manage`; lập phiếu thu từ dòng sao kê cần thêm `fin.receivable.manage` (kiểm tra như mọi phiếu thu); gợi ý công nợ chỉ trả khi người dùng có `fin.receivable.view` và trong phạm vi dự án của họ. Tệp: chỉ `.xlsx` / `.csv`, ≤ 10 MB, ≤ 5.000 dòng, đọc bằng bộ đọc dùng chung (không chạy macro, không tính công thức, kiểm tra zip bomb); tệp không lưu lại. Số tiền không đọc được thì báo lỗi dòng, không đoán; còn dòng lỗi thì không nhập. Không nhập giao dịch ở ngày tương lai; giao dịch trùng sao kê trước (cùng số tham chiếu, hoặc cùng ngày / chiều / số tiền / nội dung) bị bỏ qua – nhập lại cùng tệp không có dòng mới (422 `STATEMENT_NO_NEW_LINES`). Ghép tay: giao dịch phải cùng tài khoản, chưa hủy, chưa ghép dòng khác (400), cùng chiều và số tiền (422 `STATEMENT_MISMATCH`). Lập phiếu thu / ghi giao dịch từ dòng: khóa dòng, tài khoản – ngày – chiều – số tiền phải đúng của dòng (400), dòng phải chưa xử lý (422 `STATEMENT_LINE_RESOLVED`); ghép trong cùng giao dịch cơ sở dữ liệu. Hủy giao dịch (kể cả do hủy phiếu thu) trả dòng về chưa ghép. Chỉ xóa sao kê không còn dòng đã ghép (422 `STATEMENT_HAS_MATCHES`). Nhật ký: `pay.BankStatement` IMPORT / AUTO_MATCH / DELETE, `pay.BankStatementLine` MATCH / UNMATCH / IGNORE / RESTORE.

Sổ quỹ / sổ tiền gửi và đối chiếu số dư sao kê (V043) không thêm quyền: xem sổ cần `pay.bank.view`, chỉ tài khoản của công ty đang chọn (tài khoản công ty khác → 404); kỳ bắt buộc, từ ngày ≤ đến ngày, tối đa 366 ngày và 5.000 giao dịch (400). Tệp CSV tạo ở trình duyệt từ dữ liệu người dùng đã được xem; ô bắt đầu bằng `=`, `+`, `-`, `@` được thêm dấu `'` để bảng tính không chạy như công thức. Số dư đọc từ tệp sao kê không làm thay đổi số dư sổ sách.

Chứng từ hồ sơ thanh toán và đối chiếu hợp đồng (V045) không thêm quyền. Danh mục chứng từ: xem theo hồ sơ (`acp.claim.view`); thêm / sửa / bỏ / đánh dấu đã nhận cần `acp.claim.manage` **và phạm vi dự án** của hồ sơ, kiểm tra ở máy chủ. Tài liệu gắn vào chứng từ được kiểm tra qua dịch vụ tài liệu (quyền `doc.view`, phạm vi dự án, mức mật `RESTRICTED`) – không gắn được tài liệu người dùng không được xem (403 / 404). Thêm / bỏ / đổi bắt buộc chỉ khi hồ sơ *Nháp*; đánh dấu đã nhận được tới khi hồ sơ được xác nhận; hồ sơ đã hủy / bị từ chối thì khóa (422 `INVALID_STATUS`). Biên bản nghiệm thu không bỏ được (422 `CHECKLIST_LOCKED`). Trình duyệt bị từ chối khi còn chứng từ bắt buộc chưa có (422 `CLAIM_DOCS_MISSING`). Đối chiếu hợp đồng cần `acp.claim.view` + phạm vi dự án + quyền công nợ theo chiều hợp đồng (`fin.receivable.view` cho hợp đồng doanh thu, `fin.payable.view` cho hợp đồng chi phí). Mọi thay đổi danh mục ghi nhật ký kiểm toán (CHECKLIST_INIT / ADD / UPDATE / REMOVE).

Biên bản thanh lý và lịch sử kết quả đấu thầu (V046) không thêm quyền. Xem biên bản thanh lý: `ctr.contract.view` + phạm vi dự án của hợp đồng; sửa địa điểm / người đại diện / nội dung thỏa thuận: `ctr.contract.manage` + phạm vi dự án, kiểm tra ở máy chủ. Nội dung thỏa thuận chỉ sửa khi quyết toán còn *Nháp* (422 `INVALID_STATUS`); số liệu biên bản không sửa được (lấy từ quyết toán đã lập / duyệt). Mọi lần lưu ghi nhật ký kiểm toán (`UPDATE` trên `ctr.Liquidation`). Lịch sử kết quả và diễn biến gói thầu: `tnd.view`, chỉ gói của công ty đang chọn; lịch sử do máy chủ ghi, không có API sửa / xóa.

Hóa đơn bán ra V048 (dòng hàng, điều chỉnh / thay thế, bảng kê thuế GTGT đầu ra) không thêm quyền. Lập / sửa / ghi sổ / hủy hóa đơn điều chỉnh, thay thế: `fin.receivable.manage` + phạm vi dự án của hóa đơn gốc, kiểm tra ở máy chủ; khách hàng, dự án, hợp đồng, hồ sơ của hóa đơn điều chỉnh / thay thế luôn lấy từ hóa đơn gốc (máy chủ bỏ qua giá trị trình duyệt gửi). Tiền thuế của dòng 5 / 8 / 10 % do máy chủ tính. Bảng kê thuế GTGT đầu ra (kể cả trang in): `fin.receivable.view`, chỉ hóa đơn của công ty đang chọn trong phạm vi dự án của người dùng; tối đa 1 năm mỗi lần xem. Thay thế ghi nhật ký `REPLACE` trên hóa đơn gốc.

Bảo lãnh dự thầu, sao kê, kết nối ngân hàng V049 không thêm quyền. Ghi bảo lãnh dự thầu trên gói thầu: `tnd.package.manage` (gói thầu của công ty đang chọn; gói đã có kết quả / đã hủy → 422). Sổ bảo lãnh: người chỉ có `tnd.package.view` thấy bảo lãnh dự thầu, người có `ctr.contract.view` thấy bảo lãnh hợp đồng trong phạm vi dự án; thao tác trên bảo lãnh dự thầu cần `tnd.package.manage`, trên bảo lãnh hợp đồng cần `ctr.contract.manage` + phạm vi. Kết nối API ngân hàng: xem / lấy sao kê `pay.bank.view` / `pay.bank.manage`; **cấu hình** cần cả `pay.bank.manage` và `core.integration.manage`. Khóa bí mật chỉ ghi (mã hóa AES-GCM, không trả về, không ghi nhật ký / log); đổi máy chủ (scheme + host + port) hoặc chuẩn kết nối thì bắt buộc nhập lại khóa – khóa cũ không bao giờ gửi tới máy chủ mới. Địa chỉ API đi qua chính sách gọi ra ngoài (`https`, chặn địa chỉ nội bộ / loopback / link-local, giới hạn kích thước phản hồi, thời gian chờ 60 giây). Lần lấy theo lịch chạy dưới danh tính hệ thống, từng công ty; không ai gọi được `RunScheduledAsync` từ API. Tệp sao kê: XML bị cấm DTD; MT940 phải đúng số tài khoản và loại tiền của tài khoản đã chọn.

Phân bổ theo tỷ lệ, kiểm kê quỹ ngoại tệ, lịch kiểm kê V050 không thêm quyền. Tính đề xuất phân bổ (`allocation-proposal`) và ghi phân bổ: `pay.bank.manage`; căn cứ chi phí / doanh thu / giá trị hợp đồng chỉ lấy dự án trong phạm vi dự án của người dùng thuộc công ty đang chọn (dự án ngoài phạm vi không hiện, không lộ số liệu); tỷ lệ và số tiền do máy chủ tính lại. Biên bản kiểm kê ngoại tệ: loại tiền lấy theo quỹ ở máy chủ (không tin trình duyệt), tỷ giá kiểm tra ở máy chủ. Lịch kiểm kê: xem `pay.bank.view`; đặt / sửa và tra cứu người phụ trách `pay.bank.manage`; người phụ trách phải là người dùng nội bộ đang hoạt động thuộc công ty (dùng lại tra cứu của ủy quyền phê duyệt). Tác vụ nhắc kiểm kê chạy dưới danh tính hệ thống, từng công ty; API không gọi được.

Sổ cái kế toán V053 thêm 3 quyền (đồng bộ vào danh mục quyền khi khởi động; quản trị viên tenant gán cho vai trò kế toán trưởng / kế toán – không tự gán cho vai trò nào khác): `fin.gl.view` – xem nhật ký chung, bút toán, sổ cái, cân đối phát sinh, đối chiếu, lịch sử định khoản; `fin.gl.manage` – lập bút toán thủ công / số dư đầu kỳ (kèm gợi ý), hủy bút toán thủ công, *Định khoản ngay*; `fin.gl.setup` – hệ thống tài khoản, vai trò định khoản, xem trước / bật / tắt. `fin.gl.setup` thuộc nhóm **cấu hình nhạy cảm** (`MfaGroups.Sensitive`) – bắt buộc MFA khi tenant bật quy tắc đó. Tất cả kiểm tra ở máy chủ, chỉ dữ liệu của công ty đang chọn (phạm vi công ty: `scope.All` hoặc công ty được giao – không áp phạm vi dự án vì sổ cái là sổ của pháp nhân; người chỉ có phạm vi dự án không xem được sổ cái). Bật sổ cái bắt buộc đã xem trước (`confirm: true`) và chạy trong một giao dịch; định khoản lại lịch sử **không bao giờ tự chạy khi migrate**. Bộ định khoản theo lịch chạy dưới danh tính hệ thống từng công ty đã bật; API không gọi được. Không có API sửa / xóa bút toán. Bút toán tự động chỉ thay đổi theo chứng từ gốc (hủy chứng từ → bút toán đảo tự động; hủy tay → 422 `ENTRY_AUTO`); bút toán thủ công hủy bằng bút toán đảo (bắt buộc lý do). Bút toán thủ công phải cân Nợ = Có, 2–200 dòng, tài khoản chi tiết đang dùng, đối tượng / dự án / tài khoản tiền thuộc tenant / công ty, kỳ kế toán chưa khóa – kiểm tra ở máy chủ. Nhật ký kiểm toán: `gl.Setting` ENABLE / DISABLE, `gl.Account` SEED_CHART / CREATE / UPDATE, `gl.AccountRole` SET_ROLES, `gl.PostingRun` POST_RUN, `gl.JournalEntry` CREATE / REVERSE.

V057 **không thêm quyền**: trang tỷ giá và số dư ngoại tệ cần `fin.gl.view`; nhập / xóa tỷ giá cần `fin.gl.manage` (phạm vi toàn công ty, công ty lấy từ phiên đăng nhập). Máy chủ kiểm tra: loại tiền có trong danh mục và không phải đồng tiền hạch toán, ngày không ở tương lai, tỷ giá > 0, ≤ 9.999.999, tối đa 6 chữ số thập phân; ghi trong giao dịch (MERGE có khóa); nhật ký kiểm toán `gl.ExchangeRate` RATE_SET (tỷ giá trước / sau) và RATE_DELETE. Dòng bút toán thủ công có nguyên tệ: số dương, tối đa 4 chữ số thập phân, loại tiền khác VND – kiểm tra ở máy chủ.

V056 **không thêm quyền**: xem phân loại dài hạn của B01 cần `fin.gl.view`, lưu cần `fin.gl.manage` (phạm vi toàn công ty); máy chủ chỉ nhận các chỉ tiêu được phép, số đồng nguyên không vượt số dư chỉ tiêu ngắn hạn; lưu trong giao dịch có khóa theo công ty; nhật ký kiểm toán `gl.StatementReclass` RECLASS (số trước / sau). Giải trình 01/KHBS và phụ lục giảm thuế chỉ đọc, cùng quyền xem tờ khai.

Tờ khai thuế V055 **không thêm quyền**: xem danh sách / chi tiết / in cần `fin.gl.view`; lập, lưu số nhập tay, chốt, hủy, lập bổ sung cần `fin.gl.manage` – cùng phạm vi **toàn công ty** như sổ cái (thiếu phạm vi → 403). Mọi số liệu tính lại trên máy chủ từ dữ liệu của công ty theo danh tính đăng nhập; máy chủ chỉ nhận các chỉ tiêu được phép nhập tay của từng mẫu (chỉ tiêu khác → 400), số đồng nguyên 0 – 999.999.999.999.999, thuế suất 0 – 50%. Lập / sửa / chốt / hủy chạy trong giao dịch có khóa theo công ty; sửa dùng `RowVersion` (409 khi người khác vừa sửa). Tờ khai đã chốt không sửa được; hủy bắt buộc lý do và chỉ khi không có tờ khai bổ sung sau nó; không xóa. Hệ thống **không nộp tờ khai, không ký số, không gửi dữ liệu ra ngoài**. Nhật ký kiểm toán: `gl.TaxReturn` CREATE / FINALIZE / CANCEL.

Kết chuyển cuối kỳ và báo cáo tài chính V054 **không thêm quyền**: xem lịch sử kết chuyển và báo cáo B01 / B02 / B03 cần `fin.gl.view`; xem trước, ghi và hủy kết chuyển cần `fin.gl.manage` – cùng phạm vi toàn công ty như sổ cái. Ghi kết chuyển bắt buộc `confirm: true` sau khi xem trước, chạy trong một giao dịch có khóa theo công ty và tính lại toàn bộ trên máy chủ (không tin số liệu gửi lên ngoài giá vốn từng dự án và số thuế TNDN do kế toán nhập – giá vốn không được vượt chi phí dở dang của dự án; thuế là số đồng nguyên ≥ 0). Kết chuyển theo thứ tự thời gian: không kết chuyển ngày sớm hơn lần đã ghi, chỉ hủy lần mới nhất (bắt buộc lý do), kỳ kế toán đã khóa thì không ghi / hủy. Bút toán kết chuyển không đảo lẻ từng bút toán (422 `ENTRY_CLOSING`). Nhật ký kiểm toán: `gl.Closing` CLOSE / CANCEL.

Kết nối SePay V052 không thêm quyền. Cấu hình kết nối, **tạo / thay / thu hồi khóa webhook**: `pay.bank.manage` + `core.integration.manage`; lấy bù ngay: `pay.bank.manage`; xem lịch sử webhook: `pay.bank.view` – kiểm tra ở máy chủ, đúng công ty của kết nối. **Endpoint nhận webhook `POST /api/integrations/sepay/webhook` không cần phiên đăng nhập**: người gửi được xác thực bằng khóa webhook (`Authorization: Apikey <khóa>`), khóa 256 bit ngẫu nhiên, chỉ lưu SHA-256 (băm nhanh không muối là đủ vì khóa ngẫu nhiên đủ dài – không đoán ngược được; cần tra trực tiếp). **Tenant, công ty và tài khoản lấy từ kết nối mà khóa thuộc về, không bao giờ từ nội dung webhook**; nội dung phải đúng số tài khoản (hoặc tài khoản ảo) của kết nối, VND, ngày không ở tương lai / trước ngày mở tài khoản – sai thì từ chối và ghi lịch sử. Webhook chạy dưới danh tính hệ thống của công ty (không mượn quyền người dùng), chỉ thêm dòng sao kê và tự ghép – **không tạo chứng từ, không đổi số dư**. Giới hạn 300 yêu cầu/phút mỗi địa chỉ (`RateLimit:WebhookPerMinute`), thân tối đa 64 KB; tùy chọn chỉ nhận từ IP của SePay (`Integrations:SePay:WebhookAllowedIps`, mặc định tắt). Khóa và nội dung webhook không ghi vào nhật ký; nhật ký kiểm toán chỉ ghi 4 ký tự cuối (`WEBHOOK_KEY`, `WEBHOOK_KEY_REVOKE`, `WEBHOOK`). API Token của SePay lưu mã hóa như khóa bí mật V049 (không bao giờ trả về). **V082 – HMAC-SHA256**: endpoint `POST /api/integrations/sepay/webhook/{hookId}` (không phiên đăng nhập); mã URL 128 bit chỉ để tìm kết nối (lưu SHA-256), thông tin xác thực là chữ ký `X-SePay-Signature` trên byte gốc của thân + `X-SePay-Timestamp` (±300 giây, chống phát lại), so sánh thời gian hằng; Secret Key 256 bit do Conbase sinh, hiện một lần, lưu **mã hóa** (AES-GCM của bộ bảo vệ bí mật – bắt buộc vì HMAC cần khóa gốc; đây là khóa tích hợp, không phải mật khẩu người dùng), không ghi log / kiểm toán (chỉ 4 ký tự cuối). Mỗi kết nối chỉ chấp nhận đúng kiểu xác thực đã tạo.

Khấu hao, thanh lý gắn phiếu, xử lý chênh lệch kiểm kê V051 không thêm quyền. Xem các lần trích và lịch sử khấu hao của tài sản: `eqp.equipment.view`; danh sách kỳ để chọn, xem trước, trích, hủy: `eqp.equipment.manage`, kiểm tra ở máy chủ; phân bổ vào dự án còn kiểm tra phạm vi dự án của từng dự án nhận chi phí (thiếu → 403, không ghi gì). Kỳ đã khóa sổ, kỳ chưa kết thúc, trích không theo thứ tự đều bị từ chối ở máy chủ; số tiền và phần chia do máy chủ tính. Phiếu thu / chi gắn thanh lý: `pay.bank.manage`; máy chủ khóa dòng biên bản, kiểm tra cùng công ty, đúng chiều + nội dung, ngày không trước ngày thanh lý, tổng không vượt số còn phải thu / chi (không tin trình duyệt). Xử lý chênh lệch kiểm kê: `eqp.equipment.manage` (+ phạm vi dự án với biên bản theo dự án); cách xử lý hợp lệ do máy chủ quyết theo kết quả kiểm kê; mọi thao tác ghi nhật ký kiểm toán (`DEPRECIATE`, `CANCEL`, `RESOLVE_LINE`).

Tài sản (V047) không thêm quyền. Xem tài sản, lịch sử chuyển kho, biên bản thanh lý (kể cả trang in) và biên bản kiểm kê: `eqp.equipment.view`; nhập / chuyển kho, gắn hợp đồng, thanh lý, lập / ghi kết quả / hoàn thành / hủy kiểm kê: `eqp.equipment.manage`, kiểm tra ở máy chủ. Gắn hợp đồng còn cần `ctr.contract.view` + phạm vi dự án của hợp đồng; chọn kho công trường hoặc kiểm kê theo dự án cần phạm vi dự án đó. Kho, hợp đồng, bên mua đều kiểm tra thuộc tenant / công ty đang chọn (không tin mã do trình duyệt gửi). Thanh lý và kiểm kê ghi nhật ký kiểm toán; kiểm kê không tự sửa tài sản, thanh lý không tự hạch toán.

Phân bổ phiếu chi khác cho dự án và kiểm kê quỹ (V044) không thêm quyền: xem cần `pay.bank.view`, lập / sửa phân bổ / hủy cần `pay.bank.manage`, kiểm tra ở máy chủ. Phân bổ còn kiểm tra **phạm vi dự án** cho từng dự án (`EnsureProjectAccessAsync` với `pay.bank.manage` – người không được giao dự án nhận 403), dự án phải thuộc công ty đang chọn và chưa đóng, mã chi phí phải dùng được; chỉ phiếu đã ghi sổ, tiền ra, loại cho phép (422 `NOT_ALLOCATABLE` / `INVALID_STATUS`). Biên bản kiểm kê chỉ cho quỹ tiền mặt của công ty (422 `NOT_CASH_FUND`); số dư sổ do máy chủ tính, không nhận từ trình duyệt; biên bản không làm thay đổi số dư. Phiếu xử lý chênh lệch được máy chủ kiểm tra đúng quỹ, đúng chiều (thừa → thu khác, thiếu → chi khác), đúng số tiền, một biên bản một phiếu (422 `CASH_COUNT_SETTLED`); biên bản đã xử lý không hủy được cho tới khi hủy phiếu. Mọi thao tác ghi nhật ký kiểm toán (CREATE / ALLOCATE / CANCEL).

Phiếu thu / chi khác (V042) không thêm quyền: xem cần `pay.bank.view`, lập / hủy cần `pay.bank.manage` (như ghi giao dịch thủ công trước đây). Phiếu không gắn dự án nên không áp phạm vi dự án; chỉ thấy phiếu của công ty đang chọn. Quy tắc: nội dung phải thuộc danh mục của chiều tiền; số tiền > 0, nguyên đồng; ngày không ở tương lai, không trước ngày mở số dư, không thuộc kỳ đã khóa (`PERIOD_CLOSED`); tài khoản đang dùng (`BANK_ACCOUNT_CLOSED`); chi không vượt số dư (`INSUFFICIENT_BALANCE`); chuyển nội bộ giữa hai tài khoản khác nhau; khác loại tiền (V058, mua / bán ngoại tệ) thì bắt buộc *số tiền nhận* `targetAmount` > 0 (nguyên đồng nếu VND, tối đa 2 số lẻ nếu ngoại tệ), cùng loại tiền thì không được nhập; lập từ dòng sao kê của tài khoản nhận thì so với số tiền nhận; số tham chiếu chưa ghi trên tài khoản nào của phiếu (409 `DUPLICATE_BANK_REFERENCE`). Lập từ dòng sao kê: dòng của tài khoản chi (cùng chiều) hoặc, với chuyển nội bộ, dòng tiền vào của tài khoản nhận; ngày, số tiền phải đúng dòng (400), dòng chưa xử lý (422 `STATEMENT_LINE_RESOLVED`). Hủy: bắt buộc lý do, không trong kỳ đã khóa, không làm số dư tài khoản nào âm; các tài khoản khóa theo thứ tự Id để không deadlock. Nhật ký: `pay.CashVoucher` CREATE / CANCEL.

Hóa đơn bán ra (V038) không thêm quyền: xem cần `fin.receivable.view`, lập / sửa / ghi sổ / hủy cần `fin.receivable.manage` (thuộc nhóm thao tác tài chính bắt buộc MFA), đều trong phạm vi dự án (ngoài phạm vi → 404). Quy tắc: số hóa đơn (ký hiệu + số) không trùng kể cả hóa đơn đã hủy (409 `DUPLICATE_INVOICE`); tiền nguyên đồng, VAT ≤ tiền hàng, ngày hóa đơn không ở tương lai; hóa đơn theo hợp đồng chỉ cho hợp đồng doanh thu cùng dự án và chủ đầu tư, hồ sơ thanh toán đã nộp / đã xác nhận; tổng tiền hàng đã ghi sổ không vượt giá trị khối lượng của hồ sơ (`INVOICE_EXCEEDS_CLAIM`) và giá trị hợp đồng (`INVOICE_EXCEEDS_CONTRACT`) – kiểm tra lại khi ghi sổ dưới khóa dòng; kỳ kế toán phải mở; hủy bắt buộc lý do, hóa đơn bán khác đã thu tiền không hủy được (`RECEIVABLE_IN_USE`); công nợ sinh từ hóa đơn không hủy trực tiếp (`RECEIVABLE_FROM_INVOICE`).

Sổ chứng thư bảo lãnh (V037) không thêm quyền: xem cần `ctr.contract.view`, giải tỏa / gia hạn / yêu cầu thanh toán / đánh dấu hết hạn cần `ctr.contract.manage`, đều trong phạm vi dự án (ngoài phạm vi → 404). Nhắc hạn chỉ chạy dưới danh tính hệ thống (người dùng gọi → 403).

Quyền mới (V036): `fin.expense.view`, `fin.expense.create` – phiếu yêu cầu thanh toán chi phí. Cấp tự động khi khởi động cho vai trò mẫu Kế toán (`fin.*`), Giám đốc dự án và Kỹ sư công trường (xem + lập); Ban lãnh đạo và Người xem có `.view`; `AI_AGENT_FINANCE` không có. Kiểm tra ở máy chủ: dự án ngoài phạm vi → 404; lập chi phí chung của công ty cần phạm vi tenant/công ty (không thì 403); sửa / trình nháp chỉ người lập, quản trị tenant hoặc người có `fin.payable.manage`; hủy phiếu đã duyệt cần `fin.payable.manage` và công nợ chưa lên kế hoạch / chưa chi (`PAYABLE_IN_USE`). Phê duyệt qua quy trình `EXPENSE_REQUEST` (mặc định một bước Ban lãnh đạo, tạo tự động cho mỗi tenant).

Quyền mới: `ops.issue.report`, `ops.issue.manage`, `ops.issue.verify`, `fin.profit.view`, `fin.anomaly.manage`.

## Quy tắc Project Digital Twin (S5)
| Quy tắc | Cách thực thi | Kiểm thử |
|---|---|---|
| Phân quyền S5 | `bim.model.view` (xem mô hình, 4D), `bim.model.manage` (tạo mô hình, tải/xử lý lại phiên bản), `bim.mapping.manage` (liên kết, gán lại, gỡ). PM: toàn bộ; QS: xem + liên kết; kỹ sư hiện trường: chỉ xem. Phụ thuộc WBS cần `prj.wbs.manage`; 5D hiện từng cột theo quyền xem BOQ / ngân sách / sổ chi phí; đối chiếu khối lượng cần xem BOQ | `BimTests` (kỹ sư 403 khi tải/liên kết/gỡ/phụ thuộc; 5D chỉ cột BOQ), E2E |
| Phạm vi dự án | Mọi thao tác qua `BimAccess`: quyền + `EnsureProjectAccess` của dự án chứa mô hình; danh sách mô hình lọc theo phạm vi; PM dự án khác → 404 | `BimTests` |
| Không lẫn dữ liệu giữa doanh nghiệp/công ty | Mọi bảng `bim.*` có TenantId + CompanyId, mọi truy vấn lọc theo cả hai; tenant khác → 404 | `BimTests` (tenant chéo) |
| Liên kết chỉ tới đối tượng được xem | Mỗi loại đích cần quyền xem riêng (PO cần `pur.order.view`…); đích phải cùng dự án (`BIM_TARGET_OTHER_PROJECT`); khi đọc, đích người dùng không được xem bị **che** (`hidden`, không trả mã/tên); tài liệu mật hiện “(tài liệu bảo mật)” | `BimTests` (người chỉ xem mô hình thấy liên kết BOQ bị che; QS 403 với PO) |
| Không xử lý IFC lớn trong HTTP | Yêu cầu tải chỉ ghi luồng tệp + tạo job; đọc/ghi CSDL ở job nền (`BimProcessingWorker`) | `BimTests` (30 000 cấu kiện), `IfcReaderTests` (mô hình sinh theo luồng) |
| Tệp lỗi không để lại rác | Kiểm tra đuôi + đầu tệp khi tải (400); lỗi đọc → `FAILED`, xóa dữ liệu dở theo lô; Revit gốc bị từ chối | `BimTests` (tệp cắt ngang, PDF đổi đuôi, `.rvt`), `IfcReaderTests` |
| Tệp không có cấu kiện không thay phiên bản hiện hành | Đọc được nhưng 0 cấu kiện → phiên bản `FAILED` với lý do (`BIM_NO_ELEMENTS`), không ghi dữ liệu, không làm phiên bản hiện hành; liên kết ERP giữ `ACTIVE` (không bị `ORPHANED`) | `BimTests.An_ifc_file_without_elements_…` |
| Khóa ERP không phải GlobalId | Bảng ERP giữ `Id` riêng; `bim.ElementMapping` lưu (ModelId, GlobalId, TargetType, TargetId) – GlobalId chỉ để so khớp | Lược đồ V014 |
| Không mất liên kết khi đổi phiên bản | Liên kết chuyển theo GlobalId; cấu kiện mất → `ORPHANED` (không xóa), quay lại → `RESTORED`; mọi thay đổi ghi `bim.MappingChange` | `BimTests` (v1→v2→v3→v4), E2E |
| Không tự gán lại | Gợi ý chỉ để người chọn; gán lại/gỡ cần `bim.mapping.manage`, gỡ bắt buộc lý do; agent không có công cụ ghi | `BimTests`, Vitest, E2E |
| Tiến độ chỉ từ dữ liệu đã xác nhận | 4D đọc báo cáo tiến độ `VERIFIED` tại ngày xem; không suy từ hình dạng mô hình | `BimTests` (báo cáo đã gửi nhưng chưa xác nhận không được tính), `BimEngineTests`, E2E |
| Không ghi trùng chi phí | Mỗi khoản BOQ/ngân sách/sổ chi phí phân bổ một lần; phần không gắn được → “Chưa phân bổ”; tổng đối chiếu với ERP | `BimTests` (cam kết 60 tr + 6 tr chưa phân bổ = 66 tr), `BimEngineTests`, E2E |
| AI không chứng nhận | Đối chiếu khối lượng ghi rõ “tham khảo, không phải nghiệm thu”; agent `AI_AGENT_BIM` chỉ đọc, cài DRAFT/OBSERVE | `BimTests` (cài pilot) |
| Không xóa | Mô hình lưu trữ; liên kết gỡ có lý do và giữ lịch sử; góc nhìn xóa mềm; tệp IFC lưu trong kho tài liệu | `BimTests` |
| Chống trùng | Mã mô hình duy nhất trong dự án (409 `DUPLICATE_CODE`); liên kết cùng cặp không tạo lại; gán lại trùng liên kết đang có → 409 `DUPLICATE_MAPPING`; job nhận bằng khóa hàng | `BimTests` |

## Quy tắc Project Benchmark (S6)
| Quy tắc | Cách thực thi | Kiểm thử |
|---|---|---|
| Phân quyền S6 | `bmk.benchmark.view` (xem), `bmk.benchmark.manage` (tính lại bộ dữ liệu, lưu/lưu trữ báo cáo), `bmk.consent.manage` (đồng ý chia sẻ ngành). Sửa hồ sơ so sánh cần `prj.project.update`. PM/Mua hàng/QS/Kế toán: xem; Giám đốc, Người xem: xem | `BenchmarkTests` (403 qua API) |
| Quyền theo nhóm chỉ số | Chi phí + Tài chính cần `fin.ledger.view`; Nhà cung cấp cần `sup.vendor.view`; thiếu → nhóm bị ẩn ở mọi API (so sánh, xếp hạng, báo cáo đã lưu, công cụ AI) | `BenchmarkTests` |
| Phạm vi dự án | Dự án ngoài phạm vi chỉ góp vào số tổng hợp: ẩn tên/giá trị, ẩn min/max, mẫu tối thiểu ≥ 5; dự án được hỏi ngoài phạm vi → 404 | `BenchmarkTests` |
| Không so sánh công trình không tương đồng | Bắt buộc cùng loại công trình + cùng nhóm diện tích/giá trị; vi phạm → 422 `BENCHMARK_NOT_COMPARABLE` | `BenchmarkTests`, E2E |
| Không đủ mẫu | Thống kê chỉ trả khi số mẫu ≥ mẫu tối thiểu của chỉ số (≥ 3); nếu không trả thông báo + số mẫu | `BenchmarkTests`, `BenchmarkEngineTests`, Vitest, E2E |
| Không dữ liệu giả | Chỉ số chỉ tính từ chứng từ đã ghi sổ/đã xác nhận; không tính được → `EXCLUDED` + lý do | `BenchmarkEngineTests` |
| Không lẫn dữ liệu doanh nghiệp | `bmk.DataSet/Observation/Comparison/SharingConsent` có TenantId + CompanyId; kho ngành không có khóa doanh nghiệp/dự án, chỉ mã HMAC; trả về chỉ phân vị khi ≥ 5 doanh nghiệp và ≥ 10 dự án | `BenchmarkTests` (công ty thứ hai không thấy dự án/bộ dữ liệu của công ty đầu; bảng kho ngành không có cột khóa) |
| Đồng ý có thể thu hồi | Lịch sử đồng ý chỉ thêm; phiên bản chính sách phải khớp (`BENCHMARK_POLICY_CHANGED`); thu hồi xóa dữ liệu đã đóng góp cùng giao dịch; có đi có lại | `BenchmarkTests`, E2E |
| Nhà cung cấp không thấy benchmark | Dữ liệu NCC không vào kho ngành (không có loại đồng ý cho nhóm NCC); người dùng loại đối tác không được cấp quyền `bmk.*`; benchmark NCC cần `sup.vendor.view` | `BenchmarkTests` (không có quyền NCC → 403) |
| AI chỉ đọc | Agent OBSERVE, vai trò chỉ đọc, 4 công cụ `Read`; không thay đổi hồ sơ, không tính lại, không đồng ý chia sẻ | `BenchmarkTests` (cài template) |
| Nhật ký | `BENCHMARK_PROFILE_UPDATE`, `BENCHMARK_COMPUTE`, `BENCHMARK_COMPARISON_SAVE/ARCHIVE`, `BENCHMARK_CONSENT` | `BenchmarkTests` |

## Quy tắc Sustainability & Carbon (S7)
| Quy tắc | Cách thực thi | Kiểm chứng |
|---|---|---|
| Phân quyền S7 | `esg.carbon.view` (xem), `esg.activity.manage` (nhập/sửa/hủy dữ liệu, đồng bộ chứng từ), `esg.factor.manage` (hệ số), `esg.data.verify` (xác minh), `esg.report.manage` (mục tiêu, báo cáo nháp). Vai trò mới `ESG_OFFICER`; PM, kỹ sư hiện trường, kế toán được xem/nhập dữ liệu dự án; khai báo loại nhiên liệu thiết bị cần `eqp.equipment.manage` | `CarbonTests` (403 qua API), E2E |
| Phạm vi dự án | Dữ liệu và dashboard lọc theo phạm vi dự án; dự án ngoài phạm vi → 404; mục tiêu/báo cáo toàn doanh nghiệp cần phạm vi tất cả dự án | `CarbonTests` |
| Không tự tạo hệ số | Không có hệ số cài sẵn; hệ số bắt buộc nguồn, năm, phiên bản, đơn vị, phạm vi, phương pháp; AI không có công cụ ghi | `CarbonTests`, E2E |
| Thiếu hệ số không tính bằng 0 | `EmissionKg` NULL + trạng thái `MISSING_FACTOR/UNIT_MISMATCH/MISSING_DATA`; tổng chỉ cộng bản ghi đã tính và báo số bản ghi chưa tính | `CarbonTests` (bắt buộc), `CarbonEngineTests`, Vitest, E2E |
| Không gắn nhãn đạt chuẩn khi chưa xác minh | Mặc định `UNVERIFIED`; người nhập không tự xác minh (`ESG_SELF_VERIFY`); xác minh cần tài liệu; báo cáo luôn là bản nháp chưa kiểm toán | `CarbonTests`, E2E |
| Không đếm hai lần | Vật liệu chỉ từ phiếu kho đã ghi sổ (không nhập tay); đồng bộ theo khóa nguồn, chạy lại không tạo trùng | `CarbonTests` |
| Không xóa dữ liệu | Bản ghi hủy có lý do, giữ lịch sử tính; hệ số ngừng dùng/thay thế, không xóa | `CarbonTests` |
| Không lẫn dữ liệu doanh nghiệp | Mọi bảng `esg.*` có TenantId + CompanyId; khóa đồng bộ theo tenant + công ty | `CarbonTests` |
| AI chỉ đọc | Agent OBSERVE, vai trò `AI_AGENT_ESG` chỉ đọc, 4 công cụ `Read` | `CarbonTests` (cài template) |
| Nhật ký | `ESG_FACTOR_CREATE/RETIRE/VERIFY`, `ESG_ACTIVITY_CREATE/UPDATE/VOID/VERIFY`, `ESG_SYNC`, `ESG_TARGET_*`, `ESG_REPORT_*`, `EQUIPMENT_FUEL_TYPE` | `CarbonTests` |

## Quy tắc Client Portal (S8)
| Quy tắc | Cách thực thi | Kiểm chứng |
|---|---|---|
| Cách ly khỏi hệ thống nội bộ | Loại người dùng `CLIENT`; middleware `ClientIsolationGate` chỉ cho `/api/client-portal/**`, `/api/notifications/**` và `/api/auth/me|change-password|logout|refresh`, còn lại 403 `CLIENT_PORTAL_ONLY`; quyền nội bộ chỉ cấp cho INTERNAL/SYSTEM; giao diện: `ClientOnly` / `InternalOnly` chuyển hướng theo loại tài khoản | `ClientPortalTests` (mọi API nội bộ 403), E2E |
| Đổi projectId → 404 | Mọi endpoint cổng nạp danh sách quyền của chính tài khoản (quyền ACTIVE, trong hiệu lực, cổng bật, dự án không xóa/hủy, CĐT của dự án = đối tác của quyền); dự án khác → 404 `Dự án`, kể cả dự án khác của cùng CĐT chưa được cấp | `ClientPortalTests` (bắt buộc “CĐT đổi projectId trên URL”), E2E (API + UI) |
| Chỉ lớp công bố | Truy vấn cổng dùng cột tường minh, chỉ đọc `cpt.Publication` (tài liệu ghim phiên bản đã công bố, độ mật PUBLIC/INTERNAL) và các mục được bật; không truy vấn giá vốn, ngân sách, lợi nhuận, PO, NCC, thầu phụ, đấu thầu; danh sách ứng viên công bố loại sẵn nội dung không được phép | `ClientPortalTests` (không lộ chi phí/bản mật/phiên bản chưa công bố) |
| Tài chính | Chỉ khi mục tài chính được bật **và** quyền xem tài chính của tài khoản; chỉ hợp đồng doanh thu với CĐT, đề nghị thanh toán, hóa đơn/thu | `ClientPortalTests` |
| Phân quyền theo vai trò CĐT | VIEWER chỉ xem; REVIEWER góp ý + gửi tài liệu; APPROVER + quyết định; kiểm tra phía API | `ClientPortalTests` (VIEWER quyết định → 403), E2E |
| Quyết định có xác thực lại | Mật khẩu bắt buộc cho mỗi quyết định; kiểm tra khóa tài khoản, sai → ghi lần sai + login log + audit, 5 lần → khóa 15 phút; CHECK CSDL: lịch sử quyết định phải là phía CLIENT và `Reauthenticated = 1` | `ClientPortalTests`, Vitest, E2E |
| Phía nhà thầu | `cpt.portal.view` (xem), `cpt.portal.manage` (cấu hình, tài khoản, quyền), `cpt.content.publish` (công bố, báo cáo, trao đổi), `cpt.approval.submit` (trình/trình lại/hủy); kèm phạm vi dự án (ngoài phạm vi → 404). PM có đủ, kỹ sư hiện trường chỉ xem. Đặt lại mật khẩu/khóa chỉ cho tài khoản CLIENT của đúng CĐT có quyền ở dự án (khác → 404) | `ClientPortalTests` |
| AI theo quyền người hỏi | Trợ lý CĐT gọi lại chính dịch vụ cổng với danh tính CĐT; không LLM, không agent nền; câu hỏi chi phí/lợi nhuận/dự án khác → ngoài phạm vi | `ClientPortalEngineTests`, `ClientPortalTests`, E2E |
| Không lẫn dữ liệu doanh nghiệp | Mọi bảng `cpt.*` có TenantId (+ CompanyId); tài khoản CĐT gắn công ty của dự án | `ClientPortalTests` |
| Nhật ký | Audit `CLIENT_DOWNLOAD`, `CLIENT_SUBMIT_DOCUMENT`, `CLIENT_THREAD/REPLY/CLOSE_THREAD`, `CLIENT_APPROVE/REJECT/REQUEST_INFO`, `CLIENT_REAUTH_FAILED`, `CLIENT_UPLOAD` + thao tác của nhà thầu; `cpt.ActivityLog` cho lịch sử cổng (CĐT chỉ xem hoạt động của chính mình) | `ClientPortalTests`, E2E |

## Các bảo vệ khác
- SQL luôn tham số hóa; cột sắp xếp lấy từ whitelist; `LIKE` được escape.
- Header `X-Company-Id` kiểm tra với `core.UserCompany`.
- Audit log append-only (trước/sau dạng JSON, IP, người thực hiện) cho mọi thay đổi nghiệp vụ, phân quyền, đăng nhập.
- Tệp: whitelist phần mở rộng + magic bytes, chặn path traversal, tên lưu trữ do server sinh.
- Lỗi trả về theo phong bì thống nhất `{success, data, error{code,message,details}, traceId}`; lỗi hệ thống không lộ stack trace.
- Header bảo mật (X-Content-Type-Options, X-Frame-Options DENY, Referrer-Policy, …), CORS theo cấu hình.
- Lịch sử phê duyệt chỉ hiển thị cho người tham gia, người có `wf.instance.view`, hoặc người xem được chứng từ gốc.

## Quy tắc Tender Intelligence (S4)
| Quy tắc | Cách thực thi | Kiểm thử |
|---|---|---|
| Phân quyền S4 | `tnd.document.analyze`, `tnd.requirement.confirm`, `tnd.bid.evaluate` (kinh doanh – đấu thầu), `tnd.bid.approve` + `tnd.criteria.manage` (ban lãnh đạo), `tnd.pricing.view`/`tnd.pricing.manage` (QS; kinh doanh chỉ xem). **Người xem không có `tnd.pricing.view`.** Gói thầu ngoài công ty → 404; ghi khi thiếu quyền → 403 dù giao diện đã ẩn | `TenderIntelligenceTests`, E2E |
| Không bịa điều kiện | Yêu cầu AI phải có trích dẫn nguyên văn trên trang khai báo, nếu không bị loại bằng máy; CHECK ở CSDL buộc AI có nguồn; chỉ yêu cầu đã xác nhận vào checklist, đánh giá và công cụ agent | `TenderIntelligenceTests`, Vitest, E2E |
| Tài liệu đọc được | Trước khi mở tệp, kiểm tra quyền xem tài liệu (mức bảo mật) + tệp phải gắn với chính gói thầu/dự án của BOQ | `TenderIntelligenceTests` |
| Không lẫn dữ liệu giữa doanh nghiệp/công ty | Mọi truy vấn lọc theo tenant + công ty; tiêu chí Bid/No-Bid theo công ty | `TenderIntelligenceTests` (tenant chéo, công ty mới) |
| Không tự áp đơn giá | Nhập BOQ giữ giá của tệp; gợi ý giá chỉ hiển thị; dòng thiếu đơn vị cần người chọn | `TenderIntelligenceTests` (“BOQ thiếu đơn vị”), Vitest, E2E |
| Không tự nộp / tự xác nhận giá | Kịch bản giá chỉ trình qua quy trình `TENDER_PRICE`; quyết định Bid/No-Bid cần `tnd.bid.approve` + lý do; agent không có công cụ ghi | `TenderIntelligenceTests`, E2E |
| Không xóa | Yêu cầu chỉ loại có lý do; kịch bản lưu trữ/khôi phục; đánh giá cũ chuyển `SUPERSEDED`; RowVersion (409 khi cũ); nhật ký mọi thay đổi | `TenderIntelligenceTests` |
| Chống trùng | Một lượt đánh giá nháp/gói (409 `EVALUATION_OPEN`); tên kịch bản không trùng; đọc lại cùng phiên bản không tạo trùng yêu cầu; nhắc hạn chống trùng theo gói + ngưỡng | `TenderIntelligenceTests` |
| Agent đấu thầu tối thiểu | Vai trò `AI_AGENT_TENDER` chỉ đọc, không xem giá; cài DRAFT/OBSERVE; cài lần 2 → 409 | `TenderIntelligenceTests` |

## Quy tắc Unified Intelligence (S9)
| Quy tắc | Cách thực thi | Kiểm chứng |
|---|---|---|
| Chỉ dữ liệu người xem được phép | Mỗi mảng gắn với quyền của phân hệ nguồn (`DomainAccess`); mảng không có quyền không được đọc, không vào điểm rủi ro, liệt kê ở `hiddenDomains`; dự án ngoài phạm vi → 404; danh mục/CEO 360 lọc theo phạm vi | `UnifiedIntelligenceTests` (kỹ sư hiện trường không thấy hợp đồng/chi phí/dòng tiền; PM dự án khác 404), E2E |
| Không SQL tùy ý | Lệnh “Hỏi Conbase” phân loại bằng quy tắc thành ý định cố định, gọi dịch vụ có sẵn; không sinh/chạy SQL, không LLM | `UnifiedIntelligenceUnitTests` |
| Không lộ dữ liệu qua lệnh | Tìm dự án chỉ trong phạm vi người hỏi; không khớp → NEEDS_PROJECT, không nêu tên dự án khác | `UnifiedIntelligenceTests` |
| Dự báo ≠ thực tế | Mọi yếu tố, dòng trả lời, chỉ số có `dataKind` (ACTUAL/CONFIRMED/PLAN/FORECAST/INFERRED) + thời điểm + nguồn, UI luôn hiển thị nhãn | Unit, Vitest, E2E |
| AI không tự quyết | Khuyến nghị chỉ là đề xuất; người Nhận xử lý / Bỏ qua (có lý do) – `intel.recommendation.manage`; RESOLVED chỉ do hệ thống từ dữ liệu | `UnifiedIntelligenceTests`, E2E (kỹ sư 403) |
| Mức tự chủ chỉ hạ | `AutonomyMatrix.Resolve` lấy mức thấp nhất; quản lý giới hạn cần `ai.agent.manage`; trùng giới hạn → 409; rowversion khi sửa/ngừng | `UnifiedIntelligenceTests` |
| Agent quyền tối thiểu | Agent mẫu DRAFT/OBSERVE, vai trò `AI_AGENT_INTEL` chỉ `.view`, không có công cụ ghi | `UnifiedIntelligenceTests` |
| Sự kiện tin cậy | Checkpoint, không bỏ qua sự kiện chưa ổn định, idempotent theo dự án, thử lại, dead-letter, mã truy vết, audit khi chạy lại | `UnifiedIntelligenceTests` |
| Quyền | `intel.insight.view` (xem: ban lãnh đạo, PM, kế toán, kỹ sư công trường, admin), `intel.recommendation.manage` (quyết định khuyến nghị: PM, admin); vai trò `AI_AGENT_INTEL` chỉ đọc cho agent | Bootstrapper, E2E |

## Quy tắc Report Studio – Semantic layer (Phase 1)
| Quy tắc | Cách thực thi | Kiểm chứng |
|---|---|---|
| Không SQL tùy ý, kể cả từ AI | Người dùng/AI chỉ gửi cấu hình ngữ nghĩa (mã chỉ tiêu, chiều, điều kiện); planner sinh truy vấn có cấu trúc → `QueryValidator` → `ReportSql.Compile` (định danh từ danh mục, giá trị tham số hóa) → `conbase_report_reader` chỉ SELECT `rpt.vw_*` | `SemanticLayerTests` (chèn mã ở mã chỉ tiêu/chiều/giá trị lọc bị từ chối) |
| Chỉ quan hệ đã duyệt | Không JOIN bảng sự kiện; chiều ngoài nguồn chỉ qua `rpt.DataSourceJoin` MANY_TO_ONE đang hiệu lực | `SemanticLayerTests` |
| Quyền tại thời điểm chạy | Mỗi truy vấn con kiểm tra quyền nguồn, phạm vi dự án, trường nhạy cảm; tenant luôn bị ép | `SemanticLayerTests`, E2E (PM 403 công nợ) |
| Dữ liệu nhạy cảm | `rpt.sensitive.view`; chính sách theo tenant (`rpt.FieldPolicy`, cần `rpt.datasource.manage`, audit); áp cho cột, lọc, chỉ tiêu, lưu báo cáo/widget | `SemanticLayerTests`, E2E |
| Công thức không phải code | AST giới hạn kích thước/độ sâu, danh sách hàm cố định, không vòng lặp, tính bằng decimal | `FormulaTests` |
| Không bịa số | Thiếu dữ liệu → “—” (NullRule NULL) hoặc 0 theo định nghĩa công khai; cảnh báo khi cắt dòng/không có dữ liệu | `SemanticLayerTests`, Vitest |
| Cách ly tenant | Chỉ tiêu của tenant khác không thấy, không chạy được, không xem được phiên bản (404) | `SemanticLayerTests` |
| Nhật ký | Mọi lần chạy (kể cả bị từ chối) ghi `rpt.QueryLog`; mọi thay đổi mô hình ghi audit | `SemanticLayerTests` |
| Quyền | `rpt.model.manage`, `rpt.sensitive.view` (ban giám đốc, quản trị); xem Studio cần một quyền `rpt.*` | Bootstrapper, E2E (kỹ sư 403) |

## Quy tắc Report Studio – Report Builder (Phase 2)
| Quy tắc | Cách thực thi | Kiểm chứng |
|---|---|---|
| Định nghĩa không chứa SQL | Chỉ mã chỉ tiêu/chiều, công thức AST, bộ lọc; mã phần/tham số theo regex; trường tính không ghi vào sổ chỉ tiêu | `StudioReportTests` (8 định nghĩa sai bị từ chối) |
| Không lưu vượt quyền | Lưu/xem trước chạy kế hoạch với quyền người lưu: nguồn không được xem hoặc trường nhạy cảm → 403 | `StudioReportTests` (PM 403) |
| Quyền tại thời điểm chạy | Mỗi phần chạy bằng quyền người xem; phần không đủ quyền → *Không có quyền*, không có số; phạm vi dự án áp cho mọi phần | `StudioReportTests`, Vitest, E2E |
| Tham số không mở rộng quyền | Người xem chỉ nhập giá trị; chiều + phép so sánh do người tạo chốt; tham số lạ/thiếu bắt buộc → 400 | `StudioReportTests` |
| Chia sẻ | `rpt.Share` có sẵn; chỉ chủ sở hữu chia sẻ/xóa/đổi chia sẻ toàn công ty; chỉ xem → sửa 403 | `StudioReportTests`, E2E |
| Phiên bản & audit | Phiên bản bất biến, rowversion (409), khôi phục tạo phiên bản mới; mọi thao tác ghi audit | `StudioReportTests` |
| Văn bản an toàn | Phần văn bản hiển thị dạng văn bản thuần, không render HTML | Vitest |

## Quy tắc Report Studio – Dashboard Builder (Phase 3)
| Quy tắc | Cách thực thi | Kiểm chứng |
|---|---|---|
| Định nghĩa không chứa SQL | Chỉ mã widget/chỉ tiêu/chiều, bộ lọc, công thức AST; đi sâu ≤ 3 mức, lọc chéo chỉ trên widget một chiều | `StudioDashboardTests` (8 định nghĩa sai) |
| Trạng thái người xem không mở rộng quyền | Lựa chọn/đường đi sâu do máy chủ chuyển thành điều kiện có tham số (EQ/IS_NULL/khoảng thời gian), khóa ≤ 200 ký tự; widget/khóa/bộ lọc lạ → 400 | `StudioDashboardTests` |
| Quyền tại thời điểm chạy | Mỗi widget chạy bằng quyền người xem; không đủ quyền → *Không có quyền*; drill-through chỉ hiện khi người xem được xem báo cáo đích | `StudioDashboardTests`, E2E |
| Không bỏ lọc lặng lẽ | Bộ lọc không áp dụng được cho chỉ tiêu của widget → ghi chú trên widget | `StudioDashboardTests`, Vitest |
| Gán vai trò | Chỉ chủ sở hữu; gán vai trò = chia sẻ quyền xem, không cho quyền sửa; không gỡ chia sẻ khi vai trò còn gán (400) | `StudioDashboardTests`, E2E |
| Mẫu theo vai trò | Mẫu là mã trong ứng dụng; widget người tạo không có quyền bị bỏ và liệt kê rõ | `StudioDashboardTests` |
| Phiên bản & audit | Phiên bản bất biến, rowversion (409), khôi phục tạo phiên bản mới; audit trên `rpt.Dashboard` | `StudioDashboardTests` |

## Quy tắc Report Studio – Mẫu Excel & ảnh (Phase 5)
| Quy tắc | Cách thực thi | Kiểm chứng |
|---|---|---|
| Không chạy macro/VBA | Chỉ `.xlsx`; gói có `vbaProject.bin`, ActiveX hoặc content type macro bị từ chối trước khi mở; `.xlsm/.xlsb/.xls` bị từ chối | `StudioTemplateTests`, `TemplateIntelligenceTests`, E2E |
| Không thực thi công thức | Công thức chỉ đọc dạng văn bản, không tính lại; chỉ phép tính cùng dòng được chuyển thành trường tính (đi qua bộ kiểm tra công thức của mô hình), còn lại cảnh báo | `TemplateIntelligenceTests` |
| Chống file độc hại | Giới hạn kích thước, chữ ký file khớp phần mở rộng, zip ≤ 2000 thành phần / 100 MB giải nén, giới hạn sheet/dòng/cột | `StudioTemplateTests` |
| Không lấy số trong mẫu | Bố cục chỉ giữ nhãn/kiểu ô/văn bản công thức; ảnh: AI chỉ mô tả nhãn; số liệu chỉ từ xem trước theo quyền | `StudioTemplateTests` (số mẫu không có trong kết quả), E2E |
| Không ánh xạ sai lặng lẽ | Độ chắc chắn hiển thị từng cột; trung bình/thấp/không khớp/công thức không chuyển được → cảnh báo; người dùng sửa ánh xạ | `StudioTemplateTests`, Vitest |
| Quyền người dùng | Chỉ chỉ tiêu được xem là ứng viên ánh xạ; mã ngoài quyền bị từ chối; xem trước theo phạm vi người dùng; mẫu chỉ người tải lên thấy | `StudioTemplateTests` (PM, admin 404) |

## Quy tắc Report Studio – Lập lịch, phân phối & xuất tệp (Phase 6)
| Quy tắc | Cách thực thi | Kiểm chứng |
|---|---|---|
| Không gửi vượt quyền người nhận | Mỗi tệp lập trong phạm vi riêng với danh tính người nhận (`SystemActor.ActAsRecipient`), quyền + phạm vi dữ liệu + chia sẻ báo cáo kiểm tra lại lúc lập; không đạt → `DENIED`, không có tệp | `StudioDistributionTests`, E2E |
| Không dùng quyền chủ lịch/quản trị | Chủ lịch chỉ chọn báo cáo và người nhận; số liệu luôn theo quyền người nhận | `StudioDistributionTests` (PM 66M / giám đốc 76M) |
| Người nhận hợp lệ | Nội bộ, đang hoạt động, thuộc công ty, thấy được báo cáo – kiểm tra khi lưu (400) và khi chạy | `StudioDistributionTests` |
| Tệp riêng người nhận | Tải tệp chỉ chủ tệp (người khác kể cả quản trị → 404), có hạn, audit `DOWNLOAD` | `StudioDistributionTests`, E2E |
| E-mail không chứa số liệu | Chỉ liên kết tới ứng dụng (đăng nhập để tải) | `StudioDistributionTests` |
| Mẫu xuất an toàn | Chỉ mẫu Excel của chính người yêu cầu; không chạy macro/công thức; số trong mẫu bị thay/xóa; CSV chống injection | `StudioExportTests`, `StudioDistributionTests` |
| Không bịa số liệu | Phần không có quyền/không có dữ liệu để trống kèm ghi chú; mọi phần bị chặn → không lập tệp | `StudioExportTests` |
| Quyền & audit | Lịch cần `rpt.report.manage`, chỉ chủ lịch thấy/sửa; xuất cần quyền xem báo cáo; tạo/sửa/xóa lịch, yêu cầu xuất, lập tệp, tải tệp đều ghi audit | `StudioDistributionTests` |

## Quy tắc Report Studio – AI Generator (Phase 4)
| Quy tắc | Cách thực thi | Kiểm chứng |
|---|---|---|
| AI không truy cập dữ liệu/SQL | Ngữ cảnh chỉ gồm mã + mô tả mô hình ngữ nghĩa; mô hình chỉ trả lời qua công cụ `propose_definition`; cấu hình chỉ chứa mã | `StudioAiTests` (ngữ cảnh không có SQL/số liệu), E2E |
| AI dùng quyền người yêu cầu | Ngữ cảnh chỉ có chỉ tiêu người dùng được xem; cấu hình kiểm tra và xem trước bằng quyền người dùng; vượt quyền → bị từ chối | `StudioAiTests` (PM không thấy công nợ), E2E |
| AI không tự lưu/ghi | Generator không tạo báo cáo/dashboard; chỉ thao tác *Lưu* của người dùng qua API trình dựng | `StudioAiTests` (số báo cáo không đổi) |
| Không ánh xạ sai lặng lẽ | Mã lạ, độ chắc chắn thấp/trung bình, cụm từ không có dữ liệu, chỉ tiêu tự thêm → cảnh báo hiển thị trước khi áp dụng | `StudioAiTests`, Vitest |
| Không bịa số liệu | Số liệu chỉ từ xem trước của máy chủ; câu giải thích có số không kiểm chứng bị bỏ; nguồn số liệu do máy chủ dựng | `StudioAiTests` |
| Ngân sách & lịch sử | Kiểm tra ngân sách AI trước mỗi lượt; mức dùng `ai.UsageLog`; mọi yêu cầu ghi `rpt.AiGeneration`; lịch sử chỉ của chính người dùng | `StudioAiTests` |

## Quy tắc Report Studio – Phân tích nâng cao (Phase 7)

| Quy tắc | Cách thực thi | Kiểm thử |
|---|---|---|
| Chỉ truy vấn đã kiểm soát | Dự báo/bất thường/biến động/liên phân hệ chỉ gọi Semantic Query Engine (chỉ số đã định nghĩa, tham số hóa, `EXECUTE AS` tài khoản chỉ đọc, giới hạn dòng); không SQL tự do; mọi truy vấn ghi `rpt.QueryLog` origin `INSIGHT` | `StudioInsightTests` |
| Quyền người xem, mỗi lần chạy | Kiểm tra `rpt.report.view` / `rpt.report.manage` / `rpt.dashboard.manage`, quyền nguồn và trường nhạy cảm, phạm vi dự án khi phân tích và khi widget `INSIGHT` chạy trên dashboard; chỉ số không có quyền → *Không có quyền*, không tính | `StudioInsightTests` (PM chỉ thấy dự án A), E2E |
| Không trình bày dự báo như thực tế | Điểm dự báo có loại `FORECAST`, nhãn “Dự báo – không phải số thực tế”; tháng chưa đủ là `PARTIAL`; thiếu dữ liệu → `INSUFFICIENT`, không có số dự báo | `StudioInsightTests`, Vitest |
| AI không bịa số, không vượt quyền | AI chỉ nhận dữ kiện đã tính (không SQL, không tên view, không dữ liệu ngoài quyền); ý không trích căn cứ hoặc có số không nằm trong căn cứ bị bỏ; cần `ai.assistant.use`, kiểm ngân sách, ghi `ai.UsageLog` `STUDIO_INSIGHT` | `StudioInsightTests`, `StudioInsightMathTests` |
| Khuyến nghị chỉ là tư vấn | Khuyến nghị có căn cứ và liên kết phân hệ; hệ thống không tự duyệt, không ghi dữ liệu nghiệp vụ, không chuyển tiền | `StudioInsightTests` |
| Lịch sử | `rpt.InsightRun` cho mỗi lần phân tích; lịch sử chỉ của chính người dùng | `StudioInsightTests` |

## Quy tắc Quản lý công việc (V084)
| Quy tắc | Cách thực thi | Kiểm thử |
|---|---|---|
| Quyền `prj.task.view` / `prj.task.manage` / `prj.task.config` kiểm tra ở server; xem được khi trong phạm vi dự án hoặc là người thực hiện/thành viên, ngoài ra 404 | `WorkTaskService.LoadAsync`, `ScopeSql.ProjectPredicate` | `WorkManagementTests` (phạm vi + tenant) |
| Quy trình trạng thái áp dụng cả doanh nghiệp → `prj.task.config` chỉ cho Quản trị; mẫu Giám đốc dự án không có | `RoleTemplates` | `Role_templates_never_give_the_tenant_wide_workflow_to_a_project_role` |
| Bốn mắt: người thực hiện không tự duyệt hoàn thành việc cần duyệt, không làm người duyệt việc của mình | `ChangeStatusAsync`, `AddMemberAsync` | `WorkManagementTests`, E2E `work-management` |
| Khóa lạc quan mọi lệnh ghi (409), thông báo chống trùng (`core.Notification.DedupKey`), bình luận chống trùng (`ClientRequestId`) | rowversion + chỉ mục duy nhất | `WorkManagementTests` |
| Tác vụ nhắc việc chỉ chạy dưới danh tính hệ thống | `SystemActor` | `WorkManagementTests` |
| Gantt (V085): xem cần `prj.task.view` + phạm vi dự án; xem trước/áp dụng/phụ thuộc cần `prj.task.manage` + phạm vi; công việc/phụ thuộc chỉ trong dự án đã kiểm tra (không chéo dự án/tenant); áp dụng dùng `rowVersion` từng công việc + khóa kế hoạch dự án | `GanttService` | `GanttTests` |
| Lịch, tải công việc, bảng giờ công (V086): quyền mới `prj.time.log` (nhập giờ của mình, trình/rút lại – PROJECT_MANAGER, SITE_ENGINEER), `prj.time.view` (xem giờ công trong phạm vi dự án, nguồn `TIMESHEET`), `prj.time.manage` (xem mọi bảng của công ty, mở lại tuần đã duyệt – **không** gán vào vai trò mẫu). Tenant/công ty/người dùng lấy từ danh tính; chỉ chính chủ nhập giờ; xem bảng giờ chỉ chính chủ/`prj.time.manage`/người tham gia workflow (khác → 404); `rowVersion` cho mọi thao tác ghi | `TimesheetService`, `RoleTemplates` | `WorkTimeTests`, `WorkloadEngineTests` |
| Bốn mắt khi duyệt bảng giờ: engine loại người trình khỏi danh sách duyệt, handler từ chối khi người duyệt là chính chủ. Tuần đã duyệt bị khóa; mở lại **chỉ** qua API reopen có lý do, không cho chính chủ (403), có nhật ký `REOPEN` và thông báo một lần | workflow engine + handler `TIMESHEET` | `WorkTimeTests` (tự mở lại 403, cô lập tenant), E2E `work-time` |
| Lịch làm việc doanh nghiệp (V092): không thêm quyền; xem `prj.task.view`, thêm/sửa/xóa/sao chép/nhập tệp `prj.task.config`. Tenant/công ty lấy từ danh tính; dòng của công ty khác không đọc/sửa được (404); `rowVersion` cho sửa/xóa (409); nhật ký kiểm toán mọi thao tác ghi; tệp nhập ≤ 2 MB, ≤ 500 dòng, chỉ .xlsx/.csv | `WorkCalendarService`, `WorkCalendarRepository` | `WorkCalendarTests` |
| Mẫu công việc & công việc lặp lại (V087): không thêm quyền; mẫu: tạo/sửa/ngừng dùng `prj.task.config`, xem/áp dụng `prj.task.manage`; lịch lặp: xem `prj.task.view`, ghi `prj.task.manage` trong phạm vi dự án. Nguồn Report Studio `TASK`, `TASK_FLOW`, `TASK_DEPENDENCY` yêu cầu `prj.task.view` và áp phạm vi dự án của quyền đó. Tác vụ `TaskRecurrenceScheduler` chạy dưới danh tính hệ thống, idempotent theo `(RecurrenceId, OccurrenceDate)` | khóa duy nhất + `SystemActor` | – |
| Trợ lý AI Quản lý công việc (V088): AI chỉ tạo bản nháp; áp dụng cần `confirm = true`, do chính người tạo, bằng quyền của họ, trong một giao dịch; không giao người, không duyệt, không đổi trạng thái, không SQL; mục ngoài phạm vi bị loại. Không thêm quyền (`ai.assistant.use` + quyền công việc; công tắc: `ai.provider.manage`) | service thường (`WorkTaskService`, `GanttService`) | `WorkAiTests`, `WorkAiGuardTests` |
| Dữ liệu gửi mô hình (V088): không tên người, không id người dùng, không RowVersion; email/SĐT/dãy số dài bị che (`AiSafety.RedactText`); nội dung người dùng chỉ nằm trong khối dữ liệu của tin nhắn người dùng. Bản nháp chỉ người tạo xem/áp dụng/bỏ (404 với người khác và tenant khác). Ngân sách kiểm tra trước mỗi lần gọi; kill switch và công tắc doanh nghiệp chặn cả tạo lẫn áp dụng | `AiSafety`, AI Gateway | `WorkAiGuardTests`, `WorkAiTests`, E2E `work-ai` |
| Liên kết công việc ↔ bản ghi (V089): tenant/công ty lấy từ người đăng nhập; bản ghi phải cùng tenant, công ty và **cùng dự án** với công việc; người dùng phải có quyền xem loại bản ghi (quyền có sẵn của module) và phạm vi dự án, nếu không trả 404; bản ghi ẩn hiển thị không kèm số/nội dung. Không thêm quyền | `TaskLinkValues.Targets`, `WorkLinkRepository` | `WorkLinkTests` |
| Tiến độ vật lý chỉ đổi qua xác nhận `ops.progress.verify` (bốn mắt) – đề xuất từ công việc chỉ tạo báo cáo tiến độ. Thông báo đổi trạng thái không chứa số/nội dung bản ghi. Nhật ký: `LINK`, `UNLINK`, `CREATE_FROM` (trên công việc), `PROPOSE_PROGRESS` (trên báo cáo tiến độ) | `ConstructionService.CreateProgressAsync`/`SubmitProgressAsync`, `TaskLinkWatchScheduler` | `WorkLinkTests`, E2E `work-links` |

## Quy tắc Quy trình duyệt (V093)
| Quy tắc | Cách thực thi | Kiểm thử |
|---|---|---|
| Không thêm quyền. Mô phỏng và danh sách trường điều kiện cần `wf.definition.manage`; mô phỏng trên chứng từ có sẵn cần thêm `wf.instance.view` hoặc quyền xem chứng từ, ngược lại 404. Mô phỏng chỉ đọc (không tạo instance/task/thông báo/nhật ký) | `WorkflowService.SimulateAsync` | `WorkflowDesignTests` |
| Điều kiện bước chỉ dùng trường trong danh sách trắng (built-in + handler khai báo), toán tử cố định, giá trị kiểm tra kiểu; dự án/phòng ban phải thuộc tenant. Không có biểu thức tự do, không SQL động | `WorkflowConditions.Validate`, `ValidateDefinitionAsync` | `WorkflowRulesTests`, `WorkflowDesignTests` |
| Hai người cùng duyệt: khóa instance → task, đóng task có điều kiện `Status='PENDING' AND RowVersion=@rv`; người thua 409 `TASK_CLOSED` | `WorkflowRepository.CloseTaskAsync` | `WorkflowDesignTests` (đồng thời) |
| Duyệt hàng loạt áp dụng đúng quy tắc của duyệt từng task cho mỗi mục (người được giao, bốn mắt, lý do từ chối); task của người khác trả lỗi 404 ở mục đó, không làm hỏng mục khác; tối đa 50 | `WorkflowService.BulkActAsync` | `WorkflowDesignTests` |

## Quy tắc Watermark (V090)
| Quy tắc | Cách thực thi | Kiểm thử |
|---|---|---|
| Quyền mới `sec.watermark.manage` (nhóm Bảo mật). Quản trị doanh nghiệp có ngầm định; không thêm vào mẫu vai trò khác. Người dùng khác chỉ đọc watermark của chính mình (`…/ui`, `…/effective`) | Bootstrapper, controller `/api/security/watermark` | – |
| Cấp SYSTEM chỉ do migration ghi (API từ chối quy tắc phạm vi `SYSTEM`), kèm công tắc vận hành `Security:Watermark:Enabled` | `IWatermarkService` | – |
| Biến watermark chỉ lấy từ danh tính phía máy chủ. E-mail, IP và phiên chỉ dùng khi chính sách cho phép. Không bao giờ có token hay mật khẩu | `IWatermarkService` | – |
| Mỗi lần lưu là một phiên bản mới. Số phiên bản được ghi vào quyết định watermark và nhật ký xuất. Đổi chính sách không áp ngược cho file đã xuất | `sec.WatermarkPolicyVersion` | – |
| Logo được kiểm tra bằng magic bytes và kích thước; chỉ người có `sec.watermark.manage` của cùng doanh nghiệp đọc được (khác doanh nghiệp → 404); nội dung logo trả qua Export Security Pipeline (SECURITY · WATERMARK_LOGO) | `sec.WatermarkAsset`, `ExportResults` | `ExportArchitectureTests` |
| Nhật ký `core.AuditLog`: `WATERMARK_POLICY_SAVE` (cả khi khôi phục; ghi chú nêu phiên bản gốc), `WATERMARK_ASSET_UPLOAD`, `WATERMARK_ASSET_ARCHIVE`, `WATERMARK_ASSET_RESTORE` | – | – |
| Watermark là biện pháp **truy vết**, không ngăn chụp màn hình. Kiểm soát tải/xuất nằm ở Export Security Pipeline | – | – |

## Quy tắc Export Security Pipeline (V091) và kiểm kê xuất tệp
| Quy tắc | Cách thực thi | Kiểm thử |
|---|---|---|
| Quyền mới `sec.export.audit` (xem, thống kê và xuất nhật ký xuất; xem mọi yêu cầu phê duyệt xuất) và `sec.export.manage` (quản lý phân loại và quy tắc xuất) | Bootstrapper | – |
| Tenant/công ty luôn lấy từ `ICurrentUser`. Quy tắc và nhật ký của doanh nghiệp khác trả 404 hoặc không hiển thị | `ExportSecurityPipeline` | – |
| Mọi tệp trao cho người dùng (xuất, tải tài liệu/đính kèm/ảnh/IFC, cổng chủ đầu tư, cổng nhà cung cấp) đi qua Export Security Pipeline **sau khi** module kiểm quyền + tenant + phạm vi; API chỉ trả tệp qua `ExportResults`. Bản ghi ngoài phạm vi / tenant khác trả 404 và không chạm pipeline | `ExportResults`, `IExportSecurityPipeline` | `ExportArchitectureTests` (chặn mọi đường trả tệp khác), `ExportPipelineTests`, E2E `export-pipeline` |
| Yếu tố thứ hai cho REQUIRE_MFA gồm TOTP, passkey, mã e-mail hoặc mã khôi phục trong 5 phút. Mật khẩu hay thiết bị đã ghi nhớ không được tính | `sec.UserSession.StepUpMethod` | – |
| Pipeline cũng áp dụng cờ "Xuất dữ liệu phải xác nhận lại danh tính" (`STEP_UP_REQUIRED`) và ghi `DATA_EXPORT`, trừ khi endpoint đã tự ghi qua `ExportGuard` | `ExportSecurityPipeline` | – |
| Liên kết tải có ký: HMAC, 1–60 phút, gắn với người dùng, tenant, công ty, tài nguyên và khóa; kiểm tra lại quyền khi tải; token sai trả 404; không bao giờ có URL file công khai | `DownloadTokenService` | – |
| Tệp lưu trữ không bao giờ phục vụ tĩnh: API từ chối khởi động nếu `Storage:RootPath` nằm trong wwwroot. Phản hồi tệp: `Cache-Control: private, no-store`, `nosniff`, tên tệp đã làm sạch. E-mail của lịch gửi báo cáo chỉ chứa liên kết, không đính kèm | `StorageExposureCheck`, `ExportResults` | `ExportArchitectureTests` |
| Không ghi token, mã OTP hay nội dung tài liệu vào log hoặc nhật ký; nhật ký xuất chỉ thêm (`conbase_runtime` bị DENY UPDATE/DELETE) | `sec.ExportAuditLog` | – |

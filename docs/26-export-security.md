# 26. Export Security Pipeline – kiểm soát xuất tài liệu (DLP) và nhật ký xuất

Phần N của đặc tả: §39 (pipeline), §41 (Export Control & DLP), §42 (nhật ký xuất), §43 (bảng), §44 (kiểm thử).
Danh mục các điểm xuất file nằm ở `docs/27-export-inventory.md`; cấu hình watermark nằm ở `docs/25-watermark.md`.

## 1. Mặc định – giữ nguyên hành vi cũ

- Không có quy tắc nào được tạo sẵn: **mọi lượt xuất đều được cho phép** như trước.
- Tài liệu không có quy tắc phân loại được xếp **Nội bộ (INTERNAL)**. Ngoại lệ: phân hệ tự truyền mức bảo mật của bản ghi, ví dụ `doc.Document.Confidentiality`.
- **Nhật ký xuất luôn bật.** Mọi lượt đều được ghi: thành công, bị từ chối, lỗi và chờ duyệt.
- Nhật ký ghi tên tệp, kích thước, SHA-256, số dòng, chính sách và phiên bản, watermark và phiên bản, IP và thiết bị.
- Nhật ký **không bao giờ** ghi nội dung tài liệu.

## 2. Các bước của pipeline (`IExportSecurityPipeline.ExportAsync`)

Mọi file mà API trả ra đều đi qua `ExportResults.ExportAsync` / `SendExport`, rồi đến `ExportSecurityPipeline`. Kiểm thử kiến trúc `ExportArchitectureTests` bảo đảm không có lối tắt. Thứ tự các bước:

1. **Kiểm tra yêu cầu.** Mã phân hệ, mã loại tài liệu và tên tệp phải hợp lệ.
2. **Xác định người thực hiện.**
   - Người dùng đăng nhập.
   - Hoặc **SYSTEM**: job nền chạy qua `SystemActor`. Gọi `ExportActorContext.DescribeSystemRun(...)` để mô tả lượt chạy.
   - Hoặc người dùng **qua liên kết có ký**.
3. **Phân loại** tài liệu, theo thứ tự ưu tiên:
   1. quy tắc của doanh nghiệp cho đúng loại tài liệu;
   2. quy tắc hệ thống cho loại đó;
   3. mức do phân hệ truyền vào;
   4. quy tắc của doanh nghiệp cho cả phân hệ;
   5. quy tắc hệ thống cho cả phân hệ;
   6. INTERNAL.
4. **Đánh giá chính sách**, theo vai trò hiệu lực hôm nay, phân hệ, loại tài liệu, mức bảo mật, định dạng và mục đích:
   - Quy tắc của doanh nghiệp được xét trước quy tắc hệ thống.
   - Quy tắc cụ thể hơn thắng. Nếu cùng mức cụ thể thì **DENY thắng**.
   - REQUIRE_MFA và REQUIRE_APPROVAL **cộng dồn**.
   - Giới hạn (MAX_ROWS, MAX_FILE_SIZE) lấy quy tắc cụ thể nhất; nếu cùng mức thì lấy giá trị nhỏ hơn.
5. **Áp dụng kết quả đánh giá:**

   | Tình huống | Phản hồi |
   |---|---|
   | Bị chặn | 403 `EXPORT_DENIED` |
   | Doanh nghiệp bật "Xuất dữ liệu phải xác nhận lại danh tính" | 403 `STEP_UP_REQUIRED` (cũng áp dụng trong pipeline) |
   | Vượt số dòng | 422 `EXPORT_TOO_MANY_ROWS`, kiểm tra **trước khi tạo file** |
   | Chưa xác thực 2 lớp gần đây | 422 `EXPORT_MFA_REQUIRED` |
   | Cần phê duyệt | 422 `EXPORT_APPROVAL_REQUIRED` |
   | Vượt dung lượng | 422 `EXPORT_TOO_LARGE`, kiểm tra trên **tệp thực sự giao** |

   - Về xác thực 2 lớp: chỉ chấp nhận yếu tố thứ hai trong 5 phút gần nhất (TOTP, passkey, mã e-mail hoặc mã khôi phục). Mật khẩu không được tính.
   - Về phê duyệt: yêu cầu được tạo qua **workflow engine** (loại chứng từ `EXPORT_REQUEST`, mặc định một bước "Ban lãnh đạo"). Phản hồi kèm `approvalRequestId`, `requestNo` và `status`. Bấm xuất lại khi yêu cầu đang chờ thì không tạo yêu cầu mới.
6. **Tạo file.**
   - Nếu tạo file lỗi: ghi nhật ký FAILED (mã lỗi của phân hệ hoặc `PRODUCE_FAILED`), rồi ném lại lỗi gốc.
7. **Gắn watermark**: gọi `IWatermarkService.ResolveAsync`, rồi `ApplyDetailed` nếu quyết định là có gắn.
   - Nhật ký chỉ ghi "có watermark" khi dấu **thực sự được gắn**.
   - Ghi chú của watermark được lưu vào nhật ký.
   - Nếu gắn watermark lỗi: ghi FAILED `WATERMARK_FAILED` và không giao file.
8. **Tệp kèm (sidecar).**
   - Định dạng thường: tệp được nén `.zip` cùng tệp kèm.
   - **IFC và xem trước: giao nguyên tệp.** Trình xem IFC trong ứng dụng tải từ cùng URL. Manifest được ghi vào nhật ký xuất (tên, kích thước, SHA-256 và tối đa 300 ký tự nội dung văn bản), không nén kèm.
   - CSV không có tệp kèm thì giữ nguyên là CSV.
9. **Ghi nhật ký SUCCESS** kèm SHA-256 và quy tắc đã quyết định (phê duyệt, MFA, dung lượng hoặc số dòng).
   - Ghi sự kiện bảo mật `DATA_EXPORT` và kiểm tra khối lượng bất thường. Bỏ qua bước này với SYSTEM và với endpoint đã tự ghi qua `ExportGuard`.
   - Nếu "Audit Tracking" của watermark tắt, chỉ bỏ ghi các lượt **xem trước** thành công. Xuất, tải, in, bị từ chối và lỗi **luôn** được ghi.

Một số lưu ý:

- **SYSTEM** không thể xác thực 2 lớp hay xin phê duyệt. Khi chính sách yêu cầu, lượt chạy bị từ chối với `SYSTEM_CANNOT_CONFIRM`.
- **Không gọi pipeline bên trong một transaction.** Nếu buộc phải gọi, bản ghi nhật ký dùng kết nối riêng nên vẫn được giữ lại.

## 3. Phê duyệt xuất

- Quy trình: mỗi yêu cầu là một chứng từ `EXPORT_REQUEST`. Người duyệt xử lý trong **Phê duyệt** như mọi chứng từ khác. Có thể đổi quy trình ở Hệ thống → Quy trình duyệt.
- Khi được duyệt:
  - người yêu cầu nhận thông báo (khóa chống trùng);
  - được xuất **đúng một lần**, **đúng phạm vi** (cùng người, phân hệ, loại, định dạng, mục đích, đối tượng, mã tài liệu, dự án và mức bảo mật) trong `Security:Export:ApprovalGrantHours` giờ (mặc định 24);
  - tên tệp không thuộc phạm vi, vì tên thường chứa thời điểm xuất.
- Lượt dùng quyền được nhận nguyên tử (`UPDLOCK, READPAST`). Nếu tạo file lỗi, quyền được trả lại.
- Khi bị từ chối, trả lại hoặc hủy: yêu cầu đóng lại. Lần xuất sau tạo yêu cầu mới.

## 4. Liên kết tải có ký (không có URL file công khai)

- `DownloadTokenService.Issue(resource, key, minutes)` tạo liên kết `/api/files/signed/{token}`:
  - token là HMAC-SHA256, gắn với tenant, công ty, người dùng, tài nguyên và khóa;
  - thời hạn 1–60 phút, mặc định `Security:Export:DownloadTokenMinutes` = 10;
  - khóa ký là `Security:Export:DownloadTokenKey`. Nếu để trống, khóa được suy ra từ khóa JWT.
- Khi tải, hệ thống kiểm tra lại người dùng: còn hoạt động, không bị khóa, còn thuộc công ty.
  - Sau đó request chạy **dưới quyền hiện tại** của người đó.
  - Handler `ISignedDownloadHandler` kiểm tra quyền và tạo file **qua pipeline**.
- Token sai, hết hạn hoặc của người khác đều trả 404.
- Phản hồi có `no-store` và `Referrer-Policy: no-referrer`.

## 5. Màn hình

### Bảo mật → Chính sách xuất tài liệu (`/security/export-policies`, quyền `sec.export.manage`)

- **Tab Quy tắc xuất**
  - Thêm, sửa, xóa quy tắc: hành động, vai trò, phân hệ, loại tài liệu, mức bảo mật, định dạng, mục đích, giới hạn, ghi chú, bật/tắt.
  - Mỗi lần lưu tạo **phiên bản mới**. Có nút Lịch sử để xem ảnh chụp từng phiên bản.
  - Có kiểm tra đồng thời bằng rowversion (409 khi người khác vừa sửa).
- **Tab Phân loại tài liệu**
  - Mức bảo mật theo phân hệ, hoặc theo phân hệ và loại tài liệu.
  - Form gợi ý mức đề xuất lấy từ danh mục xuất (`ExportCatalog`).
- Quy tắc **Hệ thống** do đơn vị vận hành CONBASE đặt, có `TenantId` NULL. Doanh nghiệp chỉ xem, không sửa được.

### Bảo mật → Lịch sử xuất tài liệu (`/security/export-log`, quyền `sec.export.audit`)

- Bộ lọc: ngày theo giờ Việt Nam, phân hệ, loại tài liệu, định dạng, mức bảo mật, kết quả và ô tìm kiếm (tệp, mã, người, IP).
- Thống kê: số lượt, thành công, bị từ chối/lỗi, chờ duyệt, có watermark, biểu đồ theo ngày, phân bố theo phân hệ, theo mức bảo mật và người xuất nhiều nhất.
- Bảng nhật ký và hộp thoại chi tiết.
- Xuất nhật ký ra **Excel hoặc CSV qua chính pipeline**:
  - loại `SECURITY / EXPORT_AUDIT_LOG`, luôn ở mức Mật;
  - tối đa 50.000 dòng;
  - CSV hiện cảnh báo trước khi tải.
- **Tab Yêu cầu phê duyệt**: người có quyền xem tất cả, người khác chỉ xem yêu cầu của mình.

### Trên mọi nút "Xuất / Tải" (`http.download`)

| Mã lỗi | Giao diện xử lý |
|---|---|
| `EXPORT_MFA_REQUIRED` | Mở hộp thoại nhập **mã ứng dụng xác thực** (không cho dùng mật khẩu), rồi thử lại một lần |
| `EXPORT_APPROVAL_REQUIRED` | Hiện thông báo "Đã gửi yêu cầu phê duyệt" kèm số yêu cầu; không báo lỗi trùng |
| Các lỗi `EXPORT_*` khác | Hiện thông điệp của máy chủ |

- Nút nào truyền `scope` (phân hệ, loại, định dạng) thì giao diện gọi `/preflight` trước. Nếu máy chủ trả về cảnh báo (ví dụ CSV tài liệu Mật không gắn được watermark), người dùng phải xác nhận rồi mới tải.

## 6. Ví dụ cấu hình

| Mục tiêu | Quy tắc |
|---|---|
| Không ai được xuất CSV tài liệu Tuyệt mật | DENY · mức Tuyệt mật · định dạng CSV |
| Kế toán xuất sổ cái phải xác thực 2 lớp | REQUIRE_MFA · vai trò Kế toán · phân hệ FINANCE |
| Danh sách đối tác phải được Ban lãnh đạo duyệt | REQUIRE_APPROVAL · PARTNER · PARTNER_LIST |
| Báo cáo tối đa 20.000 dòng | MAX_ROWS 20000 · REPORT |
| Vai trò Chỉ xem không xuất được, trừ CSV | DENY · vai trò VIEWER, rồi thêm ALLOW · vai trò VIEWER · CSV (cụ thể hơn nên thắng) |

Watermark chỉ giúp truy nguồn, **không ngăn** được chụp màn hình, chép tay hay chụp bằng thiết bị khác.

## Ghi chú để gộp vào tài liệu chung

### → docs/03 (bảng dữ liệu) – V091, 5 bảng mới trong schema `sec`, thêm 1 cột

| Bảng | Mục đích |
|---|---|
| `sec.DocumentClassificationRule` | Quy tắc phân loại (TenantId NULL = cấp hệ thống) theo Module và DocumentType (NULL = cả phân hệ) → PUBLIC/INTERNAL/CONFIDENTIAL/HIGHLY_CONFIDENTIAL. Có VersionNo, IsActive, IsDeleted, RowVersion. Unique (TenantId, Module, DocumentType) khi chưa xóa. |
| `sec.ExportPolicy` | Quy tắc xuất: PolicyAction (ALLOW, DENY, REQUIRE_MFA, REQUIRE_APPROVAL, MAX_ROWS, MAX_FILE_SIZE), RoleId (FK core.Role), Module, DocumentType, Classification, ExportFormat, Purpose, LimitValue (CHECK: > 0 với giới hạn, NULL với hành động khác), VersionNo, RowVersion. |
| `sec.ExportPolicyChange` | Lịch sử phiên bản của hai bảng trên: EntityType CLASSIFICATION/POLICY, VersionNo, ChangeType CREATE/UPDATE/DELETE, SnapshotJson, ChangedBy, ChangedAt. |
| `sec.ExportApprovalRequest` | Yêu cầu phê duyệt xuất: RequestNo (YCX-…, unique theo tenant), Fingerprint SHA-256 của phạm vi, phạm vi xuất, Status (PENDING, APPROVED, REJECTED, RETURNED, CANCELLED), WorkflowInstanceId, DecidedAt, ExpiresAt, UsedAt, UsedAuditId. |
| `sec.ExportAuditLog` | Nhật ký xuất **chỉ thêm**. `conbase_runtime` bị DENY UPDATE/DELETE. Ghi người thực hiện (USER/SYSTEM), phân hệ, loại, định dạng, mục đích, mức bảo mật, tên tệp, mã/đối tượng, Result (SUCCESS, DENIED, FAILED, PENDING_APPROVAL), ReasonCode, chính sách và phiên bản, watermark (chính sách, phiên bản, template), Watermarked, số dòng, kích thước, SHA-256, yêu cầu duyệt, ghi chú, IP, UA, thiết bị, phiên, correlation id. Không lưu nội dung. |
| `sec.UserSession.StepUpMethod` (cột mới) | Cách xác nhận lại gần nhất (PASSWORD, TOTP…), dùng để phân biệt yếu tố thứ hai. |

Loại chứng từ workflow mới: `EXPORT_REQUEST`. Quy trình mặc định "Phê duyệt xuất tài liệu" được seed khi khởi động.

### → docs/05 (bảo mật, RBAC)

- Quyền mới:
  - `sec.export.audit`: xem, thống kê và xuất nhật ký xuất; xem mọi yêu cầu phê duyệt xuất.
  - `sec.export.manage`: quản lý phân loại và quy tắc xuất.
- Tenant/công ty luôn lấy từ `ICurrentUser`. Quy tắc và nhật ký của doanh nghiệp khác trả 404 hoặc không hiển thị.
- Yếu tố thứ hai cho REQUIRE_MFA gồm TOTP, passkey, mã e-mail hoặc mã khôi phục trong 5 phút. Mật khẩu hay thiết bị đã ghi nhớ không được tính.
- Pipeline cũng áp dụng cờ "Xuất dữ liệu phải xác nhận lại danh tính" (STEP_UP_REQUIRED) và ghi `DATA_EXPORT`, trừ khi endpoint đã tự ghi qua `ExportGuard`.
- Liên kết tải có ký:
  - HMAC, 1–60 phút, gắn với người dùng, tenant, công ty, tài nguyên và khóa;
  - kiểm tra lại quyền khi tải;
  - token sai trả 404;
  - không bao giờ có URL file công khai.
- Không ghi token, mã OTP hay nội dung tài liệu vào log hoặc nhật ký.

### → docs/06 (API) – tiền tố `/api/security/exports`

| Method | Đường dẫn | Quyền | Ghi chú |
|---|---|---|---|
| GET | `preflight?module=&documentType=&format=&purpose=` | đăng nhập | allowed, classification, requiresMfa, mfaSatisfied, requiresApproval, warning, maxRows, maxFileSize, denyMessage |
| GET | `catalog` | manage hoặc audit | phân hệ và loại (ExportCatalog cộng mã đã gặp), points, formats, purposes, classifications, actions, roles của tenant |
| GET/POST | `classifications` | manage | |
| PUT/DELETE | `classifications/{id}` (DELETE `?rowVersion=`) | manage | 409 khi trùng hoặc xung đột phiên bản |
| GET | `classifications/{id}/history` | manage | |
| GET/POST | `policies` | manage | |
| PUT/DELETE | `policies/{id}` (DELETE `?rowVersion=`) | manage | |
| GET | `policies/{id}/history` | manage | |
| GET | `audit` (from, to, userId, module, documentType, format, classification, result, purpose, search, page, pageSize) | audit | ngày theo giờ VN |
| GET | `audit/stats` (cùng bộ lọc) | audit | |
| GET | `audit/export?format=xlsx\|csv` (cùng bộ lọc) | audit | đi qua pipeline, tối đa 50.000 dòng |
| GET | `approvals?box=mine\|all` | đăng nhập / audit cho `all` | |
| GET | `/api/files/signed/{token}` | token (ẩn danh) | 404 khi token không hợp lệ |

Mã lỗi chung của mọi endpoint xuất:

| Mã | HTTP | Ghi chú |
|---|---|---|
| `EXPORT_DENIED` | 403 | |
| `EXPORT_MFA_REQUIRED` | 422 | |
| `EXPORT_APPROVAL_REQUIRED` | 422 | details: approvalRequestId, requestNo, status |
| `EXPORT_TOO_MANY_ROWS` | 422 | |
| `EXPORT_TOO_LARGE` | 422 | |
| `STEP_UP_REQUIRED` | 403 | |

Header của mọi file trả ra: `X-Export-Audit-Id`, `X-Export-Watermarked`, `X-Export-Classification`, `X-Export-Notes`, `Cache-Control: private, no-store`.

### → docs/07 (màn hình)

- Nhóm menu mới **Bảo mật**, gồm 3 mục:
  - Lịch sử xuất tài liệu (`/security/export-log`);
  - Chính sách xuất tài liệu (`/security/export-policies`);
  - Watermark (`/settings/security/watermark`).
- Nhóm "Hệ thống" đã đủ 10 mục nên không thêm vào đó.
- Hộp thoại toàn cục:
  - xác thực 2 lớp trước khi xuất;
  - "Đã gửi yêu cầu phê duyệt xuất tài liệu";
  - "Lưu ý trước khi xuất" (cảnh báo CSV).
- Các màn hình hiển thị đầy đủ trên điện thoại: bảng chuyển thành thẻ, form dạng bottom sheet.

### → docs/08 (triển khai, rollback, giới hạn)

- Migration `V091__export_security.sql` chạy lại được nhiều lần (idempotent).
- Rollback `database/rollback/V091__export_security.down.sql`:
  - **THROW 50091** nếu còn dữ liệu trong 5 bảng;
  - nếu không còn dữ liệu: xóa 5 bảng và cột `StepUpMethod`.
- Đã kiểm thử trên bản sao `Conbase_RB6` của `Conbase_A6`, các bước đều đúng: chạy lại up → down bị chặn khi có dữ liệu → dọn dữ liệu → down → chạy lại down → up.
- Cấu hình `Security:Export`:

  | Khóa | Mặc định | Ghi chú |
  |---|---|---|
  | `ApprovalGrantHours` | 24 | |
  | `DownloadTokenMinutes` | 10 | |
  | `DownloadTokenKey` | rỗng | Rỗng thì suy ra từ `Jwt:SigningKey`. Nên đặt riêng ở môi trường production và xoay vòng định kỳ |

- Giới hạn đã biết:
  - Pipeline làm việc trên toàn bộ file trong bộ nhớ.
  - SYSTEM không thể đáp ứng yêu cầu MFA hay phê duyệt.
  - Phạm vi phê duyệt không gồm tên tệp.
  - Watermark không ngăn được chụp màn hình.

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

Đã gộp vào 03/05/06/07/08.

# 12. Bảo mật doanh nghiệp & Zero Trust

Tài liệu này là báo cáo kiểm toán bảo mật (trước/sau khắc phục), kiến trúc bảo mật, hướng dẫn triển khai, sao lưu – phục hồi và ứng phó sự cố của CONBASE.
Kiểm toán thực hiện trên mã nguồn và cơ sở dữ liệu môi trường phát triển (không tấn công hệ thống production hay hạ tầng bên thứ ba).

## 1. Phạm vi & phương pháp (Phase 0)

- Đọc mã: xác thực (`AuthService`, `TokenService`, `Program.cs`, middleware), phân quyền (`AuthorizationService`, data scope), toàn bộ repository Dapper (≈150 chỗ SQL có nội suy), upload/download, gọi HTTP ra ngoài, background job, AI Gateway/AI OS, web (lưu token, chuyển hướng, render HTML).
- Kiểm tra CSDL: schema `core` (AppUser, RefreshToken, LoginLog, AuditLog), tài khoản `conbase_report_reader`, cách chạy migration.
- Công cụ: `dotnet list package --vulnerable --include-transitive`, `npm audit --omit=dev`, rà soát mã thủ công theo OWASP ASVS/API Top 10.
- Mức độ: Critical · High · Medium · Low · Informational.

## 2. Cơ chế bảo mật đã có (giữ nguyên, không làm trùng)

| Cơ chế | Hiện trạng |
|---|---|
| Băm mật khẩu | PBKDF2-SHA256 210 000 vòng, salt riêng, so sánh hằng thời gian |
| Access token | JWT HS256, 15 phút; kiểm tra issuer, audience, chữ ký, hạn; security stamp kiểm lại theo DB mỗi request (khóa/đổi mật khẩu → token chết ngay) |
| Refresh token | Ngẫu nhiên 384 bit, lưu SHA-256, xoay vòng mỗi lần dùng, phát hiện tái sử dụng → thu hồi cả họ token |
| Khóa tài khoản | 5 lần sai → khóa tạm 15 phút (không vĩnh viễn) |
| Phân quyền | `[Authorize]` mặc định; quyền + phạm vi dữ liệu (công ty/chi nhánh/dự án) đọc từ DB; `X-Company-Id` kiểm tra theo `core.UserCompany` |
| Đa doanh nghiệp | TenantId lấy từ token, không nhận từ client; repository lọc TenantId (+ CompanyId) |
| SQL | Dapper tham số hóa; SQL động chỉ từ hằng/whitelist; báo cáo chạy `EXECUTE AS conbase_report_reader` chỉ SELECT view |
| Tệp | Khóa lưu trữ do máy chủ sinh, whitelist phần mở rộng + magic bytes, tải về luôn `attachment`, kiểm tra quyền phía máy chủ |
| AI | AI không truy cập DB; công cụ allowlist; chạy theo quyền người yêu cầu; thao tác nhạy cảm cần người xác nhận |
| Cổng chủ đầu tư | `ClientIsolationGate` chặn mọi API nội bộ cho tài khoản CLIENT |

## 3. Phát hiện trước khắc phục

| Mã | Mức | Hạng mục | Phát hiện |
|---|---|---|---|
| AZ-1 | **High** | Phân quyền (BFLA) | Người có `core.user.manage` đặt lại mật khẩu / khóa / sửa tài khoản **quản trị doanh nghiệp** → chiếm quyền quản trị; tự sửa danh sách công ty của mình để mở rộng phạm vi |
| AZ-2 | **High** | Leo thang đặc quyền | Người có `core.role.manage` tự gán vai trò cho chính mình, thêm vào vai trò mọi quyền kể cả quyền mình không có, cấp phạm vi TENANT dù chỉ có quyền ở phạm vi hẹp |
| NET-1 | **High** | SSRF | Quản trị doanh nghiệp đặt địa chỉ nhà cung cấp AI / HrOnline trỏ vào mạng nội bộ, 169.254.169.254 (metadata cloud), `http://localhost:*`; nút *Thử kết nối* lộ mã HTTP → dò cổng nội bộ; HrOnline còn nhập dữ liệu trả về |
| NET-2 | Medium | SSRF | HttpClient theo chuyển hướng (302) → vượt qua kiểm tra URL |
| NET-3 | Medium | Lộ khóa API | Đổi địa chỉ máy chủ mà giữ khóa API đã lưu → khóa được gửi tới máy chủ mới |
| NET-4 | Low | DoS | Đọc phản hồi ra ngoài không giới hạn kích thước |
| AZ-3 | Medium | Confused deputy | Lượt chạy AI agent dùng quyền của danh tính agent; xem lượt chạy (đầu vào/đầu ra công cụ) chỉ lọc TenantId, không lọc công ty/dự án |
| AZ-4 | Medium | Phân quyền phê duyệt | Ủy quyền / chuyển phê duyệt cho bất kỳ người dùng nội bộ, không kiểm tra công ty hay quyền phê duyệt |
| AZ-5 | Medium | Tài liệu hạn chế | Phân tích hợp đồng bằng AI đọc tài liệu RESTRICTED đính kèm hợp đồng mà không kiểm tra quyền đọc tài liệu |
| AZ-6 | Low | Toàn vẹn | Gắn tài liệu vào đối tượng của công ty/dự án khác chỉ kiểm tra tenant |
| AZ-7 | Low | Mass assignment | `DepartmentId` của người dùng không kiểm tra tenant; quyền gán vai trò đã xóa mềm vẫn hiệu lực; quyền truy cập tài liệu bỏ qua thời hạn hiệu lực |
| AZ-8 | Low | Đa node | Bộ nhớ đệm phân quyền theo tiến trình: thu hồi quyền có hiệu lực trên node khác sau tối đa 60 giây |
| AU-1 | Medium | Liệt kê tài khoản | Tài khoản không tồn tại trả lời ngay (không băm) → phân biệt bằng thời gian; thông báo "tài khoản bị khóa/ngừng hoạt động" trả về trước khi kiểm mật khẩu |
| AU-2 | Medium | Thu hồi phiên | Đăng xuất / thu hồi phiên chỉ hủy refresh token; access token vẫn dùng được tới 15 phút |
| AU-3 | Medium | Lưu token | Refresh token nằm trong `sessionStorage` và trong JSON phản hồi → script XSS đọc được |
| AU-4 | Medium | Danh tính | Không có MFA, passkey, quên mật khẩu tự phục vụ, quản lý thiết bị/phiên, phát hiện đăng nhập bất thường |
| AU-5 | Medium | Giới hạn tần suất | Giới hạn theo `RemoteIpAddress`; sau reverse proxy mọi người dùng chung một IP (chưa cấu hình forwarded headers) |
| AU-6 | Low | JWT | Chưa ghim thuật toán (`ValidAlgorithms`) |
| CFG-1 | Medium | Quản lý khóa | Khóa mã hóa bí mật (khóa API, chuỗi bí mật tích hợp) dẫn xuất từ khóa ký JWT nếu thiếu `Security:SecretKey` |
| CFG-2 | Medium | CSDL | Một chuỗi kết nối cho cả migration và runtime → runtime có quyền DDL; dev dùng `sa` |
| CFG-3 | Medium | Header | Thiếu Content-Security-Policy, HSTS, Permissions-Policy, Cross-Origin-Opener-Policy |
| CFG-4 | Low | Cấu hình | `appsettings.Development.json` chứa mật khẩu/khóa môi trường dev (chỉ dev; production phải dùng secret store) |
| FILE-1 | Low | Upload | `.webp` chỉ kiểm `RIFF` (mọi tệp RIFF lọt qua) |
| FILE-2 | Low | DoS | Đọc docx/xlsx hợp đồng, BOQ không giới hạn dung lượng giải nén (zip bomb) |
| FILE-3 | Low | E-mail | E-mail gửi dạng HTML trong khi nội dung là văn bản chứa dữ liệu người dùng → chèn HTML |
| FILE-4 | Low | Upload | BIM lưu tên tệp gốc chưa làm sạch (chỉ hiển thị) |
| FILE-5 | Info | Lưu trữ | `Storage:RootPath` tương đối, nằm trong thư mục ứng dụng |
| SQL-1 | Low | Truy vấn | Một truy vấn LIKE dùng `ESCAPE '\'` cùng cơ chế escape bằng ngoặc vuông → tìm kiếm sai (không injection) |
| SQL-2 | Info | Truy vấn | `page` rất lớn làm tràn số OFFSET → lỗi 500 |
| DEP-1 | High | Thư viện web | `react-router` / `react-router-dom` 6.x: open redirect, ReDoS (GHSA-wrjc-x8rr-h8h6, GHSA-x8j4-g9rr-8j87 …) |
| DEP-2 | Info | Thư viện test | Dự án test kéo `System.Net.Http` 4.3.0, `System.Text.RegularExpressions` 4.3.0 (High) – chỉ ở dự án kiểm thử |
| PUB-1 | Low | Liệt kê | Đăng ký nhà cung cấp công khai tiết lộ mã doanh nghiệp tồn tại / mã số thuế đang chờ duyệt |

**Không phát hiện:** SQL injection khai thác được; IDOR/BOLA chéo doanh nghiệp (đã lấy mẫu > 30 luồng đọc/sửa/xóa theo id); token trong URL; `dangerouslySetInnerHTML`; source map trên bản build; lưu mật khẩu dạng có thể giải mã.

## 4. Sau khắc phục – Phase 1

| Mã | Trạng thái | Biện pháp | Kiểm chứng |
|---|---|---|---|
| AZ-1 | **Đã sửa** | Chỉ quản trị doanh nghiệp được sửa/khóa/đặt lại mật khẩu tài khoản quản trị doanh nghiệp; không tự sửa danh sách công ty của mình; phòng ban phải thuộc tenant và công ty của người dùng | `SecurityHardeningTests.A_user_manager_cannot_take_over_…` |
| AZ-2 | **Đã sửa** | Không tự gán vai trò; chỉ cấp quyền mình đang có (khi tạo/sửa vai trò, gán hoặc thu hồi vai trò); quản lý vai trò cần phạm vi TENANT; vai trò đã xóa mềm không còn cấp quyền | `…A_role_manager_cannot_grant_…`, `…Permissions_of_a_deleted_role_…` |
| NET-1 | **Đã sửa** | `OutboundPolicy` kiểm tra khi lưu (https, không thông tin đăng nhập/tham số, không IP/tên nội bộ); `OutboundGuard` kiểm tra địa chỉ **sau khi phân giải DNS** tại thời điểm kết nối (chống DNS rebinding) | `…Internal_or_unsafe_provider_addresses_are_refused` (12 trường hợp × AI + HrOnline), `SecurityPolicyTests` |
| NET-2 | **Đã sửa** | HttpClient AI/HrOnline không theo chuyển hướng, không cookie | cấu hình `OutboundGuard.Handler` |
| NET-3 | **Đã sửa** | Khóa API gắn với scheme+host+port; đổi máy chủ phải nhập lại khóa | `…A_stored_key_is_never_sent_to_a_new_host…` |
| NET-4 | **Đã sửa** | Giới hạn phản hồi `Security:Outbound:MaxResponseBytes` (mặc định 16 MB) | cấu hình |
| AZ-3 | **Đã sửa** | Danh sách/chi tiết/hủy/phản hồi lượt chạy AI lọc theo công ty hiện hành và phạm vi dự án của người xem | `AiOsTests` (không hồi quy) |
| AZ-4 | **Đã sửa** | Ủy quyền (theo kỳ và theo từng việc) chỉ cho người cùng công ty với chứng từ/người ủy quyền | `…Approval_delegation_stays_inside_the_company` |
| AZ-5 | **Đã sửa** | Phân tích hợp đồng kiểm tra quyền đọc tài liệu (mức bảo mật, phạm vi) trước khi mở tệp – như đấu thầu/BOQ | `ContractIntelligenceTests.A_restricted_contract_file_cannot_be_read_…` |
| AZ-7 | **Đã sửa** | Quyền truy cập tài liệu theo vai trò tôn trọng hiệu lực phân quyền và vai trò đã xóa | xem AZ-2 |
| AU-1 | **Đã sửa** | Luôn băm PBKDF2 (kể cả tài khoản không tồn tại); trạng thái khóa/ngừng chỉ báo cho người nhập đúng mật khẩu | `…Login_answers_do_not_reveal_…`, `AuthTests` |
| AU-5 | **Đã sửa** | `Security:ForwardedHeaders:KnownProxies` – chỉ tin X-Forwarded-* từ proxy đã khai báo | cấu hình |
| AU-6 | **Đã sửa** | Ghim HS256, bắt buộc chữ ký và hạn token | cấu hình JWT |
| CFG-1 | Giảm thiểu | Cảnh báo khi khởi động nếu thiếu `Security:SecretKey` (ngoài Development). Không tự đổi khóa vì sẽ làm hỏng bí mật đã mã hóa – xem quy trình xoay khóa §8 | log khởi động |
| CFG-3 | **Đã sửa** | CSP chặt (`script-src 'self' 'wasm-unsafe-eval'`, `frame-ancestors 'none'`, `object-src 'none'`), HSTS (HTTPS), Permissions-Policy, COOP/CORP, `Cache-Control: no-store` cho API – đặt cả trên phản hồi lỗi/401 | `…Responses_carry_the_security_headers`; E2E smoke/BIM chạy trên SPA build với CSP thật |
| FILE-1 | **Đã sửa** | `.webp` phải có `WEBP` tại offset 8 | `…A_riff_file_that_is_not_webp_is_refused` |
| FILE-2 | **Đã sửa** | `ZipGuard`: ≤ 2 000 thành phần, ≤ 100 MB giải nén, tỷ lệ nén ≤ 200:1 trước khi Open XML SDK đọc docx/xlsx | `SecurityPolicyTests.Zip_guard_…` |
| FILE-3 | **Đã sửa** | E-mail gửi dạng văn bản thuần | – |
| FILE-4 | **Đã sửa** | Tên tệp IFC được làm sạch như upload tài liệu | – |
| SQL-1, SQL-2 | **Đã sửa** | Bỏ `ESCAPE '\'` sai; giới hạn `page` ≤ 1 000 000; regex định danh báo cáo dùng `\z` | `SecurityPolicyTests` |
| DEP-1 | **Đã sửa** | `react-router-dom` 6.30 → 7.18.7 (`npm audit --omit=dev`: 0 lỗ hổng); typecheck, 169 test Vitest, build và E2E đạt | – |
| DEP-2 | **Đã sửa** | Ghim `System.Net.Http` 4.3.4, `System.Text.RegularExpressions` 4.3.1 trong dự án test (`dotnet list package --vulnerable`: 0) | – |

Kết quả kiểm thử sau Phase 1: **427/427** test backend, 169 test Vitest, E2E smoke, BIM, platform, AI OS, Studio Insights đạt.

### Còn lại cho các phase sau

| Mã | Kế hoạch |
|---|---|
| AU-2, AU-3, AU-4 | Phase 2: claim `sid` + thu hồi phiên tức thì, refresh token trong cookie HttpOnly, MFA (TOTP, OTP e-mail, mã khôi phục), passkey, QR login, quên mật khẩu, quản lý thiết bị/phiên. Lược đồ dự thảo: `database/drafts/V026__security_identity.sql` (chưa áp dụng) |
| CFG-2 | Phase 3: tách chuỗi kết nối migration/runtime, script tài khoản quyền tối thiểu |
| AZ-6, AZ-8, PUB-1, FILE-5 | Phase 3 (rủi ro thấp) |

## 5. Cấu hình bảo mật (appsettings)

| Khóa | Mặc định | Ý nghĩa |
|---|---|---|
| `Security:SecretKey` | (trống) | Base64 32 byte cho AES-256-GCM bí mật tích hợp. **Bắt buộc đặt riêng ở production** |
| `Security:Outbound:AllowPrivateNetworks` | `false` | Cài đặt on-premise có LLM/HR trong LAN mới bật |
| `Security:Outbound:AllowedHosts` | `[]` | Máy chủ nội bộ được phép (khớp chính xác), do người vận hành khai báo. Development khai báo `127.0.0.1` cho máy chủ giả trong E2E |
| `Security:Outbound:MaxResponseBytes` | 16 MB | Giới hạn phản hồi từ dịch vụ ngoài |
| `Security:ForwardedHeaders:KnownProxies` | `[]` | IP reverse proxy được tin cậy |

Ghi chú vận hành: danh sách chọn Quản lý dự án chỉ tải 200 người dùng đầu (giới hạn UX có từ trước, không phải lỗ hổng) – đưa vào backlog.

# 12. Bảo mật doanh nghiệp & Zero Trust

Tài liệu này là báo cáo kiểm toán bảo mật (trước/sau khắc phục), kiến trúc bảo mật, hướng dẫn triển khai, sao lưu – phục hồi và ứng phó sự cố của CONBASE.
Kiểm toán thực hiện trên mã nguồn và cơ sở dữ liệu môi trường phát triển (không tấn công hệ thống production hay hạ tầng bên thứ ba).

**Báo cáo cuối (Phase 5)** – trạng thái cuối của từng phát hiện, kết quả công cụ quét, kiểm thử cuối, rủi ro còn lại và việc cần phê duyệt: `16-security-final-report.md`.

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
| AU-2, AU-3, AU-4 | **Đã làm ở Phase 2** – xem mục 6 |
| CFG-2 | **Đã làm ở Phase 3** – xem mục 7.1 |
| AZ-6, AZ-8, PUB-1, FILE-5 | **Đã làm ở Phase 3** – xem mục 7.4–7.6 |

## 5. Cấu hình bảo mật (appsettings)

| Khóa | Mặc định | Ý nghĩa |
|---|---|---|
| `Security:SecretKey` | (trống) | Base64 32 byte cho AES-256-GCM bí mật tích hợp. **Bắt buộc đặt riêng ở production** |
| `Security:Outbound:AllowPrivateNetworks` | `false` | Cài đặt on-premise có LLM/HR trong LAN mới bật |
| `Security:Outbound:AllowedHosts` | `[]` | Máy chủ nội bộ được phép (khớp chính xác), do người vận hành khai báo. Development khai báo `127.0.0.1` cho máy chủ giả trong E2E |
| `Security:Outbound:MaxResponseBytes` | 16 MB | Giới hạn phản hồi từ dịch vụ ngoài |
| `Security:ForwardedHeaders:KnownProxies` | `[]` | IP reverse proxy được tin cậy |
| `Security:Identity:AppUrl` | (trống) | Địa chỉ web dùng trong liên kết đặt lại mật khẩu. Trống → chức năng quên mật khẩu không gửi email |
| `Security:Identity:TotpIssuer` | `CONBASE` | Tên hiển thị trong ứng dụng xác thực |
| `Security:Identity:QrLifetimeSeconds` / `QrMaxScans` / `QrStartsPerIpPer10Min` | 90 / 5 / 30 | Thời hạn mã QR (60–120 s), số lần quét tối đa, số mã QR mỗi IP trong 10 phút |
| `Security:Identity:StepUpMinutes` | 5 | Thời gian một lần xác nhận lại (step-up) còn hiệu lực |
| `Security:Identity:MfaChallengeMinutes` / `MfaMaxAttempts` | 5 / 5 | Thời hạn và số lần thử của bước xác thực 2 lớp khi đăng nhập |
| `Security:Identity:EmailOtpMinutes` / `EmailOtpMaxSends` / `EmailOtpResendSeconds` | 10 / 3 / 60 | OTP email: hiệu lực, số lần gửi, khoảng cách gửi lại |
| `Security:Identity:PasswordResetMinutes` / `PasswordResetPerHour` | 30 / 3 | Liên kết đặt lại mật khẩu |
| `Security:WebAuthn:RpId` / `RpName` / `Origins` | (trống) / `CONBASE` / `[]` | Passkey: tên miền RP và danh sách origin chính xác. **Trống = passkey tắt** (`PASSKEY_NOT_CONFIGURED`). Development: `localhost`, `http://localhost:5173`, `http://localhost:5080` |
| `Smtp:PickupDirectory` | (trống) | Development ghi email ra thư mục (`storage/mail`) thay vì gửi thật |
| `RateLimit:QrPollPerMinute` | 240 | Giới hạn thăm dò trạng thái QR mỗi IP |
| `Security:Identity:PermissionCacheSeconds` | 30 | TTL cache quyền theo node (5–300) – §7.6 |
| `Security:PreviousSecretKeys` / `Jwt:PreviousSigningKeys` | `[]` | Khóa cũ khi xoay khóa, chỉ giải mã/xác thực – §7.3 |
| `Database:MigrationConnectionString` / `Database:RuntimeUser` | (trống) | Tài khoản migration riêng và user runtime – §7.1 |
| `Security:Detection:*` | xem §8.4 | Ngưỡng phát hiện bất thường (chỉ cảnh báo, không tự chặn) |

Ghi chú vận hành: danh sách chọn Quản lý dự án chỉ tải 200 người dùng đầu (giới hạn UX có từ trước, không phải lỗ hổng) – đưa vào backlog.


## 6. Phase 2 – Danh tính, phiên, MFA, passkey, QR login

### 6.1 Kiến trúc

```
Trình duyệt (web)                       API (.NET 8)                                   SQL Server (sec.*)
 access token: chỉ trong bộ nhớ  ──►  JWT HS256 {uid,tid,sid,sst} ─► OnTokenValidated:   sec.UserSession (= họ refresh token)
 refresh: cookie cb_rt HttpOnly,         stamp (15 s cache) + phiên sid còn hiệu lực      sec.UserDevice (cb_dev băm)
   SameSite=Strict, Path=/api/auth       ─► MfaEnrollmentGate                             sec.UserMfa (TOTP AES-GCM), RecoveryCode (băm)
 X-Conbase-Client: web                  AuthService → MfaService → SessionIssuer         sec.Passkey (chỉ khóa công khai)
 Web Locks: 1 lần xoay/lúc               PasskeyService (CBOR/COSE tự viết, ES256/RS256)  sec.AuthChallenge (MFA/OTP/WebAuthn/reset, băm)
                                         QrLoginService, PasswordResetService             sec.QrLoginRequest (mã + poll secret băm)
                                         SecurityCenterService, SecurityEvents            sec.TenantSecurityPolicy, SecurityEvent, SecurityAlert
```

* **Phiên = họ refresh token.** `sid` trong JWT; thu hồi phiên có hiệu lực ngay ở API (cache trạng thái 15 s, xóa cache khi thu hồi trên cùng máy chủ).
* **Cookie chỉ cho web.** Máy khách khác (mobile/API) vẫn nhận refresh token trong body. Cookie chỉ được đọc khi có header `X-Conbase-Client: web` – form chéo trang không gửi được header này (chống login CSRF / refresh CSRF).
* **Tái sử dụng refresh token đã xoay** → thu hồi cả họ + cảnh báo `TOKEN_REUSE` (HIGH). Web tuần tự hóa việc xoay giữa các tab bằng Web Locks nên không bị báo nhầm.
* **Luồng đăng nhập:** mật khẩu → danh sách IP → (đã bật 2 lớp: thiết bị tin cậy bỏ qua, ngược lại thử thách MFA 5 phút/5 lần) → (chính sách bắt buộc mà chưa bật: phiên “chỉ để thiết lập” – `MfaEnrollmentGate` chỉ mở `/api/auth/*`, `/api/security/me/*`, step-up, thông báo) → phiên.
* **Step-up:** thao tác nhạy cảm (bật/tắt TOTP, OTP email, tạo lại mã khôi phục, thêm/xóa passkey, lưu chính sách, đặt lại MFA người khác) cần xác nhận lại trong 5 phút (lần đăng nhập vừa xong được tính).
* **QR login:** desktop nhận `code` (đưa vào QR, dạng `/qr#c=…` – fragment không gửi lên máy chủ) + `pollSecret` (chỉ desktop giữ) + số khớp. Điện thoại đã đăng nhập quét → thấy IP/thiết bị → **phải chọn đúng số** (sai số = từ chối + cảnh báo HIGH). Lần poll lấy phiên tiêu thụ yêu cầu đúng một lần (`CONSUMED`). QR không chứa token; phiên được cấp cho người phê duyệt, đúng doanh nghiệp của họ.
  * **Điện thoại quét trong ứng dụng:** Menu → *Quét QR đăng nhập máy tính* (`/qr/scan`).
    * Trang này chỉ nhận liên kết `/qr#c=…` cùng origin với trang đang mở. Mã của domain giả mạo bị từ chối ngay trên máy, không gọi API.
    * Sau khi nhận mã, trang chuyển sang `/qr`. Bước chọn số và các kiểm tra phía máy chủ giữ nguyên.
    * Camera được giải phóng khi rời trang. Không lưu và không ghi log mã.
* **Passkey:** attestation `none`; kiểm tra rpIdHash, origin, type, challenge dùng một lần; bộ đếm chữ ký phát hiện nhân bản; đăng nhập không mật khẩu bắt buộc User Verification.

### 6.2 API mới

| Nhóm | Endpoint |
|---|---|
| Đăng nhập | `POST /api/auth/login` (trả `mfaRequired` + `mfaToken` khi cần), `mfa/verify`, `mfa/email`, `mfa/passkey-options`, `passkey/options`, `passkey/login`, `qr/start`, `qr/poll`, `qr/cancel`, `password/forgot`, `password/reset`; `refresh`/`logout` nhận cookie |
| Cá nhân (`/api/security/me/…`) | `overview`, `sessions` (GET, DELETE `{sid}`, POST `revoke-others`), `devices` (GET, DELETE, POST `{id}/untrust`), `login-history`, `events`, `alerts`, `totp/setup`, `totp/confirm`, DELETE `totp`, `email-otp/start`, `email-otp/confirm`, DELETE `email-otp`, `recovery-codes`, `passkeys` (GET, POST `options`, POST, DELETE) ; `POST /api/security/step-up` |
| QR (điện thoại) | `POST /api/security/qr/scan`, `qr/approve`, `qr/reject` |
| Quản trị | `GET/PUT /api/security/policy` (`sec.policy.manage`), `GET /api/security/users`, `POST users/{id}/reset-mfa`, `POST users/{id}/revoke-sessions` (`sec.incident.manage`; không tự thao tác trên chính mình; quản trị thường không tác động lên quản trị doanh nghiệp) |

Tenant luôn lấy từ token; `TenantId` client gửi trong chính sách bị bỏ qua.

### 6.3 Giao diện

* **Đăng nhập:** tab *Tài khoản & mật khẩu* / *Mã QR* / *Passkey*, bước xác thực 2 lớp (ứng dụng, email, passkey, mã khôi phục, “tin cậy thiết bị này”), *Quên mật khẩu* → `/forgot-password`, `/reset-password#t=…`.
* **Cài đặt → Bảo mật** (`/settings/security`, cổng NCC `/portal/security`, cổng CĐT `/client/security`): tổng quan, TOTP (QR + khóa chỉ hiển thị trong lúc thiết lập), OTP email, passkey, mã khôi phục (hiển thị một lần, phải xác nhận đã lưu), phiên & thiết bị, lịch sử đăng nhập, sự kiện, cảnh báo. Hộp thoại step-up tự hiện khi máy chủ trả `STEP_UP_REQUIRED`.
* **Phê duyệt QR trên điện thoại:** `/qr#c=…` – mã bị xóa khỏi thanh địa chỉ ngay khi đọc.
* **Quản trị → Chính sách bảo mật** (`/admin/security-policy`): chế độ MFA, nhóm bắt buộc, phương thức cho phép, thời hạn phiên/không hoạt động/số phiên, tin cậy thiết bị, độ dài mật khẩu, danh sách IP (phải chứa IP của người lưu); bảng trạng thái MFA người dùng với *Kết thúc phiên* / *Đặt lại 2 lớp*.
* Người dùng bị bắt buộc mà chưa bật 2 lớp được chuyển thẳng tới trang Bảo mật.

### 6.4 Migration & rollback

`database/migrations/V026__security_identity.sql` (10 bảng `sec.*`, không sửa bảng `core`). Rollback: `database/rollback/V026__security_identity.down.sql` – chỉ xóa các đối tượng `sec.*` của V026. Không có dữ liệu sản xuất nào bị chuyển đổi; người dùng hiện có giữ nguyên cách đăng nhập (chính sách mặc định: MFA tùy chọn). Token cũ không có `sid` vẫn được chấp nhận, phiên được tạo khi làm mới lần đầu.

### 6.5 Kiểm thử

| Lớp | Nội dung | Kết quả |
|---|---|---|
| Đơn vị (`IdentityCryptoTests`) | Vector RFC 6238, lệch đồng hồ, Base32, mã khôi phục, CBOR, client data, IP/CIDR, tên thiết bị, che email | 22 đạt |
| Tích hợp (`IdentityTests`, `QrLoginTests`, `PasskeyTests`) | TOTP + chống phát lại, giới hạn thử/khóa tạm, mã khôi phục dùng một lần, step-up, OTP email, thiết bị tin cậy, phiên/thu hồi, cookie web, cảnh báo tái sử dụng token, cổng bắt buộc MFA, chính sách cô lập tenant A/B, IP allowlist, số phiên tối đa, admin đặt lại MFA, đặt lại mật khẩu, sự kiện không chứa bí mật; QR: phát lại, dò mã, sai số, sai tenant, hết hạn, tranh chấp tiêu thụ, giới hạn quét, hủy; passkey: đăng ký/đăng nhập, sai origin, UV bắt buộc, nhân bản (bộ đếm), challenge dùng một lần | 28 đạt |
| Toàn bộ backend | | **478/478** |
| Vitest (`security.test.tsx`) | base64url, cookie mode + Web Locks, bước MFA, mã khôi phục, QR (quét → chọn số → đăng nhập), step-up rồi bật TOTP, khóa phương thức cuối, phiên, trang phê duyệt QR, chính sách + step-up, quyền thao tác người dùng | 15 đạt (tổng 184) |
| E2E (`e2e/security.e2e.cjs`, trình duyệt thật) | Cookie HttpOnly/SameSite=Strict, không có bí mật trong web storage, reload + tab thứ hai; TOTP; passkey (virtual authenticator); đăng nhập mật khẩu + TOTP; passkey không mật khẩu; điện thoại + mã khôi phục; QR sai số / đúng số / không dùng lại; đăng xuất thiết bị khác; cảnh báo; admin đặt lại MFA | Đạt; smoke, client-portal, platform E2E vẫn đạt |

Lỗi phát hiện nhờ E2E và đã sửa trước khi commit: client gửi `transports` của passkey sai kiểu; trang QR desktop chờ `APPROVED` trong khi máy chủ trả phiên kèm `CONSUMED`; trang phê duyệt QR không đọc mã mới khi chỉ đổi fragment; hộp thoại step-up (portal) kích hoạt submit của form chính sách bao ngoài.

### 6.6 Rủi ro còn lại (Phase 2)

| Rủi ro | Mức | Giảm thiểu / kế hoạch |
|---|---|---|
| Cache trạng thái phiên 15 s theo từng máy chủ: khi chạy nhiều instance, phiên bị thu hồi trên máy chủ khác có thể còn dùng tối đa 15 s | Thấp | Chấp nhận; nếu scale-out dùng cache phân tán (Redis) cho `sid:`/`stamp:` |
| Phiên web nay tồn tại qua các tab và sau khi đóng trình duyệt (cookie 14 ngày theo chính sách), trước đây kết thúc khi đóng tab | Thấp | Chính sách *Thời hạn tối đa* / *Không hoạt động* / *Số phiên tối đa*; người dùng tự đăng xuất thiết bị khác |
| OTP qua email phụ thuộc bảo mật hộp thư | Trung bình | Mặc định chỉ là phương án dự phòng; quản trị có thể tắt; khuyến nghị TOTP/passkey |
| Không xác minh attestation của passkey (chấp nhận mọi authenticator) | Thấp | Đủ cho doanh nghiệp không bắt buộc thiết bị cụ thể; có thể bổ sung danh sách AAGUID |
| Khóa AES (`Security:SecretKey`) mất → toàn bộ TOTP không giải mã được | Trung bình | Sao lưu khóa trong kho bí mật; người dùng vẫn dùng mã khôi phục/passkey; quản trị đặt lại MFA. **Phase 3:** vòng khóa + `--rotate-secrets` (mục 7.3) |
| `ExportRequiresStepUp` đã có trong lược đồ nhưng chưa áp dụng cho xuất dữ liệu | – | **Phase 3:** đã áp dụng ở máy chủ (mục 7.2) |

## 7. Phase 3 – Dữ liệu, bí mật, sao lưu, tệp, API, AI, phụ thuộc

### 7.1 Tài khoản CSDL quyền tối thiểu (CFG-2)

**Trước:** một chuỗi kết nối cho cả migration và runtime (môi trường dev dùng `sa`), nên ứng dụng có quyền DDL, GRANT và sửa/xóa nhật ký kiểm toán.

**Sau:** hai tài khoản tách biệt.

| Tài khoản | Cấu hình | Quyền |
|---|---|---|
| Migration (chủ lược đồ) | `Database:MigrationConnectionString` | `db_owner` **chỉ trên CSDL Conbase**. Chỉ dùng khi chạy `--migrate` hoặc AutoMigrate |
| Runtime (ứng dụng) | `Database:ConnectionString` + `Database:RuntimeUser` | Role `conbase_runtime` (V027): SELECT/INSERT/UPDATE/DELETE/EXECUTE và IMPERSONATE `conbase_report_reader`. Không có DDL, GRANT hay ALTER ROLE. **DENY** UPDATE/DELETE trên `core.AuditLog`, `core.LoginLog`, `sec.SecurityEvent`; DENY INSERT/UPDATE/DELETE trên `dbo.SchemaVersion` |

* Script tạo login: `database/security/create-runtime-login.sql` (sqlcmd, mật khẩu truyền qua biến, CHECK_POLICY=ON).
* Sau mỗi lần migrate, MigrationRunner map `RuntimeUser` vào role. Tên được kiểm tra bằng regex rồi đưa vào QUOTENAME.
* Khi khởi động, nếu tài khoản runtime là sysadmin hoặc db_owner, ứng dụng ghi **cảnh báo** chứ không dừng (không tự vô hiệu hóa hệ thống đang chạy).
* Bước triển khai: `dotnet Conbase.Api.dll --migrate` chạy migration bằng tài khoản migration rồi thoát. Sau đó khởi động API với `Database__AutoMigrate=false`.
* **Bộ test backend chạy ứng dụng bằng login ít quyền `conbase_test_app`**, nên mọi chức năng đã được chứng minh chạy được với quyền tối thiểu (§7.10).

### 7.2 Xuất dữ liệu cần xác nhận lại (`ExportRequiresStepUp`)

* `ExportGuard` (máy chủ) được gọi trước mọi xuất hàng loạt:
  * `GET /api/reports/{id}/export`
  * `POST /api/studio/reports/{id}/exports`
  * `GET /api/studio/exports/{id}/download`
  * `GET /api/partners/export`
  * `GET /api/projects/export`
* Khi chính sách tenant bật, phiên phải có step-up trong 5 phút; nếu không, API trả `403 STEP_UP_REQUIRED`. Mặc định là **tắt**, nên các luồng xuất hiện có không thay đổi.
* Web: `withStepUp()` cùng `GlobalStepUp` hiện hộp thoại nhập mật khẩu hoặc mã TOTP, rồi **thử lại đúng một lần**. Nếu người dùng hủy, thao tác không được thực hiện.
* Công tắc nằm ở *Quản trị → Chính sách bảo mật*.
* Tải tài liệu đơn lẻ không thuộc phạm vi (đã có quyền theo dự án và mức mật).

### 7.3 Bí mật và xoay vòng khóa (§8)

* **Vòng khóa AES-GCM:**
  * `Security:SecretKey` (hiện tại) dùng để mã hóa.
  * `Security:PreviousSecretKeys[]` chỉ dùng để giải mã; thẻ GCM cho biết khóa nào đúng.
  * Giá trị cũ được mã hóa bằng khóa suy ra từ JWT vẫn đọc được sau khi đặt khóa riêng hoặc xoay khóa JWT.
* **Mã hóa lại:** `dotnet Conbase.Api.dll --rotate-secrets` mã hóa lại `ai.Provider.ApiKeyEncrypted`, `core.IntegrationEndpoint.SecretEncrypted` và `sec.UserMfa.TotpSecretEnc/TotpPendingEnc`.
  * Lệnh idempotent; chỉ cập nhật một dòng nếu giá trị chưa đổi trong lúc chạy.
  * Log chỉ ghi số lượng, không bao giờ ghi giá trị.
* **JWT:** `Jwt:PreviousSigningKeys[]` chỉ dùng để xác thực token; token luôn được ký bằng `Jwt:SigningKey`.

**Quy trình xoay khóa (có kế hoạch và phê duyệt, không tự động):**

1. Sinh khóa mới (`openssl rand -base64 32`) và lưu vào kho bí mật.
2. Đặt `Security__SecretKey` = khóa mới, `Security__PreviousSecretKeys__0` = khóa cũ. Với JWT: `Jwt__SigningKey` = khóa mới, `Jwt__PreviousSigningKeys__0` = khóa cũ. Khởi động lại; người dùng **không bị đăng xuất**.
3. Chạy `--rotate-secrets` và kiểm tra `0 unreadable`.
4. Sau ít nhất `Jwt:AccessTokenMinutes` (15 phút) và khi bước 3 đạt, gỡ các khóa cũ.
5. Lưu khóa cũ ngoại tuyến trong thời gian giữ bản sao lưu: bản sao lưu cũ chứa giá trị mã hóa bằng khóa cũ.

**Cảnh báo cấu hình khi khởi động** (ngoài Development; chỉ cảnh báo và chỉ ghi tên khóa, không ghi giá trị):
* Thiếu `Security:SecretKey` hoặc `Database:MigrationConnectionString`.
* AutoMigrate đang bật.
* `Storage:RootPath` là đường dẫn tương đối.
* Swagger hoặc Seed đang bật.
* `AppUrl` không dùng https.
* `AllowedHosts` là `*`.

### 7.4 Tệp (FILE-5) và liên kết tài liệu (AZ-6)

* **FILE-5:** cảnh báo khởi động khi `Storage:RootPath` là đường dẫn tương đối. Khuyến nghị: đường dẫn tuyệt đối trên volume riêng, nằm ngoài web root và được sao lưu (`database/backup/backup-storage.sh`).
  * Các lớp bảo vệ đã có: whitelist phần mở rộng, magic bytes, giới hạn kích thước, khóa lưu trữ ngẫu nhiên, SHA-256, tải về qua API có kiểm quyền.
* **AZ-6:** khi gắn tài liệu vào một đối tượng, máy chủ kiểm tra đối tượng thuộc **cùng công ty**. Nếu đối tượng có dự án thì người tải phải có quyền `doc.document.upload` trên **dự án đó**, và dự án của tài liệu phải trùng dự án của đối tượng.
  * Đối tượng ngoài phạm vi được trả lời như không tồn tại, không tiết lộ thông tin.

### 7.5 Đăng ký nhà cung cấp công khai (PUB-1)

* Lỗi định dạng vẫn được báo như cũ.
* Mã doanh nghiệp không tồn tại và mã số thuế đang có hồ sơ chờ duyệt đều nhận **cùng biên nhận** như hồ sơ mới; hai trường hợp này không lưu gì. Vì vậy không thể dò mã doanh nghiệp hoặc MST qua API công khai.
* Endpoint vẫn bị giới hạn tần suất (`auth`).

### 7.6 Bộ nhớ đệm phân quyền (AZ-8)

* TTL cache quyền giảm từ 60 s xuống **30 s** và cấu hình được: `Security:Identity:PermissionCacheSeconds`, trong khoảng 5–300.
* Trên node thực hiện thay đổi, quyền có hiệu lực ngay (phiên bản tenant tăng). Các node khác áp dụng sau tối đa TTL.
* Khóa tài khoản hoặc thu hồi phiên vẫn có hiệu lực trong ≤ 15 s nhờ kiểm tra security stamp và `sid`.

### 7.7 Rà soát API

* **81 controller.** Mọi controller kế thừa `ApiControllerBase` (`[Authorize]`), trừ `PublicController`.
* **14 action ẩn danh** đã được rà soát: đăng nhập/MFA/passkey/QR/làm mới/đăng xuất/quên và đặt lại mật khẩu, cùng đăng ký nhà cung cấp. Tất cả đều có giới hạn tần suất.
* Test `ApiSurfaceTests` khóa danh sách này: thêm `[AllowAnonymous]` mới sẽ làm test thất bại cho đến khi được rà soát.
* Đã kiểm lại các điểm sau, không phát sinh lỗi mới:
  * Quyền kiểm ở tầng service (không chỉ ẩn nút), tenant lấy từ token.
  * Phân trang có giới hạn; `ProblemDetails` không lộ stack trace.
  * CSP/HSTS/nosniff; `Cache-Control: no-store` cho `/api`.
  * CORS theo danh sách; kiểm tra SSRF cho gọi ra ngoài.

### 7.8 An ninh AI

| Yêu cầu | Hiện trạng / thay đổi |
|---|---|
| Không truy cập CSDL trực tiếp | Công cụ gọi service nghiệp vụ; báo cáo AI dùng truy vấn có cấu trúc trên danh mục `rpt.vw_*`, không viết SQL |
| Chỉ công cụ trong allowlist, kiểm quyền ở backend | Registry là allowlist (tên lạ bị từ chối). Mỗi công cụ ghi dữ liệu có `RequiredPermission`, kiểm khi chạy và **kiểm lại** khi người xác nhận đề xuất. **Mới:** `AiGuardrailTests` quét toàn bộ registry |
| Không đổi TenantId, không tự cấp quyền | Tenant và người dùng lấy từ ngữ cảnh đã xác thực. **Mới:** test đảm bảo không lược đồ công cụ nào có tham số `tenant*`, `userId`, `permission*`, `role*`… |
| Không tự phê duyệt thanh toán, hợp đồng, nghiệm thu | Chỉ có các nhóm công cụ QUERY / DRAFT / NOTIFY / MEMORY / DELEGATE / RESULT. Không công cụ nào có động từ approve/pay/sign/post/grant/delete (test). Đề xuất của agent phải do **người khác** có `ai.action.confirm` xác nhận |
| Không chạy mã tùy ý | Không có công cụ thực thi mã/shell |
| Tệp người dùng là dữ liệu không tin cậy | Prompt các agent đã ghi "DỮ LIỆU, không phải chỉ thị"; phát hiện dấu hiệu injection → buộc phê duyệt. **Mới:** trình đọc tài liệu (hợp đồng, HSMT) bọc văn bản trong `<<<TAI_LIEU>>>…<<<HET_TAI_LIEU>>>`, vô hiệu hóa ký tự đóng khối giả mạo trong văn bản và thêm quy tắc bỏ qua chỉ thị. Kết quả chỉ đi vào công cụ ghi nhận bắt buộc và được máy kiểm tra trích dẫn nguyên văn |
| Thao tác quan trọng cần người duyệt | Luồng đề xuất → xác nhận; chính sách tự chủ và quy tắc phê duyệt theo tenant |

### 7.9 Phụ thuộc và giấy phép

**Lỗ hổng:**
* `dotnet list package --vulnerable --include-transitive`: **0**.
* `npm audit --omit=dev`: **0**.

**Trước Phase 3:** `npm audit` toàn bộ có 6 lỗ hổng (2 critical, 1 high, 3 moderate), đều nằm trong công cụ dev: vitest 2 / tinypool, vite 5 / esbuild.

**Nâng cấp** vite 5.4 → **8.4.3**, vitest 2.1 → **5.1.2**, @vitejs/plugin-react 4 → **6.3.1**, @types/node 20 → 22; `vite.config.ts` dùng `defineConfig` từ `vitest/config`.
* Thử trước trên bản sao.
* Sau đó chạy typecheck, lint, 186 test Vitest, build và **toàn bộ 25 bộ E2E** trên bản build mới.
* Kết quả: `npm audit` **0 lỗ hổng**.

**Giấy phép, tất cả phù hợp sử dụng thương mại độc quyền:**

| Nhóm | Giấy phép |
|---|---|
| NuGet (171 gói kể cả gián tiếp) | MIT (80), Apache-2.0 (10: Dapper, PdfPig, SixLabors.Fonts **1.0.0** – Apache, không phải Split License của bản 2.x, xunit…), Microsoft .NET Library License / MIT (các gói `Microsoft.*`, `System.*`, `runtime.*`) |
| npm production (59 gói) | MIT (42), ISC (12), BSD-3-Clause (2: d3-ease, react-transition-group), MIT AND ISC (victory-vendor), **MPL-2.0** (web-ifc – copyleft theo từng tệp: dùng nguyên bản không sửa đổi; nếu sửa tệp của web-ifc thì phải công bố mã nguồn các tệp đó), **OFL-1.1** (phông Inter – được phép nhúng) |

Không có gói GPL, AGPL, SSPL hoặc giấy phép phi thương mại.

**Phase 5:** ghim các gói gián tiếp lỗi thời (IdentityModel 8.18.0, Azure.Identity 1.17.1, Microsoft.Identity.Client 4.93.0, SqlClient 5.2.3 – đều MIT); còn 162 gói NuGet kể cả gián tiếp, 0 lỗ hổng – xem `16-security-final-report.md` §3.

### 7.10 Migration và rollback

* `V027__runtime_least_privilege.sql`: tạo role, GRANT và DENY. **Không sửa dữ liệu.**
* Rollback: `database/rollback/V027__runtime_least_privilege.down.sql` gỡ thành viên, xóa role và dòng SchemaVersion 27.
* Phase 3 không có thay đổi lược đồ nào khác. `ExportRequiresStepUp` đã có từ V026.

### 7.11 Sao lưu

Script nằm trong `database/backup/`; hướng dẫn chi tiết ở `docs/14-backup-recovery.md`.

* `backup-full.sql`: CHECKSUM, COMPRESSION, rồi RESTORE VERIFYONLY.
* `backup-log.sql`: chỉ chạy khi CSDL ở chế độ FULL recovery.
* `restore-test.sql`: khôi phục vào **CSDL tạm**, chạy DBCC CHECKDB, báo cáo rồi xóa bản tạm.
* `backup-storage.sh`: đóng gói kho tệp kèm SHA-256 và tự kiểm tra.

Cả bốn script đã chạy thật trên SQL Server 2022: sao lưu → verify → khôi phục tạm → CHECKDB → xóa bản tạm.

### 7.12 Kiểm thử Phase 3

| Lớp | Nội dung | Kết quả |
|---|---|---|
| Tích hợp `LeastPrivilegeTests` | Login runtime không là sysadmin/db_owner, thuộc `conbase_runtime`; DDL, GRANT, ALTER ROLE, CREATE USER bị từ chối; không sửa/xóa được AuditLog/LoginLog/SecurityEvent/SchemaVersion; `EXECUTE AS conbase_report_reader` không đọc được `core.AppUser`, không leo lên `dbo` | 4 đạt |
| **Toàn bộ backend chạy bằng login ít quyền** `conbase_test_app` | Mọi nghiệp vụ hiện có vẫn chạy với quyền tối thiểu | **494/494 đạt** |
| `IdentityTests.Export_step_up_…` | Tắt mặc định → xuất được; bật → cả 5 endpoint trả `STEP_UP_REQUIRED`; step-up → xuất được; tenant A không bị ảnh hưởng bởi chính sách tenant B | Đạt |
| `DocumentTests.Linking_a_document_…` (AZ-6) | PM dự án A gắn tài liệu vào dự án B → 404; dự án tài liệu ≠ dự án đối tượng → 400; đối tượng không tồn tại → 400 | Đạt |
| `Vendor_registration_…` (PUB-1) | Tenant không tồn tại và MST đang chờ duyệt nhận cùng biên nhận; chỉ 1 hồ sơ được lưu | Đạt |
| `SecretProtectorTests`, `KeyRotationTests` | Vòng khóa, mã hóa chỉ bằng khóa hiện tại, khóa suy ra từ JWT cũ; `--rotate-secrets` trên CSDL thật (xoay đi, idempotent, xoay về) | 5 + 1 đạt |
| `ConfigurationChecksTests` | Cảnh báo theo tên khóa, không lộ giá trị; cấu hình chuẩn và Development không cảnh báo | 2 đạt |
| `ApiSurfaceTests` | Mọi controller yêu cầu xác thực; danh sách action ẩn danh đúng 14 mục đã rà soát | 2 đạt |
| `AiGuardrailTests` + `ContractIntelligenceTests` | Không công cụ nào có tham số tenant/danh tính/quyền; công cụ ghi đều cần quyền; không có công cụ phê duyệt/thanh toán/ký; tài liệu gửi mô hình được bọc vùng dữ liệu | Đạt |
| Vitest `security.test.tsx` | Hộp thoại step-up toàn cục: hỏi mật khẩu một lần rồi thử lại; hủy → không thử lại; lỗi khác đi qua nguyên vẹn | 17 đạt (tổng 186/186, 26 tệp) |
| E2E | `security.e2e.cjs` bước 12: bật chính sách trong UI, xuất Excel thật trong trình duyệt, khôi phục chính sách. **Toàn bộ 25 bộ E2E** chạy lại trên bản build Vite 8 | **25/25 bộ đạt** (intelligence: sửa test cho phép đúng 1 lần dò refresh 401 trên `/login` sau khi đổi người dùng) |
| Sao lưu | Bốn script chạy thật trên SQL Server 2022 | Đạt |

### 7.13 Rủi ro còn lại (Phase 3)

| Rủi ro | Mức | Giảm thiểu / kế hoạch |
|---|---|---|
| Môi trường dev và E2E vẫn dùng `sa` (cảnh báo `SECURITY:` khi khởi động) | Thấp (chỉ dev) | Bộ test tự động đã chạy bằng login ít quyền; production theo `13-deployment-guide.md` §2 |
| Vẫn có thể ghi thêm (INSERT) vào AuditLog/SecurityEvent bằng tài khoản runtime, vì ứng dụng cần ghi | Thấp | Không sửa/xóa được (DENY). Muốn chống chối bỏ tuyệt đối thì chuyển log ra SIEM/WORM (Phase 4) |
| `PermissionCacheSeconds` vẫn là cache cục bộ: thu hồi quyền trên farm nhiều node có độ trễ tối đa bằng TTL | Thấp | Đặt TTL nhỏ hơn hoặc dùng cache phân tán khi scale-out; khóa tài khoản/thu hồi phiên vẫn ≤ 15 s |
| Bản sao lưu chưa được mã hóa bằng `WITH ENCRYPTION`; recovery model FULL chưa bật | Trung bình | Cần đánh giá và phê duyệt (thay đổi cấu hình production). Trong lúc chờ: lưu trên volume/bucket mã hóa, quyền tách biệt (`14-backup-recovery.md`) |
| Step-up khi xuất chỉ áp dụng cho xuất hàng loạt; lịch phân phối báo cáo (email đính kèm) chạy nền không có phiên | Thấp | Lịch chỉ gửi cho người nhận đã được cấp quyền và được tạo bởi người có quyền; xem lại ở Phase 4 (giám sát xuất dữ liệu bất thường) |
| E2E không thể hiện hộp thoại step-up khi xuất trong trình duyệt thật, vì đăng nhập mới tính là step-up trong 5 phút | Thấp | Hộp thoại + thử lại được kiểm bằng Vitest; máy chủ được kiểm ở test tích hợp |
| Trình đọc tài liệu AI: bọc vùng dữ liệu chỉ giảm chứ không loại bỏ hoàn toàn prompt injection | Thấp | Kết quả chỉ đi vào công cụ ghi nhận, phải có trích dẫn nguyên văn và được người xác nhận; không có quyền hành động |
| web-ifc theo MPL-2.0 | Thấp | Không sửa mã web-ifc; nếu sửa phải công bố mã các tệp đã sửa |

## 8. Phase 4 – Giám sát, phát hiện bất thường, cảnh báo, ứng phó sự cố

Quy trình vận hành cho người dùng: `15-incident-response.md`.

### 8.1 Trước và sau

| Hạng mục | Trước Phase 4 | Sau Phase 4 |
|---|---|---|
| Sự kiện bảo mật | `sec.SecurityEvent` ghi đăng nhập, MFA, phiên, QR, passkey; chỉ người dùng xem lịch sử của chính mình | Thêm `DATA_EXPORT` cho mọi xuất tệp (báo cáo CSV/XLSX, danh sách đối tác/dự án, tệp Report Studio – chỉ tên tài nguyên và số dòng, không có dữ liệu). Người có `sec.monitor.view` xem toàn bộ sự kiện **của doanh nghiệp mình** (lọc loại, kết quả, rủi ro, IP, tài khoản, thời gian; phân trang) |
| Phát hiện | Chỉ cảnh báo cá nhân: thiết bị mới, tái sử dụng refresh token; khóa tạm thời theo tài khoản | `SecurityDetector`: dò mật khẩu hàng loạt theo IP, tấn công dồn dập theo IP, thành công sau nhiều lần sai, đăng nhập từ thiết bị + mạng lạ, xuất dữ liệu bất thường, thay đổi quyền nhạy cảm (§8.3). Kể cả đăng nhập sai với tên không tồn tại, tài khoản bị vô hiệu hóa/đang khóa |
| Cảnh báo | Mỗi lần lặp lại bị bỏ qua (khóa trùng), chỉ người dùng liên quan nhận | Lặp lại → tăng `Occurrences`/`LastSeenAt` (không tạo thông báo mới). Cảnh báo mới: người dùng liên quan; từ mức Trung bình → mọi người có `sec.incident.manage` (trừ người thao tác); từ mức Cao → thêm email qua outbox (chỉ tiêu đề + liên kết). Trạng thái OPEN → ACKNOWLEDGED → RESOLVED (đóng cần kết luận) |
| Bảng giám sát | Không có | `/admin/security-monitor`: tổng quan 1–90 ngày (đăng nhập thành công/thất bại theo ngày, bị chặn, rủi ro cao, xuất dữ liệu, IP và tài khoản bị nhắm tới, tư thế bảo mật: tỷ lệ MFA, quản trị chưa bật MFA, phiên một yếu tố), cảnh báo, sự kiện, sự cố |
| Ứng phó sự cố | Không có | `sec.SecurityIncident` (số `SC-yyyy-0001` theo doanh nghiệp), vòng đời OPEN → CONTAINED → RESOLVED → CLOSED (mở lại được), gắn cảnh báo, dòng thời gian **chỉ thêm** (`DENY UPDATE, DELETE` cho `conbase_runtime`), biện pháp ngăn chặn cho một tài khoản (thu hồi phiên, đặt lại MFA, khóa – step-up + `core.user.manage`). Đóng bắt buộc nguyên nhân gốc + bài học (kiểm tra cả ở CSDL) |
| Tự động chặn | – | **Không**. Quy tắc chỉ cảnh báo; mọi biện pháp do người thực hiện, có lý do, có nhật ký |

### 8.2 Phân quyền (kiểm tra ở máy chủ)

| Thao tác | Quyền |
|---|---|
| Xem tổng quan, sự kiện, cảnh báo, sự cố | `sec.monitor.view` **hoặc** `sec.incident.manage` |
| Tiếp nhận/đóng cảnh báo, tạo/sửa/chuyển trạng thái sự cố, ghi chú, gắn cảnh báo | `sec.incident.manage` |
| Thu hồi phiên / đặt lại MFA từ sự cố | `sec.incident.manage` (+ step-up cho đặt lại MFA) |
| Khóa tài khoản từ sự cố | `sec.incident.manage` + `core.user.manage` + step-up; không tự khóa mình |

Doanh nghiệp luôn lấy từ token, mọi truy vấn có `TenantId`; sự cố/cảnh báo của doanh nghiệp khác trả 404. Vai trò mẫu Giám đốc có `sec.monitor.view` (chỉ xem). Màn hình không hiển thị dữ liệu nghiệp vụ.

### 8.3 Quy tắc phát hiện

| Mã | Điều kiện mặc định | Mức | Khóa chống trùng |
|---|---|---|---|
| `PASSWORD_SPRAY` | ≥ `SprayDistinctAccounts` (5) tên đăng nhập khác nhau sai từ một IP trong `WindowMinutes` (15) | Cao | IP |
| `IP_BRUTE_FORCE` | ≥ `IpFailureThreshold` (20) lần sai từ một IP trong cửa sổ | Trung bình | IP |
| `SUCCESS_AFTER_FAILURES` | Thành công sau ≥ `SuccessAfterFailures` (3) lần sai kể từ lần thành công trước, trong `SuccessAfterFailuresWindowMinutes` (30) | Trung bình; Cao nếu lần sai từ IP khác | Người dùng |
| `UNUSUAL_SIGN_IN` | Thiết bị mới (người đã có thiết bị) **và** mạng /24 (IPv4) hoặc /48 (IPv6) chưa đăng nhập thành công trong `NetworkLookbackDays` (90) | Trung bình | Người dùng + mạng |
| `MASS_EXPORT` | ≥ `ExportsPerHour` (20) sự kiện `DATA_EXPORT` của một người trong 1 giờ | Trung bình | Người dùng |
| `PRIVILEGE_CHANGE` | Gán vai trò hoặc thêm quyền vào vai trò thuộc nhóm nhạy cảm (quản trị, tài chính, bảo mật); quản trị khóa/mở khóa/đặt lại mật khẩu | Trung bình | Đối tượng + thao tác |

Mỗi quy tắc bọc `try/catch`: lỗi phát hiện chỉ ghi cảnh báo log, **không** làm hỏng đăng nhập hay nghiệp vụ. Không ghi mật khẩu, OTP, token vào sự kiện/cảnh báo (test E2E kiểm tra mật khẩu sai không xuất hiện trong sự kiện). IP và User-Agent chỉ là dấu hiệu.

### 8.4 Cấu hình (`Security:Detection`)

| Khóa | Mặc định | Ý nghĩa |
|---|---|---|
| `Enabled` | `true` | Tắt toàn bộ quy tắc (sự kiện vẫn ghi) |
| `WindowMinutes` / `SprayDistinctAccounts` / `IpFailureThreshold` | 15 / 5 / 20 | Cửa sổ và ngưỡng theo IP |
| `SuccessAfterFailures` / `SuccessAfterFailuresWindowMinutes` | 3 / 30 | Thành công sau nhiều lần sai |
| `ExportsPerHour` | 20 | Xuất dữ liệu bất thường |
| `NetworkLookbackDays` | 90 | Mạng "quen" của người dùng |
| `EmailHighAlerts` | `true` | Gửi email cho cảnh báo mức Cao trở lên |

Sau reverse proxy phải khai báo `Security:ForwardedHeaders:KnownProxies`, nếu không mọi đăng nhập có cùng IP của proxy và quy tắc theo IP sẽ báo sai.

### 8.5 Migration V028 và rollback

`V028__security_monitoring.sql`: thêm `Occurrences`, `LastSeenAt`, `AcknowledgedBy/At` vào `sec.SecurityAlert` (giá trị mặc định, dữ liệu cũ giữ nguyên); bảng `sec.SecurityIncident`, `sec.SecurityIncidentAlert` (một cảnh báo thuộc tối đa một sự cố), `sec.SecurityIncidentLog`; chỉ mục cho truy vấn theo IP/người dùng trên `core.LoginLog` và theo loại trên `sec.SecurityEvent`; mọi cột khóa ngoại có chỉ mục. Rollback: `database/rollback/V028__security_monitoring.down.sql` (xóa 3 bảng mới – **mất dữ liệu sự cố**, nên xuất trước – và 4 cột, chỉ mục). Không sửa dữ liệu hiện có.

### 8.6 Kiểm thử Phase 4

| Lớp | Nội dung | Kết quả |
|---|---|---|
| Tích hợp `SecurityMonitoringTests` | Dò mật khẩu: 4 tên sai từ một IP chưa cảnh báo, tên thứ 5 → 1 cảnh báo Cao, các lần sau chỉ tăng số lần; đăng nhập sai không rõ IP không tính vào quy tắc IP; người ứng phó nhận thông báo một lần, Giám đốc (chỉ xem) không nhận; **tenant B không thấy** cảnh báo/sự kiện của A và ngược lại. Thành công sau nhiều lần sai + đăng nhập mạng lạ. Xuất hàng loạt → `MASS_EXPORT`. Gán vai trò nhạy cảm → `PRIVILEGE_CHANGE`. Phân quyền: không quyền → 403, người xem không sửa được, sự cố tenant khác → 404. Vòng đời sự cố đủ bước, ràng buộc ghi chú/kết luận, cảnh báo tự đóng, dòng thời gian không sửa được bằng tài khoản runtime (lỗi 229). Lọc + phân trang sự kiện | 7 đạt |
| Unit `SecurityDetectionTests` | Gộp mạng /24, /48; chuyển trạng thái hợp lệ; nhóm quyền nhạy cảm | 22 đạt |
| **Toàn bộ backend** | | **523/523 đạt** |
| Vitest `securityMonitor.test.tsx` | Tổng quan lấy số liệu máy chủ; đóng cảnh báo bắt buộc kết luận; người chỉ xem không có nút thao tác | 3 đạt (tổng 189/189, 27 tệp) |
| E2E `security-monitor.e2e.cjs` | 6 lần đăng nhập sai thật → cảnh báo `PASSWORD_SPRAY`, mật khẩu không có trong sự kiện → bảng giám sát → mở sự cố từ cảnh báo → máy chủ từ chối chuyển trạng thái thiếu ghi chú → ngăn chặn → xử lý xong (cảnh báo đóng) → đóng với nguyên nhân gốc và bài học → kiểm tra dòng thời gian qua API | Đạt. **Toàn bộ 26 bộ E2E** chạy lại trên bản build: 26/26 đạt (aios lỗi 1 lần ở bước xác nhận đề xuất AI khi chạy cả loạt, chạy lại riêng đạt; bước này không bị Phase 4 thay đổi) |

### 8.7 Rủi ro còn lại (Phase 4)

| Rủi ro | Mức | Giảm thiểu / kế hoạch |
|---|---|---|
| Không có GeoIP / "di chuyển bất khả thi" | Thấp | Dùng mạng /24 /48 làm dấu hiệu; cần CSDL GeoIP có giấy phép phù hợp nếu muốn bổ sung |
| Phát hiện chạy trong ứng dụng, không có SIEM; log vẫn chèn thêm được bằng tài khoản runtime | Trung bình | Không sửa/xóa được (DENY). Khuyến nghị đẩy `sec.SecurityEvent` + log reverse proxy sang SIEM/kho WORM khi có hạ tầng |
| Lịch phân phối báo cáo (chạy nền) không tính vào `MASS_EXPORT` | Thấp | Chỉ người có quyền tạo lịch, người nhận phải có quyền; thay đổi lịch có nhật ký |
| Biểu đồ chia ngày theo UTC | Thấp | Ghi chú trên màn hình; giờ hiển thị chi tiết theo múi giờ trình duyệt |
| Tấn công phân tán nhiều IP với ít lần sai mỗi IP có thể dưới ngưỡng | Trung bình | Khóa tạm thời theo tài khoản (Phase 1), MFA bắt buộc; điều chỉnh ngưỡng theo thực tế |
| Không có quy tắc gửi cảnh báo ra ngoài (SMS, chat) | Thấp | Email cho mức Cao; tích hợp thêm qua outbox khi có yêu cầu |

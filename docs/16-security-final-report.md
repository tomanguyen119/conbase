# 16. Báo cáo cuối – Bảo mật doanh nghiệp & Zero Trust (Phase 5)

Kiểm định cuối sau năm phase bảo mật. Chi tiết từng phase: `12-security.md`. Hướng dẫn: triển khai `13-deployment-guide.md`, sao lưu – phục hồi `14-backup-recovery.md`, ứng phó sự cố `15-incident-response.md`.
Mọi kiểm thử và công cụ quét chạy trên mã nguồn và môi trường **phát triển** (SQL Server 2022 trong Docker, API + web build cục bộ). Không quét hay tấn công hệ thống production hoặc hạ tầng bên thứ ba; không đưa bí mật hay dữ liệu khách hàng vào công cụ bên ngoài (các công cụ quét chạy cục bộ).

## 1. Tóm tắt

| Phase | Commit | Nội dung |
|---|---|---|
| 0 + 1 | `936a216` | Kiểm toán (32 phát hiện), sửa toàn bộ High và phần lớn Medium/Low |
| 2 | `21a2973` | Phiên, thiết bị, MFA (TOTP, OTP email, mã khôi phục), passkey, đăng nhập QR, quên mật khẩu, chính sách bảo mật doanh nghiệp |
| 3 | `a2f0bae` | Tài khoản CSDL quyền tối thiểu, xoay khóa, step-up khi xuất dữ liệu, sao lưu, tệp, rà soát API, AI guardrails, nâng cấp công cụ web |
| 4 | `b83ebe7` | Sự kiện bảo mật, phát hiện bất thường, cảnh báo, bảng giám sát, quy trình sự cố |
| 5 | (commit này) | Quét bảo mật, xử lý gói phụ thuộc lỗi thời, cảnh báo cấu hình dev (CFG-4), kiểm tra hộp đen qua HTTP, chạy lại toàn bộ kiểm thử, báo cáo cuối |

**Kết luận:** không còn phát hiện mức Critical/High/Medium nào chưa xử lý. Hai mục được *giảm thiểu* thay vì sửa triệt để vì sửa triệt để cần thay đổi cấu hình production có phê duyệt (CFG-1, CFG-4 – §2). Rủi ro còn lại ở §6, các việc cần phê duyệt ở §7.

## 2. Phát hiện – trước và sau

| Mức | Trước (Phase 0) | Đã sửa | Giảm thiểu | Còn mở |
|---|---|---|---|---|
| Critical | 0 | – | – | 0 |
| High | 4 | 4 | – | 0 |
| Medium | 13 | 12 | 1 (CFG-1) | 0 |
| Low | 12 | 11 | 1 (CFG-4) | 0 |
| Informational | 3 | 3 | – | 0 |
| **Phát sinh ở Phase 5** | 2 (DEP-3 Medium, SAST-1 Info) | 1 | 1 chấp nhận có lý do | 0 |

| Mã | Mức | Trạng thái cuối | Ở đâu |
|---|---|---|---|
| AZ-1, AZ-2 | High | Đã sửa | `12-security.md` §4 |
| NET-1 | High | Đã sửa (kiểm tra cả sau phân giải DNS) | §4 |
| DEP-1 | High | Đã sửa (react-router 7) | §4 |
| NET-2, NET-3, AZ-3, AZ-4, AZ-5, AU-1, AU-5, CFG-3 | Medium | Đã sửa | §4 |
| AU-2, AU-3, AU-4 | Medium | Đã sửa (phiên thu hồi tức thì, refresh token chỉ trong cookie HttpOnly, MFA/passkey/QR/quên mật khẩu) | §6 |
| CFG-2 | Medium | Đã sửa (login runtime `conbase_runtime` không DDL, tài khoản migration riêng) | §7.1 |
| CFG-1 | Medium | **Giảm thiểu**: cảnh báo khi khởi động nếu thiếu `Security:SecretKey`; quy trình xoay khóa `--rotate-secrets` có sẵn. Không tự đổi khóa vì làm hỏng bí mật đã mã hóa | §4, §7.3 |
| NET-4, AZ-7, AU-6, FILE-1…4, SQL-1 | Low | Đã sửa | §4 |
| AZ-6, AZ-8, PUB-1 | Low | Đã sửa | §7.4–7.6 |
| CFG-4 | Low | **Giảm thiểu (Phase 5)**: `appsettings.Development.json` chỉ nạp ở môi trường Development; ngoài Development, khi khởi động có cảnh báo nếu khóa JWT/bí mật/khóa benchmark là giá trị mẫu (`dev-only`, `change-me`), chuỗi kết nối đăng nhập bằng `sa`, hoặc mật khẩu admin seed là mật khẩu mẫu – chỉ nêu tên khóa, không ghi giá trị | §3 bên dưới |
| FILE-5, SQL-2, DEP-2 | Info | Đã sửa | §4, §7.4 |
| **DEP-3** (mới) | Medium | **Đã sửa (Phase 5)**: gói gián tiếp bị NuGet đánh dấu lỗi thời, trong đó `Microsoft.IdentityModel.Protocols.OpenIdConnect 7.1.2` gắn cờ *CriticalBugs*; ứng dụng dùng lẫn IdentityModel 6.35 / 7.1.2 / 8.2.1 | §3 |
| **SAST-1** (mới) | Info | **Chấp nhận có lý do**: CA5350 – HMAC-SHA1 trong TOTP. RFC 6238 và mọi ứng dụng xác thực dùng HMAC-SHA1; độ an toàn của HMAC không dựa vào khả năng chống va chạm của SHA-1. Khóa 160 bit, mã hóa khi lưu, mã chỉ dùng một lần. Chặn cảnh báo đúng một dòng, kèm chú thích | `Crypto.cs` |

## 3. Thay đổi ở Phase 5

**Gói phụ thuộc (DEP-3).** Ghim trong `Conbase.Infrastructure.csproj`, cả ứng dụng dùng chung một phiên bản IdentityModel:

| Gói | Trước | Sau | Ghi chú |
|---|---|---|---|
| Microsoft.Data.SqlClient | 5.2.2 | 5.2.3 | Bản vá cùng dòng 5.2 |
| Microsoft.IdentityModel.* / System.IdentityModel.Tokens.Jwt | 6.35.0 + 7.1.2 + 8.2.1 (lẫn) | **8.18.0** | 8.19+ kéo theo `Microsoft.Bcl.Cryptography 10.0.x` có lỗ hổng High (GHSA-jhxf-6qff-p2jg) – đã thử 8.25.0, máy quét báo lỗ hổng, nên dừng ở 8.18.0 |
| Azure.Identity | 1.11.4 | **1.17.1** | 1.18+ yêu cầu Microsoft.Extensions 10.x (không phù hợp ứng dụng .NET 8, gây hạ cấp gói – build báo lỗi NU1605) |
| Microsoft.Identity.Client | 4.61.3 | 4.93.0 | |

Tất cả MIT. Kiểm chứng: build 0 cảnh báo; 524/524 test backend (gồm xác thực JWT, xoay khóa ký); toàn bộ E2E; kiểm tra hộp đen token giả (§4).

**Cảnh báo cấu hình (CFG-4).** `ConfigurationChecks` thêm 3 kiểm tra (chỉ cảnh báo, không chặn khởi động, không bao giờ ghi giá trị); test `ConfigurationChecksTests.Development_values_copied_to_production_…` kiểm tra cả việc không lộ giá trị và không báo nhầm login có chữ "sa" trong tên.

**Kiểm tra hộp đen** `web/e2e/security-dast.e2e.cjs` (mới, chạy lại được): xem §4.

## 4. Kết quả công cụ quét

| Công cụ | Phạm vi | Kết quả |
|---|---|---|
| `dotnet list package --vulnerable --include-transitive` | 6 dự án, 162 gói | **0 lỗ hổng** |
| `dotnet list package --deprecated` | | Chỉ còn xunit 2.4.2 (dự án test, "Legacy", thay thế là xunit v3 – không vào bản phát hành) |
| `npm audit` (toàn bộ, gồm dev) | web | **0 lỗ hổng** |
| Roslyn security analyzers (`AnalysisModeSecurity=All`: CA2100 SQL, CA3xxx injection, CA5xxx crypto/TLS/deserialize) | Toàn bộ mã .NET | 1 cảnh báo (CA5350 – SAST-1, chấp nhận có lý do) |
| Semgrep 1.189 + bộ luật cộng đồng (csharp, typescript, javascript, html, generic/secrets – 485 luật, chạy cục bộ, `--metrics=off`) | 553 tệp | **0 phát hiện trong mã ứng dụng C#**. 571 kết quả chủ yếu INFO (chuỗi chưa quốc tế hóa, `props` spread). Các WARNING đều nằm trong mã kiểm thử/E2E (đường dẫn `goto`, `confirm`, regex động từ hằng) hoặc là dương tính giả (`useDebounce` giữ giá trị trong state theo đúng mục đích) |
| detect-secrets 1.x (mọi tệp được git theo dõi) | | Chỉ có giá trị dev đã biết (`appsettings.Development.json`, README hướng dẫn chạy SQL dev – CFG-4), giá trị trong test, và dương tính giả (bảng chữ Base32, tên hằng `PASSWORD`, nhãn giao diện). Không có bí mật thật |
| ESLint | web | 0 lỗi (3 cảnh báo fast-refresh có từ trước, không liên quan bảo mật) |
| **Kiểm tra hộp đen qua HTTP** `security-dast.e2e.cjs` (dev stack, giới hạn đăng nhập mặc định, nâng tạm giới hạn toàn cục) | 801 thao tác trong tài liệu OpenAPI | **8/8 nhóm đạt**: mọi thao tác từ chối người chưa đăng nhập trừ đúng 14 thao tác đăng nhập/đăng ký đã rà soát và `/health` (chỉ trả trạng thái sống); token giả (alg `none`, sửa claim tenant, sai chữ ký, ký bằng khóa rỗng, rác) và token trên query string → 401; CSP không `unsafe` cho script, nosniff, chống nhúng khung, no-referrer, COOP, Permissions-Policy trên trang và API (200/401/404), API `no-store`, không lộ banner; CORS không cấp cho origin lạ; không lộ cấu hình/nhị phân/source map/duyệt thư mục; JSON hỏng, sai kiểu, chuỗi giống SQL, phân trang vô lý → 4xx không lộ stack trace hay SQL; body 40 MB bị từ chối; không trả lời TRACE; sai mật khẩu với tài khoản có thật và không tồn tại nhận cùng câu trả lời; bộ giới hạn đăng nhập trả 429. Lần chạy đầu với cấu hình mặc định, bộ giới hạn toàn cục (600 yêu cầu/phút) cũng đã chặn chính công cụ kiểm tra |

**Không chạy được:** OWASP ZAP baseline – không tải được image (Docker Hub trả 429 do giới hạn tải, máy chủ blob của GHCR ngoài danh sách mạng cho phép của môi trường). Bù lại bằng kiểm tra hộp đen ở trên; khuyến nghị chạy ZAP baseline trong CI hoặc môi trường staging (§7). gitleaks cũng không tải được; dùng detect-secrets thay thế.

## 5. Kiểm thử cuối (trên mã cuối cùng)

| Bộ | Kết quả |
|---|---|
| Backend (xUnit, SQL Server thật, chạy bằng login ít quyền `conbase_test_app`) | **524/524 đạt** |
| Vitest (web) | **189/189 đạt** (27 tệp) |
| Typecheck + build Vite | Đạt |
| E2E trình duyệt thật (Playwright/Chromium) trên bản build, gồm `security`, `security-monitor`, `security-dast` | **27/27 bộ đạt**. Lần chạy liên tục: 26/27; `studio-schedules` lỗi do chính kịch bản kiểm thử đợi chữ “Hoàn tất” đầu tiên (có thể là dòng của một người nhận) thay vì tổng của lượt gửi – đã sửa kịch bản để đợi “Đã nhận: 2”, chạy lại đạt. Ở Phase 4, `aios` từng lỗi một lần ở bước xác nhận đề xuất AI khi chạy cả loạt; lần chạy này đạt |

Kiểm thử đa doanh nghiệp (tenant A/B) có trong: `SecurityHardeningTests`, `IdentityTests` (chính sách), `QrLoginTests` (phê duyệt sai doanh nghiệp), `SecurityMonitoringTests` (cảnh báo/sự cố), và các test nghiệp vụ lấy mẫu IDOR từ Phase 0.

## 6. Rủi ro còn lại (tổng hợp)

| Rủi ro | Mức | Giảm thiểu hiện tại | Đề xuất |
|---|---|---|---|
| Bản sao lưu chưa `WITH ENCRYPTION`, recovery model chưa FULL | Trung bình | Lưu trên volume/bucket mã hóa, quyền tách biệt (`14-backup-recovery.md`) | Cần phê duyệt thay đổi cấu hình production (§7) |
| Phát hiện bất thường chạy trong ứng dụng, chưa có SIEM; log chỉ chặn sửa/xóa, vẫn thêm được bằng tài khoản ứng dụng | Trung bình | `DENY UPDATE, DELETE`; dòng thời gian sự cố chỉ thêm | Đẩy `sec.SecurityEvent` + log reverse proxy sang SIEM/kho WORM |
| Mất `Security:SecretKey` → không giải mã TOTP/khóa API | Trung bình | Sao lưu khóa tách biệt; mã khôi phục/passkey; quản trị đặt lại MFA | Kho bí mật có sao lưu (Key Vault/HSM) |
| OTP qua email phụ thuộc hộp thư | Trung bình | Chỉ là dự phòng; quản trị có thể tắt | Khuyến nghị TOTP/passkey, bắt buộc MFA cho quản trị |
| Tấn công phân tán nhiều IP dưới ngưỡng phát hiện | Trung bình | Khóa tạm thời theo tài khoản, giới hạn tần suất, MFA | Điều chỉnh ngưỡng `Security:Detection`; WAF ở biên |
| Dev/E2E dùng `sa` | Thấp (chỉ dev) | Bộ test tự động chạy bằng login ít quyền; cảnh báo khởi động ngoài Development (Phase 5) | – |
| Cache phiên/quyền theo từng node (15 s / ≤ 300 s) khi chạy nhiều instance | Thấp | TTL ngắn | Cache phân tán khi scale-out |
| Không xác minh attestation passkey; không GeoIP | Thấp | Đủ cho mô hình hiện tại | Danh sách AAGUID, GeoIP có giấy phép phù hợp nếu cần |
| Lịch phân phối báo cáo (chạy nền) không qua step-up và không tính vào phát hiện xuất hàng loạt | Thấp | Chỉ người có quyền tạo lịch; người nhận phải có quyền; có nhật ký | – |
| Bọc vùng dữ liệu trong AI chỉ giảm prompt injection | Thấp | AI không có quyền hành động; kết quả cần trích dẫn và người xác nhận | – |
| Gói bị ghim dưới bản mới nhất (IdentityModel 8.18, Azure.Identity 1.17, SqlClient 5.2) | Thấp | Không có lỗ hổng đã biết; ghi lý do trong csproj | Theo dõi định kỳ (`dotnet list package --vulnerable`); nâng SqlClient 6.x như một thay đổi riêng có kiểm thử |
| xunit 2.4.2 "Legacy" | Thông tin | Chỉ dự án test | Chuyển xunit v3 khi tiện |
| web-ifc MPL-2.0 | Thấp | Dùng nguyên bản | Nếu sửa tệp web-ifc phải công bố mã các tệp đó |

## 7. Việc cần phê duyệt trước khi làm (không tự thực hiện)

1. Bật `WITH ENCRYPTION` cho sao lưu và recovery model FULL + sao lưu log (ảnh hưởng dung lượng, quy trình khôi phục, quản lý chứng chỉ).
2. Tích hợp SIEM / lưu log bất biến.
3. Bắt buộc MFA cho tài khoản quản trị ở doanh nghiệp đang dùng (`Chính sách bảo mật` – hiện mặc định là tùy chọn để không khóa người dùng đang làm việc).
4. Chạy OWASP ZAP (baseline, sau đó full scan có xác thực) trên **staging** với phê duyệt; thêm vào CI cùng `security-dast.e2e.cjs`, `dotnet list package --vulnerable`, `npm audit`.
5. Nâng Microsoft.Data.SqlClient lên dòng 6.x (thay đổi lớn: phụ thuộc, hành vi mã hóa kết nối) như một đợt riêng.

## 8. Đối chiếu sản phẩm bàn giao

| Yêu cầu | Ở đâu |
|---|---|
| Báo cáo kiểm toán, lỗ hổng trước/sau | `12-security.md` §1–4, tài liệu này §2 |
| Kiến trúc bảo mật | `12-security.md` §2, §6.1, §7, §8 |
| Migration + rollback | `database/migrations/V026–V028`, `database/rollback/V026–V028` (`12-security.md` §6.4, §7.10, §8.5) |
| API | `12-security.md` §6.2, §8.2; OpenAPI tại `/swagger` (Development) |
| Giao diện | Đăng nhập (mật khẩu/QR/passkey/2 lớp/quên mật khẩu); Cài đặt → Bảo mật; Quản trị → Chính sách bảo mật; Quản trị → Giám sát bảo mật |
| Kiểm thử | §5; `tests/Conbase.Tests`, `web/src/__tests__`, `web/e2e` |
| Bảng giám sát | `/admin/security-monitor` (`12-security.md` §8) |
| Hướng dẫn triển khai / sao lưu – phục hồi / ứng phó sự cố | `13-deployment-guide.md`, `14-backup-recovery.md`, `15-incident-response.md` |
| Danh sách thư viện & giấy phép | `12-security.md` §7.9 (Phase 5: 162 gói NuGet kể cả gián tiếp; gói mới ghim đều MIT; không có GPL/AGPL/SSPL/phi thương mại) |
| Rủi ro còn lại | §6 |

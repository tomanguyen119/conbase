# 13. Hướng dẫn triển khai an toàn (Deployment Guide)

Tài liệu bổ sung cho `08-roadmap-risks-deployment.md` §3, theo kết quả Security Phase 0–3 (`12-security.md`). Mọi thay đổi cấu hình production phải được **đánh giá ảnh hưởng, lập kế hoạch và phê duyệt** trước khi thực hiện; không bật mã hóa, xoay khóa hay thu hồi phiên hàng loạt khi chưa có kế hoạch.

## 1. Kiến trúc triển khai khuyến nghị

```
Internet ──HTTPS──► Reverse proxy (TLS 1.2+, HSTS) ──HTTP nội bộ──► Conbase.Api (Kestrel, phục vụ SPA + /api)
                                                                     │  runtime login (conbase_runtime)
                                                                     ▼
                                                          SQL Server (CSDL Conbase)  ◄── migration login (chỉ lúc triển khai)
                                                          Kho tệp: volume riêng, tuyệt đối, ngoài web root
```

* API và SPA cùng origin (cookie làm mới `cb_rt` là `SameSite=Strict`, `Path=/api/auth`).
* Khai báo IP reverse proxy trong `Security:ForwardedHeaders:KnownProxies`; nếu không, IP người dùng trong log và trong danh sách IP cho phép là IP của proxy.
* Nhiều instance: chỉ bật job nền ở một instance (`Jobs__Enabled=false` ở các instance còn lại). Cache quyền và cache phiên là cục bộ theo tiến trình (`12-security.md` §7.6, §6.6).

**Windows Server + IIS:** bộ script `deploy/windows-iis/` thực hiện kiến trúc này trên một máy chủ IIS (IIS in-process thay cho reverse proxy + Kestrel). Bộ này gồm build gói, cài IIS/HTTPS, đặt bí mật vào biến môi trường của application pool, và triển khai có sao lưu + `--migrate` + health check + rollback. Xem [`deploy/windows-iis/README.md`](../deploy/windows-iis/README.md).

## 2. Tài khoản CSDL (bắt buộc ở production)

1. DBA chạy một lần (thay mật khẩu bằng giá trị từ kho bí mật):
   ```bash
   sqlcmd -S <server> -U <dba> -C -b -i database/security/create-runtime-login.sql \
     -v DbName="Conbase" MigrationLogin="conbase_migrator" MigrationPassword="<từ kho bí mật>" \
        RuntimeLogin="conbase_app" RuntimePassword="<từ kho bí mật>"
   ```
2. Cấu hình (biến môi trường, không commit):
   | Khóa | Giá trị |
   |---|---|
   | `Database__ConnectionString` | chuỗi kết nối của **conbase_app** (runtime) |
   | `Database__MigrationConnectionString` | chuỗi kết nối của **conbase_migrator** – chỉ cấp cho bước triển khai |
   | `Database__RuntimeUser` | `conbase_app` |
   | `Database__AutoMigrate` | `false` |
3. Mỗi lần phát hành: `dotnet Conbase.Api.dll --migrate` (bước riêng của pipeline, có MigrationConnectionString) → khởi động API **không** có MigrationConnectionString.
4. Kiểm tra log khởi động: không có dòng `SECURITY: the runtime database account is ...`.

## 3. Bí mật

| Khóa | Yêu cầu |
|---|---|
| `Jwt__SigningKey` | ≥ 32 byte ngẫu nhiên; API không khởi động nếu thiếu/ngắn |
| `Security__SecretKey` | base64 của đúng 32 byte (`openssl rand -base64 32`); **đặt riêng**, không dùng chung với JWT |
| `Benchmark__PoolKey`, `Smtp__Password`, mật khẩu SQL | kho bí mật / biến môi trường của dịch vụ |

* Không ghi bí mật vào `appsettings.json`, log, ticket hay công cụ kiểm thử bên ngoài.
* Sao lưu `Jwt:SigningKey` và `Security:SecretKey` (kể cả khóa cũ còn trong thời gian giữ bản sao lưu) ở kho bí mật **tách khỏi** bản sao lưu CSDL.
* Xoay khóa: quy trình 5 bước ở `12-security.md` §7.3.

## 4. Cấu hình bảo mật khác

| Khóa | Production |
|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Production` |
| `AllowedHosts` | tên miền công khai |
| `Storage__RootPath` | đường dẫn **tuyệt đối** trên volume riêng (vd. `/var/lib/conbase/storage`), quyền chỉ cho tài khoản dịch vụ |
| `Security__Identity__AppUrl` | `https://…` (liên kết email, phê duyệt QR) |
| `Security__WebAuthn__RpId` / `Origins__0` | tên miền / origin https chính xác (trống = passkey tắt) |
| `Swagger__Enabled`, `Seed__Enabled` | `false` (Seed chỉ bật cho lần khởi tạo tenant đầu tiên) |
| `Security__Outbound__AllowPrivateNetworks` | `false` trừ khi LLM/HR chạy trong LAN (khi đó dùng `AllowedHosts` chính xác) |
| `Security__Identity__PermissionCacheSeconds` | 30 (giảm nếu nhiều node và cần thu hồi quyền nhanh hơn) |
| `Integrations__SePay__WebhookAllowedIps__0..n` | (V052, tùy chọn) chỉ nhận webhook SePay từ các IP SePay công bố (docs.sepay.vn → Tích hợp webhook → Danh sách IP; tại 18/12/2026: 172.236.138.20, 172.233.83.68, 171.244.35.2, 151.158.108.68, 151.158.109.79, 103.255.238.139, 45.57.137.67 và IPv6 2400:8905::2000:8cff:fe98:45cd, 2600:3c15::2000:8aff:fedd:874b – kiểm tra lại danh sách trên trang SePay trước khi bật; bật là thay đổi cấu hình production, cần đánh giá và phê duyệt). Trống = chỉ xác thực bằng khóa. Bật thì máy chủ phải thấy IP thật của người gửi (IIS in-process: có sẵn; sau reverse proxy khác: cấu hình forwarded headers trước) |
| `Integrations__SePay__ApiBaseUrl` | mặc định `https://my.sepay.vn/userapi` – không đổi. Máy chủ cần ra Internet tới `my.sepay.vn:443` để lấy bù; SePay cần gọi được `https://<tên miền>/api/integrations/sepay/webhook` |
| `RateLimit__WebhookPerMinute` | mặc định 300 yêu cầu/phút mỗi địa chỉ cho endpoint webhook |

Khi khởi động ngoài Development, API ghi cảnh báo `Configuration: …` cho mọi mục chưa đạt (chỉ tên khóa, không ghi giá trị) – xử lý hết trước khi mở cho người dùng.

## 5. Danh sách kiểm tra phát hành

- [ ] `dotnet test` (ứng dụng chạy bằng login ít quyền trong test) – đạt
- [ ] `cd web && npm ci && npm run typecheck && npm run lint && npm test && npm run build` – đạt
- [ ] `npm audit --omit=dev` = 0, `dotnet list package --vulnerable --include-transitive` = 0
- [ ] E2E (`web/e2e/*.e2e.cjs`) trên môi trường staging – đạt. Chạy liên tiếp cả 27 bộ sẽ chạm giới hạn đăng nhập theo IP (20/phút): trên staging đặt tạm `RateLimit__AuthPerMinute`/`RefreshPerMinute` cao cho lượt kiểm thử, **không** áp dụng cho production
- [ ] Sao lưu đầy đủ ngay trước `--migrate` (`14-backup-recovery.md`) và có script rollback của các migration mới
- [ ] Kiểm tra hộp đen `RATE_LIMIT_CHECK=1 node e2e/security-dast.e2e.cjs` trên staging (cần Swagger bật tạm; giữ giới hạn đăng nhập mặc định nhưng nâng tạm `RateLimit__PerMinute` vì công cụ gọi khoảng 800 endpoint trong một phút; chỉ chạy trên hệ thống của mình, có phê duyệt) – đạt
- [ ] Log khởi động không có cảnh báo `SECURITY:` / `Configuration:`
- [ ] `GET /health` = 200 qua reverse proxy; header CSP/HSTS có mặt

## 6. Rollback phát hành

1. Dừng API mới, khởi động lại bản trước (artefact cũ).
2. Nếu migration mới không tương thích ngược: chạy `database/rollback/V0xx__*.down.sql` theo thứ tự ngược **bằng tài khoản migration**, sau khi đã có bản sao lưu ngay trước đó.
3. Trường hợp dữ liệu hỏng: khôi phục theo `14-backup-recovery.md` §4 (cần phê duyệt – không tự ý ghi đè CSDL production).

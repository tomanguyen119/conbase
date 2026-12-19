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

## 7. Đường link đăng nhập theo doanh nghiệp (V083)

Từ V083, màn hình đăng nhập (mật khẩu, QR, passkey), quên mật khẩu và đăng ký nhà cung cấp **không còn ô mã doanh nghiệp**. Mỗi doanh nghiệp đăng nhập trên đường link riêng; API lấy doanh nghiệp từ tên miền của yêu cầu (`Host`), tra trong `core.TenantHost`.

**Bắt buộc ngay sau khi chạy V083 trên production**, nếu không người dùng sẽ thấy *“Đường dẫn này chưa được gán cho doanh nghiệp nào”*. Cần phê duyệt vì đây là thay đổi dữ liệu production. Chạy bằng tài khoản migration, sau khi đã sao lưu:

```sql
-- 1) xem mã doanh nghiệp hiện có (chỉ đọc)
SELECT Id, TenantCode, TenantName, Status FROM core.Tenant;
-- 2) gán link cho đúng doanh nghiệp (thay <MÃ_DOANH_NGHIỆP>; tên miền viết thường, không https://, không cổng)
INSERT core.TenantHost (TenantId, HostName)
SELECT Id, N'conbase.hronline.vn' FROM core.Tenant WHERE TenantCode = N'<MÃ_DOANH_NGHIỆP>';
-- 3) kiểm tra: GET https://conbase.hronline.vn/api/auth/site → {"resolved":true,"tenantName":"…"}
```

* Doanh nghiệp mới: thêm một dòng `core.TenantHost` cho tên miền riêng của doanh nghiệp đó (DNS + chứng chỉ + binding IIS cho tên miền đó, và thêm tên miền vào `AllowedHosts`).
* Tạm ngừng một link: `UPDATE core.TenantHost SET IsActive = 0 WHERE HostName = N'…'` (không xóa dữ liệu doanh nghiệp).
* Phương án tạm thay cho bước 2 khi chỉ có **một** doanh nghiệp: biến môi trường `Tenancy__DefaultTenantCode=<MÃ_DOANH_NGHIỆP>` – mọi tên miền chưa gán đều thuộc doanh nghiệp này. Không dùng khi có từ hai doanh nghiệp trở lên.
* Ứng dụng di động/khách cũ còn gửi `tenantCode` vẫn đăng nhập được trên link chưa gán; trên link đã gán, mã khác doanh nghiệp của link bị từ chối (400).
* Tên miền lấy từ header `Host` (IIS in-process: có sẵn). Header `X-Forwarded-Host` **không** được tin. Đặt API sau reverse proxy khác thì proxy phải giữ nguyên `Host`.
* Môi trường Development: `Seed:Hosts` (`localhost`, `127.0.0.1`) tự gán cho doanh nghiệp mẫu.

## 8. SQL Server 2014

Conbase chạy được trên SQL Server 2014 (bản 12.x, khuyến nghị SP3 + bản vá bảo mật cuối) mà **không đổi migration gốc** và không có bảng/chức năng riêng cho 2014.

### Cách hoạt động

- Lúc khởi động (và lúc chạy migration) ứng dụng đọc phiên bản máy chủ và `compatibility_level` của CSDL. Bản < 13 **hoặc** level < 130 → chế độ SQL 2014 (`SqlCompat.Legacy`). Có thể ép bằng `Database:SqlCompatibility` = `auto` (mặc định) | `legacy` | `modern`.
- SQL Server 2016+ giữ nguyên câu lệnh gốc (OPENJSON, FOR JSON, STRING_SPLIT…).
- Chế độ SQL 2014:
  - Danh sách/bộ dòng mà ứng dụng gửi dạng JSON được đổi sang XML trong C# và gửi bằng **tham số kiểu `xml`** (đọc bằng `@p.nodes()`; không ép kiểu trong câu lệnh để SQL không phân tích lại XML cho từng dòng).
  - STRING_AGG được thay bằng `FOR XML PATH` ở **cả hai** chế độ.
  - Payload JSON của sự kiện AI, lý do từ chối đề xuất… được dựng bằng nối chuỗi hoặc trong C#.
  - Dấu vân tay dự toán (băm SHA-256 nội dung khi duyệt BOQ và khi xuất dự toán) được tính trong C# (HASHBYTES của 2014 giới hạn 8 000 byte, không có FOR JSON).
- Migration chạy qua `LegacyMigrationRewriter` theo từng lô GO: `CREATE OR ALTER` → tạo khung + `ALTER`; `ISJSON` → `dbo.ConbaseIsJson`; định nghĩa chỉ số Report Studio (FOR JSON) → nối chuỗi với `dbo.ConbaseJsonString`. Hai hàm `dbo.Conbase*` được tạo trước migration đầu tiên (chỉ ở chế độ 2014). Checksum migration vẫn tính trên tệp gốc.
- Kịch bản rollback (`database/rollback/*.down.sql`) viết trực tiếp cho 2014 (không dùng `DROP … IF EXISTS`, `CREATE OR ALTER`); V095 rollback tự chọn `ISJSON` hoặc `dbo.ConbaseIsJson`.

### Kiểm thử

- `tests/Conbase.Tests/Unit/SqlCompatTests.cs`: mọi lô migration sau khi viết lại và mọi kịch bản rollback không còn cú pháp 2016+.
- Toàn bộ bộ kiểm thử backend chạy ở chế độ 2014 trên SQL mới hơn: `CONBASE_TEST_SQLCOMPAT=legacy dotnet test tests/Conbase.Tests`.
  SQL mới hơn ở mức tương thích 120 vẫn hiểu `JSON_VALUE`, `TRIM`, `STRING_AGG`… nên ở chế độ này `tests/Conbase.Tests/Infrastructure/Sql2014Guard.cs`
  kiểm mọi câu lệnh trước khi gửi và báo lỗi nếu còn hàm 2016+ (ngoài chuỗi ký tự và chú thích). Cần thiết vì SQL 2014 biên dịch cả câu lệnh:
  hàm 2016+ nằm trong nhánh bị tắt bằng tham số vẫn làm câu lệnh lỗi. Lỗi kiểu này đã gặp trên SQL 2014 thật (gửi email duyệt theo tùy chọn người dùng).
- Trên SQL Server 2014 Express thật: workflow `.github/workflows/sql-server-compat.yml` (Windows, ma trận 2014 / 2022). Ngoài lỗi trên, lượt chạy đầu
  còn tìm ra lỗi chỉ có trên Windows: khóa EC không hợp lệ (thông báo đẩy, passkey) ném `PlatformNotSupportedException` thay vì `CryptographicException`
  → trước đây thành 500; nay là lỗi kiểm tra 400.
- Diễn tập cài đặt: CSDL mức tương thích 120, tài khoản migration / runtime tách riêng, `--migrate` 101/101, chế độ Production (giới hạn đăng nhập 20/phút/IP),
  bộ nạp `deploy/windows-iis/nap-du-lieu-10-du-an.ps1` (cùng `sim/`): 10/10 dự án chạy hết mọi pha.

### Deadlock (SQL 1205) khi nhiều người ghi cùng lúc

Không phụ thuộc phiên bản SQL. `ErrorHandlingMiddleware` trả 503 thay vì 500:
- `DB_DEADLOCK` (kèm `Retry-After: 1`): giao dịch của yêu cầu đã bị SQL hoàn tác, chưa lưu gì trong giao dịch đó → gửi lại được.
- `DB_DEADLOCK_AFTER_SAVE` (không `Retry-After`): yêu cầu đã commit giao dịch (`DbSession.CommittedTransactions`), deadlock rơi vào bước đọc lại sau đó →
  dữ liệu đã lưu, không gửi lại. Gặp một lần trong diễn tập (đọc lại phụ lục giá sau khi trình): phụ lục ở trạng thái chờ duyệt, đúng một phiên duyệt.
- Giới hạn: lệnh ghi chạy ngoài `InTransactionAsync` không được đếm – nếu yêu cầu như vậy gặp deadlock ở một lệnh sau, phần đã ghi trước đó vẫn được lưu dù mã trả về là `DB_DEADLOCK`.
- Kiểm thử: `tests/Conbase.Tests/Integration/DeadlockResponseTests.cs` tạo deadlock thật trên SQL kiểm thử cho cả hai trường hợp.

### Giới hạn và rủi ro cần biết

| Mục | Ảnh hưởng |
|---|---|
| SQL Server 2014 hết hỗ trợ mở rộng (bản vá bảo mật) từ 09/07/2024 | Không còn bản vá cho lỗ hổng mới. Chỉ dùng trong mạng nội bộ, không mở cổng 1433 ra Internet, sao lưu thường xuyên; lên kế hoạch nâng cấp. |
| Windows Server 2016 hết hỗ trợ mở rộng 12/01/2027; .NET 8 hết hỗ trợ 10/11/2026 | Lên kế hoạch nâng cấp hệ điều hành và runtime. |
| `dbo.ConbaseIsJson` chỉ kiểm tra dấu ngoặc đầu/cuối | Ràng buộc CHECK cột JSON yếu hơn ISJSON; ứng dụng luôn ghi JSON hợp lệ (System.Text.Json) nên không ảnh hưởng dữ liệu do ứng dụng tạo. |
| Ký tự điều khiển không hợp lệ trong XML (U+0000–U+001F trừ tab, xuống dòng) | Bị bỏ khi gửi danh sách lên SQL 2014. |
| Khóa chỉ mục tối đa 900 byte | Khi tạo chỉ mục SQL 2014 chỉ cảnh báo; ghi một dòng vượt 900 byte vào cột khóa sẽ lỗi. Chỉ mục duy nhất `mat.Material (TenantId, NormalizedKey)` là chỉ mục duy nhất có thể chạm giới hạn: từ V101 khóa vật tư tối đa 446 ký tự (8 + 446 × 2 = 900 byte), khóa cũ dài hơn được cắt khi chạy migration. Các chỉ mục còn lại đều trên cột ngắn. |
| Dấu vân tay dự toán tính khác cách giữa 2014 và 2016+ | Nếu sau này nâng CSDL từ 2014 lên 2016+ (level ≥ 130), BOQ đã duyệt / dự toán đã chốt trước đó sẽ được báo "nội dung đã thay đổi" khi kiểm tra; cần duyệt/chốt lại sau nâng cấp (hoặc giữ `Database:SqlCompatibility=legacy` cho tới khi làm việc này). |

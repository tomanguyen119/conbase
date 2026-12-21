# Triển khai CONBASE trên Windows Server + IIS

Bộ script này đưa CONBASE lên **một máy chủ Windows Server 2019/2022 chạy IIS 10**: API .NET 8 và giao diện React chạy cùng một site HTTPS, dữ liệu nằm trên SQL Server. Bộ này áp dụng nguyên các yêu cầu của `docs/13-deployment-guide.md`:
* tài khoản CSDL tách riêng cho migration và runtime;
* bí mật không nằm trong tệp;
* sao lưu trước mỗi lần migration;
* có đường quay lại bản trước.

| Tệp | Chạy ở đâu | Dùng khi nào |
|---|---|---|
| `build-release.ps1` | máy build (Windows hoặc Linux, có .NET 8 SDK + Node.js 24 LTS (hoặc 22.12+)) | mỗi lần phát hành → `artifacts\conbase-<phiên bản>.zip` |
| `install-iis.ps1` | máy chủ, **một lần** (chạy lại an toàn) | cài IIS, tạo pool/site/HTTPS, thư mục và phân quyền |
| `set-secrets.ps1` | máy chủ | đặt khóa, chuỗi kết nối, mật khẩu (không bao giờ in ra màn hình) |
| `deploy.ps1` | máy chủ, mỗi lần phát hành | sao lưu → migration → chuyển bản → kiểm tra; `-Rollback` để quay lại |
| `conbase.settings.example.psd1` | máy chủ | mẫu cấu hình **không bí mật** → sao chép thành `conbase.settings.psd1` |
| `web.config` | đi kèm gói | ASP.NET Core Module V2 in-process, bỏ WebDAV, giới hạn upload 2 GiB, chặn TRACE |
| `Conbase.Iis.psm1` | – | hàm dùng chung |

Các script trên máy chủ chạy bằng **Windows PowerShell 5.1 với quyền Administrator** (`powershell.exe`, không phải `pwsh`).

## 1. Kiến trúc trên một máy chủ

```
Internet ──443/HTTPS──► IIS site "conbase" (SNI, chứng chỉ của tên miền)
           80/HTTP ───► site "conbase-http-redirect" ──301──► https://<tên miền>
                              │ ASP.NET Core Module V2, in-process
                              ▼
                        w3wp (pool "conbase", ApplicationPoolIdentity, AlwaysRunning)
                        D:\Conbase\releases\<phiên bản>\   ← mỗi bản một thư mục, site trỏ vào bản đang chạy
                              │ login conbase_app (runtime, quyền tối thiểu)
                              ▼
                        SQL Server ◄── login conbase_migrator (chỉ deploy.ps1 dùng, lúc --migrate + sao lưu)
                        E:\ConbaseData\storage  ← kho tệp, ngoài thư mục site, chỉ pool được ghi
```

* IIS in-process thấy đúng IP người dùng, nên **không cần** `KnownProxies`. Chỉ khai báo `Security__ForwardedHeaders__KnownProxies__0` khi phía trước IIS còn load balancer, WAF hoặc CDN.
* Pool được đặt các thông số sau để job nền (SLA, nhắc hạn, đồng bộ HR, lịch báo cáo…) chạy liên tục và không bao giờ có hai tiến trình chạy job cùng lúc:
  * `AlwaysRunning`;
  * không idle timeout;
  * không recycle định kỳ 29 giờ;
  * không chồng tiến trình khi recycle.
* **Chỉ một máy chủ** được đặt `Jobs__Enabled=true`. Nếu sau này chạy nhiều node, mọi node khác phải đặt `false`.

## 2. Chuẩn bị máy chủ (một lần)

1. **Windows Server 2019/2022**, cập nhật Windows Update. Ổ dữ liệu riêng cho kho tệp và bản sao lưu là tốt nhất.
2. **SQL Server 2019/2022** (Standard/Enterprise; Express dùng được nhưng giới hạn 10 GB/CSDL và không nén bản sao lưu → `deploy.ps1 -NoCompression`). Bật TLS cho kết nối SQL nếu SQL ở máy khác.
3. **.NET 8 Hosting Bundle**: tải "ASP.NET Core Runtime 8.0.x – Windows Hosting Bundle" từ trang chính thức `dotnet.microsoft.com/download/dotnet/8.0`.
   * Cài **sau** IIS. Nếu đã cài trước IIS, chạy lại trình cài với *Repair*.
   * Sau đó chạy `net stop was /y` và `net start w3svc`.
   * Mỗi lần .NET 8 có bản vá bảo mật, cài bản Hosting Bundle mới theo cùng cách.
4. **Chứng chỉ TLS** cho tên miền:
   * Nhập vào `Cert:\LocalMachine\My`, kèm private key.
   * Ghi lại thumbprint: `Get-ChildItem Cert:\LocalMachine\My`.
   * Có thể dùng chứng chỉ thương mại hoặc Let's Encrypt (ví dụ win-acme). Nhớ gia hạn tự động.
5. **DNS**: bản ghi A/AAAA của tên miền trỏ về máy chủ. **Tường lửa**: chỉ mở 443 (và 80 cho chuyển hướng); **không** mở 1433 ra Internet.
6. **TLS hệ điều hành**: tắt TLS 1.0/1.1 và các bộ mã yếu. Đây là thay đổi toàn máy (registry/IIS Crypto) và cần khởi động lại, nên đánh giá ảnh hưởng tới các ứng dụng khác trên máy trước khi làm.

## 3. Cơ sở dữ liệu và tài khoản (DBA, một lần)

```powershell
# 1) tạo CSDL (DBA, Windows auth)
sqlcmd -S localhost -E -C -Q "CREATE DATABASE [Conbase]"
# 2) hai login: migration (db_owner của CSDL này) và runtime (chỉ role conbase_runtime) – mật khẩu lấy từ kho bí mật
sqlcmd -S localhost -E -C -b -i database\security\create-runtime-login.sql `
  -v DbName="Conbase" MigrationLogin="conbase_migrator" MigrationPassword="<từ kho bí mật>" `
     RuntimeLogin="conbase_app" RuntimePassword="<từ kho bí mật>"
```

Thư mục `database\` nằm sẵn trong gói zip. Lệnh có mật khẩu sẽ bị lưu trong lịch sử PowerShell: chạy xong thì `Clear-History` và xóa tệp `(Get-PSReadLineOption).HistorySavePath`, hoặc nhập mật khẩu qua biến `Read-Host -AsSecureString`.

Thư mục sao lưu (ví dụ `E:\SqlBackup`) phải ghi được bởi **tài khoản dịch vụ SQL Server**, không phải bởi tài khoản IIS.

## 4. Cài IIS và cấu hình

```powershell
# trên máy chủ, giải nén gói zip vào ví dụ C:\conbase-kit, rồi:
cd C:\conbase-kit\deploy
Copy-Item conbase.settings.example.psd1 conbase.settings.psd1
notepad conbase.settings.psd1            # tên miền, thumbprint, đường dẫn, SMTP…  (KHÔNG ghi bí mật vào đây)
powershell -ExecutionPolicy Bypass -File .\install-iis.ps1
```

`install-iis.ps1` làm các việc sau:
* cài các role service cần thiết (có Application Initialization và HTTP Redirection; không có WebDAV, không nén động của IIS – nén gzip/brotli do chính ứng dụng làm, xem dưới);
* kiểm tra Hosting Bundle;
* tạo pool `conbase`, site HTTPS (SNI) và site chuyển hướng cổng 80;
* tạo `RootPath\releases`, `RootPath\logs` và kho tệp;
* phân quyền: pool chỉ **đọc** thư mục bản phát hành và chỉ **ghi** kho tệp. Kho tệp mới tạo được gỡ quyền thừa kế, chỉ còn Administrators, SYSTEM và pool;
* ghi cấu hình không bí mật vào **biến môi trường của application pool** (trong `applicationHost.config`, ngoài thư mục site), nên các lần triển khai sau không ghi đè cấu hình.

**Bí mật** — chạy với quyền Administrator:

```powershell
.\set-secrets.ps1 -Generate -ExportTo "$env:USERPROFILE\Desktop\conbase-keys.txt"
#   → Jwt__SigningKey (48 byte), Security__SecretKey (đúng 32 byte), Benchmark__PoolKey. Chép tệp vào kho bí mật rồi XÓA tệp.
.\set-secrets.ps1 -Name Database__ConnectionString
#   Server=localhost;Database=Conbase;User Id=conbase_app;Password=…;Encrypt=True;TrustServerCertificate=True
#   (TrustServerCertificate=True chỉ chấp nhận khi SQL cùng máy; SQL ở máy khác → cài chứng chỉ cho SQL và bỏ tùy chọn này)
.\set-secrets.ps1 -Name Smtp__Password          # nếu dùng SMTP
.\set-secrets.ps1 -SaveMigrationConnection
#   Server=localhost;Database=Conbase;User Id=conbase_migrator;Password=…;Encrypt=True;TrustServerCertificate=True
#   lưu mã hóa DPAPI cho đúng tài khoản Windows đang chạy, trên đúng máy này – KHÔNG nằm trong IIS
.\set-secrets.ps1 -List                         # chỉ hiện tên biến
```

Một số lưu ý:
* Không có giá trị bí mật nào được in ra, ghi vào transcript hay nằm trong `conbase.settings.psd1`. `Read-ConbaseSettings` từ chối tệp cấu hình có tên khóa giống bí mật.
* `Jwt__SigningKey` và `Security__SecretKey` **không bao giờ bị ghi đè** bởi script. Đổi khóa phải theo quy trình xoay khóa ở `docs/12-security.md` §7.3.
* Sao lưu hai khóa này ở kho bí mật, **tách khỏi** bản sao lưu CSDL. Mất `Security__SecretKey` nghĩa là không giải mã được TOTP và các kết nối đã lưu.
* Chuỗi kết nối migration chỉ dùng được bởi tài khoản Windows đã lưu nó. Ai chạy `deploy.ps1` thì người đó chạy `-SaveMigrationConnection`.

## 5. Lần triển khai đầu tiên và tenant đầu tiên

```powershell
# Bật tạo tenant đầu tiên tạm thời
# sửa conbase.settings.psd1: Seed__Enabled = 'true' (và Seed__TenantCode/TenantName/AdminUserName/AdminEmail nếu muốn), rồi:
.\install-iis.ps1 -SkipFeatures
.\set-secrets.ps1 -Name Seed__AdminPassword     # mật khẩu mạnh, dùng một lần
.\deploy.ps1 -Package C:\drop\conbase-<phiên bản>.zip -BackupDir E:\SqlBackup
```

Lần chạy đầu tiên, migration tạo toàn bộ lược đồ và cấp quyền cho `conbase_app`; ứng dụng tạo tenant, công ty và tài khoản quản trị. Sau đó làm ngay các việc sau:
1. Đăng nhập bằng tài khoản quản trị. **Đổi mật khẩu** và **bật MFA**.
2. Đặt `Seed__Enabled = 'false'`, chạy `.\install-iis.ps1 -SkipFeatures`, rồi `.\set-secrets.ps1 -Remove Seed__AdminPassword`.
3. Áp dụng thay đổi bằng cách recycle pool: `Restart-WebAppPool conbase`.

## 6. Mỗi lần phát hành

**Máy build:**

```powershell
git pull; pwsh ./deploy/windows-iis/build-release.ps1        # từ chối nếu còn thay đổi chưa commit
```

Lệnh này chạy `npm ci`, typecheck, lint, unit test, `vite build` và `dotnet publish` (win-x64, framework-dependent). Gói được tạo kèm `SHA256SUMS`, và không chứa `appsettings.Development.json` hay source map. Test backend cần SQL Server, nên chạy ở CI/staging hoặc thêm `-RunBackendTests`.

**Máy chủ:** chép `conbase-<phiên bản>.zip` và `.zip.sha256` lên, rồi chạy:

```powershell
.\deploy.ps1 -Package C:\drop\conbase-<phiên bản>.zip -BackupDir E:\SqlBackup [-StorageBackupDir F:\Backup\storage]
```

`deploy.ps1` chạy theo thứ tự:
1. Kiểm tra SHA-256 của zip và của từng tệp.
2. Giải nén vào `releases\<phiên bản>`.
3. Hiện kế hoạch và yêu cầu gõ tên site để xác nhận.
4. Đặt `app_offline.htm`: người dùng thấy trang bảo trì.
5. `BACKUP DATABASE … WITH CHECKSUM` cộng `RESTORE VERIFYONLY`. Có `-StorageBackupDir` thì sao chép thêm kho tệp.
6. `dotnet Conbase.Api.dll --migrate` bằng login migration. Login này chỉ được truyền vào riêng tiến trình đó.
7. Chuyển site sang thư mục mới, recycle pool.
8. Kiểm tra `GET /health` = `healthy` và các header CSP/HSTS. Quét Event Log *Application* để tìm cảnh báo `SECURITY:` / `Configuration:`.
9. Ghi `releases\history.json`, dọn bớt bản cũ (giữ `KeepReleases`).

Xử lý lỗi:
* **Sao lưu hoặc migration lỗi**: site **không** chuyển, bản cũ chạy lại ngay.
* **Health check lỗi sau khi chuyển**: site tự trỏ lại **tệp** bản trước. CSDL giữ nguyên; xem §8.

Mỗi lần chạy có transcript ở `RootPath\logs\deploy-<thời điểm>.log`.

Thời gian ngừng dịch vụ bằng thời gian sao lưu cộng migration. Nên triển khai ngoài giờ làm việc và báo trước cho người dùng.

## 7. Sau khi lên production – kiểm tra

- [ ] `https://<tên miền>/health` → `{"status":"healthy"}`; `http://<tên miền>` chuyển 301 sang https
- [ ] Event Viewer › Windows Logs › Application: không có `SECURITY:` hay `Configuration:` từ lần khởi động mới nhất. API ghi cảnh báo tại đây, chỉ có tên khóa, không có giá trị.
- [ ] Header phản hồi có `Content-Security-Policy`, `Strict-Transport-Security`, `X-Content-Type-Options`; không có `Server` / `X-Powered-By`
- [ ] Đăng nhập quản trị có MFA. `Seed__Enabled=false`, không còn `Seed__AdminPassword` (`.\set-secrets.ps1 -List`)
- [ ] Swagger tắt: `/swagger` trả về trang SPA, không phải tài liệu API
- [ ] Sao lưu định kỳ CSDL và kho tệp đã lên lịch theo `docs/14-backup-recovery.md`, có lịch khôi phục thử. `deploy.ps1` chỉ sao lưu lúc triển khai.
- [ ] Giám sát uptime gọi `/health` mỗi 1–5 phút. Việc này cũng khởi động ứng dụng sau khi Windows khởi động lại nếu Application Initialization chưa kịp gọi.
- [ ] Kiểm tra hộp đen `security-dast.e2e.cjs` trên **staging** (không chạy trên production; cần phê duyệt) – `docs/13-deployment-guide.md` §5

## 8. Quay lại bản trước

```powershell
.\deploy.ps1 -Rollback          # trỏ site về bản đã chạy trước đó (tệp), recycle, health check
```

* Lệnh này chỉ đổi **tệp ứng dụng**. Nếu các migration của bản mới chỉ **thêm** bảng/cột (xem danh sách `V0xx` mới trong bản phát hành), bản trước vẫn chạy được trên lược đồ mới và chỉ cần bước này. Nếu có migration đổi tên hoặc xóa cột mà bản trước đang dùng, xem mục dưới.
* Nếu bắt buộc phải gỡ migration:
  * chạy `database\rollback\V0xx__*.down.sql` theo thứ tự ngược, bằng **login migration**;
  * trước đó phải có bản sao lưu mới;
  * cần phê duyệt.
* Khôi phục cả CSDL từ bản `.bak` sẽ **mất dữ liệu phát sinh sau thời điểm sao lưu**. Chỉ làm khi có phê duyệt, theo `docs/14-backup-recovery.md` §4. Script không bao giờ tự làm việc này.

## 9. Xử lý sự cố

| Hiện tượng | Nguyên nhân thường gặp | Cách xử lý |
|---|---|---|
| 500.19 | thiếu Hosting Bundle / cài trước IIS | cài lại Hosting Bundle (*Repair*), `iisreset` |
| 500.30 / 500.31 | ứng dụng không khởi động (thiếu `Jwt__SigningKey`, sai chuỗi kết nối, login runtime chưa có quyền) | Event Log *Application*. Nếu chưa đủ: tạm đặt `stdoutLogEnabled="true"` trong `web.config` của bản đang chạy (log ghi vào `RootPath\logs`), xem xong **tắt lại** |
| 503 kéo dài | pool dừng do lỗi khởi động liên tục (Rapid-Fail Protection) | sửa nguyên nhân, `Start-WebAppPool conbase` |
| 405 với PUT/DELETE | WebDAV của máy chủ chặn | `Uninstall-WindowsFeature Web-DAV-Publishing` |
| 413 khi tải tệp lớn | vượt giới hạn | tài liệu 50 MB, BIM 2 GiB là giới hạn của ứng dụng; IIS đã cho phép 2 GiB + 1 MiB |
| Không gửi được e-mail | `Smtp__*` | kiểm tra cổng 587 ra ngoài, `Smtp__Password` |
| Job nền không chạy sau khi khởi động lại máy | chưa có request đầu tiên | kiểm tra Application Initialization đã cài; giám sát `/health` |
| `deploy.ps1`: `Key not valid for use in specified state` | tệp migration DPAPI do tài khoản khác tạo | chạy lại `set-secrets.ps1 -SaveMigrationConnection` bằng tài khoản đang deploy |

## 10. Site demo có dữ liệu mẫu

Có thể dựng thêm một site demo trên cùng máy chủ, tách riêng hoàn toàn khỏi production: dùng tệp cấu hình thứ hai `-SettingsFile`, CSDL `Conbase_Demo`, khóa và tài khoản SQL riêng, `Jobs__Enabled = 'false'`.
Sau đó nạp dữ liệu mẫu bằng `database/demo/seed-demo-data.sql`.
Xem các bước tại [database/demo/README.md](../../database/demo/README.md).

### 10a. Windows Server 2016 + SQL Server 2014 và dữ liệu 10 dự án

Cài chính thức trên WS2016 + SQL 2014 Standard: [HUONG-DAN-CAI-DAT-WS2016-SQL2014.md](HUONG-DAN-CAI-DAT-WS2016-SQL2014.md), cấu hình `conbase-ws2016-sql2014.settings.psd1`.
Dữ liệu vận hành đầy đủ cho 10 dự án được nạp qua API thật bằng `nap-du-lieu-10-du-an.ps1` (cần gói build với
`build-release.ps1 -NodeZip <node-vX-win-x64.zip>`, có `SHASUMS256.txt` cạnh zip – gói có thêm thư mục `dataloader\`).

## 11. Giới hạn đã biết

* Script đã được kiểm tra cú pháp bằng parser PowerShell. `build-release.ps1` đã chạy thật trên máy build. Các lệnh IIS (`Microsoft.Web.Administration`, `Install-WindowsFeature`, `icacls`, DPAPI) **chưa** chạy được trong môi trường phát triển (Linux), nên **chạy thử toàn bộ quy trình trên máy chủ staging** trước khi dùng cho production.
* Một máy chủ, một instance. Nếu muốn mở rộng nhiều node, xem `docs/13-deployment-guide.md` §1 (cache quyền/phiên cục bộ, job nền một node).

## Nén phản hồi (BAD-032)

Ứng dụng tự nén phản hồi JSON và tệp giao diện (brotli nếu trình duyệt hỗ trợ, nếu không thì gzip, mức nén nhanh) – không cần cài
"Dynamic Content Compression" của IIS; `web.config` tắt nén của IIS để không nén hai lần. Phản hồi đăng nhập / cổng khách hàng
(`/api/auth`, `/api/portal`, `/api/client-portal`) không bao giờ được nén (phòng tấn công BREACH vì có token).
Tắt khi cần chẩn đoán: biến môi trường application pool `ResponseCompression__Enabled=false`, rồi tái chế pool.
Nếu đặt reverse proxy / CDN phía trước, để proxy chuyển nguyên `Content-Encoding` (không nén lại, không giải nén).

# Cài CONBASE demo lên Windows Server 2016 – tên miền demo.conbase.vn

Hướng dẫn từng bước cho **một máy chủ Windows Server 2016** chạy IIS 10 và SQL Server trên cùng máy.

**Cần có:**
- gói `conbase-<phiên bản>.zip` và tệp `conbase-<phiên bản>.zip.sha256` đi kèm;
- tệp `seed-demo-data.sql` (dữ liệu mẫu, không bắt buộc);
- bộ script trong thư mục `deploy\` của gói.

> **Lưu ý về Windows Server 2016**
> - Bộ script đã được thử trên Windows Server 2019/2022. Windows Server 2016 có IIS 10, Windows PowerShell 5.1 và các tính năng IIS cần dùng, và .NET 8 hỗ trợ hệ điều hành này. Dù vậy, hãy làm đúng thứ tự và kiểm tra kỹ sau mỗi bước.
> - Windows Server 2016 hết hỗ trợ mở rộng vào **tháng 1/2027**. Chỉ nên dùng máy này cho demo và lên kế hoạch chuyển sang 2022.
> - Site demo chạy với `Jobs__Enabled=false`: không gửi e-mail, không chạy lịch nền. Dữ liệu mẫu có e-mail và lịch hẹn giả; tắt jobs để chúng không bị gửi đi thật.
> - **Không gửi mật khẩu, khóa, chuỗi kết nối hay token qua chat/e-mail.** Mọi bí mật đều nhập trực tiếp trên máy chủ bằng `set-secrets.ps1`.

Mọi lệnh PowerShell bên dưới đều chạy trong **Windows PowerShell 5.1** (không dùng PowerShell 7), mở bằng **Run as Administrator**.

---

## Bước 0 – Chuẩn bị máy chủ

1. Chạy **Windows Update** đến khi không còn bản cập nhật, rồi khởi động lại.
2. Kiểm tra phiên bản PowerShell. Kết quả phải là `5.1.x`:
   ```powershell
   $PSVersionTable.PSVersion
   ```
3. Bật TLS 1.2 cho PowerShell trong phiên này, để tải tệp từ Internet không bị lỗi:
   ```powershell
   [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
   ```

## Bước 1 – DNS và tường lửa

1. Tại nơi quản lý tên miền `conbase.vn`, tạo **bản ghi A**: `demo` → IP công khai của máy chủ. Chờ bản ghi có hiệu lực, rồi kiểm tra:
   ```powershell
   Resolve-DnsName demo.conbase.vn
   ```
2. Trên router/firewall, mở cổng **80** và **443** vào máy chủ.
   - **Không** mở cổng 1433 (SQL Server) ra Internet.
   - Mở cổng trên Windows Firewall:
   ```powershell
   New-NetFirewallRule -DisplayName 'HTTP 80'  -Direction Inbound -Protocol TCP -LocalPort 80  -Action Allow
   New-NetFirewallRule -DisplayName 'HTTPS 443' -Direction Inbound -Protocol TCP -LocalPort 443 -Action Allow
   ```
3. Bước kiểm tra sức khỏe sau deploy gọi `https://demo.conbase.vn/health` **từ chính máy chủ**. Nhiều router không cho máy trong mạng gọi ngược vào IP công khai của chính mình (NAT loopback). Để tránh lỗi này, thêm dòng sau vào `C:\Windows\System32\drivers\etc\hosts` trên máy chủ:
   ```
   127.0.0.1  demo.conbase.vn
   ```

## Bước 2 – Giải nén gói và kiểm tra toàn vẹn

1. Chép `conbase-<phiên bản>.zip` và `.zip.sha256` vào cùng một thư mục, ví dụ `C:\conbase-kit\`. Hai tệp **phải nằm cạnh nhau**, vì `deploy.ps1` tự kiểm tra mã băm.
2. So sánh mã băm. Hai dòng in ra phải giống hệt nhau:
   ```powershell
   cd C:\conbase-kit
   (Get-FileHash .\conbase-*.zip -Algorithm SHA256).Hash
   Get-Content .\conbase-*.zip.sha256
   ```
3. Bỏ cờ “tải từ Internet” rồi giải nén phần script:
   ```powershell
   Get-ChildItem C:\conbase-kit | Unblock-File
   Expand-Archive .\conbase-*.zip -DestinationPath C:\conbase-kit\pkg
   Get-ChildItem C:\conbase-kit\pkg -Recurse | Unblock-File
   cd C:\conbase-kit\pkg\deploy
   $cfg = '.\conbase-demo.settings.psd1'
   ```
   - Giữ nguyên tệp zip. `deploy.ps1` nhận **tệp zip**, không nhận thư mục đã giải nén.

## Bước 3 – Cài IIS

```powershell
.\install-iis.ps1 -SettingsFile $cfg
```

Lần chạy này làm các việc sau:
- cài các role IIS cần thiết, không có WebDAV;
- tạo app pool `conbase-demo` (No Managed Code) và site `conbase-demo` với host `demo.conbase.vn`;
- tạo thư mục `C:\ConbaseDemo` và `C:\ConbaseDemoData\storage`, rồi đặt quyền chỉ cho app pool.

Script sẽ cảnh báo “chưa có CertThumbprint” và có thể báo thiếu Hosting Bundle. Hai cảnh báo này được xử lý ở Bước 4 và Bước 5.

## Bước 4 – Cài .NET 8 Hosting Bundle (sau IIS)

1. Tải **“ASP.NET Core Runtime 8.0.x – Windows Hosting Bundle”** (bản 8.0 mới nhất) từ trang chính thức `https://dotnet.microsoft.com/download/dotnet/8.0`.
2. Cài đặt, rồi khởi động lại IIS:
   ```powershell
   net stop was /y
   net start w3svc
   ```
3. Chạy lại script để kiểm tra:
   ```powershell
   .\install-iis.ps1 -SettingsFile $cfg -SkipFeatures
   ```
   Cảnh báo Hosting Bundle phải hết.
- Mỗi lần .NET 8 ra bản vá bảo mật, cài bản Hosting Bundle mới theo đúng cách trên.

## Bước 5 – Chứng chỉ HTTPS cho demo.conbase.vn

`deploy.ps1` kiểm tra sức khỏe qua **HTTPS**, nên phải gắn chứng chỉ **trước** lần deploy đầu tiên. Chọn một trong hai cách:

**Cách A – có sẵn tệp .pfx** (chứng chỉ thương mại hoặc wildcard `*.conbase.vn`):
```powershell
$p = Read-Host 'Mật khẩu .pfx' -AsSecureString
Import-PfxCertificate -FilePath C:\certs\demo.conbase.vn.pfx -CertStoreLocation Cert:\LocalMachine\My -Password $p
Get-ChildItem Cert:\LocalMachine\My | Format-List Subject, NotAfter, Thumbprint
```

**Cách B – Let's Encrypt bằng win-acme** (miễn phí, tự gia hạn):
1. Tải win-acme (`wacs.exe`, bản x64 cho .NET) từ trang chính thức `https://www.win-acme.com`, rồi giải nén vào `C:\win-acme`.
2. Chạy `C:\win-acme\wacs.exe` → **N** (tạo chứng chỉ mới, mặc định) → chọn site **conbase-demo** → chọn host `demo.conbase.vn` → đồng ý điều khoản và nhập e-mail nhận thông báo.
3. win-acme tự gắn chứng chỉ vào binding 443 và tạo lịch gia hạn tự động.
- Nếu bước xác thực HTTP thất bại, đặt `HttpRedirect = $false` trong `conbase-demo.settings.psd1`, chạy `.\install-iis.ps1 -SettingsFile $cfg -SkipFeatures`, chạy lại win-acme, rồi bật lại `$true`.

**Sau đó**, với cả hai cách:
1. Mở `conbase-demo.settings.psd1` bằng Notepad.
2. Điền thumbprint, ví dụ `CertThumbprint = 'A1B2...'`. Đây là chuỗi 40 ký tự hex, không có dấu cách.
3. Lưu tệp, rồi chạy:
   ```powershell
   notepad $cfg
   .\install-iis.ps1 -SettingsFile $cfg -SkipFeatures
   ```
- Với Let's Encrypt, thumbprint đổi mỗi lần gia hạn (khoảng 60 ngày một lần). win-acme tự cập nhật binding IIS. Thumbprint trong tệp cấu hình chỉ cần sửa khi chạy lại `install-iis.ps1`.

## Bước 6 – SQL Server và hai tài khoản đăng nhập

1. Cài **SQL Server 2019 hoặc 2022**.
   - Express dùng được cho demo, nhưng giới hạn 10 GB mỗi CSDL và không nén bản sao lưu. Khi dùng Express, thêm `-NoCompression` lúc deploy có sao lưu.
   - Chế độ xác thực: **Mixed Mode** (SQL Server and Windows Authentication).
2. Trong **SSMS**, kết nối bằng tài khoản quản trị rồi chạy đoạn sau. Thay hai mật khẩu bằng mật khẩu mạnh, **khác nhau**:
   ```sql
   CREATE DATABASE Conbase_Demo;
   GO
   CREATE LOGIN conbase_demo_migrator WITH PASSWORD = N'<mật khẩu mạnh 1>', CHECK_POLICY = ON, DEFAULT_DATABASE = Conbase_Demo;
   CREATE LOGIN conbase_demo_app      WITH PASSWORD = N'<mật khẩu mạnh 2>', CHECK_POLICY = ON, DEFAULT_DATABASE = Conbase_Demo;
   GO
   USE Conbase_Demo;
   CREATE USER conbase_demo_migrator FOR LOGIN conbase_demo_migrator;
   ALTER ROLE db_owner ADD MEMBER conbase_demo_migrator;
   CREATE USER conbase_demo_app FOR LOGIN conbase_demo_app;   -- quyền runtime do migration cấp (Database__RuntimeUser)
   GO
   ```
   - Hai tài khoản có vai trò khác nhau:
     - `conbase_demo_migrator` chỉ dùng khi deploy và **không** nằm trong IIS;
     - `conbase_demo_app` là tài khoản ứng dụng dùng khi chạy, **không** phải db_owner.
   - Không dùng `sa`.

## Bước 7 – Đặt các bí mật (không ghi ra màn hình)

Chạy trong `C:\conbase-kit\pkg\deploy`:

```powershell
# 1. Sinh khóa JWT, khóa mã hóa và khóa benchmark.
#    Lưu bản sao để cất vào kho bí mật, rồi XÓA tệp này.
.\set-secrets.ps1 -Generate -SettingsFile $cfg -ExportTo C:\Users\Administrator\Desktop\conbase-demo-keys.txt

# 2. Chuỗi kết nối runtime (login conbase_demo_app). Script hỏi giá trị ở chế độ ẩn.
.\set-secrets.ps1 -Name Database__ConnectionString -SettingsFile $cfg
#    Nhập: Server=localhost;Database=Conbase_Demo;User Id=conbase_demo_app;Password=<mật khẩu mạnh 2>;Encrypt=True;TrustServerCertificate=True

# 3. Mật khẩu admin đầu tiên của site demo (ít nhất 10 ký tự, không dùng Admin@123456).
.\set-secrets.ps1 -Name Seed__AdminPassword -SettingsFile $cfg

# 4. Chuỗi kết nối migration (login conbase_demo_migrator).
#    Lưu vào tệp riêng, chỉ Administrators đọc được, KHÔNG đưa vào IIS.
.\set-secrets.ps1 -SaveMigrationConnection -Path C:\ProgramData\Conbase\migration-demo.secret -SettingsFile $cfg
#    Nhập: Server=localhost;Database=Conbase_Demo;User Id=conbase_demo_migrator;Password=<mật khẩu mạnh 1>;Encrypt=True;TrustServerCertificate=True

# 5. Kiểm tra: chỉ in tên biến, không in giá trị.
.\set-secrets.ps1 -List -SettingsFile $cfg
```

- `TrustServerCertificate=True` chỉ chấp nhận được vì SQL nằm **trên cùng máy**. Nếu SQL ở máy khác, cài chứng chỉ thật cho SQL Server và bỏ tham số này.
- **Phải sao lưu `Security__SecretKey`**. Mất khóa này thì mọi bí mật đã mã hóa (TOTP, kết nối…) không đọc lại được.

## Bước 8 – Deploy lần đầu

```powershell
.\deploy.ps1 -Package C:\conbase-kit\conbase-<phiên bản>.zip -SettingsFile $cfg `
             -MigrationSecretFile C:\ProgramData\Conbase\migration-demo.secret -SkipBackup
```

Script thực hiện lần lượt:
1. kiểm tra SHA-256 của gói và từng tệp;
2. chép bản phát hành vào `C:\ConbaseDemo\releases\…`;
3. chạy migration CSDL bằng login migrator;
4. chuyển site sang bản mới;
5. gọi `https://demo.conbase.vn/health`.

Nếu health check lỗi, script tự quay lại bản trước. Ở lần đầu chưa có bản trước, nên xem phần xử lý sự cố.

Khi khởi động lần đầu, ứng dụng tạo:
- doanh nghiệp **DEMO** gắn với đường link `demo.conbase.vn`;
- công ty đầu tiên;
- tài khoản quản trị **admin** dùng mật khẩu đã đặt ở Bước 7.

- `-SkipBackup` **chỉ dùng cho lần đầu**, khi CSDL còn trống.
- Từ lần cập nhật sau, dùng `-BackupDir <thư mục mà dịch vụ SQL Server ghi được>`, ví dụ `-BackupDir D:\SqlBackup`. Thêm `-NoCompression` nếu dùng Express.

## Bước 9 – Kiểm tra

1. Gọi health check:
   ```powershell
   Invoke-RestMethod https://demo.conbase.vn/health
   ```
   Kết quả phải có `status = healthy`.
2. Kiểm tra site đã nhận đúng doanh nghiệp:
   ```powershell
   Invoke-RestMethod https://demo.conbase.vn/api/auth/site
   ```
   Kết quả phải trả về doanh nghiệp DEMO.
3. Từ một máy bên ngoài, mở trình duyệt vào `https://demo.conbase.vn` và đăng nhập `admin` bằng mật khẩu ở Bước 7. Không cần nhập mã doanh nghiệp.
4. Mở `http://demo.conbase.vn`; trang phải tự chuyển sang `https://`.

## Bước 10 – Nạp dữ liệu mẫu (không bắt buộc)

Chỉ làm **sau** Bước 8, khi đã đăng nhập được, trên CSDL **Conbase_Demo**:

1. Mở SSMS, chọn CSDL **Conbase_Demo** ở ô chọn CSDL trên thanh công cụ.
2. Mở tệp `seed-demo-data.sql` và nhấn **Execute**. Không cần SQLCMD Mode. Thời gian chạy khoảng 1–3 phút.
3. Xem bảng kết quả cuối: cột lỗi phải trống, dòng tổng khoảng **93.000 dòng / 346 bảng**.
4. Đăng xuất rồi đăng nhập lại để thấy dữ liệu: dự án, hợp đồng, mua hàng, kho, công trường, BIM, carbon, báo cáo…

Lưu ý:
- Script chỉ chạy **một lần**, và tự từ chối khi CSDL có dữ liệu nghiệp vụ thật hoặc tên CSDL không chứa chữ `demo`.
- Muốn nạp lại: xóa CSDL `Conbase_Demo`, rồi làm lại Bước 6 (phần tạo CSDL và user), Bước 8 và Bước 10.

## Bước 11 – Khóa cấu hình sau lần chạy đầu

1. Tắt seed. Trong `conbase-demo.settings.psd1`, sửa `Seed__Enabled = 'false'`, rồi chạy:
   ```powershell
   notepad $cfg
   .\install-iis.ps1 -SettingsFile $cfg -SkipFeatures
   .\set-secrets.ps1 -Remove Seed__AdminPassword -SettingsFile $cfg
   Restart-WebAppPool conbase-demo
   ```
2. Đăng nhập admin, **đổi mật khẩu** và **bật MFA** (TOTP) cho tài khoản quản trị.
3. Chuyển tệp `conbase-demo-keys.txt` vào kho bí mật, rồi **xóa** nó khỏi Desktop.
4. Lên lịch sao lưu CSDL `Conbase_Demo` và thư mục `C:\ConbaseDemoData\storage`.

## Cập nhật phiên bản sau này

```powershell
cd C:\conbase-kit\pkg\deploy   # dùng thư mục deploy của GÓI MỚI
.\deploy.ps1 -Package C:\conbase-kit\conbase-<phiên bản mới>.zip -SettingsFile .\conbase-demo.settings.psd1 `
             -MigrationSecretFile C:\ProgramData\Conbase\migration-demo.secret -BackupDir D:\SqlBackup
```

- Nếu gói mới có tệp `conbase-demo.settings.psd1` mới, chép lại `CertThumbprint` và `Seed__Enabled = 'false'` từ tệp cũ của bạn.
- Quay lại bản trước (chỉ đổi tệp, không khôi phục CSDL):
  ```powershell
  .\deploy.ps1 -Rollback -SettingsFile .\conbase-demo.settings.psd1
  ```

## Xử lý sự cố

| Triệu chứng | Nguyên nhân thường gặp | Cách xử lý |
|---|---|---|
| HTTP 500.19 | Hosting Bundle chưa cài, hoặc cài trước IIS | Cài lại Hosting Bundle (chọn *Repair*), rồi `iisreset` |
| HTTP 500.30 / 500.31 | Ứng dụng không khởi động được: thiếu khóa, sai chuỗi kết nối, login runtime chưa có quyền, hoặc thiếu `Seed__AdminPassword` khi `Seed__Enabled=true` | Xem Event Viewer › Windows Logs › **Application**. Nếu chưa đủ thông tin, tạm đặt `stdoutLogEnabled="true"` trong `web.config` của bản đang chạy (log ghi vào `C:\ConbaseDemo\logs`). Xem xong thì **tắt lại** |
| HTTP 503 | App pool bị dừng do lỗi lặp lại | Sửa lỗi theo Event Log, rồi `Start-WebAppPool conbase-demo` |
| 405 khi sửa/xóa | WebDAV của máy chủ chặn PUT/DELETE | `Uninstall-WindowsFeature Web-DAV-Publishing` |
| Health check lỗi nhưng trình duyệt bên ngoài vào được | Máy chủ không gọi ngược được IP công khai | Thêm dòng `127.0.0.1 demo.conbase.vn` vào tệp hosts (Bước 1.3) |
| Lỗi chứng chỉ / không có HTTPS | Chưa điền `CertThumbprint`, hoặc chứng chỉ không nằm ở `LocalMachine\My` | Làm lại Bước 5 |
| Đăng nhập báo không tìm thấy doanh nghiệp | Host chưa gắn với tenant: seed đã chạy trước khi có `Seed__Hosts__0`, hoặc truy cập bằng IP/tên khác | Luôn truy cập bằng `https://demo.conbase.vn`. Kiểm tra bảng `core.TenantHost` trong SSMS |
| Migration lỗi đăng nhập | Sai chuỗi trong `migration-demo.secret` | Chạy lại `set-secrets.ps1 -SaveMigrationConnection -Path C:\ProgramData\Conbase\migration-demo.secret -SettingsFile $cfg` |

Tài liệu chi tiết hơn:
- `deploy\README.md` trong gói: bộ script, sao lưu, xoay khóa;
- `database/demo/README.md`: dữ liệu mẫu;
- `docs/13-deployment-guide.md`.

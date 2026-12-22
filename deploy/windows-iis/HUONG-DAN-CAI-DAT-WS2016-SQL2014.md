# Cài CONBASE chính thức – Windows Server 2016 + SQL Server 2014 Standard – demo.conbase.vn

Hướng dẫn từng bước cho **một máy chủ Windows Server 2016**: IIS 10 và SQL Server 2014 Standard trên cùng máy. Cuối cùng nạp
**dữ liệu vận hành đầy đủ cho 10 dự án** (20 – 2.000 tỷ) qua API thật của site.

**Trong gói `conbase-<phiên bản>.zip`:**

| Thư mục | Nội dung |
|---|---|
| `app\` | ứng dụng (API + giao diện), có `SHA256SUMS` để kiểm tra từng tệp |
| `cai-dat.ps1` | cài / cập nhật bằng một lệnh (gọi các script trong `deploy\`) |
| `deploy\` | bộ script: `install-iis.ps1`, `set-secrets.ps1`, `deploy.ps1`, `nap-du-lieu-10-du-an.ps1`, tệp cấu hình `conbase-ws2016-sql2014.settings.psd1`, hướng dẫn này |
| `database\` | `backup\` (sao lưu/khôi phục), `rollback\` (gỡ từng migration), `security\` (login runtime) |
| `dataloader\` | bộ nạp dữ liệu 10 dự án (`sim\`) + Node.js portable cho Windows (`node-v22…-win-x64.zip`, kèm mã SHA-256) |

> **Trước khi bắt đầu – đọc kỹ**
> - **SQL Server 2014 đã hết hỗ trợ mở rộng của Microsoft (7/2024)**: không còn bản vá bảo mật, trừ khi có hợp đồng ESU.
>   **Windows Server 2016 hết hỗ trợ mở rộng 1/2027.** Hệ thống chạy được, nhưng phải: không mở cổng 1433 ra Internet, cài đủ bản vá
>   cuối cùng (Bước 6), và lên kế hoạch nâng lên Windows Server 2022 + SQL Server 2019/2022.
> - Trên SQL 2014, ứng dụng tự chuyển sang **chế độ tương thích SQL 2014** (thay JSON/STRING_SPLIT/STRING_AGG bằng XML, tính dấu vân tay
>   dự toán trong ứng dụng). Toàn bộ 1.215 kiểm thử backend và bộ nạp 10 dự án đã chạy ở chế độ này. Giới hạn còn lại: `docs/13-deployment-guide.md` mục 8.
> - **Không gửi mật khẩu, khóa, chuỗi kết nối, token, khóa SePay hay khóa VAPID qua chat/e-mail.** Mọi bí mật nhập trực tiếp trên máy chủ.

Mọi lệnh PowerShell chạy trong **Windows PowerShell 5.1** (không dùng PowerShell 7), mở bằng **Run as Administrator**.

## Cài nhanh bằng một lệnh (`cai-dat.ps1`)

Khi máy đã có: IIS + .NET 8 Hosting Bundle (Bước 3–4), chứng chỉ HTTPS cho `demo.conbase.vn` (Bước 5, win-acme), SQL Server 2014
**đã cài SP3 + bản vá mới nhất** ở **Mixed Mode** (Bước 6.1–6.3), và tài khoản Windows đang dùng là **sysadmin** của SQL:

```powershell
# giải nén gói vào C:\conbase-kit\pkg, mở Windows PowerShell (Run as Administrator):
cd C:\conbase-kit\pkg
powershell -ExecutionPolicy Bypass -File .\cai-dat.ps1 -SqlInstance "."
```

Script tự làm Bước 6.4 → 9 và 11.1: tạo CSDL `Conbase`, login `conbase_migrator` (chỉ dùng khi deploy, lưu DPAPI) và `conbase_app` (runtime,
không db_owner) với mật khẩu ngẫu nhiên; đặt khóa JWT/mã hóa/benchmark và mật khẩu admin đầu tiên vào application pool; chạy migration
(127), chuyển site, kiểm tra `/health`; rồi tắt seed. **Không mật khẩu nào hiện trên màn hình hay log.** Bản sao các khóa mới và mật khẩu
`admin` lần đầu (không có mật khẩu login SQL) nằm trong `Desktop\conbase-keys.txt` – chỉ Administrators đọc được: chuyển vào kho bí mật rồi xóa.

- Chạy lại an toàn: bước nào đã có thì giữ nguyên. Cập nhật bản sau: giải nén gói mới, chạy lại đúng lệnh (tự sao lưu vào `D:\SqlBackup`,
  hoặc thêm `-BackupDir <thư mục>`; SQL Express thêm `-NoCompression`).
  **Gói mới mang tệp cấu hình mặc định (ổ `C:`/`D:`)**: trước khi chạy, chép tệp `deploy\conbase-ws2016-sql2014.settings.psd1` **đã sửa** của lần cài
  trước đè vào thư mục `deploy\` của gói mới (hoặc chỉ định `-SettingsFile <tệp cũ>`), nếu không script dừng ở bước kiểm tra ổ đĩa.
- Luôn chạy bằng **cùng một tài khoản Windows** (tệp `migration.secret` chỉ tài khoản tạo ra nó giải mã được).
- Login đã có từ lần cài tay trước mà máy này không còn mật khẩu: thêm `-ResetLoginPasswords` (chỉ đặt lại hai login của CONBASE).
- Việc vẫn do người làm: đổi mật khẩu `admin` + bật MFA, nạp dữ liệu 10 dự án (Bước 10, tùy chọn), lịch sao lưu (Bước 12).

Các bước dưới đây là cách cài **từng bước bằng tay** (tương đương) và phần giải thích.

---

## Bước 0 – Chuẩn bị máy chủ

1. **Windows Update** đến khi hết bản cập nhật, khởi động lại.
2. Cấu hình tối thiểu khuyến nghị: 4 vCPU, 16 GB RAM, ổ dữ liệu riêng (`D:`) cho CSDL, sao lưu và kho tệp.
3. Kiểm tra PowerShell `5.1.x` và bật TLS 1.2 cho phiên PowerShell:
   ```powershell
   $PSVersionTable.PSVersion
   [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
   ```

## Bước 1 – DNS và tường lửa

1. Bản ghi **A**: `demo.conbase.vn` → IP công khai của máy chủ. Kiểm tra: `Resolve-DnsName demo.conbase.vn`.
2. Mở cổng **80** và **443**; **không** mở 1433:
   ```powershell
   New-NetFirewallRule -DisplayName 'HTTP 80'  -Direction Inbound -Protocol TCP -LocalPort 80  -Action Allow
   New-NetFirewallRule -DisplayName 'HTTPS 443' -Direction Inbound -Protocol TCP -LocalPort 443 -Action Allow
   ```
3. Thêm vào `C:\Windows\System32\drivers\etc\hosts` của máy chủ (để kiểm tra sức khỏe và bộ nạp dữ liệu gọi được site từ chính máy chủ):
   ```
   127.0.0.1  demo.conbase.vn
   ```

## Bước 2 – Giải nén gói và kiểm tra toàn vẹn

```powershell
cd C:\conbase-kit                     # chứa conbase-<phiên bản>.zip và .zip.sha256 (cạnh nhau)
(Get-FileHash .\conbase-*.zip -Algorithm SHA256).Hash
Get-Content .\conbase-*.zip.sha256    # hai mã phải giống hệt
Get-ChildItem C:\conbase-kit | Unblock-File
Expand-Archive .\conbase-*.zip -DestinationPath C:\conbase-kit\pkg
Get-ChildItem C:\conbase-kit\pkg -Recurse | Unblock-File
cd C:\conbase-kit\pkg\deploy
$cfg = '.\conbase-ws2016-sql2014.settings.psd1'
```
Giữ nguyên tệp zip: `deploy.ps1` nhận **tệp zip**, không nhận thư mục đã giải nén.

Mở `$cfg` bằng Notepad, xem lại `RootPath` (`C:\Conbase`) và `Storage__RootPath` (`D:\ConbaseData\storage`; máy chỉ có ổ C: thì sửa thành `C:\ConbaseData\storage`).

## Bước 3 – Cài IIS

```powershell
.\install-iis.ps1 -SettingsFile $cfg
```
Tạo app pool `conbase` (No Managed Code), site `conbase` cho `demo.conbase.vn`, thư mục site và kho tệp (chỉ app pool có quyền).
Cảnh báo "chưa có CertThumbprint" / thiếu Hosting Bundle được xử lý ở Bước 4 – 5.

## Bước 4 – .NET 8 Hosting Bundle (cài SAU IIS)

1. Tải **ASP.NET Core Runtime 8.0.x – Windows Hosting Bundle** (bản 8.0 mới nhất) tại `https://dotnet.microsoft.com/download/dotnet/8.0`, cài đặt.
2. ```powershell
   net stop was /y
   net start w3svc
   .\install-iis.ps1 -SettingsFile $cfg -SkipFeatures     # cảnh báo Hosting Bundle phải hết
   ```

## Bước 5 – Chứng chỉ HTTPS

Gắn chứng chỉ **trước** lần deploy đầu (deploy kiểm tra sức khỏe qua HTTPS).

- **Có tệp .pfx:**
  ```powershell
  $p = Read-Host 'Mật khẩu .pfx' -AsSecureString
  Import-PfxCertificate -FilePath C:\certs\demo.conbase.vn.pfx -CertStoreLocation Cert:\LocalMachine\My -Password $p
  Get-ChildItem Cert:\LocalMachine\My | Format-List Subject, NotAfter, Thumbprint
  ```
- **Let's Encrypt (win-acme):** tải `wacs.exe` tại `https://www.win-acme.com`, chạy → **N** → chọn site **conbase** → host `demo.conbase.vn`.

Điền thumbprint (40 ký tự hex) vào `CertThumbprint` trong `$cfg`, rồi: `.\install-iis.ps1 -SettingsFile $cfg -SkipFeatures`.

## Bước 6 – SQL Server 2014 Standard

### 6.1 Cài đặt
1. Chạy bộ cài SQL Server 2014 Standard, chọn **Database Engine Services** (thêm **Management Tools** nếu cài SSMS trên máy này).
2. **Instance:** Default instance (`MSSQLSERVER`). **Collation:** giữ mặc định.
3. **Authentication:** **Mixed Mode**. Đặt mật khẩu `sa` mạnh, cất vào kho bí mật; ứng dụng **không** dùng `sa`.
4. **Data directories:** đặt dữ liệu, log và backup trên ổ `D:` (ví dụ `D:\SqlData`, `D:\SqlLog`, `D:\SqlBackup`).

### 6.2 Bản vá – bắt buộc
Cài **Service Pack 3** cho SQL Server 2014, rồi **bản cập nhật bảo mật (GDR/CU) mới nhất của SP3** từ Microsoft Update Catalog.
SP3 có hỗ trợ TLS 1.2 (ứng dụng kết nối với `Encrypt=True`). Kiểm tra trong SSMS:
```sql
SELECT SERVERPROPERTY('ProductVersion') AS Version, SERVERPROPERTY('ProductLevel') AS Level, SERVERPROPERTY('Edition') AS Edition;
-- Version phải bắt đầu bằng 12.0.6, Level = SP3
```

### 6.3 Giới hạn bộ nhớ (IIS chạy chung máy)
```sql
EXEC sp_configure 'show advanced options', 1; RECONFIGURE;
EXEC sp_configure 'max server memory (MB)', 10240;   -- máy 16 GB: chừa ~6 GB cho Windows + IIS; máy khác: tổng RAM trừ 6 GB
RECONFIGURE;
```

### 6.4 CSDL và hai tài khoản đăng nhập
Trong SSMS (tài khoản quản trị), thay hai mật khẩu bằng mật khẩu mạnh, **khác nhau**:
```sql
CREATE DATABASE Conbase;            -- SQL 2014 tạo CSDL ở compatibility level 120
GO
CREATE LOGIN conbase_migrator WITH PASSWORD = N'<mật khẩu mạnh 1>', CHECK_POLICY = ON, DEFAULT_DATABASE = Conbase;
CREATE LOGIN conbase_app      WITH PASSWORD = N'<mật khẩu mạnh 2>', CHECK_POLICY = ON, DEFAULT_DATABASE = Conbase;
GO
USE Conbase;
CREATE USER conbase_migrator FOR LOGIN conbase_migrator;
ALTER ROLE db_owner ADD MEMBER conbase_migrator;      -- chỉ dùng khi deploy (migration), KHÔNG đưa vào IIS
CREATE USER conbase_app FOR LOGIN conbase_app;        -- quyền runtime do migration cấp (Database__RuntimeUser) – không db_owner
GO
```
- `conbase_migrator` không phải sysadmin, chỉ là db_owner của riêng CSDL `Conbase`, chỉ dùng trong `deploy.ps1`.
- `conbase_app` là tài khoản ứng dụng khi chạy: không sysadmin, không db_owner.

## Bước 7 – Đặt các bí mật (không hiện trên màn hình)

Trong `C:\conbase-kit\pkg\deploy`:
```powershell
# 1. Sinh khóa JWT, khóa mã hóa, khóa benchmark. Cất bản sao vào kho bí mật rồi XÓA tệp.
.\set-secrets.ps1 -Generate -SettingsFile $cfg -ExportTo C:\Users\Administrator\Desktop\conbase-keys.txt

# 2. Chuỗi kết nối runtime (hỏi ở chế độ ẩn):
#    Server=localhost;Database=Conbase;User Id=conbase_app;Password=<mật khẩu mạnh 2>;Encrypt=True;TrustServerCertificate=True
.\set-secrets.ps1 -Name Database__ConnectionString -SettingsFile $cfg

# 3. Mật khẩu admin đầu tiên (≥ 10 ký tự):
.\set-secrets.ps1 -Name Seed__AdminPassword -SettingsFile $cfg

# 4. Chuỗi kết nối migration – tệp riêng, chỉ Administrators đọc được, KHÔNG vào IIS:
#    Server=localhost;Database=Conbase;User Id=conbase_migrator;Password=<mật khẩu mạnh 1>;Encrypt=True;TrustServerCertificate=True
.\set-secrets.ps1 -SaveMigrationConnection -Path C:\ProgramData\Conbase\migration.secret -SettingsFile $cfg

# 5. (Nếu gửi e-mail) mật khẩu SMTP; sửa Smtp__Host/UserName/From trong $cfg trước:
# .\set-secrets.ps1 -Name Smtp__Password -SettingsFile $cfg

# 6. Kiểm tra: chỉ in tên biến
.\set-secrets.ps1 -List -SettingsFile $cfg
```
- `TrustServerCertificate=True` chấp nhận được vì SQL **cùng máy**. SQL ở máy khác: cài chứng chỉ cho SQL Server và bỏ tham số này.
- **Bắt buộc sao lưu `Security__SecretKey`**: mất khóa này thì các bí mật đã mã hóa (TOTP, kết nối ngân hàng…) không đọc lại được.

## Bước 8 – Deploy lần đầu

```powershell
.\deploy.ps1 -Package C:\conbase-kit\conbase-<phiên bản>.zip -SettingsFile $cfg `
             -MigrationSecretFile C:\ProgramData\Conbase\migration.secret -SkipBackup
```
Script: kiểm tra SHA-256 → chép bản phát hành → **chạy migration** (V001 – V127 với gói từ Đợt 6 trở đi; nhận SQL 2014 và tự chuyển cú pháp) → chuyển site → gọi `/health`.

Khởi động lần đầu tạo doanh nghiệp **DEMO** gắn với `demo.conbase.vn`, công ty đầu tiên và tài khoản **admin** (mật khẩu ở Bước 7).
`-SkipBackup` **chỉ** cho lần đầu (CSDL trống); các lần sau dùng `-BackupDir D:\SqlBackup`.

## Bước 9 – Kiểm tra

```powershell
Invoke-RestMethod https://demo.conbase.vn/health          # status = healthy
Invoke-RestMethod https://demo.conbase.vn/api/auth/site   # trả về doanh nghiệp DEMO
```
- Trong SSMS, kiểm tra migration và mức tương thích:
  ```sql
  USE Conbase;
  SELECT MAX(Version) AS MigrationMoiNhat, COUNT(*) AS SoMigration FROM dbo.SchemaVersion;   -- 127 / 127 (gói từ Đợt 6 trở đi)
  SELECT compatibility_level FROM sys.databases WHERE name = N'Conbase';                     -- 120 (SQL 2014)
  ```
  Ứng dụng tự chọn chế độ SQL 2014 khi máy chủ là bản 12.x hoặc level < 130 (ghi cảnh báo *"SQL Server 2014 compatibility mode"* vào log ứng dụng).
- Từ máy ngoài, mở `https://demo.conbase.vn`, đăng nhập `admin`. `http://` phải tự chuyển sang `https://`.

## Bước 10 – Nạp dữ liệu 10 dự án

Bộ nạp tạo dữ liệu **bằng đúng thao tác người dùng qua API của site** (không ghi thẳng CSDL): công ty mô phỏng, 8 phòng ban,
20 nhân viên có vai trò, đối tác, 25 quy trình duyệt; với mỗi dự án: cơ hội → đấu thầu → dự toán → hợp đồng → dự toán thi công → thầu phụ →
vật tư/mua hàng/kho → thi công/nghiệm thu → hồ sơ thanh toán, công nợ, kế toán → BIM (IFC), carbon, báo cáo. Mọi chứng từ được lập,
trình và duyệt bởi đúng người theo quy trình duyệt.

Tên công ty/đối tác, khối lượng, đơn giá là **dữ liệu mô phỏng** (ghi "(mô phỏng)"), không phải định mức, đơn giá hay thuế suất thật.

1. **Sao lưu CSDL** ngay trước khi nạp (SSMS, cửa sổ query):
   ```sql
   BACKUP DATABASE Conbase TO DISK = N'E:\SqlBackup\Conbase_truoc_nap_du_lieu.bak' WITH CHECKSUM, COMPRESSION, INIT;
   ```
2. Chạy bộ nạp (script hỏi mật khẩu `admin` ở chế độ ẩn). Bản demo dùng 5 dự án (khoảng 20 – 40 phút);
   bỏ `-SoDuAn 5` để nạp đủ 10 dự án (30 – 60 phút):
   ```powershell
   cd C:\conbase-kit\pkg\deploy
   .\nap-du-lieu-10-du-an.ps1 -BaseUrl https://demo.conbase.vn -SoDuAn 5
   ```
   Script dùng Node.js portable trong gói (kiểm tra SHA-256 trước khi giải nén vào `C:\ProgramData\Conbase\nap-du-lieu`); không cần cài Node.
3. Kết quả mong đợi ở cuối: *"Mọi dự án chạy hết các pha (cột stoppedAt trống)"*. Log nằm trong `C:\ProgramData\Conbase\nap-du-lieu\out\`.
   - Các dòng `✘ … 403 FORBIDDEN` là **kiểm tra phân quyền cố ý** (người không có quyền bị từ chối), không phải lỗi.
   - Một dự án dừng giữa chừng: xem log, xử lý nguyên nhân. **Cách sạch (khuyến nghị):** khôi phục bản sao lưu ở mục 1,
     xóa thư mục `C:\ProgramData\Conbase\nap-du-lieu`, chạy lại toàn bộ.
     Cách nhanh: chạy lại riêng dự án đó `.\nap-du-lieu-10-du-an.ps1 -BaseUrl https://demo.conbase.vn -Resume -Projects P07` –
     dự án được chạy lại từ pha đầu nên các chứng từ đã tạo trước chỗ dừng có thể bị tạo thêm một lần.
4. **Tài khoản nhân viên mô phỏng** (`gd`, `qs1`, `ktt`, `mh1`, `kho1`, `cht1`…): mật khẩu sinh ngẫu nhiên, lưu trong
   `C:\ProgramData\Conbase\nap-du-lieu\state.json`, thư mục chỉ Administrators đọc được. Muốn đăng nhập bằng một nhân viên để trình
   diễn: admin đặt lại mật khẩu người đó trong **Quản trị › Người dùng** (không cần mở state.json).
   E-mail của họ có đuôi `.invalid` nên thư hệ thống không tới hộp thư có thật.
5. Đăng xuất, đăng nhập lại `admin`: dự án, hợp đồng, mua hàng, kho, công trường, nghiệm thu, thanh toán, sổ cái, BIM, carbon, báo cáo… đều có dữ liệu.

## Bước 11 – Khóa cấu hình sau lần chạy đầu

1. Tắt seed: trong `$cfg` sửa `Seed__Enabled = 'false'`, rồi:
   ```powershell
   .\install-iis.ps1 -SettingsFile $cfg -SkipFeatures
   .\set-secrets.ps1 -Remove Seed__AdminPassword -SettingsFile $cfg
   Restart-WebAppPool conbase
   ```
2. Đăng nhập `admin`: **đổi mật khẩu** và **bật MFA** (TOTP).
3. Chuyển `conbase-keys.txt` vào kho bí mật rồi **xóa** khỏi Desktop.
4. Khi không cần nạp lại: xóa `C:\ProgramData\Conbase\nap-du-lieu\state.json` (hoặc khóa/đổi mật khẩu 20 tài khoản mô phỏng nếu giữ lại).

## Bước 12 – Sao lưu định kỳ (SQL Server Agent – có trong bản Standard)

1. Bật dịch vụ **SQL Server Agent** (Automatic).
2. Tạo job sao lưu **full hằng đêm** theo `database\backup\backup-full.sql` (biến `DbName=Conbase`, `Compression=COMPRESSION`, tệp trên `D:\SqlBackup`).
3. Cần khôi phục theo thời điểm: chuyển CSDL sang `RECOVERY FULL` (thay đổi cần lên kế hoạch và phê duyệt), rồi thêm job `backup-log.sql` mỗi 15 – 30 phút.
4. Sao lưu cả kho tệp `D:\ConbaseData\storage`. Định kỳ thử khôi phục bằng `database\backup\restore-test.sql` trên máy khác.
5. Chép bản sao lưu ra ngoài máy chủ (ổ mạng / lưu trữ khác).

## Cập nhật phiên bản sau này

```powershell
cd C:\conbase-kit\pkg-moi\deploy    # thư mục deploy của GÓI MỚI
.\deploy.ps1 -Package C:\conbase-kit\conbase-<phiên bản mới>.zip -SettingsFile .\conbase-ws2016-sql2014.settings.psd1 `
             -MigrationSecretFile C:\ProgramData\Conbase\migration.secret -BackupDir D:\SqlBackup
```
- Chép lại `CertThumbprint`, `Storage__RootPath`, `Smtp__*` và `Seed__Enabled = 'false'` từ tệp cấu hình cũ sang tệp của gói mới.
- Quay lại bản trước (chỉ tệp, không khôi phục CSDL): `.\deploy.ps1 -Rollback -SettingsFile .\conbase-ws2016-sql2014.settings.psd1`.
  Gỡ một migration: script tương ứng trong `database\rollback\` (sau khi đã sao lưu).
- Sau này nâng lên SQL Server 2016+: xem `docs/13-deployment-guide.md` mục 8 (dấu vân tay BOQ/dự toán đã chốt cần duyệt lại, hoặc giữ `Database__SqlCompatibility='legacy'`).

## Xử lý sự cố

| Triệu chứng | Nguyên nhân thường gặp | Cách xử lý |
|---|---|---|
| HTTP 500.19 | Hosting Bundle chưa cài hoặc cài trước IIS | Cài lại Hosting Bundle (*Repair*), `iisreset` |
| HTTP 500.30 / 500.31 | Thiếu khóa, sai chuỗi kết nối, login runtime chưa có quyền, thiếu `Seed__AdminPassword` khi seed bật | Event Viewer › Application. Cần thêm thông tin: tạm `stdoutLogEnabled="true"` trong `web.config` của bản đang chạy (log ở `C:\Conbase\logs`), xem xong **tắt lại** |
| Deploy/ứng dụng báo *"A connection was successfully established with the server, but then an error occurred during the pre-login handshake"* | SQL 2014 chưa có TLS 1.2 | Cài SP3 + bản cập nhật mới nhất (Bước 6.2), khởi động lại dịch vụ SQL |
| Lỗi *"Invalid object name 'OPENJSON'"* / *"'STRING_SPLIT' is not a recognized built-in function"* | Ứng dụng không nhận ra SQL 2014 (CSDL bị nâng compatibility level hoặc cấu hình ép `modern`) | Đặt `Database__SqlCompatibility = 'legacy'` trong `$cfg`, `.\install-iis.ps1 -SettingsFile $cfg -SkipFeatures`, `Restart-WebAppPool conbase` |
| Migration dừng với *"Incorrect syntax…"* / *"…is not a recognized built-in function name"* | Gói có migration dùng cú pháp SQL 2016+ chưa được chuyển cho SQL 2014 | Không sửa tay CSDL; deploy tự giữ bản cũ. Gửi nội dung lỗi (không kèm chuỗi kết nối) cho nhóm phát triển |
| HTTP 503 | App pool dừng do lỗi lặp lại | Sửa theo Event Log, `Start-WebAppPool conbase` |
| 405 khi sửa/xóa | WebDAV chặn PUT/DELETE | `Uninstall-WindowsFeature Web-DAV-Publishing` |
| Health check lỗi nhưng máy ngoài vào được | Máy chủ không gọi ngược IP công khai | Dòng `127.0.0.1 demo.conbase.vn` trong tệp hosts (Bước 1.3) |
| Bộ nạp dữ liệu báo *"Đăng nhập admin@DEMO không được"* | Sai mật khẩu admin, hoặc admin đã bật MFA | Nạp dữ liệu **trước** khi bật MFA cho admin (Bước 11 sau Bước 10) |
| API trả `503 DB_DEADLOCK` / bộ nạp dừng vì *deadlock* | Nhiều thao tác ghi cùng lúc, SQL chọn một giao dịch làm nạn nhân và hoàn tác nó (dữ liệu đã lưu trước đó không mất) | Thao tác chưa được lưu: người dùng bấm lưu lại; bộ nạp tự gửi lại tối đa 3 lần. Vẫn dừng: xem mục 10 bước 3 |
| API trả `503 DB_DEADLOCK_AFTER_SAVE` | Thao tác **đã lưu**, chỉ bước đọc lại kết quả bị SQL hủy | Tải lại trang để xem dữ liệu; **không** gửi lại (sẽ lặp thao tác). Bộ nạp dừng dự án đó: xem mục 10 bước 3 |
| Đăng nhập báo không tìm thấy doanh nghiệp | Truy cập bằng IP/tên khác, hoặc seed chạy khi chưa có `Seed__Hosts__0` | Luôn dùng `https://demo.conbase.vn`; xem bảng `core.TenantHost` |

Tài liệu thêm: `deploy\README.md` (bộ script, sao lưu, xoay khóa), `docs/13-deployment-guide.md` (mục 8: SQL Server 2014), `docs/14-backup-recovery.md`.

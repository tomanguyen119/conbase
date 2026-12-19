# Dữ liệu mẫu cho CSDL demo

`seed-demo-data.sql` nạp **khoảng 93.000 dòng dữ liệu mẫu tiếng Việt** vào **346 bảng** của một CSDL CONBASE **dành riêng cho demo**: dự án, đối tác, vật tư, kho, hợp đồng, mua hàng, nghiệm thu, thanh toán, nhật ký công trường, chất lượng, an toàn, thiết bị, BIM, carbon, đấu thầu, báo cáo, AI…
Dữ liệu đúng khóa ngoại, ràng buộc CHECK và chỉ mục duy nhất. Tất cả thuộc tenant và công ty đầu tiên.

> **Không chạy script này trên CSDL đang có dữ liệu thật.** Script tự từ chối khi:
> - CSDL chưa có lược đồ;
> - CSDL đã nạp dữ liệu mẫu rồi;
> - tên CSDL không chứa chữ `demo` mà bạn chưa xác nhận bằng `@XacNhanCsdl` (xem mục cuối);
> - CSDL không phải demo đã có dữ liệu nghiệp vụ thật (dự án, đối tác, vật tư, hợp đồng, đơn mua, nhân sự).
>
> Nếu khối kiểm tra ở đầu script không chạy được, toàn bộ phần còn lại cũng dừng.

## Script tạo và không tạo những gì

| | |
|---|---|
| **Có tạo** | Khoảng 150 dòng cho mỗi bảng chính và khoảng 600 dòng cho mỗi bảng chi tiết (nhân với `@Scale`), 200 người dùng mẫu, 4 công ty con. Mã chứng từ có dạng `XX-D00001`, không trùng với cách đánh số của ứng dụng. |
| **Không tạo** | Chính sách bảo mật tenant (`sec.TenantPolicy`), thiết lập (`core.Setting`, `ai.Setting`), bộ đánh số chứng từ (`core.NumberSequence`), quy tắc che trường (`rpt.FieldPolicy`). Ứng dụng tự tạo các mục này khi cần; nếu sinh ngẫu nhiên, chúng có thể khóa tài khoản quản trị hoặc làm sai số chứng từ. Dữ liệu hệ thống do ứng dụng seed (vai trò, quyền, danh mục, đơn vị tính…) được giữ nguyên. |
| **An toàn** | Người dùng mẫu **không đăng nhập được**: mật khẩu là chuỗi ngẫu nhiên không ai biết, email có dạng `nvNNNNN@example.com`. Phiên đăng nhập, MFA, thiết bị và passkey mẫu chỉ gắn với người dùng mẫu, không bao giờ gắn với tài khoản quản trị. Có 1 nhà cung cấp AI mẫu ở trạng thái **không hoạt động** và chưa có khóa. |

Hàng đợi, lịch gửi báo cáo và email mẫu vẫn có trong dữ liệu. Vì vậy site demo phải chạy với `Jobs__Enabled = 'false'` để không có job nào xử lý chúng.

## Các bước dựng site demo trên máy chủ Windows/IIS

Site demo và CSDL demo hoàn toàn tách khỏi production: app pool, thư mục, khóa bí mật, tài khoản SQL và kho tệp đều riêng.

### 1. Tạo CSDL và tài khoản SQL (SSMS, trên máy SQL Server)

Thay hai chỗ `<…>` bằng mật khẩu mạnh, **khác** mật khẩu production. Không dán mật khẩu vào chat hay tệp.

```sql
CREATE DATABASE Conbase_Demo;
GO
CREATE LOGIN conbase_demo_migrator WITH PASSWORD = N'<mật khẩu mạnh 1>', CHECK_POLICY = ON, DEFAULT_DATABASE = Conbase_Demo;
CREATE LOGIN conbase_demo_app      WITH PASSWORD = N'<mật khẩu mạnh 2>', CHECK_POLICY = ON, DEFAULT_DATABASE = Conbase_Demo;
GO
USE Conbase_Demo;
CREATE USER conbase_demo_migrator FOR LOGIN conbase_demo_migrator;
ALTER ROLE db_owner ADD MEMBER conbase_demo_migrator;
CREATE USER conbase_demo_app FOR LOGIN conbase_demo_app;   -- quyền runtime do ứng dụng cấp sau migration (Database__RuntimeUser)
GO
```

### 2. Tệp cấu hình thứ hai cho site demo (máy IIS)

Trong thư mục `deploy\windows-iis`, chép `conbase.settings.example.psd1` thành `conbase-demo.settings.psd1`. Sửa các dòng sau (ví dụ dùng tên miền `demo.hronline.vn`; cần bản ghi DNS và chứng chỉ cho tên này, hoặc chứng chỉ wildcard `*.hronline.vn`):

```powershell
SiteName = 'conbase-demo'; AppPoolName = 'conbase-demo'; HostName = 'demo.hronline.vn'
CertThumbprint = '<thumbprint chứng chỉ>'; RootPath = 'E:\ConbaseDemo'
# Environment:
AllowedHosts = 'demo.hronline.vn'; Database__RuntimeUser = 'conbase_demo_app'
Storage__RootPath = 'E:\ConbaseDemoData\storage'
Security__Identity__AppUrl = 'https://demo.hronline.vn'; Studio__AppUrl = 'https://demo.hronline.vn'
Security__WebAuthn__RpId = 'demo.hronline.vn'; Security__WebAuthn__Origins__0 = 'https://demo.hronline.vn'
Seed__Enabled = 'true'      # chỉ lần chạy đầu – tạo tenant, công ty, tài khoản quản trị
Jobs__Enabled = 'false'     # BẮT BUỘC với site demo
```

Xóa các dòng `Smtp__…`: site demo không gửi email.

### 3. Cài site, đặt khóa bí mật, triển khai (PowerShell chạy bằng quyền Administrator)

```powershell
cd E:\CODE\Conbase_erp\deploy\windows-iis
$cfg = '.\conbase-demo.settings.psd1'
.\install-iis.ps1 -SettingsFile $cfg -SkipFeatures
.\set-secrets.ps1 -Generate -SettingsFile $cfg                         # khóa riêng cho demo
.\set-secrets.ps1 -Name Database__ConnectionString -SettingsFile $cfg   # Server=192.168.58.203;Database=Conbase_Demo;User Id=conbase_demo_app;Password=…;TrustServerCertificate=true;Encrypt=true
.\set-secrets.ps1 -Name Seed__AdminPassword -SettingsFile $cfg
.\set-secrets.ps1 -SaveMigrationConnection -Path C:\ProgramData\Conbase\migration-demo.secret -SettingsFile $cfg   # login conbase_demo_migrator
.\deploy.ps1 -Package E:\CODE\Conbase_erp\artifacts\conbase-<phiên bản>.zip -SettingsFile $cfg `
             -MigrationSecretFile C:\ProgramData\Conbase\migration-demo.secret -SkipBackup
```

Dùng chung gói `.zip` với production. `-SkipBackup` chỉ dùng được vì đây là CSDL demo còn trống.
Sau khi deploy, mở `https://demo.hronline.vn` một lần. Ứng dụng sẽ seed tenant, công ty và tài khoản quản trị.

### 4. Nạp dữ liệu mẫu (SSMS)

1. Kết nối SQL Server bằng `conbase_demo_migrator` (hoặc `sa`). **Chọn CSDL `Conbase_Demo`** ở ô chọn CSDL trên thanh công cụ.
2. Mở `database\demo\seed-demo-data.sql` và nhấn **Execute** (chạy khoảng 1–3 phút). Không cần bật SQLCMD Mode.
3. Xem bảng kết quả ở cuối: số dòng đã thêm cho từng bảng, cột lỗi phải trống, và dòng tổng.

Muốn nhiều dữ liệu hơn thì đổi `DECLARE @Scale int = 1;` ở đầu script thành 2, 3… **trước** khi chạy. Script chỉ chạy được một lần. Muốn nạp lại, xóa và tạo lại `Conbase_Demo`, deploy lại theo bước 3, rồi chạy lại script.

### 5. Sau khi nạp

Thực hiện như README §5 của bộ triển khai:
- đặt `Seed__Enabled = 'false'`;
- chạy `install-iis.ps1 -SettingsFile $cfg -SkipFeatures`;
- chạy `set-secrets.ps1 -Remove Seed__AdminPassword -SettingsFile $cfg`;
- chạy `Restart-WebAppPool conbase-demo`.

Đăng nhập bằng tài khoản quản trị demo, đổi mật khẩu và bật MFA.

## Nạp dữ liệu mẫu vào CSDL chính `Conbase` (site conbase.hronline.vn)

Chỉ làm khi site chính **chưa có dữ liệu thật**, ví dụ để trình diễn trước khi đưa vào sử dụng.

1. **Sao lưu trước.** Trong SSMS trên máy SQL, chạy:
   ```sql
   BACKUP DATABASE Conbase TO DISK = N'F:\SqlBackup\Conbase_truoc_du_lieu_mau.bak' WITH CHECKSUM, COMPRESSION, INIT;
   ```
   Đây là phương án quay lại: khôi phục bản này là CSDL trở về trạng thái sạch.
2. **Tắt job nền cho site chính** trong lúc có dữ liệu mẫu. Đặt `Jobs__Enabled = 'false'` trong `conbase.settings.psd1`, rồi chạy:
   ```powershell
   .\install-iis.ps1 -SkipFeatures
   Restart-WebAppPool conbase
   ```
3. **Nếu CSDL đã có dữ liệu test** (script dữ liệu mẫu báo "đã có dữ liệu nghiệp vụ thật"), xóa dữ liệu test trước bằng `reset-business-data.sql`:
   - Trong SSMS, chọn CSDL `Conbase` và mở script.
   - Sửa dòng ở đầu thành `DECLARE @XacNhanCsdl sysname = N'Conbase';` rồi nhấn **Execute**.

   Script chạy trong một giao dịch, nên chỉ có hai kết quả:
   - xóa hết toàn bộ dữ liệu nghiệp vụ (dự án, đối tác, vật tư, kho, hợp đồng, mua hàng, tài chính, công trường, BIM, carbon, đấu thầu, báo cáo người dùng tạo, lượt chạy AI…);
   - hoặc khi có lỗi thì hoàn tác toàn bộ, CSDL giữ nguyên.

   Những gì được giữ nguyên:
   - tenant, công ty, người dùng, vai trò, phân quyền;
   - danh mục, cấu hình, phiên đăng nhập, MFA, audit log và nhật ký bảo mật.

   Có hai ngoại lệ:
   - người dùng cổng đối tác (khách hàng/thầu phụ/nhà cung cấp) gắn với đối tác test bị **khóa và chuyển sang ngừng hoạt động**, không bị xóa;
   - phân quyền theo dự án test và quy trình duyệt riêng của dự án test bị xóa.

   Bảng kết quả liệt kê số dòng đã xóa ở từng bảng.
4. Trong SSMS, chọn CSDL **`Conbase`**, mở `database\demo\seed-demo-data.sql`, rồi sửa dòng ở đầu script thành:
   ```sql
   DECLARE @XacNhanCsdl sysname = N'Conbase';
   ```
   Nhấn **Execute** và xem bảng kết quả cuối.
5. **Khi đưa vào sử dụng thật:**
   - Dừng site (`Stop-WebAppPool conbase`).
   - Khôi phục bản sao lưu ở bước 1 (SSMS: Restore Database… → From device, chọn **Overwrite**). Mọi thứ nhập sau bước 1 sẽ mất.
   - Đặt lại `Jobs__Enabled = 'true'`, chạy `install-iis.ps1 -SkipFeatures` và `Start-WebAppPool conbase`.

## Sinh lại script khi lược đồ thay đổi

Script được **sinh tự động** từ lược đồ bằng `generator/gen_demo_data.py`, nên **không sửa tay**. Mỗi khi có migration mới, sinh lại trên máy phát triển:

```bash
pip install pymssql
# CSDL demo mới: migrate rồi khởi động ứng dụng một lần với Seed__Enabled=true (chưa có dữ liệu nào khác)
python3 database/demo/generator/gen_demo_data.py --server localhost --user sa --password '<mật khẩu dev>' \
        --schema-db Conbase_Demo --samples-db Conbase --out database/demo/seed-demo-data.sql
```

Tham số `--samples-db` trỏ tới một CSDL **phát triển/kiểm thử** mà API thật đã ghi dữ liệu vào, **không bao giờ là production**. Bộ sinh lấy hình dạng JSON và mã danh mục từ đó (định nghĩa báo cáo, dashboard, cấu hình tác tử AI…), rồi xóa dấu vết kiểm thử.
Bộ sinh hoạt động như sau:
- đọc lược đồ (khóa ngoại, CHECK, chỉ mục duy nhất);
- sắp thứ tự bảng cha trước bảng con;
- sinh giá trị thỏa các ràng buộc;
- lọc lại bằng chính ràng buộc của bảng trước khi chèn.

Sau khi sinh, kiểm tra trên CSDL demo cục bộ theo các bước:
1. Chạy script và xác nhận bảng kết quả không có lỗi.
2. Gọi các API GET bằng tài khoản quản trị và xác nhận không có lỗi 500.

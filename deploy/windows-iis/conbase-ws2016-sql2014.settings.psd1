# CONBASE – cài chính thức trên Windows Server 2016 + SQL Server 2014 cho demo.conbase.vn (KHÔNG chứa bí mật).
# Dùng với mọi script:  -SettingsFile .\conbase-ws2016-sql2014.settings.psd1
# Bí mật (chuỗi kết nối, khóa, mật khẩu) đặt bằng set-secrets.ps1 thẳng vào application pool.
@{
    Site = @{
        SiteName       = 'conbase'
        AppPoolName    = 'conbase'
        HostName       = 'demo.conbase.vn'        # bản ghi DNS A → máy chủ này
        CertThumbprint = ''                       # thumbprint chứng chỉ demo.conbase.vn trong Cert:\LocalMachine\My (trống = thêm HTTPS sau)
        RootPath       = 'C:\Conbase'             # releases\, logs\ (tệp site; KHÔNG phải kho tệp)
        HttpRedirect   = $true                    # cổng 80 → https://demo.conbase.vn
        KeepReleases   = 5                        # số bản giữ lại để quay lui
    }

    # Cấu hình không bí mật → biến môi trường của application pool (ASP.NET Core đọc A__B thành A:B).
    Environment = @{
        ASPNETCORE_ENVIRONMENT             = 'Production'
        AllowedHosts                       = 'demo.conbase.vn'
        Database__AutoMigrate              = 'false'           # migration chỉ chạy từ deploy.ps1 (--migrate), bằng login migration
        Database__RuntimeUser              = 'conbase_app'     # login runtime (database/security/create-runtime-login.sql) – không sysadmin, không db_owner
        Database__SqlCompatibility         = 'auto'            # tự nhận SQL Server 2014 (bản 12.x hoặc compatibility level < 130) – xem docs/13 mục 8
        Storage__RootPath                  = 'D:\ConbaseData\storage'   # ngoài RootPath, nên ở ổ riêng (máy chỉ có ổ C: thì dùng C:\ConbaseData\storage)
        Security__Identity__AppUrl         = 'https://demo.conbase.vn'
        Studio__AppUrl                     = 'https://demo.conbase.vn'
        Security__WebAuthn__RpId           = 'demo.conbase.vn'
        Security__WebAuthn__Origins__0     = 'https://demo.conbase.vn'
        Swagger__Enabled                   = 'false'
        Seed__Enabled                      = 'true'            # CHỈ lần khởi động đầu: tạo doanh nghiệp + công ty + admin; sau đó đặt 'false' (Bước 11)
        Seed__TenantCode                   = 'DEMO'
        Seed__TenantName                   = 'Doanh nghiệp demo'
        Seed__AdminUserName                = 'admin'
        Seed__AdminEmail                   = 'admin@demo.conbase.vn'
        Seed__Hosts__0                     = 'demo.conbase.vn' # đường link đăng nhập của doanh nghiệp (core.TenantHost, V083)
        Jobs__Enabled                      = 'true'            # chạy nền (lịch báo cáo, nhắc việc, lấy giao dịch ngân hàng…) – đúng MỘT máy chủ bật
        Smtp__Host                         = ''                # vd. smtp.conbase.vn (trống = không gửi e-mail)
        Smtp__Port                         = '587'
        Smtp__EnableSsl                    = 'true'
        Smtp__UserName                     = ''
        Smtp__From                         = 'no-reply@conbase.vn'
    }
}

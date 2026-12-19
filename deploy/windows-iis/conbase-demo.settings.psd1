# CONBASE – IIS settings for the demo site demo.conbase.vn on Windows Server 2016 (NO secrets here).
# Use with every script:  -SettingsFile .\conbase-demo.settings.psd1
@{
    Site = @{
        SiteName       = 'conbase-demo'
        AppPoolName    = 'conbase-demo'
        HostName       = 'demo.conbase.vn'        # DNS A record → this server
        CertThumbprint = ''                       # thumbprint of the demo.conbase.vn certificate in Cert:\LocalMachine\My (empty = add HTTPS later)
        RootPath       = 'C:\ConbaseDemo'          # releases\, logs\ (site files; NOT the file store)
        HttpRedirect   = $true                    # port 80 → https://demo.conbase.vn
        KeepReleases   = 3
    }

    # Non-secret settings → application pool environment variables (ASP.NET Core reads A__B as A:B).
    Environment = @{
        ASPNETCORE_ENVIRONMENT             = 'Production'
        AllowedHosts                       = 'demo.conbase.vn'
        Database__AutoMigrate              = 'false'           # migrations run only from deploy.ps1 (--migrate)
        Database__RuntimeUser              = 'conbase_demo_app'
        Storage__RootPath                  = 'C:\ConbaseDemoData\storage'   # outside RootPath (use another drive if the server has one)
        Security__Identity__AppUrl         = 'https://demo.conbase.vn'
        Studio__AppUrl                     = 'https://demo.conbase.vn'
        Security__WebAuthn__RpId           = 'demo.conbase.vn'
        Security__WebAuthn__Origins__0     = 'https://demo.conbase.vn'
        Swagger__Enabled                   = 'false'
        Seed__Enabled                      = 'true'            # first start only: creates tenant + company + admin; set 'false' afterwards
        Seed__TenantCode                   = 'DEMO'
        Seed__TenantName                   = 'Doanh nghiệp demo'
        Seed__AdminUserName                = 'admin'
        Seed__AdminEmail                   = 'admin@demo.conbase.vn'
        Seed__Hosts__0                     = 'demo.conbase.vn' # sign-in link of the seeded tenant (core.TenantHost, V083)
        Jobs__Enabled                      = 'false'           # demo: no background jobs (sample data has queued e-mails/schedules)
    }
}

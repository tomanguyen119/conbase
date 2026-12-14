# CONBASE – IIS deployment settings (NO secrets here). Copy to conbase.settings.psd1 next to the scripts and edit.
# Secrets (connection strings, keys, passwords) are set with set-secrets.ps1 straight into the application pool.
@{
    Site = @{
        SiteName       = 'conbase'
        AppPoolName    = 'conbase'
        HostName       = 'erp.congty.vn'          # public DNS name (A record → this server)
        CertThumbprint = ''                       # certificate in Cert:\LocalMachine\My for HostName (empty = add HTTPS binding later)
        RootPath       = 'D:\Conbase'             # releases\, logs\ (site files; NOT the file store)
        HttpRedirect   = $true                    # small site on port 80 that redirects to https://HostName
        KeepReleases   = 5                        # releases kept for rollback
    }

    # Non-secret application settings → application pool environment variables (ASP.NET Core reads A__B as A:B).
    Environment = @{
        ASPNETCORE_ENVIRONMENT             = 'Production'
        AllowedHosts                       = 'erp.congty.vn'
        Database__AutoMigrate              = 'false'           # migrations run only from deploy.ps1 (--migrate)
        Database__RuntimeUser              = 'conbase_app'     # runtime SQL login (database/security/create-runtime-login.sql)
        Storage__RootPath                  = 'E:\ConbaseData\storage'   # absolute, outside RootPath, on its own volume
        Security__Identity__AppUrl         = 'https://erp.congty.vn'
        Studio__AppUrl                     = 'https://erp.congty.vn'
        Security__WebAuthn__RpId           = 'erp.congty.vn'   # passkeys; remove both lines to keep passkeys off
        Security__WebAuthn__Origins__0     = 'https://erp.congty.vn'
        Swagger__Enabled                   = 'false'
        Seed__Enabled                      = 'false'           # true only for the very first start (README §5)
        Jobs__Enabled                      = 'true'            # exactly ONE server runs background jobs
        Smtp__Host                         = ''                # e.g. smtp.congty.vn (empty = no e-mail)
        Smtp__Port                         = '587'
        Smtp__EnableSsl                    = 'true'
        Smtp__UserName                     = ''
        Smtp__From                         = 'no-reply@congty.vn'
        # Behind another proxy / load balancer / CDN only (IIS alone needs nothing):
        # Security__ForwardedHeaders__KnownProxies__0 = '10.0.0.5'
    }
}

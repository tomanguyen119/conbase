<#
.SYNOPSIS
  CONBASE – one-time (idempotent) preparation of a Windows Server 2019/2022 IIS host.

.DESCRIPTION
  1. Installs the IIS role services CONBASE needs (no WebDAV, no dynamic compression).
  2. Checks the .NET 8 Hosting Bundle (ASP.NET Core Module V2 + ASP.NET Core 8 runtime). It does NOT download it.
  3. Creates <RootPath>\releases, <RootPath>\logs and the file store (Storage__RootPath) with tight ACLs.
  4. Creates the application pool (No Managed Code, AlwaysRunning, no idle timeout, no periodic recycle, no overlap)
     so the background jobs keep running, and the HTTPS site with SNI on HostName.
  5. Optionally creates a port-80 site that only redirects to https://HostName.
  6. Writes the NON-secret settings of conbase.settings.psd1 into the pool's environment variables.

  Re-running it is safe: existing objects are updated, never deleted; secrets already set are not touched.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File .\install-iis.ps1 -SettingsFile .\conbase.settings.psd1
#>
[CmdletBinding()]
param(
    [string] $SettingsFile,
    [switch] $SkipFeatures
)
$ErrorActionPreference = 'Stop'   # stop at the first error (the module's own preference does not reach the script)
# $PSScriptRoot is empty in param defaults (and sometimes at all) under `powershell -File` on Windows PowerShell 5.1
$here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Definition }
if (-not $SettingsFile) { $SettingsFile = Join-Path $here 'conbase.settings.psd1' }
Import-Module (Join-Path $here 'Conbase.Iis.psm1') -Force
Assert-ConbaseHost
$s = Read-ConbaseSettings $SettingsFile
Write-Host "Cấu hình: $SettingsFile  (HostName=$($s.Site.HostName), RootPath=$($s.Site.RootPath), Storage=$($s.Environment['Storage__RootPath']))"
$site = $s.Site
$poolName = $site.AppPoolName
$poolPrincipal = "IIS AppPool\$poolName"

# ---------------------------------------------------------------- 1. IIS role services
if (-not $SkipFeatures) {
    Write-Step 'Cài vai trò IIS'
    if (-not (Get-Command Install-WindowsFeature -ErrorAction SilentlyContinue)) { throw 'Install-WindowsFeature chỉ có trên Windows Server.' }
    $features = 'Web-Server', 'Web-WebServer', 'Web-Common-Http', 'Web-Static-Content', 'Web-Default-Doc', 'Web-Http-Errors',
                'Web-Http-Redirect', 'Web-Http-Logging', 'Web-Request-Monitor', 'Web-Filtering', 'Web-Stat-Compression',
                'Web-AppInit', 'Web-Mgmt-Console', 'Web-Scripting-Tools'
    $r = Install-WindowsFeature -Name $features
    if (-not $r.Success) { throw 'Cài vai trò IIS thất bại.' }
    if ($r.RestartNeeded -eq 'Yes') { Write-Warn2 'Windows yêu cầu khởi động lại sau khi cài IIS: khởi động lại rồi chạy lại script này.' }
    if ((Get-WindowsFeature Web-DAV-Publishing).Installed) {
        Write-Warn2 'WebDAV Publishing đang được cài. web.config của CONBASE đã gỡ WebDAV cho site này; nên gỡ hẳn tính năng nếu không dùng (Uninstall-WindowsFeature Web-DAV-Publishing).'
    }
    Write-Ok 'Vai trò IIS'
}

# ---------------------------------------------------------------- 2. .NET 8 Hosting Bundle
Write-Step 'Kiểm tra .NET 8 Hosting Bundle'
$ancm = Test-Path 'HKLM:\SOFTWARE\Microsoft\IIS Extensions\IIS AspNetCore Module V2'
$runtimes = @()
if (Get-Command dotnet -ErrorAction SilentlyContinue) { $runtimes = @(& dotnet --list-runtimes) }
$aspnet8 = @($runtimes | Where-Object { $_ -match '^Microsoft\.AspNetCore\.App 8\.' })
if (-not $ancm -or $aspnet8.Count -eq 0) {
    throw ('Thiếu .NET 8 Hosting Bundle (ASP.NET Core Module V2 + ASP.NET Core Runtime 8.x). Tải "ASP.NET Core Runtime 8.0.x – Windows Hosting Bundle" ' +
           'từ trang chính thức dotnet.microsoft.com/download/dotnet/8.0, cài, chạy "net stop was /y" rồi "net start w3svc", sau đó chạy lại script.')
}
Write-Ok ("ANCM V2 + " + ($aspnet8[-1] -replace ' \[.*$', ''))

# ---------------------------------------------------------------- 3. folders + ACLs
Write-Step 'Thư mục và phân quyền'
$root = $site.RootPath
$releases = Join-Path $root 'releases'
$logs = Join-Path $root 'logs'
$placeholder = Join-Path $releases '_placeholder'
foreach ($p in $root, [string]$s.Environment['Storage__RootPath']) {
    $drive = [IO.Path]::GetPathRoot($p)
    if (-not $drive -or -not (Test-Path $drive)) { throw "Ổ đĩa '$drive' của '$p' không tồn tại hoặc chưa sẵn sàng – sửa RootPath / Storage__RootPath trong $SettingsFile." }
}
foreach ($d in $root, $releases, $logs, $placeholder) { if (-not (Test-Path $d)) { New-Item -ItemType Directory -Path $d | Out-Null } }
# app_offline.htm only works once ASP.NET Core runs; index.html makes the empty site show the same page instead of 403.14
if (-not (Test-Path (Join-Path $placeholder 'index.html'))) {
    Set-Content -Path (Join-Path $placeholder 'index.html') -Encoding UTF8 -Value '<!doctype html><html lang="vi"><meta charset="utf-8"><title>CONBASE</title><p>Hệ thống đang được cài đặt.</p></html>'
}
if (-not (Test-Path (Join-Path $placeholder 'app_offline.htm'))) {
    Set-Content -Path (Join-Path $placeholder 'app_offline.htm') -Encoding UTF8 -Value '<!doctype html><html lang="vi"><meta charset="utf-8"><title>CONBASE</title><p>Hệ thống đang được cài đặt.</p></html>'
}

$storage = $s.Environment['Storage__RootPath']
if ([string]::IsNullOrWhiteSpace($storage) -or -not [IO.Path]::IsPathRooted($storage)) { throw 'Environment.Storage__RootPath phải là đường dẫn tuyệt đối.' }
$storageFull = [IO.Path]::GetFullPath($storage).TrimEnd('\')
$rootFull = [IO.Path]::GetFullPath($root).TrimEnd('\')
if ($storageFull.StartsWith($rootFull + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Storage__RootPath phải nằm ngoài RootPath (thư mục bản phát hành).' }
$storageIsNew = -not (Test-Path $storage)
if ($storageIsNew) { New-Item -ItemType Directory -Path $storage | Out-Null }

# The pool must exist before its virtual account can be granted rights.
$sm = Get-ServerManager
$pool = $sm.ApplicationPools[$poolName]
if ($null -eq $pool) { $pool = $sm.ApplicationPools.Add($poolName); Write-Ok "Tạo application pool $poolName" }
$pool.ManagedRuntimeVersion = ''                                   # No Managed Code (ASP.NET Core)
$pool.ManagedPipelineMode = 'Integrated'
$pool.Enable32BitAppOnWin64 = $false
$pool.StartMode = 'AlwaysRunning'                                   # background jobs start with IIS
$pool.AutoStart = $true
$pool.ProcessModel.IdentityType = 'ApplicationPoolIdentity'         # least privilege virtual account, not LocalSystem
$pool.ProcessModel.LoadUserProfile = $true
$pool.ProcessModel.IdleTimeout = [TimeSpan]::Zero                   # never stop when idle (jobs, SLA monitors)
$pool.ProcessModel.ShutdownTimeLimit = [TimeSpan]::FromSeconds(120)
$pool.Recycling.PeriodicRestart.Time = [TimeSpan]::Zero             # no 29-hour recycle
$pool.Recycling.DisallowOverlappingRotation = $true                 # never two instances running jobs at once
$sm.CommitChanges()
Write-Ok "Application pool $poolName (AlwaysRunning, idle 0, no overlap)"

# Site files: read/execute for the pool; logs: modify (stdout troubleshooting only).
Grant-Acl $root $poolPrincipal 'RX'
Grant-Acl $logs $poolPrincipal 'M'
# File store: only Administrators, SYSTEM and the pool. Inheritance is removed only on a folder this script created.
if ($storageIsNew) { Set-RestrictedAcl $storage $poolPrincipal 'M' }
else {
    Grant-Acl $storage $poolPrincipal 'M'
    Write-Warn2 "$storage đã tồn tại: chỉ cấp thêm quyền Modify cho $poolPrincipal. Kiểm tra không còn quyền cho Users/Everyone (icacls `"$storage`")."
}
Write-Ok "Releases: $releases (RX)  · Logs: $logs (M)  · Kho tệp: $storage (M)"

# ---------------------------------------------------------------- 4. HTTPS site
Write-Step 'Site HTTPS'
$hostName = $site.HostName
$sm = Get-ServerManager
$w = $sm.Sites[$site.SiteName]
if ($null -eq $w) {
    $w = $sm.Sites.Add($site.SiteName, 'https', "*:443:$hostName", $placeholder)
    $w.Applications['/'].ApplicationPoolName = $poolName
    Write-Ok "Tạo site $($site.SiteName) → $placeholder (trang chờ đến lần triển khai đầu)"
} else {
    if ($w.Applications['/'].ApplicationPoolName -ne $poolName) { $w.Applications['/'].ApplicationPoolName = $poolName }
    Write-Ok "Site $($site.SiteName) đã có (giữ nguyên thư mục hiện tại)"
}
$w.ServerAutoStart = $true
$w.Applications['/'].SetAttributeValue('preloadEnabled', $true)   # Application Initialization warms the app after start/recycle
$https = @($w.Bindings | Where-Object { $_.Protocol -eq 'https' -and $_.Host -eq $hostName })
if ($https.Count -eq 0) { $https = @($w.Bindings.Add("*:443:$hostName", 'https')) }
foreach ($b in @($w.Bindings | Where-Object { $_.Protocol -eq 'http' })) { $w.Bindings.Remove($b) }   # HTTPS only; port 80 = redirect site
$thumb = ([string]$site.CertThumbprint) -replace '[^0-9A-Fa-f]', ''
if ($thumb) {
    $cert = Get-Item "Cert:\LocalMachine\My\$thumb" -ErrorAction SilentlyContinue
    if ($null -eq $cert) { throw "Không thấy chứng chỉ $thumb trong Cert:\LocalMachine\My" }
    if (-not $cert.HasPrivateKey) { throw 'Chứng chỉ không có private key.' }
    if ($cert.NotAfter -lt (Get-Date).AddDays(14)) { Write-Warn2 "Chứng chỉ hết hạn ngày $($cert.NotAfter.ToString('yyyy-MM-dd'))." }
    $hash = New-Object byte[] ($thumb.Length / 2)
    for ($i = 0; $i -lt $hash.Length; $i++) { $hash[$i] = [Convert]::ToByte($thumb.Substring($i * 2, 2), 16) }
    $https[0].CertificateHash = $hash
    $https[0].CertificateStoreName = 'My'
    $https[0].SetAttributeValue('sslFlags', 1)   # SNI
    Write-Ok "HTTPS *:443:$hostName (SNI) · chứng chỉ hết hạn $($cert.NotAfter.ToString('yyyy-MM-dd'))"
} elseif ($https[0].CertificateHash -and $https[0].CertificateHash.Length -gt 0) {
    # Đã có chứng chỉ gắn sẵn (vd. win-acme tự gắn/gia hạn): giữ nguyên, chỉ bật SNI.
    $https[0].SetAttributeValue('sslFlags', 1)
    Write-Ok "HTTPS *:443:$hostName đã có chứng chỉ (giữ nguyên)"
} else {
    # Không điền CertThumbprint: tìm chứng chỉ còn hạn, có private key, đúng tên miền (hoặc *.miền) trong WebHosting rồi My
    # (win-acme thường lưu ở WebHosting). Chọn cái hết hạn muộn nhất. Không tạo/đổi chứng chỉ nào.
    $parent = ($hostName -split '\.', 2)[1]
    $found = $null; $foundStore = $null
    foreach ($store in 'WebHosting', 'My') {
        $c = Get-ChildItem "Cert:\LocalMachine\$store" -ErrorAction SilentlyContinue |
            Where-Object { $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date) -and $_.NotBefore -le (Get-Date) -and
                (@($_.DnsNameList | ForEach-Object { [string]$_.Unicode }) | Where-Object { $_ -eq $hostName -or ($parent -and $_ -eq "*.$parent") }) } |
            Sort-Object NotAfter -Descending | Select-Object -First 1
        if ($c -and (-not $found -or $c.NotAfter -gt $found.NotAfter)) { $found = $c; $foundStore = $store }
    }
    if ($found) {
        $https[0].CertificateHash = $found.GetCertHash()
        $https[0].CertificateStoreName = $foundStore
        $https[0].SetAttributeValue('sslFlags', 1)   # SNI
        Write-Ok "Tự gắn chứng chỉ có sẵn cho $hostName (kho $foundStore, hết hạn $($found.NotAfter.ToString('yyyy-MM-dd')))"
    } else {
        Write-Warn2 "Không thấy chứng chỉ còn hạn cho $hostName trong LocalMachine\WebHosting hoặc \My: site HTTPS chưa chạy được. Cấp chứng chỉ (vd. win-acme) rồi chạy lại, hoặc điền CertThumbprint."
    }
}
$sm.CommitChanges()

# Site đang dừng (thường do lần trước thiếu chứng chỉ) → khởi động lại khi binding đã có chứng chỉ.
$sm = Get-ServerManager
$w = $sm.Sites[$site.SiteName]
$hasCert = @($w.Bindings | Where-Object { $_.Protocol -eq 'https' -and $_.Host -eq $hostName -and $_.CertificateHash -and $_.CertificateHash.Length -gt 0 }).Count -gt 0
if ($hasCert -and $w.State -ne 'Started') {
    try { $null = $w.Start(); Write-Ok "Khởi động site $($site.SiteName)" }
    catch { Write-Warn2 "Không khởi động được site $($site.SiteName): $($_.Exception.Message) (cổng 443 / tên miền có thể đang bị site khác dùng)." }
}

# ---------------------------------------------------------------- 5. port 80 → https redirect
if ($site.HttpRedirect) {
    Write-Step 'Site chuyển hướng HTTP → HTTPS'
    $redirName = "$($site.SiteName)-http-redirect"
    $redirDir = Join-Path $root 'http-redirect'
    if (-not (Test-Path $redirDir)) { New-Item -ItemType Directory -Path $redirDir | Out-Null }
    $cfg = @"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <system.webServer>
    <httpRedirect enabled="true" destination="https://$hostName" exactDestination="false" httpResponseStatus="Permanent" />
    <httpProtocol><customHeaders><remove name="X-Powered-By" /></customHeaders></httpProtocol>
    <security><requestFiltering removeServerHeader="true" /></security>
  </system.webServer>
</configuration>
"@
    Set-Content -Path (Join-Path $redirDir 'web.config') -Value $cfg -Encoding UTF8
    $sm = Get-ServerManager
    $rp = $sm.ApplicationPools["$redirName"]
    if ($null -eq $rp) { $rp = $sm.ApplicationPools.Add($redirName); $rp.ManagedRuntimeVersion = '' }
    $r = $sm.Sites[$redirName]
    if ($null -eq $r) {
        $r = $sm.Sites.Add($redirName, 'http', "*:80:$hostName", $redirDir)
        $r.Applications['/'].ApplicationPoolName = $redirName
    }
    $sm.CommitChanges()
    Grant-Acl $redirDir "IIS AppPool\$redirName" 'RX'
    Write-Ok "http://$hostName → https://$hostName (301)"
    $default = $sm.Sites['Default Web Site']
    if ($null -ne $default -and $default.State -eq 'Started') {
        Write-Warn2 "'Default Web Site' đang chạy trên cổng 80. Nếu không dùng, dừng nó: Stop-Website 'Default Web Site'."
    }
}

# ---------------------------------------------------------------- 6. non-secret settings
Write-Step 'Cấu hình (không bí mật) → biến môi trường của application pool'
Set-PoolEnvironment $poolName $s.Environment
$s.Environment.Keys | Sort-Object | ForEach-Object { if ([string]$s.Environment[$_]) { Write-Ok $_ } else { Write-Host "    --  $_ (trống = không đặt)" } }

$current = Get-PoolEnvironment $poolName
$missing = @('Database__ConnectionString', 'Jwt__SigningKey', 'Security__SecretKey') | Where-Object { -not $current.ContainsKey($_) }
Write-Step 'Tiếp theo'
if ($missing) { Write-Warn2 ('Chưa đặt bí mật: ' + ($missing -join ', ') + ' → .\set-secrets.ps1 (README §4).') }
Write-Host '    Sau đó triển khai: .\deploy.ps1 -Package <conbase-*.zip>'

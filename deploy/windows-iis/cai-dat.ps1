<#
.SYNOPSIS
  CONBASE – cài đặt / cập nhật bằng MỘT lệnh trên Windows Server (IIS) + SQL Server cùng máy.

.DESCRIPTION
  Giải nén gói conbase-<phiên bản>.zip (ví dụ vào C:\conbase-kit\pkg), mở PowerShell (Run as Administrator) tại thư mục đó rồi chạy:

      powershell -ExecutionPolicy Bypass -File .\cai-dat.ps1 -SqlInstance "."

  Script làm lần lượt (chạy lại an toàn – bước nào đã có thì giữ nguyên):
   1. Kiểm tra máy: PowerShell 5.1 quyền Administrator; SQL Server kết nối được bằng Windows (tài khoản đang chạy phải là sysadmin
      của SQL); SQL 2014 phải có SP3 trở lên (TLS 1.2); SQL ở chế độ Mixed Mode.
   2. install-iis.ps1: vai trò IIS, kiểm tra .NET 8 Hosting Bundle, application pool, site, thư mục, cấu hình không bí mật.
   3. Tạo CSDL (nếu chưa có) và hai login SQL:
        <Database>_migrator – db_owner, CHỈ dùng khi deploy, lưu mã hóa DPAPI (C:\ProgramData\Conbase\migration.secret), không vào IIS;
        conbase_app (Database__RuntimeUser) – login runtime của ứng dụng, không db_owner (quyền do migration cấp).
      Mật khẩu sinh ngẫu nhiên, không hiện trên màn hình, không ghi log.
   4. Bí mật vào application pool: chuỗi kết nối runtime, khóa JWT / mã hóa / benchmark, mật khẩu admin đầu tiên (chỉ lần đầu).
      Bản sao các KHÓA mới + mật khẩu admin lần đầu ghi vào MỘT tệp chỉ Administrators đọc được (mặc định Desktop\conbase-keys.txt):
      chuyển vào kho bí mật rồi XÓA tệp. Mật khẩu hai login SQL không ghi ra đâu cả (chỉ nằm trong pool / tệp DPAPI); mất thì đặt lại
      bằng -ResetLoginPasswords.
   5. deploy.ps1: kiểm tra SHA-256, migration bằng login migrator, chuyển site, health check (tự quay lại bản trước nếu lỗi).
      Lần đầu (CSDL trống) không sao lưu; từ lần cập nhật thứ hai sao lưu vào -BackupDir (mặc định D:\SqlBackup hoặc E:\SqlBackup nếu có).
   6. Sau lần khởi tạo đầu: tắt Seed__Enabled, xóa Seed__AdminPassword khỏi pool.

  Không làm (cần người quyết định): cài SQL Server / Service Pack, cài .NET Hosting Bundle, chứng chỉ HTTPS (win-acme),
  DNS, nạp dữ liệu mẫu (nap-du-lieu-10-du-an.ps1), đổi mật khẩu admin + bật MFA, lịch sao lưu.

.PARAMETER SqlInstance   Máy chủ SQL: "." hoặc "localhost" (default instance), ".\SQLEXPRESS"…  Phải cùng máy với IIS.
.PARAMETER Database      Tên CSDL (mặc định Conbase).
.PARAMETER SettingsFile  Tệp cấu hình (mặc định deploy\conbase-ws2016-sql2014.settings.psd1 – demo.conbase.vn).
.PARAMETER BackupDir     Thư mục sao lưu (dịch vụ SQL ghi được) cho các lần CẬP NHẬT. Mặc định D:\SqlBackup hoặc E:\SqlBackup nếu có.
.PARAMETER KeysFile      Nơi ghi bản sao khóa + mật khẩu admin lần đầu (mặc định Desktop của người đang chạy).
.PARAMETER NoCompression Sao lưu không nén (SQL Server Express).
.PARAMETER SkipIisFeatures  Không cài vai trò IIS (đã cài sẵn). Script cũng tự bỏ qua khi thấy đủ vai trò.
.PARAMETER ResetLoginPasswords  Login SQL đã có nhưng máy này mất bí mật (migration.secret / chuỗi kết nối runtime): đặt lại
                         mật khẩu hai login của CONBASE. Không đụng tới login nào khác.
#>
[CmdletBinding()]
param(
    [string] $SqlInstance = '.',
    [string] $Database = 'Conbase',
    [string] $SettingsFile,
    [string] $BackupDir,
    [string] $KeysFile,
    [switch] $NoCompression,
    [switch] $ResetLoginPasswords,
    [switch] $SkipIisFeatures       # IIS đã cài sẵn: không gọi Install-WindowsFeature (có máy WS2016 treo lâu ở "Collecting data")
)
$ErrorActionPreference = 'Stop'
$here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Definition }
# Works from the package root (cai-dat.ps1 next to app\ and deploy\) and from inside deploy\.
if (Test-Path (Join-Path $here 'deploy\Conbase.Iis.psm1')) { $kit = Join-Path $here 'deploy'; $pkg = $here }
elseif (Test-Path (Join-Path $here 'Conbase.Iis.psm1')) { $kit = $here; $pkg = Split-Path -Parent $here }
else { throw "Không thấy deploy\Conbase.Iis.psm1 cạnh $here – chạy script trong thư mục đã giải nén gói." }
if (-not (Test-Path (Join-Path $pkg 'release.json')) -or -not (Test-Path (Join-Path $pkg 'app\Conbase.Api.dll'))) {
    throw "Thư mục $pkg không phải gói phát hành đã giải nén (thiếu release.json hoặc app\Conbase.Api.dll)."
}
if (-not $SettingsFile) { $SettingsFile = Join-Path $kit 'conbase-ws2016-sql2014.settings.psd1' }
$SettingsFile = (Resolve-Path $SettingsFile).Path
if (-not $KeysFile) { $KeysFile = Join-Path ([Environment]::GetFolderPath('Desktop')) 'conbase-keys.txt' }
if ($Database -notmatch '^[A-Za-z][A-Za-z0-9_]{0,99}$') { throw 'Tên CSDL chỉ gồm chữ, số, gạch dưới và bắt đầu bằng chữ.' }

Import-Module (Join-Path $kit 'Conbase.Iis.psm1') -Force
Assert-ConbaseHost
$s = Read-ConbaseSettings $SettingsFile
$pool = $s.Site.AppPoolName
$hostName = $s.Site.HostName
$runtimeLogin = [string]$s.Environment['Database__RuntimeUser']
if (-not $runtimeLogin) { $runtimeLogin = 'conbase_app' }
$migratorLogin = ($Database.ToLowerInvariant() -replace '[^a-z0-9_]', '') + '_migrator'
foreach ($l in $runtimeLogin, $migratorLogin) { if ($l -notmatch '^[A-Za-z][A-Za-z0-9_]{0,99}$') { throw "Tên login không hợp lệ: $l" } }
$migrationSecret = Join-Path $env:ProgramData 'Conbase\migration.secret'
$release = Get-Content (Join-Path $pkg 'release.json') -Raw -Encoding UTF8 | ConvertFrom-Json

Write-Host ''
Write-Host "CONBASE $($release.version) (commit $($release.commit)) → https://$hostName" -ForegroundColor Cyan
Write-Host "  SQL: $SqlInstance / CSDL $Database   Cấu hình: $SettingsFile"

# ------------------------------------------------------------------ helpers (no secret is ever printed)
function New-Secret([int] $Length) {
    # letters + digits + '-_' only: safe inside a connection string and in T-SQL N'…'; prefix guarantees the SQL complexity policy
    $raw = (New-RandomKey ($Length)) -replace '[^A-Za-z0-9]', ''
    'Cb' + $raw.Substring(0, [Math]::Min($raw.Length, $Length - 6)) + '-7x_'
}
function Open-AdminSql {
    $b = New-Object System.Data.SqlClient.SqlConnectionStringBuilder
    $b['Data Source'] = $SqlInstance; $b['Initial Catalog'] = 'master'; $b['Integrated Security'] = $true
    $b['Encrypt'] = $true; $b['TrustServerCertificate'] = $true; $b['Connect Timeout'] = 15
    $c = New-Object System.Data.SqlClient.SqlConnection $b.ConnectionString
    try { $c.Open() } catch {
        throw ("Không kết nối được SQL '$SqlInstance' bằng tài khoản Windows $env:USERDOMAIN\$env:USERNAME (cần là sysadmin, SQL 2014 phải có SP3 để dùng TLS 1.2). " +
               "Chi tiết: $($_.Exception.InnerException.Message)$($_.Exception.Message)")
    }
    $c
}
function Invoke-Sql($Conn, [string] $Sql, [hashtable] $P = @{}, [switch] $Scalar, [switch] $Quiet) {
    $cmd = $Conn.CreateCommand(); $cmd.CommandTimeout = 120; $cmd.CommandText = $Sql
    foreach ($k in $P.Keys) { [void]$cmd.Parameters.AddWithValue($k, $P[$k]) }
    try { if ($Scalar) { $cmd.ExecuteScalar() } else { [void]$cmd.ExecuteNonQuery() } }
    catch {
        # the SQL text may hold a generated password: report only the server's message number/text
        $m = if ($_.Exception.InnerException) { $_.Exception.InnerException.Message } else { $_.Exception.Message }
        if ($Quiet) { throw 'Lệnh SQL thất bại (nội dung không hiển thị vì có mật khẩu).' }
        throw "Lệnh SQL thất bại: $m"
    }
}
function Get-SqlLoginBuilder([string] $Login, [string] $Password) {
    $b = New-Object System.Data.SqlClient.SqlConnectionStringBuilder
    $b['Data Source'] = $(if ($SqlInstance -eq '.') { 'localhost' } else { $SqlInstance })
    $b['Initial Catalog'] = $Database; $b['Encrypt'] = $true; $b['TrustServerCertificate'] = $true   # SQL on this same machine
    $b['User ID'] = $Login; $b['Password'] = $Password
    $b
}

# ------------------------------------------------------------------ 1. SQL Server checks
Write-Step 'Kiểm tra SQL Server'
$sql = Open-AdminSql
try {
    $isAdmin = [int](Invoke-Sql $sql "SELECT IS_SRVROLEMEMBER('sysadmin')" -Scalar)
    if ($isAdmin -ne 1) { throw "Tài khoản $env:USERDOMAIN\$env:USERNAME không phải sysadmin trên SQL '$SqlInstance'." }
    $ver = [string](Invoke-Sql $sql "SELECT CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(32))" -Scalar)
    $level = [string](Invoke-Sql $sql "SELECT CAST(SERVERPROPERTY('ProductLevel') AS nvarchar(32))" -Scalar)
    $parts = $ver.Split('.')
    $major = [int]$parts[0]; $build = [int]$parts[2]
    if ($major -lt 12) { throw "SQL Server $ver quá cũ – cần SQL Server 2014 SP3 trở lên." }
    if ($major -eq 12 -and $build -lt 6024) { throw "SQL Server 2014 $level ($ver): cài Service Pack 3 + bản cập nhật bảo mật mới nhất của SP3 trước (Bước 6.2 hướng dẫn) rồi chạy lại." }
    Write-Ok "SQL Server $ver $level"
    if ([int](Invoke-Sql $sql "SELECT CAST(SERVERPROPERTY('IsIntegratedSecurityOnly') AS int)" -Scalar) -eq 1) {
        throw 'SQL Server đang ở chế độ chỉ Windows Authentication: bật Mixed Mode (SSMS › Properties › Security) rồi khởi động lại dịch vụ SQL.'
    }
    Write-Ok 'Mixed Mode'
} catch { $sql.Close(); throw }

# ------------------------------------------------------------------ 2. IIS (idempotent)
Write-Step 'IIS, application pool, site (install-iis.ps1)'
if (-not $SkipIisFeatures -and (Get-Command Get-WindowsFeature -ErrorAction SilentlyContinue)) {
    $need = 'Web-Server', 'Web-Static-Content', 'Web-Default-Doc', 'Web-Http-Errors', 'Web-Http-Redirect', 'Web-Http-Logging',
            'Web-Request-Monitor', 'Web-Filtering', 'Web-Stat-Compression', 'Web-AppInit', 'Web-Mgmt-Console', 'Web-Scripting-Tools'
    $missing = @(Get-WindowsFeature -Name $need | Where-Object { -not $_.Installed })
    if ($missing.Count -eq 0) { $SkipIisFeatures = $true; Write-Ok 'Các vai trò IIS cần thiết đã cài – bỏ qua bước cài' }
    else { Write-Warn2 ('Sẽ cài thêm: ' + (($missing | ForEach-Object Name) -join ', ') + ' (có thể mất vài phút)') }
}
if ($SkipIisFeatures) { & (Join-Path $kit 'install-iis.ps1') -SettingsFile $SettingsFile -SkipFeatures }
else { & (Join-Path $kit 'install-iis.ps1') -SettingsFile $SettingsFile }
$envNow = Get-PoolEnvironment $pool

# ------------------------------------------------------------------ 3. database + logins
Write-Step "CSDL $Database và hai login"
try {
    $dbExists = [int](Invoke-Sql $sql 'SELECT COUNT(*) FROM sys.databases WHERE name = @db' @{ '@db' = $Database } -Scalar) -eq 1
    if (-not $dbExists) {
        Invoke-Sql $sql "CREATE DATABASE [$Database];"
        Write-Ok "Tạo CSDL $Database"
    } else { Write-Ok "CSDL $Database đã có" }
    $firstInstall = -not $dbExists -or [int](Invoke-Sql $sql "SELECT COUNT(*) FROM [$Database].sys.tables WHERE name = 'SchemaVersion' AND schema_id = SCHEMA_ID('dbo')" -Scalar) -eq 0

    $haveMigSecret = Test-Path $migrationSecret
    $haveRuntime = $envNow.ContainsKey('Database__ConnectionString')
    $newSecrets = [ordered]@{}
    foreach ($pair in @(@{ L = $migratorLogin; Have = $haveMigSecret; Kind = 'migrator' }, @{ L = $runtimeLogin; Have = $haveRuntime; Kind = 'runtime' })) {
        $exists = [int](Invoke-Sql $sql 'SELECT COUNT(*) FROM sys.server_principals WHERE name = @n' @{ '@n' = $pair.L } -Scalar) -eq 1
        if ($exists -and $pair.Have) { Write-Ok "Login $($pair.L) đã có, bí mật đã lưu trên máy này – giữ nguyên"; continue }
        if ($exists -and -not $ResetLoginPasswords) {
            throw "Login $($pair.L) đã có nhưng máy này chưa lưu mật khẩu của nó. Chạy lại với -ResetLoginPasswords để đặt mật khẩu mới (chỉ login của CONBASE)."
        }
        $pw = New-Secret 32
        if ($exists) {
            Invoke-Sql $sql "ALTER LOGIN [$($pair.L)] WITH PASSWORD = N'$pw', CHECK_POLICY = ON;" -Quiet
            Write-Ok "Đặt lại mật khẩu login $($pair.L)"
        } else {
            Invoke-Sql $sql "CREATE LOGIN [$($pair.L)] WITH PASSWORD = N'$pw', CHECK_POLICY = ON, CHECK_EXPIRATION = OFF, DEFAULT_DATABASE = [$Database];" -Quiet
            Write-Ok "Tạo login $($pair.L)"
        }
        $newSecrets[$pair.Kind] = $pw
        $pw = $null
    }
    # database users (the runtime user's rights are granted by the migrations through Database__RuntimeUser)
    Invoke-Sql $sql ("USE [$Database]; " +
        "IF USER_ID(N'$migratorLogin') IS NULL CREATE USER [$migratorLogin] FOR LOGIN [$migratorLogin]; " +
        "IF IS_ROLEMEMBER('db_owner', N'$migratorLogin') <> 1 ALTER ROLE db_owner ADD MEMBER [$migratorLogin]; " +
        "IF USER_ID(N'$runtimeLogin') IS NULL CREATE USER [$runtimeLogin] FOR LOGIN [$runtimeLogin];")
    Write-Ok "User $migratorLogin (db_owner, chỉ khi deploy), $runtimeLogin (runtime, không db_owner)"
    if ([int](Invoke-Sql $sql "SELECT IS_SRVROLEMEMBER('sysadmin', @n)" @{ '@n' = $runtimeLogin } -Scalar) -eq 1) {
        throw "Login runtime $runtimeLogin đang là sysadmin – gỡ quyền này trước (ứng dụng không chạy bằng sysadmin)."
    }
} finally { $sql.Close() }

# ------------------------------------------------------------------ 4. secrets (pool + DPAPI file + one restricted copy)
Write-Step 'Bí mật (không hiện giá trị)'
$copy = [ordered]@{}
$set = @{}
if ($newSecrets.Contains('runtime')) {
    $set['Database__ConnectionString'] = (Get-SqlLoginBuilder $runtimeLogin $newSecrets['runtime']).ConnectionString
}
foreach ($k in ([ordered]@{ 'Jwt__SigningKey' = 48; 'Security__SecretKey' = 32; 'Benchmark__PoolKey' = 48 }).GetEnumerator()) {
    if ($envNow.ContainsKey($k.Key) -and $envNow[$k.Key]) { Write-Ok "$($k.Key) đã có – giữ nguyên"; continue }
    $set[$k.Key] = New-RandomKey $k.Value
    $copy[$k.Key] = $set[$k.Key]
}
$seedOn = [string]$s.Environment['Seed__Enabled'] -eq 'true'
if ($firstInstall -and $seedOn -and -not $envNow.ContainsKey('Seed__AdminPassword')) {
    $set['Seed__AdminPassword'] = New-Secret 20
    $copy["Mật khẩu đầu tiên của '$($s.Environment['Seed__AdminUserName'])' (đổi ngay sau khi đăng nhập)"] = $set['Seed__AdminPassword']
}
if ($newSecrets.Contains('migrator')) {
    $mb = Get-SqlLoginBuilder $migratorLogin $newSecrets['migrator']
    $dir = Split-Path $migrationSecret -Parent
    if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir | Out-Null; Set-RestrictedAcl $dir }
    ConvertTo-SecureString $mb.ConnectionString -AsPlainText -Force | ConvertFrom-SecureString | Set-Content -Path $migrationSecret -Encoding ASCII
    Set-RestrictedAcl $migrationSecret
    Write-Ok "Chuỗi kết nối migration: $migrationSecret (DPAPI, chỉ $env:USERDOMAIN\$env:USERNAME trên máy này giải mã được)"
    $mb = $null
}
if ($copy.Count -gt 0) {
    $target = $KeysFile
    if (Test-Path $target) { $target = $KeysFile -replace '\.txt$', ("-{0:yyyyMMdd-HHmmss}.txt" -f (Get-Date)) }
    New-Item -ItemType File -Path $target | Out-Null
    Set-RestrictedAcl $target
    $lines = @("# CONBASE $hostName – tạo $(Get-Date -Format s) trên $env:COMPUTERNAME. Chuyển vào kho bí mật rồi XÓA tệp này.",
               '# Security__SecretKey mất là mất mọi bí mật đã mã hóa (TOTP, kết nối ngân hàng…): phải sao lưu riêng, KHÔNG cùng bản sao lưu CSDL.')
    $lines += $copy.Keys | ForEach-Object { "$_ = $($copy[$_])" }
    Set-Content -Path $target -Value $lines -Encoding UTF8
    Write-Warn2 "Đã ghi bản sao bí mật mới vào $target (chỉ Administrators đọc được). Chuyển vào kho bí mật rồi XÓA."
}
if ($set.Count -gt 0) { Set-PoolEnvironment $pool $set; $set.Keys | Sort-Object | ForEach-Object { Write-Ok "Đã đặt $_" } }
if (-not $firstInstall) {
    # install-iis.ps1 re-wrote Seed__Enabled from the settings file: the tenant already exists, keep seeding off
    Set-PoolEnvironment $pool @{ 'Seed__Enabled' = 'false' }
    [void](Remove-PoolEnvironment $pool @('Seed__AdminPassword'))
}
$set.Clear(); $copy.Clear(); $newSecrets.Clear()

# ------------------------------------------------------------------ 5. deploy
Write-Step 'Triển khai (deploy.ps1)'
$deployArgs = @{ Package = $pkg; SettingsFile = $SettingsFile; MigrationSecretFile = $migrationSecret; Yes = $true }
if ($firstInstall) { $deployArgs['SkipBackup'] = $true; Write-Ok 'CSDL trống: lần cài đầu, không cần sao lưu' }
else {
    if (-not $BackupDir) { $BackupDir = @('D:\SqlBackup', 'E:\SqlBackup') | Where-Object { Test-Path $_ } | Select-Object -First 1 }
    if (-not $BackupDir) { throw 'CSDL đã có dữ liệu: cần -BackupDir <thư mục dịch vụ SQL ghi được> để sao lưu trước khi cập nhật.' }
    $deployArgs['BackupDir'] = $BackupDir
    if ($NoCompression) { $deployArgs['NoCompression'] = $true }
}
& (Join-Path $kit 'deploy.ps1') @deployArgs

# ------------------------------------------------------------------ 6. first start done → seeding off
if ($firstInstall -and $seedOn) {
    Write-Step 'Khóa cấu hình sau lần khởi tạo đầu'
    Set-PoolEnvironment $pool @{ 'Seed__Enabled' = 'false' }
    [void](Remove-PoolEnvironment $pool @('Seed__AdminPassword'))
    $sm = Get-ServerManager; [void]$sm.ApplicationPools[$pool].Recycle()
    Write-Ok 'Seed__Enabled=false, đã xóa Seed__AdminPassword khỏi pool'
}

Write-Host ''
Write-Host '==> Xong' -ForegroundColor Green
Write-Host "    Mở https://$hostName – đăng nhập '$($s.Environment['Seed__AdminUserName'])' bằng mật khẩu trong tệp bí mật (nếu là lần đầu)."
Write-Host '    Việc còn lại (người làm):'
Write-Host '      1. Đổi mật khẩu admin và bật MFA (Tài khoản › Bảo mật).'
Write-Host '      2. Chuyển tệp conbase-keys*.txt vào kho bí mật rồi XÓA khỏi Desktop.'
Write-Host "      3. (Tùy chọn) nạp dữ liệu 10 dự án: sao lưu CSDL, rồi .\deploy\nap-du-lieu-10-du-an.ps1 -BaseUrl https://$hostName"
Write-Host '      4. Lịch sao lưu hằng đêm (SQL Server Agent) + sao lưu kho tệp – Bước 12 hướng dẫn.'
Write-Host '    Cập nhật bản sau: giải nén gói mới, chạy lại đúng lệnh này (tự sao lưu vào D:\SqlBackup / E:\SqlBackup hoặc -BackupDir).'

<#
.SYNOPSIS
  CONBASE – deploys one release package to IIS (or rolls back to the previous release).

.DESCRIPTION
  Each release goes to its own folder <RootPath>\releases\<release-id>; the site is switched to it only after the
  database step succeeded, so the previous release stays on disk for a fast rollback.

   1. Checks the package (release.json + SHA256SUMS) and copies it to a new release folder.
   2. Shows the plan and asks for confirmation (type the site name), unless -Yes.
   3. app_offline.htm → the running app stops gracefully (users see a maintenance page).
   4. Full database backup WITH CHECKSUM (+ optional copy of the file store). Unless -SkipBackup.
   5. dotnet Conbase.Api.dll --migrate with the MIGRATION login (never stored in IIS) and the pool's settings.
   6. Switches the site to the new folder, recycles the pool, removes app_offline.
   7. Health check (GET /health, security headers) and scan of the Application event log for SECURITY:/Configuration:.
   8. On a failed health check the site is switched back to the previous release FILES (the database is NOT rolled back:
      that needs a decision – see README §8).

  If the backup or the migration fails, nothing is switched: app_offline is removed and the old release keeps running.

.EXAMPLE
  .\deploy.ps1 -Package D:\drop\conbase-20261214-1530-c57fe23.zip -BackupDir 'E:\SqlBackup'
  .\deploy.ps1 -Rollback
#>
[CmdletBinding(DefaultParameterSetName = 'Deploy')]
param(
    [Parameter(ParameterSetName = 'Deploy', Mandatory)] [string] $Package,
    [Parameter(ParameterSetName = 'Deploy')] [string] $BackupDir,               # folder as seen by the SQL Server service
    [Parameter(ParameterSetName = 'Deploy')] [switch] $SkipBackup,
    [Parameter(ParameterSetName = 'Deploy')] [switch] $NoCompression,           # SQL Server Express has no backup compression
    [Parameter(ParameterSetName = 'Deploy')] [string] $StorageBackupDir,        # optional robocopy target for the file store
    [Parameter(ParameterSetName = 'Deploy')] [string] $MigrationSecretFile = (Join-Path $env:ProgramData 'Conbase\migration.secret'),
    [Parameter(ParameterSetName = 'Deploy')] [switch] $NoAutoRollback,
    [Parameter(ParameterSetName = 'Rollback', Mandatory)] [switch] $Rollback,
    [string] $SettingsFile,
    [string] $HealthUrl,
    [switch] $Yes
)
$ErrorActionPreference = 'Stop'   # stop at the first error (the module's own preference does not reach the script)
# $PSScriptRoot is empty in param defaults (and sometimes at all) under `powershell -File` on Windows PowerShell 5.1
$here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Definition }
if (-not $SettingsFile) { $SettingsFile = Join-Path $here 'conbase.settings.psd1' }
Import-Module (Join-Path $here 'Conbase.Iis.psm1') -Force
Assert-ConbaseHost
$s = Read-ConbaseSettings $SettingsFile
$siteName = $s.Site.SiteName
$poolName = $s.Site.AppPoolName
$root = $s.Site.RootPath
$releases = Join-Path $root 'releases'
$logs = Join-Path $root 'logs'
$historyFile = Join-Path $releases 'history.json'
if (-not $HealthUrl) { $HealthUrl = "https://$($s.Site.HostName)/health" }
$keep = if ($s.Site.ContainsKey('KeepReleases')) { [Math]::Max(2, [int]$s.Site.KeepReleases) } else { 5 }
$started = Get-Date
$stamp = $started.ToString('yyyyMMdd-HHmmss')
if (-not (Test-Path $logs)) { New-Item -ItemType Directory -Path $logs | Out-Null }
Start-Transcript -Path (Join-Path $logs "deploy-$stamp.log") | Out-Null   # the script never prints secret values

function Get-SitePath {
    $sm = Get-ServerManager
    $w = $sm.Sites[$siteName]
    if ($null -eq $w) { throw "Không có site '$siteName'. Chạy install-iis.ps1 trước." }
    [Environment]::ExpandEnvironmentVariables($w.Applications['/'].VirtualDirectories['/'].PhysicalPath)
}
function Switch-SitePath([string] $Path) {
    $sm = Get-ServerManager
    $sm.Sites[$siteName].Applications['/'].VirtualDirectories['/'].PhysicalPath = $Path
    $sm.CommitChanges()
    $sm = Get-ServerManager
    $p = $sm.ApplicationPools[$poolName]
    if ($p.State -eq 'Started') { [void]$p.Recycle() } else { [void]$p.Start() }
}
function Set-Offline([string] $Path) {
    if (-not (Test-Path (Join-Path $Path 'Conbase.Api.dll'))) { return }   # placeholder folder: nothing running
    Set-Content -Path (Join-Path $Path 'app_offline.htm') -Encoding UTF8 -Value @'
<!doctype html><html lang="vi"><head><meta charset="utf-8"><title>CONBASE – bảo trì</title>
<style>body{font-family:Segoe UI,Arial,sans-serif;display:grid;place-items:center;min-height:90vh;color:#1f2937}</style></head>
<body><main><h1>Hệ thống đang được nâng cấp</h1><p>Vui lòng quay lại sau ít phút.</p></main></body></html>
'@
    Start-Sleep -Seconds 8   # ANCM shuts the app down gracefully when app_offline.htm appears
}
function Set-Online([string] $Path) {
    if (-not (Test-Path (Join-Path $Path 'Conbase.Api.dll'))) { return }   # the placeholder keeps its "installing" page
    Remove-Item (Join-Path $Path 'app_offline.htm') -ErrorAction SilentlyContinue
}
function Read-History { if (Test-Path $historyFile) { @(Get-Content $historyFile -Raw -Encoding UTF8 | ConvertFrom-Json) } else { @() } }
function Add-History($entry) {
    $h = @(Read-History) + @($entry)
    ConvertTo-Json -InputObject $h -Depth 4 | Set-Content -Path $historyFile -Encoding UTF8
}

function Test-Health {
    $deadline = (Get-Date).AddMinutes(3)
    $last = ''
    while ((Get-Date) -lt $deadline) {
        try {
            $r = Invoke-WebRequest -Uri $HealthUrl -UseBasicParsing -TimeoutSec 30
            $body = $r.Content | ConvertFrom-Json
            if ($r.StatusCode -eq 200 -and $body.status -eq 'healthy') {
                Write-Ok "$HealthUrl → 200 healthy"
                foreach ($h in 'Content-Security-Policy', 'Strict-Transport-Security', 'X-Content-Type-Options') {
                    if ($r.Headers[$h]) { Write-Ok "header $h" } else { Write-Warn2 "Thiếu header $h (HSTS chỉ có khi truy cập qua HTTPS)" }
                }
                if ($r.Headers['Server'] -or $r.Headers['X-Powered-By']) { Write-Warn2 'Header Server/X-Powered-By vẫn lộ ra.' }
                return $true
            }
            $last = "HTTP $($r.StatusCode) $($body.status)"
        } catch { $last = $_.Exception.Message }
        Start-Sleep -Seconds 5
    }
    Write-Warn2 "Health check thất bại: $last"
    $false
}
function Show-StartupWarnings {
    $ev = @(Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = $started } -ErrorAction SilentlyContinue |
        Where-Object { $_.Message -match 'SECURITY:|Configuration:|IIS AspNetCore Module|Application startup exception' } | Select-Object -First 20)
    if ($ev.Count -eq 0) { Write-Ok 'Event log Application: không có cảnh báo SECURITY:/Configuration:/ANCM kể từ lúc bắt đầu'; return }
    Write-Warn2 'Event log Application có cảnh báo cần xử lý (chỉ tên khóa, không có giá trị bí mật):'
    foreach ($e in $ev) { Write-Host ("      [{0:HH:mm:ss}] {1}" -f $e.TimeCreated, (($e.Message -split "`n" | Where-Object { $_ -match 'SECURITY:|Configuration:|exception|ANCM|AspNetCore' } | Select-Object -First 2) -join ' ').Trim()) }
}

try {
    $current = Get-SitePath

    # ============================================================ rollback
    if ($Rollback) {
        $last = @(Read-History | Where-Object { $_.result -eq 'deployed' }) | Select-Object -Last 1
        if ($null -eq $last -or -not $last.previous -or -not (Test-Path (Join-Path $last.previous 'Conbase.Api.dll'))) { throw 'Không có bản phát hành trước để quay lại.' }
        Write-Step "Quay lại bản trước"
        Write-Host "    Hiện tại : $current"
        Write-Host "    Quay về  : $($last.previous)"
        Write-Warn2 'Chỉ đổi TỆP ứng dụng. CSDL giữ nguyên: nếu bản mới đã chạy migration không tương thích ngược, xem README §8 (rollback CSDL cần phê duyệt).'
        if (-not $Yes -and (Read-Host "Gõ tên site '$siteName' để xác nhận") -ne $siteName) { throw 'Đã hủy.' }
        Set-Offline $current
        Switch-SitePath $last.previous
        Set-Online $last.previous
        Set-Online $current
        $ok = Test-Health
        Show-StartupWarnings
        Add-History ([pscustomobject]@{ time = (Get-Date).ToString('s'); release = $last.previous; previous = $current; commit = ''; result = $(if ($ok) { 'rolled-back' } else { 'rollback-unhealthy' }) })
        if (-not $ok) { throw 'Bản trước cũng không qua health check – kiểm tra event log và README §9.' }
        return
    }

    # ============================================================ 1. package
    Write-Step 'Kiểm tra gói phát hành'
    if (-not (Test-Path $Package)) { throw "Không thấy $Package" }
    $work = Join-Path $releases "_incoming-$stamp"
    if ((Get-Item $Package).PSIsContainer) { Copy-Item -Path $Package -Destination $work -Recurse }
    else {
        $zipHashFile = "$Package.sha256"
        if (Test-Path $zipHashFile) {
            $expected = ((Get-Content $zipHashFile -Raw).Trim() -split '\s+')[0]
            if ((Get-FileHash $Package -Algorithm SHA256).Hash -ne $expected.ToUpperInvariant()) { throw "SHA-256 của $Package không khớp $zipHashFile" }
            Write-Ok 'SHA-256 của tệp zip khớp'
        }
        Expand-Archive -Path $Package -DestinationPath $work
    }
    $manifest = Get-Content (Join-Path $work 'release.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    $app = Join-Path $work 'app'
    foreach ($f in 'Conbase.Api.dll', 'web.config', 'wwwroot\index.html') { if (-not (Test-Path (Join-Path $app $f))) { throw "Gói thiếu app\$f" } }
    $bad = 0
    foreach ($line in Get-Content (Join-Path $work 'SHA256SUMS') -Encoding UTF8) {
        if (-not $line.Trim()) { continue }
        $hash, $rel = $line -split '  ', 2
        $p = Join-Path $app ($rel -replace '/', '\')
        if (-not (Test-Path -LiteralPath $p) -or (Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash -ne $hash.ToUpperInvariant()) { $bad++; Write-Warn2 "Sai/thiếu: $rel" }
    }
    if ($bad -gt 0) { throw "$bad tệp không khớp SHA256SUMS – gói hỏng hoặc bị sửa." }
    if (Test-Path (Join-Path $app 'appsettings.Development.json')) { throw 'Gói chứa appsettings.Development.json – build lại bằng build-release.ps1.' }
    $releaseId = "$($manifest.version)"
    $target = Join-Path $releases $releaseId
    if (Test-Path $target) { throw "Bản $releaseId đã có ở $target. Muốn chạy lại bản cũ: dùng -Rollback hoặc xóa thư mục đó (khi nó không phải bản đang chạy)." }
    Move-Item -Path $app -Destination $target
    Copy-Item (Join-Path $work 'release.json') $target
    Remove-Item $work -Recurse -Force
    # stdout log (troubleshooting only, off by default) goes to <RootPath>\logs, never inside the release folder
    $wc = Join-Path $target 'web.config'
    (Get-Content $wc -Raw -Encoding UTF8).Replace('.\logs\stdout', (Join-Path $logs 'stdout')) | Set-Content -Path $wc -Encoding UTF8
    Write-Ok "Bản $releaseId (commit $($manifest.commit), build $($manifest.builtUtc)) → $target"

    # ============================================================ 2. settings + plan
    try {   # until the operator confirms, a failed check removes the release folder it just unpacked
    $envVars = Get-PoolEnvironment $poolName
    foreach ($k in 'Database__ConnectionString', 'Jwt__SigningKey') { if (-not $envVars.ContainsKey($k)) { throw "Pool $poolName chưa có $k – chạy set-secrets.ps1." } }
    if ($envVars['Database__AutoMigrate'] -ne 'false') { Write-Warn2 'Database__AutoMigrate nên là false (migration chỉ chạy ở bước triển khai).' }
    if (-not (Test-Path $MigrationSecretFile)) { throw "Thiếu $MigrationSecretFile – chạy set-secrets.ps1 -SaveMigrationConnection (bằng chính tài khoản Windows chạy deploy)." }
    $migSecure = (Get-Content $MigrationSecretFile -Raw).Trim() | ConvertTo-SecureString   # DPAPI: only this user on this machine
    $migBuilder = New-Object System.Data.SqlClient.SqlConnectionStringBuilder (ConvertFrom-SecureStringPlain $migSecure)
    $dbName = $migBuilder.InitialCatalog
    if (-not $dbName) { throw 'Chuỗi kết nối migration thiếu Database/Initial Catalog.' }
    if (-not $SkipBackup -and -not $BackupDir) { throw 'Cần -BackupDir (thư mục mà dịch vụ SQL Server ghi được), hoặc -SkipBackup nếu đã sao lưu bằng cách khác.' }

    Write-Step 'Kế hoạch'
    Write-Host "    Site           : $siteName (pool $poolName)"
    Write-Host "    Đang chạy      : $current"
    Write-Host "    Bản mới        : $target"
    Write-Host "    CSDL           : $dbName trên $($migBuilder.DataSource)"
    Write-Host ("    Sao lưu        : " + $(if ($SkipBackup) { 'BỎ QUA (-SkipBackup)' } else { $BackupDir }))
    Write-Host "    Health check   : $HealthUrl"
    Write-Host '    Người dùng thấy trang bảo trì trong lúc sao lưu + migration.'
    if (-not $Yes -and (Read-Host "Gõ tên site '$siteName' để tiếp tục") -ne $siteName) {
        throw 'Đã hủy – không thay đổi gì.'
    }

    } catch {
        if (Test-Path $target) { Remove-Item $target -Recurse -Force -ErrorAction SilentlyContinue }
        throw
    }

    # ============================================================ 3. offline
    Write-Step 'Đưa ứng dụng vào trạng thái bảo trì (app_offline.htm)'
    Set-Offline $current
    Write-Ok 'Đã dừng ứng dụng đang chạy'

    try {
        # ======================================================== 4. backup
        if (-not $SkipBackup) {
            Write-Step "Sao lưu CSDL $dbName"
            # path on the SQL Server machine: plain string (Join-Path would require the drive to exist HERE)
            $file = $BackupDir.TrimEnd('\') + '\' + ("{0}_FULL_{1}_before_{2}.bak" -f $dbName, $stamp, $releaseId)
            $opt = if ($NoCompression) { 'NO_COMPRESSION' } else { 'COMPRESSION' }
            $conn = New-Object System.Data.SqlClient.SqlConnection $migBuilder.ConnectionString
            $conn.Open()
            try {
                $cmd = $conn.CreateCommand()
                $cmd.CommandTimeout = 0
                # database name and file are parameters (no string building); same options as database/backup/backup-full.sql
                $cmd.CommandText = "BACKUP DATABASE @db TO DISK = @file WITH CHECKSUM, $opt, INIT, FORMAT, NAME = @name;"
                [void]$cmd.Parameters.AddWithValue('@db', $dbName)
                [void]$cmd.Parameters.AddWithValue('@file', $file)
                [void]$cmd.Parameters.AddWithValue('@name', "$dbName full before $releaseId")
                [void]$cmd.ExecuteNonQuery()
                Write-Ok "Đã sao lưu: $file"
                try {
                    $v = $conn.CreateCommand(); $v.CommandTimeout = 0
                    $v.CommandText = 'RESTORE VERIFYONLY FROM DISK = @file WITH CHECKSUM;'
                    [void]$v.Parameters.AddWithValue('@file', $file)
                    [void]$v.ExecuteNonQuery()
                    Write-Ok 'RESTORE VERIFYONLY: hợp lệ'
                } catch {
                    Write-Warn2 "Không chạy được RESTORE VERIFYONLY bằng login migration ($($_.Exception.Message.Split([Environment]::NewLine)[0])). Bản sao lưu đã có CHECKSUM; kiểm tra khôi phục định kỳ bằng database/backup/restore-test.sql (DBA)."
                }
            } finally { $conn.Dispose() }
            if ($StorageBackupDir) {
                $storage = $envVars['Storage__RootPath']
                Write-Step "Sao chép kho tệp $storage → $StorageBackupDir"
                & robocopy $storage $StorageBackupDir /E /COPY:DAT /DCOPY:T /R:1 /W:1 /NP /NFL /NDL /NJH | Out-Host
                if ($LASTEXITCODE -ge 8) { throw "robocopy thất bại (mã $LASTEXITCODE)" }
                Write-Ok 'Kho tệp đã sao chép (chỉ thêm/cập nhật, không xóa ở đích)'
            }
        } else {
            Write-Warn2 'Bỏ qua sao lưu theo -SkipBackup.'
        }

        # ======================================================== 5. migrate
        Write-Step 'Migration CSDL (dotnet Conbase.Api.dll --migrate)'
        $psi = New-Object System.Diagnostics.ProcessStartInfo
        $psi.FileName = 'dotnet'
        $psi.Arguments = '"' + (Join-Path $target 'Conbase.Api.dll') + '" --migrate'
        $psi.WorkingDirectory = $target
        $psi.UseShellExecute = $false
        foreach ($k in $envVars.Keys) { $psi.EnvironmentVariables[$k] = $envVars[$k] }   # same settings as the site
        $psi.EnvironmentVariables['Database__MigrationConnectionString'] = $migBuilder.ConnectionString   # this process only
        $psi.EnvironmentVariables['Jobs__Enabled'] = 'false'
        $proc = [Diagnostics.Process]::Start($psi)
        $proc.WaitForExit()
        $psi.EnvironmentVariables.Clear()
        if ($proc.ExitCode -ne 0) { throw "Migration thất bại (mã $($proc.ExitCode))." }
        Write-Ok 'Migration xong'
    } catch {
        Write-Warn2 $_.Exception.Message
        Write-Warn2 'Đưa bản đang chạy trở lại hoạt động; site KHÔNG chuyển sang bản mới.'
        Write-Warn2 'Nếu migration lỗi giữa chừng: xem bảng dbo.SchemaVersion; mỗi script chạy trong transaction riêng. Khôi phục CSDL từ bản sao lưu chỉ khi có phê duyệt (README §8).'
        Set-Online $current
        Add-History ([pscustomobject]@{ time = (Get-Date).ToString('s'); release = $target; previous = $current; commit = $manifest.commit; result = 'failed-before-switch' })
        Remove-Item $target -Recurse -Force -ErrorAction SilentlyContinue   # never served: the same package can be deployed again
        throw
    } finally { $migBuilder = $null; $migSecure = $null }

    # ============================================================ 6. switch
    Write-Step 'Chuyển site sang bản mới'
    Switch-SitePath $target
    Set-Online $current
    Write-Ok "$siteName → $target"

    # ============================================================ 7. verify
    Write-Step 'Kiểm tra sau triển khai'
    $ok = Test-Health
    Show-StartupWarnings
    if ($ok) {
        Add-History ([pscustomobject]@{ time = (Get-Date).ToString('s'); release = $target; previous = $current; commit = $manifest.commit; result = 'deployed' })
    } elseif (-not $NoAutoRollback -and (Test-Path (Join-Path $current 'Conbase.Api.dll'))) {
        # ======================================================== 8. automatic file rollback
        Write-Step 'Bản mới không đạt health check → chuyển lại TỆP bản trước'
        Switch-SitePath $current
        Add-History ([pscustomobject]@{ time = (Get-Date).ToString('s'); release = $target; previous = $current; commit = $manifest.commit; result = 'auto-rolled-back' })
        $back = Test-Health
        Write-Warn2 'CSDL đã ở phiên bản mới (migration đã chạy). Các migration được thiết kế tương thích ngược; nếu bản cũ báo lỗi, xem README §8.'
        throw ("Triển khai thất bại, đã quay lại $current" + $(if ($back) { ' (đang hoạt động).' } else { ' – nhưng bản cũ cũng không đạt health check!' }))
    } else {
        Add-History ([pscustomobject]@{ time = (Get-Date).ToString('s'); release = $target; previous = $current; commit = $manifest.commit; result = 'unhealthy' })
        throw 'Bản mới không đạt health check. Kiểm tra event log; quay lại: .\deploy.ps1 -Rollback'
    }

    # ============================================================ 9. prune old releases
    $protected = @($target, $current) + @(Read-History | Select-Object -Last 3 | ForEach-Object { $_.previous })
    $old = @(Get-ChildItem $releases -Directory | Where-Object { $_.Name -notlike '_*' -and $protected -notcontains $_.FullName } |
        Sort-Object CreationTime -Descending | Select-Object -Skip ([Math]::Max(0, $keep - 2)))
    foreach ($d in $old) { Remove-Item $d.FullName -Recurse -Force; Write-Ok "Dọn bản cũ $($d.Name)" }

    Write-Step "HOÀN TẤT – CONBASE $releaseId đang chạy"
} finally {
    Stop-Transcript | Out-Null
}

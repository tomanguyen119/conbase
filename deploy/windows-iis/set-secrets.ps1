<#
.SYNOPSIS
  CONBASE – sets secrets in the IIS application pool's environment variables without ever printing them.

.DESCRIPTION
  -Generate                  Creates Jwt__SigningKey (48 random bytes), Security__SecretKey (exactly 32 bytes, base64) and
                             Benchmark__PoolKey (48 bytes) when they are NOT already set. Never replaces an existing key:
                             changing a key signs everyone out / makes stored secrets unreadable – rotate with the
                             procedure in docs/12-security.md §7.3 instead.
  -ExportTo <file>           With -Generate: also writes the new keys to <file> (Administrators-only ACL) so you can put
                             them in your secret vault – the keys must be backed up SEPARATELY from database backups.
                             Move the content to the vault, then delete the file.
  -Name <VAR>                Prompts (hidden input) for one value, e.g. Database__ConnectionString, Smtp__Password,
                             Seed__AdminPassword. Refuses to overwrite unless -Replace.
  -Remove <VAR>              Removes a variable (e.g. Seed__AdminPassword after the first start).
  -List                      Lists the variable NAMES on the pool (values are never shown).
  -SaveMigrationConnection   Prompts for the MIGRATION connection string (conbase_migrator) and stores it encrypted with
                             Windows DPAPI for the CURRENT user on THIS machine (-Path, default
                             %ProgramData%\Conbase\migration.secret). It is NOT put in the application pool: the running
                             app must never hold the db_owner login. deploy.ps1 reads it.

.EXAMPLE
  .\set-secrets.ps1 -Generate -ExportTo C:\Users\me\Desktop\conbase-keys.txt
  .\set-secrets.ps1 -Name Database__ConnectionString
  .\set-secrets.ps1 -SaveMigrationConnection
  .\set-secrets.ps1 -List
#>
[CmdletBinding(DefaultParameterSetName = 'List')]
param(
    [Parameter(ParameterSetName = 'Generate', Mandatory)] [switch] $Generate,
    [Parameter(ParameterSetName = 'Generate')] [string] $ExportTo,
    [Parameter(ParameterSetName = 'Set', Mandatory)] [string] $Name,
    [Parameter(ParameterSetName = 'Set')] [switch] $Replace,
    [Parameter(ParameterSetName = 'Remove', Mandatory)] [string] $Remove,
    [Parameter(ParameterSetName = 'List')] [switch] $List,
    [Parameter(ParameterSetName = 'Migration', Mandatory)] [switch] $SaveMigrationConnection,
    [Parameter(ParameterSetName = 'Migration')] [string] $Path = (Join-Path $env:ProgramData 'Conbase\migration.secret'),
    [string] $SettingsFile
)
$ErrorActionPreference = 'Stop'   # stop at the first error (the module's own preference does not reach the script)
# $PSScriptRoot is empty in param defaults (and sometimes at all) under `powershell -File` on Windows PowerShell 5.1
$here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Definition }
if (-not $SettingsFile) { $SettingsFile = Join-Path $here 'conbase.settings.psd1' }
Import-Module (Join-Path $here 'Conbase.Iis.psm1') -Force
Assert-ConbaseHost
$s = Read-ConbaseSettings $SettingsFile
$pool = $s.Site.AppPoolName

switch ($PSCmdlet.ParameterSetName) {
    'Generate' {
        $current = Get-PoolEnvironment $pool
        $wanted = [ordered]@{ 'Jwt__SigningKey' = 48; 'Security__SecretKey' = 32; 'Benchmark__PoolKey' = 48 }
        $new = @{}
        foreach ($k in $wanted.Keys) {
            if ($current.ContainsKey($k) -and $current[$k]) { Write-Ok "$k đã có – giữ nguyên (xoay khóa: docs/12-security.md §7.3)"; continue }
            $new[$k] = New-RandomKey $wanted[$k]
        }
        if ($new.Count -eq 0) { Write-Ok 'Không có khóa mới.'; break }
        if ($ExportTo) {
            if (Test-Path $ExportTo) { throw "$ExportTo đã tồn tại – chọn tệp khác (không ghi đè)." }
            $lines = @("# CONBASE keys generated $(Get-Date -Format s) on $env:COMPUTERNAME – move to the secret vault, then DELETE this file.")
            $lines += $new.Keys | Sort-Object | ForEach-Object { "$_=$($new[$_])" }
            New-Item -ItemType File -Path $ExportTo | Out-Null
            Set-RestrictedAcl $ExportTo
            Set-Content -Path $ExportTo -Value $lines -Encoding UTF8
            Write-Warn2 "Đã ghi bản sao khóa vào $ExportTo (chỉ Administrators/SYSTEM đọc được). Chuyển vào kho bí mật rồi XÓA tệp."
        } else {
            Write-Warn2 'Không có -ExportTo: khóa chỉ nằm trong cấu hình IIS. Hãy sao lưu chúng vào kho bí mật (đọc bằng IIS Manager › Configuration Editor) – mất Security__SecretKey là mất toàn bộ bí mật TOTP/kết nối đã mã hóa.'
        }
        Set-PoolEnvironment $pool $new
        $new.Keys | Sort-Object | ForEach-Object { Write-Ok "Đã đặt $_" }
        $new.Clear()
    }
    'Set' {
        $current = Get-PoolEnvironment $pool
        if ($current.ContainsKey($Name) -and -not $Replace) { throw "$Name đã có. Thêm -Replace nếu chắc chắn muốn thay (ví dụ đổi mật khẩu SQL)." }
        if ($Name -in 'Jwt__SigningKey', 'Security__SecretKey' -and $current.ContainsKey($Name)) {
            throw "Không thay $Name trực tiếp: làm theo quy trình xoay khóa docs/12-security.md §7.3 (khóa cũ vào Previous*, chạy --rotate-secrets)."
        }
        if ($Name -eq 'Database__MigrationConnectionString') { throw 'Chuỗi kết nối migration không đặt vào application pool – dùng -SaveMigrationConnection.' }
        if (-not (Test-ConbaseSecretName $Name)) { Write-Warn2 "$Name không phải bí mật – nên đặt trong conbase.settings.psd1 (Environment) để dễ xem lại." }
        $a = Read-Host -AsSecureString "Giá trị cho $Name (ẩn)"
        $b = Read-Host -AsSecureString 'Nhập lại để xác nhận'
        $pa = ConvertFrom-SecureStringPlain $a; $pb = ConvertFrom-SecureStringPlain $b
        try {
            if ([string]::IsNullOrEmpty($pa)) { throw 'Giá trị rỗng.' }
            if ($pa -cne $pb) { throw 'Hai lần nhập không khớp.' }
            if ($Name -eq 'Database__ConnectionString' -and $pa -match '(?i)(user id|uid)\s*=\s*sa\s*(;|$)') { throw 'Không dùng tài khoản sa cho ứng dụng – dùng login runtime (conbase_app).' }
            Set-PoolEnvironment $pool @{ $Name = $pa }
        } finally { $pa = $null; $pb = $null }
        Write-Ok "Đã đặt $Name (không hiển thị giá trị). Ứng dụng nhận giá trị mới sau khi recycle pool hoặc lần triển khai sau."
    }
    'Remove' {
        $n = Remove-PoolEnvironment $pool @($Remove)
        if ($n -gt 0) { Write-Ok "Đã xóa $Remove" } else { Write-Warn2 "$Remove không có trên pool $pool" }
    }
    'Migration' {
        $dir = Split-Path $Path -Parent
        if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir | Out-Null; Set-RestrictedAcl $dir }
        $sec = Read-Host -AsSecureString 'Chuỗi kết nối MIGRATION (conbase_migrator, ẩn)'
        $plain = ConvertFrom-SecureStringPlain $sec
        try {
            if ([string]::IsNullOrWhiteSpace($plain)) { throw 'Giá trị rỗng.' }
            [void](New-Object System.Data.SqlClient.SqlConnectionStringBuilder $plain)   # validates the syntax deploy.ps1 will use
        } finally { $plain = $null }
        $sec | ConvertFrom-SecureString | Set-Content -Path $Path -Encoding ASCII   # DPAPI, current user + machine
        Set-RestrictedAcl $Path
        Write-Ok "Đã lưu (mã hóa DPAPI cho $env:USERDOMAIN\$env:USERNAME trên $env:COMPUTERNAME): $Path"
    }
    default {
        $current = Get-PoolEnvironment $pool
        Write-Step "Biến môi trường của pool $pool (chỉ tên)"
        foreach ($k in ($current.Keys | Sort-Object)) {
            $mark = if (Test-ConbaseSecretName $k) { '(bí mật, đã đặt)' } else { '' }
            Write-Host ("    {0} {1}" -f $k, $mark)
        }
        foreach ($k in 'Database__ConnectionString', 'Jwt__SigningKey', 'Security__SecretKey') {
            if (-not $current.ContainsKey($k)) { Write-Warn2 "Thiếu $k" }
        }
        if ($current['Seed__Enabled'] -eq 'true') { Write-Warn2 'Seed__Enabled=true: tắt sau lần khởi tạo đầu tiên và xóa Seed__AdminPassword.' }
    }
}

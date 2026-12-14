# CONBASE – shared helpers for the Windows Server / IIS deployment scripts.
# Windows PowerShell 5.1 (powershell.exe) as Administrator. Uses Microsoft.Web.Administration (IIS 10) directly.
# Never writes a secret value to the console, a transcript or a log: only setting NAMES are printed.
Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'

# Settings whose values are secret: set them with set-secrets.ps1, never in conbase.settings.psd1.
$script:SecretNames = @(
    'Database__ConnectionString', 'Database__MigrationConnectionString',
    'Jwt__SigningKey', 'Security__SecretKey', 'Benchmark__PoolKey',
    'Smtp__Password', 'Seed__AdminPassword'
)
function Get-ConbaseSecretNames { $script:SecretNames }
function Test-ConbaseSecretName([string] $Name) {
    if ($script:SecretNames -contains $Name) { return $true }
    # anything that looks like a credential is treated as secret too
    return ($Name -match '(?i)(password|secret|apikey|api_key|signingkey|connectionstring|poolkey|token$)')
}

function Assert-ConbaseHost {
    if ($PSVersionTable.PSEdition -ne 'Desktop') {
        throw 'Chạy bằng Windows PowerShell 5.1 (powershell.exe), không phải PowerShell 7: các script cần WebAdministration và System.Data.SqlClient của .NET Framework.'
    }
    $id = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
    if (-not $id.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'Cần chạy PowerShell bằng quyền Administrator.'
    }
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
}

function Get-ServerManager {
    $dll = Join-Path $env:windir 'System32\inetsrv\Microsoft.Web.Administration.dll'
    if (-not (Test-Path $dll)) { throw 'Chưa cài IIS (thiếu Microsoft.Web.Administration.dll). Chạy install-iis.ps1 trước.' }
    Add-Type -Path $dll
    New-Object Microsoft.Web.Administration.ServerManager
}

function Read-ConbaseSettings([string] $Path) {
    if (-not (Test-Path $Path)) { throw "Không thấy tệp cấu hình $Path (sao chép conbase.settings.example.psd1 thành conbase.settings.psd1 và sửa)." }
    $s = Import-PowerShellDataFile -Path $Path
    foreach ($k in 'SiteName', 'AppPoolName', 'HostName', 'RootPath') {
        if (-not $s.Site.ContainsKey($k) -or [string]::IsNullOrWhiteSpace([string]$s.Site[$k])) { throw "Thiếu Site.$k trong $Path" }
    }
    foreach ($name in $s.Environment.Keys) {
        if (Test-ConbaseSecretName $name) { throw "$name là bí mật: không đặt trong $Path – dùng set-secrets.ps1." }
    }
    $s
}

function Get-PoolEnvCollection($sm, [string] $Pool) {
    $p = $sm.ApplicationPools[$Pool]
    if ($null -eq $p) { throw "Không có application pool '$Pool'. Chạy install-iis.ps1 trước." }
    # comma: return the collection itself – PowerShell would otherwise unroll it (an empty collection becomes $null)
    ,$p.GetCollection('environmentVariables')
}

# Returns the pool's environment variables as a hashtable (values stay in memory only).
function Get-PoolEnvironment([string] $Pool) {
    $sm = Get-ServerManager
    $h = @{}
    foreach ($e in (Get-PoolEnvCollection $sm $Pool)) { $h[[string]$e['name']] = [string]$e['value'] }
    $h
}

function Set-PoolEnvironment([string] $Pool, [hashtable] $Values) {
    $sm = Get-ServerManager
    $coll = Get-PoolEnvCollection $sm $Pool
    foreach ($name in $Values.Keys) {
        $existing = @($coll | Where-Object { [string]$_['name'] -eq $name })
        foreach ($x in $existing) { $coll.Remove($x) }
        # IIS rejects an empty value ("String must not be empty"): an empty setting simply means "not set"
        if ([string]::IsNullOrEmpty([string]$Values[$name])) { continue }
        $el = $coll.CreateElement('add')
        $el['name'] = $name
        $el['value'] = [string]$Values[$name]
        [void]$coll.Add($el)
    }
    $sm.CommitChanges()
}

function Remove-PoolEnvironment([string] $Pool, [string[]] $Names) {
    $sm = Get-ServerManager
    $coll = Get-PoolEnvCollection $sm $Pool
    $removed = 0
    foreach ($name in $Names) {
        foreach ($x in @($coll | Where-Object { [string]$_['name'] -eq $name })) { $coll.Remove($x); $removed++ }
    }
    $sm.CommitChanges()
    $removed
}

function ConvertFrom-SecureStringPlain([Security.SecureString] $Secure) {
    $ptr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($Secure)
    try { [Runtime.InteropServices.Marshal]::PtrToStringBSTR($ptr) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($ptr) }
}

function New-RandomKey([int] $Bytes) {
    $b = New-Object byte[] $Bytes
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($b) } finally { $rng.Dispose() }
    [Convert]::ToBase64String($b)
}

# Restricts a file or folder to Administrators + SYSTEM (+ optional extra principal with the given right).
function Set-RestrictedAcl([string] $Path, [string] $ExtraPrincipal, [string] $ExtraRight = 'M') {
    $inherit = if ((Get-Item $Path).PSIsContainer) { '(OI)(CI)' } else { '' }
    & icacls $Path /inheritance:r /grant:r "*S-1-5-32-544:${inherit}F" "*S-1-5-18:${inherit}F" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "icacls thất bại trên $Path" }
    if ($ExtraPrincipal) { Grant-Acl $Path $ExtraPrincipal $ExtraRight }
}
function Grant-Acl([string] $Path, [string] $Principal, [string] $Right) {
    $inherit = if ((Get-Item $Path).PSIsContainer) { '(OI)(CI)' } else { '' }
    & icacls $Path /grant "${Principal}:$inherit$Right" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "icacls không cấp được quyền $Right cho $Principal trên $Path" }
}

function Write-Step([string] $Text) { Write-Host ''; Write-Host "==> $Text" -ForegroundColor Cyan }
function Write-Ok([string] $Text) { Write-Host "    OK  $Text" -ForegroundColor Green }
function Write-Warn2([string] $Text) { Write-Host "    !!  $Text" -ForegroundColor Yellow }

Export-ModuleMember -Function *

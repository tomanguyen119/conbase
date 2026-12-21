<#
.SYNOPSIS
  CONBASE – builds a release package for Windows/IIS: artifacts\conbase-<version>.zip (+ .sha256).

.DESCRIPTION
  Runs on the build machine (Windows PowerShell 5.1 or PowerShell 7, on Windows or Linux) from a clean checkout.
  Needs: .NET 8 SDK, Node.js 24 LTS (or 22.12+) and npm. Does not need IIS or SQL Server.

    web : npm ci → typecheck → lint → unit tests → vite build        (-SkipWebChecks skips typecheck/lint/tests)
    api : dotnet publish src/Conbase.Api -c Release -r win-x64 --self-contained false
    pack: SPA → app\wwwroot, deploy kit web.config → app\web.config, removes appsettings.Development.json and *.map,
          writes release.json + SHA256SUMS, adds database\{backup,rollback,security} and the deploy scripts, zips it.

  Backend tests need SQL Server: run them in CI / staging (-RunBackendTests runs `dotnet test` here).

  -NodeZip <node-vX-win-x64.zip> adds dataloader\ (sim\ scripts + that portable Node.js + node.sha256) for
  deploy\nap-du-lieu-10-du-an.ps1. SHASUMS256.txt from the same nodejs.org/dist/<version>/ folder must sit next to the zip:
  the zip's SHA-256 is checked against it here and again on the server before extracting.

.EXAMPLE
  pwsh ./deploy/windows-iis/build-release.ps1
  powershell -ExecutionPolicy Bypass -File .\deploy\windows-iis\build-release.ps1 -RunBackendTests
#>
[CmdletBinding()]
param(
    [string] $Output,
    [string] $Runtime = 'win-x64',
    [switch] $SkipWebChecks,
    [switch] $RunBackendTests,
    [switch] $AllowDirty,
    [string] $NodeZip
)
$ErrorActionPreference = 'Stop'
# $PSScriptRoot is empty in param defaults (and sometimes at all) under `powershell -File` on Windows PowerShell 5.1
$here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Definition }
Set-StrictMode -Version 3.0
$repo = (Resolve-Path (Join-Path $here '..\..')).Path
if (-not $Output) { $Output = Join-Path $repo 'artifacts' }

function Invoke-Native([string] $File, [string[]] $Arguments, [string] $Dir) {
    Write-Host "  > $File $($Arguments -join ' ')" -ForegroundColor DarkGray
    Push-Location $Dir
    try {
        & $File @Arguments
        if ($LASTEXITCODE -ne 0) { throw "$File $($Arguments -join ' ') thất bại (mã $LASTEXITCODE)" }
    } finally { Pop-Location }
}
function Step([string] $t) { Write-Host ''; Write-Host "==> $t" -ForegroundColor Cyan }

# ---------------------------------------------------------------- version
Step 'Phiên bản'
$commit = 'nogit'; $dirty = $false
if (Get-Command git -ErrorAction SilentlyContinue) {
    Push-Location $repo
    try {
        $c = & git rev-parse --short=7 HEAD 2>$null
        if ($LASTEXITCODE -eq 0 -and $c) { $commit = "$c".Trim() }
        $st = & git status --porcelain --untracked-files=no 2>$null
        $dirty = [bool]("$st".Trim())
    } finally { Pop-Location }
}
if ($dirty -and -not $AllowDirty) { throw 'Có thay đổi chưa commit. Commit trước (bản phát hành phải truy được về một commit) hoặc thêm -AllowDirty cho bản thử.' }
$built = (Get-Date).ToUniversalTime()
$version = '{0}-{1}{2}' -f $built.ToString('yyyyMMdd-HHmm'), $commit, $(if ($dirty) { '-dirty' } else { '' })
Write-Host "  $version"

$stage = Join-Path $Output "conbase-$version"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
$app = Join-Path $stage 'app'
New-Item -ItemType Directory -Path $app -Force | Out-Null

# ---------------------------------------------------------------- web
Step 'Frontend (web/)'
$web = Join-Path $repo 'web'
$npm = if ([Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT) { 'npm.cmd' } else { 'npm' }
# vitest 5 / vite need Node ^22.12 || ^24 || >=26 (Node 20 fails in the test reporter: Map.groupBy)
$nodeV = "$(& node -v 2>$null)".Trim().TrimStart('v')
if (-not $nodeV) { throw 'Không thấy Node.js – cài Node.js 24 LTS (x64).' }
$nv = [version]($nodeV -replace '[^0-9.].*$', '')
if (-not (($nv.Major -eq 22 -and $nv.Minor -ge 12) -or $nv.Major -eq 24 -or $nv.Major -ge 26)) {
    throw "Node.js v$nodeV không được hỗ trợ – cần 22.12+, 24 LTS hoặc 26+. Cài Node.js 24 LTS (x64)."
}
Invoke-Native $npm @('ci', '--no-audit', '--no-fund') $web
if (-not $SkipWebChecks) {
    Invoke-Native $npm @('run', 'typecheck') $web
    Invoke-Native $npm @('run', 'lint') $web
    Invoke-Native $npm @('test') $web
}
Invoke-Native $npm @('run', 'build') $web

# ---------------------------------------------------------------- api
Step 'Backend (src/Conbase.Api)'
if ($RunBackendTests) { Invoke-Native 'dotnet' @('test', (Join-Path $repo 'Conbase.sln'), '-c', 'Release') $repo }
Invoke-Native 'dotnet' @('publish', (Join-Path $repo 'src/Conbase.Api/Conbase.Api.csproj'), '-c', 'Release', '-r', $Runtime,
    '--self-contained', 'false', '-o', $app, '-p:UseAppHost=false', '-nologo') $repo

# ---------------------------------------------------------------- pack
Step 'Đóng gói'
Copy-Item -Path (Join-Path $web 'dist') -Destination (Join-Path $app 'wwwroot') -Recurse
Copy-Item -Path (Join-Path $here 'web.config') -Destination (Join-Path $app 'web.config') -Force
# development settings and source maps never ship
Get-ChildItem $app -Recurse -File -Include 'appsettings.Development.json', '*.map' | Remove-Item -Force
foreach ($d in 'storage', 'logs') { $p = Join-Path $app $d; if (Test-Path $p) { Remove-Item $p -Recurse -Force } }
$appsettings = Get-Content (Join-Path $app 'appsettings.json') -Raw
if ($appsettings -match '(?i)"(SigningKey|SecretKey|PoolKey|Password|ConnectionString)"\s*:\s*"[^"]+"') {
    throw 'appsettings.json trong gói chứa giá trị bí mật – bí mật chỉ đặt trong biến môi trường của pool.'
}
if (-not (Test-Path (Join-Path $app 'wwwroot/index.html'))) { throw 'Thiếu wwwroot/index.html' }

# integrity manifest of every file under app/
$sums = New-Object System.Collections.Generic.List[string]
$appFull = (Resolve-Path $app).Path
Get-ChildItem $app -Recurse -File | Sort-Object FullName | ForEach-Object {
    $rel = $_.FullName.Substring($appFull.Length).TrimStart('\', '/') -replace '\\', '/'
    $sums.Add(('{0}  {1}' -f (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash, $rel))
}
[IO.File]::WriteAllLines((Join-Path $stage 'SHA256SUMS'), $sums)

$dotnetVersion = "$(& dotnet --version)".Trim()
[ordered]@{
    version   = $version
    commit    = $commit
    builtUtc  = $built.ToString('yyyy-MM-ddTHH:mm:ssZ')
    runtime   = $Runtime
    sdk       = $dotnetVersion
    files     = $sums.Count
} | ConvertTo-Json | Set-Content -Path (Join-Path $stage 'release.json') -Encoding UTF8

# operator material (not served: lives outside app/)
foreach ($d in 'backup', 'rollback', 'security') {
    Copy-Item -Path (Join-Path $repo "database/$d") -Destination (Join-Path $stage "database/$d") -Recurse
}
$kit = Join-Path $stage 'deploy'
New-Item -ItemType Directory -Path $kit | Out-Null
Get-ChildItem $here -File | Where-Object { $_.Name -ne 'conbase.settings.psd1' } | Copy-Item -Destination $kit
# one-command installer at the package root (same file as deploy\cai-dat.ps1): powershell -ExecutionPolicy Bypass -File .\cai-dat.ps1 -SqlInstance "."
Copy-Item (Join-Path $here 'cai-dat.ps1') (Join-Path $stage 'cai-dat.ps1')

# data loader (10 sample projects through the real API) – optional
if ($NodeZip) {
    Step 'Bộ nạp dữ liệu (dataloader/)'
    $nz = (Resolve-Path $NodeZip).Path
    $nzName = Split-Path $nz -Leaf
    if ($nzName -notmatch '^node-v\d+\.\d+\.\d+-win-x64\.zip$') { throw "NodeZip phải là node-vX.Y.Z-win-x64.zip (nhận $nzName)." }
    $shasums = Join-Path (Split-Path $nz -Parent) 'SHASUMS256.txt'
    if (-not (Test-Path $shasums)) { throw "Thiếu SHASUMS256.txt cạnh $nzName (tải cùng thư mục trên nodejs.org/dist)." }
    $line = @(Get-Content $shasums | Where-Object { $_ -match "^[0-9a-f]{64}\s+$([regex]::Escape($nzName))$" })
    if ($line.Count -ne 1) { throw "SHASUMS256.txt không có dòng cho $nzName." }
    $want = ($line[0] -split '\s+')[0].ToUpperInvariant()
    $got = (Get-FileHash $nz -Algorithm SHA256).Hash
    if ($got -ne $want) { throw "SHA-256 của $nzName không khớp SHASUMS256.txt." }
    $dl = Join-Path $stage 'dataloader'
    $dlSim = Join-Path $dl 'sim'
    New-Item -ItemType Directory -Path (Join-Path $dlSim 'phases'), (Join-Path $dlSim 'fixtures') -Force | Out-Null
    $simSrc = Join-Path $repo 'sim'
    foreach ($f in 'lib.cjs', 'seed.cjs', 'run.cjs', 'BRIEF.md') { Copy-Item (Join-Path $simSrc $f) $dlSim }
    Get-ChildItem (Join-Path $simSrc 'phases') -File -Filter '*.cjs' | Copy-Item -Destination (Join-Path $dlSim 'phases')
    Copy-Item (Join-Path $simSrc 'fixtures/make-ifc.cjs') (Join-Path $dlSim 'fixtures')   # state*.json, out*/ and generated IFC never ship
    Copy-Item $nz $dl
    Set-Content -Path (Join-Path $dl 'node.sha256') -Value "$want  $nzName" -Encoding ASCII
}

$zip = Join-Path $Output "conbase-$version.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
$zipHash = (Get-FileHash $zip -Algorithm SHA256).Hash
Set-Content -Path "$zip.sha256" -Value "$zipHash  conbase-$version.zip" -Encoding ASCII
Remove-Item $stage -Recurse -Force

Step 'Xong'
Write-Host "  $zip"
Write-Host "  SHA-256 $zipHash  ($($sums.Count) tệp ứng dụng)"
Write-Host '  Chép zip + .sha256 lên máy chủ, rồi: .\deploy.ps1 -Package <zip> -BackupDir <thư mục sao lưu SQL>'

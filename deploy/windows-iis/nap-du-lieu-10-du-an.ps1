<#
.SYNOPSIS
  CONBASE – nạp dữ liệu vận hành đầy đủ cho tối đa 10 dự án (20 – 2.000 tỷ) vào một site đã cài, qua API thật của site.

.DESCRIPTION
  Dữ liệu được tạo bằng đúng các thao tác người dùng: mỗi chứng từ do nhân viên có vai trò tương ứng lập, trình và duyệt theo quy trình duyệt
  (không ghi thẳng vào CSDL, không dùng API riêng). Gồm: công ty, 8 phòng ban, 20 nhân viên + vai trò, đối tác, 25 quy trình duyệt, rồi cho
  từng dự án: cơ hội – đấu thầu – dự toán – hợp đồng – dự toán thi công – thầu phụ – vật tư/mua hàng/kho – thi công/nghiệm thu – tài chính/kế toán
  – BIM/carbon/báo cáo. Tên công ty, đối tác, khối lượng, đơn giá là DỮ LIỆU MÔ PHỎNG (ghi "(mô phỏng)"), không phải định mức/đơn giá thật.

  Chạy trên máy chủ (hoặc máy bất kỳ vào được site), bằng tài khoản Administrator. Không cần cài Node.js: script dùng Node.js portable kèm
  trong gói (kiểm tra SHA-256 trước khi giải nén).

  Bảo mật:
    - Mật khẩu admin được hỏi ở chế độ ẩn, chỉ truyền cho tiến trình nạp qua biến môi trường, xóa ngay khi xong; không ghi ra đĩa/log.
    - Mật khẩu của 20 nhân viên mô phỏng được sinh ngẫu nhiên và lưu trong <WorkDir>\state.json; thư mục <WorkDir> chỉ Administrators và
      SYSTEM đọc được. Đổi mật khẩu/khóa các tài khoản này nếu site dùng thật.
    - E-mail của người dùng/đối tác mô phỏng có đuôi .invalid (miền dành riêng): thư hệ thống gửi tới họ không tới hộp thư có thật.

  Thời gian: khoảng 20 – 40 phút với 5 dự án, 30 – 60 phút với 10 dự án (các dự án chạy song song, phụ thuộc máy chủ SQL).
  Sao lưu CSDL ngay trước khi nạp. Nếu một dự án dừng giữa chừng: xem log, xử lý nguyên nhân rồi chạy lại riêng dự án đó bằng
  -Resume -Projects P0x (các bước của dự án không cam kết chạy lại được từng bước); muốn sạch hoàn toàn thì khôi phục bản sao lưu,
  xóa <WorkDir> và chạy lại từ đầu.

.EXAMPLE
  .\nap-du-lieu-10-du-an.ps1 -BaseUrl https://demo.conbase.vn -SoDuAn 5
  .\nap-du-lieu-10-du-an.ps1 -BaseUrl https://demo.conbase.vn
  .\nap-du-lieu-10-du-an.ps1 -BaseUrl https://demo.conbase.vn -Resume -Projects P07
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $BaseUrl,
    [string] $Tenant = 'DEMO',
    [string] $AdminUser = 'admin',
    [string] $WorkDir = (Join-Path $env:ProgramData 'Conbase\nap-du-lieu'),
    [string] $Projects = 'all',
    [ValidateRange(1, 10)] [int] $SoDuAn = 0,
    [switch] $Resume
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3.0
$here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Definition }
function Step([string] $t) { Write-Host ''; Write-Host "==> $t" -ForegroundColor Cyan }

# ---------------------------------------------------------------- kiểm tra
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Chạy PowerShell bằng "Run as Administrator".' }
$BaseUrl = $BaseUrl.TrimEnd('/')
if ($BaseUrl -notmatch '^https?://[^/]+$') { throw "BaseUrl phải có dạng https://demo.conbase.vn (nhận '$BaseUrl')." }
if ($SoDuAn -gt 0) {
    if ($Projects -ne 'all') { throw 'Chỉ dùng một trong hai: -SoDuAn hoặc -Projects.' }
    $Projects = (1..$SoDuAn | ForEach-Object { 'P{0:D2}' -f $_ }) -join ','
}
if ($Projects -ne 'all' -and $Projects -notmatch '^P\d\d(,P\d\d)*$') { throw "Projects phải là all hoặc danh sách như P01,P02." }

# gói: <gói>\deploy\nap-du-lieu-10-du-an.ps1 và <gói>\dataloader\{sim\, node-*.zip, node.sha256}
$loader = (Resolve-Path (Join-Path $here '..\dataloader')).Path
$simDir = Join-Path $loader 'sim'
foreach ($f in 'lib.cjs', 'seed.cjs', 'run.cjs', 'phases', 'fixtures\make-ifc.cjs') {
    if (-not (Test-Path (Join-Path $simDir $f))) { throw "Gói thiếu dataloader\sim\$f." }
}

Step "Kiểm tra site $BaseUrl"
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
try { $h = Invoke-RestMethod -Uri "$BaseUrl/health" -UseBasicParsing -TimeoutSec 30 }
catch { throw "Không gọi được $BaseUrl/health: $($_.Exception.Message). Site phải chạy (Bước 9 của hướng dẫn) trước khi nạp dữ liệu." }
Write-Host "  site trả lời: $($h | ConvertTo-Json -Compress)"

# ---------------------------------------------------------------- thư mục làm việc (chỉ Administrators + SYSTEM)
Step "Thư mục làm việc $WorkDir"
$state = Join-Path $WorkDir 'state.json'
if ((Test-Path $state) -and -not $Resume) {
    throw "Đã có $state từ lần nạp trước. Chạy lại một dự án: thêm -Resume -Projects P0x. Nạp vào CSDL mới: xóa thư mục $WorkDir trước."
}
New-Item -ItemType Directory -Path $WorkDir -Force | Out-Null
$acl = New-Object Security.AccessControl.DirectorySecurity
$acl.SetAccessRuleProtection($true, $false)   # bỏ quyền kế thừa (Users không đọc được state.json)
foreach ($sid in 'S-1-5-32-544', 'S-1-5-18') {  # BUILTIN\Administrators, NT AUTHORITY\SYSTEM
    $id = (New-Object Security.Principal.SecurityIdentifier $sid)
    $acl.AddAccessRule((New-Object Security.AccessControl.FileSystemAccessRule($id, 'FullControl', 'ContainerInherit,ObjectInherit', 'None', 'Allow')))
}
$acl.SetOwner((New-Object Security.Principal.SecurityIdentifier 'S-1-5-32-544'))
Set-Acl -Path $WorkDir -AclObject $acl
Write-Host '  quyền: chỉ Administrators và SYSTEM'

# ---------------------------------------------------------------- Node.js portable
Step 'Node.js portable'
$pin = Get-Content (Join-Path $loader 'node.sha256') -Raw
if ($pin -notmatch '^\s*([0-9a-fA-F]{64})\s+(node-v[0-9.]+-win-x64\.zip)\s*$') { throw 'dataloader\node.sha256 không đúng định dạng.' }
$expected = $Matches[1].ToUpperInvariant(); $zipName = $Matches[2]
$nodeZip = Join-Path $loader $zipName
if (-not (Test-Path $nodeZip)) { throw "Gói thiếu dataloader\$zipName." }
$nodeHome = Join-Path $WorkDir ($zipName -replace '\.zip$', '')
$node = Join-Path $nodeHome 'node.exe'
if (-not (Test-Path $node)) {
    $actual = (Get-FileHash $nodeZip -Algorithm SHA256).Hash
    if ($actual -ne $expected) { throw "SHA-256 của $zipName không khớp (gói hỏng hoặc bị sửa): $actual" }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory($nodeZip, $WorkDir)
}
Write-Host "  $(& $node -v) – $node"

# ---------------------------------------------------------------- mật khẩu admin (ẩn)
Step "Tài khoản quản trị '$AdminUser' của doanh nghiệp $Tenant"
$sec = Read-Host -AsSecureString "Mật khẩu của $AdminUser (không hiện trên màn hình)"
$bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($sec)
$out = Join-Path $WorkDir 'out'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$envNames = 'SIM_BASE', 'SIM_TENANT', 'SIM_STATE', 'SIM_OUT', 'SIM_IFC_DIR', 'SIM_MAIL_TLD', 'ADMIN_USER', 'ADMIN_PASS'
function Invoke-Node([string] $Script, [string[]] $NodeArgs, [string] $Log) {
    # node ghi tiến độ ra stdout (UTF-8); stderr của tiến trình ngoài không được biến thành lỗi PowerShell
    $old = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    [Console]::OutputEncoding = [Text.Encoding]::UTF8
    try {
        Push-Location $simDir
        & $node $Script @NodeArgs 2>&1 | ForEach-Object { "$_" } | Tee-Object -FilePath $Log | Out-Host   # Out-Host: hàm chỉ trả mã thoát
        return $LASTEXITCODE
    } finally { Pop-Location; $ErrorActionPreference = $old }
}
try {
    $env:SIM_BASE = $BaseUrl; $env:SIM_TENANT = $Tenant; $env:SIM_STATE = $state; $env:SIM_OUT = $out
    $env:SIM_IFC_DIR = Join-Path $WorkDir 'ifc'; $env:SIM_MAIL_TLD = 'invalid'; $env:ADMIN_USER = $AdminUser
    $env:ADMIN_PASS = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr)

    # thử đăng nhập trước khi tạo gì
    $body = @{ tenantCode = $Tenant; userName = $AdminUser; password = $env:ADMIN_PASS } | ConvertTo-Json
    try { $null = Invoke-RestMethod -Method Post -Uri "$BaseUrl/api/auth/login" -Body ([Text.Encoding]::UTF8.GetBytes($body)) -ContentType 'application/json; charset=utf-8' -UseBasicParsing }
    catch { throw "Đăng nhập $AdminUser@$Tenant không được: $($_.Exception.Message)" }
    $body = $null

    Step 'Bước 1/2: công ty, phòng ban, 20 nhân viên, đối tác, quy trình duyệt'
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $rc = Invoke-Node 'seed.cjs' @() (Join-Path $out "seed-$stamp.log")
    if ($rc -ne 0) { throw "Bước 1 dừng (mã $rc). Xem $out\seed-$stamp.log; sửa nguyên nhân rồi chạy lại với -Resume (bước 1 chạy lại được)." }

    Step "Bước 2/2: toàn bộ nghiệp vụ cho dự án $Projects (các dự án chạy song song)"
    $rc = Invoke-Node 'run.cjs' @('all', $Projects) (Join-Path $out "run-$stamp.log")
} finally {
    [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr)
    foreach ($n in $envNames) { Remove-Item "env:$n" -ErrorAction SilentlyContinue }
}

Step 'Kết quả'
$fails = @(Select-String -Path (Join-Path $out "run-$stamp.log") -Pattern '^✘')
Write-Host "  Bước báo lỗi: $($fails.Count) (đa số là bước kiểm tra phân quyền cố ý: người không có quyền bị từ chối – xem log)"
Write-Host "  Log: $out\run-$stamp.log"
if ($rc -ne 0) { throw "Có dự án dừng giữa chừng (bảng stoppedAt ở cuối log). Xử lý nguyên nhân rồi chạy lại dự án đó: -Resume -Projects P0x." }
Write-Host '  Mọi dự án chạy hết các pha (cột stoppedAt trống).' -ForegroundColor Green
Write-Host "  Mật khẩu 20 nhân viên mô phỏng nằm trong $state (chỉ Administrators đọc được)."

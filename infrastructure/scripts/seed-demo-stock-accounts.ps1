<#
Seed dữ liệu demo lên PostgreSQL trong Docker (máy này hoặc server qua SSH) từ infrastructure/seed/demo-stock-and-patient-accounts.sql:
  - nhập kho: 2 lô cho mỗi dụng cụ/vật liệu đang dùng chưa có lần nhập nào (+ 3 nhà cung cấp NCC-01..03 nếu chưa có);
  - tài khoản khách: tối đa -Accounts tài khoản cho bệnh nhân đã có hồ sơ, chưa có tài khoản; tên đăng nhập = số điện thoại,
    vai trò Patient, liên kết hồ sơ đã xác minh (VERIFIED).
Chỉ thêm, không sửa/xóa. Mặc định CHẠY THỬ (in số lượng rồi ROLLBACK); thêm -Apply để ghi thật.
Mật khẩu tài khoản khách: -Password, nếu bỏ trống lấy DEV_SEED_PASSWORD trong .env. Script chỉ gửi hash (PBKDF2, định dạng
ASP.NET Identity V3), không in mật khẩu. Quy tắc: docs/specs/DEMO-STOCK-AND-PATIENT-ACCOUNTS.vi.md.

Ví dụ:
  & .\infrastructure\scripts\seed-demo-stock-accounts.ps1 -Accounts 10
  & .\infrastructure\scripts\seed-demo-stock-accounts.ps1 -SshHost root@192.168.10.251 -Accounts 10
  & .\infrastructure\scripts\seed-demo-stock-accounts.ps1 -SshHost root@192.168.10.251 -Accounts 10 -Apply
#>
param(
    [int] $Accounts = 10,
    [switch] $NoStock,
    # Đặt mật khẩu của MỌI tài khoản hiện có (nhân viên + khách) thành -Password / DEV_SEED_PASSWORD. Chỉ dùng cho server thử nghiệm.
    [switch] $ResetAllPasswords,
    [switch] $Apply,
    [string] $Password,
    [string] $SshHost,
    [string] $Container = 'dcms-postgres-1',
    [string] $Database
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$sqlPath = Join-Path $root 'infrastructure\seed\demo-stock-and-patient-accounts.sql'
if ($Accounts -lt 0 -or $Accounts -gt 200) { throw 'Accounts phải từ 0 đến 200.' }
if ($Container -notmatch '^[A-Za-z0-9_.-]+$') { throw 'Tên container không hợp lệ.' }
if ($Database -and $Database -notmatch '^[A-Za-z0-9_]+$') { throw 'Tên database không hợp lệ.' }

$hash = ''
if ($Accounts -gt 0 -or $ResetAllPasswords) {
    if (-not $Password) {
        $envFile = Join-Path $root '.env'
        if (Test-Path $envFile) {
            $line = Get-Content -LiteralPath $envFile -Encoding UTF8 | Where-Object { $_ -match '^\s*DEV_SEED_PASSWORD\s*=' } | Select-Object -First 1
            if ($line) { $Password = ($line -replace '^\s*DEV_SEED_PASSWORD\s*=\s*', '').Trim().Trim('"').Trim("'") }
        }
    }
    if (-not $Password -or $Password.Length -lt 8) { throw 'Cần -Password (tối thiểu 8 ký tự) hoặc DEV_SEED_PASSWORD trong .env.' }
    # ASP.NET Core Identity PasswordHasher V3: 0x01 | PRF=HMACSHA512 (2) | 100000 vòng | salt 16 byte | subkey 32 byte, big-endian.
    $salt = New-Object byte[] 16
    [System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($salt)
    $kdf = New-Object System.Security.Cryptography.Rfc2898DeriveBytes(
        [System.Text.Encoding]::UTF8.GetBytes($Password), $salt, 100000, [System.Security.Cryptography.HashAlgorithmName]::SHA512)
    $subkey = $kdf.GetBytes(32)
    $be = { param([uint32] $v) $b = [BitConverter]::GetBytes($v); [Array]::Reverse($b); $b }
    $bytes = [byte[]](@(1) + (& $be 2) + (& $be 100000) + (& $be 16) + $salt + $subkey)
    $hash = [Convert]::ToBase64String($bytes)
}

$preamble = @(
    "\set apply $(if ($Apply) { 1 } else { 0 })",
    "\set stock $(if ($NoStock) { 0 } else { 1 })",
    "\set accounts $Accounts",
    "\set password_hash '$hash'",
    "\set reset_passwords $(if ($ResetAllPasswords) { 1 } else { 0 })"
) -join "`n"
# Git on Windows may check the file out with CRLF; psql meta-commands fail on a trailing \r.
$script = ($preamble + "`n" + (Get-Content -LiteralPath $sqlPath -Raw -Encoding UTF8)) -replace "`r", ''

$dbArg = if ($Database) { $Database } else { '$POSTGRES_DB' }
$psqlCommand = 'psql -X -q -U $POSTGRES_USER -d ' + $dbArg + ' -v ON_ERROR_STOP=1'
$OutputEncoding = [System.Text.UTF8Encoding]::new($false)
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
Write-Host ("Đích: " + $(if ($SshHost) { "$SshHost / $Container" } else { "máy này / $Container" }) + $(if ($Database) { " / $Database" } else { '' }) +
    $(if ($Apply) { ' — GHI THẬT' } else { ' — chạy thử' }))
if ($SshHost) {
    if ($SshHost -notmatch '^[A-Za-z0-9_.@-]+$') { throw 'SshHost không hợp lệ.' }
    $script | ssh -o BatchMode=yes $SshHost "docker exec -i $Container sh -c '$psqlCommand'"
} else {
    $script | docker exec -i $Container sh -c $psqlCommand
}
if ($LASTEXITCODE -ne 0) { throw 'Seed thất bại; giao dịch đã hủy, không có gì được ghi.' }

<#
Đặt GitHub secret DEMO_PASSWORD_HASH (hash ASP.NET Core Identity V3) cho workflow "Seed demo data".
Mật khẩu nhập ẩn, chỉ hash được gửi lên GitHub (gh secret set đọc từ stdin, không in ra).
Ví dụ:  & .\infrastructure\scripts\set-demo-password-secret.ps1
#>
$ErrorActionPreference = 'Stop'
$secure = Read-Host 'Mat khau demo cho tai khoan (toi thieu 8 ky tu)' -AsSecureString
$Password = [Runtime.InteropServices.Marshal]::PtrToStringAuto([Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure))
if ($Password.Length -lt 8) { throw 'Mat khau toi thieu 8 ky tu.' }
$salt = New-Object byte[] 16
[System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($salt)
$kdf = New-Object System.Security.Cryptography.Rfc2898DeriveBytes(
    [System.Text.Encoding]::UTF8.GetBytes($Password), $salt, 100000, [System.Security.Cryptography.HashAlgorithmName]::SHA512)
$be = { param([uint32] $v) $b = [BitConverter]::GetBytes($v); [Array]::Reverse($b); $b }
$hash = [Convert]::ToBase64String([byte[]](@(1) + (& $be 2) + (& $be 100000) + (& $be 16) + $salt + $kdf.GetBytes(32)))
$hash | gh secret set DEMO_PASSWORD_HASH
if ($LASTEXITCODE -ne 0) { throw 'gh secret set that bai.' }
Write-Host 'Da dat secret DEMO_PASSWORD_HASH.'

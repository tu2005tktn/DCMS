<#
Đồng bộ danh mục khám/điều trị (dịch vụ, kế hoạch điều trị mẫu, dụng cụ - vật tư, chẩn đoán ICD-10, thuốc, loại công việc labo,
nguồn khách, nghề nghiệp, loại chăm sóc) từ infrastructure/seed/clinic-catalog-sync.sql vào PostgreSQL chạy trong Docker.
Chỉ thêm mục còn thiếu; không sửa, không xóa dữ liệu đã có trừ khi bật -FillEmpty / -RetireSeedPlans.
Mặc định CHẠY THỬ (in số lượng rồi ROLLBACK); thêm -Apply để ghi thật. Không tạo tài khoản, mật khẩu hay bệnh nhân.
Quy tắc: docs/specs/CLINIC-CATALOG-SYNC.vi.md.

Ví dụ:
  # Máy dev (container dcms-postgres-1, database theo POSTGRES_DB của container)
  & .\infrastructure\scripts\sync-clinic-catalog.ps1 -Branch 'Nha khoa DCMS Chương Mỹ - Cơ sở Chúc Sơn'
  # Server qua SSH (WireGuard), chạy thử rồi ghi thật
  & .\infrastructure\scripts\sync-clinic-catalog.ps1 -SshHost root@192.168.10.251 -Branch '*' -FillEmpty -RetireSeedPlans
  & .\infrastructure\scripts\sync-clinic-catalog.ps1 -SshHost root@192.168.10.251 -Branch '*' -FillEmpty -RetireSeedPlans -Apply
#>
param(
    # Tên chi nhánh nhận dịch vụ và kế hoạch mẫu; '*' = mọi chi nhánh đang hoạt động. Để trống để xem danh sách chi nhánh.
    [string[]] $Branch = @(),
    [switch] $Apply,
    # Điền ô đang trống: mã ICD-10/mô tả chẩn đoán, giá/quy cách/cách dùng thuốc, giá/bảo hành loại công việc labo.
    [switch] $FillEmpty,
    # Ẩn 17 kế hoạch mẫu của lệnh cũ --seed-clinic-catalog (đã bỏ) (DeletedAt) trên các chi nhánh đã chọn.
    [switch] $RetireSeedPlans,
    # Ví dụ root@192.168.10.251; bỏ trống = Docker trên máy này.
    [string] $SshHost,
    [string] $Container = 'dcms-postgres-1',
    # Chỉ dùng để thử trên database khác (ví dụ bản sao); mặc định POSTGRES_DB của container.
    [string] $Database
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$sqlPath = Join-Path $root 'infrastructure\seed\clinic-catalog-sync.sql'
foreach ($name in $Branch) { if ($name -match "['\\\r\n]") { throw "Tên chi nhánh không được chứa dấu nháy đơn, '\' hoặc xuống dòng: $name" } }
if ($Container -notmatch '^[A-Za-z0-9_.-]+$') { throw 'Tên container không hợp lệ.' }
if ($Database -and $Database -notmatch '^[A-Za-z0-9_]+$') { throw 'Tên database không hợp lệ.' }

$preamble = @(
    "\set branches '$($Branch -join '|')'",
    "\set apply $(if ($Apply) { 1 } else { 0 })",
    "\set fill_empty $(if ($FillEmpty) { 1 } else { 0 })",
    "\set retire_seed_plans $(if ($RetireSeedPlans) { 1 } else { 0 })"
) -join "`n"
# Git on Windows may check the file out with CRLF; psql meta-commands (\if, \endif) fail on a trailing \r.
$script = ($preamble + "`n" + (Get-Content -LiteralPath $sqlPath -Raw -Encoding UTF8)) -replace "`r", ''

# $POSTGRES_USER / $POSTGRES_DB are expanded by sh inside the postgres container (compose sets them), so no secret leaves the server.
$dbArg = if ($Database) { $Database } else { '$POSTGRES_DB' }
$psqlCommand = 'psql -X -U $POSTGRES_USER -d ' + $dbArg + ' -v ON_ERROR_STOP=1'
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
if ($LASTEXITCODE -ne 0) { throw 'Đồng bộ danh mục thất bại; giao dịch đã hủy, không có gì được ghi.' }

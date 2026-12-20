$ErrorActionPreference = 'Stop'
$repositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$environmentFile = Join-Path $repositoryRoot '.env'
if (-not (Test-Path -LiteralPath $environmentFile)) {
    throw "Missing .env. Create it from .env.example first."
}
$settings = @{}
foreach ($line in Get-Content -LiteralPath $environmentFile) {
    if ($line -match '^\s*(POSTGRES_DB|POSTGRES_USER|POSTGRES_PASSWORD|POSTGRES_PORT|JWT_SIGNING_KEY|DEV_SEED_PASSWORD|GOOGLE_WEB_CLIENT_ID|SMTP_HOST|SMTP_PORT|SMTP_ENABLE_SSL|SMTP_USERNAME|SMTP_PASSWORD|SMTP_FROM_ADDRESS|SMTP_FROM_NAME|CLINICAL_DOCUMENTS_STORAGE_PATH|BRANCH_ASSETS_STORAGE_PATH|PAYOS_CLIENT_ID|PAYOS_API_KEY|PAYOS_CHECKSUM_KEY|SEPAY_EINVOICE_BASE_URL|SEPAY_EINVOICE_CLIENT_ID|SEPAY_EINVOICE_CLIENT_SECRET|SEPAY_EINVOICE_PROVIDER_ACCOUNT_ID|SEPAY_EINVOICE_TEMPLATE_CODE|FIREBASE_SERVICE_ACCOUNT_PATH|DENTAL_AI_BASE_URL|DENTAL_AI_API_KEY|DENTAL_AI_TIMEOUT_SECONDS)=(.*)$') {
        $settings[$Matches[1]] = $Matches[2].Trim()
    }
}
foreach ($key in @('POSTGRES_DB', 'POSTGRES_USER', 'POSTGRES_PASSWORD', 'POSTGRES_PORT')) {
    if ([string]::IsNullOrWhiteSpace($settings[$key])) { throw "Missing $key in .env." }
}
$connection = [System.Data.Common.DbConnectionStringBuilder]::new()
$connection['Host'] = '127.0.0.1'  # not localhost: ::1 is tried first and stalls, Docker publishes only 127.0.0.1
$connection['Port'] = $settings['POSTGRES_PORT']
$connection['Database'] = $settings['POSTGRES_DB']
$connection['Username'] = $settings['POSTGRES_USER']
$connection['Password'] = $settings['POSTGRES_PASSWORD']
$env:ConnectionStrings__DefaultConnection = $connection.ConnectionString
$env:ClinicalDocuments__StoragePath = if ($settings['CLINICAL_DOCUMENTS_STORAGE_PATH']) { $settings['CLINICAL_DOCUMENTS_STORAGE_PATH'] } else { Join-Path $env:LOCALAPPDATA 'DCMS\clinical-documents' }
$env:BranchAssets__StoragePath = if ($settings['BRANCH_ASSETS_STORAGE_PATH']) { $settings['BRANCH_ASSETS_STORAGE_PATH'] } else { Join-Path $env:LOCALAPPDATA 'DCMS\branch-assets' }
# Optional AI decision support (docs/specs/AI-CARIES-DETECTION.vi.md); empty URL disables it.
if ($settings['DENTAL_AI_BASE_URL']) { $env:DentalAi__BaseUrl = $settings['DENTAL_AI_BASE_URL'] }
if ($settings['DENTAL_AI_API_KEY']) { $env:DentalAi__ApiKey = $settings['DENTAL_AI_API_KEY'] }
if ($settings['DENTAL_AI_TIMEOUT_SECONDS']) { $env:DentalAi__TimeoutSeconds = $settings['DENTAL_AI_TIMEOUT_SECONDS'] }
if ($settings['JWT_SIGNING_KEY']) { $env:Jwt__SigningKey = $settings['JWT_SIGNING_KEY'] }
if ($settings['DEV_SEED_PASSWORD']) { $env:DevSeed__Password = $settings['DEV_SEED_PASSWORD'] }
if ($settings['PAYOS_CLIENT_ID']) { $env:PayOs__ClientId = $settings['PAYOS_CLIENT_ID'] }
if ($settings['PAYOS_API_KEY']) { $env:PayOs__ApiKey = $settings['PAYOS_API_KEY'] }
if ($settings['PAYOS_CHECKSUM_KEY']) { $env:PayOs__ChecksumKey = $settings['PAYOS_CHECKSUM_KEY'] }
# Optional SePay electronic invoices (docs/specs/E-INVOICE-SEPAY.vi.md); empty credentials keep the internal receipt.
$sepay = @{ SEPAY_EINVOICE_BASE_URL = 'BaseUrl'; SEPAY_EINVOICE_CLIENT_ID = 'ClientId'; SEPAY_EINVOICE_CLIENT_SECRET = 'ClientSecret'
    SEPAY_EINVOICE_PROVIDER_ACCOUNT_ID = 'ProviderAccountId'; SEPAY_EINVOICE_TEMPLATE_CODE = 'TemplateCode' }
foreach ($key in $sepay.Keys) { if ($settings[$key]) { Set-Item -Path "env:SePayInvoice__$($sepay[$key])" -Value $settings[$key] } }
if ($settings['FIREBASE_SERVICE_ACCOUNT_PATH']) {
    $firebasePath = $settings['FIREBASE_SERVICE_ACCOUNT_PATH']
    $env:Firebase__ServiceAccountPath = if ([System.IO.Path]::IsPathRooted($firebasePath)) { $firebasePath } else { [System.IO.Path]::GetFullPath((Join-Path $repositoryRoot $firebasePath)) }
}
if ($settings['GOOGLE_WEB_CLIENT_ID']) { $env:Google__WebClientId = $settings['GOOGLE_WEB_CLIENT_ID'] }
# Optional SMTP for S03 recovery email; values stay in the untracked .env.
$smtp = @{ SMTP_HOST = 'Host'; SMTP_PORT = 'Port'; SMTP_ENABLE_SSL = 'EnableSsl'; SMTP_USERNAME = 'UserName'
    SMTP_PASSWORD = 'Password'; SMTP_FROM_ADDRESS = 'FromAddress'; SMTP_FROM_NAME = 'FromName' }
foreach ($key in $smtp.Keys) { if ($settings[$key]) { Set-Item -Path "env:Smtp__$($smtp[$key])" -Value $settings[$key] } }
$localDotnet = Join-Path $repositoryRoot '.tools\dotnet\dotnet.exe'
$dotnet = if (Test-Path -LiteralPath $localDotnet) { $localDotnet } else { 'dotnet' }

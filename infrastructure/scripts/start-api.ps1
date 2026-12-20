param([switch]$Migrate, [switch]$SeedDemo, [switch]$ResetDatabase, [switch]$Force, [switch]$SeedAccessGroups, [switch]$Lan, [switch]$KeepDatabase)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'import-development-env.ps1')
$runArguments = @('run', '--project', (Join-Path $repositoryRoot 'backend\src\DCMS.Api'), '--launch-profile', 'http')
$appArguments = @()
# Deletes ALL data of the database named by POSTGRES_DB in .env, then migrates and fills it with the standard data set.
# Stop the running API first. -Force skips the question.
if ($ResetDatabase) {
    $database = $settings['POSTGRES_DB']
    if (-not $Force) {
        $answer = Read-Host "This deletes ALL data in database '$database' on this machine. Type the database name to continue"
        if ($answer -ne $database) { throw 'Cancelled. Nothing was deleted.' }
    }
    $appArguments += @('--reset-database', $database, '--seed-demo')
}
else {
    if ($Migrate) { $appArguments += '--migrate' }
    # The standard data set (backend/src/DCMS.Infrastructure/DevelopmentData). Writes nothing when the database holds data.
    if ($SeedDemo) { $appArguments += '--seed-demo' }
}
# Access groups only (dynamic permissions, docs/specs/PERMISSION-MATRIX-SEED.md); -SeedDemo already runs them.
if ($SeedAccessGroups) { $appArguments += '--seed-access-groups' }
# -Lan listens on all interfaces so a phone on the same Wi-Fi (Expo Go) can reach the API. Development only.
if ($Lan) { $appArguments += @('--urls', 'http://0.0.0.0:5080') }
# A normal start brings the database to the current standard data set: an older or other database is kept under a
# backup name and a new one is created (backend/src/DCMS.Infrastructure/DevelopmentData/DemoDataUpdate.cs).
# -KeepDatabase starts on the database as it is. Must stay the last argument.
if (-not ($ResetDatabase -or $Migrate -or $SeedDemo -or $SeedAccessGroups -or $KeepDatabase)) { $appArguments += '--ensure-demo-data' }
if ($appArguments.Count -gt 0) { $runArguments += @('--') + $appArguments }
& $dotnet @runArguments
if ($LASTEXITCODE -ne 0) { throw "API command failed with exit code $LASTEXITCODE." }

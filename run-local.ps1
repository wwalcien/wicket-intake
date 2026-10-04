<#
.SYNOPSIS
  Run the Wicket intake portal locally on this PC (no Docker, no Azurite).

.DESCRIPTION
  - Database: local SQL Server default instance (localhost / MSSQLSERVER), database WicketIntake_Dev,
    Windows integrated auth. The app creates the schema (EnsureCreated) and seeds demo data on first start.
  - Blobs: the app's built-in in-memory blob store (uploads are lost when the app stops).
  - AI reviewer: the built-in fake reviewer.
  - Settings are passed as environment variables for this process only; nothing secret is stored in git.

.EXAMPLE
  .\run-local.ps1                 # https://localhost:47232 (and http://localhost:47231)
  .\run-local.ps1 -ResetDb        # drop WicketIntake_Dev first; the app recreates and reseeds it
  .\run-local.ps1 -HttpsPort 47300 -HttpPort 47301
#>
param(
    [int]$HttpsPort = 47232,
    [int]$HttpPort = 47231,
    [string]$SqlServer = 'localhost',
    [string]$Database = 'WicketIntake_Dev',
    [switch]$ResetDb
)

$ErrorActionPreference = 'Stop'
Set-Location -Path $PSScriptRoot

# Safety: this script only ever works with a WicketIntake* database.
if ($Database -notlike 'WicketIntake*') {
    throw "Refusing to use database '$Database'. Expected a database named WicketIntake*."
}

if ($ResetDb) {
    $sqlcmd = (Get-Command sqlcmd.exe -ErrorAction SilentlyContinue).Source
    if (-not $sqlcmd) { $sqlcmd = 'C:\Program Files\Microsoft SQL Server\Client SDK\ODBC\170\Tools\Binn\SQLCMD.EXE' }
    $drop = "IF DB_ID(N'$Database') IS NOT NULL BEGIN ALTER DATABASE [$Database] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [$Database]; END"
    & $sqlcmd -S $SqlServer -E -C -b -Q $drop
    if ($LASTEXITCODE -ne 0) { throw "Dropping $Database failed." }
    Write-Host "Dropped $Database. The app will recreate and reseed it on startup." -ForegroundColor Yellow
}

foreach ($port in @($HttpsPort, $HttpPort)) {
    if (Get-NetTCPConnection -State Listen -LocalPort $port -ErrorAction SilentlyContinue) {
        throw "Port $port is already in use. Stop the other process or pass -HttpsPort / -HttpPort."
    }
}

$settings = @{
    'ASPNETCORE_ENVIRONMENT'      = 'Development'
    'ConnectionStrings__Regional' = "Server=$SqlServer;Database=$Database;Trusted_Connection=True;TrustServerCertificate=True"
    # Whitespace (not empty: PowerShell deletes empty env vars) makes the app pick its built-in MemoryBlobStore
    # instead of the Azurite connection string in appsettings.Development.json.
    'Blob__ConnectionString'      = ' '
    'Ai__Provider'                = 'fake'
    'Demo__ShowMfaCode'           = 'true'
    'DOTNET_CLI_TELEMETRY_OPTOUT' = '1'
    'DOTNET_NOLOGO'               = '1'
}

# Set for this run only, then restore whatever was there before.
$previous = @{}
foreach ($name in $settings.Keys) {
    $previous[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
    [Environment]::SetEnvironmentVariable($name, $settings[$name], 'Process')
}

$urls = "https://localhost:$HttpsPort;http://localhost:$HttpPort"
Write-Host "Wicket intake: https://localhost:$HttpsPort  (SQL: $SqlServer / $Database, Windows auth). Ctrl+C to stop." -ForegroundColor Cyan

try {
    # .NET 8 runtime is required to run. Any newer SDK (9/10) can build this net8.0 app.
    dotnet run --project src/Intake.Web/Intake.Web.csproj --no-launch-profile -- --urls $urls
}
finally {
    foreach ($name in $settings.Keys) {
        [Environment]::SetEnvironmentVariable($name, $previous[$name], 'Process')
    }
}

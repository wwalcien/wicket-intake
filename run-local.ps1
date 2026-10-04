<#
.SYNOPSIS
  Run the Wicket intake portal locally on this PC (SQL Server on the PC, blobs in Azurite on Docker).

.DESCRIPTION
  - Database: local SQL Server default instance (localhost / MSSQLSERVER), database WicketIntake_Dev,
    Windows integrated auth. The app creates the schema (EnsureCreated) and seeds demo data on first start.
  - Blobs: Azure Blob Storage emulated by Azurite in Docker Desktop (container wicket-azurite, blob endpoint
    http://127.0.0.1:10010, account devstoreaccount1, container 'intake'; data in volume wicket-azurite-data).
    The script starts the container if it is stopped. -MemoryBlobs uses the in-memory store instead.
  - AI reviewer: the built-in fake reviewer.
  - Settings are passed as environment variables for this process only; nothing secret is stored in git.

.EXAMPLE
  .\run-local.ps1                 # https://localhost:47232 (and http://localhost:47231)
  .\run-local.ps1 -ResetDb        # drop WicketIntake_Dev first; the app recreates and reseeds it
  .\run-local.ps1 -HttpsPort 47300 -HttpPort 47301
  .\run-local.ps1 -MemoryBlobs    # no Docker needed; uploads are lost when the app stops
#>
param(
    [int]$HttpsPort = 47232,
    [int]$HttpPort = 47231,
    [string]$SqlServer = 'localhost',
    [string]$Database = 'WicketIntake_Dev',
    [switch]$ResetDb,
    [int]$BlobPort = 10010,
    [switch]$MemoryBlobs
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

# Blob storage. Azurite's well-known development account and key are public (documented by Microsoft) and only
# work against the local emulator. Port 10010, not Azurite's default 10000: the FNE project's fne-azurite container
# already publishes 10000-10002 on this PC.
if ($MemoryBlobs) {
    # Whitespace (not empty: PowerShell deletes empty env vars) makes the app pick its built-in MemoryBlobStore.
    $blobConnection = ' '
    $blobInfo = 'in-memory (lost on stop)'
}
else {
    function Test-BlobPort {
        $client = New-Object System.Net.Sockets.TcpClient
        try { return $client.ConnectAsync('127.0.0.1', $BlobPort).Wait(1000) } catch { return $false } finally { $client.Dispose() }
    }
    if (-not (Test-BlobPort)) {
        Write-Host "Azurite is not answering on 127.0.0.1:$BlobPort. Starting container wicket-azurite..." -ForegroundColor Yellow
        try { docker start wicket-azurite | Out-Null } catch { Write-Host "docker start failed: $_" -ForegroundColor Yellow }
        for ($i = 0; $i -lt 15 -and -not (Test-BlobPort); $i++) { Start-Sleep -Seconds 1 }
        if (-not (Test-BlobPort)) {
            throw "Azurite is not reachable on 127.0.0.1:$BlobPort. Start Docker Desktop and run 'docker start wicket-azurite' (see LOCAL-SETUP.md), or use -MemoryBlobs."
        }
    }
    $blobConnection = "DefaultEndpointsProtocol=http;AccountName=devstoreaccount1;AccountKey=Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==;BlobEndpoint=http://127.0.0.1:$BlobPort/devstoreaccount1;"
    $blobInfo = "Azurite 127.0.0.1:$BlobPort/devstoreaccount1/intake"
}

$settings = @{
    'ASPNETCORE_ENVIRONMENT'      = 'Development'
    'ConnectionStrings__Regional' = "Server=$SqlServer;Database=$Database;Trusted_Connection=True;TrustServerCertificate=True"
    # Overrides UseDevelopmentStorage=true in appsettings.Development.json, which means port 10000 (the FNE
    # project's Azurite on this PC). The app creates the container at startup, so Azurite must be up first.
    'Blob__ConnectionString'      = $blobConnection
    # Blank (a space) so the app never falls back to an Azure account URL with DefaultAzureCredential.
    'Blob__AccountUrl'            = ' '
    'Blob__Container'             = 'intake'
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
Write-Host "Wicket intake: https://localhost:$HttpsPort  (SQL: $SqlServer / $Database, Windows auth; blobs: $blobInfo). Ctrl+C to stop." -ForegroundColor Cyan

try {
    # .NET 8 runtime is required to run. Any newer SDK (9/10) can build this net8.0 app.
    dotnet run --project src/Intake.Web/Intake.Web.csproj --no-launch-profile -- --urls $urls
}
finally {
    foreach ($name in $settings.Keys) {
        [Environment]::SetEnvironmentVariable($name, $previous[$name], 'Process')
    }
}

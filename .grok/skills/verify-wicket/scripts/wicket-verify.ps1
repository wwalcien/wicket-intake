# Drive a disposable Wicket instance. Never touches WicketIntake_Dev or ports 47231/47232.
param(
    [Parameter(Position = 0, Mandatory = $true)]
    [ValidateSet('launch', 'doctor', 'drive', 'cleanup')]
    [string]$Command,

    [string]$Feature = 'applicant-files'
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$Root = 'C:\Dev\wicket-intake'
$StateDir = Join-Path $Root '.grok\verify-state'
$StatePath = Join-Path $StateDir 'instance.json'
$EvidenceRoot = Join-Path $Root '.grok\verify-evidence'
$LatestPath = Join-Path $EvidenceRoot 'LATEST.txt'
$HttpPort = 47241
$HttpsPort = 47242
$Database = 'WicketIntake_Verify'
$BaseUrl = "http://localhost:$HttpPort"
$Password = 'Northline-demo-1'

function Get-SqlCmd {
    $found = Get-Command sqlcmd.exe -ErrorAction SilentlyContinue
    if ($found) { return $found.Source }
    return 'C:\Program Files\Microsoft SQL Server\Client SDK\ODBC\170\Tools\Binn\SQLCMD.EXE'
}

function Read-State {
    if (-not (Test-Path $StatePath)) { return $null }
    return Get-Content -Raw -Path $StatePath | ConvertFrom-Json
}

function Write-State($ProcId) {
    New-Item -ItemType Directory -Force -Path $StateDir | Out-Null
    $payload = @{
        pid = $ProcId
        httpPort = $HttpPort
        httpsPort = $HttpsPort
        database = $Database
        baseUrl = $BaseUrl
        startedUtc = [DateTime]::UtcNow.ToString('o')
    }
    $payload | ConvertTo-Json | Set-Content -Path $StatePath -Encoding UTF8
}

function Test-InTree {
    param([int]$RootPid, [int]$ChildPid)
    $current = $ChildPid
    for ($i = 0; $i -lt 25 -and $current -gt 0; $i++) {
        if ($current -eq $RootPid) { return $true }
        $proc = Get-CimInstance Win32_Process -Filter "ProcessId=$current" -ErrorAction SilentlyContinue
        if (-not $proc) { return $false }
        $current = [int]$proc.ParentProcessId
    }
    return $false
}

function Get-ListenerPids {
    param([int]$Port)
    $pids = @()
    $conns = @(Get-NetTCPConnection -State Listen -LocalPort $Port -ErrorAction SilentlyContinue)
    foreach ($conn in $conns) { $pids += [int]$conn.OwningProcess }
    if ($pids.Count -eq 0) {
        $pattern = ":" + $Port + "\s"
        $lines = netstat -ano | Select-String $pattern
        foreach ($line in $lines) {
            $text = $line.ToString()
            if ($text -notmatch 'LISTENING') { continue }
            $parts = $text.Trim() -split '\s+'
            $pids += [int]$parts[-1]
        }
    }
    return @($pids | Select-Object -Unique)
}

function Assert-Isolated($State) {
    if ($null -eq $State) { throw 'No verification instance. Run launch first.' }
    if ($State.database -ne $Database) { throw "Refusing database '$($State.database)'. Verification only uses $Database." }
    if ([int]$State.httpPort -eq 47231 -or [int]$State.httpsPort -eq 47232) {
        throw 'Refusing the user ports 47231/47232.'
    }
    if ($State.baseUrl -ne $BaseUrl) { throw "Refusing base URL '$($State.baseUrl)'." }
}

function Get-Token {
    param([string]$Html)
    $match = [regex]::Match($Html, 'name="__RequestVerificationToken"[^>]*value="([^"]+)"')
    if (-not $match.Success) { throw 'Antiforgery token was not on the page.' }
    return $match.Groups[1].Value
}

function Get-DemoCode {
    param([string]$Html)
    $match = [regex]::Match($Html, 'Demo code for this half minute:\s*<strong>(\d{6})</strong>')
    if (-not $match.Success) { throw 'Demo authenticator code was not on the page. Demo:ShowMfaCode must be true.' }
    return $match.Groups[1].Value
}

function Save-Text {
    param([string]$Path, [string]$Text)
    $dir = Split-Path $Path
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    Set-Content -Path $Path -Value $Text -Encoding UTF8
}

function New-EvidenceDir {
    param([string]$Name)
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $dir = Join-Path $EvidenceRoot (Join-Path $stamp $Name)
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    New-Item -ItemType Directory -Force -Path $EvidenceRoot | Out-Null
    Set-Content -Path $LatestPath -Value $dir -Encoding UTF8
    return $dir
}

function Invoke-Page {
    param(
        $Session,
        [string]$Method = 'GET',
        [string]$Uri,
        [hashtable]$Body
    )
    $params = @{
        Uri = $Uri
        Method = $Method
        WebSession = $Session
        UseBasicParsing = $true
        MaximumRedirection = 5
        TimeoutSec = 60
    }
    if ($Body) { $params.Body = $Body }
    return Invoke-WebRequest @params
}

function Connect-Applicant {
    param($Session, [string]$Slug, [string]$Email)
    $loginUri = "$BaseUrl/t/$Slug/login"
    $page = Invoke-Page -Session $Session -Uri $loginUri
    $token = Get-Token $page.Content
    $signed = Invoke-Page -Session $Session -Method POST -Uri $loginUri -Body @{
        email = $Email
        password = $Password
        __RequestVerificationToken = $token
    }
    if ($signed.Content -match 'Email or password is wrong') { throw "Sign-in failed for $Email." }
    return $signed
}

function Connect-Staff {
    param($Session, [string]$Slug, [string]$Email)
    $loginUri = "$BaseUrl/t/$Slug/login"
    $page = Invoke-Page -Session $Session -Uri $loginUri
    $token = Get-Token $page.Content
    $after = Invoke-Page -Session $Session -Method POST -Uri $loginUri -Body @{
        email = $Email
        password = $Password
        __RequestVerificationToken = $token
    }
    $mfaUri = "$BaseUrl/t/$Slug/mfa"
    if ($after.Content -notmatch 'Authenticator') {
        $after = Invoke-Page -Session $Session -Uri $mfaUri
    }
    if ($after.Content -notmatch 'Authenticator') { throw "Staff sign-in for $Email did not reach the authenticator page." }
    $code = Get-DemoCode $after.Content
    $mfaToken = Get-Token $after.Content
    $signed = Invoke-Page -Session $Session -Method POST -Uri $mfaUri -Body @{
        code = $code
        __RequestVerificationToken = $mfaToken
    }
    if ($signed.Content -match 'That code was not accepted') { throw "Authenticator code was rejected for $Email." }
    return $signed
}

function Invoke-Launch {
    $existing = Read-State
    if ($existing) {
        $proc = Get-Process -Id ([int]$existing.pid) -ErrorAction SilentlyContinue
        if ($proc) { throw "Verification instance pid $($existing.pid) is already running. Run cleanup before launch." }
        Remove-Item -Force $StatePath
    }
    foreach ($port in @($HttpPort, $HttpsPort)) {
        $owners = @(Get-ListenerPids $port)
        if ($owners.Count -gt 0) { throw "Port $port is in use by pid $($owners -join ','). Refusing to take it." }
    }

    New-Item -ItemType Directory -Force -Path $StateDir | Out-Null
    $outLog = Join-Path $StateDir 'run.log'
    $errLog = Join-Path $StateDir 'run.err'
    $launcher = Join-Path $StateDir 'launch.cmd'
    # Win32_Process.Create breaks away from this shell, so the site stays up after launch returns.
    @"
@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$Root\run-local.ps1" -ResetDb -Database $Database -HttpPort $HttpPort -HttpsPort $HttpsPort -MemoryBlobs > "$outLog" 2> "$errLog"
"@ | Set-Content -Path $launcher -Encoding ASCII
    $created = Invoke-CimMethod -ClassName Win32_Process -MethodName Create -Arguments @{
        CommandLine = "cmd.exe /c `"$launcher`""
        CurrentDirectory = $Root
    }
    if ($created.ReturnValue -ne 0) { throw "Could not start the verification process (Win32 $($created.ReturnValue))." }
    $procId = [int]$created.ProcessId
    Write-State $procId

    $deadline = (Get-Date).AddMinutes(8)
    $ready = $false
    while ((Get-Date) -lt $deadline) {
        $alive = Get-Process -Id $procId -ErrorAction SilentlyContinue
        if (-not $alive) {
            $err = ''
            if (Test-Path $errLog) { $err = Get-Content -Raw $errLog }
            throw "Launch process $procId exited before the site was ready. $err"
        }
        try {
            $page = Invoke-WebRequest -Uri $BaseUrl -UseBasicParsing -TimeoutSec 5
            if ($page.StatusCode -eq 200 -and $page.Content -match 'Northline Immigration' -and $page.Content -match 'Wicket') {
                $ready = $true
                break
            }
        }
        catch { }
        Start-Sleep -Seconds 2
    }
    if (-not $ready) { throw "Site did not become ready at $BaseUrl within 8 minutes. See $outLog and $errLog. The process is still recorded; run cleanup." }
    Write-Output "Ready $BaseUrl database $Database pid $procId"
}

function Invoke-Doctor {
    $state = Read-State
    Assert-Isolated $state
    $rootProc = Get-Process -Id ([int]$state.pid) -ErrorAction SilentlyContinue
    if (-not $rootProc) { throw "Recorded pid $($state.pid) is not running." }
    $owners = @(Get-ListenerPids ([int]$state.httpPort))
    if ($owners.Count -eq 0) { throw "Nothing is listening on $($state.httpPort)." }
    $owned = $false
    foreach ($owner in $owners) {
        if (Test-InTree -RootPid ([int]$state.pid) -ChildPid $owner) { $owned = $true }
    }
    if (-not $owned) { throw "Port $($state.httpPort) is owned by pid $($owners -join ','), not by verification pid $($state.pid)." }
    $page = Invoke-WebRequest -Uri $state.baseUrl -UseBasicParsing -TimeoutSec 30
    if ($page.StatusCode -ne 200) { throw "Home returned $($page.StatusCode)." }
    if ($page.Content -notmatch 'Wicket') { throw 'Home page did not identify Wicket.' }
    if ($page.Content -notmatch 'Northline Immigration') { throw 'Home page did not list Northline Immigration.' }
    if ($page.Content -notmatch 'Harbour') { throw 'Home page did not list Harbour.' }
    Write-Output "Doctor ok pid $($state.pid) $($state.baseUrl) database $($state.database)"
}

function Assert-Contains {
    param([string]$Html, [string]$Needle, [string]$Label)
    if ($Html -notmatch [regex]::Escape($Needle)) { throw "$Label did not contain '$Needle'." }
}

function Invoke-Drive {
    Invoke-Doctor | Out-Null
    $dir = New-EvidenceDir $Feature
    $session = New-Object Microsoft.PowerShell.Commands.WebRequestSession
    switch ($Feature) {
        'firm-landing' {
            $page = Invoke-Page -Session $session -Uri $BaseUrl
            $north = Invoke-Page -Session $session -Uri "$BaseUrl/t/northline"
            $harbour = Invoke-Page -Session $session -Uri "$BaseUrl/t/harbour"
            Save-Text (Join-Path $dir 'home.html') $page.Content
            Save-Text (Join-Path $dir 'northline.html') $north.Content
            Save-Text (Join-Path $dir 'harbour.html') $harbour.Content
            Assert-Contains $page.Content 'Northline Immigration' 'Home'
            Assert-Contains $page.Content 'Harbour' 'Home'
            Assert-Contains $north.Content 'Start an application' 'Northline landing'
            Assert-Contains $north.Content 'CanadaCentral' 'Northline landing'
            Assert-Contains $harbour.Content 'Harbour' 'Harbour landing'
            Assert-Contains $harbour.Content 'AustraliaEast' 'Harbour landing'
        }
        'applicant-files' {
            $signed = Connect-Applicant -Session $session -Slug 'northline' -Email 'mei@northline.example'
            $mine = Invoke-Page -Session $session -Uri "$BaseUrl/t/northline/mine"
            $visitor = Invoke-Page -Session $session -Uri "$BaseUrl/t/northline/mine/88888888-8888-8888-8888-888888888888"
            Save-Text (Join-Path $dir 'mine.html') $mine.Content
            Save-Text (Join-Path $dir 'visitor.html') $visitor.Content
            Save-Text (Join-Path $dir 'sign-in-result.html') $signed.Content
            Assert-Contains $mine.Content 'My files' 'My files'
            Assert-Contains $mine.Content 'Visitor' 'My files'
            Assert-Contains $mine.Content 'Study' 'My files'
            Assert-Contains $mine.Content 'ChangesRequested' 'My files'
            Assert-Contains $mine.Content 'Pathway' 'My files'
            Assert-Contains $mine.Content '88888888-8888-8888-8888-888888888888' 'My files'
            Assert-Contains $visitor.Content 'Your application' 'Visitor file'
            Assert-Contains $visitor.Content 'Visitor' 'Visitor file'
            $sql = & (Get-SqlCmd) -S localhost -E -C -d $Database -W -s "`t" -Q "SET NOCOUNT ON; SELECT CONVERT(varchar(36), Id) AS Id, ApplicantEmail, Phase FROM dbo.Cases WHERE ApplicantEmail = N'mei@northline.example' ORDER BY Id;"
            if ($LASTEXITCODE -ne 0) { throw 'Case query failed.' }
            Save-Text (Join-Path $dir 'cases.tsv') ($sql -join "`n")
            $rows = @($sql | Where-Object { $_ -match 'mei@northline.example' })
            if ($rows.Count -lt 4) { throw "Expected at least 4 Mei cases in $Database, found $($rows.Count)." }
            $joined = $rows -join "`n"
            if ($joined -notmatch 'Draft') { throw 'Stored cases did not include Draft.' }
            if ($joined -notmatch 'ChangesRequested') { throw 'Stored cases did not include ChangesRequested.' }
        }
        'staff-desk' {
            $signed = Connect-Staff -Session $session -Slug 'northline' -Email 'rita@northline.example'
            $desk = Invoke-Page -Session $session -Uri "$BaseUrl/t/northline/desk"
            Save-Text (Join-Path $dir 'desk.html') $desk.Content
            Save-Text (Join-Path $dir 'sign-in-result.html') $signed.Content
            Assert-Contains $desk.Content 'Northline Immigration' 'Desk'
            Assert-Contains $desk.Content 'Intake' 'Desk'
            Assert-Contains $desk.Content 'Forms' 'Desk'
            Assert-Contains $desk.Content 'CRM' 'Desk'
            Assert-Contains $desk.Content '/t/northline/work' 'Desk'
        }
        'case-file' {
            Connect-Staff -Session $session -Slug 'northline' -Email 'rita@northline.example' | Out-Null
            $work = Invoke-Page -Session $session -Uri "$BaseUrl/t/northline/work"
            $file = Invoke-Page -Session $session -Uri "$BaseUrl/t/northline/cases/99999999-9999-9999-9999-999999999999"
            Save-Text (Join-Path $dir 'work.html') $work.Content
            Save-Text (Join-Path $dir 'study.html') $file.Content
            Assert-Contains $work.Content 'Mei Nguyen' 'Files'
            Assert-Contains $work.Content '99999999-9999-9999-9999-999999999999' 'Files'
            Assert-Contains $file.Content 'Mei Nguyen' 'Study file'
            Assert-Contains $file.Content 'mei@northline.example' 'Study file'
            Assert-Contains $file.Content 'Study' 'Study file'
            Assert-Contains $file.Content 'Waiting on them' 'Study file'
        }
        'platform-firms' {
            $login = Invoke-Page -Session $session -Uri "$BaseUrl/admin/login"
            $code = Get-DemoCode $login.Content
            $token = Get-Token $login.Content
            $signed = Invoke-Page -Session $session -Method POST -Uri "$BaseUrl/admin/login" -Body @{
                email = 'ada@webern.example'
                password = $Password
                code = $code
                __RequestVerificationToken = $token
            }
            if ($signed.Content -match 'was not accepted') { throw 'Platform sign-in was rejected.' }
            $firms = Invoke-Page -Session $session -Uri "$BaseUrl/admin/firms"
            Save-Text (Join-Path $dir 'firms.html') $firms.Content
            Assert-Contains $firms.Content 'Northline Immigration' 'Firms'
            Assert-Contains $firms.Content 'harbour' 'Firms'
            Assert-Contains $firms.Content 'Intake, Forms, CRM' 'Firms'
        }
        default { throw "Unknown feature '$Feature'." }
    }
    Write-Output "Evidence $dir"
}

function Invoke-Cleanup {
    $state = Read-State
    if ($state) {
        Assert-Isolated $state
        $alive = Get-Process -Id ([int]$state.pid) -ErrorAction SilentlyContinue
        if ($alive) {
            & taskkill.exe /PID ([int]$state.pid) /T /F | Out-Null
        }
        $sql = "IF DB_ID(N'$Database') IS NOT NULL BEGIN ALTER DATABASE [$Database] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [$Database]; END"
        & (Get-SqlCmd) -S localhost -E -C -b -Q $sql | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "Dropping $Database failed." }
        Remove-Item -Force $StatePath
    }
    Write-Output "Cleanup finished. Evidence remains in $EvidenceRoot"
}

switch ($Command) {
    'launch' { Invoke-Launch }
    'doctor' { Invoke-Doctor }
    'drive' { Invoke-Drive }
    'cleanup' { Invoke-Cleanup }
}

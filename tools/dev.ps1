# One-command local development start for Windows/PowerShell (P1-4); same steps as tools/dev.sh.
#
#   pwsh tools/dev.ps1          # prepare .env, start SQL Server, enable RCSI on the dev database, start API + web
#   pwsh tools/dev.ps1 -Down    # stop the containers (the database volume is kept)
#
# .env is created from .env.example when missing; a random SA password replaces the placeholder; missing local cursor
# signing keys and the synthetic Product issuer ids are generated with random values. Existing values are never
# overwritten. .env is git-ignored. RCSI is switched on ONLY on this local compose SQL Server's GoymenErp database.
# The API code is unchanged: Production never reads these keys from here and stays fail-closed without them.
# GOYMEN_DEV_ENV_FILE points the script at another local env file (for example a throw-away one for a trial run).
#Requires -Version 7.3
[CmdletBinding()]
param([switch]$Down)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$Root = Split-Path -Parent $PSScriptRoot
$EnvFile = if ($env:GOYMEN_DEV_ENV_FILE) { $env:GOYMEN_DEV_ENV_FILE } else { Join-Path $Root '.env' }
$ExampleFile = Join-Path $Root '.env.example'
$Database = 'GoymenErp'
$ApiHealthUrl = 'http://localhost:5080/health/live'
$WebUrl = 'http://localhost:5173'
$ComposeArgs = @('compose', '--env-file', $EnvFile,
    '-f', (Join-Path $Root 'infra/docker-compose.yml'),
    '-f', (Join-Path $Root 'infra/docker-compose.dev.yml'))

function Fail([string]$Message) { Write-Error "dev.ps1: $Message"; exit 1 }
function Info([string]$Message) { Write-Host "==> $Message" }
function Invoke-Compose { & docker @ComposeArgs @args; if ($LASTEXITCODE -ne 0) { Fail "docker compose $args başarısız." } }

if (-not (Get-Command docker -ErrorAction SilentlyContinue)) { Fail 'docker bulunamadı.' }
& docker compose version *> $null; if ($LASTEXITCODE -ne 0) { Fail 'docker compose (v2) bulunamadı.' }
& docker info *> $null; if ($LASTEXITCODE -ne 0) { Fail 'Docker daemon çalışmıyor.' }

if ($Down) {
    if (-not (Test-Path $EnvFile)) { Fail '.env yok; durdurulacak bir şey yok.' }
    # Base file only: stopping must work even when the dev keys are missing from .env.
    & docker compose --env-file $EnvFile -f (Join-Path $Root 'infra/docker-compose.yml') down
    exit $LASTEXITCODE
}

function New-RandomBytes([int]$Count) {
    $bytes = [byte[]]::new($Count)
    [System.Security.Cryptography.RandomNumberGenerator]::Fill($bytes)
    return $bytes
}
function New-RandomBase64 { [Convert]::ToBase64String((New-RandomBytes 32)) }
function New-RandomUuid { [guid]::NewGuid().ToString('D') }
function New-RandomPassword {
    $alphabet = -join ([char[]](65..90) + [char[]](97..122) + [char[]](48..57))
    $chars = (New-RandomBytes 28) | ForEach-Object { $alphabet[$_ % $alphabet.Length] }
    return 'Dev-' + (-join $chars) + '-9a'
}

function Get-EnvValue([string]$Key) {
    $line = Get-Content $EnvFile | Where-Object { $_ -match "^$([regex]::Escape($Key))=" } | Select-Object -Last 1
    if ($null -eq $line) { return '' }
    return $line.Substring($Key.Length + 1)
}
function Set-EnvValue([string]$Key, [string]$Value) {
    $lines = @(Get-Content $EnvFile | Where-Object { $_ -notmatch "^$([regex]::Escape($Key))=" })
    $lines += "$Key=$Value"
    $temp = "$EnvFile.tmp-$([guid]::NewGuid().ToString('N'))"
    [System.IO.File]::WriteAllLines($temp, [string[]]$lines, [System.Text.UTF8Encoding]::new($false))
    if (-not $IsWindows) { & chmod 600 $temp }
    Move-Item -Force $temp $EnvFile
}
function Confirm-EnvValue([string]$Key, [scriptblock]$Generator) {
    $current = Get-EnvValue $Key
    if ([string]::IsNullOrEmpty($current) -or $current.StartsWith('CHANGE_ME')) {
        Set-EnvValue $Key (& $Generator)
        Info ".env: $Key üretildi"
    }
}

Info '.env kontrolü'
if (-not (Test-Path $EnvFile)) {
    if (-not (Test-Path $ExampleFile)) { Fail '.env.example bulunamadı.' }
    Copy-Item $ExampleFile $EnvFile
    if (-not $IsWindows) { & chmod 600 $EnvFile }
    Info ".env, .env.example'dan oluşturuldu"
}
Confirm-EnvValue 'MSSQL_SA_PASSWORD' { New-RandomPassword }
Confirm-EnvValue 'Inventory__StockPositionCursorSigningKeyBase64' { New-RandomBase64 }
Confirm-EnvValue 'Counterparty__CursorSigningKey' { New-RandomBase64 }
Confirm-EnvValue 'ProductRuntime__CursorSigningKeyBase64' { New-RandomBase64 }
Confirm-EnvValue 'ProductRuntime__IssuerLocalUserId' { New-RandomUuid }
Confirm-EnvValue 'ProductRuntime__IssuerExternalIdentityId' { New-RandomUuid }

Info 'SQL Server başlatılıyor'
Invoke-Compose up -d --wait sqlserver

Info "Yalnız yerel geliştirme veritabanı: $Database oluşturma ve READ_COMMITTED_SNAPSHOT ON"
# The password is read inside the container from its own environment (SQLCMDPASSWORD), never from a command line.
$sql = "IF DB_ID(N'$Database') IS NULL CREATE DATABASE [$Database]; " +
    "IF (SELECT is_read_committed_snapshot_on FROM sys.databases WHERE name = N'$Database') = 0 " +
    "ALTER DATABASE [$Database] SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE; " +
    "SELECT name, is_read_committed_snapshot_on FROM sys.databases WHERE name = N'$Database';"
Invoke-Compose exec -T sqlserver bash -c "SQLCMDPASSWORD=`"`$MSSQL_SA_PASSWORD`" /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -Q `"$sql`""

Info 'API ve web başlatılıyor'
Invoke-Compose up -d --build api web

Info "API sağlık kontrolü: $ApiHealthUrl"
for ($i = 0; $i -lt 90; $i++) {
    try {
        Invoke-WebRequest -Uri $ApiHealthUrl -UseBasicParsing -TimeoutSec 5 | Out-Null
        Info "Hazır. Web: $WebUrl · API: http://localhost:5080"
        exit 0
    } catch {
        Start-Sleep -Seconds 2
    }
}
& docker @ComposeArgs logs --tail 50 api
Fail 'API 180 saniyede sağlıklı olmadı; yukarıdaki API günlüğüne bakın.'

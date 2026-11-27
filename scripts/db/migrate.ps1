<#
.SYNOPSIS
    Applies EF Core migrations for the AlarmHub services without starting them.

.DESCRIPTION
    Development applies migrations at startup for convenience. Production must not: the schema is a
    deliberate, reviewable step that runs before the new image receives traffic, and it must be able
    to fail the pipeline on its own.

    This script is that step. It uses `dotnet ef database update` against the migration assembly, so
    it needs neither the running service nor its health endpoint - only the connection string.

    The five services own five separate databases, so the run is per service and the default is all
    of them in dependency order: identity and API first (they are read by others), then ingest,
    processing and notifications.

.PARAMETER Service
    Which service to migrate: Api, Identity, Ingest, Processing, Notifications, or All (default).

.PARAMETER ConnectionString
    Explicit connection string. When omitted the script falls back to the environment variable named
    in the service table below, then to the docker-compose default used by run-local.ps1.

.PARAMETER WhatIf
    Print the commands that would run and exit without touching a database.

.EXAMPLE
    pwsh scripts/db/migrate.ps1 -Service Processing -ConnectionString $env:ALARMHUB_PROCESSING

.EXAMPLE
    # What a deployment pipeline runs, one service per step so a failure names the culprit.
    pwsh scripts/db/migrate.ps1 -Service All
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [ValidateSet('All', 'Api', 'Identity', 'Ingest', 'Processing', 'Notifications')]
    [string]$Service = 'All',

    [string]$ConnectionString
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)

# Ordered so that a half-applied deployment leaves the least surprising state: the services other
# services read from go first.
$services = @(
    @{ Name = 'Identity';      Project = 'src/AlarmHub.Identity/AlarmHub.Identity.csproj';            Env = 'ALARMHUB_IDENTITY';      Db = 'alarmhub_identity' }
    @{ Name = 'Api';           Project = 'src/AlarmHub.Api/AlarmHub.Api.csproj';                      Env = 'ALARMHUB_API';           Db = 'alarmhub_api' }
    @{ Name = 'Ingest';        Project = 'src/AlarmHub.Ingest/AlarmHub.Ingest.csproj';                Env = 'ALARMHUB_INGEST';        Db = 'alarmhub_ingest' }
    @{ Name = 'Processing';    Project = 'src/AlarmHub.Processing/AlarmHub.Processing.csproj';        Env = 'ALARMHUB_PROCESSING';    Db = 'alarmhub_processing' }
    @{ Name = 'Notifications'; Project = 'src/AlarmHub.Notifications/AlarmHub.Notifications.csproj';  Env = 'ALARMHUB_NOTIFICATIONS'; Db = 'alarmhub_notifications' }
)

function Resolve-ConnectionString {
    param([hashtable]$Target, [string]$Explicit)

    if ($Explicit) { return $Explicit }

    $fromEnv = [Environment]::GetEnvironmentVariable($Target.Env)
    if ($fromEnv) { return $fromEnv }

    # Same default the local stack uses, so `migrate.ps1` works right after `docker compose up -d`.
    return "Host=localhost;Port=5432;Database=$($Target.Db);Username=postgres;Password=postgres"
}

function Invoke-Migration {
    param([hashtable]$Target, [string]$Connection)

    $arguments = @(
        'ef', 'database', 'update'
        '--project', $Target.Project
        '--startup-project', $Target.Project
        '--no-build'
        '--connection', $Connection
    )

    Write-Host "==> $($Target.Name)" -ForegroundColor Cyan
    if ($WhatIfPreference) {
        Write-Host "    dotnet $($arguments -join ' ')"
        return
    }

    & dotnet @arguments
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet ef database update failed for $($Target.Name) with exit code $LASTEXITCODE."
    }
}

Push-Location $repoRoot
try {
    # `dotnet ef` is a local tool, so the version is pinned by .config/dotnet-tools.json instead of
    # whatever happens to be on the runner.
    & dotnet tool restore | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'dotnet tool restore failed.' }

    $targets = if ($Service -eq 'All') { $services } else { $services | Where-Object { $_.Name -eq $Service } }

    foreach ($target in $targets) {
        $connection = Resolve-ConnectionString -Target $target -Explicit $(if ($Service -eq 'All') { $null } else { $ConnectionString })
        Invoke-Migration -Target $target -Connection $connection
    }

    if ($WhatIfPreference) {
        Write-Host 'Dry run: nothing was applied.' -ForegroundColor Yellow
    }
    else {
        Write-Host 'Migrations applied.' -ForegroundColor Green
    }
}
finally {
    Pop-Location
}

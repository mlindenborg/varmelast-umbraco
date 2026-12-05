# Starts the heat-data API locally, the service the site's heat-data endpoints proxy to.
#
#   scripts\start-heat-data-api.ps1
#
# Two things this exists to make impossible to forget:
#   1. ASPNETCORE_ENVIRONMENT=Development. Without it the app reads the BASE appsettings, whose
#      connection strings point at AD-PC\SQL2019DEV - a machine that does not exist here.
#   2. The .NET Core 3.1 runtime. The API targets netcoreapp3.0 and cannot run on the .NET 10 SDK
#      alone: EF Core 3.1 dies on its first query with "Sequence contains more than one matching
#      element" from EnumerableMethods, because .NET 10's Enumerable.Any has overloads its
#      reflection cannot disambiguate.
#
# The API's own repo is a sibling of this one:
#   ..\pintle-varmelast-heat-data\Varmelast.HeatData.Api
# Its three connection strings all point at the local SQL Express instance.

param(
    [int]$Port = 5001,
    # Leave empty to just confirm the port is serving; give a URL to assert a real response.
    [string]$HealthCheckPath = '/swagger/index.html'
)

$ErrorActionPreference = 'Stop'

$apiProject = Join-Path ([IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))) `
    '..\pintle-varmelast-heat-data\Varmelast.HeatData.Api\Varmelast.HeatData.Api.csproj'
if (-not (Test-Path $apiProject)) { throw "API project not found at $apiProject" }

# --- already running? ------------------------------------------------------------------
$existing = Get-NetTCPConnection -State Listen -LocalPort $Port -ErrorAction SilentlyContinue
if ($existing) {
    $who = (Get-Process -Id $existing.OwningProcess[0] -ErrorAction SilentlyContinue).ProcessName
    Write-Host "Something is already listening on $Port ($who). If that is the heat-data API there is nothing to do."
    exit 0
}

# --- the runtime it needs ------------------------------------------------------------------
$aspVersions = Get-ChildItem 'C:\Program Files\dotnet\shared\Microsoft.AspNetCore.App' -Directory -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -like '3.*' }
if (-not $aspVersions) {
    throw "ASP.NET Core 3.x runtime is not installed, and this API cannot run without it.`n" +
          "Install it: winget has no 3.x package, so download ASP.NET Core 3.1 Runtime (x64) from" + "`n" +
          "  https://dotnet.microsoft.com/download/dotnet/3.1`n" +
          "and install the .NET Runtime plus the ASP.NET Core Runtime."
}
Write-Host "Runtime: $($aspVersions.Name -join ', ')"

# --- start --------------------------------------------------------------------------------
# The solution builds only with the XML-doc generation turned off: the csproj names a
# DocumentationFile under D:\Projects\VEKS\heat-data\source-control, which is the original author's
# machine and does not exist here.
#
# No stdout capture: the API writes its own rolling file logs next to its project (Serilog's
# RollingFile sink, Logs\log_<date>.txt), so those are the log to read.
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$stamp = Get-Date -Format 'yyyyMMdd'
$apiLog = Join-Path (Split-Path $apiProject -Parent) "Logs\log_$stamp.txt"
$logBefore = if (Test-Path $apiLog) { (Get-Item $apiLog).Length } else { 0 }

Write-Host "Starting the heat-data API on https://localhost:$Port ..."
Start-Process -FilePath 'dotnet' `
    -ArgumentList 'run', '--project', $apiProject, '-p:GenerateDocumentationFile=false' `
    -WindowStyle Hidden

# --- wait for the port -----------------------------------------------------------------------
# Bound only AFTER the cache warm-up, which walks the whole history day by day: anywhere from
# ~50 seconds to several minutes. 300s is not padding - a 120s budget reported the API dead while
# it was busy warming. The API's own log line is the authority, with the port as the
# cross-check, so both are polled.
$ready = $false
foreach ($i in 1..60) {
    Start-Sleep -Seconds 5
    if (Get-NetTCPConnection -State Listen -LocalPort $Port -ErrorAction SilentlyContinue) { $ready = $true; break }
    if ((Test-Path $apiLog) -and (Get-Item $apiLog).Length -gt $logBefore) {
        $tail = Get-Content $apiLog -Tail 3 -ErrorAction SilentlyContinue
        if ($tail -match 'Now listening on' -or $tail -match 'Application started') { $ready = $true; break }
    }
}

if (-not $ready) {
    Write-Host "The API did not start listening on $Port within 300s. Its own log:"
    if (Test-Path $apiLog) {
        Get-Content $apiLog -Tail 20 -ErrorAction SilentlyContinue | ForEach-Object { "  $_" }
    } else {
        Write-Host "  (no log yet at $apiLog)"
    }
    throw "heat-data API failed to start."
}

$owner = (Get-NetTCPConnection -State Listen -LocalPort $Port -ErrorAction SilentlyContinue).OwningProcess[0]
Write-Host "Listening on https://localhost:$Port (pid $owner)"
Write-Host "Its log: $apiLog"

# --- prove it answers -----------------------------------------------------------------------
$uri = "https://localhost:$Port$HealthCheckPath"
try {
    $code = (curl.exe -k -s -o NUL -w '%{http_code}' --max-time 20 $uri)
    Write-Host "$uri -> $code"
}
catch {
    Write-Host "Could not reach $uri (that is a warning, not a failure - the port is listening)."
}

Write-Host ""
Write-Host "The site finds it through HeatData:ApiHost in appsettings.Local.json."
Write-Host "Logs: $([IO.Path]::GetFullPath($apiLog))"
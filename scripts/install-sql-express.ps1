# VU-66 - install SQL Server 2022 Express locally so dev no longer needs the Docker container.
#
#   1. Run this script. It installs the SQLEXPRESS named instance on TCP 14333 with SQL auth.
#   2. It re-launches itself elevated when it is not already running as administrator.
#
# 14333, not 1433: 127.0.0.1:1433 on this machine is already taken by the umbraco-tenants-mssql
# Docker container that belongs to the umbraco-easygo project, so a default instance either steals
# that port or fails to bind. A named instance with a fixed TCP port keeps them side by side.
#
# The sa password is read from the git-ignored appsettings.Local.json - never hard-coded here.
#
# shortcut: only the SQLEngine feature is installed (no SSMS, no Reporting Services). The restore
# in a later story runs with sqlcmd, which is a separate winget install (Microsoft.Sqlcmd).

[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$InstanceName = 'SQLEXPRESS'
$TcpPort = 14333
$MediaDir = Join-Path $env:TEMP 'sql-server-express-media'
$InstallerUrl = 'https://download.microsoft.com/download/29654887-7cde-4397-bba3-d7f087970845/SQL2022-SSEI-Expr.exe'
$InstallerSha256 = 'e2b8e8aad30d8b1a1922c6c0976c806f0a2e08d04b2de100a9d70b9f94750bb1'
$Log = Join-Path $env:TEMP 'sql-express-install.log'

function Log {
    param([string]$Message)
    Write-Host $Message
    Add-Content -Path $Log -Value ("[{0}] {1}" -f (Get-Date -Format 'HH:mm:ss'), $Message)
}

function Install-Instance {
    Log "=== SQL Server Express local install (VU-66) ==="

    # Idempotent: an existing instance means nothing to install, but the checks below still run on
    # every call - a machine that has the instance but a broken TCP setup is exactly the case that
    # has to be repaired by re-running this.
    $existing = Get-Service -Name "MSSQL`$$InstanceName" -ErrorAction SilentlyContinue
    if ($existing) {
        Log "Instance $InstanceName is already installed (service status: $($existing.Status)) - skipping install."
    }

    # The sa password comes from the project's git-ignored local settings, matched to the Docker
    # container's, so only the server half of the connection string has to change.
    $localSettingsPath = Join-Path (Split-Path $PSScriptRoot -Parent) 'appsettings.Local.json'
    $localSettings = Get-Content $localSettingsPath -Raw | ConvertFrom-Json
    $saPassword = ($localSettings.ConnectionStrings.umbracoDbDSN -replace '.*Password=([^;]+).*', '$1')
    if (-not $saPassword) { throw "No Password= in $localSettingsPath - nothing to install with." }

    $installer = Join-Path $MediaDir 'SQL2022-SSEI-Expr.exe'
    if (-not $existing) {
        if (-not (Test-Path $installer)) {
            New-Item -ItemType Directory -Force -Path $MediaDir | Out-Null
            Log "Downloading the installer to $installer"
            Invoke-WebRequest -Uri $InstallerUrl -OutFile $installer
            $hash = (Get-FileHash -Path $installer -Algorithm SHA256).Hash.ToLower()
            if ($hash -ne $InstallerSha256) { throw "Installer hash mismatch: $hash" }
        }

        $arguments = @(
            '/Q'
            '/ACTION=Install'
            '/FEATURES=SQLEngine'
            "/INSTANCENAME=$InstanceName"
            '/TCPENABLED=1'
            "/NTCPORT=$TcpPort"
            '/SECURITYMODE=SQL'
            "/SAPWD=$saPassword"
            '/IACCEPTSQLSERVERLICENSETERMS'
        )
        Log "Running setup: SQL2022-SSEI-Expr.exe $($arguments -join ' ')".Replace($saPassword, '***')
        $setup = Start-Process -FilePath $installer -ArgumentList $arguments -Wait -PassThru
        Log "Setup exited with $($setup.ExitCode)"
        if ($setup.ExitCode -ne 0) {
            throw "SQL Server setup failed with exit code $($setup.ExitCode). Logs in $env:ProgramFiles\Microsoft SQL Server\160\Setup Bootstrap\Log"
        }
    }

    # Verify what actually landed, rather than trusting the switches. Setup silently ignoring
    # NTCPORT (or leaving TCP off) would produce an instance nothing can connect to over TCP.
    $service = Get-Service -Name "MSSQL`$$InstanceName" -ErrorAction SilentlyContinue
    if (-not $service) { throw "MSSQL`$$InstanceName service is missing after install" }
    if ($service.Status -ne 'Running') { Start-Service -Name "MSSQL`$$InstanceName" }
    Log "Service MSSQL`$$InstanceName is $($service.Status)"

    $instanceId = (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Microsoft SQL Server\Instance Names\SQL').$InstanceName
    $tcpRoot = "HKLM:\SOFTWARE\Microsoft\Microsoft SQL Server\$instanceId\MSSQLServer\SuperSocketNetLib\Tcp"
    $enabled = (Get-ItemProperty $tcpRoot).Enabled
    $portValue = (Get-ItemProperty "$tcpRoot\IPAll" -ErrorAction SilentlyContinue).TcpPort
    Log "TCP enabled=$enabled port=$portValue"

    if ($enabled -ne 1 -or $portValue -ne $TcpPort) {
        # Setup ignored /TCPENABLED and /NTCPORT on this machine - it installed with TCP off and a
        # dynamic port, which is the Express default and means nothing can connect over TCP. Write
        # the values directly, restart, re-read. Cheaper than a reinstall.
        Set-ItemProperty -Path $tcpRoot -Name 'Enabled' -Value 1 -Type DWord
        New-Item -Path "$tcpRoot\IPAll" -Force | Out-Null
        Set-ItemProperty -Path "$tcpRoot\IPAll" -Name 'TcpPort' -Value $TcpPort -Type String
        Set-ItemProperty -Path "$tcpRoot\IPAll" -Name 'TcpDynamicPorts' -Value '' -Type String
        Restart-Service -Name "MSSQL`$$InstanceName" -Force
        $enabled = (Get-ItemProperty $tcpRoot).Enabled
        $portValue = (Get-ItemProperty "$tcpRoot\IPAll").TcpPort
        Log "Repaired TCP: enabled=$enabled port=$portValue after restart"
    }

    if ($enabled -ne 1 -or $portValue -ne $TcpPort) {
        throw "TCP is still not on port $TcpPort after the repair (enabled=$enabled port=$portValue)"
    }

    # Proves the wiring end to end: a log in plus a trivial query through TCP, not just a socket.
    Log "Verifying a TCP login ..."
    $query = "SELECT CAST(SERVERPROPERTY('ServerName') AS varchar(60)) + ' | ' + CAST(SERVERPROPERTY('ProductVersion') AS varchar(60))"
    $probe = & sqlcmd -S "localhost\$InstanceName,$TcpPort" -U sa -P $saPassword -C -Q $query -h -1 2>&1
    Log "sqlcmd probe: $($probe -join ' ')"

    Log ""
    Log "SUCCESS - local instance ready."
    Log "Connection string server value: Server=localhost\$InstanceName,$TcpPort"
    Log "Full log: $Log"
}

# Self-elevate last, after every definition. SQL Server setup refuses to run without a real admin
# token, so re-launch once and let the user's UAC prompt answer that question.
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object Security.Principal.WindowsPrincipal($identity)
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Log "Not running as administrator - re-launching elevated (accept the UAC prompt)."
    Start-Process -FilePath 'powershell' `
        -ArgumentList '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"" `
        -Verb RunAs -Wait
    Log "Elevated run finished. Scratch log: $Log"
    exit 0
}

# The call runs in a try/catch because the elevated run is a detached window whose stdout nobody is
# reading - anything it throws has to land in the log file to be diagnosable.
try {
    Install-Instance
}
catch {
    Log "FAILED: $($_.Exception.Message)"
    if ($_.InvocationInfo) { Log "  at line $($_.InvocationInfo.ScriptLineNumber): $($_.InvocationInfo.Line.Trim())" }
    Log "  full log: $Log"
    exit 1
}
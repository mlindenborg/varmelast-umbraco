# Move the dev database from the Docker container onto the local Express instance. Run this after
# scripts\install-sql-express.ps1, to prove the local cutover VU-66 asks for end to end.
#
#   scripts\restore-dev-db-from-docker.ps1
#
# What it does, in order:
#   1. BACKUP DATABASE out of the running Docker container to a .bak
#   2. docker cp that .bak to the local machine
#   3. RESTORE it into the local SQLEXPRESS instance (dropping what is there first)
#   4. prints the database users / orphaned users so they can be fixed if any exist
#
# The Docker container stays running and untouched - a backup is read-only, so this is reversible.
#
# shortcut: this proves the local cutover; VU-54 and VU-55 are the stories that own the production
# shape of it (backing up the dev DB and restoring onto the EC2 instance).
#
# No secrets here: the sa password is read from the git-ignored appsettings.Local.json at runtime.

[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$ContainerName = 'varmelast-sql'
$InstanceName = 'SQLEXPRESS'
$TcpPort = 14333
$LocalDir = Join-Path $env:TEMP 'sql-server-express-media'
$BakName = 'VarmelastUmbraco.bak'

$localSettingsPath = Join-Path (Split-Path $PSScriptRoot -Parent) 'appsettings.Local.json'
$localSettings = Get-Content $localSettingsPath -Raw | ConvertFrom-Json
$dsn = $localSettings.ConnectionStrings.umbracoDbDSN
$saPassword = ($dsn -replace '.*Password=([^;]+).*', '$1')
$database = ($dsn -replace '.*Database=([^;]+).*', '$1')

function Log { param([string]$Message) Write-Host $Message }

# sqlcmd is installed by winget (Microsoft.Sqlcmd), which puts it on PATH for NEW shells only. A
# shell that predates the install has no PATH entry, so resolve it explicitly rather than failing
# with "sqlcmd is not recognized" three steps in.
$sqlCmd = (Get-Command sqlcmd -ErrorAction SilentlyContinue).Source
if (-not $sqlCmd) {
    $sqlCmd = Join-Path $env:ProgramFiles 'SqlCmd\sqlcmd.exe'
}
if (-not (Test-Path $sqlCmd)) { throw "sqlcmd not found - run: winget install --id Microsoft.Sqlcmd -e" }
Log "Using sqlcmd at $sqlCmd"

Log "Database: $database, container: $ContainerName, local instance: $InstanceName on TCP $TcpPort"

# --- 1. back up out of the container ------------------------------------------------
# The container's own sa password is the same one configured for the local instance, so one secret
# serves both sides.
$containerBak = "/var/opt/mssql/data/$BakName"
Log "Backing up $database inside the container ..."
$backup = & docker exec $ContainerName /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P $saPassword `
    -h -1 -Q "BACKUP DATABASE [$database] TO DISK='$containerBak' WITH FORMAT, INIT, NAME='$database full'" 2>&1
if ($LASTEXITCODE -ne 0) { throw "Backup failed: $backup" }
Log "$backup"

# --- 2. copy it out ----------------------------------------------------------------
$localBak = Join-Path $LocalDir $BakName
New-Item -ItemType Directory -Force -Path $LocalDir | Out-Null
Log "Copying $BakName out of the container ..."
& docker cp "${ContainerName}:$containerBak" $localBak
if (-not (Test-Path $localBak)) { throw "docker cp did not produce $localBak" }
Log "Local backup: $localBak ($([math]::Round((Get-Item $localBak).Length/1MB,1)) MB)"

# --- 3. restore it locally ---------------------------------------------------------
# Two traps the script has to handle here:
#   * go-sqlcmd rejects "localhost\SQLEXPRESS,14333" by URL-escaping the backslash, so the port form
#     "localhost,14333" is used - the instance owns that fixed port, so it is unambiguous.
#   * the .bak's internal file paths are the CONTAINER's Linux paths, so RESTORE must MOVE them to
#     the local instance's data directory or it tries to recreate /var/opt/mssql/data/...
$server = "localhost,$TcpPort"
$dataDir = Join-Path $env:ProgramFiles "Microsoft SQL Server\MSSQL16.SQLEXPRESS\MSSQL\DATA"

Log "Dropping $database if it exists ..."
# The site itself is usually connected, and a RESTORE needs exclusive access. SINGLE_USER with
# ROLLBACK_IMMEDIATE closes those sessions rather than waiting on them.
& $sqlCmd -S $server -U sa -P $saPassword -C -h -1 `
    -Q "IF DB_ID('$database') IS NOT NULL ALTER DATABASE [$database] SET SINGLE_USER WITH ROLLBACK_IMMEDIATE" 2>&1 | Out-Null

# The .bak must be readable by the SQL Server service account, which cannot read a user's temp
# folder - so the backup is staged under C:\SQLBackups with read access granted to Users.
$stagedBak = Join-Path 'C:\SQLBackups' $BakName
if ((Split-Path $localBak -Parent) -ne 'C:\SQLBackups') {
    New-Item -ItemType Directory -Force -Path 'C:\SQLBackups' | Out-Null
    Copy-Item $localBak $stagedBak -Force
    $acl = Get-Acl 'C:\SQLBackups'
    $acl.SetAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule('Users','ReadAndExecute','Allow')))
    Set-Acl 'C:\SQLBackups' $acl
}

# FILELISTONLY emits one row per file: logical name first, then the physical path, then the type
# (D/L) among later columns. The trailing "(N rows affected)" line starts with "(" so it is
# excluded by shape, and no column widths are assumed.
$fileListSql = "RESTORE FILELISTONLY FROM DISK='$stagedBak';"
# go-sqlcmd has no "-i -" (stdin) mode, so write the batch to a file and run that.
$fileListSqlPath = Join-Path $env:TEMP 'sql-restore-filelist.sql'
Set-Content -Path $fileListSqlPath -Value $fileListSql -Encoding ASCII
$fileList = & $sqlCmd -S $server -U sa -P $saPassword -C -h -1 -i $fileListSqlPath 2>$null
$rows = $fileList | Where-Object { $_ -match '^\S+\s+\S' -and $_ -notmatch '^\(|\bMsg\s+\d' }
$dataLogical = ($rows | Where-Object { ($_ -split '\s+')[2] -eq 'D' } | Select-Object -First 1 | ForEach-Object { ($_ -split '\s+')[0] })
$logLogical = ($rows | Where-Object { ($_ -split '\s+')[2] -eq 'L' } | Select-Object -First 1 | ForEach-Object { ($_ -split '\s+')[0] })
if (-not $dataLogical) {
    throw "Could not read the logical file names from the backup header. Rows were:`n$($fileList -join "`n")"
}
Log "Backup holds logical files: data=$dataLogical log=$logLogical"

$moves = "MOVE '$dataLogical' TO '$(Join-Path $dataDir ($dataLogical + '.mdf'))'"
if ($logLogical) { $moves += ", MOVE '$logLogical' TO '$(Join-Path $dataDir ($logLogical + '.ldf'))'" }

$dropAndRestore = @"
IF DB_ID('$database') IS NOT NULL DROP DATABASE [$database];
RESTORE DATABASE [$database] FROM DISK = '$stagedBak' WITH REPLACE, RECOVERY, $moves;
"@
$restore = & $sqlCmd -S $server -U sa -P $saPassword -C -h -1 -Q $dropAndRestore 2>&1
if ($LASTEXITCODE -ne 0) { throw "Restore failed: $restore" }
Log "$restore"

# --- 4. what the app will login as -------------------------------------------------
# A restored database keeps its users' SIDs; if the source had a login that the new instance lacks,
# that user is orphaned and anything reading it fails. Prove they match rather than hoping.
$orphans = & $sqlCmd -S $server -U sa -P $saPassword -C -h -1 -Q @"
SELECT su.name + ' (orphaned: ' + CASE WHEN sl.sid IS NULL THEN 'yes' ELSE 'no' END + ')'
FROM [$database].sys.database_principals su
LEFT JOIN sys.server_principals sl ON sl.sid = su.sid
WHERE su.type IN ('S','U')
"@ 2>&1
Log "Database users after restore:"
Log ($orphans -join "`n")

$probe = & $sqlCmd -S $server -U sa -P $saPassword -C -h -1 -Q "SELECT COUNT(*) FROM [$database].sys.tables;" 2>&1
Log "Table count: $($probe -join ' ')"

Log ""
Log "DONE - point appsettings.Local.json at Server=localhost\$InstanceName,$TcpPort and run the site."

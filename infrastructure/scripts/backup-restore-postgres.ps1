param(
    [Parameter(Mandatory = $true)][string]$PgBinDir,
    [Parameter(Mandatory = $true)][string]$HostName,
    [int]$Port = 5432,
    [Parameter(Mandatory = $true)][string]$Username,
    [string]$Password = "",
    [Parameter(Mandatory = $true)][string]$SourceDatabase,
    [Parameter(Mandatory = $true)][string]$RestoreDatabase,
    [Parameter(Mandatory = $true)][string]$BackupFilePath
)

$ErrorActionPreference = "Stop"
if (-not [string]::IsNullOrWhiteSpace($Password)) {
    $env:PGPASSWORD = $Password
}

$pgDump = Join-Path $PgBinDir "pg_dump.exe"
$pgRestore = Join-Path $PgBinDir "pg_restore.exe"
$psql = Join-Path $PgBinDir "psql.exe"

if (-not (Test-Path $pgDump) -or -not (Test-Path $pgRestore) -or -not (Test-Path $psql)) {
    throw "PostgreSQL CLI tools not found in $PgBinDir"
}

$swBackup = [System.Diagnostics.Stopwatch]::StartNew()
& $pgDump -h $HostName -p $Port -U $Username -F c -b -v -f $BackupFilePath $SourceDatabase
if ($LASTEXITCODE -ne 0) { throw "pg_dump failed with exit code $LASTEXITCODE" }
$swBackup.Stop()

$swRestore = [System.Diagnostics.Stopwatch]::StartNew()
& $psql -h $HostName -p $Port -U $Username -d postgres -c "DROP DATABASE IF EXISTS `"$RestoreDatabase`";"
if ($LASTEXITCODE -ne 0) { throw "DROP DATABASE failed" }
& $psql -h $HostName -p $Port -U $Username -d postgres -c "CREATE DATABASE `"$RestoreDatabase`";"
if ($LASTEXITCODE -ne 0) { throw "CREATE DATABASE failed" }

& $pgRestore -h $HostName -p $Port -U $Username -d $RestoreDatabase --no-owner --no-privileges $BackupFilePath
if ($LASTEXITCODE -ne 0) { throw "pg_restore failed with exit code $LASTEXITCODE" }
$swRestore.Stop()

Write-Output "BACKUP_MS=$($swBackup.ElapsedMilliseconds) RESTORE_MS=$($swRestore.ElapsedMilliseconds) BACKUP_BYTES=$((Get-Item $BackupFilePath).Length)"

# ============================================================
# 10-restore-local-db.ps1 - overwrite the server MES database with a
# full backup taken from the local dev database (zhou\MESSN).
# Run ON THE SERVER as Administrator:
#
#   powershell -ExecutionPolicy Bypass -File C:\mes\deploy\10-restore-local-db.ps1 -BackupFile C:\mes\deploy\MESSN_full_20261223.bak
#
# Steps:
#   1) check backup file + sqlcmd + SQL reachability + SQL major version
#   2) stop MES.API and wait until the service is Stopped AND port 7000 free
#   3) safety backup of the CURRENT server MES database to C:\MSSQL\Backup
#   4) grant NT AUTHORITY\SYSTEM sysadmin (service identity, Integrated Security)
#   5) drop MES, restore the local backup as MES (files moved to server data dir)
#   6) sanity queries on the restored data
#   7) start MES.API, wait for port, poll /api/health
#
# NOTE - KEEP THIS FILE PURE ASCII.
#   Windows PowerShell 5.1 reads a BOM-less .ps1 as ANSI. Non-ASCII characters
#   mis-decode, can swallow the end-of-line, and silently merge the NEXT code
#   line into a comment (that line then never runs).
# ============================================================
param(
    [Parameter(Mandatory = $true)][string]$BackupFile,
    [string]$SqlServer    = "localhost\SQLEXPRESS",
    [string]$DbName       = "MES",
    [string]$MesRoot      = "C:\mes",
    [string]$ServiceName  = "MES.API",
    [string]$Nssm         = "C:\mes\tools\nssm\nssm.exe",
    [int]   $ApiPort      = 7000,
    [string]$SqlDataDir   = "C:\MSSQL\DATA",
    [string]$SqlBackupDir = "C:\MSSQL\Backup"
)

$ErrorActionPreference = "Stop"

function Step([string]$m) { Write-Host ("== " + $m) -ForegroundColor Cyan }
function Fail([string]$m) {
    Write-Host ("[FAIL] " + $m) -ForegroundColor Red
    exit 1
}

function Resolve-SqlCmd {
    $c = Get-Command sqlcmd.exe -ErrorAction SilentlyContinue
    if ($c) { return $c.Source }
    foreach ($v in @("160", "150")) {
        foreach ($p in @("C:\Program Files\Microsoft SQL Server\$v\Tools\Binn\SQLCMD.EXE",
                         "C:\Program Files\Microsoft SQL Server\Client SDK\ODBC\170\Tools\Binn\SQLCMD.EXE")) {
            if (Test-Path $p) { return $p }
        }
    }
    return $null
}

# ---------- 1) preflight ----------
Step "1/7 Checking backup file and SQL Server"
if (-not (Test-Path $BackupFile)) { Fail ("backup not found: " + $BackupFile) }
$item = Get-Item $BackupFile
Write-Host ("   " + $item.FullName)
Write-Host ("   " + [math]::Round($item.Length / 1MB, 1) + " MB, modified " + $item.LastWriteTime)

$sqlcmd = Resolve-SqlCmd
if (-not $sqlcmd) { Fail "sqlcmd not found on this server" }
Write-Host ("   sqlcmd: " + $sqlcmd)

& $sqlcmd -S $SqlServer -E -b -d master -Q "SELECT 1" | Out-Null
if ($LASTEXITCODE -ne 0) { Fail ("cannot connect to SQL instance " + $SqlServer + " with Windows auth") }

$verLines = & $sqlcmd -S $SqlServer -E -b -d master -h -1 -W -Q "SET NOCOUNT ON; SELECT CAST(SERVERPROPERTY('ProductVersion') AS varchar(50));"
$verLine = $verLines | Where-Object { $_ -and ([string]$_).Trim() -ne "" } | Select-Object -First 1
$ver = ([string]$verLine).Trim()
$major = 0
[void][int]::TryParse(($ver -split '\.')[0], [ref]$major)
Write-Host ("   SQL Server version: " + $ver)
if ($major -lt 16) {
    Fail ("server SQL Server major version " + $major + " is older than 16 (2022); a 2022 backup cannot be restored here")
}

# ---------- 2) stop API ----------
Step ("2/7 Stopping " + $ServiceName)
if (Test-Path $Nssm) { & $Nssm stop $ServiceName | Out-Null }
else { Stop-Service $ServiceName -Force -ErrorAction SilentlyContinue }

# 'nssm stop' returns immediately; must wait until Stopped AND port released
$ready = $false
for ($i = 0; $i -lt 30; $i++) {
    Start-Sleep -Seconds 1
    $svc  = Get-Service $ServiceName -ErrorAction SilentlyContinue
    $busy = Get-NetTCPConnection -LocalPort $ApiPort -State Listen -ErrorAction SilentlyContinue
    if ($svc -and $svc.Status -eq "Stopped" -and -not $busy) { $ready = $true; break }
}
if (-not $ready) { Fail ($ServiceName + " did not stop / port " + $ApiPort + " still busy after 30s - nothing changed") }
Write-Host "   stopped, port released"

# ---------- 3) safety backup of current server DB ----------
Step "3/7 Backing up CURRENT server database"
New-Item -ItemType Directory -Force -Path $SqlBackupDir | Out-Null
$stamp  = Get-Date -Format "yyyyMMdd_HHmmss"
$oldBak = Join-Path $SqlBackupDir ("MES_before_restore_" + $stamp + ".bak")
$bakSql = "BACKUP DATABASE [" + $DbName + "] TO DISK = N'" + $oldBak + "' WITH INIT, COPY_ONLY, CHECKSUM"
& $sqlcmd -S $SqlServer -E -b -d master -Q $bakSql | Out-Null
if ($LASTEXITCODE -ne 0) { Fail ("safety backup of current " + $DbName + " failed - aborted before any change") }
Write-Host ("   current DB backed up to: " + $oldBak)

# ---------- 4) service identity gets sysadmin (Integrated Security) ----------
Step "4/7 Ensuring NT AUTHORITY\SYSTEM is sysadmin"
& $sqlcmd -S $SqlServer -E -b -d master -Q "IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name = N'NT AUTHORITY\SYSTEM') CREATE LOGIN [NT AUTHORITY\SYSTEM] FROM WINDOWS; ALTER SERVER ROLE sysadmin ADD MEMBER [NT AUTHORITY\SYSTEM];"
if ($LASTEXITCODE -ne 0) { Fail "grant sysadmin failed" }
Write-Host "   ok"

# ---------- 5) drop old DB + restore local backup ----------
Step "5/7 Dropping old DB and restoring local backup"

# reuse the current server data directory (fallback: SqlDataDir)
$dataDir = $SqlDataDir
$logDir  = $SqlDataDir
$curData = & $sqlcmd -S $SqlServer -E -b -d master -h -1 -W -Q "SET NOCOUNT ON; SELECT physical_name FROM sys.master_files WHERE database_id = DB_ID(N'$DbName') AND type = 0;"
$curDataLine = $curData | Where-Object { $_ -and ([string]$_).Trim() -ne "" } | Select-Object -First 1
if ($curDataLine) { $dataDir = Split-Path -Parent ([string]$curDataLine).Trim() }
$curLog = & $sqlcmd -S $SqlServer -E -b -d master -h -1 -W -Q "SET NOCOUNT ON; SELECT physical_name FROM sys.master_files WHERE database_id = DB_ID(N'$DbName') AND type = 1;"
$curLogLine = $curLog | Where-Object { $_ -and ([string]$_).Trim() -ne "" } | Select-Object -First 1
if ($curLogLine) { $logDir = Split-Path -Parent ([string]$curLogLine).Trim() }
Write-Host ("   data dir: " + $dataDir)
Write-Host ("   log  dir: " + $logDir)
New-Item -ItemType Directory -Force -Path $dataDir | Out-Null
New-Item -ItemType Directory -Force -Path $logDir  | Out-Null

$rows = & $sqlcmd -S $SqlServer -E -b -d master -h -1 -s "|" -Q "RESTORE FILELISTONLY FROM DISK = N'$BackupFile'"
if ($LASTEXITCODE -ne 0) { Fail "failed to read file list from the uploaded backup" }
$moves = @()
$dataCount = 0
$logCount = 0
foreach ($line in $rows) {
    $line = ([string]$line).Trim()
    if ($line -eq "") { continue }
    $f = $line -split '\|'
    if ($f.Count -lt 3) { continue }
    $logical = $f[0].Trim()
    $type    = $f[2].Trim()
    if ($type -eq 'D') {
        $dataCount++
        $target = if ($dataCount -eq 1) { Join-Path $dataDir ($DbName + ".mdf") } else { Join-Path $dataDir ($DbName + "_" + $dataCount + ".ndf") }
        $moves += "MOVE N'$logical' TO N'$target'"
        Write-Host ("   data file: " + $logical + " -> " + $target)
    } elseif ($type -eq 'L') {
        $logCount++
        $target = if ($logCount -eq 1) { Join-Path $logDir ($DbName + "_log.ldf") } else { Join-Path $logDir ($DbName + "_log_" + $logCount + ".ldf") }
        $moves += "MOVE N'$logical' TO N'$target'"
        Write-Host ("   log  file: " + $logical + " -> " + $target)
    }
}
if ($moves.Count -eq 0) { Fail "no data/log file entries parsed from backup" }

$dropSql = "IF DB_ID(N'$DbName') IS NOT NULL BEGIN ALTER DATABASE [$DbName] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [$DbName]; END"
& $sqlcmd -S $SqlServer -E -b -d master -Q $dropSql
if ($LASTEXITCODE -ne 0) { Fail ("failed to drop existing " + $DbName + " - restore aborted; previous DB backup: " + $oldBak) }

$restoreSql = "RESTORE DATABASE [$DbName] FROM DISK = N'$BackupFile' WITH " + ($moves -join ", ") + ", REPLACE, RECOVERY, STATS=25"
& $sqlcmd -S $SqlServer -E -b -d master -Q $restoreSql | Out-Null
if ($LASTEXITCODE -ne 0) { Fail ("RESTORE failed - previous DB backup: " + $oldBak) }
& $sqlcmd -S $SqlServer -E -b -d master -Q "IF EXISTS (SELECT 1 FROM sys.databases WHERE name = N'$DbName' AND state_desc <> 'ONLINE') ALTER DATABASE [$DbName] SET ONLINE;" | Out-Null
Write-Host "   restored ok"

# ---------- 6) sanity queries ----------
Step "6/7 Verifying restored data"
$checkSql = @'
SET NOCOUNT ON;
SELECT GETDATE() AS ServerNow;
SELECT COUNT(*) AS TableCount FROM sys.tables;
SELECT COUNT(*) AS FirstInspectionRows FROM ColdRollDrawFirstInspection;
SELECT TOP 3 Id, InspectionTime, EquipmentNo, DataSource FROM ColdRollDrawFirstInspection ORDER BY InspectionTime DESC;
SELECT COUNT(*) AS ScanColdRollDrawProdRows FROM ProductionRecord WHERE DataSource = 'SCAN' AND SectionName IN ('ColdRolling','ColdDraw');
SELECT TOP 3 Id, CreatedTime, EquipmentName, SectionName, DataSource FROM ProductionRecord WHERE DataSource = 'SCAN' AND SectionName IN ('ColdRolling','ColdDraw') ORDER BY CreatedTime DESC;
SELECT COUNT(*) AS ColdRollDrawEquip FROM Equipment WHERE RelatedSection LIKE '%ColdRolling%' OR RelatedSection LIKE '%ColdDraw%';
SELECT ParamKey, ParamValue FROM ConfigParameters WHERE ParamKey = 'ScanActiveWindowHours';
'@
& $sqlcmd -S $SqlServer -E -b -d $DbName -W -s "|" -Q $checkSql
if ($LASTEXITCODE -ne 0) { Write-Host "[WARN] verification queries failed - check manually" -ForegroundColor Yellow }

# ---------- 7) start + health ----------
Step ("7/7 Starting " + $ServiceName)
if (Test-Path $Nssm) { & $Nssm start $ServiceName | Out-Null }
else { Start-Service $ServiceName }

$up = $false
for ($i = 0; $i -lt 60; $i++) {
    Start-Sleep -Seconds 1
    if (Get-NetTCPConnection -LocalPort $ApiPort -State Listen -ErrorAction SilentlyContinue) { $up = $true; break }
}
if (-not $up) {
    Write-Host ("[FAIL] port " + $ApiPort + " not listening after 60s - check C:\mes\logs\api.err.log") -ForegroundColor Red
    Write-Host ("       previous DB backup: " + $oldBak) -ForegroundColor Yellow
    exit 1
}
Write-Host ("   listening on 127.0.0.1:" + $ApiPort)

try {
    $h = Invoke-WebRequest -Uri ("http://127.0.0.1:" + $ApiPort + "/api/health") -UseBasicParsing -TimeoutSec 30
    Write-Host ("   health HTTP " + [int]$h.StatusCode + " " + $h.Content)
} catch {
    Write-Host ("   [WARN] health probe failed: " + $_.Exception.Message) -ForegroundColor Yellow
}

Write-Host ""
Write-Host "[OK] server database replaced with local backup" -ForegroundColor Green
Write-Host ("     restored from: " + $BackupFile)
Write-Host ("     previous server DB backup: " + $oldBak)
Get-Service $ServiceName

# ============================================================
# 11-clean-api-logs.ps1 - Clean NSSM API stdout/stderr logs when they exceed a size threshold.
#
# Run ON THE SERVER as Administrator:
#   Manual check/clean:
#     powershell -ExecutionPolicy Bypass -File C:\mes\deploy\11-clean-api-logs.ps1
#   Force clean even when below threshold:
#     powershell -ExecutionPolicy Bypass -File C:\mes\deploy\11-clean-api-logs.ps1 -Force
#   Register weekly scheduled task (Sunday 03:00, runs as SYSTEM):
#     powershell -ExecutionPolicy Bypass -File C:\mes\deploy\11-clean-api-logs.ps1 -RegisterTask
#
# What it does:
#   1) check C:\mes\logs\api.out.log and api.err.log sizes; exit early if none exceed ThresholdMB
#   2) stop MES.API and wait until service Stopped AND port 7000 released
#   3) move non-empty oversized logs to C:\mes\logs\archive\api.out-<stamp>.log / api.err-<stamp>.log
#   4) keep only the newest KeepArchives files per log type (older ones are deleted)
#   5) start MES.API, wait for port + /api/health probe
#   6) append one line to C:\mes\logs\cleanup-task.log
#
# NOTE - KEEP THIS FILE PURE ASCII.
#   Windows PowerShell 5.1 reads a BOM-less .ps1 as ANSI. Non-ASCII characters
#   mis-decode, can swallow the end-of-line, and silently merge the NEXT code
#   line into a comment (that line then never runs).
# ============================================================
param(
    [int]    $ThresholdMB  = 50,
    [int]    $KeepArchives = 4,
    [switch] $Force,
    [switch] $RegisterTask,
    [int]    $ApiPort      = 7000
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "00-params.ps1")

$logDir   = $LogsDir
$archDir  = Join-Path $logDir "archive"
$runLog   = Join-Path $logDir "cleanup-task.log"
$svcName  = $ApiServiceName
$healthUrl = $ApiBindUrl.TrimEnd("/") + "/api/health"

function Write-RunLog([string]$line) {
    try {
        if (-not (Test-Path $logDir)) { New-Item -ItemType Directory -Force -Path $logDir | Out-Null }
        $stamp = Get-Date -Format "yyyy-MM-dd HH:mm:ss"
        Add-Content -Path $runLog -Value ("[" + $stamp + "] " + $line) -Encoding ASCII
    } catch { }
}

function Step([string]$m) { Write-Host ("== " + $m) -ForegroundColor Cyan }
function Fail([string]$m) {
    Write-Host ("[FAIL] " + $m) -ForegroundColor Red
    Write-RunLog ("FAIL: " + $m)
    exit 1
}

# ---------- optional: register weekly scheduled task ----------
if ($RegisterTask) {
    Step "Registering scheduled task MES_CleanApiLogs (weekly Sunday 03:00)"
    $scriptPath = $PSCommandPath
    $arg = '-NoProfile -ExecutionPolicy Bypass -File "' + $scriptPath + '" -ThresholdMB ' + $ThresholdMB + ' -KeepArchives ' + $KeepArchives
    $action   = New-ScheduledTaskAction -Execute "powershell.exe" -Argument $arg
    $trigger  = New-ScheduledTaskTrigger -Weekly -DaysOfWeek Sunday -At "03:00"
    $settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -ExecutionTimeLimit (New-TimeSpan -Minutes 30) -MultipleInstances IgnoreNew
    Register-ScheduledTask -TaskName "MES_CleanApiLogs" -Action $action -Trigger $trigger -Settings $settings -RunLevel Highest -User "SYSTEM" -Force | Out-Null
    Write-Host ("[OK] Task 'MES_CleanApiLogs' registered: weekly Sunday 03:00, threshold " + $ThresholdMB + " MB, keep " + $KeepArchives + " archives") -ForegroundColor Green
    Write-Host ("     script: " + $scriptPath)
    Write-Host "     (Requires 00-params.ps1 to stay next to this script in the same folder.)"
    exit 0
}

# ---------- 1) check sizes ----------
Step "1/5 Checking log sizes in $logDir"
if (-not (Test-Path $logDir)) { New-Item -ItemType Directory -Force -Path $logDir | Out-Null }
if (-not (Test-Path $archDir)) { New-Item -ItemType Directory -Force -Path $archDir | Out-Null }

$logFiles = @(
    (Join-Path $logDir "api.out.log"),
    (Join-Path $logDir "api.err.log")
)

$thresholdBytes = [int64]$ThresholdMB * 1MB
$toClean = @()
foreach ($f in $logFiles) {
    if (-not (Test-Path $f)) { continue }
    $len = (Get-Item $f).Length
    $mb  = [math]::Round($len / 1MB, 2)
    if ($Force -or $len -gt $thresholdBytes) {
        $toClean += $f
        Write-Host ("   " + $f + "  " + $mb + " MB  -> WILL CLEAN")
    } else {
        Write-Host ("   " + $f + "  " + $mb + " MB  -> below threshold (" + $ThresholdMB + " MB), skip")
    }
}

if ($toClean.Count -eq 0) {
    Write-Host "   nothing to clean."
    Write-RunLog ("SKIP: no log exceeds " + $ThresholdMB + " MB")
    exit 0
}

# ---------- 2) stop service ----------
Step ("2/5 Stopping " + $svcName)
$stopped = $false
$cleanOk = $true
try {
    if (Test-Path $NssmExe) { & $NssmExe stop $svcName | Out-Null }
    else { Stop-Service $svcName -Force -ErrorAction SilentlyContinue }

    # 'nssm stop' returns immediately; wait for Stopped + port release before moving files.
    for ($i = 0; $i -lt 30; $i++) {
        Start-Sleep -Seconds 1
        $svc  = Get-Service $svcName -ErrorAction SilentlyContinue
        $busy = Get-NetTCPConnection -LocalPort $ApiPort -State Listen -ErrorAction SilentlyContinue
        if ($svc -and $svc.Status -eq "Stopped" -and -not $busy) { $stopped = $true; break }
    }
    if (-not $stopped) {
        throw ($svcName + " did not stop / port " + $ApiPort + " still busy after 30s - no files changed")
    }
    Write-Host "   stopped, port released"

    # ---------- 3) move + 4) prune ----------
    Step "3/5 Archiving oversized logs"
    $stamp = Get-Date -Format "yyyyMMdd_HHmmss"
    foreach ($f in $toClean) {
        $info = Get-Item $f
        if ($info.Length -eq 0) {
            Write-Host ("   " + $f + " is empty, skip")
            continue
        }
        $base = [System.IO.Path]::GetFileNameWithoutExtension($f)   # api.out / api.err
        $dst  = Join-Path $archDir ($base + "-" + $stamp + ".log")
        Move-Item -Path $f -Destination $dst -Force
        Write-Host ("   moved " + $f + " -> " + $dst + " (" + [math]::Round($info.Length / 1MB, 2) + " MB)")
    }

    Step ("4/5 Pruning old archives (keep newest " + $KeepArchives + " per log type)")
    $types = @("api.out", "api.err")
    foreach ($t in $types) {
        $pattern = $t + "-*.log"
        $all = @(Get-ChildItem -Path $archDir -Filter $pattern -ErrorAction SilentlyContinue | Sort-Object Name -Descending)
        if ($KeepArchives -lt 0) { $KeepArchives = 0 }
        if ($all.Count -gt $KeepArchives) {
            $drop = $all | Select-Object -Skip $KeepArchives
            foreach ($d in $drop) {
                Remove-Item -Path $d.FullName -Force -ErrorAction SilentlyContinue
                Write-Host ("   deleted old archive " + $d.Name)
            }
        }
    }
}
catch {
    $cleanOk = $false
    Write-Host ("[FAIL] " + $_.Exception.Message) -ForegroundColor Red
    Write-RunLog ("FAIL: " + $_.Exception.Message)
}

# ---------- 5) start service (always, even after a failure) ----------
Step ("5/5 Starting " + $svcName)
if (Test-Path $NssmExe) { & $NssmExe start $svcName | Out-Null }
else { Start-Service $svcName -ErrorAction SilentlyContinue }

$up = $false
for ($i = 0; $i -lt 60; $i++) {
    Start-Sleep -Seconds 1
    if (Get-NetTCPConnection -LocalPort $ApiPort -State Listen -ErrorAction SilentlyContinue) { $up = $true; break }
}

if (-not $up) {
    Write-Host ("[FAIL] port " + $ApiPort + " not listening after 60s") -ForegroundColor Red
    Write-RunLog ("FAIL: service did not listen on port " + $ApiPort + " after 60s")
    exit 1
}
if (-not $cleanOk) {
    Write-Host ("[FAIL] cleanup did not complete - service restarted, see messages above") -ForegroundColor Red
    exit 1
}
Write-Host ("   listening on 127.0.0.1:" + $ApiPort)

try {
    $h = Invoke-WebRequest -Uri $healthUrl -UseBasicParsing -TimeoutSec 30
    Write-Host ("   health HTTP " + [int]$h.StatusCode + " " + $h.Content)
} catch {
    Write-Host ("   [WARN] health probe failed: " + $_.Exception.Message) -ForegroundColor Yellow
}

Write-RunLog ("OK: cleaned " + $toClean.Count + " log(s), threshold " + $ThresholdMB + " MB, keep " + $KeepArchives + " archive(s)")
Write-Host ""
Write-Host "[OK] log cleanup finished" -ForegroundColor Green
Write-Host ("     archive dir: " + $archDir)
Write-Host ("     run log:     " + $runLog)

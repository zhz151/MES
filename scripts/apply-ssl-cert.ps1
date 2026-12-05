# ============================================================
# apply-ssl-cert.ps1
# Apply a renewed SSL certificate to the MES nginx on Windows.
#
# Run on the SERVER, as Administrator:
#     powershell -ExecutionPolicy Bypass -File .\apply-ssl-cert.ps1
#
# Flow:
#   1. read ssl_certificate / ssl_certificate_key from nginx.conf
#   2. print the REAL validity + SHA256 of the cert currently on disk
#      (catches "replaced the wrong file" / "still the old cert")
#   3. run nginx -t (catches crt/key mismatch)
#   4. restart the nginx service   <-- REQUIRED on this box
#   5. wait until port 443 is listening again
#
# Why restart and not "nginx -s reload":
#   on this server reload fails with
#   OpenEvent("Global\ngx_reload_xxxx") failed (5: Access is denied)
#   and silently keeps serving the OLD certificate.
#
# IMPORTANT: keep this file PURE ASCII (no BOM, CRLF line endings).
#   PowerShell 5.1 reads a non-BOM .ps1 as ANSI; non-ASCII comments
#   can swallow the following line and that code then never runs.
# ============================================================
param(
    [string]$NginxDir    = "C:\mes\nginx",
    [string]$ServiceName = "nginx",
    [string]$Domain      = "zhz.js.cn",
    [switch]$SkipRestart
)

$ErrorActionPreference = "Stop"

function Fail([string]$msg) {
    Write-Host "[FATAL] $msg" -ForegroundColor Red
    exit 1
}

# ---- must be Administrator (needed to restart the service) ----
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) { Fail "Run this script as Administrator." }

$NginxExe = Join-Path $NginxDir "nginx.exe"
$Conf     = Join-Path $NginxDir "conf\nginx.conf"

if (-not (Test-Path $NginxExe)) { Fail "nginx not found: $NginxExe" }
if (-not (Test-Path $Conf))     { Fail "nginx.conf not found: $Conf" }

# ---- resolve cert/key paths exactly as nginx.conf references them ----
$certMatch = Select-String -Path $Conf -Pattern '^\s*ssl_certificate\s+(.+?);'     | Select-Object -First 1
$keyMatch  = Select-String -Path $Conf -Pattern '^\s*ssl_certificate_key\s+(.+?);' | Select-Object -First 1
if (-not $certMatch -or -not $keyMatch) { Fail "ssl_certificate / ssl_certificate_key not found in $Conf" }

$CertPath = $certMatch.Matches[0].Groups[1].Value.Trim().Replace('/', '\')
$KeyPath  = $keyMatch.Matches[0].Groups[1].Value.Trim().Replace('/', '\')
if (-not [System.IO.Path]::IsPathRooted($CertPath)) { $CertPath = Join-Path $NginxDir $CertPath }
if (-not [System.IO.Path]::IsPathRooted($KeyPath))  { $KeyPath  = Join-Path $NginxDir $KeyPath }

Write-Host "config : $Conf"
Write-Host "cert   : $CertPath"
Write-Host "key    : $KeyPath"

foreach ($p in @($CertPath, $KeyPath)) {
    if (-not (Test-Path $p)) { Fail "missing file: $p" }
    $f = Get-Item $p
    Write-Host ("         {0}  {1} bytes  {2}" -f $f.Name, $f.Length, $f.LastWriteTime)
}

# ---- show the REAL validity of the cert on disk ----
try {
    $cert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($CertPath)
    Write-Host ("notBefore : {0} UTC" -f $cert.NotBefore.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss"))
    Write-Host ("notAfter  : {0} UTC" -f $cert.NotAfter.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss"))
    Write-Host ("sha256    : {0}" -f $cert.GetCertHashString('SHA256'))

    $now = (Get-Date).ToUniversalTime()
    if ($cert.NotBefore.ToUniversalTime() -gt $now) {
        Fail "certificate is not valid yet (notBefore is in the future). Check the system clock and the file."
    }
    if ($cert.NotAfter.ToUniversalTime() -lt $now) {
        Fail "certificate on disk is ALREADY EXPIRED. Replace crt AND key first."
    }
} catch {
    Write-Host "[WARN] cannot parse certificate file: $($_.Exception.Message)" -ForegroundColor Yellow
}

# ---- nginx config test ----
Push-Location $NginxDir
try {
    & $NginxExe -t -p "$NginxDir\"
    if ($LASTEXITCODE -ne 0) {
        Fail "nginx -t failed. Nothing applied; nginx keeps serving the OLD certificate."
    }
} finally { Pop-Location }
Write-Host "[OK] nginx -t passed" -ForegroundColor Green

if ($SkipRestart) {
    Write-Host "[SKIP] -SkipRestart set; nginx NOT restarted. Browsers still see the old cert." -ForegroundColor Yellow
    exit 0
}

# ---- restart the service (reload is broken on this box) ----
$svc = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if (-not $svc) { Fail "Windows service '$ServiceName' not found." }

Write-Host "restarting service '$ServiceName' ..."
Restart-Service -Name $ServiceName -Force -ErrorAction Stop

# ---- wait until port 443 is listening again ----
$deadline  = (Get-Date).AddSeconds(30)
$listening = $false
while ((Get-Date) -lt $deadline) {
    Start-Sleep -Milliseconds 500
    if (Get-NetTCPConnection -LocalPort 443 -State Listen -ErrorAction SilentlyContinue) {
        $listening = $true
        break
    }
}

if (-not $listening) {
    Write-Host "[FATAL] port 443 is not listening after 30s." -ForegroundColor Red
    Write-Host "        check: $NginxDir\logs\error.log" -ForegroundColor Yellow
    exit 1
}

$svc = Get-Service -Name $ServiceName
Write-Host ("[OK] service '{0}' is {1}; new certificate is live." -f $ServiceName, $svc.Status) -ForegroundColor Green
Write-Host "     Verify : openssl s_client -connect $Domain:443 -servername $Domain"
Write-Host "     Browser: use an incognito window; an old tab may still show the error."

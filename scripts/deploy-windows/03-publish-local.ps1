# ============================================================
# 03-publish-local.ps1 - Run on the DEV machine (has .NET SDK)
#   1) dotnet publish MES.Api + MES.Blazor (Release)
#   2) rewrite published Blazor appsettings.json ApiSettings:BaseUrl to "" (same-origin /api)
#   3) zip both into a single file and print the path to upload
# ============================================================
param(
    [string]$OutZip = ""   # optional custom zip output path
)
$ErrorActionPreference = "Stop"

# locate repo root = two levels above this script
$root = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
Set-Location $root

$pubApi  = Join-Path $root "publish\api"
$pubBlz  = Join-Path $root "publish\blazor"

Write-Host "=== 1/3 Publishing MES.Api ===" -ForegroundColor Cyan
dotnet publish "$root\MES.Api\MES.Api.csproj"    -c Release -o $pubApi   --nologo
if ($LASTEXITCODE -ne 0) { throw "MES.Api publish failed" }

Write-Host "=== 2/3 Publishing MES.Blazor ===" -ForegroundColor Cyan
dotnet publish "$root\MES.Blazor\MES.Blazor.csproj" -c Release -o $pubBlz --nologo
if ($LASTEXITCODE -ne 0) { throw "MES.Blazor publish failed" }

# rewrite BaseUrl to ""  (published file at publish/blazor/wwwroot/appsettings.json)
$appJson = Join-Path $pubBlz "wwwroot\appsettings.json"
if (-not (Test-Path $appJson)) { throw "published appsettings.json not found: $appJson" }
$json = Get-Content $appJson -Raw | ConvertFrom-Json
$json.ApiSettings.BaseUrl = ""
# Write UTF-8 WITHOUT BOM: on Windows PowerShell 5.1 'Set-Content -Encoding UTF8' emits a BOM,
# which makes the Blazor WASM config reader (builder.Configuration) fail to parse the file.
# NOTE: keep this script ASCII-only - PS 5.1 reads a BOM-less .ps1 as ANSI, so non-ASCII
# characters here would be mis-decoded and can swallow line breaks, silently skipping lines.
[System.IO.File]::WriteAllText($appJson, ($json | ConvertTo-Json -Depth 5), (New-Object System.Text.UTF8Encoding($false)))
Write-Host "    BaseUrl rewritten to '' (same-origin /api) at $appJson"

# sanity 1: no BOM in the rewritten file
$head = [System.IO.File]::ReadAllBytes($appJson)[0..2] -join ','
if ($head -eq "239,187,191") { throw "published appsettings.json contains UTF-8 BOM (head=$head)" }
# sanity 2: the rewrite really landed (catches a silently skipped line)
$verify = (Get-Content $appJson -Raw | ConvertFrom-Json).ApiSettings.BaseUrl
if ($verify) { throw "BaseUrl rewrite did not take effect (still '$verify')" }
Write-Host "    appsettings.json verified: head=$head, BaseUrl is empty"

# sanity: blazor publish contains PWA files
foreach ($f in @("index.html","manifest.json","_framework\blazor.webassembly.js")) {
    if (-not (Test-Path (Join-Path $pubBlz "wwwroot\$f"))) {
        Write-Host "    [WARN] missing PWA asset in publish: $f" -ForegroundColor Yellow
    }
}

Write-Host "=== 3/3 Packaging ===" -ForegroundColor Cyan
$publishDir = Join-Path $root "publish"
if (-not (Test-Path $publishDir)) { New-Item -ItemType Directory -Force -Path $publishDir | Out-Null }
if (-not $OutZip) { $OutZip = Join-Path $publishDir ("mes-deploy-{0:yyyyMMdd_HHmm}.zip" -f (Get-Date)) }
if (Test-Path $OutZip) { Remove-Item $OutZip -Force }

# Stage zip so top-level folders are:  api\  and  web\  (web = blazor wwwroot content)
$stage = Join-Path $root "publish\_stage"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force -Path "$stage\api", "$stage\web" | Out-Null
Copy-Item -Path "$pubApi\*"   -Destination "$stage\api" -Recurse
Copy-Item -Path "$pubBlz\wwwroot\*" -Destination "$stage\web" -Recurse
Push-Location $stage
try {
    Compress-Archive -Path "api", "web" -DestinationPath $OutZip -CompressionLevel Optimal
} finally { Pop-Location }
Remove-Item $stage -Recurse -Force

Write-Host "[OK] package created:" -ForegroundColor Green
Write-Host "    $OutZip"
Write-Host ""
Write-Host "Upload it to the server (RDP copy or pscp), then on the server unzip directly to C:\mes\ :"
Write-Host "    api\  -> C:\mes\api     (MES.Api.dll sits in C:\mes\api\)"
Write-Host "    web\  -> C:\mes\web     (index.html sits in C:\mes\web\)"
Write-Host "Then run 04-setup-api.ps1 on the server."

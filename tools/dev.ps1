# Fast dev loop on Jerry's laptop (2026-12-27): build from this checkout and restart MaiFigure from the
# build output, with no push, upload or download. Settings, lines and the log stay in %APPDATA%\MaiFigure.
#   powershell -ExecutionPolicy Bypass -File tools\dev.ps1          build + restart the dev build
#   powershell -ExecutionPolicy Bypass -File tools\dev.ps1 -Back    go back to the installed app
# The dev build shows as e.g. v2.1.0-dev.1227.1915 in Settings and About ("Build <commit>", "+edits" when not committed yet).
param([switch]$Back)
$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
$installed = Join-Path $env:LOCALAPPDATA "MaiFigure\app\MaiFigure.exe"
$t0 = Get-Date

function Stop-Mai {
    Get-Process MaiFigure -ErrorAction SilentlyContinue | ForEach-Object { $_.CloseMainWindow() | Out-Null; Stop-Process -Id $_.Id -Force -ErrorAction SilentlyContinue }
    Start-Sleep -Milliseconds 300
}

if ($Back) {
    Stop-Mai
    Start-Process $installed
    Write-Host "Back on the installed app: $installed"
    exit 0
}

$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"; $env:DOTNET_NOLOGO = "1"
$stamp = Get-Date -Format "MMdd.HHmm"
$commit = (git -C $repo rev-parse --short HEAD).Trim()
if (git -C $repo status --porcelain) { $commit += "-dirty" }
# Two output folders, used in turn: the build never has to overwrite the exe that is running right now.
$running = @(Get-Process MaiFigure -ErrorAction SilentlyContinue | ForEach-Object { $_.Path })
$slot = "a"
if ($running -contains (Join-Path $repo "dev-out\a\MaiFigure.exe")) { $slot = "b" }
$outDir = Join-Path $repo "dev-out\$slot"
dotnet build "$repo\src\MaiFigure" -c Release -v quiet -nologo -o $outDir "-p:VersionSuffix=dev.$stamp" "-p:SourceRevisionId=$commit"
if ($LASTEXITCODE -ne 0) { Write-Host "BUILD FAILED, the running app was left alone"; exit 1 }
$exe = Join-Path $outDir "MaiFigure.exe"
Stop-Mai
Start-Process $exe
$secs = [int]((Get-Date) - $t0).TotalSeconds
Write-Host "Running v$((Get-Item $exe).VersionInfo.ProductVersion) from $exe ($secs s)"

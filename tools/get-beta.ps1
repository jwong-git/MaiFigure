# Gets the newest MaiFigure build from a branch (default: beta) and puts it in
# %LOCALAPPDATA%\MaiFigure\app, replacing the old exe. Then starts it.
#
# One-time setup:  winget install GitHub.cli   then   gh auth login
# Run it:          right-click get-beta.ps1 > Run with PowerShell
#            or:   powershell -ExecutionPolicy Bypass -File get-beta.ps1 [-Branch main] [-Flavor small]
#
# Your settings and lines (%APPDATA%\MaiFigure) are not touched.
param(
  [string]$Branch = "beta",
  [ValidateSet("standalone", "small")] [string]$Flavor = "standalone",
  [string]$Repo = "jwong-git/MaiFigure"
)
$ErrorActionPreference = "Stop"
# gh prints UTF-8; without this, Windows PowerShell misreads titles with "…" or emoji and the JSON fails.
[Console]::OutputEncoding = [Text.Encoding]::UTF8
if (-not (Get-Command gh -ErrorAction SilentlyContinue)) {
  throw "GitHub CLI (gh) is not installed. Run: winget install GitHub.cli   then: gh auth login"
}

# Newest successful run on the branch.
$run = gh run list -R $Repo --branch $Branch --workflow build.yml --status success --limit 1 --json databaseId,headSha,displayTitle | ConvertFrom-Json
if (-not $run) { throw "No successful build on '$Branch' yet." }
$run = $run[0]
Write-Host "Newest $Branch build: $($run.displayTitle) ($($run.headSha.Substring(0,7)))"

$dest = Join-Path $env:LOCALAPPDATA "MaiFigure\app"
$tmp = Join-Path $env:TEMP "maifigure-download"
Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
gh run download $run.databaseId -R $Repo -n "MaiFigure-$Flavor" -D $tmp

# Close the running ghost (if any), swap the exe, start the new one.
Get-Process MaiFigure -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500
New-Item -ItemType Directory -Force $dest | Out-Null
Copy-Item (Join-Path $tmp "MaiFigure.exe") (Join-Path $dest "MaiFigure.exe") -Force
Remove-Item $tmp -Recurse -Force
Start-Process (Join-Path $dest "MaiFigure.exe")
Write-Host "Installed to $dest and started. Run this again whenever there's a new build."

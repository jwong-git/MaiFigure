# Not run by CI (Jerry: too slow). Run by hand on Windows when a leak is suspected.
# Runs MaiFigure with --soak (settings window and skins switching every 15 s) and samples its
# memory and GDI/USER objects once a minute. A leak shows as a line that keeps rising.
# Usage: soak.ps1 -Exe path\MaiFigure.exe [-Minutes 8]
param([string]$Exe, [int]$Minutes = 8)
Add-Type -Namespace W -Name U -MemberDefinition '[DllImport("user32.dll")] public static extern uint GetGuiResources(System.IntPtr h, uint flags);'
# The test costume goes in as a user skin, so loading from the skins folder is tested too.
$skins = Join-Path $env:APPDATA "MaiFigure\skins"
New-Item -ItemType Directory -Force $skins | Out-Null
Copy-Item -Recurse -Force tests/skins/red-scarf $skins
$p = Start-Process -FilePath $Exe -ArgumentList "--soak" -PassThru
$rows = @()
for ($m = 1; $m -le $Minutes; $m++) {
  Start-Sleep -Seconds 60
  $p.Refresh()
  if ($p.HasExited) { Write-Output "::warning title=Soak::exited early with code $($p.ExitCode)"; exit 0 }
  $perf = Get-CimInstance Win32_PerfFormattedData_PerfProc_Process | Where-Object { $_.IDProcess -eq $p.Id }
  $pws = [math]::Round($perf.WorkingSetPrivate / 1MB, 1)
  $commit = [math]::Round($p.PrivateMemorySize64 / 1MB, 1)
  $gdi = [W.U]::GetGuiResources($p.Handle, 0); $user = [W.U]::GetGuiResources($p.Handle, 1)
  $rows += "min $m`: private WS $pws MB, commit $commit MB, GDI $gdi, USER $user, handles $($p.HandleCount)"
}
Write-Output ("::notice title=Soak::" + ($rows -join ' | '))
$log = Join-Path $env:APPDATA "MaiFigure\maifigure.log"
if (Test-Path $log) {
  $inside = (Get-Content $log | Select-String "Soak " | ForEach-Object { $_.Line }) -join ' | '
  Write-Output "::notice title=Soak inside::$inside"
}
Stop-Process -Id $p.Id -Force

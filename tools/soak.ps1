# Leak test. CI runs it before every release (and on a manual run with soak = true), never on
# ordinary beta pushes (Jerry: too slow). It FAILS (exit 1) when the app exits early, when GDI or
# USER objects rise by more than 10 from minute 1 to the end, or when private working set or
# commit at the end is more than 10 MB above minute 3 (v1.2.0 baseline: WS 10-20 MB, GDI 80-81,
# USER 37-41).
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
$rows = @(); $samples = @()
for ($m = 1; $m -le $Minutes; $m++) {
  Start-Sleep -Seconds 60
  $p.Refresh()
  if ($p.HasExited) { Write-Output "::error title=Soak::exited early at minute $m with code $($p.ExitCode)"; exit 1 }
  $perf = Get-CimInstance Win32_PerfFormattedData_PerfProc_Process | Where-Object { $_.IDProcess -eq $p.Id }
  $pws = [math]::Round($perf.WorkingSetPrivate / 1MB, 1)
  $commit = [math]::Round($p.PrivateMemorySize64 / 1MB, 1)
  $gdi = [W.U]::GetGuiResources($p.Handle, 0); $user = [W.U]::GetGuiResources($p.Handle, 1)
  $samples += [pscustomobject]@{ Ws = $pws; Commit = $commit; Gdi = [int]$gdi; User = [int]$user }
  $rows += "min $m`: private WS $pws MB, commit $commit MB, GDI $gdi, USER $user, handles $($p.HandleCount)"
}
Write-Output ("::notice title=Soak::" + ($rows -join ' | '))
$log = Join-Path $env:APPDATA "MaiFigure\maifigure.log"
if (Test-Path $log) {
  $inside = (Get-Content $log | Select-String "Soak " | ForEach-Object { $_.Line }) -join ' | '
  Write-Output "::notice title=Soak inside::$inside"
}
Stop-Process -Id $p.Id -Force

$fail = @()
$first = $samples[0]; $last = $samples[-1]
$ref = $samples[[math]::Min(2, $samples.Count - 1)]   # minute 3, after start-up settles
if ($last.Gdi - $first.Gdi -gt 10) { $fail += "GDI rose $($first.Gdi) -> $($last.Gdi)" }
if ($last.User - $first.User -gt 10) { $fail += "USER rose $($first.User) -> $($last.User)" }
if ($last.Ws - $ref.Ws -gt 10) { $fail += "private WS rose $($ref.Ws) -> $($last.Ws) MB" }
if ($last.Commit - $ref.Commit -gt 10) { $fail += "commit rose $($ref.Commit) -> $($last.Commit) MB" }
if ($fail.Count -gt 0) {
  Write-Output ("::error title=Soak failed::" + ($fail -join '; '))
  exit 1
}
Write-Output "::notice title=Soak passed::GDI $($first.Gdi) -> $($last.Gdi), USER $($first.User) -> $($last.User), private WS $($ref.Ws) -> $($last.Ws) MB, commit $($ref.Commit) -> $($last.Commit) MB"

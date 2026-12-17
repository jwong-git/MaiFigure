# Starts MaiFigure, lets it run, and reports its memory as GitHub annotations.
# Usage: measure-ram.ps1 -Exe path\MaiFigure.exe -Label "name" [-Env "NAME=VALUE"] [-Seconds 45]
param([string]$Exe, [string]$Label, [string]$Env = "", [int]$Seconds = 45)
if ($Env) { $k, $v = $Env.Split('=', 2); [Environment]::SetEnvironmentVariable($k, $v) }
$p = Start-Process -FilePath $Exe -PassThru
Start-Sleep -Seconds $Seconds
$p.Refresh()
if ($p.HasExited) { Write-Output "::warning title=RAM $Label::exited early with code $($p.ExitCode)"; exit 0 }
$perf = Get-CimInstance Win32_PerfFormattedData_PerfProc_Process | Where-Object { $_.IDProcess -eq $p.Id }
$pws = [math]::Round($perf.WorkingSetPrivate / 1MB, 1)
$ws = [math]::Round($p.WorkingSet64 / 1MB, 1)
$commit = [math]::Round($p.PrivateMemorySize64 / 1MB, 1)
$cpu = [math]::Round($p.TotalProcessorTime.TotalSeconds, 2)
Write-Output "::notice title=RAM $Label::Task Manager (private working set) $pws MB | working set $ws MB | commit $commit MB | CPU $cpu s in $Seconds s"
Stop-Process -Id $p.Id -Force
Start-Sleep -Seconds 2
if ($Env) { [Environment]::SetEnvironmentVariable($k, $null) }

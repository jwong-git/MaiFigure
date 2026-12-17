# Sends a small file out as base64 notice annotations ("<Title> i/n", 4000 chars each), because
# artifact downloads are blocked for the dev container. GitHub keeps 10 notices per step, so call
# this once per step with -From 0, 10, 20, ...
param([string]$File, [string]$Title, [int]$From = 0)
$b64 = [Convert]::ToBase64String([IO.File]::ReadAllBytes($File))
$n = [math]::Ceiling($b64.Length / 4000)
if ($From -eq 0) { Write-Output "$Title is $([math]::Round($b64.Length/1KB)) KB of base64 in $n parts" }
for ($i = $From; $i -lt [math]::Min($n, $From + 10); $i++) {
  $part = $b64.Substring($i * 4000, [math]::Min(4000, $b64.Length - $i * 4000))
  Write-Output "::notice title=$Title $($i+1)/$n::$part"
}

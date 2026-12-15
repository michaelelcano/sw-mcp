# Runs sw-mcp.exe serve-http (src/Http.cs) in this Windows session, the one SOLIDWORKS runs in, and keeps it running: started at
# logon by sw-mcp-http.vbs in the Startup folder (install-http.ps1 puts both in place). It restarts the server at once when a new
# build is put in place (exit 3), after a growing pause when it fails, and stops for good when only a person can fix the cause
# (exit 2 bad arguments, 4 no key). One runner at a time. Output: %LOCALAPPDATA%\sw-mcp\http-runner.log; the server's own log is
# server.log beside it.
param([int]$Port = 8766)
$exe = Join-Path $PSScriptRoot 'sw-mcp.exe'
$dir = Join-Path $env:LOCALAPPDATA 'sw-mcp'
New-Item -ItemType Directory -Force $dir | Out-Null
$log = Join-Path $dir 'http-runner.log'
function Note([string]$s) { "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') $s" | Add-Content -Path $log -Encoding UTF8 }
$m = New-Object System.Threading.Mutex($false, 'Local\sw-mcp-http-runner')
if (-not $m.WaitOne(0)) { Note 'another runner is active; this one exits'; exit 0 }
$fails = 0
while ($true) {
  $t0 = Get-Date
  Note "starting $exe serve-http --port $Port"
  & $exe serve-http --port $Port 2>&1 | ForEach-Object { Note "  $_" }
  $rc = $LASTEXITCODE
  Note "serve-http exited with $rc"
  if ($rc -eq 2 -or $rc -eq 4) { Note 'stopped: fix the cause above, then log off and on (or run start-http.ps1 again)'; exit $rc }
  if ($rc -eq 3) { $fails = 0; continue }
  if (((Get-Date) - $t0).TotalSeconds -gt 120) { $fails = 0 } else { $fails++ }
  $wait = [Math]::Min(300, 5 * [Math]::Pow(2, [Math]::Min($fails, 6)))
  Note "restarting in $wait s"
  Start-Sleep -Seconds $wait
}

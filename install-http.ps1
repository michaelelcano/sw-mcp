# Sets up sw-mcp's HTTP access for MCP clients on other machines (src/Http.cs). Run it as the signed-in user, not
# elevated, after install.ps1 (or build.ps1) has put sw-mcp.exe in InstallDir. It:
#   1. copies start-http.ps1 next to sw-mcp.exe;
#   2. makes the key %LOCALAPPDATA%\sw-mcp\http.key (48 random characters) if there is none; the key is never printed;
#   3. puts sw-mcp-http.vbs in the Startup folder, which starts start-http.ps1 hidden at each logon, and starts it now;
#   4. checks for the firewall rule and prints the elevated command that adds it if it is missing.
# Clients: http://<VM address>:<Port>/mcp with the header "Authorization: Bearer <the key>" (README, Network access).
param([string]$InstallDir = "$env:USERPROFILE\sw-mcp", [int]$Port = 8766,
      [string]$Allow = '<client addresses>')   # the addresses or subnets that may connect, comma separated; the printed firewall rule uses them
$ErrorActionPreference = 'Stop'
$exe = Join-Path $InstallDir 'sw-mcp.exe'
if (-not (Test-Path $exe)) { throw "sw-mcp.exe not found in ${InstallDir}: run install.ps1 first" }
Copy-Item (Join-Path $PSScriptRoot 'start-http.ps1') (Join-Path $InstallDir 'start-http.ps1') -Force
"copied start-http.ps1 to $InstallDir"

$dir = Join-Path $env:LOCALAPPDATA 'sw-mcp'; New-Item -ItemType Directory -Force $dir | Out-Null
$key = Join-Path $dir 'http.key'
if (Test-Path $key) { "key: kept the existing $key" }
else {
  $b = New-Object byte[] 36; [System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b)
  $k = [Convert]::ToBase64String($b).Replace('+', '-').Replace('/', '_')
  [System.IO.File]::WriteAllText($key, $k, (New-Object System.Text.ASCIIEncoding))
  "key: made $key (not shown; copy it to the clients from there)"
}

$startup = [Environment]::GetFolderPath('Startup')
$vbs = Join-Path $startup 'sw-mcp-http.vbs'
$runner = Join-Path $InstallDir 'start-http.ps1'
$cmd = 'powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File ""' + $runner + '"" -Port ' + $Port
Set-Content -Path $vbs -Value ('CreateObject("WScript.Shell").Run "' + $cmd + '", 0, False') -Encoding ASCII
"logon launcher: $vbs"
Start-Process wscript.exe -ArgumentList "`"$vbs`""
"started; listening shortly on port $Port (log: $dir\http-runner.log)"

$rule = Get-NetFirewallRule -DisplayName "sw-mcp $Port" -ErrorAction SilentlyContinue
if ($rule) { "firewall: rule 'sw-mcp $Port' is present" }
else {
  Write-Host "firewall: no rule yet. In an elevated PowerShell (Run as administrator), run:" -ForegroundColor Yellow
  Write-Host "  New-NetFirewallRule -DisplayName `"sw-mcp $Port`" -Direction Inbound -Protocol TCP -LocalPort $Port -RemoteAddress $Allow -Action Allow -Profile Any"
}

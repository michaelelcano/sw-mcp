# Sets up sw-mcp's HTTP access for MCP clients on other machines (src/Http.cs). Run it as the signed-in user, not
# elevated, after install.ps1 (or build.ps1) has put sw-mcp.exe in InstallDir. It:
#   1. refuses to run elevated, as install.ps1 does: the launcher and the key belong to the user who runs SOLIDWORKS;
#   2. copies start-http.ps1 next to sw-mcp.exe;
#   3. makes the key %LOCALAPPDATA%\sw-mcp\http.key (48 random characters) if there is none; the key is never printed;
#   4. puts sw-mcp-http.vbs in the Startup folder, which sets SWMCP_HTTP_BIND to -Bind and starts start-http.ps1 hidden at each
#      logon, and starts it now (when a runner is already active, it keeps its settings until it ends: sign out and in);
#   5. checks for the firewall rule and prints the elevated command that adds it if it is missing.
# -Bind is the address serve-http listens on: 0.0.0.0 (the default here) for clients on other machines, which the firewall rule
# limits; an address of this machine for that network only; 127.0.0.1 for this machine only (a tunnel). sw-mcp.exe serve-http
# started any other way listens on 127.0.0.1 unless given --bind or SWMCP_HTTP_BIND.
# Clients: http://<Windows address>:<Port>/mcp with the header "Authorization: Bearer <the key>" (README, Network access). The
# traffic is plain HTTP: use it on a network you trust, or through a tunnel.
param([string]$InstallDir = "$env:USERPROFILE\sw-mcp", [int]$Port = 8766, [string]$Bind = '0.0.0.0',
      [string]$Allow = '<client addresses>')   # the addresses or subnets that may connect, comma separated; the printed firewall rule uses them
$ErrorActionPreference = 'Stop'

# Elevated: the token of this process is in the Administrators role (with UAC on, only an elevated prompt is). Same test as install.ps1.
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if ($principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
  Write-Host ("install-http.ps1: this PowerShell is elevated (Run as administrator). Run it from a normal PowerShell as the Windows user " +
    "who runs SOLIDWORKS: an elevated prompt may belong to another account, whose Startup folder and key this script would write, and " +
    "a server started from it does not attach to that user's SOLIDWORKS. Only the firewall rule needs elevation; this script prints " +
    "that command. Nothing was done.") -ForegroundColor Red
  exit 1
}
$bindAddr = $null
if (-not [System.Net.IPAddress]::TryParse($Bind, [ref]$bindAddr)) { throw "-Bind takes an IP address such as 0.0.0.0 or 127.0.0.1, not '$Bind'" }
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

# The launcher sets SWMCP_HTTP_BIND in its own environment, which start-http.ps1 and sw-mcp.exe inherit, then starts start-http.ps1
# hidden. start-http.ps1 itself takes only -Port.
$startup = [Environment]::GetFolderPath('Startup')
$vbs = Join-Path $startup 'sw-mcp-http.vbs'
$runner = Join-Path $InstallDir 'start-http.ps1'
$cmd = 'powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File ""' + $runner + '"" -Port ' + $Port
$vbsText = @(
  'Set sh = CreateObject("WScript.Shell")',
  'Set env = sh.Environment("PROCESS")',
  ('env("SWMCP_HTTP_BIND") = "' + $bindAddr.ToString() + '"'),
  ('sh.Run "' + $cmd + '", 0, False')
) -join "`r`n"
Set-Content -Path $vbs -Value $vbsText -Encoding ASCII
"logon launcher: $vbs (listens on ${bindAddr}:$Port)"
$held = $null; $active = $false
try { $active = [System.Threading.Mutex]::TryOpenExisting('Local\sw-mcp-http-runner', [ref]$held) } catch { }
if ($active) {
  $held.Dispose()
  Write-Host ("a runner is already active (start-http.ps1, started at logon or earlier): it keeps the settings it started with until it " +
    "ends. Sign out and in, or stop it (README, Network access) and run $vbs, for this launcher to take over.") -ForegroundColor Yellow
} else {
  Start-Process wscript.exe -ArgumentList "`"$vbs`""
  "started; listening shortly on ${bindAddr}:$Port (log: $dir\http-runner.log)"
}

if ([System.Net.IPAddress]::IsLoopback($bindAddr)) { "firewall: no rule needed, the server listens on this machine only ($bindAddr)"; exit 0 }
$rule = Get-NetFirewallRule -DisplayName "sw-mcp $Port" -ErrorAction SilentlyContinue
if ($rule) { "firewall: rule 'sw-mcp $Port' is present" }
else {
  Write-Host "firewall: no rule yet. In an elevated PowerShell (Run as administrator), run:" -ForegroundColor Yellow
  Write-Host "  New-NetFirewallRule -DisplayName `"sw-mcp $Port`" -Direction Inbound -Protocol TCP -LocalPort $Port -RemoteAddress $Allow -Action Allow -Profile Any"
}
"The traffic is plain HTTP: keep the port to a network you trust, or reach it through a tunnel (README, Network access)."

# Installs sw-mcp for the Windows user who runs SOLIDWORKS (docs/DESIGN.md H4 and 4.14). Run it from the source folder, in a normal
# PowerShell (never elevated), as that user:
#   powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1 [-InstallDir <folder>] [-HostName <name>]
#       [-ProjectRoot <folder>] [-WorkDir <folder>] [-VendorRoot <folder>] [-LockedFlags <flag,flag>] [-SwRedist <folder>]
#       [-RegisterClaude]
#
# In order:
#   1. Refuses to run elevated (see Test-Elevated below).
#   2. Runs build.ps1 -Out <InstallDir> (and -SwRedist when given: the SOLIDWORKS api\redist folder, for an install that is not
#      under Program Files). The default InstallDir is %USERPROFILE%\sw-mcp, the same as build.ps1's.
#   3. Writes <InstallDir>\sw-mcp.json with the values given here and nothing else: -HostName -> host, -ProjectRoot -> project_root,
#      -WorkDir -> work_dir, -VendorRoot -> vendor_root, -LockedFlags -> locked_flags. These are keys src/HostConfig.cs reads; a key
#      left out keeps the server's default, and an SWMCP_* environment variable overrides the file (locked_flags has none). Values
#      are written as given, so a %VARIABLE% in them is expanded by the server. An existing sw-mcp.json that differs is copied to
#      sw-mcp.json.bak-<time> first, with a warning naming any key of it the new file leaves out. With no value given, an existing
#      sw-mcp.json is left as it is and none is written when there is none.
#   4. Prints whether the in-process host is registered (sw-mcp.exe hostinfo) and the one elevated command you run yourself:
#      register-host.ps1 -Dll <InstallDir>\SwMcpHost.dll (build.ps1 copies register-host.ps1 beside sw-mcp.exe).
#   5. With -RegisterClaude only: runs install.py --exe <InstallDir>\sw-mcp.exe, which adds the user-scope server "sw-mcp" to
#      %USERPROFILE%\.claude.json (it backs the file up first, and creates it when it is missing). Without -RegisterClaude that file
#      is not touched.
#   6. Ends with sw-mcp.exe config (the host, project folder and work folder the server will use, and where each came from) and one sw_status
#      call through sw-mcp.exe call sw_status (what is open and whether the host is loaded, or that SOLIDWORKS is not running).
# It never runs register-host.ps1, never starts or closes SOLIDWORKS, and never loads the host (sw_session load_host does that).
# Exit code: 0, or 1 when a step failed (the message names it).
param(
  [string]$InstallDir = "$env:USERPROFILE\sw-mcp",
  [string]$HostName,      # host: the name sw_status and server.log give this computer (default: the computer name)
  [string]$ProjectRoot,   # project_root: the folder where sw_session deliver puts finished projects (default: Documents\sw-mcp-projects)
  [string]$WorkDir,       # work_dir: scratch parts, checkpoints, sw_export's overwrite rule (default: %USERPROFILE%\sw-mcp-work)
  [string]$VendorRoot,    # vendor_root: where vendor STEP files and their converted parts go (default: <work_dir>\vendor-library)
  [string[]]$LockedFlags, # locked_flags: client flags this host refuses (user_file_ok, allow_out_of_process_sketch, discard_user_changes, or all), comma separated
  [string]$SwRedist,      # passed to build.ps1: the SOLIDWORKS interop folder when it is not under Program Files (default: the newest found there)
  [switch]$RegisterClaude # also register sw-mcp with the MCP client through install.py
)
$ErrorActionPreference = 'Stop'

function Fail-Install([string]$Message) {
  Write-Host "install.ps1: $Message" -ForegroundColor Red
  exit 1
}

# Native programs are judged by their exit code only, as in register-host.ps1: their stderr must not abort this script when its
# output is captured, which Windows PowerShell 5.1 does under $ErrorActionPreference 'Stop'.
function Invoke-Native([string]$Exe, [string[]]$Arguments) {
  if (-not (Test-Path -LiteralPath $Exe)) { throw "Not found: $Exe" }
  $old = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
  $global:LASTEXITCODE = -1
  try { & $Exe @Arguments 2>&1 | ForEach-Object { "  $_" } | Out-Host; return $global:LASTEXITCODE }
  finally { $ErrorActionPreference = $old }
}

# Elevated: the token of this process is in the Administrators role (with UAC on, only an elevated prompt is).
function Test-Elevated {
  $p = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
  return $p.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

# A JSON string, written by hand so the file is the same on every PowerShell version.
function ConvertTo-JsonText([string]$Value, [string]$Name) {
  if ($Value -match '[\x00-\x1f]') { Fail-Install "$Name holds a control character; nothing was written." }
  return '"' + $Value.Replace('\', '\\').Replace('"', '\"') + '"'
}

# Python for install.py: the py launcher, else python.exe on PATH (not the Microsoft Store alias), else a python.org install for
# this user. Outputs the command and its leading arguments, or nothing; call it as @(Find-Python).
function Find-Python {
  $py = Get-Command py.exe -ErrorAction SilentlyContinue | Select-Object -First 1
  if ($py) { $py.Source; '-3'; return }
  foreach ($n in 'python.exe', 'python3.exe') {
    $c = Get-Command $n -ErrorAction SilentlyContinue | Where-Object { $_.Source -notlike '*\WindowsApps\*' } | Select-Object -First 1
    if ($c) { $c.Source; return }
  }
  $f = Get-ChildItem (Join-Path $env:LOCALAPPDATA 'Programs\Python\Python3*\python.exe') -ErrorAction SilentlyContinue |
    Sort-Object FullName -Descending | Select-Object -First 1
  if ($f) { $f.FullName }
}

# ---- 1. not elevated
if (Test-Elevated) {
  Fail-Install ("this PowerShell is elevated (Run as administrator). Run install.ps1 from a normal PowerShell as the Windows user " +
    "who runs SOLIDWORKS. sw-mcp runs as that user without elevation (docs/DESIGN.md section 2): an elevated server does not see a " +
    "drive mapped without elevation, and an elevated prompt may belong to another account, whose profile this script would install " +
    "into. Only register-host.ps1 runs elevated, and you run it yourself; this script prints that command. Nothing was done.")
}

# ---- the source folder and the install folder
$src = $PSScriptRoot
foreach ($need in 'build.ps1', 'install.py', 'src', 'lib', 'addin', 'docs\guide') {
  if (-not (Test-Path -LiteralPath (Join-Path $src $need))) { Fail-Install "run install.ps1 from the sw-mcp source folder: $need is not beside it in $src. Nothing was done." }
}
$InstallDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath([Environment]::ExpandEnvironmentVariables($InstallDir)).TrimEnd('\')
$srcFull = [IO.Path]::GetFullPath($src).TrimEnd('\')
if ($InstallDir -ieq $srcFull -or $InstallDir.StartsWith($srcFull + '\', [StringComparison]::OrdinalIgnoreCase)) {
  Fail-Install "the install folder $InstallDir is inside the source folder $srcFull; give -InstallDir another folder. Nothing was done."
}
$exe = Join-Path $InstallDir 'sw-mcp.exe'
$dll = Join-Path $InstallDir 'SwMcpHost.dll'
$cfg = Join-Path $InstallDir 'sw-mcp.json'
"sw-mcp install: source $srcFull, install folder $InstallDir, Windows user $env:USERNAME"

# ---- 2. build
$buildArgs = @{ Out = $InstallDir }
if ($SwRedist) {
  if (-not (Test-Path -LiteralPath $SwRedist -PathType Container)) { Fail-Install "-SwRedist $SwRedist is not a folder. Nothing was done." }
  $buildArgs['SwRedist'] = $SwRedist
}
"`n== build.ps1 -Out $InstallDir$(if ($buildArgs.ContainsKey('SwRedist')) { " -SwRedist $SwRedist" })"
try { & (Join-Path $src 'build.ps1') @buildArgs }
catch { Fail-Install "build.ps1 failed: $($_.Exception.Message). sw-mcp.json was not written and nothing was registered." }
if (-not (Test-Path -LiteralPath $exe)) { Fail-Install "build.ps1 finished but $exe is missing. Nothing else was done." }

# ---- 3. sw-mcp.json
"`n== $cfg"
$lines = New-Object System.Collections.Generic.List[string]
if ($PSBoundParameters.ContainsKey('HostName')) {
  if ($HostName.Trim() -eq '') { Fail-Install '-HostName is empty; sw-mcp.json was not written.' }
  $lines.Add('  "host": ' + (ConvertTo-JsonText $HostName.Trim() '-HostName'))
}
if ($PSBoundParameters.ContainsKey('ProjectRoot')) {
  if ($ProjectRoot.Trim() -eq '') { Fail-Install '-ProjectRoot is empty; sw-mcp.json was not written.' }
  $lines.Add('  "project_root": ' + (ConvertTo-JsonText $ProjectRoot.Trim() '-ProjectRoot'))
}
if ($PSBoundParameters.ContainsKey('VendorRoot')) {
  if ($VendorRoot.Trim() -eq '') { Fail-Install '-VendorRoot is empty; sw-mcp.json was not written.' }
  $lines.Add('  "vendor_root": ' + (ConvertTo-JsonText $VendorRoot.Trim() '-VendorRoot'))
}
if ($PSBoundParameters.ContainsKey('WorkDir')) {
  if ($WorkDir.Trim() -eq '') { Fail-Install '-WorkDir is empty; sw-mcp.json was not written.' }
  $lines.Add('  "work_dir": ' + (ConvertTo-JsonText $WorkDir.Trim() '-WorkDir'))
}
if ($PSBoundParameters.ContainsKey('LockedFlags')) {
  # powershell -File passes "a,b" as one string, so the names are split here; the server checks them again (case matters)
  $flags = @($LockedFlags | ForEach-Object { $_ -split '[,;]' } | ForEach-Object { $_.Trim() } | Where-Object { $_ -ne '' })
  $flagNames = 'user_file_ok', 'allow_out_of_process_sketch', 'discard_user_changes', 'all'
  $badFlags = @($flags | Where-Object { $flagNames -cnotcontains $_ })
  if ($flags.Count -eq 0 -or $badFlags.Count -gt 0) {
    Fail-Install ("-LockedFlags takes " + ($flagNames -join ', ') + ", comma separated" + $(if ($badFlags.Count -gt 0) { "; not " + ($badFlags -join ', ') } else { "" }) + ". sw-mcp.json was not written.")
  }
  $lines.Add('  "locked_flags": [' + (($flags | ForEach-Object { ConvertTo-JsonText $_ '-LockedFlags' }) -join ', ') + ']')
}
if ($lines.Count -eq 0) {
  if (Test-Path -LiteralPath $cfg) { "No -HostName, -ProjectRoot, -WorkDir, -VendorRoot or -LockedFlags given: the existing sw-mcp.json is kept as it is:"; Get-Content -LiteralPath $cfg | ForEach-Object { "  $_" } }
  else { "No -HostName, -ProjectRoot, -WorkDir, -VendorRoot or -LockedFlags given: no sw-mcp.json written; the server uses its defaults." }
} else {
  $json = "{`r`n" + ($lines -join ",`r`n") + "`r`n}`r`n"
  try { $null = ConvertFrom-Json $json } catch { Fail-Install "the sw-mcp.json text is not valid JSON ($($_.Exception.Message)); nothing was written." }
  if (Test-Path -LiteralPath $cfg) {
    $old = [IO.File]::ReadAllText($cfg)
    if ($old -ne $json) {
      $bak = $cfg + '.bak-' + (Get-Date -Format 'yyyyMMdd-HHmmss')
      Copy-Item -LiteralPath $cfg -Destination $bak
      "The old sw-mcp.json is kept as $bak"
      # a key of the old file that the new one leaves out goes back to its default: locked_flags would unlock its flags
      $oldKeys = @(); try { $oldKeys = @((ConvertFrom-Json $old).PSObject.Properties | ForEach-Object { $_.Name }) } catch { }
      $newKeys = @((ConvertFrom-Json $json).PSObject.Properties | ForEach-Object { $_.Name })
      $dropped = @($oldKeys | Where-Object { $newKeys -notcontains $_ })
      if ($dropped.Count -gt 0) { Write-Warning ("the new sw-mcp.json leaves out " + ($dropped -join ', ') + " of the old one, so the server's default applies; pass them again to keep them (the old file is $bak)") }
    }
  }
  [IO.File]::WriteAllText($cfg, $json, (New-Object Text.UTF8Encoding $false)) # UTF-8 without a BOM: tests/host.py reads it too
  "wrote:"; $json.TrimEnd() -split "`r`n" | ForEach-Object { "  $_" }
}
$envSet = @(Get-ChildItem Env: | Where-Object { $_.Name -in 'SWMCP_HOST', 'SWMCP_PROJECT_ROOT', 'SWMCP_WORK_DIR', 'SWMCP_VENDOR_ROOT' })
if ($envSet.Count -gt 0) {
  Write-Warning ("these variables are set here and override sw-mcp.json for any sw-mcp started from this environment: " +
    (($envSet | ForEach-Object { "$($_.Name)=$($_.Value)" }) -join ', '))
}

# ---- 4. the elevated step (yours)
"`n== in-process host (sw-mcp.exe hostinfo)"
$null = Invoke-Native $exe @('hostinfo')
"Run this once from an ELEVATED PowerShell (Run as administrator), and again after build.ps1 puts a new SwMcpHost.dll in place:"
"  powershell -NoProfile -ExecutionPolicy Bypass -File `"$(Join-Path $InstallDir 'register-host.ps1')`" -Dll `"$dll`""
"  (add -LoadAtStartup to load the host whenever SOLIDWORKS starts; otherwise sw_session load_host loads it)"
if (Test-Path -LiteralPath (Join-Path $InstallDir 'host-pending\SwMcpHost.dll')) {
  "  A new SwMcpHost.dll waits in $(Join-Path $InstallDir 'host-pending') because SOLIDWORKS has the old one loaded: after SOLIDWORKS exits, run install.ps1 (or build.ps1) again, then the line above."
}

# ---- 5. the MCP client (only with -RegisterClaude)
$registerFailed = $false
"`n== MCP client registration"
if ($RegisterClaude) {
  $py = @(Find-Python)
  if ($py.Count -eq 0) {
    $registerFailed = $true
    Write-Host "  Python 3 was not found (py launcher, python.exe on PATH, or %LOCALAPPDATA%\Programs\Python). Install it, then run: python `"$(Join-Path $src 'install.py')`" --exe `"$exe`"" -ForegroundColor Red
  } else {
    $pyArgs = @()
    if ($py.Count -gt 1) { $pyArgs += $py[1..($py.Count - 1)] }
    $pyArgs += @((Join-Path $src 'install.py'), '--exe', $exe)
    $rc = Invoke-Native $py[0] $pyArgs
    if ($rc -ne 0) { $registerFailed = $true; Write-Host "  install.py failed (exit $rc)." -ForegroundColor Red }
    else { "  Restart the MCP client so it starts the new server." }
  }
} else {
  "  Skipped (no -RegisterClaude): .claude.json was not touched. To register later: python `"$(Join-Path $src 'install.py')`" --exe `"$exe`""
}
if ($InstallDir -ine ([IO.Path]::GetFullPath("$env:USERPROFILE\sw-mcp")).TrimEnd('\')) {
  "  The tests look for sw-mcp.exe in %USERPROFILE%\sw-mcp: set SWMCP_EXE=$exe before running tests\drive.py."
}

# ---- 6. what the server will use, and one sw_status call
"`n== sw-mcp.exe config"
$rc = Invoke-Native $exe @('config')
if ($rc -ne 0) { Fail-Install "sw-mcp.exe config failed (exit $rc): the server would not start with this sw-mcp.json. Fix or delete $cfg, then run install.ps1 again." }
"`n== sw-mcp.exe call sw_status"
$rc = Invoke-Native $exe @('call', 'sw_status')
if ($rc -ne 0) { "  (sw_status returned an error, exit $rc; see above)" }

if ($registerFailed) { exit 1 }
"`ninstall.ps1 done."
exit 0
